using UnityEngine;

/// <summary>
/// The one place gaze comes from. The mask (and later the magnifier, task and logger)
/// ask an IGazeSource instead of reading an eye tracker directly, so the Omnicept,
/// the Quest Pro or the mouse can be swapped without touching anything else.
/// </summary>
public interface IGazeSource
{
    /// <summary>
    /// World-space gaze for each eye: origin at that eye, direction of that eye's line of sight.
    /// perEye is true when the tracker measured each eye separately. It's false when the
    /// source only has one combined ray (OpenXR eye gaze profile, mouse); then left and
    /// right are both that combined ray.
    /// Returns false when gaze isn't valid this frame (blink, lost tracking, low confidence).
    /// </summary>
    bool TryGetGaze(out Ray left, out Ray right, out bool perEye);
}
