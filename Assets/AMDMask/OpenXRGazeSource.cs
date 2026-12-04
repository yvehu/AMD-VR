using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.XR.OpenXR.Features.Interactions;

/// <summary>
/// Combined (one-ray) gaze from the OpenXR Eye Gaze Interaction profile.
/// This is the gaze reading from Yve's GazeHelloWorld, without the wall raycast.
/// It does NOT give each eye separately (perEye = false); the mask then falls back to
/// centring each eye's patch on where this ray lands. Per-eye sources for the Omnicept
/// and Quest Pro replace this once they exist.
/// </summary>
public sealed class OpenXRGazeSource : MonoBehaviour, IGazeSource
{
    [Tooltip("XR Origin > Camera Offset: the same object GazeHelloWorld uses as Tracking Space.")]
    [SerializeField] private Transform trackingSpace;

    private const int PositionAndRotation = 3;

    public bool TryGetGaze(out Ray left, out Ray right, out bool perEye)
    {
        left = right = default(Ray);
        perEye = false;

        var eyes = InputSystem.GetDevice<EyeGazeInteraction.EyeGazeDevice>();
        if (eyes == null)
            return false;

        // Same validity checks as GazeHelloWorld.
        var tracked = eyes.TryGetChildControl<ButtonControl>("istracked");
        var pose = eyes.pose.ReadValue();
        if (tracked == null || !tracked.isPressed ||
            ((int)pose.trackingState & PositionAndRotation) != PositionAndRotation)
            return false;

        left = right = new Ray(
            trackingSpace.TransformPoint(pose.position),
            trackingSpace.TransformDirection(pose.rotation * Vector3.forward));
        return true;
    }
}
