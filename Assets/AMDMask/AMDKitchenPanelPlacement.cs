using UnityEngine;

/// <summary>Maintains a stable world-space reading aid until a sustained overlap warrants moving it.</summary>
internal sealed class AMDKitchenPanelPlacement
{
    internal const float HoldSeconds = .30f;
    internal const float TravelSeconds = .20f;

    Pose from, destination;
    float obstructedFor, travelTime, cooldown;
    bool moving;
    internal bool Occluded { get; private set; }
    internal bool InFrame { get; private set; }

    internal void Reset()
    {
        moving = false;
        cooldown = travelTime = obstructedFor = 0f;
        Occluded = InFrame = false;
    }

    internal void BreakObservation() => obstructedFor = 0f;

    internal bool Tick(Transform panel, Pose anchor, Vector2 size, AMDKitchenAidView view, bool adaptive, float delta)
    {
        bool moveStarted = false;
        if (!panel.gameObject.activeSelf)
        {
            panel.SetPositionAndRotation(anchor.position, anchor.rotation);
            panel.gameObject.SetActive(true);
        }

        var current = new Pose(panel.position, panel.rotation);
        cooldown = Mathf.Max(0f, cooldown - delta);
        if (adaptive && !moving && cooldown <= 0f)
        {
            bool obstructed = view.IsOccluded(current, size) || !view.IsInFrame(current, size);
            obstructedFor = obstructed ? obstructedFor + delta : 0f;
            if (obstructedFor >= HoldSeconds && view.TryFindPlacement(anchor.position, size, out destination))
            {
                from = current;
                moving = moveStarted = true;
                cooldown = .50f;
                travelTime = obstructedFor = 0f;
            }
        }
        if (moving)
        {
            travelTime += delta;
            float t = Mathf.SmoothStep(0f, 1f, travelTime / TravelSeconds);
            current = new Pose(Vector3.Lerp(from.position, destination.position, t),
                Quaternion.Slerp(from.rotation, destination.rotation, t));
            panel.SetPositionAndRotation(current.position, current.rotation);
            moving = travelTime < TravelSeconds;
        }

        InFrame = view.IsInFrame(current, size);
        Occluded = view.IsOccluded(current, size);
        return moveStarted;
    }
}
