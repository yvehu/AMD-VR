using System;
using System.Linq;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using Unity.XR.CoreUtils;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Movement;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Turning;

[RequireComponent(typeof(AMDMaskController))]
public sealed class AMDKitchenStudy : MonoBehaviour
{
    [Flags]
    enum Aid { Markers = 1, Magnifier = 2, Voice = 4 }
    enum Trial { None, Find, Dose, Card }
    enum Condition { Normal, AMDNoAid, AMDWithAid }

    static readonly int[] FindSlots = { 4, 9, 7, 11 };
    static readonly string[] FindClips = { "find_vitamins", "find_green_tea", "find_calcium", "find_pasta" };
    static readonly string[] Severity = { "Mild", "Moderate", "Severe" };
    static readonly Vector3[] Presets = { new(5,8,.10f), new(10,10,.15f), new(15,14,.20f) };

    [SerializeField] InputActionAsset controls;
    [SerializeField] int sessionSeed = 6173;
    [SerializeField] TMP_FontAsset font;
    [SerializeField] Material plaster, oak, sage, paper, glass, dark, accent, guideArtwork;

    AMDMaskController mask;
    AMDKitchenLayout kitchen;
    AMDKitchenLog log;
    AMDKitchenGazeCheck gazeCheck;
    AudioSource voice;
    AudioClip success, errorTone, currentPrompt;
    AudioClip[] findPrompts;
    AudioClip dosePrompt, cardPrompt;
    AudioClip[] doseNarrations;
    AudioClip[,] cardNarrations;
    AudioClip activeAidNarration;
    TMP_Text selectedLabel, dwellLabel, offeredLabel;
    Vector3 magnifierAnchor, offerAnchor;
    Quaternion fixedPanelRotation, offerRotation;
    readonly AMDKitchenPanelPlacement magnifierPlacement = new();
    readonly AMDKitchenPanelPlacement offerPlacement = new();
    bool validGazeThisFrame;
    double panelTrackedSeconds, panelOccludedSeconds, panelOutOfFrameSeconds;
    int panelMoves;
    string panelGazeSource;
    float searchTime, readDwell, offerExpiresAt;
    bool automaticOffer, stickInUse;
    bool adaptivePlacement = true, automaticHints = true;
    Aid readingAids = Aid.Magnifier | Aid.Voice;
    LineRenderer[] corners;
    Material cornerMaterial;
    AMDKitchenItem target;
    Trial trial;
    Condition selectedCondition;
    InputAction activate, openMenu, zoomStick;
    ContinuousMoveProvider moveProvider;
    SnapTurnProvider turnProvider;
    bool restoreMove, restoreTurn, menuStickHeld;
    Transform menu;
    TMP_Text menuRows;
    int menuRow, answer;
    double menuOpened;
    Trial lastTrial;
    const int MenuPageSize = 8;
    static readonly string[] Conditions = { "Normal vision", "AMD without aids", "AMD with aids" };
    enum MenuRow { Vision, Find, Dose, Card, Aid, Placement, Hints, Size, Replay, Repeat, Answer, Submit, Reset, Fixation }
    Aid EnabledAids => selectedCondition == Condition.AMDWithAid && trial != Trial.None ? AvailableAids : 0;
    bool aidShown;
    readonly int[] itemsByShelfSlot = new int[12];
    int layoutSeed, previousTargetSlot = -1;
    int doseFormIndex, cardFormIndex, currentForm;
    int findIndex, severity = 1, zoom = 2, errors, activations, autoHints, trialId;
    double started, nextSample;
    string condition, enabledAtStart;
    string PlacementName => adaptivePlacement ? "mask_aware" : "fixed";
    readonly Dictionary<string, (double? NoAid, double? WithAid)> correctTimes = new();
    internal string LastComparison { get; private set; }
    internal Vector2 LastComparisonTimes { get; private set; }

    internal string RecordingCondition => gazeCheck?.Active == true ? "Headset fixation check" : $"{ConditionName} · "
        + (trial == Trial.None ? "Ready" : $"{(trial == Trial.Find ? target.name : trial.ToString())} · {Elapsed:F1} s") + $" · {AidList(trial == Trial.None ? readingAids : EnabledAids)} · {PlacementName} · auto {(automaticHints ? "on" : "off")}";

    string ConditionName => selectedCondition switch
    {
        Condition.AMDNoAid => $"AMD / no aid / {Severity[severity]}",
        Condition.AMDWithAid => $"AMD / with aid / {Severity[severity]}",
        _ => "Normal vision",
    };

    double Elapsed => Time.realtimeSinceStartupAsDouble - started;

    internal AMDKitchenLayout BuildLayout(Transform room, bool editorPreview = false)
        => new(room, font, plaster, oak, sage, paper, glass, dark, accent, guideArtwork, editorPreview);

    void Awake()
    {
        mask = GetComponent<AMDMaskController>();
        mask.cycleWithButton = false;
        mask.lockTo = LockTo.Gaze;
        mask.mode = MaskMode.Off;
        mask.eyeComparison = EyeComparison.BilateralRecording;
        var room = new GameObject("AMD Kitchen");
        SceneManager.MoveGameObjectToScene(room, gameObject.scene);
        kitchen = BuildLayout(room.transform);
        mask.SetInstructionGuide(kitchen.Guide);
        findIndex = (int)((uint)sessionSeed % FindSlots.Length);
        doseFormIndex = cardFormIndex = (int)((uint)sessionSeed % AMDKitchenLayout.CardForms.Length);
        SetSeverity();
        foreach (AMDKitchenItem item in kitchen.Pantry)
            item.Released += OnPantryRelease;

        voice = gameObject.AddComponent<AudioSource>();
        voice.playOnAwake = false;
        findPrompts = FindClips.Select(LoadClip).ToArray();
        dosePrompt = LoadClip("dose");
        cardPrompt = LoadClip("card");
        doseNarrations = new[] { LoadClip("dose_label"), LoadClip("dose_label_2"), LoadClip("dose_label_3") };
        cardNarrations = new AudioClip[AMDKitchenLayout.CardForms.Length, AMDKitchenLayout.CapHeights.Length];
        for (int form = 0; form < cardNarrations.GetLength(0); form++)
        for (int row = 0; row < cardNarrations.GetLength(1); row++)
        {
            string name = row == 0 ? (form == 0 ? "card_label" : $"card_label_{form+1}")
                : $"card_form{form+1}_row{row+1}";
            cardNarrations[form,row] = LoadClip(name);
        }
        success = MakeTone("Trial success", 760f, .17f);
        errorTone = MakeTone("Wrong pantry item", 180f, .18f);

        var asset = controls != null ? controls : Resources.Load<InputActionAsset>("AMDReadingDemoControls");
        var map = asset?.FindActionMap("Reading Demo");
        activate = map?.FindAction("Toggle Magnifier");
        openMenu = map?.FindAction("Toggle Vision Mode");
        if (mask.xrCamera != null)
        {
            var origin = mask.xrCamera.GetComponentInParent<XROrigin>();
            moveProvider = origin?.GetComponentInChildren<ContinuousMoveProvider>();
            turnProvider = origin?.GetComponentInChildren<SnapTurnProvider>();
            menu = kitchen.CreateDemoMenu(mask.xrCamera.transform, out menuRows);
        }
        zoomStick = new InputAction("Kitchen zoom", InputActionType.Value, expectedControlType: "Vector2");
        zoomStick.AddBinding("<ReverbG2Controller>{RightHand}/thumbstick");
        zoomStick.AddBinding("<OculusTouchController>{RightHand}/thumbstick");
        log = new AMDKitchenLog();
        gazeCheck = new AMDKitchenGazeCheck(mask);
    }

    void OnEnable()
    {
        activate?.Enable();
        openMenu?.Enable();
        zoomStick?.Enable();
    }

    void OnDisable()
    {
        activate?.Disable();
        openMenu?.Disable();
        if (menu != null && menu.gameObject.activeSelf) SetMenu(false);
        zoomStick?.Disable();
        gazeCheck?.Dispose();
        if (trial != Trial.None)
            Finish("interrupted");
    }

    void OnDestroy()
    {
        log?.Dispose();
        zoomStick?.Dispose();
        Destroy(success);
        Destroy(errorTone);
        Destroy(cornerMaterial);
    }

    void Update()
    {
        validGazeThisFrame = false;
        if (openMenu?.WasPressedThisFrame() == true)
        {
            if (gazeCheck.Active)
                gazeCheck.Dispose();
            else if (menu != null)
                SetMenu(!menu.gameObject.activeSelf);
            return;
        }

        if (gazeCheck.Active)
        {
            gazeCheck.Tick();
            return;
        }

        if (menu != null && menu.gameObject.activeSelf)
        {
            ReadMenuInput();
            return;
        }

        if (activate?.WasPressedThisFrame() == true)
            UseAid();

        if (trial == Trial.None || !TryGaze(out Ray ray))
        {
            readDwell = 0f;
            dwellLabel = null;
            return;
        }

        validGazeThisFrame = true;
        if (automaticHints && EnabledAids != 0)
            UpdateAutomaticAid(ray);
        if (Time.unscaledTimeAsDouble >= nextSample)
        {
            nextSample = Time.unscaledTimeAsDouble + 1d / 30d;
            string hit = Physics.Raycast(ray, out var point, 8f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                ? point.collider.gameObject.name : "";
            log.Gaze(trialId, Time.realtimeSinceStartupAsDouble, ray, hit);
        }
    }

    void LateUpdate()
    {
        if ((menu != null && menu.gameObject.activeSelf) || EnabledAids == 0 || !AMDKitchenAidView.TryCreate(mask, out var view))
            return;

        if (aidShown && trial == Trial.Find)
            UpdateCorners(view);
        else if (aidShown && selectedLabel != null && (EnabledAids & Aid.Magnifier) != 0)
        {
            UpdateZoom();
            if (!validGazeThisFrame)
            {
                magnifierPlacement.BreakObservation();
                return;
            }
            float delta = Time.unscaledDeltaTime;
            var anchor = new Pose(magnifierAnchor, fixedPanelRotation);
            if (magnifierPlacement.Tick(kitchen.Magnifier, anchor, AMDKitchenLayout.MagnifierSize, view, adaptivePlacement, delta))
                panelMoves++;

            string source = UnityEngine.XR.XRSettings.isDeviceActive ? "headset" : "desktop";
            if (panelTrackedSeconds == 0d) panelGazeSource = source;
            else if (panelGazeSource != source) panelGazeSource = "mixed";
            panelTrackedSeconds += delta;
            if (!magnifierPlacement.InFrame)
                panelOutOfFrameSeconds += delta;
            else if (magnifierPlacement.Occluded)
                panelOccludedSeconds += delta;
        }
        else if (offeredLabel != null && Time.unscaledTime < offerExpiresAt)
        {
            if (validGazeThisFrame)
                offerPlacement.Tick(kitchen.ReadingOffer, new Pose(offerAnchor, offerRotation),
                    AMDKitchenLayout.OfferSize, view, adaptivePlacement, Time.unscaledDeltaTime);
            else
                offerPlacement.BreakObservation();
        }
        else
            kitchen.ReadingOffer.gameObject.SetActive(false);
    }

#if UNITY_EDITOR
    internal bool TryGetMagnifierDiagnostic(out Transform panel, out bool occluded)
    {
        panel = kitchen?.Magnifier;
        occluded = magnifierPlacement.Occluded;
        return panel != null && panel.gameObject.activeInHierarchy && validGazeThisFrame;
    }
#endif

    void SetMenu(bool visible)
    {
        if (visible)
        {
            menuOpened = Time.realtimeSinceStartupAsDouble;
            menuStickHeld = true;
            readDwell = 0f;
            dwellLabel = null;
            restoreMove = moveProvider != null && moveProvider.enabled;
            restoreTurn = turnProvider != null && turnProvider.enabled;
            if (restoreMove) moveProvider.enabled = false;
            if (restoreTurn) turnProvider.enabled = false;
            HideAids();
            voice.Stop();
            mask.mode = MaskMode.Off;
            RefreshMenu();
        }
        else
        {
            if (trial != Trial.None)
                started += Time.realtimeSinceStartupAsDouble - menuOpened;
            if (restoreMove && moveProvider != null) moveProvider.enabled = true;
            if (restoreTurn && turnProvider != null) turnProvider.enabled = true;
            mask.mode = selectedCondition == Condition.Normal ? MaskMode.Off : MaskMode.V1;
        }
        menu.gameObject.SetActive(visible);
    }

    void ReadMenuInput()
    {
        float y = zoomStick.ReadValue<Vector2>().y;
        if (Mathf.Abs(y) < .25f)
            menuStickHeld = false;
        else if (!menuStickHeld && Mathf.Abs(y) > .65f)
        {
            menuStickHeld = true;
            menuRow = Mathf.Clamp(menuRow + (y > 0f ? -1 : 1), 0, (int)MenuRow.Fixation);
            RefreshMenu();
        }
        if (activate?.WasPressedThisFrame() == true)
        {
            ApplyMenuRow((MenuRow)menuRow);
            if (menu.gameObject.activeSelf) RefreshMenu();
        }
    }

    void RefreshMenu()
    {
        string[] labels =
        {
            $"Vision    {Conditions[(int)selectedCondition]}",
            "Start pantry search",
            "Start bottle reading",
            "Start reading card",
            $"Reading aids    {AidList(readingAids)}",
            $"Placement    {(adaptivePlacement ? "Adaptive" : "Fixed")}",
            $"Automatic hints    {(automaticHints ? "On" : "Off")}",
            $"Blind spot diameter    {Presets[severity].x:0}°",
            "Replay task prompt",
            "Repeat last task",
            trial == Trial.Dose ? $"Dose answer    {answer + 1}"
                : trial == Trial.Card ? $"Last readable row    {answer}" : "Reading answer    —",
            "Submit reading answer",
            "Reset items",
            "Check eye tracking",
        };
        int first = Mathf.Clamp(menuRow - MenuPageSize + 1, 0, labels.Length - MenuPageSize);
        for (int row = first; row < first + MenuPageSize; row++)
            labels[row] = row == menuRow ? $">  <b>{labels[row]}</b>" : $"    {labels[row]}";
        menuRows.text = string.Join("\n", labels, first, MenuPageSize);
    }

    void ApplyMenuRow(MenuRow row)
    {
        switch (row)
        {
            case MenuRow.Vision:
                SetMenu(false);
                SetCondition((Condition)(((int)selectedCondition + 1) % Conditions.Length));
                SetMenu(true);
                break;
            case MenuRow.Find: case MenuRow.Dose: case MenuRow.Card:
                SetMenu(false);
                StartTrial(row == MenuRow.Find ? Trial.Find : row == MenuRow.Dose ? Trial.Dose : Trial.Card);
                break;
            case MenuRow.Aid: case MenuRow.Placement: case MenuRow.Hints: case MenuRow.Size:
                SetMenu(false);
                if (trial != Trial.None) Finish("interrupted");
                if (row == MenuRow.Aid)
                    readingAids = readingAids == (Aid.Magnifier | Aid.Voice) ? Aid.Magnifier
                        : readingAids == Aid.Magnifier ? Aid.Voice : Aid.Magnifier | Aid.Voice;
                else if (row == MenuRow.Placement) adaptivePlacement = !adaptivePlacement;
                else if (row == MenuRow.Hints) automaticHints = !automaticHints;
                else
                {
                    severity = (severity + 1) % Presets.Length;
                    SetSeverity();
                }
                SetMenu(true);
                break;
            case MenuRow.Replay:
                SetMenu(false);
                if (trial != Trial.None) Speak(currentPrompt);
                break;
            case MenuRow.Repeat:
                if (lastTrial == Trial.None) break;
                SetMenu(false);
                StartTrial(lastTrial, repeat: true);
                break;
            case MenuRow.Answer:
                if (trial == Trial.Dose) answer = (answer + 1) % AMDKitchenLayout.DoseCounts.Length;
                else if (trial == Trial.Card) answer = (answer + 1) % (kitchen.CardRows.Length + 1);
                break;
            case MenuRow.Submit:
                if (trial != Trial.Dose && trial != Trial.Card) break;
                SetMenu(false);
                if (trial == Trial.Card)
                    Finish(answer == 0 ? "gave_up" : "scored", answer);
                else
                {
                    bool correct = answer + 1 == AMDKitchenLayout.DoseCounts[currentForm];
                    if (!correct) errors++;
                    Finish(correct ? "correct" : "wrong");
                }
                break;
            case MenuRow.Reset:
                foreach (var item in kitchen.Pantry) item.Restore();
                kitchen.Dose.Restore();
                SetMenu(false);
                break;
            case MenuRow.Fixation:
                SetMenu(false);
                if (gazeCheck.Start(log.DirectoryPath, accent))
                {
                    if (trial != Trial.None) Finish("interrupted");
                    voice.Stop();
                }
                else
                    Debug.LogWarning("[AMDKitchen] Fixation check needs an active headset and gaze source.");
                break;
        }
    }

    void SetCondition(Condition value)
    {
        if (value == selectedCondition)
            return;
        if (trial != Trial.None)
            Finish("interrupted");
        selectedCondition = value;
        mask.mode = value == Condition.Normal ? MaskMode.Off : MaskMode.V1;
        HideAids();
        kitchen.Status.text = "";
    }

    void StartTrial(Trial next, bool repeat = false)
    {
        if (trial != Trial.None)
            Finish("interrupted");

        HideAids();
        foreach (var item in kitchen.Pantry) item.Restore();
        kitchen.Dose.Restore();
        trial = next;
        lastTrial = next;
        answer = 0;
        trialId++;
        errors = activations = autoHints = 0;
        panelTrackedSeconds = panelOccludedSeconds = panelOutOfFrameSeconds = 0d;
        panelMoves = 0;
        panelGazeSource = "";
        searchTime = readDwell = 0f;
        automaticOffer = false;
        dwellLabel = null;
        zoom = 2;
        started = Time.realtimeSinceStartupAsDouble;
        nextSample = 0;
        condition = selectedCondition switch
        {
            Condition.AMDNoAid => "amd_noaid",
            Condition.AMDWithAid => "amd_aid",
            _ => "normal",
        };
        enabledAtStart = AidList(EnabledAids);
        if (trial == Trial.Find)
        {
            if (!repeat)
            {
                target = kitchen.Pantry[FindSlots[findIndex]];
                currentPrompt = findPrompts[findIndex];
                findIndex = (findIndex + 1) % FindSlots.Length;
                layoutSeed = unchecked(sessionSeed * 397 ^ trialId);
                ShufflePantry(layoutSeed);
            }
            kitchen.Prompt.text = $"Find {target.name}. Aim at the tray and release the grip.";
        }
        else if (trial == Trial.Dose)
        {
            if (!repeat)
            {
                currentForm = doseFormIndex;
                doseFormIndex = (doseFormIndex + 1) % AMDKitchenLayout.DoseCounts.Length;
            }
            kitchen.Dose.label.text = AMDKitchenLayout.DoseText(currentForm);
            currentPrompt = dosePrompt;
            kitchen.Prompt.text = "Turn the vitamin bottle. How many tablets does the demo label say to take?";
        }
        else
        {
            if (!repeat)
            {
                currentForm = cardFormIndex;
                cardFormIndex = (cardFormIndex + 1) % AMDKitchenLayout.CardForms.Length;
            }
            for (int index = 0; index < kitchen.CardRows.Length; index++)
                kitchen.CardRows[index].text = AMDKitchenLayout.CardForms[currentForm][index];
            currentPrompt = cardPrompt;
            kitchen.Prompt.text = "Read the card from the top. Stop at the first unreadable line.";
        }

        kitchen.Status.text = EnabledAids == 0 ? "Aids off for this trial." : "X or A: help with this task.";
        bool reading = trial != Trial.Find;
        kitchen.SetReadPrompt(reading, kitchen.Prompt.text);
        kitchen.Prompt.gameObject.SetActive(!reading);
        Speak(currentPrompt);
    }

    void ShufflePantry(int seed)
    {
        var random = new System.Random(seed);
        for (int index = 0; index < itemsByShelfSlot.Length; index++)
            itemsByShelfSlot[index] = index;
        for (int index = itemsByShelfSlot.Length - 1; index > 0; index--)
        {
            int other = random.Next(index + 1);
            (itemsByShelfSlot[index], itemsByShelfSlot[other]) = (itemsByShelfSlot[other], itemsByShelfSlot[index]);
        }

        int targetSlot = Array.FindIndex(itemsByShelfSlot, index => kitchen.Pantry[index] == target);
        if (targetSlot == previousTargetSlot)
        {
            int other = (targetSlot + 1 + random.Next(itemsByShelfSlot.Length - 1)) % itemsByShelfSlot.Length;
            (itemsByShelfSlot[targetSlot], itemsByShelfSlot[other]) = (itemsByShelfSlot[other], itemsByShelfSlot[targetSlot]);
            targetSlot = other;
        }
        previousTargetSlot = targetSlot;

        for (int index = 0; index < itemsByShelfSlot.Length; index++)
            kitchen.Pantry[itemsByShelfSlot[index]].SetShelfPosition(AMDKitchenLayout.PantryPositions[index]);
    }

    void Finish(string result, int row = -1)
    {
        if (trial == Trial.None)
            return;

        log?.Trial(trialId, trial == Trial.Find ? "Find" : "Read", trial == Trial.Find ? target.name : trial.ToString(),
            condition, Severity[severity].ToLowerInvariant(), enabledAtStart,
            selectedCondition == Condition.AMDWithAid ? PlacementName : "",
            selectedCondition == Condition.AMDWithAid && automaticHints, sessionSeed,
            trial == Trial.Find ? layoutSeed.ToString() : "",
            trial == Trial.Find ? 0 : currentForm + 1,
            trial == Trial.Find ? previousTargetSlot + 1 : 0, activations, autoHints,
            started, Time.realtimeSinceStartupAsDouble, errors, result, row,
            panelGazeSource, panelTrackedSeconds, panelOccludedSeconds, panelOutOfFrameSeconds, panelMoves);
        if (result == "correct" && (condition == "amd_noaid" || condition == "amd_aid"))
        {
            string key = trial == Trial.Find ? target.name : trial.ToString();
            string comparisonKey = $"{key}/{severity}/{readingAids}/{PlacementName}/{automaticHints}/{(trial == Trial.Find ? layoutSeed : currentForm)}";
            correctTimes.TryGetValue(comparisonKey, out var times);
            if (condition == "amd_noaid") times.NoAid = Elapsed;
            else times.WithAid = Elapsed;
            correctTimes[comparisonKey] = times;
            if (times.NoAid.HasValue && times.WithAid.HasValue)
            {
                LastComparison = $"{key} · {Severity[severity]} · {PlacementName}";
                LastComparisonTimes = new Vector2((float)times.NoAid.Value, (float)times.WithAid.Value);
            }
        }
        if (result != "interrupted")
            kitchen.Status.text = $"Result: {result.Replace('_',' ')} · {Elapsed:F1} s";
        trial = Trial.None;
        HideAids();
    }

    void OnPantryRelease(AMDKitchenItem item)
    {
        Vector3 local = kitchen.Tray.InverseTransformPoint(item.transform.position);
        bool overTray = Mathf.Abs(local.x) <= .65f && Mathf.Abs(local.z) <= .68f
            && item.transform.position.y > kitchen.Tray.position.y - .05f
            && item.transform.position.y < kitchen.Tray.position.y + .45f;
        // A seated user can aim at the tray and release without reaching across the room.
        if (!overTray && item.ReleaseAim is Ray aim)
            overTray = kitchen.Tray.GetComponent<BoxCollider>().Raycast(aim, out _, 3f);
        if (trial != Trial.Find || !overTray || (menu != null && menu.gameObject.activeSelf))
        {
            item.Restore();
            return;
        }
        if (item != target)
        {
            errors++;
            voice.PlayOneShot(errorTone, .55f);
            kitchen.Status.text = "Wrong item. Try again.";
            item.Restore();
            return;
        }

        float y = kitchen.Tray.position.y + (kitchen.Tray.localScale.y + item.target.size.y) * .5f;
        item.PutAt(new Pose(new Vector3(kitchen.Tray.position.x, y, kitchen.Tray.position.z), Quaternion.identity));
        item.PulseHand(.35f, .11f);
        voice.PlayOneShot(success, .55f);
        Finish("correct");
    }

    Aid AvailableAids => trial == Trial.Find ? Aid.Markers : readingAids;

    void UseAid()
    {
        if (EnabledAids == 0)
            return;
        if (aidShown)
        {
            HideAids();
            return;
        }

        if (trial == Trial.Find)
        {
            aidShown = true;
            automaticOffer = true;
            activations++;
            return;
        }
        if (!TryGaze(out Ray ray))
            return;

        TMP_Text label = NearbyReadingLabel(ray);
        if (label == null)
        {
            kitchen.SetReadPrompt(true, "Look near the reading card or turn the dose label toward you, then press X or A.");
            return;
        }

        selectedLabel = label;
        kitchen.SetReadPrompt(true, kitchen.Prompt.text);
        magnifierAnchor = label.transform.position + Vector3.up*.35f;
        fixedPanelRotation = Quaternion.LookRotation(magnifierAnchor - mask.xrCamera.transform.position, Vector3.up);
        kitchen.Magnified.text = label.text;
        UpdateZoomText();
        stickInUse = true;
        kitchen.ReadingOffer.gameObject.SetActive(false);
        automaticOffer = true;
        aidShown = true;
        activations++;
        if ((EnabledAids & Aid.Voice) != 0)
        {
            activeAidNarration = trial == Trial.Dose
                ? doseNarrations[currentForm]
                : cardNarrations[currentForm, Array.IndexOf(kitchen.CardRows, label)];
            Speak(activeAidNarration);
        }
    }

    void UpdateZoom()
    {
        Vector2 stick = zoomStick?.ReadValue<Vector2>() ?? Vector2.zero;
        float y = stick.y;
        if (stick.sqrMagnitude < .09f)
            stickInUse = false;
        else if (!stickInUse && Mathf.Abs(y) > .65f && Mathf.Abs(y) > Mathf.Abs(stick.x) + .12f)
        {
            stickInUse = true;
            zoom = Mathf.Clamp(zoom + (y > 0f ? 1 : -1), 2, 4);
            UpdateZoomText();
        }
    }

    void UpdateZoomText()
    {
        kitchen.Magnified.fontSize = selectedLabel.fontSize * zoom;
        kitchen.ZoomBadge.text = $"{zoom}× magnifier";
    }

    TMP_Text NearbyReadingLabel(Ray ray)
    {
        if (trial == Trial.Dose)
        {
            var label = kitchen.Dose.label;
            Vector3 towardLabel = label.transform.position - ray.origin;
            return Vector3.Dot(towardLabel, label.transform.forward) > 0f
                && Vector3.Angle(ray.direction, towardLabel) <= 15f ? label : null;
        }

        if (Vector3.Dot(kitchen.Card.position - ray.origin, kitchen.Card.forward) <= 0f)
            return null;
        TMP_Text nearest = null;
        float bestAngle = 15f;
        foreach (TMP_Text row in kitchen.CardRows)
        {
            float angle = Vector3.Angle(ray.direction, row.transform.position - ray.origin);
            if (angle >= bestAngle)
                continue;
            bestAngle = angle;
            nearest = row;
        }
        return nearest;
    }

    void UpdateAutomaticAid(Ray ray)
    {
        if (aidShown || automaticOffer || voice.isPlaying)
            return;
        if (trial == Trial.Find)
        {
            if (target.isSelected || Vector3.Angle(ray.direction, target.transform.position - ray.origin) > 45f)
                return;
            searchTime += Time.unscaledDeltaTime;
            if (searchTime < 8f)
                return;
            aidShown = true;
            activations++;
        }
        else
        {
            TMP_Text nearby = NearbyReadingLabel(ray);
            if (nearby == null || nearby != dwellLabel)
            {
                dwellLabel = nearby;
                readDwell = 0f;
                return;
            }

            readDwell += Time.unscaledDeltaTime;
            if (readDwell < 3f)
                return;
            if ((EnabledAids & Aid.Magnifier) == 0)
                return;
            offeredLabel = nearby;
            offerAnchor = nearby.transform.position + Vector3.up * .20f;
            Transform head = mask.xrCamera.transform;
            offerRotation = Quaternion.LookRotation(offerAnchor - head.position, head.up);
            offerExpiresAt = Time.unscaledTime + 5f;
        }

        automaticOffer = true;
        autoHints++;
    }

    bool TryGaze(out Ray ray)
    {
        ray = default;
        if (mask.gazeSource is not IGazeSource gaze || !gaze.TryGetGaze(out Ray l, out Ray r, out bool perEye))
            return false;
        ray = perEye ? new Ray((l.origin+r.origin)*.5f, (l.direction+r.direction).normalized) : l;
        return true;
    }

    void UpdateCorners(AMDKitchenAidView view)
    {
        if (!aidShown || trial != Trial.Find || target == null)
            return;
        if (corners == null)
        {
            cornerMaterial = new Material(accent);
            cornerMaterial.SetColor("_BaseColor", new Color(1f,.83f,0f));
            corners = new LineRenderer[4];
            for (int index = 0; index < corners.Length; index++)
            {
                var corner = new GameObject("Finding corner").AddComponent<LineRenderer>();
                corner.transform.SetParent(transform, false);
                corner.sharedMaterial = cornerMaterial;
                corner.positionCount = 3;
                corner.widthMultiplier = .015f;
                corner.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                corners[index] = corner;
            }
        }

        Vector3 center = target.label.transform.position - Vector3.forward*.045f;
        float half = Mathf.Max(target.target.size.x, target.target.size.y) * .5f + .028f;
        for (int index = 0; index < corners.Length; index++)
        {
            float x = index % 2 == 0 ? -1f : 1f, y = index < 2 ? -1f : 1f;
            Vector3 direction = new Vector3(x, y, 0f);
            Vector3 edgeX = Vector3.right * x * .055f;
            Vector3 edgeY = Vector3.up * y * .055f;
            corners[index].enabled = false;
            // Expand away from the item without jumping to a neighboring package.
            for (int step = 0; step <= (adaptivePlacement ? 15 : 0); step++)
            {
                Vector3 outer = center + direction * (half + step * .026f);
                if (adaptivePlacement && (!view.SafeSegment(outer - edgeX, outer, .015f)
                    || !view.SafeSegment(outer, outer - edgeY, .015f)))
                    continue;

                corners[index].SetPosition(0, outer - edgeX);
                corners[index].SetPosition(1, outer);
                corners[index].SetPosition(2, outer - edgeY);
                corners[index].enabled = true;
                break;
            }
        }
    }

    void HideAids()
    {
        aidShown = false;
        selectedLabel = null;
        dwellLabel = null;
        offeredLabel = null;
        kitchen.ReadingOffer.gameObject.SetActive(false);
        kitchen.Magnifier.gameObject.SetActive(false);
        magnifierPlacement.Reset();
        offerPlacement.Reset();
        if (voice != null && activeAidNarration != null && voice.clip == activeAidNarration)
            voice.Stop();
        activeAidNarration = null;
        if (corners != null)
            foreach (LineRenderer corner in corners) corner.enabled = false;
    }

    void SetSeverity()
    {
        Vector3 preset = Presets[severity];
        mask.scotomaDiameter = preset.x;
        mask.blurOuterRadius = preset.y;
        mask.irregularity = preset.z;
    }

    static string AidList(Aid aids) => aids == 0 ? "No aids" : string.Join("; ", new[]
    {
        (aids & Aid.Markers) != 0 ? "Corner markers" : "",
        (aids & Aid.Magnifier) != 0 ? "Magnifier" : "",
        (aids & Aid.Voice) != 0 ? "Read aloud" : "",
    }.Where(name => name.Length != 0));

    static AudioClip LoadClip(string name) => Resources.Load<AudioClip>("KitchenVoice/"+name);

    void Speak(AudioClip clip)
    {
        if (clip != null)
        {
            voice.Stop();
            voice.clip = clip;
            voice.Play();
        }
    }

    static AudioClip MakeTone(string name, float frequency, float duration)
    {
        const int rate = 22050;
        var data = new float[(int)(rate*duration)];
        for (int index = 0; index < data.Length; index++)
            data[index] = .35f*Mathf.Sin(index*frequency*2*Mathf.PI/rate)*Mathf.Sin(Mathf.PI*index/data.Length);
        var clip = AudioClip.Create(name,data.Length,1,rate,false);
        clip.SetData(data,0);
        return clip;
    }
}
