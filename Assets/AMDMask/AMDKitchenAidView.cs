using UnityEngine;

/// <summary>Places visual aids against the same per-eye fixation and mask envelope as the simulation.</summary>
internal readonly struct AMDKitchenAidView
{
    /// <summary>Slot order beside the blind spot (#20): below first, then right, left, above.</summary>
    internal const int SlotCount = 4;
    internal static readonly string[] SlotNames = { "below", "right", "left", "above" };

    /// <summary>One eye's blind spot, as the shader draws it for that eye. A healthy eye has none.</summary>
    readonly struct Eye
    {
        internal readonly bool masked;
        internal readonly float obscured, core, baseRadius;
        internal readonly Vector4 a, p;

        internal Eye(AMDMaskController mask, bool left, float obscured)
        {
            masked = mask.GetOutline(left, out baseRadius, out a, out p);
            this.obscured = obscured;
            core = mask.CoreRadiusFor(left);
        }

        /// <summary>Core radius (deg) in direction th of the eye's view (0 = right, pi/2 = up).</summary>
        internal float Outline(float th)
            => baseRadius * (1f + a.x * Mathf.Sin(2f*th + p.x) + a.y * Mathf.Sin(3f*th + p.y)
                                + a.z * Mathf.Sin(4f*th + p.z) + a.w * Mathf.Sin(5f*th + p.w));

        /// <summary>Largest radius of the core in any direction (used when a direction can't be measured).</summary>
        internal float Widest => baseRadius * (1f + a.x + a.y + a.z + a.w);

        /// <summary>
        /// How far (deg) the padded outline reaches in a view direction (x right, y up): the largest
        /// (outline + padding) x cos(angle to that direction). For "below" this is the lowest point of the blind spot.
        /// </summary>
        internal float Reach(Vector2 direction, float padding)
        {
            float best = 0f;
            for (int i = 0; i < 180; i++)
            {
                float th = i * (2f * Mathf.PI / 180f);
                float along = Mathf.Cos(th) * direction.x + Mathf.Sin(th) * direction.y;
                if (along > 0f) best = Mathf.Max(best, (Outline(th) + padding) * along);
            }
            return best;
        }
    }

    readonly Camera camera;
    readonly Ray left, right;
    readonly Eye eyeL, eyeR;
    readonly float pad;

    AMDKitchenAidView(Camera camera, Ray left, Ray right, Eye eyeL, Eye eyeR, float pad)
    {
        this.camera = camera;
        this.left = left;
        this.right = right;
        this.eyeL = eyeL;
        this.eyeR = eyeR;
        this.pad = pad;
    }

    internal static bool TryCreate(AMDMaskController mask, out AMDKitchenAidView view)
    {
        view = default;
        if (!mask.TryGetAidView(out Ray left, out Ray right, out float obscuredLeft, out float obscuredRight))
            return false;
        view = new AMDKitchenAidView(mask.xrCamera, left, right,
            new Eye(mask, true, obscuredLeft), new Eye(mask, false, obscuredRight), mask.HardPadDeg);
        return true;
    }

    /// <summary>
    /// How far (deg) an aid must sit from gaze in a view direction to clear every eye that has a blind spot.
    /// With two healthy eyes only the padding is kept.
    /// </summary>
    float Reach(Vector2 direction, float padding)
    {
        if (!eyeL.masked && !eyeR.masked) return padding;
        return Mathf.Max(eyeL.masked ? eyeL.Reach(direction, padding) : 0f,
                         eyeR.masked ? eyeR.Reach(direction, padding) : 0f);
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
        return (!eyeL.masked || SafeForEye(left, centre, extent, 0f, eyeL.core))
            && (!eyeR.masked || SafeForEye(right, centre, extent, 0f, eyeR.core));
    }

    /// <summary>Conservative overlap (full blur envelope). Kept for the existing occlusion_fraction.</summary>
    internal bool IsOccluded(Pose pose, Vector2 size)
        => !SafeSphere(pose.position, size.magnitude * .5f);

    /// <summary>Overlap with the padded outline (core + edge/ring + 1.5 deg), in either eye. Triggers adaptive moves.</summary>
    internal bool OverlapsHard(Pose pose, Vector2 size) => !ClearOfOutline(pose, size, pad);

    /// <summary>Overlap with the irregular core only, in either eye. Logged as core occlusion.</summary>
    internal bool OverlapsCore(Pose pose, Vector2 size) => !ClearOfOutline(pose, size, 0f);

    internal bool IsInFrame(Pose pose, Vector2 size) => FitsPanel(pose.position, pose.rotation, size);

    /// <summary>
    /// Finds the first slot beside the blind spot that clears the padded outline in both eyes and fits
    /// both viewports: below (just under the blind spot's lowest point), right, left, above. The panel's centre sits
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
            float gap = Reach(SlotVector(s), pad);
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
                if (!ClearOfOutline(pose, size, pad) || !FitsPanel(position, pose.rotation, size))
                    continue;
                placement = pose;
                slot = s;
                return true;
            }
        }
        return false;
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
        Quaternion turn = Quaternion.AngleAxis(Reach(Vector2.down, pad) + halfH, sideways);
        Vector3 slotDir = turn * dir;
        return new Pose(head.position + slotDir * distance, Quaternion.LookRotation(slotDir, turn * up));
    }

    /// <summary>True if no point of the panel rectangle lies inside the outline (+ padding, deg) around either eye's gaze.</summary>
    bool ClearOfOutline(Pose pose, Vector2 size, float padding)
        => (!eyeL.masked || ClearForEye(left, eyeL, pose, size, padding))
        && (!eyeR.masked || ClearForEye(right, eyeR, pose, size, padding));

    bool ClearForEye(Ray gaze, Eye eye, Pose pose, Vector2 size, float padding)
    {
        Vector3 normal = pose.rotation * Vector3.forward;
        Vector3 ax = pose.rotation * Vector3.right, ay = pose.rotation * Vector3.up;
        // Gaze ray passing through the panel means the scotoma centre is on it.
        float denom = Vector3.Dot(gaze.direction, normal);
        if (Mathf.Abs(denom) > 1e-5f)
        {
            float t = Vector3.Dot(pose.position - gaze.origin, normal) / denom;
            if (t > 0f)
            {
                Vector3 local = gaze.origin + gaze.direction * t - pose.position;
                if (Mathf.Abs(Vector3.Dot(local, ax)) <= size.x * .5f && Mathf.Abs(Vector3.Dot(local, ay)) <= size.y * .5f)
                    return false;
            }
        }
        // Otherwise the nearest point is on the border: sample it.
        const int perSide = 24;
        for (int i = 0; i <= perSide; i++)
        {
            float u = (i / (float)perSide - .5f);
            if (!PointClear(gaze, eye, pose.position + ax * (u * size.x) + ay * (size.y * .5f), padding)) return false;
            if (!PointClear(gaze, eye, pose.position + ax * (u * size.x) - ay * (size.y * .5f), padding)) return false;
            if (!PointClear(gaze, eye, pose.position + ay * (u * size.y) + ax * (size.x * .5f), padding)) return false;
            if (!PointClear(gaze, eye, pose.position + ay * (u * size.y) - ax * (size.x * .5f), padding)) return false;
        }
        return true;
    }

    /// <summary>
    /// True if the point is outside the outline (+ padding) around this eye's gaze. The direction is
    /// measured in the eye's view the same way the shader does it (tangent-plane offset, x right, y up).
    /// </summary>
    bool PointClear(Ray gaze, Eye eye, Vector3 point, float padding)
    {
        float angle = Vector3.Angle(gaze.direction, point - gaze.origin);
        Quaternion toView = Quaternion.Inverse(camera.transform.rotation);
        Vector3 g = toView * gaze.direction, p = toView * (point - gaze.origin);
        if (g.z <= 1e-4f || p.z <= 1e-4f)
            return angle > eye.Widest + padding;
        float th = Mathf.Atan2(p.y / p.z - g.y / g.z, p.x / p.z - g.x / g.z);
        return angle > eye.Outline(th) + padding;
    }

    bool SafeSphere(Vector3 point, float extent, float margin = 0f)
        => (!eyeL.masked || SafeForEye(left, point, extent, margin, eyeL.obscured))
        && (!eyeR.masked || SafeForEye(right, point, extent, margin, eyeR.obscured));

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
