using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
#if UNITY_EDITOR
using UnityEngine.XR;
#endif

public enum MaskMode { Off = 0, V1 = 1, NEIStyle = 2 }
public enum LockTo { Gaze, Head }
public enum EyeComparison { Off, LeftDotRightMask, RightDotLeftMask, BilateralRecording }
public enum EyeSettings { Same, Different }

/// <summary>One eye's blind spot. Diameter 0 (or not enabled) = a healthy eye: its image passes through.</summary>
[System.Serializable]
public sealed class EyeMask
{
    public bool enabled = true;
    [Min(0f)] public float diameter = 10f;
    [Tooltip("Same seed = same shape.")]
    public int seed = 1;
    [Range(0, 0.3f)] public float irregularity = 0.15f;
}

/// <summary>
/// Sends the AMD mask shader everything it needs, every frame: where each eye is looking
/// (in that eye's own screen coordinates) and the mask settings in degrees.
///
/// Per-eye: when the gaze source measures each eye separately, each eye's patch follows
/// that eye's own line of sight, as in the original design. When the source only has one
/// combined ray (OpenXR eye gaze profile, mouse), each eye's patch is centred on where
/// that ray lands in the scene instead.
///
/// Values go out as global shader properties (_AMD_*), not onto the material, so the
/// material asset never changes in play mode and doesn't show up in git.
/// With no AMDMaskController in a scene, _AMD_Mode stays 0 and the pass changes nothing,
/// so Yve's scenes look exactly as before even though the renderer feature is installed.
/// </summary>
public sealed class AMDMaskController : MonoBehaviour
{
    [Tooltip("The XR camera: XR Origin > Camera Offset > Main Camera.")]
    public Camera xrCamera;

    [Tooltip("A component implementing IGazeSource: AutoGazeSource, OpenXRGazeSource or MouseGazeSource.")]
    public MonoBehaviour gazeSource;

    public MaskMode mode = MaskMode.V1;
    public LockTo lockTo = LockTo.Gaze;

    [Header("Settled v1 values (degrees)")]
    public float scotomaDiameter = 10f;
    public float edge = 1f;
    [Range(0, 1)] public float greyMix = 0.10f;
    public float warpWidth = 3f, warpAmplitude = 0.2f, warpWavelength = 2f;
    public float blurOuterRadius = 10f;
    [Tooltip("Blur radius at the scotoma edge. Not in the plan: a placeholder to tune by eye.")]
    public float blurPeak = 0.6f;
    [Range(0, 0.3f)] public float irregularity = 0.15f;
    [Tooltip("Same seed = same shape, so the shape stays fixed for a session.")]
    public int shapeSeed = 1;

    [Header("Per-eye blind spots")]
    [Tooltip("Same: both eyes use Scotoma Diameter, Shape Seed and Irregularity above. " +
             "Different: each eye uses its own settings below (diameter 0 = healthy eye).")]
    public EyeSettings eyes = EyeSettings.Same;
    public EyeMask leftEye = new EyeMask();
    public EyeMask rightEye = new EyeMask { seed = 2 };
    [Tooltip("Which eye an ordinary (non-headset) camera and the desktop preview show.")]
    public bool desktopShowsRightEye;

    [Header("Aid: scotoma-border outline")]
    [Range(0, 1)] public float border = 0f;   // 0 = off, ~0.4 = faint

    [Header("Combined-gaze fallback (only when the source has no per-eye data)")]
    [Tooltip("The combined gaze ray is cast against these colliders to find what you're looking at; " +
             "each eye's patch is centred on that point.")]
    public LayerMask fixationLayers = Physics.DefaultRaycastLayers;
    public float maxFixationDistance = 20f;
    [Tooltip("Used when the combined ray hits nothing (metres).")]
    public float defaultFixationDistance = 2f;

    [Header("Testing")]
    [Tooltip("Right controller B (or M on the keyboard) cycles Off > Gaze-locked > Head-locked > NEI-style.")]
    public bool cycleWithButton = true;
    [Tooltip("Ignore per-eye data and use the combined-gaze fallback, to compare the two.")]
    public bool forceCombinedGaze;

    [Header("Eye comparison")]
    [Tooltip("Choose an asymmetric eye comparison or Bilateral Recording for the same mask settings in both eyes.")]
    public EyeComparison eyeComparison;

    [SerializeField, Tooltip("Optional world-space marker to hide during eye comparison.")]
    Renderer comparisonWorldMarker;

    [SerializeField, Tooltip("Optional unit-cube guide board whose front face stays legible through the mask.")]
    Transform unmaskedGuide;
    Transform taskStatusBoard;

    [Header("Debug")]
    public bool flipY;
    public bool showGazeCross;
    [Tooltip("Read-only: true while the mask is following each eye separately.")]
    [SerializeField] bool perEyeActive;

    /// <summary>True while each eye's patch follows that eye's own gaze (for logging).</summary>
    public bool PerEyeActive => perEyeActive;

    internal void SetInstructionGuide(Transform guide) => unmaskedGuide = guide;
    internal void SetTaskStatusBoard(Transform board) => taskStatusBoard = board;

    // Global shader property ids (must match AMDGazeMask.shader).
    static readonly int GazeTanL = Shader.PropertyToID("_AMD_GazeTanL");
    static readonly int GazeTanR = Shader.PropertyToID("_AMD_GazeTanR");
    static readonly int ProjL = Shader.PropertyToID("_AMD_ProjL");
    static readonly int ProjR = Shader.PropertyToID("_AMD_ProjR");
    static readonly int ShapeAL = Shader.PropertyToID("_AMD_ShapeAL");
    static readonly int ShapeAR = Shader.PropertyToID("_AMD_ShapeAR");
    static readonly int ShapePL = Shader.PropertyToID("_AMD_ShapePL");
    static readonly int ShapePR = Shader.PropertyToID("_AMD_ShapePR");
    static readonly int RadiusDegL = Shader.PropertyToID("_AMD_RadiusDegL");
    static readonly int RadiusDegR = Shader.PropertyToID("_AMD_RadiusDegR");
    static readonly int BlurOuterDegL = Shader.PropertyToID("_AMD_BlurOuterDegL");
    static readonly int BlurOuterDegR = Shader.PropertyToID("_AMD_BlurOuterDegR");
    static readonly int EyeEnabledL = Shader.PropertyToID("_AMD_EyeEnabledL");
    static readonly int EyeEnabledR = Shader.PropertyToID("_AMD_EyeEnabledR");
    static readonly int MonoRight = Shader.PropertyToID("_AMD_MonoRight");
    static readonly int Mode = Shader.PropertyToID("_AMD_Mode");
    static readonly int EdgeDeg = Shader.PropertyToID("_AMD_EdgeDeg");
    static readonly int GreyMix = Shader.PropertyToID("_AMD_GreyMix");
    static readonly int WarpWidthDeg = Shader.PropertyToID("_AMD_WarpWidthDeg");
    static readonly int WarpAmpDeg = Shader.PropertyToID("_AMD_WarpAmpDeg");
    static readonly int WarpWaveDeg = Shader.PropertyToID("_AMD_WarpWaveDeg");
    static readonly int BlurPeakDeg = Shader.PropertyToID("_AMD_BlurPeakDeg");
    static readonly int Border = Shader.PropertyToID("_AMD_Border");
    static readonly int FlipY = Shader.PropertyToID("_AMD_FlipY");
    static readonly int ShowGaze = Shader.PropertyToID("_AMD_ShowGaze");
    static readonly int Comparison = Shader.PropertyToID("_AMD_EyeComparison");
    static readonly int StereoEnabled = Shader.PropertyToID("_AMD_StereoEnabled");
    static readonly int ViewToGuideL = Shader.PropertyToID("_AMD_ViewToGuideL");
    static readonly int ViewToGuideR = Shader.PropertyToID("_AMD_ViewToGuideR");
    static readonly int ViewToStatusL = Shader.PropertyToID("_AMD_ViewToStatusL");
    static readonly int ViewToStatusR = Shader.PropertyToID("_AMD_ViewToStatusR");
    static readonly int EyePositionL = Shader.PropertyToID("_AMD_EyePositionL");
    static readonly int EyePositionR = Shader.PropertyToID("_AMD_EyePositionR");

    IGazeSource gaze;
    InputAction cycle;
    Renderer hiddenComparisonMarker;
    bool wasMarkerForcedOff;
#if UNITY_EDITOR
    internal static event System.Action<AMDMaskController> RecordingFrameReady;
    Coroutine recordingCapture;
    bool comparisonMirrorActive;
    int previousMirrorMode;
#endif

    // Last good gaze, stored relative to the head. During a blink the patches keep their
    // place in your view instead of jumping to a default spot or sticking to the world.
    Vector3 leftDirInHead = Vector3.forward, rightDirInHead = Vector3.forward;  // per-eye
    Vector3 fixationInHead = new Vector3(0, 0, 2f);                             // combined fallback

    // Each eye's irregular outline, recomputed only when that eye's seed or irregularity changes.
    struct Shape
    {
        public bool valid;
        public int seed;
        public float irregularity;
        public Vector4 amplitudes, phases;
    }
    Shape shapeL, shapeR;

    void OnEnable()
    {
        gaze = gazeSource as IGazeSource;
        if (gazeSource != null && gaze == null)
            Debug.LogError("[AMDMask] Gaze Source doesn't implement IGazeSource.", this);

        fixationInHead = new Vector3(0, 0, defaultFixationDistance);

        // Run just before the camera renders, after the head pose's last update,
        // so the mask uses the newest head and gaze pose available this frame.
        RenderPipelineManager.beginCameraRendering += OnBeginCamera;
#if UNITY_EDITOR
        recordingCapture = StartCoroutine(CaptureRecordingFrame());
#endif

        if (cycleWithButton)
        {
            cycle = new InputAction("CycleMaskCondition", InputActionType.Button);
            cycle.AddBinding("<XRController>{RightHand}/secondaryButton");
            cycle.AddBinding("<Keyboard>/m");
            cycle.performed += _ => CycleCondition();
            cycle.Enable();
        }
    }

    void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
        if (cycle != null) { cycle.Disable(); cycle.Dispose(); cycle = null; }
        Shader.SetGlobalFloat(Mode, 0f);   // leave the screen unmasked
        Shader.SetGlobalFloat(Comparison, 0f);
        Shader.SetGlobalFloat(StereoEnabled, 0f);
        Shader.SetGlobalMatrix(ViewToGuideL, Matrix4x4.zero);
        Shader.SetGlobalMatrix(ViewToGuideR, Matrix4x4.zero);
        Shader.SetGlobalMatrix(ViewToStatusL, Matrix4x4.zero);
        Shader.SetGlobalMatrix(ViewToStatusR, Matrix4x4.zero);
        SetComparisonMarkerHidden(false);
#if UNITY_EDITOR
        if (recordingCapture != null)
        {
            StopCoroutine(recordingCapture);
            recordingCapture = null;
        }
        SetComparisonMirror(false);
#endif
    }

    /// <summary>Off → V1 gaze-locked → V1 head-locked → NEI-style → Off.</summary>
    public void CycleCondition()
    {
        if (mode == MaskMode.Off) { mode = MaskMode.V1; lockTo = LockTo.Gaze; }
        else if (mode == MaskMode.V1 && lockTo == LockTo.Gaze) lockTo = LockTo.Head;
        else if (mode == MaskMode.V1) { mode = MaskMode.NEIStyle; lockTo = LockTo.Gaze; }
        else mode = MaskMode.Off;

        Debug.Log($"[AMDMask] Condition: {mode}" + (mode == MaskMode.Off ? "" : $", locked to {lockTo}"), this);
    }

    void OnBeginCamera(ScriptableRenderContext context, Camera cam)
    {
        if (cam != xrCamera)
            return;   // ignore the Scene view and any other camera

        EyeComparison comparison = cam.stereoEnabled && mode != MaskMode.Off
            ? eyeComparison
            : EyeComparison.Off;
        bool bilateralRecording = eyeComparison == EyeComparison.BilateralRecording;
        if (bilateralRecording)
            comparison = EyeComparison.Off;
        bool comparingEyes = comparison != EyeComparison.Off;
        SetComparisonMarkerHidden(comparingEyes || bilateralRecording);
#if UNITY_EDITOR
        SetComparisonMirror(comparingEyes);
#endif

        if (eyes == EyeSettings.Same)
        {
            // "Same": Scotoma Diameter sets both eyes (shown in each eye's settings too).
            if (leftEye != null) leftEye.diameter = scotomaDiameter;
            if (rightEye != null) rightEye.diameter = scotomaDiameter;
        }
        UpdateGaze();

        Transform head = xrCamera.transform;
        Vector3 leftDir = head.TransformDirection(leftDirInHead);
        Vector3 rightDir = head.TransformDirection(rightDirInHead);
        Vector3 fixation = head.TransformPoint(fixationInHead);

        if (xrCamera.stereoEnabled)
        {
            var L = Camera.StereoscopicEye.Left;
            var R = Camera.StereoscopicEye.Right;
            Matrix4x4 viewL = xrCamera.GetStereoViewMatrix(L), projL = xrCamera.GetStereoProjectionMatrix(L);
            Matrix4x4 viewR = xrCamera.GetStereoViewMatrix(R), projR = xrCamera.GetStereoProjectionMatrix(R);

            Shader.SetGlobalMatrix(ViewToGuideL, GetViewToGuide(viewL));
            Shader.SetGlobalMatrix(ViewToGuideR, GetViewToGuide(viewR));
            Shader.SetGlobalMatrix(ViewToStatusL, GetViewToTaskStatus(viewL));
            Shader.SetGlobalMatrix(ViewToStatusR, GetViewToTaskStatus(viewR));

            // Multipass needs the active eye even when both eyes use the same mask.
            Shader.SetGlobalVector(EyePositionL, viewL.inverse.GetColumn(3));
            Shader.SetGlobalVector(EyePositionR, viewR.inverse.GetColumn(3));

            if (perEyeActive)
            {
                SetEyeFromDirection(viewL, projL, leftDir, GazeTanL, ProjL);    // left eye's own gaze
                SetEyeFromDirection(viewR, projR, rightDir, GazeTanR, ProjR);   // right eye's own gaze
            }
            else
            {
                SetEyeFromPoint(viewL, projL, fixation, GazeTanL, ProjL);
                SetEyeFromPoint(viewR, projR, fixation, GazeTanR, ProjR);
            }
        }
        else   // editor without a headset: one ordinary camera, treated as the left eye
        {
            Matrix4x4 view = xrCamera.worldToCameraMatrix, proj = xrCamera.projectionMatrix;
            Shader.SetGlobalMatrix(ViewToGuideL, GetViewToGuide(view));
            Shader.SetGlobalMatrix(ViewToGuideR, Matrix4x4.zero);
            Shader.SetGlobalMatrix(ViewToStatusL, GetViewToTaskStatus(view));
            Shader.SetGlobalMatrix(ViewToStatusR, Matrix4x4.zero);
            if (perEyeActive)
                SetEyeFromDirection(view, proj, (leftDir + rightDir).normalized, GazeTanL, ProjL);
            else
                SetEyeFromPoint(view, proj, fixation, GazeTanL, ProjL);
        }

        Shader.SetGlobalFloat(Mode, (float)mode);
        Shader.SetGlobalFloat(Comparison, (float)comparison);
        Shader.SetGlobalFloat(StereoEnabled, xrCamera.stereoEnabled ? 1f : 0f);
        SendEye(true, RadiusDegL, ShapeAL, ShapePL, BlurOuterDegL, EyeEnabledL);
        SendEye(false, RadiusDegR, ShapeAR, ShapePR, BlurOuterDegR, EyeEnabledR);
        Shader.SetGlobalFloat(MonoRight, desktopShowsRightEye ? 1f : 0f);
        Shader.SetGlobalFloat(EdgeDeg, edge);
        Shader.SetGlobalFloat(GreyMix, greyMix);
        Shader.SetGlobalFloat(WarpWidthDeg, warpWidth);
        Shader.SetGlobalFloat(WarpAmpDeg, warpAmplitude);
        Shader.SetGlobalFloat(WarpWaveDeg, warpWavelength);
        Shader.SetGlobalFloat(BlurPeakDeg, blurPeak);
        Shader.SetGlobalFloat(Border, border);
        Shader.SetGlobalFloat(FlipY, flipY ? 1f : 0f);
        Shader.SetGlobalFloat(ShowGaze, showGazeCross && !bilateralRecording ? 1f : 0f);
    }

    /// <summary>Like the per-eye version, with the larger of the two eyes' obscured radii.</summary>
    internal bool TryGetAidView(out Ray left, out Ray right, out float obscuredRadius)
    {
        bool ok = TryGetAidView(out left, out right, out float obscuredLeft, out float obscuredRight);
        obscuredRadius = Mathf.Max(obscuredLeft, obscuredRight);
        return ok;
    }

    /// <summary>
    /// Each eye's gaze ray and the radius (deg) around it that its mask can affect (core, edge,
    /// distortion and blur). A healthy eye's radius is 0.
    /// </summary>
    internal bool TryGetAidView(out Ray left, out Ray right, out float obscuredLeft, out float obscuredRight)
    {
        left = right = default;
        obscuredLeft = obscuredRight = 0f;
        if (xrCamera == null)
            return false;

        UpdateGaze();
        Transform head = xrCamera.transform;
        Vector3 fixation = head.TransformPoint(fixationInHead);
        Vector3 leftOrigin = xrCamera.stereoEnabled
            ? (Vector3)xrCamera.GetStereoViewMatrix(Camera.StereoscopicEye.Left).inverse.GetColumn(3)
            : head.position;
        Vector3 rightOrigin = xrCamera.stereoEnabled
            ? (Vector3)xrCamera.GetStereoViewMatrix(Camera.StereoscopicEye.Right).inverse.GetColumn(3)
            : head.position;

        if (perEyeActive && !xrCamera.stereoEnabled)
        {
            left = right = new Ray(head.position, head.TransformDirection((leftDirInHead + rightDirInHead).normalized));
        }
        else
        {
            left = new Ray(leftOrigin, perEyeActive ? head.TransformDirection(leftDirInHead) : fixation - leftOrigin);
            right = new Ray(rightOrigin, perEyeActive ? head.TransformDirection(rightDirInHead) : fixation - rightOrigin);
        }
        obscuredLeft = ObscuredRadius(true);
        obscuredRight = ObscuredRadius(false);
        return true;
    }

    float ObscuredRadius(bool left)
        => EyeHasMask(left) ? Mathf.Max(blurOuterRadius, CoreRadiusFor(left) + Mathf.Max(edge, warpWidth)) : 0f;

    /// <summary>False for a healthy eye (Different eyes with diameter 0 or the eye switched off).</summary>
    internal bool EyeHasMask(bool left)
    {
        Resolve(left, out bool on, out _, out _, out _);
        return on;
    }

    /// <summary>
    /// Largest radius (deg) this eye's irregular core can reach: core radius x (1 + shape amplitudes); 0 if healthy.
    /// Used for the core-only occlusion measure.
    /// </summary>
    internal float CoreRadiusFor(bool left)
    {
        if (!GetOutline(left, out float baseRadius, out Vector4 a, out _))
            return 0f;
        return baseRadius * (1f + a.x + a.y + a.z + a.w);
    }

    /// <summary>The larger of the two eyes' core radii.</summary>
    internal float CoreRadiusDeg => Mathf.Max(CoreRadiusFor(true), CoreRadiusFor(false));

    /// <summary>This eye's blind-spot diameter in degrees (0 = healthy), for logging.</summary>
    internal float DiameterFor(bool left)
    {
        Resolve(left, out bool on, out float diameter, out _, out _);
        return on ? diameter : 0f;
    }

    /// <summary>
    /// Padding (deg) outside the irregular outline that aids must clear: the wider of the soft edge and the
    /// distortion ring, plus 1.5 deg for gaze error (#20). Applied along each direction of the real outline,
    /// so a window below the blind spot sits just under its lowest point, not at its widest radius.
    /// </summary>
    internal float HardPadDeg => Mathf.Max(edge, warpWidth) + 1.5f;

    /// <summary>
    /// One eye's irregular outline, exactly as the shader draws it: base radius, amplitudes, phases.
    /// Returns false for a healthy eye.
    /// </summary>
    internal bool GetOutline(bool left, out float baseRadiusDeg, out Vector4 amplitudes, out Vector4 phases)
    {
        Resolve(left, out bool on, out float diameter, out int seed, out float irr);
        ref Shape shape = ref (left ? ref shapeL : ref shapeR);
        UpdateShape(ref shape, seed, irr);
        baseRadiusDeg = on ? diameter * .5f : 0f;
        amplitudes = shape.amplitudes;
        phases = shape.phases;
        return on;
    }

    /// <summary>
    /// This eye's settings. Same: Scotoma Diameter / Shape Seed / Irregularity for both eyes.
    /// Different: the eye's own EyeMask.
    /// </summary>
    void Resolve(bool left, out bool on, out float diameter, out int seed, out float irr)
    {
        if (eyes == EyeSettings.Same)
        {
            on = scotomaDiameter > 0f;
            diameter = scotomaDiameter;
            seed = shapeSeed;
            irr = irregularity;
            return;
        }
        EyeMask eye = left ? leftEye : rightEye;
        on = eye != null && eye.enabled && eye.diameter > 0f;
        diameter = eye != null ? eye.diameter : 0f;
        seed = eye != null ? eye.seed : 1;
        irr = eye != null ? eye.irregularity : 0f;
    }

    void SendEye(bool left, int radiusId, int shapeAId, int shapePId, int blurOuterId, int enabledId)
    {
        bool on = GetOutline(left, out float baseRadius, out Vector4 amplitudes, out Vector4 phases);
        Shader.SetGlobalFloat(enabledId, on ? 1f : 0f);
        Shader.SetGlobalFloat(radiusId, baseRadius);
        Shader.SetGlobalVector(shapeAId, amplitudes);
        Shader.SetGlobalVector(shapePId, phases);
        Shader.SetGlobalFloat(blurOuterId, blurOuterRadius);
    }

    internal Matrix4x4 GetViewToGuide(Matrix4x4 view) => GetViewToBoard(unmaskedGuide, view);

    internal Matrix4x4 GetViewToTaskStatus(Matrix4x4 view) => GetViewToBoard(taskStatusBoard, view);

    static Matrix4x4 GetViewToBoard(Transform board, Matrix4x4 view)
        => board != null && board.gameObject.activeInHierarchy
            ? board.worldToLocalMatrix * view.inverse
            : Matrix4x4.zero;

#if UNITY_EDITOR
    System.Collections.IEnumerator CaptureRecordingFrame()
    {
        var endOfFrame = new WaitForEndOfFrame();
        while (true)
        {
            yield return endOfFrame;
            if (xrCamera != null)
                RecordingFrameReady?.Invoke(this);
        }
    }

#endif
    /// <param name="eye">0 = both eyes' average gaze, 1 = left eye's gaze, 2 = right eye's gaze.</param>
    internal void GetRecordingProjection(Camera camera, out Vector4 gazeTan, out Vector4 projection, int eye = 0)
    {
        Transform head = xrCamera.transform;
        Matrix4x4 view = camera.worldToCameraMatrix;
        Vector3 dirInHead = eye == 1 ? leftDirInHead : eye == 2 ? rightDirInHead : (leftDirInHead + rightDirInHead).normalized;
        Vector3 gazeInView = perEyeActive
            ? view.MultiplyVector(head.TransformDirection(dirInHead))
            : view.MultiplyPoint(head.TransformPoint(fixationInHead));
        float depth = Mathf.Max(-gazeInView.z, 1e-3f);
        gazeTan = new Vector4(gazeInView.x / depth, gazeInView.y / depth, 0f, 0f);
        Matrix4x4 p = camera.projectionMatrix;
        projection = new Vector4(p.m00, p.m11, p.m02, p.m12);
    }

#if UNITY_EDITOR
    void SetComparisonMirror(bool active)
    {
        if (comparisonMirrorActive == active)
            return;

        comparisonMirrorActive = active;
        if (active)
        {
            previousMirrorMode = XRSRPSettings.mirrorViewMode;
            XRSRPSettings.mirrorViewMode = XRMirrorViewBlitMode.SideBySide;
        }
        else if (XRSRPSettings.mirrorViewMode == XRMirrorViewBlitMode.SideBySide)
        {
            XRSRPSettings.mirrorViewMode = previousMirrorMode;
        }
    }
#endif

    void SetComparisonMarkerHidden(bool hide)
    {
        Renderer markerToHide = hide ? comparisonWorldMarker : null;
        if (hiddenComparisonMarker == markerToHide)
            return;

        if (hiddenComparisonMarker != null)
            hiddenComparisonMarker.forceRenderingOff = wasMarkerForcedOff;

        hiddenComparisonMarker = markerToHide;
        if (hiddenComparisonMarker != null)
        {
            wasMarkerForcedOff = hiddenComparisonMarker.forceRenderingOff;
            hiddenComparisonMarker.forceRenderingOff = true;
        }
    }

    /// <summary>
    /// Reads the gaze source and stores the result relative to the head.
    /// If the reading is bad (blink, low confidence), nothing changes: the last good gaze is kept.
    /// </summary>
    void UpdateGaze()
    {
        Transform head = xrCamera.transform;

        if (lockTo == LockTo.Head)
        {
            // Fixed to the centre of each eye's view, like a phone app or simulation goggles.
            leftDirInHead = rightDirInHead = Vector3.forward;
            perEyeActive = true;
            return;
        }

        if (gaze == null || !gaze.TryGetGaze(out var left, out var right, out var perEye))
            return;   // keep the last good gaze

        if (perEye && !forceCombinedGaze)
        {
            // Each eye's own line of sight. A direction alone fixes where the patch sits
            // in that eye's view, at any depth, so no raycast is needed.
            leftDirInHead = head.InverseTransformDirection(left.direction);
            rightDirInHead = head.InverseTransformDirection(right.direction);
            perEyeActive = true;
        }
        else
        {
            // One combined ray: find where it lands, then centre each eye's patch on that point.
            Ray combined = perEye
                ? new Ray((left.origin + right.origin) * 0.5f, (left.direction + right.direction).normalized)
                : left;
            float d = Physics.Raycast(combined, out var hit, maxFixationDistance, fixationLayers, QueryTriggerInteraction.Ignore)
                ? hit.distance
                : defaultFixationDistance;
            fixationInHead = head.InverseTransformPoint(combined.GetPoint(d));
            perEyeActive = false;
        }
    }

    /// <summary>
    /// The irregular outline: a circle plus 2, 3, 4 and 5 bumps, with strengths and rotations
    /// drawn from the seed. Recomputed only when the seed or irregularity changes.
    /// </summary>
    static void UpdateShape(ref Shape shape, int seed, float irr)
    {
        if (shape.valid && shape.seed == seed && Mathf.Approximately(shape.irregularity, irr))
            return;

        var rng = new System.Random(seed);
        float Amp() => (float)rng.NextDouble() * irr;
        float Phase() => (float)(rng.NextDouble() * 2 * Mathf.PI);

        // Same draw order as the original design: four amplitudes, then four phases.
        shape.amplitudes = new Vector4(Amp(), Amp() * 0.7f, Amp() * 0.5f, Amp() * 0.35f);
        shape.phases = new Vector4(Phase(), Phase(), Phase(), Phase());
        shape.seed = seed;
        shape.irregularity = irr;
        shape.valid = true;
    }

    /// <summary>
    /// Per-eye: rotates this eye's gaze direction into the eye's own frame and converts it to
    /// tangent coordinates. Picture a sheet of glass 1 unit in front of the eye: these are where
    /// the gaze ray crosses it. Also sends the 4 projection numbers that map that glass onto the
    /// eye's screen.
    /// </summary>
    static void SetEyeFromDirection(Matrix4x4 view, Matrix4x4 proj, Vector3 worldDir, int gazeId, int projId)
    {
        SendTan(view.MultiplyVector(worldDir), proj, gazeId, projId);
    }

    /// <summary>Combined fallback: the same, using the line from this eye to the fixation point.</summary>
    static void SetEyeFromPoint(Matrix4x4 view, Matrix4x4 proj, Vector3 worldPoint, int gazeId, int projId)
    {
        SendTan(view.MultiplyPoint(worldPoint), proj, gazeId, projId);
    }

    static void SendTan(Vector3 v, Matrix4x4 proj, int gazeId, int projId)
    {
        float z = Mathf.Min(v.z, -1e-3f);   // view space looks down -Z; keep it in front of the eye
        Shader.SetGlobalVector(gazeId, new Vector4(v.x / -z, v.y / -z, 0, 0));
        Shader.SetGlobalVector(projId, new Vector4(proj.m00, proj.m11, proj.m02, proj.m12));
    }
}
