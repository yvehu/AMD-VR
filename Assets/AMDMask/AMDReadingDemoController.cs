using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using Unity.XR.CoreUtils;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Movement;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Teleportation;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Turning;

[DisallowMultipleComponent]
[RequireComponent(typeof(AMDMaskController))]
public sealed class AMDReadingDemoController : MonoBehaviour
{
    [System.Serializable]
    sealed class ReadingTarget
    {
        public TMP_Text label;
        public BoxCollider gazeArea;
        public AudioClip narration;
    }

    [System.Flags]
    enum Aid { None = 0, Magnifier = 1, CornerMarkers = 2, Voice = 4 }

    static readonly (Aid Flag, string Name)[] AidRows =
    {
        (Aid.Magnifier, "2× magnifier"),
        (Aid.CornerMarkers, "Corner markers"),
        (Aid.Voice, "Read aloud"),
    };

    [SerializeField] InputActionAsset controls;
    [SerializeField] ReadingTarget[] readingTargets;
    [SerializeField] TMP_Text magnifiedText;
    [SerializeField] GameObject magnifierWindow;
    [SerializeField] TMP_Text statusText;
    [SerializeField] GameObject aidMenu;
    [SerializeField] TMP_Text aidMenuText;
    [SerializeField] Material pulseMaterial;
    [SerializeField, Min(1f)] float magnification = 2f;
    [SerializeField] DemoMedicineCarton medicineCarton;
    [SerializeField] Transform[] viewingStations;

    AMDMaskController mask;
    IGazeSource gaze;
    InputActionMap actions;
    InputAction activate, vision, menu, navigate, nextStation, resetCarton;
    ContinuousMoveProvider moveProvider;
    SnapTurnProvider turnProvider;
    TeleportationProvider teleportProvider;
    bool resumeMove;
    bool resumeTurn;
    int stationIndex;
    AudioSource speech;
    LineRenderer[] targetBrackets;
    Material outlineMaterial;
    ReadingTarget selected;
    Aid enabledAids = Aid.Magnifier;
    string activeAidNames;
    bool simulateAMD;
    bool menuOpen;
    bool navigationHeld;
    int menuRow;
    int activationCount;
    float pulseStart;

    internal string RecordingCondition => menuOpen ? "Assistive settings"
        : !simulateAMD ? "Normal vision"
        : selected == null ? "Simulated AMD" : $"Simulated AMD + {activeAidNames}";

    void Awake()
    {
        mask = GetComponent<AMDMaskController>();
        gaze = mask.gazeSource as IGazeSource;
        if (!LoadActions(controls) && !LoadActions(Resources.Load<InputActionAsset>("AMDReadingDemoControls")))
        {
            Debug.LogError("[AMDReadingDemo] Could not load the reading demo controller actions.", this);
            enabled = false;
            return;
        }

        XROrigin origin = mask.xrCamera != null ? mask.xrCamera.GetComponentInParent<XROrigin>() : null;
        if (origin != null)
        {
            moveProvider = origin.GetComponentInChildren<ContinuousMoveProvider>();
            turnProvider = origin.GetComponentInChildren<SnapTurnProvider>();
            teleportProvider = origin.GetComponentInChildren<TeleportationProvider>();
        }

        speech = gameObject.AddComponent<AudioSource>();
        speech.playOnAwake = false;
        speech.spatialBlend = 0f;
    }

    bool LoadActions(InputActionAsset asset)
    {
        actions = asset != null ? asset.FindActionMap("Reading Demo") : null;
        activate = actions?.FindAction("Toggle Magnifier");
        vision = actions?.FindAction("Toggle Vision Mode");
        menu = actions?.FindAction("Open Aid Menu");
        navigate = actions?.FindAction("Navigate Aid Menu");
        nextStation = actions?.FindAction("Next Viewing Station");
        resetCarton = actions?.FindAction("Return Carton");
        return activate != null && vision != null && menu != null && navigate != null;
    }

    void OnEnable()
    {
        activate.performed += Activate;
        vision.performed += ToggleVision;
        menu.performed += ToggleMenu;
        if (nextStation != null)
            nextStation.performed += NextViewingStation;
        if (resetCarton != null)
            resetCarton.performed += ReturnCarton;
        CloseAid();
        RefreshDisplay();
        actions.Enable();
    }

    void OnDisable()
    {
        if (activate != null && vision != null && menu != null && navigate != null)
        {
            actions.Disable();
            activate.performed -= Activate;
            vision.performed -= ToggleVision;
            menu.performed -= ToggleMenu;
            if (nextStation != null)
                nextStation.performed -= NextViewingStation;
            if (resetCarton != null)
                resetCarton.performed -= ReturnCarton;
        }

        CloseAid();
        if (aidMenu != null)
            aidMenu.SetActive(false);
        menuOpen = false;
        ResumeLocomotion();
    }

    void OnDestroy()
    {
        if (targetBrackets != null)
        {
            foreach (LineRenderer bracket in targetBrackets)
                Destroy(bracket.gameObject);
        }
        if (outlineMaterial != null)
            Destroy(outlineMaterial);
    }

    void Update()
    {
        if (!menuOpen && (resumeMove || resumeTurn) && navigate.ReadValue<Vector2>().sqrMagnitude < 0.12f)
            ResumeLocomotion();

        if (menuOpen)
        {
            float vertical = navigate.ReadValue<Vector2>().y;
            if (Mathf.Abs(vertical) < 0.35f)
                navigationHeld = false;
            else if (!navigationHeld && Mathf.Abs(vertical) > 0.65f)
            {
                navigationHeld = true;
                menuRow = (menuRow + (vertical < 0f ? 1 : AidRows.Length - 1)) % AidRows.Length;
                RefreshMenu();
            }
        }

        if (targetBrackets != null && targetBrackets[0].enabled)
        {
            float elapsed = Time.unscaledTime - pulseStart;
            float t = elapsed < 4f ? 0.5f - 0.5f * Mathf.Cos(elapsed * Mathf.PI) : 0.65f;
            outlineMaterial.SetColor("_BaseColor", Color.Lerp(new Color(0.23f, 0.52f, 0.43f),
                new Color(0.71f, 0.96f, 0.82f), t));
        }
    }

    void ToggleVision(InputAction.CallbackContext context)
    {
        if (menuOpen)
        {
            SetMenu(false);
            return;
        }

        simulateAMD = !simulateAMD;
        CloseAid();
        RefreshDisplay();
        Debug.Log($"[AMDReadingDemo] Condition: {RecordingCondition}", this);
    }

    void ToggleMenu(InputAction.CallbackContext context)
    {
        SetMenu(!menuOpen);
    }

    void SetMenu(bool open)
    {
        if (aidMenu == null || aidMenuText == null || mask.xrCamera == null)
            return;

        CloseAid();
        menuOpen = open;
        navigationHeld = true;
        aidMenu.SetActive(open);
        if (open)
        {
            PauseLocomotion();
            aidMenu.transform.SetParent(mask.xrCamera.transform, false);
            aidMenu.transform.SetLocalPositionAndRotation(new Vector3(0f, 0f, 1.45f), Quaternion.identity);
            RefreshMenu();
        }
        RefreshDisplay();
    }

    void PauseLocomotion()
    {
        if (moveProvider != null && moveProvider.enabled)
        {
            resumeMove = true;
            moveProvider.enabled = false;
        }
        if (turnProvider != null && turnProvider.enabled)
        {
            resumeTurn = true;
            turnProvider.enabled = false;
        }
    }

    void ResumeLocomotion()
    {
        if (resumeMove && moveProvider != null)
            moveProvider.enabled = true;
        if (resumeTurn && turnProvider != null)
            turnProvider.enabled = true;
        resumeMove = false;
        resumeTurn = false;
    }

    void NextViewingStation(InputAction.CallbackContext context)
    {
        if (menuOpen || teleportProvider == null || viewingStations == null || viewingStations.Length < 2)
            return;

        int next = (stationIndex + 1) % viewingStations.Length;
        Transform station = viewingStations[next];
        if (station == null || !teleportProvider.QueueTeleportRequest(new TeleportRequest
        {
            destinationPosition = station.position,
            destinationRotation = station.rotation,
            matchOrientation = MatchOrientation.TargetUpAndForward,
            requestTime = Time.time,
        }))
            return;

        stationIndex = next;
        SetStatus(station.name);
    }

    void ReturnCarton(InputAction.CallbackContext context)
    {
        if (medicineCarton == null)
            return;

        medicineCarton.ResetToTray();
        if (!menuOpen)
            SetStatus("Carton returned to the tray.");
    }

    void RefreshMenu()
    {
        aidMenuText.text = "<size=130%>Reading aids</size>\n<size=74%>Thumbstick moves  ·  X / A toggles</size>\n\n"
            + FormatAidRow(0) + "\n"
            + FormatAidRow(1) + "\n"
            + FormatAidRow(2) + "\n\n"
            + "<size=74%>Y / B or stick click closes</size>";
    }

    string FormatAidRow(int row)
    {
        string line = $"{(row == menuRow ? "> " : "  ")}{AidRows[row].Name}    {((enabledAids & AidRows[row].Flag) != 0 ? "ON" : "OFF")}";
        return row == menuRow ? $"<color=#A2F0D9>{line}</color>" : line;
    }

    void Activate(InputAction.CallbackContext context)
    {
        if (menuOpen)
        {
            enabledAids ^= AidRows[menuRow].Flag;
            RefreshMenu();
            return;
        }
        if (!simulateAMD)
            return;
        if (selected != null)
        {
            CloseAid();
            RefreshDisplay();
            return;
        }
        if (enabledAids == Aid.None)
        {
            SetStatus("Click the thumbstick to enable a reading aid.");
            return;
        }
        if (!TrySelect(out ReadingTarget target))
            return;

        selected = target;
        activeAidNames = string.Join(" + ", AidRows.Where(row => (enabledAids & row.Flag) != 0).Select(row => row.Name));
        if ((enabledAids & Aid.Magnifier) != 0 && magnifierWindow != null && magnifiedText != null)
        {
            magnifiedText.text = selected.label.text;
            magnifiedText.fontSize = selected.label.fontSize * magnification;
            Transform label = selected.label.transform;
            magnifierWindow.transform.SetPositionAndRotation(label.position - label.up * 0.78f - label.forward * 0.28f, label.rotation);
            magnifierWindow.SetActive(true);
        }
        if ((enabledAids & Aid.CornerMarkers) != 0 && pulseMaterial != null)
            ShowPulse(selected.gazeArea);
        if ((enabledAids & Aid.Voice) != 0 && selected.narration != null)
        {
            speech.clip = selected.narration;
            speech.Play();
        }

        activationCount++;
        RefreshDisplay();
        Debug.Log($"[AMDReadingDemo] {selected.label.name} · {activeAidNames} (activation {activationCount}).", this);
    }

    bool TrySelect(out ReadingTarget target)
    {
        target = null;
        if (gaze == null || !gaze.TryGetGaze(out var left, out var right, out bool perEye))
        {
            SetStatus("Gaze unavailable. Look at a label and try X / A again.");
            return false;
        }

        Ray selectionRay = perEye
            ? new Ray((left.origin + right.origin) * 0.5f, (left.direction + right.direction).normalized)
            : left;
        float distance = mask.maxFixationDistance;
        if (readingTargets != null)
        {
            foreach (ReadingTarget candidate in readingTargets)
            {
                if (candidate?.label == null || candidate.gazeArea == null
                    || !candidate.gazeArea.Raycast(selectionRay, out var hit, distance))
                    continue;

                target = candidate;
                distance = hit.distance;
            }
        }
        if (target != null)
            return true;

        SetStatus("No label selected. Look at a label and press X / A again.");
        return false;
    }

    void ShowPulse(BoxCollider area)
    {
        if (targetBrackets == null)
        {
            outlineMaterial = new Material(pulseMaterial);
            targetBrackets = new LineRenderer[4];
            for (int index = 0; index < targetBrackets.Length; index++)
            {
                LineRenderer bracket = new GameObject("Reading target bracket").AddComponent<LineRenderer>();
                bracket.transform.SetParent(transform, false);
                bracket.sharedMaterial = outlineMaterial;
                bracket.useWorldSpace = true;
                bracket.positionCount = 3;
                bracket.widthMultiplier = 0.018f;
                bracket.shadowCastingMode = ShadowCastingMode.Off;
                bracket.receiveShadows = false;
                targetBrackets[index] = bracket;
            }
        }

        Vector3 center = area.center;
        center.z -= area.size.z * 0.5f + 0.023f;
        Vector2 halfSize = (Vector2)area.size * 0.5f;

        for (int index = 0; index < targetBrackets.Length; index++)
        {
            float horizontal = index % 2 == 0 ? -1f : 1f;
            float vertical = index < 2 ? -1f : 1f;
            Vector3 corner = center + new Vector3(halfSize.x * horizontal, halfSize.y * vertical, 0f);
            Vector3 alongTop = new Vector3(halfSize.x * horizontal * 0.50f, 0f, 0f);
            Vector3 alongSide = new Vector3(0f, halfSize.y * vertical * 0.64f, 0f);
            LineRenderer bracket = targetBrackets[index];
            bracket.SetPosition(0, area.transform.TransformPoint(corner - alongTop));
            bracket.SetPosition(1, area.transform.TransformPoint(corner));
            bracket.SetPosition(2, area.transform.TransformPoint(corner - alongSide));
            bracket.enabled = true;
        }

        pulseStart = Time.unscaledTime;
    }

    void CloseAid()
    {
        selected = null;
        if (magnifierWindow != null)
            magnifierWindow.SetActive(false);
        if (targetBrackets != null)
        {
            foreach (LineRenderer bracket in targetBrackets)
                bracket.enabled = false;
        }
        if (speech != null)
            speech.Stop();
    }

    void RefreshDisplay()
    {
        mask.mode = simulateAMD && !menuOpen ? MaskMode.V1 : MaskMode.Off;
        if (menuOpen)
            SetStatus("Assistive settings");
        else if (!simulateAMD)
            SetStatus("Normal vision   |   Right trigger: next station   |   Y / B: simulate AMD");
        else if (selected == null)
            SetStatus("Simulated AMD   |   Look at a label and press X / A");
        else
            SetStatus("Aids active   |   X / A: close   |   Y / B: normal vision");
    }

    void SetStatus(string message)
    {
        if (statusText != null)
            statusText.text = message;
    }
}
