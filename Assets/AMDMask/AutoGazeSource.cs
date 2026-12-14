using UnityEngine;
using UnityEngine.XR;

/// <summary>
/// Uses the headset's gaze source when a headset is running, and the mouse otherwise,
/// so the same scene works on the headset and on a laptop without changing any slots.
/// </summary>
public sealed class AutoGazeSource : MonoBehaviour, IGazeSource
{
    [Tooltip("The headset gaze source (OpenXRGazeSource now; a per-eye source later).")]
    public MonoBehaviour headset;
    public MouseGazeSource mouse;

    IGazeSource headsetSource;
#if UNITY_EDITOR
    internal bool UseMouseInEditor { get; set; }
#endif

    void OnEnable()
    {
        headsetSource = headset as IGazeSource;
        if (headset != null && headsetSource == null)
            Debug.LogError("[AutoGazeSource] Headset slot doesn't implement IGazeSource.", this);
    }

    public bool TryGetGaze(out Ray left, out Ray right, out bool perEye)
    {
        bool useHeadset = XRSettings.isDeviceActive;
#if UNITY_EDITOR
        useHeadset &= !UseMouseInEditor;
#endif
        if (useHeadset && headsetSource != null)
            return headsetSource.TryGetGaze(out left, out right, out perEye);

        if (mouse != null)
            return mouse.TryGetGaze(out left, out right, out perEye);

        left = right = default(Ray);
        perEye = false;
        return false;
    }
}
