using UnityEngine.UI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Jump;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Gravity;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

[RequireComponent(typeof(AMDMaskController))]
public sealed class AMDKitchenStudy : MonoBehaviour
{
    enum Trial { None, Find, Bottle }
    enum Condition { Normal, NoAid, Fixed, Adaptive, Sound, Follow }
    static readonly string[] Conditions = { "Normal vision", "AMD without help", "AMD with fixed help", "AMD with adaptive help", "AMD with speech aid", "AMD with aid beside the blind spot" };
    static readonly int[] FindSlots = { 4, 9, 7, 11 };
    [SerializeField] InputActionAsset controls;
    [SerializeField] int sessionSeed = 6173;
    [SerializeField] TMP_FontAsset font;
    [SerializeField] Material plaster, oak, sage, paper, glass, dark, accent;
    [SerializeField] AudioClip[] findPrompts;
    AMDMaskController mask;
    AMDKitchenLayout kitchen;
    AMDKitchenLog log;
    AMDKitchenGazeCheck gazeCheck;
    AudioSource voice;
    AudioClip success, errorTone;
    InputAction activate, secondaryTick, submit, zoomStick;
    int zoom = 2, peakZoom;
    [SerializeField, Tooltip("Magnifier zoom range. Right stick up/down steps through it in 1x steps; each round starts at the minimum.")]
    int minZoom = 2, maxZoom = 4;
    int MinZoom => Mathf.Max(1, minZoom);
    int MaxZoom => Mathf.Max(MinZoom, maxZoom);
    enum MagnifierView { LiveCamera, Frozen, LabelText }
    [SerializeField, Tooltip("Starting choice for the operator panel's Magnifier view. " +
        "Live Camera: a magnified camera view that updates every frame (follow help only). " +
        "Frozen: one magnified snapshot of where you were looking when you pressed Help; zooming re-takes it from " +
        "the same viewpoint. Fixed and adaptive help always use Frozen unless Label Text is chosen. " +
        "Label Text: the original magnifier, which re-typesets the dose label large. Label Text applies only to the " +
        "Read task; it knows the text in advance, so treat it as a comparison, not a realistic aid.")]
    MagnifierView magnifierView = MagnifierView.LiveCamera;
    /// <summary>
    /// The view a round actually uses. Label text needs the Read task; only follow help can be live
    /// (a window that stays put or moves aside shows a snapshot).
    /// </summary>
    MagnifierView EffectiveView(Condition c,Trial t)
    {
        var v = magnifierView;
        if (v == MagnifierView.LabelText && t != Trial.Bottle) v = MagnifierView.LiveCamera;
        if (v == MagnifierView.LiveCamera && c != Condition.Follow) v = MagnifierView.Frozen;
        return v;
    }
    bool FrozenView => EffectiveView(condition,trial) == MagnifierView.Frozen;
    Vector3 frozenPosition;
    Quaternion frozenRotation;
    bool frozenReady;
    /// <summary>True when this round's magnifier shows the re-typeset label instead of the camera.</summary>
    bool TextView => EffectiveView(condition,trial) == MagnifierView.LabelText;
    bool zoomStickHeld;
    NearFarInteractor[] pointers;
    XRRayInteractor[] fallbackPointers;
    Transform hud, card, helpPill, glyph, hudBounds;
    TMP_Text title, body, helpLabel;
    LineRenderer toastMark, crossStroke;
    string taskTitle, compactTask;
    [SerializeField] string participant = "P01";
    string lastResult = "No rounds yet";
    string toastText;
    int pointedDose, submittedDose;
    MaterialPropertyBlock answerTint;
    static readonly string[] AnswerHints = {
        "", "1 tablet", "2 tablets", "3 tablets", "4 tablets"
    };
    Color toastColor;
    double toastUntil;

    AMDKitchenItem target;
    Trial trial, pendingTask = Trial.Find;
    Condition condition, pendingCondition = Condition.Fixed;
    // Blind spots, chosen per round on the operator panel. "Same" uses one set of choices for both eyes;
    // "Different" gives each eye its own (size 0 = healthy eye).
    sealed class EyeChoice
    {
        internal int pattern, bumps = 1, shape, warp = 1;
        internal float size = 15;
        internal EyeChoice Copy() => (EyeChoice)MemberwiseClone();
    }
    // Size: Central = blind-spot diameter; Scattered / Large + small = radius of the area around gaze ("spread").
    static readonly int[] SizeValues = { 0, 5, 10, 15, 20 };
    static readonly string[] PatternNames = { "Central", "Scattered", "Large + small" };
    static readonly string[] PatternKeys = { "central", "scattered", "large_small" };
    static readonly string[] BumpNames = { "Smooth", "Bumpy", "Very bumpy" };
    static readonly float[] BumpValues = { 0f, .15f, .3f };
    static readonly string[] WarpNames = { "No warp", "Mild warp", "Strong warp" };
    static readonly float[] WarpValues = { 0f, 1f, 2f };
    const int ShapeCount = 4;
    readonly EyeChoice sameEyes = new EyeChoice();
    readonly EyeChoice leftChoice = new EyeChoice();
    readonly EyeChoice rightChoice = new EyeChoice { size = 0, shape = 1 };
    EyeChoice roundLeft = new EyeChoice(), roundRight = new EyeChoice();
    int editEye;   // which eye the panel edits when Eyes = Different: 0 left, 1 right
    EyeChoice Editing => !differentEyes ? sameEyes : editEye == 0 ? leftChoice : rightChoice;
    bool differentEyes;
    int desktopEye = 2;   // desktop preview: 0 left eye, 1 right eye, 2 both side by side
    bool DesktopBoth => desktopEye == 2;
    string roundEyes = "", roundKey = "";

    static string Describe(EyeChoice c)
        => c.size == 0 ? "healthy" : $"{PatternNames[c.pattern].ToLowerInvariant()} {c.size}°";

    /// <summary>Pattern, size, bumpiness, shape and distortion for the trial log.</summary>
    static string EyeCsv(EyeChoice c)
        => c.size == 0 ? "healthy,0,,,"
            : FormattableString.Invariant($"{PatternKeys[c.pattern]},{c.size},{BumpValues[c.bumps]:0.##},{c.shape + 1},{WarpValues[c.warp]:0.#}");

    static void ApplyEye(EyeMask eye, EyeChoice c)
    {
        eye.enabled = c.size > 0;
        eye.pattern = (BlindSpotPattern)c.pattern;
        eye.diameter = c.size;
        eye.seed = c.shape + 1;
        eye.irregularity = BumpValues[c.bumps];
        eye.distortion = WarpValues[c.warp];
    }
    [SerializeField, Min(1)] int pantrySeconds = 90;
    Trial previousTask;
    int previousPromptIndex;
    JumpProvider jump;
    bool restoreJump;
    GravityProvider rigGravity;
    bool restoreGravity;
    readonly Dictionary<string,(double? Fixed,double? Adaptive)> pairedTimes = new();
    int dose, trialId, findIndex, errors, activations, panelMoves;
    double started, nextSample, tracked, occluded, coreOccluded, outside;
    System.Random doses;
    readonly int[] itemsByShelfSlot = new int[12];
    int previousTargetSlot = -1, layoutSeed;
    bool aidShown, validGaze;
    bool desktopTrial;
    bool? trayReady;
    AMDKitchenItem gazeTrayItem;
    double gazeTrayUntil;
    const double TrayGraceSeconds = .10;
    readonly AMDKitchenPanelPlacement placement = new();
    readonly float[] cornerOverlap = new float[4], cornerCooldown = new float[4], cornerOffset = new float[4];
    LineRenderer[] corners;
    Material cornerMaterial;
    Pose magnifierAnchor;
    // Live camera magnifier (#20, #28): renders the scene with the mask off, shows it beside the blind spot.
    Camera lens;
    RenderTexture lensTexture;
    Material lensMaterial, trailMaterial, imagePaper;
    Renderer[] magnifierRenderers;
    Vector3 lensAimPoint, lensDirection;
    LineRenderer trail;
    double trailUntil;
    const float TrailSeconds = .4f, TrailWidth = .006f;
    /// <summary>True when this round's help is the camera magnifier.</summary>
    /// <summary>Find with fixed or adaptive help: X/A marks the item, B/Y adds a frozen magnifier on top.</summary>
    bool ExtraLensRound => trial == Trial.Find && condition is Condition.Fixed or Condition.Adaptive;
    bool extraLensShown;
    int lensOpens;
    /// <summary>True while the magnifier window is up, whichever button opened it.</summary>
    bool LensActive => (aidShown && LensCondition) || extraLensShown;
    bool LensCondition => condition == Condition.Follow
        || (trial == Trial.Bottle && condition is Condition.Fixed or Condition.Adaptive);
    Coroutine introduction;
    AudioClip roundPrompt;
    string objective;
    internal string LastComparison { get; private set; }
    internal Vector2 LastComparisonTimes { get; private set; }
    internal string RecordingCondition => freeLook ? $"Free look {pendingCondition}" : trial == Trial.None ? $"Next: {pendingTask} · {Conditions[(int)pendingCondition]}" : $"{Conditions[(int)condition]} · {objective}";
    double Elapsed => Time.realtimeSinceStartupAsDouble - started;
    internal AMDKitchenLayout BuildLayout(Transform room, bool editorPreview = false)
        => new(room, font, plaster, oak, sage, paper, glass, dark, accent, editorPreview);


    Unity.XR.CoreUtils.XROrigin kitchenRig;
    Button floorDown, floorReset, floorUp;
    int floorCm;

    bool placedOnMat;
    float trackedTime;

    void CenterOnMat()
    {
        if (!kitchenRig || gazeCheck.Active) return;
        var head = mask.xrCamera.transform;
        var mat = kitchen.StandingMat;
        Vector3 forward = Vector3.ProjectOnPlane(head.forward, Vector3.up);
        if (forward.sqrMagnitude > .01f)
            kitchenRig.transform.RotateAround(head.position, Vector3.up,
                Vector3.SignedAngle(forward, mat.forward, Vector3.up));
        // Use a standing eye height even when the runtime reports a bad floor.
        Vector3 target = mat.TransformPoint(Vector3.up) + Vector3.up * 1.60f;
        kitchenRig.transform.position += target - head.position;
        floorCm = 0;
        floorReset.GetComponentInChildren<TMP_Text>().text = "Center on mat";
        placedOnMat = true;
        trackedTime = 0;
        Debug.Log($"Kitchen centered on mat. Head {head.position}, rig {kitchenRig.transform.position}");
    }

    void PlaceWhenTracked()
    {
        if (!kitchenRig || !UnityEngine.XR.XRSettings.isDeviceActive) return;
        var head = mask.xrCamera.transform;
        if (placedOnMat && head.position.y > kitchen.StandingMat.position.y) return;
        var hmd = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(UnityEngine.XR.XRNode.Head);
        if (!hmd.TryGetFeatureValue(UnityEngine.XR.CommonUsages.isTracked, out bool tracked) || !tracked)
        {
            trackedTime = 0;
            return;
        }
        trackedTime += Time.unscaledDeltaTime;
        if (trackedTime >= .4f) CenterOnMat();
    }

    // Move the headset and hands together. Leave the runtime's room calibration intact.
    void SetFloor(int cm)
    {
        if (!kitchenRig || gazeCheck.Active) return;
        cm = Mathf.Clamp(cm,-150,150);
        kitchenRig.transform.position += Vector3.up * ((floorCm - cm) * .01f);
        floorCm = cm;
        floorReset.GetComponentInChildren<TMP_Text>().text = floorCm == 0 ? "Center on mat" : $"Center {floorCm:+0;-0;0} cm";
        Debug.Log($"Kitchen floor adjustment {floorCm} cm, eye height {mask.xrCamera.transform.position.y:F2} m");
    }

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
        BuildHud();
        BuildLens();
        foreach (var item in kitchen.Pantry) item.Released += OnPantryRelease;
        doses = new System.Random();
        findIndex = (int)((uint)sessionSeed % FindSlots.Length);
        voice = gameObject.AddComponent<AudioSource>();
        voice.playOnAwake = false;
        success = MakeTone("Correct",760f,.17f);
        errorTone = MakeTone("Incorrect",180f,.18f);
        var map = controls?.FindActionMap("Reading Demo");
        activate = map?.FindAction("Toggle Magnifier")?.Clone() ?? new InputAction("Help",InputActionType.Button);
        activate.AddBinding("<XRController>{LeftHand}/{PrimaryButton}");
        activate.AddBinding("<XRController>{RightHand}/{PrimaryButton}");
        secondaryTick = map?.FindAction("Toggle Vision Mode")?.Clone() ?? new InputAction("Secondary tick",InputActionType.Button);
        secondaryTick.AddBinding("<XRController>{LeftHand}/{SecondaryButton}");
        secondaryTick.AddBinding("<XRController>{RightHand}/{SecondaryButton}");
        submit = new InputAction("Submit dose",InputActionType.Button);
        submit.AddBinding("<XRController>{RightHand}/{TriggerButton}");
        submit.AddBinding("<ReverbG2Controller>{RightHand}/triggerPressed");
        submit.AddBinding("<OculusTouchController>{RightHand}/triggerPressed");
        pointers = FindObjectsByType<NearFarInteractor>(FindObjectsInactive.Include,FindObjectsSortMode.None);
        fallbackPointers = FindObjectsByType<XRRayInteractor>(FindObjectsInactive.Include,FindObjectsSortMode.None);
        kitchenRig = mask.xrCamera.GetComponentInParent<Unity.XR.CoreUtils.XROrigin>();
        jump = kitchenRig?.GetComponentInChildren<JumpProvider>();
        rigGravity = kitchenRig?.GetComponentInChildren<GravityProvider>(true);
        zoomStick = new InputAction("Bottle magnification",InputActionType.Value,expectedControlType:"Vector2");
        zoomStick.AddBinding("<XRController>{RightHand}/thumbstick");
        log = new AMDKitchenLog();
        gazeCheck = new AMDKitchenGazeCheck(mask);
        BuildDesktop();
        mouseGaze = (mask.gazeSource as AutoGazeSource)?.mouse ?? mask.gazeSource as MouseGazeSource;
        if (mouseGaze) mouseGaze.screenToRay = MouseInPreview;
        DrawHud();
    }

    void OnEnable()
    {
        desktop.gameObject.SetActive(true);
        StartCoroutine(CaptureDesktop());
        zoomStick?.Enable();
        secondaryTick?.Enable();
        activate?.Enable();
        submit?.Enable();
        restoreJump = jump != null && jump.enabled;
        if (restoreJump) jump.enabled = false;
        // The kitchen has a finite floor. Keep tracked height even if the rig loses ground contact.
        restoreGravity = rigGravity != null && rigGravity.useGravity;
        if (restoreGravity) rigGravity.useGravity = false;
    }
    void OnDisable()
    {
        // Leaving Play mode can destroy the kitchen objects before this runs: log the round, touch nothing else.
        if (trial != Trial.None) Finish("interrupted",teardown:true);
        if (restoreJump && jump != null) jump.enabled = true;
        if (restoreGravity && rigGravity != null) rigGravity.useGravity = true;
        zoomStick?.Disable();
        secondaryTick?.Disable();
        activate?.Disable();
        submit?.Disable();
        gazeCheck?.Dispose();
        if (hud) hud.gameObject.SetActive(true);
        StopAllCoroutines();
        if (desktop) desktop.gameObject.SetActive(false);
    }
    void OnDestroy()
    {
        if (mouseGaze && mouseGaze.screenToRay == MouseInPreview) mouseGaze.screenToRay = null;
        zoomStick?.Dispose();
        secondaryTick?.Dispose();
        activate?.Dispose();
        submit?.Dispose();
        ReleaseDesktop();
        log?.Dispose();
        Destroy(success);
        Destroy(errorTone);
        kitchen?.ReleaseTrayMaterial();
        Destroy(cornerMaterial);
        Destroy(trailMaterial);
        Destroy(lensMaterial);
        if (lensTexture) { lensTexture.Release(); Destroy(lensTexture); }
        if (lens) Destroy(lens.gameObject);
    }

    void Update()
    {
        UpdateDesktop();
        bool magnify = secondaryTick.WasPressedThisFrame() || DesktopKey(Key.M);
        if (magnify && !(trial != Trial.None && ExtraLensRound)) voice.PlayOneShot(success,.07f);
        if (gazeCheck.Active)
        {
            gazeCheck.Tick();
            if (!gazeCheck.Active) EndCheck("Eye check complete");
            return;
        }
        if (trial == Trial.Find && Elapsed >= pantrySeconds)
        {
            Finish("timed_out");
            return;
        }
        bool help = activate.WasPressedThisFrame() || DesktopKey(Key.H), confirm = submit.WasPressedThisFrame();
        if (trial == Trial.None)
        {
            if (help) voice.PlayOneShot(success,.09f);
            return;
        }
        if (condition == Condition.Sound && !voice.isPlaying) aidShown = false;
        if (help) UseHelp();
        if (magnify && ExtraLensRound) ToggleExtraLens();
        if (LensActive) UpdateZoom();
        if (trial == Trial.Bottle)
        {
            // Only the answer buttons use the controller pointer.
            Transform hand = RightAimOrigin();
            Ray aim = hand != null ? new Ray(hand.position, hand.forward) : default;
            // Use the same ray hit for hover and submission. A miss clears the choice.
            PointAtDose(DoseUnderRay(aim));
            if (confirm && pointedDose > 0) { SubmitDose(pointedDose); return; }
            if (confirm) Toast("Point at a number first",Color.white);
            if (pointedDose > 0) toastUntil = 0;
        }
        validGaze = TryGaze(out Ray gaze);
        if (validGaze && !desktopTrial && Time.unscaledTimeAsDouble >= nextSample)
        {
            nextSample = Time.unscaledTimeAsDouble + 1d/30d;
            log.Gaze(trialId,Time.realtimeSinceStartupAsDouble,gaze,
                Physics.Raycast(gaze,out var g,8f) ? g.collider.name : "");
        }
    }

    static AudioClip Clip(string key) => Resources.Load<AudioClip>("KitchenVoice/" + key);
    void PlayClip(AudioClip clip)
    {
        if (introduction != null) { StopCoroutine(introduction); introduction = null; }
        voice.Stop();
        if (clip != null) { voice.clip = clip; voice.Play(); }
        else Debug.LogWarning("[AMDKitchen] Missing speech clip.");
    }
    IEnumerator Announce(AudioClip first)
    {
        if (first != null)
        {
            voice.clip = first;
            voice.Play();
            yield return new WaitWhile(() => voice.isPlaying);
        }
        voice.clip = Clip("help_" + HelpKey);
        if (voice.clip != null) voice.Play();
        introduction = null;
    }
    string HelpKey => condition switch
    {
        Condition.Normal or Condition.NoAid => "off",
        Condition.Sound => trial == Trial.Find ? "gaze_names" : "gaze_label",
        Condition.Follow => "magnifier",
        _ => trial == Trial.Find ? "corners" : "magnifier",
    };
    void BuildHud()
    {
        hud = new GameObject("Participant prompts").transform;
        hud.SetParent(transform,false);
        card = AMDKitchenLayout.Plate(hud,"Task card",Vector3.zero,new Vector2(.55f,.115f));
        title = kitchen.Text("Task","",new Vector3(0,0,-.003f),.51f,.055f,.027f,Quaternion.identity,Color.white,card);
        title.fontWeight = FontWeight.SemiBold;
        toastMark = FeedbackStroke();
        crossStroke = FeedbackStroke();
        body = kitchen.Text("Instruction","",new Vector3(0,-.027f,-.003f),.515f,.052f,.018f,Quaternion.identity,Color.white,card);
        helpPill = AMDKitchenLayout.Plate(hud,"Help",new Vector3(0,-.080f,0),new Vector2(.41f,.048f));
        glyph = kitchen.ButtonGlyph(helpPill,"A",new Vector3(-.176f,0,-.002f),.034f);
        helpLabel = kitchen.Text("Help action","",new Vector3(.017f,0,-.004f),.35f,.045f,.018f,Quaternion.identity,Color.white,helpPill);
        helpLabel.enableAutoSizing = true;
        helpLabel.fontSizeMax = helpLabel.fontSize;
        helpLabel.fontSizeMin = helpLabel.fontSize * .55f;
        hudBounds = new GameObject("Prompt mask exemption").transform;
        hudBounds.SetParent(hud,false);
        mask.SetTaskStatusBoard(hudBounds);
        foreach (TMP_Text line in new[] { title,body,helpLabel })
        {
            line.enableAutoSizing = true;
            line.fontSizeMax = line.fontSize;
            line.fontSizeMin = line.fontSize*.4f;
            line.overflowMode = TextOverflowModes.Truncate;
        }
        FollowHud(true);
    }

    LineRenderer FeedbackStroke()
    {
        var stroke = new GameObject("Feedback symbol").AddComponent<LineRenderer>();
        stroke.transform.SetParent(card,false);
        stroke.transform.localPosition = new Vector3(-.115f,0,-.005f);
        stroke.useWorldSpace = false;
        stroke.sharedMaterial = card.GetComponent<SpriteRenderer>().sharedMaterial;
        stroke.widthMultiplier = .0035f;
        stroke.numCapVertices = 3;
        stroke.sortingOrder = 1;
        stroke.enabled = false;
        return stroke;
    }

    void FollowHud(bool snap)
    {
        var head = mask.xrCamera.transform;
        float smoothing = snap ? 1f : 1f - Mathf.Pow(.9f,Time.unscaledDeltaTime*60);
        hud.rotation = Quaternion.Slerp(hud.rotation,head.rotation,smoothing);
        hud.position = head.position + hud.rotation * (Quaternion.Euler(22,0,0) * Vector3.forward * 1.2f);
    }

    void DrawHud()
    {
        bool toast = Time.unscaledTimeAsDouble < toastUntil;
        bool running = trial != Trial.None;
        bool intro = running && Elapsed < 3;
        bool preview = trial == Trial.Bottle && pointedDose > 0;
        bool receipt = toast && submittedDose > 0;
        bool details = !freeLook && (receipt || preview || (!toast && (!running || intro)));
        bool helpVisible = running && !details && !toast;
        toastMark.enabled = toast && (toastText == "Correct" || toastText == "Not quite");
        crossStroke.enabled = toastMark.enabled && toastText == "Not quite";
        title.text = freeLook ? "Look around" : toast ? toastText : !running ? "Welcome to the kitchen"
            : preview ? AnswerHints[pointedDose] : intro ? taskTitle : trayReady == true ? "Release grip to drop"
            : compactTask;
        title.rectTransform.sizeDelta = new Vector2(details ? .50f : .42f,.047f);
        title.color = toast ? toastColor : preview ? Gold : Color.white;
        if (toastMark.enabled)
            toastMark.transform.localPosition = crossStroke.transform.localPosition =
                new Vector3(-.145f,receipt ? .022f : 0,-.005f);
        body.gameObject.SetActive(details);
        if (details) body.text = receipt ? "You chose " + AnswerHints[submittedDose] + "."
            : preview ? "Pull the right trigger to submit."
            : !running ? "The round will start soon."
            : trial == Trial.Find ? "Put it on the tray." : "Lift the bottle and choose a number.";
        title.transform.localPosition = new Vector3(0,details ? .022f : 0,-.003f);
        float height = details ? .115f : .055f;
        var plate = card.GetComponent<SpriteRenderer>();
        var targetSize = new Vector2(details ? .55f : .46f,height);
        if (details) plate.size = targetSize;
        else if ((plate.size-targetSize).sqrMagnitude > .00000001f)
            plate.size = Vector2.Lerp(plate.size,targetSize,1f-Mathf.Exp(-15f*Time.unscaledDeltaTime));
        helpPill.localPosition = Vector3.down*(plate.size.y*.5f+.029f);
        helpPill.gameObject.SetActive(helpVisible);
        if (helpVisible)
        {
            bool available = condition != Condition.Normal && condition != Condition.NoAid;
            glyph.gameObject.SetActive(available);
            helpLabel.color = Color.white;
            helpLabel.text = !available ? "No help this round"
                : condition == Condition.Sound ? trial == Trial.Find ? "Look at a package to hear its name" : "Look at the bottle to hear the dose"
                : aidShown ? "Hide"
                : condition == Condition.Follow ? "Magnify what you look at"
                : trial == Trial.Find ? "Mark the item" : "Magnify the label";
            if (available && ExtraLensRound)
                helpLabel.text = (aidShown ? "Hide marks" : "Mark the item") + "  ·  B/Y " + (extraLensShown ? "hide magnifier" : "magnifier");
        }
        float extra = helpVisible ? .055f : 0;
        hudBounds.localPosition = Vector3.down*(extra*.5f);
        hudBounds.localScale = new Vector3(plate.size.x,plate.size.y+extra,.01f);
    }

    void Toast(string text,Color color)
    {
        if (text == "Correct" || text == "Not quite")
        {
            toastMark.startColor = toastMark.endColor = crossStroke.startColor = crossStroke.endColor = color;
            bool check = text == "Correct";
            toastMark.positionCount = check ? 3 : 2;
            toastMark.SetPosition(0,new Vector3(-.010f,check ? 0 : .009f,0));
            toastMark.SetPosition(1,new Vector3(check ? -.003f : .009f,-.008f,0));
            if (check) toastMark.SetPosition(2,new Vector3(.012f,.010f,0));
            crossStroke.positionCount = 2;
            crossStroke.SetPosition(0,new Vector3(-.010f,-.008f,0));
            crossStroke.SetPosition(1,new Vector3(.009f,.009f,0));
        }
        toastText = text;
        toastColor = color;
        toastUntil = Time.unscaledTimeAsDouble + 1.5;
    }

    bool freeLook, showOperatorOverlays, calibrated, simulationChanged;
    Button freeButton, overlayButton, calibrationButton;
    TMP_Text warning;
    Slider diameter;

    void SetFreeLook(bool active)
    {
        freeLook = active;
        toastUntil = 0;
        kitchen.Status.text = kitchen.Prompt.text = "";
        kitchen.SetReadPrompt(false,"");
        if (active) ApplySimulation();
        else mask.mode = MaskMode.Off;
    }

    void Resize(float degrees)
    {
        if (gazeCheck.Active || pendingCondition == Condition.Normal) return;
        float value = degrees == 0 && differentEyes ? 0 : Mathf.Clamp(Mathf.Round(degrees * 2) / 2, 2, 25);
        if (Editing.size == value) return;
        Editing.size = value;
        ApplyLiveChange("size", value);
        RefreshDesktop();
    }

    void CycleBumpiness()
    {
        var eye = Editing;
        eye.bumps = (eye.bumps + 1) % BumpValues.Length;
        ApplyLiveChange("bumpiness", BumpValues[eye.bumps]);
    }

    void CycleShape()
    {
        var eye = Editing;
        eye.shape = (eye.shape + 1) % ShapeCount;
        ApplyLiveChange("shape", eye.shape + 1);
    }

    void CycleWarp()
    {
        var eye = Editing;
        eye.warp = (eye.warp + 1) % WarpValues.Length;
        ApplyLiveChange("warp", WarpValues[eye.warp]);
    }

    void ApplyLiveChange(string parameter, float value)
    {
        if (trial != Trial.None)
        {
            simulationChanged = true;
            string eye = !differentEyes ? "both" : editEye == 0 ? "left" : "right";
            string key = parameter == "size" ? $"size_{eye}_deg" : $"{parameter}_{eye}";
            log.SimulationChange(trialId, Time.realtimeSinceStartupAsDouble, key, value);
        }
        if (freeLook || trial != Trial.None) ApplySimulation();
    }

    void ApplySimulation()
    {
        mask.mode = pendingCondition == Condition.Normal ? MaskMode.Off : MaskMode.V1;
        if (sameEyes.size == 0) sameEyes.size = 15;   // "Same" has no healthy option
        mask.eyes = differentEyes ? EyeSettings.Different : EyeSettings.Same;
        mask.pattern = (BlindSpotPattern)sameEyes.pattern;
        mask.SetScotomaDiameter(sameEyes.size);
        mask.shapeSeed = sameEyes.shape + 1;
        mask.irregularity = BumpValues[sameEyes.bumps];
        mask.distortion = WarpValues[sameEyes.warp];
        if (differentEyes)
        {
            mask.leftEye ??= new EyeMask();
            mask.rightEye ??= new EyeMask();
            ApplyEye(mask.leftEye,leftChoice);
            ApplyEye(mask.rightEye,rightChoice);
        }
        roundEyes = pendingCondition == Condition.Normal ? ""
            : differentEyes ? $"L {Describe(leftChoice)} · R {Describe(rightChoice)}" : Describe(sameEyes);
    }

    void StartRound(bool repeat = false)
    {
        if (trial != Trial.None) Finish("interrupted");
        if (gazeCheck.Active) gazeCheck.Dispose();
        kitchen.Bottle.Restore();
        foreach (var item in kitchen.Pantry) item.Restore();
        repeat &= pendingTask == previousTask;
        desktopTrial = !UnityEngine.XR.XRSettings.isDeviceActive;
        trial = previousTask = pendingTask;

        condition = pendingCondition;
        freeLook = simulationChanged = false;
        ApplySimulation();
        roundLeft = (differentEyes ? leftChoice : sameEyes).Copy();
        roundRight = (differentEyes ? rightChoice : sameEyes).Copy();
        roundKey = pendingCondition == Condition.Normal ? "" : EyeCsv(roundLeft) + "|" + EyeCsv(roundRight);
        toastUntil = 0;
        submittedDose = 0;
        trialId++;
        errors = activations = panelMoves = peakZoom = lensOpens = 0;
        zoom = MinZoom;
        tracked = occluded = coreOccluded = outside = 0;
        gazeTrayItem = null;
        trayReady = null;
        kitchen.SetTrayReady(false);

        if (trial == Trial.Find)
        {
            if (!repeat)
            {
                previousPromptIndex = findIndex;
                findIndex = (findIndex+1)%FindSlots.Length;
                target = kitchen.Pantry[FindSlots[previousPromptIndex]];
                layoutSeed = unchecked(sessionSeed*397 ^ trialId);
                ShufflePantry(layoutSeed);
            }
            roundPrompt = findPrompts != null && previousPromptIndex < findPrompts.Length ? findPrompts[previousPromptIndex] : null;
            taskTitle = "Find the " + target.name.ToLowerInvariant();
            compactTask = "Bring the " + target.name.ToLowerInvariant() + " to the tray";
            objective = taskTitle + ". Put it on the tray.";
        }
        else
        {
            if (!repeat) dose = doses.Next(1,5);
            kitchen.DoseLabel.text = $"Take {dose} {(dose == 1 ? "tablet" : "tablets")}\ndaily";
            roundPrompt = Clip("read_bottle");
            taskTitle = "Read the dose";
            compactTask = "Choose the daily tablet count";
            objective = "Read the bottle dose. Point at the matching number and pull the right trigger.";
        }

        kitchen.Status.text = "";
        started = Time.realtimeSinceStartupAsDouble;
        nextSample = 0;
        ReplayInstructions();
    }

    void ReplayInstructions()
    {
        if (condition == Condition.Sound) aidShown = false;
        if (introduction != null) StopCoroutine(introduction);
        voice.Stop();
        introduction = StartCoroutine(Announce(roundPrompt));
    }
    void UseHelp()
    {
        if (condition is Condition.Normal or Condition.NoAid) return;
        if (condition == Condition.Sound)
        {
            // Take one sample on the button edge. No target snapping or controller fallback.
            if (!TryGaze(out Ray gaze))
            {
                Toast("Gaze unavailable", Color.white);
                return;
            }
            SpeakAtGaze(gaze);
            return;
        }
        if (aidShown) { if (ExtraLensRound) HideCorners(); else HideHelp(); }
        else
        {
            if (LensCondition && !OpenLens()) return;
            activations++;
            aidShown = true;
        }
    }

    void SpeakAtGaze(Ray gaze)
    {
        // A nearer object blocks the readout, even if the requested item is behind it.
        var item = Physics.Raycast(gaze, out var hit, 5f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
            ? hit.collider.GetComponentInParent<AMDKitchenItem>() : null;
        string key = null;
        if (item != null && trial == Trial.Find && Array.IndexOf(kitchen.Pantry, item) >= 0)
            key = "name_" + item.name.Replace(' ', '_');
        else if (trial == Trial.Bottle && item == kitchen.Bottle)
            key = "dose_" + dose;

        if (key == null)
        {
            Toast(trial == Trial.Find ? "Look at a package" : "Look at the bottle", Color.white);
            return;
        }
        var clip = Clip(key);
        if (clip == null)
        {
            Debug.LogWarning($"[AMDKitchen] Missing speech clip: {key}");
            Toast("Audio unavailable", Color.white);
            return;
        }
        toastUntil = 0;
        activations++;
        aidShown = true;
        PlayClip(clip);
    }

    /// <summary>
    /// Opens the camera magnifier. Fixed and Adaptive: the panel goes in the first free slot beside the blind
    /// spot (below, right, left, above) and the camera stays aimed at what you were looking at. Follow: the
    /// panel and the camera track your gaze.
    /// </summary>
    bool OpenLens()
    {
        if (!AMDKitchenAidView.TryCreate(mask,out var view)) return false;
        Vector3 gaze = view.GazeDirection;
        Transform head = mask.xrCamera.transform;
        // Fit once on opening so gaze motion never causes the magnifier to pulse.
        float scale = view.FitMagnifier(gaze, out magnifierAnchor, out int slot);
        kitchen.Magnifier.localScale = new Vector3(scale, scale, 1f);
        placement.Begin(condition == Condition.Follow ? -1 : slot);
        // Aim at the point you were looking at, so the view doesn't drift when your head moves.
        var ray = new Ray(head.position,gaze);
        lensAimPoint = Physics.Raycast(ray,out var hit,5f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)
            ? hit.point : ray.GetPoint(1.25f);
        lensDirection = gaze;
        // Frozen: fix the viewpoint now (head position, aimed at the point you looked at); ApplyZoom takes the picture.
        Vector3 aim = lensAimPoint - head.position;
        if (aim.sqrMagnitude < 1e-6f) aim = gaze;
        Vector3 aimUp = Vector3.ProjectOnPlane(head.up,aim);
        if (aimUp.sqrMagnitude < 1e-6f) aimUp = Vector3.up;
        frozenPosition = head.position;
        frozenRotation = Quaternion.LookRotation(aim,aimUp);
        frozenReady = FrozenView && !TextView;
        bool text = TextView;
        kitchen.Magnified.gameObject.SetActive(text);
        kitchen.MagnifierImage.sharedMaterial = text ? imagePaper : lensMaterial;
        if (text) kitchen.Magnified.text = kitchen.DoseLabel.text;
        zoomStickHeld = true;
        lensOpens++;
        ApplyZoom();
        return true;
    }

    void UpdateZoom()
    {
        int step = DesktopKey(Key.UpArrow) ? 1 : DesktopKey(Key.DownArrow) ? -1 : 0;
        if (step != 0)
        {
            zoom = Mathf.Clamp(zoom + step,MinZoom,MaxZoom);
            ApplyZoom();
        }
        Vector2 stick = zoomStick.ReadValue<Vector2>();
        if (stick.sqrMagnitude < .09f) zoomStickHeld = false;
        if (!zoomStickHeld && Mathf.Abs(stick.y) > .65f && Mathf.Abs(stick.y) > Mathf.Abs(stick.x) + .12f)
        {
            zoomStickHeld = true;
            zoom = Mathf.Clamp(zoom + (stick.y > 0f ? 1 : -1),MinZoom,MaxZoom);
            ApplyZoom();
        }
    }

    void ApplyZoom()
    {
        peakZoom = Mathf.Max(zoom,peakZoom);
        kitchen.ZoomBadge.text = $"{zoom}× magnifier";
        if (frozenReady) SubmitLens(frozenPosition,frozenRotation);
        if (!TextView) return;
        // Text view: zoom x the label's size, shrunk only if it would overflow the window.
        kitchen.Magnified.enableAutoSizing = true;
        kitchen.Magnified.fontSizeMin = kitchen.DoseLabel.fontSize;
        kitchen.Magnified.fontSizeMax = kitchen.DoseLabel.fontSize * zoom;
    }

    void HideHelp()
    {
        aidShown = false;
        if (condition == Condition.Sound) voice.Stop();
        CloseLens();
        HideCorners();
    }

    /// <summary>Second aid in Find with fixed or adaptive help: B/Y (M on the keyboard) toggles a frozen magnifier.</summary>
    void ToggleExtraLens()
    {
        if (extraLensShown) { CloseLens(); return; }
        if (OpenLens()) extraLensShown = true;
    }

    void CloseLens()
    {
        extraLensShown = false;
        kitchen.Magnifier.gameObject.SetActive(false);
        frozenReady = false;
        placement.Reset();
        trailUntil = 0;
        if (trail) trail.enabled = false;
    }

    void HideCorners()
    {
        aidShown = false;
        Array.Clear(cornerOffset,0,4);
        Array.Clear(cornerOverlap,0,4);
        Array.Clear(cornerCooldown,0,4);
        if (corners != null) foreach (var c in corners) c.enabled = false;
    }
    Transform RightAimOrigin()
    {
        foreach (var hand in pointers)
            if (hand && hand.isActiveAndEnabled && hand.handedness == InteractorHandedness.Right)
                return hand.curveOrigin ?? hand.transform;
        foreach (var hand in fallbackPointers)
            if (hand && hand.isActiveAndEnabled && hand.handedness == InteractorHandedness.Right)
                return hand.rayOriginTransform ?? hand.transform;
        return null;
    }

    int DoseUnderRay(Ray aim)
    {
        if (aim.direction.sqrMagnitude < .5f) return 0;
        // Only the four answer slots are eligible, even while holding the bottle.
        float nearest = 5f;
        int number = 0;
        for (int i=0; i<kitchen.Answers.Length; i++)
        {
            if (!kitchen.Answers[i].Raycast(aim,out var hit,nearest)) continue;
            nearest = hit.distance;
            number = i+1;
        }
        return number;
    }

    void PointAtDose(int number)
    {
        if (pointedDose == number) return;
        if (pointedDose > 0)
            kitchen.AnswerPlates[pointedDose-1].SetPropertyBlock(null);
        pointedDose = number;
        if (number == 0) return;
        answerTint ??= new MaterialPropertyBlock();
        answerTint.SetColor("_BaseColor",Gold);
        answerTint.SetColor("_Color",Gold);
        kitchen.AnswerPlates[number-1].SetPropertyBlock(answerTint);
    }

    void SubmitDose(int selected)
    {
        bool correct = selected == dose;
        errors = correct ? 0 : 1;
        Finish(correct ? "correct" : "incorrect",selected);
        voice.PlayOneShot(correct ? success : errorTone,.55f);
    }
    void Finish(string result, int selected = 0, bool teardown = false)
    {
        if (!teardown) PointAtDose(0);
        submittedDose = selected;
        double end = Time.realtimeSinceStartupAsDouble;
        string targetName = target != null ? target.name : "unknown";
        log.Trial(participant,trialId,trial.ToString(),trial == Trial.Find ? targetName : "Bottle dosage",condition.ToString(),
            desktopTrial,trial == Trial.Bottle ? dose : 0,selected,trial == Trial.Find ? layoutSeed : 0,
            activations,errors,started,end,result,tracked,occluded,outside,panelMoves,peakZoom,
            condition == Condition.Normal ? 0 : Mathf.Max(roundLeft.size,roundRight.size),
            coreOccluded,lensOpens == 0 ? "" : TextView ? "label_text" : FrozenView ? "frozen_camera" : "live_camera",lensOpens,
            condition == Condition.Normal ? "" : mask.eyes == EyeSettings.Different ? "different" : "same",
            condition == Condition.Normal ? ",,,," : EyeCsv(roundLeft),condition == Condition.Normal ? ",,,," : EyeCsv(roundRight));
        if (teardown)
        {
            trial = Trial.None;
            mask.mode = MaskMode.Off;
            return;
        }
        if (!simulationChanged && !desktopTrial && result == "correct" && condition is Condition.Fixed or Condition.Adaptive)
        {
            string key = trial == Trial.Find ? targetName + "/" + layoutSeed : "Bottle/" + dose;
            key += $"/{roundKey}";
            pairedTimes.TryGetValue(key,out var times);
            if (condition == Condition.Fixed) times.Fixed = end-started;
            else times.Adaptive = end-started;
            pairedTimes[key] = times;
            if (times.Fixed.HasValue && times.Adaptive.HasValue)
            {
                LastComparison = key + " · fixed / adaptive";
                LastComparisonTimes = new Vector2((float)times.Fixed.Value,(float)times.Adaptive.Value);
            }
        }
        if (introduction != null) { StopCoroutine(introduction); introduction = null; }
        voice.Stop();
        HideHelp();
        trial = Trial.None;

        kitchen.Status.text = "";
        kitchen.Prompt.text = "";
        kitchen.SetReadPrompt(false,"");
        checkStatus.text = "";
        lastResult = $"{result.Replace('_',' ')}   {end-started:F1} s";
        mask.mode = MaskMode.Off;
        if (selected > 0) lastResult += $"   Picked {selected}";
        if (result == "correct") Toast("Correct",new Color32(61,220,132,255));
        else if (result == "incorrect") Toast("Not quite",new Color32(255,107,90,255));
        else Toast(result == "timed_out" ? "Time is up" : "Round ended",Color.white);
    }

    void LateUpdate()
    {
        if (gazeCheck.Active) return;
        PlaceWhenTracked();
        kitchen.AnimateAnswers(pointedDose,Time.unscaledDeltaTime);
        FollowHud(false);
        UpdateTrayFeedback();
        DrawHud();
        UpdateTrail();
        if ((!aidShown && !extraLensShown) || condition == Condition.Sound || !AMDKitchenAidView.TryCreate(mask,out var view)) return;
        float dt = Time.unscaledDeltaTime;
        if (aidShown && !LensCondition && trial == Trial.Find) UpdateCorners(view,dt);
        if (!LensActive || trial == Trial.None) return;
        if (!validGaze) placement.BreakObservation();
        var size = AMDKitchenLayout.MagnifierSize * kitchen.Magnifier.localScale.x;
        const float distance = AMDKitchenLayout.MagnifierDistance;
        Vector3 from, to;
        bool moved = condition == Condition.Follow
            ? placement.TickFollow(kitchen.Magnifier,size,distance,view,validGaze ? dt : 0f,out from,out to)
            : placement.Tick(kitchen.Magnifier,magnifierAnchor,size,distance,view,
                condition == Condition.Adaptive && validGaze,validGaze ? dt : 0f,out from,out to);
        // Relocations and occlusion are logged for the round's main aid; in Find that's the corner marks.
        if (moved) { if (LensCondition) panelMoves++; StartTrail(from,to); }
        if (validGaze && LensCondition) SampleVisibility(placement.Occluded,placement.OccludedCore,placement.InFrame,dt);
        if (!TextView && !FrozenView) RenderLens(view,dt);
    }
    void SampleVisibility(bool overlaps,bool coreOverlaps,bool inView,float dt)
    {
        aidOverlapNow = coreOverlaps;
        if (!inView) { outside += dt; return; }
        tracked += dt;
        if (overlaps) occluded += dt;
        if (coreOverlaps) coreOccluded += dt;
    }

    void BuildLens()
    {
        var go = new GameObject("Magnifier lens camera");
        go.transform.SetParent(transform,false);
        lens = go.AddComponent<Camera>();
        go.AddComponent<UniversalAdditionalCameraData>().allowXRRendering = false;
        lens.CopyFrom(mask.xrCamera);
        lens.enabled = false;
        lens.stereoTargetEye = StereoTargetEyeMask.None;
        lens.targetTexture = null;
        lens.nearClipPlane = .05f;
        var image = AMDKitchenLayout.MagnifierImageSize;
        lensTexture = new RenderTexture(Mathf.RoundToInt(512 * image.x / image.y),512,24) { name = "Magnifier view" };
        lensTexture.Create();
        var unlit = Shader.Find("Universal Render Pipeline/Unlit");
        lensMaterial = unlit != null ? new Material(unlit) : new Material(paper);
        lensMaterial.mainTexture = lensTexture;
        if (lensMaterial.HasProperty("_BaseColor")) lensMaterial.SetColor("_BaseColor",Color.white);
        imagePaper = kitchen.MagnifierImage.sharedMaterial;
        kitchen.MagnifierImage.sharedMaterial = lensMaterial;
        magnifierRenderers = kitchen.Magnifier.GetComponentsInChildren<Renderer>(true);
    }

    /// <summary>Renders the magnified view: mask off, window hidden, so it shows what the blind spot hides.</summary>
    void RenderLens(AMDKitchenAidView view,float dt)
    {
        Transform head = mask.xrCamera.transform;
        if (condition == Condition.Follow)
        {
            float k = validGaze ? 1f - Mathf.Exp(-dt / AMDKitchenPanelPlacement.FollowTimeConstant) : 0f;
            lensDirection = Vector3.Slerp(lensDirection,view.GazeDirection,k).normalized;
        }
        else
        {
            Vector3 toAim = lensAimPoint - head.position;
            if (toAim.sqrMagnitude > 1e-6f) lensDirection = toAim.normalized;
        }
        Vector3 up = Vector3.ProjectOnPlane(head.up,lensDirection);
        if (up.sqrMagnitude < 1e-6f) up = Vector3.up;
        SubmitLens(head.position,Quaternion.LookRotation(lensDirection,up));
    }

    /// <summary>One render of the magnified view from this viewpoint: mask off, window hidden.</summary>
    void SubmitLens(Vector3 position,Quaternion rotation)
    {
        lens.transform.SetPositionAndRotation(position,rotation);
        float scale = kitchen.Magnifier.localScale.x;
        float Fov(float span) => 2f * Mathf.Atan(span * scale / (2f * AMDKitchenLayout.MagnifierDistance)) * Mathf.Rad2Deg / zoom;
        float vfov = Fov(AMDKitchenLayout.MagnifierImageSize.y);
        float hfov = Fov(AMDKitchenLayout.MagnifierImageSize.x);
        lens.fieldOfView = vfov;
        lens.aspect = Mathf.Tan(hfov * .5f * Mathf.Deg2Rad) / Mathf.Tan(vfov * .5f * Mathf.Deg2Rad);

        var request = new UniversalRenderPipeline.SingleCameraRequest { destination = lensTexture };
        if (!RenderPipeline.SupportsRenderRequest(lens,request)) return;
        float saved = Shader.GetGlobalFloat("_AMD_Mode");
        foreach (var r in magnifierRenderers) r.enabled = false;   // the window never films itself
        try
        {
            Shader.SetGlobalFloat("_AMD_Mode",0);
            RenderPipeline.SubmitRenderRequest(lens,request);
        }
        finally
        {
            Shader.SetGlobalFloat("_AMD_Mode",saved);
            foreach (var r in magnifierRenderers) r.enabled = true;
        }
    }

    Material YellowMaterial()
    {
        if (trailMaterial == null)
        {
            trailMaterial = new Material(accent);
            trailMaterial.SetColor("_BaseColor",AMDKitchenLayout.Yellow);
        }
        return trailMaterial;
    }

    /// <summary>Thin yellow line from the old to the new panel position, fading over 0.4 s.</summary>
    void StartTrail(Vector3 from,Vector3 to)
    {
        if (trail == null)
        {
            trail = new GameObject("Magnifier move trail").AddComponent<LineRenderer>();
            trail.transform.SetParent(transform,false);
            trail.sharedMaterial = YellowMaterial();
            trail.positionCount = 2;
            trail.numCapVertices = 3;
            trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        trail.SetPosition(0,from);
        trail.SetPosition(1,to);
        trail.widthMultiplier = TrailWidth;
        trail.enabled = true;
        trailUntil = Time.unscaledTimeAsDouble + TrailSeconds;
    }

    void UpdateTrail()
    {
        if (trail == null || !trail.enabled) return;
        float left = (float)(trailUntil - Time.unscaledTimeAsDouble) / TrailSeconds;
        if (left <= 0f) { trail.enabled = false; return; }
        trail.widthMultiplier = TrailWidth * left;
    }
#if UNITY_EDITOR
    internal bool TryGetMagnifierDiagnostic(out Transform panel,out bool occludedNow)
    {
        panel = kitchen?.Magnifier;
        occludedNow = placement.Occluded;
        return panel != null && panel.gameObject.activeInHierarchy && validGaze;
    }
#endif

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

    void OnPantryRelease(AMDKitchenItem item)
    {
        bool overTray = trial == Trial.Find && TrayReadyFor(item, item.ReleaseAim);
        if (gazeTrayItem == item) gazeTrayItem = null;
        if (trial != Trial.Find)
        {
            item.Restore();
            return;
        }
        if (!overTray)
        {
            Toast("Look or point at the tray, then release",Color.white);
            item.Restore();
            return;
        }
        if (item != target)
        {
            errors++;
            voice.PlayOneShot(errorTone, .55f);
            Toast("Not quite",new Color32(255,107,90,255));
            item.Restore();
            return;
        }

        float y = kitchen.Tray.position.y + (kitchen.Tray.localScale.y + item.target.size.y) * .5f;
        item.PutAt(new Pose(new Vector3(kitchen.Tray.position.x, y, kitchen.Tray.position.z), Quaternion.identity));
        item.PulseHand(.35f, .11f);
        Finish("correct");
        voice.PlayOneShot(success, .55f);
    }

    bool CanDropInTray(AMDKitchenItem item, Ray? aim)
    {
        Vector3 offset = item.transform.position - kitchen.Tray.position;
        Vector3 size = kitchen.Tray.localScale;
        if (Mathf.Abs(offset.x) <= size.x * .5f + .08f
            && Mathf.Abs(offset.z) <= size.z * .5f + .08f
            && offset.y >= -.05f && offset.y <= .45f)
            return true;

        // Aim at the open volume above the tray, including a small tolerance around the rim.
        var opening = new Bounds(kitchen.Tray.position + Vector3.up * .08f,
            new Vector3(size.x + .16f, .22f, size.z + .16f));
        return aim is Ray ray && opening.IntersectRay(ray, out float distance) && distance <= 4f;
    }

    // Sample at display time and on release, independently of the 30 Hz gaze log.
    bool TrayReadyFor(AMDKitchenItem item, Ray? aim)
    {
        Ray? gaze = TryGaze(out Ray ray) ? ray : null;
        bool looking = GazeOnTray(item, gaze, Time.unscaledTimeAsDouble);
        return looking || CanDropInTray(item, aim);
    }

    bool GazeOnTray(AMDKitchenItem item, Ray? gaze, double now)
    {
        // Include the front sign and a small calibration margin around the rim.
        var tray = kitchen.Tray;
        var zone = new Bounds(tray.position + Vector3.up * .015f,
            tray.localScale + new Vector3(.12f, .12f, .12f));
        if (gaze is Ray ray && ray.direction.sqrMagnitude > .5f &&
            zone.IntersectRay(ray, out float distance) && distance <= 4f)
        {
            gazeTrayItem = item;
            gazeTrayUntil = now + TrayGraceSeconds;
            return true;
        }
        // Keep a brief blink or a controller release between frames from losing a hit.
        return gazeTrayItem == item && now < gazeTrayUntil;
    }

    void UpdateTrayFeedback()
    {
        AMDKitchenItem held = trial == Trial.Find
            ? Array.Find(kitchen.Pantry, item => item.isSelected)
            : null;
        if (held == null) gazeTrayItem = null;
        bool? ready = held == null ? null : TrayReadyFor(held, held.HoldAim);
        if (ready == trayReady)
            return;

        trayReady = ready;
        kitchen.SetTrayReady(ready == true);
    }

    bool TryGaze(out Ray ray)
    {
        ray = default;
        if (mask.gazeSource is not IGazeSource gaze || !gaze.TryGetGaze(out Ray l, out Ray r, out bool perEye))
            return false;
        ray = perEye ? new Ray((l.origin+r.origin)*.5f, (l.direction+r.direction).normalized) : l;
        return true;
    }

    void UpdateCorners(AMDKitchenAidView view, float dt)
    {
        if (!aidShown || trial != Trial.Find || target == null)
            return;
        if (corners == null)
        {
            cornerMaterial = new Material(accent);
            cornerMaterial.SetColor("_BaseColor", AMDKitchenLayout.Yellow);   // separate from the trail's copy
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
        bool overlaps = false, coreOverlaps = false, inFrame = true, moved = false;
        for (int i = 0; i < corners.Length; i++)
        {
            float x = i % 2 == 0 ? -1f : 1f, y = i < 2 ? -1f : 1f;
            Vector3 diagonal = new(x,y,0);
            Vector3 dx = Vector3.right*x*.055f, dy = Vector3.up*y*.055f;
            Vector3 outer = center + diagonal*(half+cornerOffset[i]);
            bool Safe(Vector3 point) => view.SafeSegment(point-dx,point,.015f) && view.SafeSegment(point,point-dy,.015f);
            cornerCooldown[i] = Mathf.Max(0,cornerCooldown[i]-dt);
            cornerOverlap[i] = validGaze && !Safe(outer) ? cornerOverlap[i]+dt : 0;
            if (condition == Condition.Adaptive && cornerOverlap[i] >= AMDKitchenPanelPlacement.HoldSeconds && cornerCooldown[i] <= 0)
            {
                for (int step = 1; step <= 15; step++)
                {
                    float offset = step*.026f;
                    if (offset <= cornerOffset[i]) continue;
                    Vector3 candidate = center + diagonal*(half+offset);
                    if (!Safe(candidate) || !view.IsInFrame(new Pose(candidate,Quaternion.identity),new Vector2(.12f,.12f))) continue;
                    outer = candidate;
                    cornerOffset[i] = offset;
                    cornerCooldown[i] = .5f;
                    cornerOverlap[i] = 0;
                    moved = true;
                    break;
                }
            }
            corners[i].SetPosition(0,outer-dx);
            corners[i].SetPosition(1,outer);
            corners[i].SetPosition(2,outer-dy);
            corners[i].enabled = true;
            overlaps |= !Safe(outer);
            coreOverlaps |= !view.SafeSegmentCore(outer-dx,outer,.015f) || !view.SafeSegmentCore(outer,outer-dy,.015f);
            inFrame &= view.IsInFrame(new Pose(outer,Quaternion.identity),new Vector2(.12f,.12f));
        }
        if (moved) panelMoves++;
        if (validGaze) SampleVisibility(overlaps,coreOverlaps,inFrame,dt);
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
    // Desktop controls and spectator rendering
    static readonly Color Surface = new Color32(30,30,30,255);
    static readonly Color Edge = new Color32(116,116,116,255);
    static readonly Color Error = new Color32(255,107,90,255);
    static readonly Color Gold = AMDKitchenLayout.Yellow;
    static readonly string[] VisionNames = {
        "Normal vision", "AMD · no aid", "AMD · fixed mode",
        "AMD · adaptive mode", "AMD · speech aid", "AMD · aid beside the blind spot"
    };
    Canvas desktop;
    RectTransform sidebar;
    TMP_InputField idField;
    TMP_Text liveTask, liveVision, timer, result, overlap, checkStatus;
    Button startButton, stopButton, checkButton, replayButton;
    readonly Button[] tasks = new Button[2], choices = new Button[6], views = new Button[3];
    readonly Button[] eyeModes = new Button[2], editButtons = new Button[2], patterns = new Button[3], sizes = new Button[SizeValues.Length],
        desktopEyes = new Button[3];
    Button bumpsButton, shapeButton, warpButton;
    RectTransform editRow;
    TMP_Text sizeLabel;
    static readonly string[] MagnifierViewNames = { "Live", "Frozen", "Label text" };
    MouseGazeSource mouseGaze;
    RectTransform magnifierHeading, magnifierChoices;

    /// <summary>Desktop testing keys (H help, Up/Down zoom), ignored while typing a participant ID.</summary>
    bool DesktopKey(Key key)
    {
        var k = Keyboard.current;
        return k != null && !(idField != null && idField.isFocused) && k[key].wasPressedThisFrame;
    }

    /// <summary>
    /// Desktop gaze: the mouse over the headset preview picture (70 deg, 16:9, from the head camera),
    /// so the blind spot lands under the cursor. Outside the picture it sticks to the nearest edge.
    /// </summary>
    bool MouseInPreview(Vector2 screen,out Ray ray)
    {
        ray = default;
        if (picture == null || !picture.isActiveAndEnabled || mask == null || mask.xrCamera == null) return false;
        var rt = picture.rectTransform;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rt,screen,null,out var local)) return false;
        Rect r = rt.rect;
        if (r.width < 1f || r.height < 1f) return false;
        float u = Mathf.Clamp01((local.x - r.xMin) / r.width), v = Mathf.Clamp01((local.y - r.yMin) / r.height);
        // Both eyes: two half-width views side by side; the cursor aims within whichever half it is over.
        float aspect = DesktopBoth ? 8f/9 : 16f/9;
        if (DesktopBoth) u = u < .5f ? u * 2f : (u - .5f) * 2f;
        float tanV = Mathf.Tan(35f * Mathf.Deg2Rad);
        Transform head = mask.xrCamera.transform;
        var direction = new Vector3((2f*u - 1f) * tanV * aspect,(2f*v - 1f) * tanV,1f);
        ray = new Ray(head.position,head.rotation * direction.normalized);
        return true;
    }
    bool aidOverlapNow;
    float nextRefresh;
    Camera spectator;
    RenderTexture clean, simulated, cleanHalf, simulatedLeft, simulatedRight;
    RawImage halfLeft, halfRight;
    Material diagnosticRight;
    RawImage picture;
    Material diagnostic;
    readonly RectTransform[] borderLines = new RectTransform[4];

    static RectTransform Node(Transform parent, string label)
    {
        var rect = (RectTransform)new GameObject(label,typeof(RectTransform)).transform;
        rect.SetParent(parent,false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        return rect;
    }

    static Image Fill(RectTransform rect, Color color)
    {
        var image = rect.gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    TMP_Text Label(RectTransform rect,string value,int size = 18)
    {
        var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
        text.font = font != null ? font : TMP_Settings.defaultFontAsset;
        text.fontSize = size;
        text.fontSizeMax = size;
        text.fontSizeMin = 14;
        text.enableAutoSizing = true;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.alignment = TextAlignmentOptions.MidlineLeft;
        text.raycastTarget = false;
        text.color = Color.white;
        text.text = value;
        return text;
    }

    RectTransform Row(string name,int height,bool horizontal = false)
    {
        var row = Node(sidebar,name);
        row.gameObject.AddComponent<LayoutElement>().preferredHeight = height;
        if (horizontal)
        {
            var group = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            group.spacing = 8;
            group.childControlWidth = group.childControlHeight = true;
            group.childForceExpandWidth = group.childForceExpandHeight = true;
        }
        return row;
    }

    Button Control(RectTransform parent,string name,Action action)
    {
        var box = Node(parent,name);
        var frame = Fill(box,Edge);
        frame.raycastTarget = true;
        var face = Node(box,"Face");
        face.sizeDelta = Vector2.one * -3;
        var background = Fill(face,Surface);
        var caption = Node(face,"Caption");
        caption.sizeDelta = new Vector2(-12,0);
        Label(caption,name,22).alignment = TextAlignmentOptions.Center;
        var button = box.gameObject.AddComponent<Button>();
        button.targetGraphic = background;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        var colors = button.colors;
        colors.highlightedColor = new Color(1.25f,1.25f,1.25f);
        colors.pressedColor = Color.gray;
        colors.disabledColor = Color.white;
        button.colors = colors;
        button.onClick.AddListener(() => { action(); RefreshDesktop(); });
        return button;
    }

    static void Paint(Button button,bool selected,bool enabled,bool danger = false)
    {
        button.interactable = enabled;
        Color face = !enabled ? new Color32(36,36,36,255) : selected ? new Color32(255,212,0,255)
            : danger ? new Color32(198,40,40,255) : new Color32(46,46,46,255);
        button.GetComponent<Image>().color = !enabled ? new Color32(58,58,58,255)
            : selected || danger ? face : new Color32(138,138,138,255);
        button.targetGraphic.color = face;
        var caption = button.GetComponentInChildren<TMP_Text>(true);
        caption.color = !enabled ? new Color32(140,140,140,255) : selected ? Color.black : Color.white;
        caption.fontStyle = enabled && (selected || danger) ? FontStyles.Bold : FontStyles.Normal;
    }

    RectTransform goodMark, badMark, play;
    static void Stroke(RectTransform parent,Vector2 a,Vector2 b,Color tint)
    {
        var bar = Node(parent,"Stroke");
        bar.anchorMin = bar.anchorMax = Vector2.one*.5f;
        bar.anchoredPosition = (a+b)*.5f;
        bar.sizeDelta = new Vector2((b-a).magnitude+1,2.5f);
        bar.localRotation = Quaternion.Euler(0,0,Mathf.Atan2(b.y-a.y,b.x-a.x)*Mathf.Rad2Deg);
        Fill(bar,tint);
    }

    void BuildDesktop()
    {
        var root = Node(null,"Kitchen operator");
        desktop = root.gameObject.AddComponent<Canvas>();
        desktop.renderMode = RenderMode.ScreenSpaceOverlay;
        desktop.targetDisplay = 0;
        desktop.sortingOrder = 500;
        root.gameObject.AddComponent<GraphicRaycaster>();
        var right = Node(root,"Headset preview");
        right.offsetMin = new Vector2(360,0);
        Fill(right,new Color32(14,14,14,255));
        picture = Node(right,"Simulation").gameObject.AddComponent<RawImage>();
        picture.raycastTarget = false;
        var fit = picture.gameObject.AddComponent<AspectRatioFitter>();
        fit.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
        fit.aspectRatio = 16f/9;
        picture.gameObject.AddComponent<RectMask2D>();
        for (int i=0;i<4;i++)
        {
            var line = borderLines[i] = Node(picture.transform,"Aid edge");
            line.anchorMin = line.anchorMax = Vector2.zero;
            Fill(line,Color.white);
            line.gameObject.SetActive(false);
        }

        sidebar = Node(root,"Operator panel");
        sidebar.anchorMax = Vector2.up;
        sidebar.sizeDelta = new Vector2(360,0);
        sidebar.anchoredPosition = new Vector2(180,0);
        Fill(sidebar,Surface).raycastTarget = true;
        var stack = sidebar.gameObject.AddComponent<VerticalLayoutGroup>();
        stack.padding = new RectOffset(16,16,16,16);
        stack.spacing = 4;
        stack.childControlWidth = stack.childControlHeight = true;
        stack.childForceExpandHeight = false;

        Label(Row("Session",28),"<b>Session</b>",22);
        var id = Row("Participant",40,true);
        Label(Node(id,"ID"),"Participant ID");
        var field = Node(id,"Entry");
        var bg = Fill(field,new Color32(53,53,53,255));
        bg.raycastTarget = true;
        var viewport = Node(field,"Viewport");
        viewport.sizeDelta = new Vector2(-16,0);
        viewport.gameObject.AddComponent<RectMask2D>();
        var value = Label(Node(viewport,"ID text"),"",22);
        value.enableAutoSizing = false;
        value.richText = false;
        field.gameObject.SetActive(false);
        idField = field.gameObject.AddComponent<TMP_InputField>();
        idField.targetGraphic = bg;
        idField.textViewport = viewport;
        idField.textComponent = value;
        idField.characterLimit = 16;
        idField.onValidateInput = (s,i,c) => char.IsLetterOrDigit(c) || c == '_' || (i>0 && c=='-') ? c : '\0';
        idField.text = participant;
        idField.onValueChanged.AddListener(_ => calibrated = false);
        idField.onEndEdit.AddListener(v => {
            if (!string.IsNullOrWhiteSpace(v)) participant = v;
            idField.SetTextWithoutNotify(participant);
        });

        field.gameObject.SetActive(true);
        var floorRow = Row("Floor height",34,true);
        floorDown = Control(floorRow,"Floor down",()=>SetFloor(floorCm-5));
        floorReset = Control(floorRow,"Center on mat",CenterOnMat);
        floorUp = Control(floorRow,"Floor up",()=>SetFloor(floorCm+5));
        calibrationButton = Control(Row("Calibration",34),"",()=>calibrated=!calibrated);
        warning = Label(Row("Calibration reminder",23),"Calibrate HP before Free look or Start",17);
        warning.color = Gold;
        Label(Row("Task",22),"Task");
        var task = Row("Task choices",44,true);
        tasks[0] = Control(task,"Find a package",()=>pendingTask=Trial.Find);
        tasks[1] = Control(task,"Read the bottle",()=>pendingTask=Trial.Bottle);
        void VisionChoice(Condition mode, string caption)
        {
            int index = (int)mode;
            choices[index] = Control(Row(VisionNames[index],32),caption,()=>pendingCondition=mode);
        }

        Label(Row("Vision",22),"<b>Vision</b>");
        VisionChoice(Condition.Normal,"Normal vision");
        VisionChoice(Condition.NoAid,"AMD no aid");
        Label(Row("Visual aid",22),"<b>Visual aid</b>");
        VisionChoice(Condition.Fixed,"Fixed mode");
        VisionChoice(Condition.Adaptive,"Adaptive mode");
        VisionChoice(Condition.Follow,"Beside the blind spot");
        Label(Row("Speech aid",22),"<b>Speech aid</b>");
        VisionChoice(Condition.Sound,"Read aloud");
        Label(Row("Simulation",22),"<b>Simulation</b>");
        var eyesRow = Row("Eyes",40,true);
        Label(Node(eyesRow,"Eyes label"),"Eyes");
        eyeModes[0]=Control(eyesRow,"Same",()=>differentEyes=false);
        eyeModes[1]=Control(eyesRow,"Different",()=>differentEyes=true);
        editRow = Row("Edit eye",40,true);
        Label(Node(editRow,"Edit label"),"Edit");
        editButtons[0]=Control(editRow,"Left eye",()=>editEye=0);
        editButtons[1]=Control(editRow,"Right eye",()=>editEye=1);
        var patternRow = Row("Pattern",40,true);
        for (int i=0;i<patterns.Length;i++)
        {
            int index=i;
            patterns[i]=Control(patternRow,PatternNames[i],()=>Editing.pattern=index);
        }
        sizeLabel = Label(Row("Live size",22),"Diameter");
        var sizeRow = Row("Size",40,true);
        for (int i=0;i<sizes.Length;i++)
        {
            int index=i;
            sizes[i]=Control(sizeRow,i == 0 ? "Healthy" : SizeValues[i]+"°",()=>Resize(SizeValues[index]));
        }
        var track = Node(Row("Live slider",26),"Track");
        Fill(track,Edge).raycastTarget = true;
        var rail = Node(track,"Range");
        rail.sizeDelta = new Vector2(-20,0);
        var handle = Node(rail,"Handle");
        handle.sizeDelta = new Vector2(20,0);
        diameter = track.gameObject.AddComponent<Slider>();
        diameter.targetGraphic = Fill(handle,Gold);
        diameter.handleRect = handle;
        diameter.minValue = 4;
        diameter.maxValue = 50;
        diameter.wholeNumbers = true;
        diameter.navigation = new Navigation { mode = Navigation.Mode.None };
        diameter.onValueChanged.AddListener(v => Resize(v * .5f));
        var shapeRow = Row("Shape",40,true);
        bumpsButton = Control(shapeRow,BumpNames[1], CycleBumpiness);
        shapeButton = Control(shapeRow,"Shape 1", CycleShape);
        warpButton = Control(shapeRow,WarpNames[1], CycleWarp);
        var desktopEyeRow = Row("Desktop eye",40,true);
        Label(Node(desktopEyeRow,"Desktop eye label"),"Desktop");
        desktopEyes[0]=Control(desktopEyeRow,"Left eye",()=>desktopEye=0);
        desktopEyes[1]=Control(desktopEyeRow,"Right eye",()=>desktopEye=1);
        desktopEyes[2]=Control(desktopEyeRow,"Both",()=>desktopEye=2);
        magnifierHeading = Row("Magnifier",22);
        Label(magnifierHeading,"Magnifier view");
        var viewRow = magnifierChoices = Row("Magnifier choices",40,true);
        for (int i=0;i<views.Length;i++)
        {
            int index=i;
            views[i]=Control(viewRow,MagnifierViewNames[i],()=>magnifierView=(MagnifierView)index);
        }
        overlayButton = Control(Row("Overlays",32),"",()=>showOperatorOverlays=!showOperatorOverlays);
        freeButton = Control(Row("Free look",34),"Free look   L",()=>SetFreeLook(!freeLook));
        startButton = Control(Row("Start",48),"Start round",()=>StartRound());
        play = Node(startButton.transform,"Play");
        play.anchorMin = play.anchorMax = new Vector2(0,.5f);
        play.anchoredPosition = new Vector2(82,0);
        for (int i=0;i<7;i++)
            Stroke(play,new(i*2,-8+i*1.25f),new(i*2,8-i*1.25f),Color.black);
        var actions = Row("Actions",42,true);
        checkButton = Control(actions,"Check eye accuracy",BeginCheck);
        replayButton = Control(actions,"Replay prompt",ReplayInstructions);
        stopButton = Control(Row("Stop",40),"Stop round",StopDesktop);
        Label(Row("Live",28),"<b>Live</b>",22);
        liveTask = Label(Row("Current task",26),"",22);
        liveVision = Label(Row("Current vision",26),"",22);
        timer = Label(Row("Elapsed",24),"");
        overlap = Label(Row("Occlusion",24),"");
        result = Label(Row("Result",26),"");
        goodMark = Node(result.transform,"Correct");
        badMark = Node(result.transform,"Incorrect");
        foreach (var mark in new[]{goodMark,badMark})
        {
            mark.anchorMin = mark.anchorMax = new Vector2(1,.5f);
            mark.anchoredPosition = new Vector2(-14,0);
        }
        Color ok = new Color32(61,220,132,255);
        Stroke(goodMark,new(-8,0),new(-3,-5),ok);
        Stroke(goodMark,new(-3,-5),new(7,6),ok);
        Stroke(badMark,new(-6,-6),new(6,6),Error);
        Stroke(badMark,new(-6,6),new(6,-6),Error);
        checkStatus = Label(Row("Status",24),"");
        Label(Row("Keys",22),"F1/F2  Task    1–6  Vision    F5–F7  Size");
        Label(Row("Keys 2",22),"H  Help    M  Find lens    Up/Down  Zoom");
        Label(Row("Commands",22),"Space  Start     R  Replay     Esc  Stop");

        Label(Row("Demo keys",22),"L  Free look    V  Vision    [ ]  Size    O  Overlays");
        ScalePanel();
        BuildSpectator();
        RefreshDesktop();
    }

    void BeginCheck()
    {
        if (freeLook) SetFreeLook(false);
        if (!gazeCheck.Start(log.DirectoryPath,accent))
        {
            checkStatus.text = "Eye tracking unavailable";
            return;
        }
        hud.gameObject.SetActive(false);
        checkStatus.text = "Follow the dot in the headset";
    }

    void EndCheck(string message)
    {
        gazeCheck.Dispose();
        hud.gameObject.SetActive(true);
        checkStatus.text = message;
    }

    void StopDesktop()
    {
        if (freeLook) SetFreeLook(false);
        else if (gazeCheck.Active) EndCheck("Eye check stopped");
        else if (trial != Trial.None) Finish("exited");
    }

    void ScalePanel()
    {
        desktop.scaleFactor = Mathf.Min(1f, Screen.height / 1520f, Screen.width / 700f);
    }

    void UpdateDesktop()
    {
        ScalePanel();
        if (Time.unscaledTime >= nextRefresh)
        {
            nextRefresh = Time.unscaledTime+.1f;
            RefreshDesktop();
        }
        var k = Keyboard.current;
        if (k == null || idField.isFocused) return;
        if (k.pageDownKey.wasPressedThisFrame) SetFloor(floorCm-5);
        else if (k.pageUpKey.wasPressedThisFrame) SetFloor(floorCm+5);
        else if (k.homeKey.wasPressedThisFrame) CenterOnMat();
        bool canResize = !gazeCheck.Active && pendingCondition != Condition.Normal;
        if (k.escapeKey.wasPressedThisFrame) StopDesktop();
        else if (k.oKey.wasPressedThisFrame) showOperatorOverlays = !showOperatorOverlays;
        else if (canResize && k.leftBracketKey.wasPressedThisFrame) Resize(Mathf.Max(2, Editing.size - 1));
        else if (canResize && k.rightBracketKey.wasPressedThisFrame) Resize(Editing.size + 1);
        else if (canResize && k.f5Key.wasPressedThisFrame) Resize(10);
        else if (canResize && k.f6Key.wasPressedThisFrame) Resize(15);
        else if (canResize && k.f7Key.wasPressedThisFrame) Resize(20);
        else if (trial != Trial.None)
        {
            if (!k.rKey.wasPressedThisFrame) return;
            ReplayInstructions();
        }
        else if (!gazeCheck.Active)
        {
            if (k.f1Key.wasPressedThisFrame) pendingTask = Trial.Find;
            else if (k.f2Key.wasPressedThisFrame) pendingTask = Trial.Bottle;
            else if (k.digit1Key.wasPressedThisFrame) pendingCondition = Condition.Normal;
            else if (k.digit2Key.wasPressedThisFrame) pendingCondition = Condition.NoAid;
            else if (k.digit3Key.wasPressedThisFrame) pendingCondition = Condition.Fixed;
            else if (k.digit4Key.wasPressedThisFrame) pendingCondition = Condition.Adaptive;
            else if (k.digit5Key.wasPressedThisFrame) pendingCondition = Condition.Sound;
            else if (k.digit6Key.wasPressedThisFrame) pendingCondition = Condition.Follow;
            else if (k.lKey.wasPressedThisFrame) SetFreeLook(!freeLook);
            else if (freeLook && k.vKey.wasPressedThisFrame)
                pendingCondition = pendingCondition == Condition.Normal ? Condition.NoAid : Condition.Normal;
            else if (k.f8Key.wasPressedThisFrame) magnifierView = MagnifierView.LiveCamera;
            else if (k.f9Key.wasPressedThisFrame) magnifierView = MagnifierView.Frozen;
            else if (k.f10Key.wasPressedThisFrame) magnifierView = MagnifierView.LabelText;
            else if (k.spaceKey.wasPressedThisFrame) StartRound();
            else if (k.pKey.wasPressedThisFrame && previousTask == pendingTask) StartRound(true);
            else return;
        }
        else return;
        RefreshDesktop();
    }

    void RefreshDesktop()
    {
        bool running = trial != Trial.None;
        bool ready = !running && !gazeCheck.Active;
        idField.interactable = ready;
        Paint(tasks[0],pendingTask==Trial.Find,ready);
        Paint(tasks[1],pendingTask==Trial.Bottle,ready);
        if (freeLook) ApplySimulation();
        Paint(freeButton,freeLook,ready);
        Paint(overlayButton,showOperatorOverlays,true);
        Paint(calibrationButton,calibrated,ready);
        bool adjustFloor = kitchenRig != null && !gazeCheck.Active;
        Paint(floorDown,false,adjustFloor && floorCm > -150);
        Paint(floorReset,false,adjustFloor);
        Paint(floorUp,false,adjustFloor && floorCm < 150);
        overlayButton.GetComponentInChildren<TMP_Text>().text = (showOperatorOverlays ? "[x] " : "[ ] ") + "Show operator overlays";
        calibrationButton.GetComponentInChildren<TMP_Text>().text = (calibrated ? "[x] " : "[ ] ") + "HP eye calibration done for this person";
        warning.enabled = !calibrated;
        for(int i=0;i<choices.Length;i++) Paint(choices[i],i==(int)pendingCondition,ready);
        // Blind spots: Same edits both eyes at once; Different edits the eye chosen in the Edit row.
        bool amd = pendingCondition != Condition.Normal;
        var editing = Editing;
        bool spots = amd && editing.size > 0;
        for(int i=0;i<eyeModes.Length;i++) Paint(eyeModes[i],amd && (i==1)==differentEyes,ready && amd);
        editRow.gameObject.SetActive(differentEyes);
        for(int i=0;i<editButtons.Length;i++) Paint(editButtons[i],amd && i==editEye,!gazeCheck.Active && amd);
        for(int i=0;i<patterns.Length;i++) Paint(patterns[i],spots && editing.pattern==i,ready && spots);
        sizes[0].gameObject.SetActive(differentEyes);
        diameter.interactable = amd && !gazeCheck.Active;
        diameter.SetValueWithoutNotify(editing.size * 2);
        for(int i=0;i<sizes.Length;i++) Paint(sizes[i],amd && editing.size==SizeValues[i],diameter.interactable);
        sizeLabel.text = (editing.pattern == 0 ? "Diameter" : "Spread") + $"   {editing.size:0.#}°";
        bumpsButton.GetComponentInChildren<TMP_Text>().text = BumpNames[editing.bumps];
        shapeButton.GetComponentInChildren<TMP_Text>().text = $"Shape {editing.shape + 1}";
        warpButton.GetComponentInChildren<TMP_Text>().text = WarpNames[editing.warp];
        bool canEditMask = spots && !gazeCheck.Active;
        Paint(bumpsButton,false,canEditMask);
        Paint(shapeButton,false,canEditMask);
        Paint(warpButton,false,canEditMask);
        for(int i=0;i<desktopEyes.Length;i++) Paint(desktopEyes[i],i==desktopEye,true);
        // Magnifier view only for rounds whose help is the magnifier; Live only with follow help,
        // Label text only for the Read task.
        bool lensRound = pendingCondition is Condition.Fixed or Condition.Adaptive or Condition.Follow;
        magnifierHeading.gameObject.SetActive(lensRound);
        magnifierChoices.gameObject.SetActive(lensRound);
        views[0].gameObject.SetActive(pendingCondition == Condition.Follow);
        views[2].gameObject.SetActive(pendingTask == Trial.Bottle);
        var shownView = EffectiveView(pendingCondition,pendingTask);
        for(int i=0;i<views.Length;i++) Paint(views[i],(int)shownView==i,ready);
        play.gameObject.SetActive(ready);
        Paint(startButton,ready,ready);
        Paint(stopButton,false,!ready || freeLook,true);
        Paint(checkButton,false,ready);
        Paint(replayButton,false,running);
        liveTask.text = freeLook ? "Look around" : pointedDose > 0 ? $"Pointing at {pointedDose}" : running ? taskTitle : ready ? "Ready" : "Eye tracking check";
        liveVision.text = freeLook ? VisionNames[(int)pendingCondition] : running ? VisionNames[(int)condition] +
            (condition==Condition.Normal ? "" : $"   {roundEyes}") +
            (LensCondition || ExtraLensRound ? $" · {(TextView ? "label text" : FrozenView ? "frozen" : "live")}" : "")
            : "No active round";
        var elapsed = TimeSpan.FromSeconds(running ? Elapsed : 0);
        timer.text = freeLook ? "" : $"Elapsed     {(int)elapsed.TotalMinutes:00}:{elapsed.Seconds:00}";
        overlap.text = "Aid occlusion     " + (running && tracked>0 ? $"{100*occluded/tracked:F1}%  · core {100*coreOccluded/tracked:F1}%" : "—");
        result.text = "Last result     " + lastResult;
        result.color = lastResult.StartsWith("correct") ? new Color32(61,220,132,255)
            : lastResult.StartsWith("incorrect") ? Error : Color.white;
        goodMark.gameObject.SetActive(lastResult.StartsWith("correct"));
        badMark.gameObject.SetActive(lastResult.StartsWith("incorrect"));
        if (running) checkStatus.text = condition is Condition.Normal or Condition.NoAid
            ? "No help this round" : aidShown ? "Help active" : "Help inactive";
    }

    void BuildSpectator()
    {
        var go = new GameObject("Desktop spectator");
        spectator = go.AddComponent<Camera>();
        spectator.enabled = false;
        go.AddComponent<UniversalAdditionalCameraData>().allowXRRendering = false;
        clean = new RenderTexture(1280,720,24);
        simulated = new RenderTexture(1280,720,0);
        clean.Create();
        simulated.Create();
        picture.texture = simulated;
        diagnostic = new Material(Shader.Find("AMD/GazeMask"));
        diagnostic.SetFloat("_AMD_PreviewEye",3);
        // "Both": each eye at half width, side by side over the same picture area.
        cleanHalf = new RenderTexture(640,720,24);
        simulatedLeft = new RenderTexture(640,720,0);
        simulatedRight = new RenderTexture(640,720,0);
        cleanHalf.Create();
        simulatedLeft.Create();
        simulatedRight.Create();
        diagnosticRight = new Material(diagnostic);
        halfLeft = HalfPicture("Left eye view",0f,simulatedLeft);
        halfRight = HalfPicture("Right eye view",.5f,simulatedRight);
    }

    RawImage HalfPicture(string label,float left,Texture texture)
    {
        var rect = Node(picture.transform,label);
        rect.anchorMin = new Vector2(left,0f);
        rect.anchorMax = new Vector2(left + .5f,1f);
        var image = rect.gameObject.AddComponent<RawImage>();
        image.raycastTarget = false;
        image.texture = texture;
        rect.gameObject.SetActive(false);
        return image;
    }

    /// <summary>Points a preview material at one eye: its gaze in the spectator view and its blind spot.</summary>
    void PrepareEyeView(Material material,int eye)
    {
        material.SetFloat("_AMD_PreviewRight",eye == 2 ? 1f : 0f);
        material.SetFloat("_AMD_PreviewContour", showOperatorOverlays ? 1 : 0);
        mask.GetRecordingProjection(spectator,out var gaze,out var projection,eye);
        material.SetVector("_AMD_PreviewGazeTan",gaze);
        material.SetVector("_AMD_PreviewProjection",projection);
        material.SetMatrix("_AMD_PreviewViewToGuide",mask.GetViewToGuide(spectator.worldToCameraMatrix));
        material.SetMatrix("_AMD_PreviewViewToStatus",mask.GetViewToTaskStatus(spectator.worldToCameraMatrix));
    }

    IEnumerator CaptureDesktop()
    {
        var wait = new WaitForEndOfFrame();
        double next = 0;
        while (true)
        {
            yield return wait;
            if (Time.unscaledTimeAsDouble < next) continue;
            next = Time.unscaledTimeAsDouble+1d/30;
            var source = mask.xrCamera;
            spectator.CopyFrom(source);
            spectator.enabled = false;
            bool both = DesktopBoth;
            RenderTexture frame = both ? cleanHalf : clean;
            spectator.targetTexture = frame;
            spectator.rect = new Rect(0,0,1,1);
            spectator.transform.SetPositionAndRotation(source.transform.position,source.transform.rotation);
            spectator.ResetWorldToCameraMatrix();
            spectator.fieldOfView = 70;
            spectator.aspect = both ? 8f/9 : 16f/9;
            spectator.ResetProjectionMatrix();
            var request = new UniversalRenderPipeline.SingleCameraRequest { destination = frame };
            if (!RenderPipeline.SupportsRenderRequest(spectator,request))
            {
                picture.gameObject.SetActive(false);
                picture.transform.parent.GetComponent<Image>().enabled = false;
                yield break;
            }
            float saved = Shader.GetGlobalFloat("_AMD_Mode");
            try
            {
                Shader.SetGlobalFloat("_AMD_Mode",0);
                RenderPipeline.SubmitRenderRequest(spectator,request);
            }
            finally { Shader.SetGlobalFloat("_AMD_Mode",saved); }
            // Each eye's view uses that eye's gaze and that eye's blind spot (healthy = clear).
            // Without eye tracking both eyes share the mouse gaze, so "Both" still differs only by blind spot.
            mask.desktopShowsRightEye = desktopEye == 1;
            halfLeft.gameObject.SetActive(both);
            halfRight.gameObject.SetActive(both);
            if (both)
            {
                PrepareEyeView(diagnostic,1);
                PrepareEyeView(diagnosticRight,2);
            }
            else PrepareEyeView(diagnostic,desktopEye == 1 ? 2 : 1);
            var cmd = CommandBufferPool.Get("Kitchen desktop");
            try
            {
                if (both)
                {
                    Blitter.BlitTexture(cmd,new RenderTargetIdentifier(cleanHalf),new RenderTargetIdentifier(simulatedLeft),diagnostic,0);
                    Blitter.BlitTexture(cmd,new RenderTargetIdentifier(cleanHalf),new RenderTargetIdentifier(simulatedRight),diagnosticRight,0);
                }
                else Blitter.BlitTexture(cmd,new RenderTargetIdentifier(clean),new RenderTargetIdentifier(simulated),diagnostic,0);
                Graphics.ExecuteCommandBuffer(cmd);
            }
            finally { CommandBufferPool.Release(cmd); }
            DrawAidBorder();
        }
    }

    readonly Vector2[] outline = new Vector2[4];
    void DrawAidBorder()
    {
        // The green/red aid outline is drawn on single-eye previews only.
        bool visible = showOperatorOverlays && !DesktopBoth && aidShown && validGaze && (condition is Condition.Fixed or Condition.Adaptive or Condition.Follow);
        for (int i=0;visible && i<4;i++)
        {
            Vector3 world;
            if (!LensCondition)
            {
                if (corners == null || !corners[0].enabled) { visible=false; break; }
                world = corners[i<2 ? i : 5-i].GetPosition(1);
            }
            else
            {
                Vector2 half = AMDKitchenLayout.MagnifierSize*.5f;
                world = kitchen.Magnifier.TransformPoint(new Vector3(i is 1 or 2 ? half.x : -half.x,
                    i<2 ? -half.y : half.y,-.013f));
            }
            Vector3 uv = spectator.WorldToViewportPoint(world);
            visible = uv.z > 0;
            outline[i] = Vector2.Scale(uv,picture.rectTransform.rect.size);
        }
        for(int i=0;i<4;i++)
        {
            var edge = borderLines[i];
            edge.gameObject.SetActive(visible);
            if (!visible) continue;
            Vector2 a = outline[i], b = outline[(i+1)%4];
            edge.anchoredPosition = (a+b)*.5f;
            edge.sizeDelta = new Vector2((b-a).magnitude,3);
            edge.localRotation = Quaternion.Euler(0,0,Mathf.Atan2(b.y-a.y,b.x-a.x)*Mathf.Rad2Deg);
            edge.GetComponent<Image>().color = aidOverlapNow ? Error : new Color32(61,220,132,255);
        }
    }

    void ReleaseDesktop()
    {
        if (desktop) Destroy(desktop.gameObject);
        if (spectator) Destroy(spectator.gameObject);
        Destroy(clean);
        Destroy(simulated);
        Destroy(diagnostic);
        Destroy(cleanHalf);
        Destroy(simulatedLeft);
        Destroy(simulatedRight);
        Destroy(diagnosticRight);
    }
}
