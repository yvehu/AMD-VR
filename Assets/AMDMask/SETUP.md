# AMD mask: setup

Gaze-locked late dry AMD mask (scotoma with surround-colour fill, distortion ring, blur ring).
It runs as a full-screen pass on each eye's finished image.

| File | What it does |
| --- | --- |
| `AMDGazeMask.shader` | The per-pixel mask (URP full-screen pass) |
| `AMDMaskController.cs` | Every frame, sends the shader each eye's gaze and the settings |
| `IGazeSource.cs` | The one interface everything asks for gaze: a left and a right ray, plus whether they were measured per eye |
| `AutoGazeSource.cs` | Uses the headset's gaze when a headset is running, the mouse otherwise |
| `OpenXRGazeSource.cs` | Combined (one-ray) gaze from OpenXR eye tracking, the same reading as `GazeHelloWorld` |
| `MouseGazeSource.cs` | Editor fallback: the mouse is where you look |

Not run on a headset yet.

## How per-eye works

- **Per-eye source** (an Omnicept or Quest Pro source, still to be written): each eye's patch follows that eye's own line of sight. This is the intended mode.
- **Combined source** (`OpenXRGazeSource`, `MouseGazeSource`): only one ray exists, so the controller finds where it lands in the scene and centres each eye's patch on that point. This is a fallback, and it needs colliders on whatever you look at.

The controller's **Per Eye Active** box (under Debug) shows which mode is running. **Force Combined Gaze** switches a per-eye source to the fallback, so you can compare the two.

## 1. Material

In the Project window, right-click `AMDGazeMask.shader` → **Create → Material**. Name it `AMDGazeMask` and keep it in this folder. You don't need to set anything on it: the controller sends all values as global shader properties.

## 2. Renderer feature (shared settings: tell Yve first)

The project has two URP renderers in `Assets/Settings/Project Configuration/`:

- `Android Preset`: used for Quest standalone builds
- `Standalone Preset`: used on the PC (Link, Omnicept)

On **both**: select it → **Add Renderer Feature → Full Screen Pass Renderer Feature**, then set:

- **Pass Material:** `AMDGazeMask`
- **Injection Point:** After Rendering Post Processing
- **Requirements:** Color (this gives the shader the finished image)

If you see a warning about Tile-Only Mode, untick **Tile-Only Mode** on that renderer. The mask has to read the finished frame, which Tile-Only Mode never copies out.

Scenes without an `AMDMaskController` are unaffected: the mask defaults to Off and the image passes straight through.

## 3. Test scene objects

In `AMDMaskTest` (your copy of `GazeHelloWorld`):

1. **Gaze** (empty object): add `AutoGazeSource`.
2. **OpenXR Gaze** (empty child of Gaze): add `OpenXRGazeSource`. Set Tracking Space to XR Origin → **Camera Offset**.
3. **Mouse Gaze** (empty child of Gaze): add `MouseGazeSource`. Set Cam to **Main Camera**.
4. Back on **Gaze**: drag **OpenXR Gaze** into AutoGazeSource's **Headset** slot, and **Mouse Gaze** into its **Mouse** slot.
5. **AMD Mask** (empty object): add `AMDMaskController`.
   - **XR Camera:** Main Camera
   - **Gaze Source:** the **Gaze** object
   - Tick **Show Gaze Cross**

Each gaze script goes on its own object so that dragging an object into a slot picks the right component.

## 4. Check it

- **Laptop:** press Play. The cross and patch follow your mouse. Press **M** to cycle the modes.
- **Headset:** the cross should sit where you look. If it moves the wrong way vertically, tick **Flip Y**. **B** on the right controller cycles Off → gaze-locked → head-locked → NEI-style.
- **Per-eye check:** look at a near target (about 0.5 m) and a far one (about 3 m), closing one eye at a time. Each eye's cross should sit on the target.
- **Leak check:** put a word 1° tall (about 3.5 cm at 2 m) inside the scotoma. No letter should be readable.
- **Standalone Quest builds** need **Eye Gaze Interaction Profile** turned on under **Project Settings → XR Plug-in Management → OpenXR → Android** tab. It's currently on only for the PC tab.

## 5. Commit

Commit everything in `Assets/AMDMask/` (including the `.meta` files Unity creates), `Assets/Scenes/AMDMaskTest.unity` (and its `.meta`), and the two renderer presets. Push to the `amd-mask` branch and open a pull request.
