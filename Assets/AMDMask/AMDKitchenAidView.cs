using UnityEngine;

/// <summary>Places visual aids against the same per-eye fixation and mask envelope as the simulation.</summary>
internal readonly struct AMDKitchenAidView
{
    const float RelocationMargin = 1.2f;
    static readonly Vector2[] CandidateOffsets =
    {
        new(0,-.34f), new(-.30f,0), new(.30f,0), new(0,.34f),
    };

    readonly Camera camera;
    readonly Ray left, right;
    readonly float radius;

    AMDKitchenAidView(Camera camera, Ray left, Ray right, float radius)
    {
        this.camera = camera;
        this.left = left;
        this.right = right;
        this.radius = radius;
    }

    internal static bool TryCreate(AMDMaskController mask, out AMDKitchenAidView view)
    {
        view = default;
        if (!mask.TryGetAidView(out Ray left, out Ray right, out float radius))
            return false;
        view = new AMDKitchenAidView(mask.xrCamera, left, right, radius);
        return true;
    }

    internal bool SafeSegment(Vector3 a, Vector3 b, float thickness)
        => SafeSphere((a+b)*.5f, Vector3.Distance(a,b)*.5f + thickness*.5f);

    internal bool IsOccluded(Pose pose, Vector2 size)
        => !SafeSphere(pose.position, size.magnitude * .5f);

    internal bool IsInFrame(Pose pose, Vector2 size) => FitsPanel(pose.position, pose.rotation, size);

    internal Pose ReadingAnchorBelow(Vector3 label, Vector2 size)
    {
        Vector3 target = camera.WorldToViewportPoint(label);
        float depth = Mathf.Clamp(target.z * .72f, .80f, 1.45f);
        Pose best = default;
        // Start well below the label. Bring the anchor nearer the label only if needed to fit both eyes.
        for (int step = 0; step < 5; step++)
        {
            float drop = .26f - step * .04f;
            Vector3 position = camera.ViewportToWorldPoint(new Vector3(
                Mathf.Clamp(target.x, .2f, .8f), Mathf.Clamp(target.y - drop, .12f, .88f), depth));
            best = new Pose(position, Quaternion.LookRotation(position - camera.transform.position, camera.transform.up));
            if (FitsPanel(best.position, best.rotation, size))
                break;
        }
        return best;
    }

    internal bool TryFindPlacement(Vector3 anchor, Vector2 size, out Pose placement)
    {
        placement = default;
        Vector3 relative = camera.WorldToViewportPoint(anchor);
        if (relative.z <= 0f)
            return false;
        float depth = Mathf.Max(relative.z, size.x * 2.6f, .9f);
        float extent = size.magnitude * .5f;
        foreach (Vector2 offset in CandidateOffsets)
        {
            Vector3 position = camera.ViewportToWorldPoint(new Vector3(relative.x + offset.x, relative.y + offset.y, depth));
            var rotation = Quaternion.LookRotation(position - camera.transform.position, camera.transform.up);
            if (!SafeSphere(position, extent, RelocationMargin) || !FitsPanel(position, rotation, size))
                continue;
            placement = new Pose(position, rotation);
            return true;
        }
        return false;
    }

    bool SafeSphere(Vector3 point, float extent, float margin = 0f)
        => SafeForEye(left, point, extent, margin) && SafeForEye(right, point, extent, margin);

    bool SafeForEye(Ray gaze, Vector3 point, float extent, float margin)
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
