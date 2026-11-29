# AMD-VR

Eye-tracked VR simulation of age-related macular degeneration (AMD) and assistive techniques.
COMS E6173 (Columbia University), Yve Hu & Sheng Bai.

## Requirements

- Unity **6000.3.10f1** (Unity 6.3 LTS). Use this exact version.
- Template: Unity VR (URP, OpenXR, XR Interaction Toolkit).

## Headsets

- **HP Reverb G2 Omnicept** (lab PC TULLY): SteamVR + Oasis, with HP Omnicept Runtime 1.14 for eye tracking.
- **Meta Quest Pro**: Meta XR / OpenXR eye gaze.

## Getting started

1. Clone this repo.
2. Add the project folder in Unity Hub and open it with `6000.3.10f1`.
3. Open `Assets/Scenes/SampleScene.unity`.
4. For eye tracking, confirm that **Eye Gaze Interaction Profile** is enabled for your target platform in **Project Settings → XR Plug-in Management → OpenXR**.
