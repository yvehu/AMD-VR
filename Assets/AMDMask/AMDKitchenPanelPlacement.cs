using UnityEngine;

/// <summary>
/// Keeps the magnifier panel beside the blind spot (#20, #28).
///   Fixed:    world-locked at the pose chosen when help opened.
///   Adaptive: same start; after 0.30 s of overlap with the hard clearance radius (or leaving the view)
///             it moves to the first free slot around the current gaze, with a 0.8 s cooldown and no
///             return to the slot it just left within 1 s.
///   Follow:   re-targets the slot around the current gaze every frame and eases toward it
///             (time constant 0.12 s), so it stays next to the blind spot without jitter.
/// All slots sit at the same distance from the head, so the panel keeps its angular size.
/// </summary>
internal sealed class AMDKitchenPanelPlacement
{
    internal const float HoldSeconds = .30f;
    internal const float TravelSeconds = .20f;
    internal const float CooldownSeconds = .80f;
    internal const float NoReturnSeconds = 1f;
    internal const float FollowTimeConstant = .12f;

    Pose from, destination;
    float obstructedFor, travelTime, cooldown, sinceMove = 99f;
    bool moving;
    int slot = -1, previousSlot = -1;

    /// <summary>Overlap with the conservative (full blur) envelope, for occlusion_fraction.</summary>
    internal bool Occluded { get; private set; }
    /// <summary>Overlap with the core scotoma only, for core_occlusion_fraction.</summary>
    internal bool OccludedCore { get; private set; }
    internal bool InFrame { get; private set; }
    internal int Slot => slot;

    internal void Reset()
    {
        moving = false;
        cooldown = travelTime = obstructedFor = 0f;
        sinceMove = 99f;
        slot = previousSlot = -1;
        Occluded = OccludedCore = InFrame = false;
    }

    /// <summary>Call when help opens at a chosen slot.</summary>
    internal void Begin(int startSlot)
    {
        Reset();
        slot = startSlot;
    }

    internal void BreakObservation() => obstructedFor = 0f;

    /// <summary>Fixed and Adaptive. Returns true on the frame a move starts, with its end points.</summary>
    internal bool Tick(Transform panel, Pose anchor, Vector2 size, float distance, AMDKitchenAidView view,
        bool adaptive, float delta, out Vector3 moveFrom, out Vector3 moveTo)
    {
        moveFrom = moveTo = default;
        bool moveStarted = false;
        if (!panel.gameObject.activeSelf)
        {
            panel.SetPositionAndRotation(anchor.position, anchor.rotation);
            panel.gameObject.SetActive(true);
        }

        var current = new Pose(panel.position, panel.rotation);
        cooldown = Mathf.Max(0f, cooldown - delta);
        sinceMove += delta;
        if (adaptive && !moving && cooldown <= 0f)
        {
            bool obstructed = view.OverlapsHard(current, size) || !view.IsInFrame(current, size);
            obstructedFor = obstructed ? obstructedFor + delta : 0f;
            int avoid = sinceMove < NoReturnSeconds ? previousSlot : -1;
            if (obstructedFor >= HoldSeconds
                && view.TryBesideScotoma(view.GazeDirection, size, distance, -1, avoid, out destination, out int next))
            {
                from = current;
                moving = moveStarted = true;
                cooldown = CooldownSeconds;
                travelTime = obstructedFor = 0f;
                previousSlot = slot;
                slot = next;
                sinceMove = 0f;
                moveFrom = from.position;
                moveTo = destination.position;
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

        Measure(view, current, size);
        return moveStarted;
    }

    /// <summary>Follow. Returns true on the frame the panel switches to a different slot.</summary>
    internal bool TickFollow(Transform panel, Vector2 size, float distance, AMDKitchenAidView view, float delta,
        out Vector3 moveFrom, out Vector3 moveTo)
    {
        moveFrom = moveTo = default;
        bool switched = false;
        if (view.TryBesideScotoma(view.GazeDirection, size, distance, slot, -1, out var target, out int next))
        {
            if (!panel.gameObject.activeSelf)
            {
                panel.SetPositionAndRotation(target.position, target.rotation);
                panel.gameObject.SetActive(true);
            }
            else
            {
                float k = 1f - Mathf.Exp(-delta / FollowTimeConstant);
                panel.SetPositionAndRotation(Vector3.Lerp(panel.position, target.position, k),
                    Quaternion.Slerp(panel.rotation, target.rotation, k));
            }
            if (slot >= 0 && next != slot)
            {
                switched = true;
                moveFrom = panel.position;
                moveTo = target.position;
            }
            slot = next;
        }
        Measure(view, new Pose(panel.position, panel.rotation), size);
        return switched;
    }

    void Measure(AMDKitchenAidView view, Pose current, Vector2 size)
    {
        InFrame = view.IsInFrame(current, size);
        Occluded = view.IsOccluded(current, size);
        OccludedCore = view.OverlapsCore(current, size);
    }
}
