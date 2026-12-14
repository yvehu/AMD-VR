# AMD-VR

Gaze-contingent simulation of central vision loss with a controller-triggered reading aid.
COMS E6173 (Columbia University), Yve Hu & Sheng Bai.

## AMDKitchen review

Open **Assets → Scenes → AMDKitchen** and enter Play Mode with the HP headset connected. In Edit Mode, the Scene view automatically shows the read-only **AMD Kitchen (Scene Preview)**. Select it in the Hierarchy and press **F** to frame the room. **Window → XR → Refresh AMD Kitchen Scene Preview** rebuilds the preview. The interactive room is created in Play Mode. The original **AMDReadingDemo** remains available for the earlier walkthrough.

### Headset controls

| Input | Action |
| --- | --- |
| **Y / B** | Open or close the in-headset menu |
| **Right stick** | In the menu, move up/down to highlight an option. In the room, move left/right to turn, or up/down to zoom while the magnifier is open. |
| **X / A** | Confirm a menu option, or show/close help for the current task in the aided condition |
| **Side grip** | Hold to grab. Release over the tray, or aim at the tray and release to place the package. |

Stand on the mat. The pantry is in front, the reading counter is to the right, and the controller guide and Amsler grid are to the left.

### Run the demo

Open the menu and confirm **Vision** to cycle through **Normal vision**, **AMD without aids**, and **AMD with aids**. Choose **Start pantry search**, **Start bottle reading**, or **Start reading card**. A task starts when the menu closes. While the menu is open, the mask is paused and the task timer excludes the menu time. Opening the menu dismisses active aids.

- **Pantry search.** Find the named package and place it on the tray. The drop is scored automatically. **X / A** requests corner markers in the aided condition.
- **Bottle reading.** Turn the dose label toward you. Look near the label and press **X / A** for help. In the menu, set **Dose answer** and select **Submit reading answer**.
- **Reading card.** Read from the largest row downward. Look near a row and press **X / A** for help. In the menu, set **Last readable row** and submit it as a self-report. Zero means no row was readable.
- **Replay task prompt** repeats the prompt. **Reset items** puts packages back. **Repeat last task** restores the same task and content for comparison. New pantry trials shuffle shelf positions and rotate targets. New reading trials rotate the text while retaining the same sizes.
- **Reading aids** cycles both aids, magnifier only, or read aloud only. **Placement** switches between **Fixed** and **Adaptive**. Adaptive reading panels stay at their world-space position until mask overlap or an out-of-view status persists for 300 ms. They then move over 200 ms to a clear position above, below, left, or right. The new position stays put until another sustained obstruction. **Automatic hints** toggles gaze-based offers independently. **Blind spot diameter** cycles 5°, 10° and 15°. Changing a condition or an aid setting ends the current trial. Use **Repeat last task** to try the new setting on the same target.

Reading selects the nearest eligible label or card row within 15° of estimated gaze. Both reading aids use the same selected text. Automatic hints can show corner markers after about eight seconds of valid search gaze or offer magnification after about three seconds near the same label. Hold the trigger, target, mask diameter and magnification constant when comparing placement.

Open **Window → XR → AMD Eye Comparison Preview** to capture desktop footage. Turn off **Gizmos** for Scene view screenshots. Trial and gaze CSVs appear in **Application.persistentDataPath/logs**.

### Technical validation

After headset calibration, choose **Check eye tracking** in the menu. Press **Y / B** to stop early. Keep the headset fit and corrective lenses consistent within a run. The nine amber targets cover ±10° horizontally and ±8° vertically. The fixation CSV reports valid frame counts and the mean and median angular errors over the final 0.85 s of each two-second target. It also reports the time from the Unity target update to the first gaze entry within 2.5° that stays there for at least 100 ms. That interval includes human response and runtime effects. To report eye-tracker or motion-to-photon latency for [issue #3](https://github.com/yvehu/AMD-VR/issues/3), measure eye motion and the output on a synchronized external timebase. Record the headset, runtime, calibration, wearing setup and revision with the data.

For a technical walkthrough, practice on a separate target, rotate condition order between runs, and use new targets and text forms. Report completion time, wrong choices and the last correctly read row. Reading form, shelf position and aid settings should accompany every result. Use **Repeat last task** for footage with identical content or a matched demonstration, and keep those repetitions out of estimates affected by learning. The project records no completed participant evaluation.\n\n### Record a placement comparison

- In **AMDKitchen**, turn off automatic hints, use **Magnifier** alone at **2×**, and keep the default **10°** core. Start the card or bottle task and request the magnifier with **X / A**.
- In **Fixed**, look near the target and then shift your eyes onto the magnifier. The spectator's **Simulated view** displays a red outline for the conservative mask envelope and a red panel border for overlap. A clear panel border is green. These indicators are desktop-only.
- Change **Placement** to **Adaptive**, choose **Repeat last task**, and repeat the same gaze sequence. Keep the magnifier open through the measured interval. Record the annotated preview for the placement comparison. Use **Save simulated view** to export unannotated PNGs. For the paper teaser, save three matching frames with normal vision, AMD without aids, and AMD with the magnifier.
- Compare rows whose **panel_gaze_source** is **headset**. Divide **panel_occluded_s** by (**panel_tracked_s** minus **panel_out_of_view_s**) for the in-frame overlap rate. Report out-of-view time separately. Divide **panel_relocations** by **panel_tracked_s** and multiply by 60 for relocations per tracked minute. The overlap rate tracks the simulated geometric envelope. Reading success is a separate outcome.

## Original reading demo

1. Open the Unity project in **6000.3.10f1** (Unity 6.3 LTS), using URP, OpenXR, and XR Interaction Toolkit.
2. On the lab PC, start SteamVR and Oasis for the **HP Reverb G2 Omnicept**. The lab setup uses HP Omnicept Runtime 1.14 for eye tracking. Check eye-gaze calibration and the Standalone OpenXR **Eye Gaze Interaction Profile**.
3. Open **Assets → Scenes → AMDReadingDemo**, then enter Play Mode. Start from the floor marker, facing the two labels. The **right trigger** cycles between the pantry, the controller guide on the left wall, and the reading counter. Use the **left stick** to walk slowly and the **right stick** to turn in 30-degree steps. Movement pauses while aid settings are open. The board stays clear while AMD simulation is active.
4. Press **Y / B** to switch between normal vision and simulated AMD. Click either thumbstick to open the controller settings. Move the stick up or down to select an aid, press **X / A** to toggle it, and press **Y / B** or click the stick again to close. The settings menu pauses the mask while open and restores the previous condition on close.
5. With AMD active, look at a label and press **X / A** to activate the selected aid combination. **2× magnifier** opens a fixed copy below the label. **Corner markers** gently pulse for two cycles and then stay visible. **Read aloud** plays the label's prerecorded content once. Press **X / A** again to close the active aids, then select another label.
6. The station in front has the word list and vitamin label. The supplies station to the right has tea and oats cartons. Both use the same gaze selection and aid controls on the fixed labels. To inspect the small vitamin carton on the tray at the supplies counter, point a controller at it and hold the side grip. Turn your wrist to find the serving size on the back. Release the grip above the clear center of the reading counter to set the carton down. Releasing it elsewhere returns it to the pantry tray. The **left trigger** returns the carton to the tray from anywhere, even while it is held. Use **AMDMaskTest** separately for gaze and binocular alignment diagnostics. The reading demo targets the HP lab path. Quest Pro standalone verification is tracked separately.

The V1 preset applies the same settings to both eyes. Its nominal central scotoma is **10° in diameter**, with a **1° edge transition** and a **10° outer blur radius**. All four products use predefined scene text and offline synthetic speech clips. The room uses custom scene geometry, URP lighting, and project materials. All in-project instructions, task prompts, menus, and labels use English. The full V1 effect still applies to the magnifier and pulse.

## Capture a walkthrough

Open **Window → XR → AMD Eye Comparison Preview** while the scene is running. The windows show the tracked gaze marker, the diagnostic mask overlay, and the simulated view from a shared recording camera.

- Record the same label and starting position in **Normal vision → Simulated AMD → Simulated AMD + one aid**. Open the aid menu to show a second aid on its own and one combination. Select another label in the supplies station to show that the aids follow the chosen object.
- Use **Save simulated view** for a full-size 960 × 540 PNG without the editor interface. **Save comparison figure** exports the three synchronized diagnostic panels as a 2880 × 540 PNG.
- Record the Git commit, headset, and preset with the footage. For a team technical check, note whether both labels open, whether magnified text is readable, and any gaze or controller failures.

## Short-paper framing

**Positioning.** AMD-VR is an eye-tracked VR demonstration of assistance for simulated central vision loss associated with age-related macular degeneration (AMD). Unity supplies object identity and label text, and the simulator supplies the mask geometry and its estimated location. In a physical AR system, obtaining those inputs would require separate object recognition and visual-field estimation.

- **RQ1.** How do task-specific aids affect pantry search and label reading under simulated central vision loss? For reading, how do magnification and read aloud compare when tested independently with matched text sizes?
- **RQ2.** When the aid and trigger are held constant, how does fixed versus scotoma-aware placement affect visual aid clearance, visibility and task performance?

| Aid | Modality | Placement | Trigger | Function |
| --- | --- | --- | --- | --- |
| Corner markers | Vision | Item corners, fixed or moved outside the simulated mask | Help button or timed search hint | Localize a requested item |
| Magnifier | Vision | Fixed window or a window repositioned outside the simulated mask | Help button, optionally preceded by a gaze-based offer | Enlarge and relocate selected text |
| Read aloud | Hearing | N/A | Help button | Speak the same selected text |

The implementation contribution is using the simulated mask as a placement constraint and providing a fixed-placement baseline for the same aid. The technical walkthrough can show mask clearance and inspect tracking limits. Claims about task performance or clinical benefit require separate evidence.

[SeeingVR](https://www.microsoft.com/en-us/research/project/seeingvr/overview/) covers established magnification and speech aids. [CueSee](https://3dvar.com/Zhao2016CueSee.pdf) informs the pantry search task, and [ForeSee](https://assets15.sigaccess.org/acceptedPapers/114.html) informs the separate magnification window. [XREye](https://www.cg.tuwien.ac.at/research/publications/2020/kroesl-2020-XREye/) provides related context for gaze-contingent visual impairment simulation. The Kitchen presets (5°, 10°, and 15° nominal core diameters) are engineering settings. Record any expert feedback and its provenance before using it to justify a setting.

The Amsler grid serves as an illustration. Future work includes importing independently mapped visual fields and studying personalized placement. The simulation does not model long-term adaptation such as use of a preferred retinal locus, perceptual filling-in, or a separate contrast-sensitivity loss model.\n