# AMD-VR

An eye-tracked VR kitchen that simulates the central blind spot (scotoma) of age-related macular degeneration, with two everyday tasks (find a package, read a pill bottle) and visual and speech aids placed fixed, adaptive, or beside the blind spot.
COMS E6173 (Columbia University), Yve Hu & Sheng Bai.

Demo video: https://youtu.be/DvL7eQr2N3o

## AMDKitchen review

Open **Assets → Scenes → AMDKitchen** and enter Play Mode with the HP headset connected. In Edit Mode, the Scene view automatically shows the read-only **AMD Kitchen (Scene Preview)**. Select it in the Hierarchy and press **F** to frame the room. **Window → XR → Refresh AMD Kitchen Scene Preview** rebuilds the preview. The interactive room is created in Play Mode. The original **AMDReadingDemo** remains available for the earlier walkthrough.

### Before each wearer

1. Fit the headset and run HP/Tobii calibration through Oasis for this wearer.
2. Enter the participant ID and mark **HP eye calibration done for this person**. Changing the ID resets this reminder. It never blocks a demo.
3. Select **Check eye accuracy** for the nine-point measurement. It measures gaze error and does not calibrate the headset.
4. Choose **AMD without help**, **Central**, **Same**, then press **L** for Free look. On desktop without a headset, use the mouse over the preview and leave the calibration box unchecked.

### Opening 30 seconds

Start with the preview visible and operator overlays off. Keep the head still and look from the shelf to the counter. Press **V** twice to compare normal vision and AMD, then use **[** and **]** or drag the size slider. **Esc** exits. Starting a round also exits Free look. **O** toggles desktop diagnostics.

The slider runs from 2 to 25 degrees in half-degree steps. Brackets step by one degree. For different eyes select the eye to edit. Healthy is a separate preset. For central spots the outer blur radius is half the diameter plus five degrees. Multi-spot layouts retain their own fade around each spot.

The session CSV records the starting mask settings. Mid-round changes go into the events CSV with time, trial ID, parameter, eye and value. For example, shape_left records the shape number, bumpiness_both records irregularity and warp_right records distortion strength. Rounds with live mask changes are skipped by the automatic paired timing summary.

### Run a kitchen round

In the desktop Game view, enter a participant ID, choose **Find a package** or **Read the bottle**, select **Vision** and a blind spot diameter, then click **Start round**. The headset waits until the operator starts. During an AMD round, click Bumpiness, Shape or Warp to cycle through the settings without restarting. With Different eyes, select the eye to edit first. Healthy eyes have no active mask. Size, desktop view and overlays also remain adjustable.

| Vision | Find | Read |
| --- | --- | --- |
| Normal vision or AMD no aid | No aid | No aid |
| Visual aid / Fixed mode | Corner markers | Magnifier |
| Visual aid / Adaptive mode | Repositioned corner markers | Repositioned magnifier |
| Visual aid / Beside the blind spot | Magnifier that follows gaze | Magnifier that follows gaze |
| Speech aid / Read aloud | Look at a package and press X/A | Look at the bottle and press X/A |

Use **X / A** for help in the headset. Sound takes one gaze sample per press (desktop: H with the mouse over the preview). It plays a prerecorded name or dose only if the first object hit is a package in Find or the bottle in Read. Press again to repeat. Controller aim still selects numbered answer buttons. **B / Y** toggles the extra lens in fixed or adaptive Find and otherwise plays a quiet tick. The operator can click **Replay prompt** or **Stop round**.

- **Find** at the front pantry. Hold the side grip on the requested item, look at the tray or its DROP HERE sign, then release the grip when the rim turns white. Gaze has no dwell delay and a 100 ms grace period. Pointing the controller or physically moving the item over the tray also works. A correct delivery ends the round immediately. Wrong submissions return to the shelf and count as errors. The pantry round ends after 90 seconds. Timeouts and voluntary exits have distinct CSV outcomes.
- **Read** at the right counter. Hold the side grip to pick up the bottle and turn it to inspect the back label. Release to put it back on the counter. Read the daily tablet count, point the right controller at one of four numbered tablet buttons, and squeeze the right trigger. The button under the right ray lifts, grows slightly and turns yellow. Its number and tablet icons move together. The headset previews the tablet count before submission. Move off the button to clear the preview. The first valid trigger press ends the round and shows the chosen count with the result. Push the right stick left/right to turn. With the magnifier open, push up/down to step through 2×, 3× and 4× (the range is set by **Min Zoom** / **Max Zoom** on AMDKitchenStudy). Each round starts at the minimum and records the peak magnification used.
- **Magnifier.** The magnifier is a live camera view, not a copy of the label text: a second camera renders the scene with the mask switched off and shows it magnified, so it only ever shows what is actually in view. The window opens at up to 36° × 18° (scaled down on opening if necessary to fit the view) at a constant 1.0 m from the head and opens beside the blind spot: directly below it (just under the lowest point of the irregular outline, padded by the wider of the soft edge and the distortion ring plus 1.5° for gaze error), otherwise right, left or above, in the first slot that is clear in both eyes and fits both viewports. With fixed or adaptive help the camera stays aimed at the point you were looking at when you pressed X / A. With follow help the window and the camera follow your gaze, smoothed with a 0.12 s time constant. In the Find task with fixed or adaptive help, X / A still marks the item with corner marks, and **B / Y** (M on the keyboard) toggles a frozen magnifier on top of them; the log's **magnifier_opens** column counts how often it was opened, while relocations and occlusion still describe the corner marks. The operator panel's **Magnifier view** row appears only for the help settings that can show the magnifier (Fixed mode, Adaptive mode, Beside the blind spot). With fixed or adaptive help the window shows one magnified snapshot taken when you press X / A (a window away from your gaze can't usefully show a live view); zooming re-takes it from the same viewpoint. With follow help you can choose **Live** or **Frozen**. For the Read task you can also choose **Label text**, which brings back the original text magnifier for the Read task: it re-typesets the dose label at zoom × its size, so it knows the text in advance and is a comparison rather than a realistic aid. The trial log's **magnifier_view** column records which view was used.
- The graded card on the rear wall is a starting-area reading reference. The Amsler grid at the left is generated from straight, uniformly spaced lines. Between rounds, **Check eye accuracy** runs the separate nine-point headset gaze check.

### Desktop controls

**Mat placement.** When headset tracking starts, the kitchen centers the viewer on the standing mat facing the pantry, with eye height 1.60 m above the mat. Use **Center on mat** (Home) to repeat placement after changing wearers. If the kitchen looks too high, use **Floor down** (Page Down). **Floor up** (Page Up) reverses the adjustment. Each press changes the apparent floor height by 5 cm. Centering clears the offset. The adjustment lasts for this Play session and is disabled during the eye check. It moves the headset and controllers together and leaves SteamVR room settings unchanged.

With the Game view focused and the ID field closed, use **F1/F2** for Find/Read, **1** for Normal vision, **2** for AMD no aid, **3** for Fixed mode, **4** for Adaptive mode, **6** for Beside the blind spot, **5** for Read aloud, **F8/F9/F10** for the magnifier view (Live, Frozen, Label text; Live applies only to follow help), **F5/F6/F7** for 10°/15°/20°, **Space** to start, **P** to repeat the previous target for the same task, **R** to replay instructions and **Esc** to stop a round or eye check. The right pane renders a head-centered spectator view. With overlays enabled, the red contour shows the simulated scotoma. The aid border is red for overlap and green for clear. These diagnostics are desktop only. A dash for occlusion means no eligible samples yet.

**Blind spots.** Set **Eyes** to **Same** to give both eyes one set of blind-spot settings, or **Different** to set each eye separately (choose the eye in the **Edit** row; **Healthy** leaves that eye's image untouched). For the edited eye, choose:

- **Pattern.** *Central* is one blind spot centred on gaze (late AMD). *Scattered* places 5–7 small blind spots (core radius 1.5–3°, a 1° distortion ring and a little blur) around gaze, as in early AMD. *Large + small* places one larger spot (core radius 4–6°, not necessarily centred) and 2–4 small ones. With the smallest spread (10°) fewer spots may fit.
- **Size** (F5/F6/F7 = 10°/15°/20°). For *Central* this is the blind spot's **diameter**. For the other patterns it is the **spread**: the radius around gaze that every spot stays within.
- **Bumpiness** (*Smooth / Bumpy / Very bumpy*): how irregular each outline is (irregularity 0 / 0.15 / 0.3).
- **Shape** (*1–4*): which outline and, for the scattered patterns, which layout. The same shape number always gives the same result.
- **Distortion** (*No / Mild / Strong warp*): the strength of the warp around each spot (0×, 1× and 2× the settled 0.2°). The ring's width, waviness and the blur are fixed.

Aids clear every blind spot in each eye; the magnifier goes below the whole blind-spot area (then right, left or above if that doesn't fit). **Desktop: Left eye / Right eye / Both** picks which eye's view the desktop preview draws; **Both** (the default) shows the two eyes side by side, each with its own gaze and blind spots, so these settings can be checked without a headset. Without eye tracking both views follow the mouse. The optional green/red aid outline is drawn only in the single-eye views. The trial CSV records, per eye, **pattern**, **size_deg**, **bumpiness**, **shape** and **distortion**; **core_diameter_deg** is the larger of the two sizes.

Without a headset, the mouse over the headset preview is your gaze, so the blind spot sits under the cursor. **H** opens and closes help, **M** toggles the extra magnifier in Find, and **Up/Down** steps the magnifier zoom.

### Compare placements in the headset

Choose the bottle task with fixed help, start and request help. After answering, choose adaptive help and press **P** to repeat the same target. Select the same blind-spot settings for both visual conditions (default: central, 15° diameter). Adaptive relocation requires 300 ms of sustained obstruction; the magnifier also responds to loss of framing. The magnifier moves to the first free slot around the current gaze, travels over 0.2 s, has a 0.8 s cooldown, does not return to the slot it just left within 1 s, and leaves a thin yellow trail that fades over 0.4 s. Search corners have a 0.5 s cooldown, expand outward and hold their new offset until Help closes.

### Technical results

Trial and gaze CSVs are written under **Application.persistentDataPath/logs**. Each trial records participant ID, task, condition, input source, target, errors, answer, outcome, Help activations, and elapsed time from the opening prompt to submission. Reading rows include expected and submitted tablet counts. Use completed headset trials for task comparisons and report interrupted rounds separately. Desktop verification rows are marked **desktop**.

For either visual placement, **occlusion_fraction** is the fraction of valid, in-frame, aid-visible time during which the estimated mask overlaps the magnifier envelope or any drawn corner segment. This uses the conservative envelope (including the 10° blur radius), so a magnifier placed right beside the blind spot counts as overlapping. **core_occlusion_fraction** counts overlap with the scotoma core only, and the desktop aid border turns red on core overlap. Out-of-view time is recorded separately. An empty fraction means there were no eligible samples. A relocation count records the number of frames on which a move begins. These geometric measures and task accuracy describe different outcomes.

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
| Corner markers | Vision | Item corners, fixed or moved outside the simulated mask | Help button | Localize a requested item |
| Magnifier | Vision | Beside the simulated mask: fixed, repositioned when covered, or following gaze | Help button | Show a live, magnified camera view of what the blind spot hides |
| Read aloud | Hearing | N/A | Help button | Speak the gazed-at package name or bottle dose once per press |

The implementation contribution is using the simulated mask as a placement constraint and providing a fixed-placement baseline for the same aid. The technical walkthrough can show mask clearance and inspect tracking limits. Claims about task performance or clinical benefit require separate evidence.

[SeeingVR](https://www.microsoft.com/en-us/research/project/seeingvr/overview/) covers established magnification and speech aids. [CueSee](https://3dvar.com/Zhao2016CueSee.pdf) informs the pantry search task, and [ForeSee](https://assets15.sigaccess.org/acceptedPapers/114.html) informs the separate magnification window. [XREye](https://www.cg.tuwien.ac.at/research/publications/2020/kroesl-2020-XREye/) provides related context for gaze-contingent visual impairment simulation. The 15° Kitchen preset is an engineering setting. Record any expert feedback and its provenance before using it to justify a setting.

The Amsler grid serves as an illustration. Future work includes importing independently mapped visual fields and studying personalized placement. Each eye can have its own blind spots (or none), in one of three patterns, but the simulation does not model binocular combination or eye dominance: each eye simply sees its own masked image, and how the brain merges them is left to the viewer's visual system. The simulation does not model long-term adaptation such as use of a preferred retinal locus, perceptual filling-in, or a separate contrast-sensitivity loss model.\n
