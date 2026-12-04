using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Editor fallback with no headset: wherever the mouse points is where you "look".
/// One ray for both eyes (perEye = false).
/// </summary>
public sealed class MouseGazeSource : MonoBehaviour, IGazeSource
{
    public Camera cam;

    public bool TryGetGaze(out Ray left, out Ray right, out bool perEye)
    {
        left = right = default(Ray);
        perEye = false;
        if (cam == null || Mouse.current == null)
            return false;

        left = right = cam.ScreenPointToRay(Mouse.current.position.ReadValue());
        return true;
    }
}
