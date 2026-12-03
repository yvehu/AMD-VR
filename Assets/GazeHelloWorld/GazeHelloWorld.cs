using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.XR.OpenXR.Features.Interactions;

public sealed class GazeHelloWorld : MonoBehaviour
{
    [SerializeField] private Transform trackingSpace;
    [SerializeField] private Collider targetWall;
    [SerializeField] private Transform marker;

    private const int PositionAndRotation = 3;
    private string previousStatus;

    private void LateUpdate()
    {
        var eyes = InputSystem.GetDevice<EyeGazeInteraction.EyeGazeDevice>();
        if (eyes == null)
        {
            SetMarkerState(false, "Waiting for the OpenXR eye gaze device.");
            return;
        }

        // The device-level flag is a single bit. The nested pose flag can be
        // exposed as a normalized byte, which PoseControl may read as false.
        var tracked = eyes.TryGetChildControl<ButtonControl>("istracked");
        var pose = eyes.pose.ReadValue();
        if (tracked == null || !tracked.isPressed ||
            ((int)pose.trackingState & PositionAndRotation) != PositionAndRotation)
        {
            SetMarkerState(false, "Waiting for valid eye gaze.");
            return;
        }

        var gaze = new Ray(
            trackingSpace.TransformPoint(pose.position),
            trackingSpace.TransformDirection(pose.rotation * Vector3.forward));

        if (!targetWall.Raycast(gaze, out var hit, 20f))
        {
            SetMarkerState(false, "Valid eye gaze, but the ray missed the wall.");
            return;
        }

        marker.position = hit.point + hit.normal * 0.024f;
        SetMarkerState(true, "Valid eye gaze hit the wall. Red marker visible.");
    }

    private void SetMarkerState(bool visible, string status)
    {
        if (marker.gameObject.activeSelf != visible)
            marker.gameObject.SetActive(visible);

        if (status == previousStatus)
            return;

        previousStatus = status;
        Debug.Log($"[GazeHelloWorld] {status}", this);
    }
}
