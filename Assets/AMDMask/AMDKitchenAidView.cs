using UnityEngine;

/// <summary>Places visual aids against the same per-eye fixation and mask envelope as the simulation.</summary>
internal readonly struct AMDKitchenAidView
{
    /// <summary>Slot order beside the blind spot (#20): below first, then right, left, above.</summary>
    internal const int SlotCount = 4;
    internal static readonly string[] SlotNames = { "below", "right", "left", "above" };

    readonly Camera camera;
    readonly Ray left, right;
    readonly float radius, coreRadius, pad, baseRadius;
    readonly Vector4 amplitudes, phases;

    AMDKitchenAidView(Camera camera, Ray left, Ray right, float radius, float coreRadius, float pad,
        float baseRadius, Vector4 amplitudes, Vector4 phases)
    {
        this.camera = camera;
        this.left = left;
        this.right = right;
        this.radius = radius;
        this.coreRadius = coreRadius;
        this.pad = pad;
        this.baseRadius = baseRadius;
        this.amplitudes = amplitudes;
        this.phases = phases;
    }

    internal static bool TryCreate(AMDMaskController mask, out AMDKitchenAidView view)
    {
        view = default;
        if (!mask.TryGetAidView(out Ray left, out Ray right, out float radius))
            return false;
        mask.GetOutline(out float baseRadius, out Vector4 amplitudes, out Vector4 phases);
        view = new AMDKitchenAidView(mask.xrCamera, left, right, radius, mask.CoreRadiusDeg, mask.HardPadDeg,
            baseRadius, amplitudes, phases);
        return true;
    }

    /// <summary>Scotoma core radius (deg) in direction th of the eye's view (0 = right, pi/2 = up), as the shader draws it.</summary>
    float Outline(float th)
        => baseRadius * (1f + amplitudes.x * Mathf.Sin(2f*th + phases.x) + amplitudes.y * Mathf.Sin(3f*th + phases.y)
                            + amplitudes.z * Mathf.Sin(4f*th + phases.z) + amplitudes.w * Mathf.Sin(5f*th + phases.w));

    /// <summary>
    /// How far (deg) the padded outline reaches in a view direction (x right, y up): the largest
    /// (outline + padding) x cos(angle to that direction). For "below" this is the lowest point of the blind spot.
    /// </summary>
    float Reach(Vector2 direction, float padding)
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

    /// <summary>Combined line of sight from the middle of the head.</summary>
    internal Vector3 GazeDirection => (left.direction.normalized + right.direction.normalized).normalized;

    internal bool SafeSegment(Vector3 a, Vector3 b, float thickness)
        => SafeSphere((a+b)*.5f, Vector3.Distance(a,b)*.5f + thickness*.5f);

    /// <summary>Like SafeSegment, but against the core scotoma only (for the core occlusion measure).</summary>
    internal bool SafeSegmentCore(Vector3 a, Vector3 b, float thickness)
    {
        Vector3 centre = (a+b)*.5f;
        float extent = Vector3.Distance(a,b)*.5f + thickness*.5f;
        return SafeForEye(left, centre, extent, 0f, coreRadius) && SafeForEye(right, centre, extent, 0f, coreRadius);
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
        => ClearForEye(left, pose, size, padding) && ClearForEye(right, pose, size, padding);

    bool ClearForEye(Ray gaze, Pose pose, Vector2 size, float padding)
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
            if (!PointClear(gaze, pose.position + ax * (u * size.x) + ay * (size.y * .5f), padding)) return false;
            if (!PointClear(gaze, pose.position + ax * (u * size.x) - ay * (size.y * .5f), padding)) return false;
            if (!PointClear(gaze, pose.position + ay * (u * size.y) + ax * (size.x * .5f), padding)) return false;
            if (!PointClear(gaze, pose.position + ay * (u * size.y) - ax * (size.x * .5f), padding)) return false;
        }
        return true;
    }

    /// <summary>
    /// True if the point is outside the outline (+ padding) around this eye's gaze. The direction is
    /// measured in the eye's view the same way the shader does it (tangent-plane offset, x right, y up).
    /// </summary>
    bool PointClear(Ray gaze, Vector3 point, float padding)
    {
        float angle = Vector3.Angle(gaze.direction, point - gaze.origin);
        Quaternion toView = Quaternion.Inverse(camera.transform.rotation);
        Vector3 g = toView * gaze.direction, p = toView * (point - gaze.origin);
        if (g.z <= 1e-4f || p.z <= 1e-4f)
            return angle > baseRadius * (1f + amplitudes.x + amplitudes.y + amplitudes.z + amplitudes.w) + padding;
        float th = Mathf.Atan2(p.y / p.z - g.y / g.z, p.x / p.z - g.x / g.z);
        return angle > Outline(th) + padding;
    }

    bool SafeSphere(Vector3 point, float extent, float margin = 0f)
        => SafeForEye(left, point, extent, margin, radius) && SafeForEye(right, point, extent, margin, radius);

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
