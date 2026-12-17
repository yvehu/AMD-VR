using UnityEngine;

/// <summary>Places visual aids against the same per-eye fixation and mask envelope as the simulation.</summary>
internal readonly struct AMDKitchenAidView
{
    /// <summary>Slot order beside the blind spot (#20): below first, then right, left, above.</summary>
    internal const int SlotCount = 4;
    internal static readonly string[] SlotNames = { "below", "right", "left", "above" };

    /// <summary>One eye's blind spots, as the shader draws them for that eye. A healthy eye has none.</summary>
    readonly struct Eye
    {
        internal readonly AMDBlob[] spots;
        internal readonly Ray[] centres;   // each spot's centre, as a ray from this eye
        internal bool Masked => spots.Length > 0;
        internal static readonly Eye None = new Eye(new AMDBlob[0], new Ray[0]);
        Eye(AMDBlob[] spots, Ray[] centres) { this.spots = spots; this.centres = centres; }

        internal Eye(AMDMaskController mask, bool left, Ray gaze, Camera camera)
        {
            int count = mask.BlobsFor(left, out AMDBlob[] source);
            spots = new AMDBlob[count];
            centres = new Ray[count];
            // Same placement as the shader: gaze in the eye's tangent plane, plus the spot's offset in degrees.
            Quaternion toWorld = camera.transform.rotation;
            Vector3 g = Quaternion.Inverse(toWorld) * gaze.direction;
            float gz = Mathf.Max(g.z, 1e-4f);
            for (int i = 0; i < count; i++)
            {
                spots[i] = source[i];
                var tangent = new Vector3(g.x / gz + source[i].offsetDeg.x * Mathf.Deg2Rad,
                    g.y / gz + source[i].offsetDeg.y * Mathf.Deg2Rad, 1f);
                centres[i] = new Ray(gaze.origin, toWorld * tangent.normalized);
            }
        }
    }

    readonly Camera camera;
    readonly Ray left, right;
    readonly Eye eyeL, eyeR;

    AMDKitchenAidView(Camera camera, Ray left, Ray right, Eye eyeL, Eye eyeR)
    {
        this.camera = camera;
        this.left = left;
        this.right = right;
        this.eyeL = eyeL;
        this.eyeR = eyeR;
    }

    internal static bool TryCreate(AMDMaskController mask, out AMDKitchenAidView view)
    {
        view = default;
        if (!mask.TryGetAidView(out Ray left, out Ray right, out _, out _))
            return false;
        view = new AMDKitchenAidView(mask.xrCamera, left, right,
            new Eye(mask, true, left, mask.xrCamera), new Eye(mask, false, right, mask.xrCamera));
        return true;
    }

    /// <summary>
    /// How far (deg from gaze) an aid must sit in a view direction to clear every blind spot of every
    /// eye that has one, each padded by its edge or ring plus 1.5 deg. With scattered spots this is the
    /// far side of the whole area. With two healthy eyes only the 1.5 deg gaze margin is kept.
    /// </summary>
    float Reach(Vector2 direction)
    {
        float reach = float.MinValue;
        foreach (var eye in Eyes)
            for (int i = 0; i < eye.spots.Length; i++)
                reach = Mathf.Max(reach, eye.spots[i].Reach(direction, eye.spots[i].Pad));
        return reach == float.MinValue ? 1.5f : Mathf.Max(reach, 1.5f);
    }

    /// <summary>Combined line of sight from the middle of the head.</summary>
    internal Vector3 GazeDirection => (left.direction.normalized + right.direction.normalized).normalized;

    internal bool SafeSegment(Vector3 a, Vector3 b, float thickness)
        => SafeSphere((a+b)*.5f, Vector3.Distance(a,b)*.5f + thickness*.5f);

    /// <summary>Like SafeSegment, but against the core scotoma only (for the core occlusion measure).</summary>
    internal bool SafeSegmentCore(Vector3 a, Vector3 b, float thickness)
    {
        Vector3 centre = (a+b)*.5f;
        float extent = Vector3.Distance(a,b)*.5f + thickness*.5f;
        foreach (var eye in Eyes)
            for (int i = 0; i < eye.spots.Length; i++)
                if (!SafeForEye(eye.centres[i], centre, extent, 0f, eye.spots[i].Widest)) return false;
        return true;
    }

    /// <summary>Conservative overlap (full blur envelope). Kept for the existing occlusion_fraction.</summary>
    internal bool IsOccluded(Pose pose, Vector2 size)
        => !SafeSphere(pose.position, size.magnitude * .5f);

    /// <summary>Overlap with the padded outline (core + edge/ring + 1.5 deg), in either eye. Triggers adaptive moves.</summary>
    internal bool OverlapsHard(Pose pose, Vector2 size) => !ClearOfOutline(pose, size, true);

    /// <summary>Overlap with the irregular core only, in either eye. Logged as core occlusion.</summary>
    internal bool OverlapsCore(Pose pose, Vector2 size) => !ClearOfOutline(pose, size, false);

    internal bool IsInFrame(Pose pose, Vector2 size) => FitsPanel(pose.position, pose.rotation, size);

    /// <summary>
    /// Finds the first slot beside the blind spot that clears the padded outline in both eyes and fits
    /// both viewports: below (just under the blind spot's lowest point; with scattered spots, below the
    /// whole area), right, left, above. The panel's centre sits
    /// at <paramref name="distance"/> from the head. Slot angles are measured from <paramref name="around"/>
    /// (normally the current gaze). <paramref name="first"/> is tried first (to keep a following panel
    /// in its slot); <paramref name="avoid"/> is skipped (hysteresis after a move).
    /// </summary>
    internal bool TryBesideScotoma(Vector3 around, Vector2 size, float distance, int first, int avoid,
        out Pose placement, out int slot)
    {
        placement = default;
        slot = -1;
        Transform head = camera.transform;
        Vector3 dir = around.sqrMagnitude > 1e-6f ? around.normalized : head.forward;
        Vector3 up = Vector3.ProjectOnPlane(head.up, dir);
        if (up.sqrMagnitude < 1e-6f) up = Vector3.up;
        up.Normalize();
        Vector3 sideways = Vector3.Cross(up, dir).normalized;   // the head's "right" around this gaze

        float halfW = Mathf.Atan(size.x * .5f / distance) * Mathf.Rad2Deg;
        float halfH = Mathf.Atan(size.y * .5f / distance) * Mathf.Rad2Deg;

        for (int n = 0; n < SlotCount; n++)
        {
            int s = first >= 0 && first < SlotCount ? (n == 0 ? first : (n <= first ? n - 1 : n)) : n;
            if (s == avoid) continue;
            // Start where the window's near edge just meets the padded outline in that direction,
            // then step out a little if one eye's vergence, a bump of the outline or the viewport needs it.
            float gap = Reach(SlotVector(s));
            for (float extra = 0f; extra <= 3f; extra += .5f)
            {
                Quaternion turn = s switch
                {
                    0 => Quaternion.AngleAxis(gap + halfH + extra, sideways),   // below
                    1 => Quaternion.AngleAxis(gap + halfW + extra, up),         // right
                    2 => Quaternion.AngleAxis(-(gap + halfW + extra), up),      // left
                    _ => Quaternion.AngleAxis(-(gap + halfH + extra), sideways), // above
                };
                Vector3 slotDir = turn * dir;
                Vector3 position = head.position + slotDir * distance;
                var pose = new Pose(position, Quaternion.LookRotation(slotDir, turn * up));
                if (!ClearOfOutline(pose, size, true) || !FitsPanel(position, pose.rotation, size))
                    continue;
                placement = pose;
                slot = s;
                return true;
            }
        }
        return false;
    }

    internal float FitMagnifier(Vector3 gaze, out Pose anchor, out int slot)
    {
        const float distance = AMDKitchenLayout.MagnifierDistance;
        Vector2 size = AMDKitchenLayout.MagnifierSize;
        for (int step = 20; step >= 10; step--)
        {
            float scale = step / 20f;
            if (TryBesideScotoma(gaze, size * scale, distance, -1, -1, out anchor, out slot))
                return scale;
        }
        slot = 0;
        anchor = BelowScotoma(gaze, size * .5f, distance);
        return .5f;
    }

    static Vector2 SlotVector(int slot) => slot switch { 0 => Vector2.down, 1 => Vector2.right, 2 => Vector2.left, _ => Vector2.up };

    /// <summary>Directly below the blind spot's padded lowest point, without any checks (used if no slot fits).</summary>
    internal Pose BelowScotoma(Vector3 around, Vector2 size, float distance)
    {
        Transform head = camera.transform;
        Vector3 dir = around.sqrMagnitude > 1e-6f ? around.normalized : head.forward;
        Vector3 up = Vector3.ProjectOnPlane(head.up, dir);
        if (up.sqrMagnitude < 1e-6f) up = Vector3.up;
        up.Normalize();
        Vector3 sideways = Vector3.Cross(up, dir).normalized;
        float halfH = Mathf.Atan(size.y * .5f / distance) * Mathf.Rad2Deg;
        Quaternion turn = Quaternion.AngleAxis(Reach(Vector2.down) + halfH, sideways);
        Vector3 slotDir = turn * dir;
        return new Pose(head.position + slotDir * distance, Quaternion.LookRotation(slotDir, turn * up));
    }

    /// <summary>Both eyes; a healthy eye (or an unset view) has no spots.</summary>
    Eye[] Eyes => new[] { eyeL.spots != null ? eyeL : Eye.None, eyeR.spots != null ? eyeR : Eye.None };

    /// <summary>
    /// True if no point of the panel rectangle lies inside any blind spot's outline in either eye,
    /// padded (edge or ring + 1.5 deg) or core only.
    /// </summary>
    bool ClearOfOutline(Pose pose, Vector2 size, bool padded)
    {
        foreach (var eye in Eyes)
            for (int i = 0; i < eye.spots.Length; i++)
                if (!ClearOfSpot(eye.centres[i], eye.spots[i], pose, size, padded ? eye.spots[i].Pad : 0f)) return false;
        return true;
    }

    bool ClearOfSpot(Ray centre, AMDBlob spot, Pose pose, Vector2 size, float padding)
    {
        // Quick accept: the whole panel is well away from this spot.
        Vector3 toPanel = pose.position - centre.origin;
        float distance = toPanel.magnitude;
        float halfDiagonal = size.magnitude * .5f;
        if (distance > halfDiagonal
            && Vector3.Angle(centre.direction, toPanel) - Mathf.Asin(halfDiagonal / distance) * Mathf.Rad2Deg
               > spot.Widest + padding + 1f)
            return true;

        Vector3 normal = pose.rotation * Vector3.forward;
        Vector3 ax = pose.rotation * Vector3.right, ay = pose.rotation * Vector3.up;
        // The spot's centre on the panel means the panel is covered.
        float denom = Vector3.Dot(centre.direction, normal);
        if (Mathf.Abs(denom) > 1e-5f)
        {
            float t = Vector3.Dot(pose.position - centre.origin, normal) / denom;
            if (t > 0f)
            {
                Vector3 local = centre.origin + centre.direction * t - pose.position;
                if (Mathf.Abs(Vector3.Dot(local, ax)) <= size.x * .5f && Mathf.Abs(Vector3.Dot(local, ay)) <= size.y * .5f)
                    return false;
            }
        }
        // Otherwise the nearest point is on the border: sample it.
        const int perSide = 24;
        for (int i = 0; i <= perSide; i++)
        {
            float u = (i / (float)perSide - .5f);
            if (!PointClear(centre, spot, pose.position + ax * (u * size.x) + ay * (size.y * .5f), padding)) return false;
            if (!PointClear(centre, spot, pose.position + ax * (u * size.x) - ay * (size.y * .5f), padding)) return false;
            if (!PointClear(centre, spot, pose.position + ay * (u * size.y) + ax * (size.x * .5f), padding)) return false;
            if (!PointClear(centre, spot, pose.position + ay * (u * size.y) - ax * (size.x * .5f), padding)) return false;
        }
        return true;
    }

    /// <summary>
    /// True if the point is outside the spot's outline (+ padding). The direction is measured in the
    /// eye's view the same way the shader does it (tangent-plane offset from the spot's centre, x right, y up).
    /// </summary>
    bool PointClear(Ray centre, AMDBlob spot, Vector3 point, float padding)
    {
        float angle = Vector3.Angle(centre.direction, point - centre.origin);
        Quaternion toView = Quaternion.Inverse(camera.transform.rotation);
        Vector3 c = toView * centre.direction, p = toView * (point - centre.origin);
        if (c.z <= 1e-4f || p.z <= 1e-4f)
            return angle > spot.Widest + padding;
        float th = Mathf.Atan2(p.y / p.z - c.y / c.z, p.x / p.z - c.x / c.z);
        return angle > spot.Outline(th) + padding;
    }

    bool SafeSphere(Vector3 point, float extent, float margin = 0f)
    {
        foreach (var eye in Eyes)
            for (int i = 0; i < eye.spots.Length; i++)
                if (!SafeForEye(eye.centres[i], point, extent, margin, eye.spots[i].Obscured)) return false;
        return true;
    }

    static bool SafeForEye(Ray gaze, Vector3 point, float extent, float margin, float radius)
    {
        Vector3 delta = point - gaze.origin;
        float distance = delta.magnitude;
        if (distance <= extent)
            return false;
        float angle = Vector3.Angle(gaze.direction, delta);
        float halfWidth = Mathf.Asin(extent / distance) * Mathf.Rad2Deg;
        return angle > radius + halfWidth + margin;
    }

    bool FitsPanel(Vector3 point, Quaternion rotation, Vector2 size)
    {
        Vector3 x = rotation * Vector3.right * (size.x*.5f);
        Vector3 y = rotation * Vector3.up * (size.y*.5f);
        return Fits(point-x-y) && Fits(point+x-y) && Fits(point-x+y) && Fits(point+x+y);
    }

    bool Fits(Vector3 world)
    {
        if (!camera.stereoEnabled)
            return InFrame(camera.WorldToViewportPoint(world));
        return InFrame(camera.WorldToViewportPoint(world, Camera.MonoOrStereoscopicEye.Left))
            && InFrame(camera.WorldToViewportPoint(world, Camera.MonoOrStereoscopicEye.Right));
    }

    static bool InFrame(Vector3 p) => p.z > 0f && p.x > .04f && p.x < .96f && p.y > .04f && p.y < .96f;
}
