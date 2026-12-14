#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

sealed class AMDComparePreview : EditorWindow
{
    const string SceneName = "AMDMaskTest";
    const int Width = 960;
    const int Height = 540;
    const float Gap = 12f;

    static readonly int Mode = Shader.PropertyToID("_AMD_Mode");
    static readonly int PreviewEye = Shader.PropertyToID("_AMD_PreviewEye");
    static readonly int PreviewGazeOnly = Shader.PropertyToID("_AMD_PreviewGazeOnly");
    static readonly int PreviewMaskOverlay = Shader.PropertyToID("_AMD_PreviewMaskOverlay");
    static readonly int PreviewGazeTan = Shader.PropertyToID("_AMD_PreviewGazeTan");
    static readonly int PreviewProjection = Shader.PropertyToID("_AMD_PreviewProjection");

    Camera recordingCamera;
    RenderTexture sceneImage;
    RenderTexture gazeImage;
    RenderTexture maskImage;
    RenderTexture simulationImage;
    Material gazeMaterial;
    Material maskMaterial;
    Material simulationMaterial;
    bool hasFrame;
    double lastCaptureTime;
    string captureError;

    [MenuItem("Window/XR/AMD Eye Comparison Preview")]
    static void Open() => GetWindow<AMDComparePreview>("AMD Recording Preview");

    void OnEnable()
    {
        AMDMaskController.RecordingFrameReady += Capture;
        EditorApplication.playModeStateChanged += ResetPreview;
    }

    void OnDisable()
    {
        AMDMaskController.RecordingFrameReady -= Capture;
        EditorApplication.playModeStateChanged -= ResetPreview;
        ReleaseResources();
    }

    void ResetPreview(PlayModeStateChange state)
    {
        hasFrame = false;
        lastCaptureTime = 0d;
        captureError = null;
        if (state == PlayModeStateChange.ExitingPlayMode)
            ReleaseResources();
        Repaint();
    }

    void Capture(AMDMaskController controller)
    {
        if (controller.xrCamera.gameObject.scene.name != SceneName || captureError != null)
            return;

        if (controller.eyeComparison != EyeComparison.BilateralRecording || controller.mode == MaskMode.Off)
        {
            if (hasFrame)
            {
                hasFrame = false;
                Repaint();
            }
            return;
        }

        double now = EditorApplication.timeSinceStartup;
        if (now - lastCaptureTime < 1d / 30d)
            return;
        lastCaptureTime = now;

        if (!EnsureResources())
            return;

        Camera source = controller.xrCamera;
        recordingCamera.CopyFrom(source);
        recordingCamera.enabled = false;
        recordingCamera.targetTexture = sceneImage;
        recordingCamera.rect = new Rect(0f, 0f, 1f, 1f);
        recordingCamera.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);
        recordingCamera.ResetWorldToCameraMatrix();
        recordingCamera.fieldOfView = 60f;
        recordingCamera.aspect = (float)Width / Height;
        recordingCamera.ResetProjectionMatrix();

        var request = new UniversalRenderPipeline.SingleCameraRequest { destination = sceneImage };
        if (!RenderPipeline.SupportsRenderRequest(recordingCamera, request))
        {
            captureError = "The active render pipeline cannot render the recording camera.";
            Repaint();
            return;
        }

        // The spectator needs a clean frame. Restore the live headset setting before
        // producing the three diagnostic outputs from that same captured frame.
        float savedMode = Shader.GetGlobalFloat(Mode);
        try
        {
            Shader.SetGlobalFloat(Mode, 0f);
            RenderPipeline.SubmitRenderRequest(recordingCamera, request);
        }
        finally
        {
            Shader.SetGlobalFloat(Mode, savedMode);
        }

        controller.GetRecordingProjection(recordingCamera, out Vector4 gaze, out Vector4 projection);
        CommandBuffer commands = CommandBufferPool.Get("AMD recording views");
        try
        {
            QueueView(commands, gazeImage, gazeMaterial, gaze, projection);
            QueueView(commands, maskImage, maskMaterial, gaze, projection);
            QueueView(commands, simulationImage, simulationMaterial, gaze, projection);
            Graphics.ExecuteCommandBuffer(commands);
        }
        finally
        {
            CommandBufferPool.Release(commands);
        }

        hasFrame = true;
        Repaint();
    }

    void QueueView(CommandBuffer commands, RenderTexture destination, Material material, Vector4 gaze, Vector4 projection)
    {
        material.SetVector(PreviewGazeTan, gaze);
        material.SetVector(PreviewProjection, projection);
        Blitter.BlitTexture(commands, new RenderTargetIdentifier(sceneImage),
            new RenderTargetIdentifier(destination), material, 0);
    }

    bool EnsureResources()
    {
        if (recordingCamera != null)
            return true;

        Shader shader = Shader.Find("AMD/GazeMask");
        if (shader == null)
        {
            captureError = "The AMD mask shader could not be loaded.";
            Repaint();
            return false;
        }

        var cameraObject = new GameObject("AMD Recording Camera") { hideFlags = HideFlags.HideAndDontSave };
        recordingCamera = cameraObject.AddComponent<Camera>();
        recordingCamera.enabled = false;
        cameraObject.AddComponent<UniversalAdditionalCameraData>().allowXRRendering = false;

        sceneImage = CreateTexture("AMD clean recording frame", 24);
        gazeImage = CreateTexture("AMD gaze marker");
        maskImage = CreateTexture("AMD mask overlay");
        simulationImage = CreateTexture("AMD simulated view");
        gazeMaterial = CreateMaterial(shader);
        gazeMaterial.SetFloat(PreviewGazeOnly, 1f);
        maskMaterial = CreateMaterial(shader);
        maskMaterial.SetFloat(PreviewMaskOverlay, 1f);
        simulationMaterial = CreateMaterial(shader);
        return true;
    }

    static Material CreateMaterial(Shader shader)
    {
        var material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        material.SetFloat(PreviewEye, 1f);
        return material;
    }

    static RenderTexture CreateTexture(string textureName, int depth = 0)
    {
        var texture = new RenderTexture(Width, Height, depth, RenderTextureFormat.ARGB32)
        {
            hideFlags = HideFlags.HideAndDontSave,
            name = textureName
        };
        texture.Create();
        return texture;
    }

    void ReleaseResources()
    {
        if (recordingCamera != null)
            DestroyImmediate(recordingCamera.gameObject);
        recordingCamera = null;

        ReleaseTexture(ref sceneImage);
        ReleaseTexture(ref gazeImage);
        ReleaseTexture(ref maskImage);
        ReleaseTexture(ref simulationImage);
        ReleaseMaterial(ref gazeMaterial);
        ReleaseMaterial(ref maskMaterial);
        ReleaseMaterial(ref simulationMaterial);
    }

    static void ReleaseTexture(ref RenderTexture texture)
    {
        if (texture == null)
            return;

        texture.Release();
        DestroyImmediate(texture);
        texture = null;
    }

    static void ReleaseMaterial(ref Material material)
    {
        if (material == null)
            return;

        DestroyImmediate(material);
        material = null;
    }

    void OnGUI()
    {
        if (!EditorApplication.isPlaying || !hasFrame
            || UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != SceneName)
        {
            EditorGUILayout.HelpBox(captureError ?? "Play AMDMaskTest, then select V1 and Bilateral Recording in the AMD Mask Inspector.", MessageType.Info);
            return;
        }

        Rect labels = EditorGUILayout.GetControlRect();
        Rect views = GUILayoutUtility.GetRect(0f, 0f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
        DrawPanel(labels, views, 0, "Gaze marker", gazeImage);
        DrawPanel(labels, views, 1, "Mask on scene", maskImage);
        DrawPanel(labels, views, 2, "Simulated view", simulationImage);
    }

    static void DrawPanel(Rect labels, Rect views, int index, string label, Texture texture)
    {
        EditorGUI.LabelField(Column(labels, index), label, EditorStyles.boldLabel);
        GUI.DrawTexture(Column(views, index), texture, ScaleMode.ScaleToFit, false);
    }

    static Rect Column(Rect bounds, int index)
    {
        float width = Mathf.Max(0f, (bounds.width - 2f * Gap) / 3f);
        return new Rect(bounds.x + index * (width + Gap), bounds.y, width, bounds.height);
    }
}
#endif
