using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Editor fallback with no headset: wherever the mouse points is where you "look".
/// One ray for both eyes (perEye = false).
/// </summary>
public sealed class MouseGazeSource : MonoBehaviour, IGazeSource
{
    public Camera cam;

    internal delegate bool ScreenRay(Vector2 screen, out Ray ray);
    /// <summary>Optional: maps a screen position to a gaze ray, for when the view is shown inside a panel.</summary>
    internal ScreenRay screenToRay;

    public bool TryGetGaze(out Ray left, out Ray right, out bool perEye)
    {
        left = right = default(Ray);
        perEye = false;
        if (cam == null || Mouse.current == null)
            return false;

        Vector2 screen = Mouse.current.position.ReadValue();
        if (screenToRay != null && screenToRay(screen, out Ray mapped))
        {
            left = right = mapped;
            return true;
        }
        left = right = cam.ScreenPointToRay(screen);
        return true;
    }
}
