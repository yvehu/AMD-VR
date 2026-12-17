#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

sealed class AMDComparePreview : EditorWindow
{
    const string MaskTestScene = "AMDMaskTest";
    const string ReadingDemoScene = "AMDReadingDemo";
    const string KitchenScene = "AMDKitchen";
    const int Width = 960;
    const int Height = 540;
    const float Gap = 12f;

    static readonly int Mode = Shader.PropertyToID("_AMD_Mode");
    static readonly int PreviewEye = Shader.PropertyToID("_AMD_PreviewEye");
    static readonly int PreviewGazeOnly = Shader.PropertyToID("_AMD_PreviewGazeOnly");
    static readonly int PreviewMaskOverlay = Shader.PropertyToID("_AMD_PreviewMaskOverlay");
    static readonly int PreviewGazeTan = Shader.PropertyToID("_AMD_PreviewGazeTan");
    static readonly int PreviewViewToGuide = Shader.PropertyToID("_AMD_PreviewViewToGuide");
    static readonly int PreviewViewToStatus = Shader.PropertyToID("_AMD_PreviewViewToStatus");
    static readonly int PreviewProjection = Shader.PropertyToID("_AMD_PreviewProjection");
    static readonly int PreviewRight = Shader.PropertyToID("_AMD_PreviewRight");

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
    string recordingCondition;
    string captureScene;
    string lastKitchenComparison;
    Vector2 lastKitchenTimes;
    bool kitchenDiagnostics;
    Vector2 gazeInImage;
    readonly Vector2[] maskOutline = new Vector2[49];
    readonly Vector2[] magnifierOutline = new Vector2[5];
    readonly Vector3[] overlayPoints = new Vector3[49];
    bool showMaskOutline, showMagnifierOutline, magnifierOccluded;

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
        string scene = controller.xrCamera.gameObject.scene.name;
        if (!SupportsScene(scene) || captureError != null)
            return;

        if (controller.eyeComparison != EyeComparison.BilateralRecording || (controller.mode == MaskMode.Off && scene == MaskTestScene))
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

        // Show the eye chosen on the controller (Desktop Shows Right Eye): its gaze and its blind spot.
        int eye = controller.desktopShowsRightEye ? 2 : 1;
        controller.GetRecordingProjection(recordingCamera, out Vector4 gaze, out Vector4 projection, eye);
        foreach (var material in new[] { gazeMaterial, maskMaterial, simulationMaterial })
            material.SetFloat(PreviewRight, eye == 2 ? 1f : 0f);
        Matrix4x4 viewToGuide = controller.GetViewToGuide(recordingCamera.worldToCameraMatrix);
        gazeInImage = new Vector2((gaze.x * projection.x - projection.z + 1f) * .5f,
            (gaze.y * projection.y - projection.w + 1f) * .5f);
        maskMaterial.SetMatrix(PreviewViewToGuide, viewToGuide);
        simulationMaterial.SetMatrix(PreviewViewToGuide, viewToGuide);
        Matrix4x4 viewToStatus = controller.GetViewToTaskStatus(recordingCamera.worldToCameraMatrix);
        maskMaterial.SetMatrix(PreviewViewToStatus, viewToStatus);
        simulationMaterial.SetMatrix(PreviewViewToStatus, viewToStatus);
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

        var demo = controller.GetComponent<AMDReadingDemoController>();
        var kitchen = controller.GetComponent<AMDKitchenStudy>();
        recordingCondition = kitchen != null ? kitchen.RecordingCondition
            : demo != null ? demo.RecordingCondition : controller.mode.ToString();
        lastKitchenComparison = kitchen != null ? kitchen.LastComparison : null;
        lastKitchenTimes = kitchen != null ? kitchen.LastComparisonTimes : Vector2.zero;
        UpdateKitchenOverlay(controller, kitchen);
        captureScene = scene;
        hasFrame = true;
        Repaint();
    }

    void UpdateKitchenOverlay(AMDMaskController controller, AMDKitchenStudy kitchen)
    {
        showMaskOutline = showMagnifierOutline = false;
        if (kitchen == null || controller.mode == MaskMode.Off
            || !controller.TryGetAidView(out Ray left, out Ray right, out float radius))
            return;

        Vector3 direction = (left.direction + right.direction).normalized;
        Vector3 rightward = Vector3.Cross(recordingCamera.transform.up, direction).normalized;
        Vector3 upward = Vector3.Cross(direction, rightward);
        float extent = Mathf.Tan(radius * Mathf.Deg2Rad);
        for (int index = 0; index < maskOutline.Length; index++)
        {
            float angle = index * (2f * Mathf.PI / (maskOutline.Length - 1));
            Vector3 point = recordingCamera.transform.position + 3f *
                (direction + extent * (Mathf.Cos(angle) * rightward + Mathf.Sin(angle) * upward));
            Vector3 uv = recordingCamera.WorldToViewportPoint(point);
            if (uv.z <= 0f)
                return;
            maskOutline[index] = uv;
        }
        showMaskOutline = true;

        if (!kitchen.TryGetMagnifierDiagnostic(out Transform panel, out magnifierOccluded))
            return;
        Vector2 half = AMDKitchenLayout.MagnifierSize * .5f;
        for (int index = 0; index < magnifierOutline.Length; index++)
        {
            float x = index is 1 or 2 ? half.x : -half.x;
            float y = index is 2 or 3 ? half.y : -half.y;
            Vector3 uv = recordingCamera.WorldToViewportPoint(panel.TransformPoint(new Vector3(x,y,-.013f)));
            if (uv.z <= 0f)
                return;
            magnifierOutline[index] = uv;
        }
        showMagnifierOutline = true;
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
            || !SupportsScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name))
        {
            EditorGUILayout.HelpBox(captureError ?? "Play AMDKitchen or AMDReadingDemo, or play AMDMaskTest with V1 and Bilateral Recording selected.", MessageType.Info);
            return;
        }

        using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
        {
            GUILayout.Label(recordingCondition, EditorStyles.miniBoldLabel);
            if (captureScene == KitchenScene)
                kitchenDiagnostics = GUILayout.Toggle(kitchenDiagnostics, "Diagnostics", EditorStyles.toolbarButton);
            GUILayout.FlexibleSpace();
            if (captureScene == KitchenScene && GUILayout.Button("Save clean view", EditorStyles.toolbarButton))
                SaveFigure(false, clean: true);
            if (GUILayout.Button("Save simulated view", EditorStyles.toolbarButton))
                SaveFigure(false);
            if (GUILayout.Button("Save comparison figure", EditorStyles.toolbarButton))
                SaveFigure(true);
        }

        if (captureScene == KitchenScene && !kitchenDiagnostics)
        {
            DrawKitchenComparison();
            return;
        }

        Rect labels = EditorGUILayout.GetControlRect();
        float imageHeight = Mathf.Max(1f, Mathf.Min((position.width - 2f * Gap - 16f) / 3f * Height / Width, position.height - 64f));
        Rect views = GUILayoutUtility.GetRect(1f, imageHeight, GUILayout.ExpandWidth(true));
        DrawPanel(labels, views, 0, "Gaze marker", gazeImage);
        DrawPanel(labels, views, 1, "Mask on scene", maskImage);
        DrawPanel(labels, views, 2, "Simulated view", simulationImage);
    }

    void DrawKitchenComparison()
    {
        if (!string.IsNullOrEmpty(lastKitchenComparison))
        {
            EditorGUILayout.LabelField(lastKitchenComparison, EditorStyles.boldLabel);
            float scale = Mathf.Max(.01f, Mathf.Max(lastKitchenTimes.x, lastKitchenTimes.y));
            EditorGUI.ProgressBar(EditorGUILayout.GetControlRect(), lastKitchenTimes.x / scale,
                $"Fixed · {lastKitchenTimes.x:F1} s");
            EditorGUI.ProgressBar(EditorGUILayout.GetControlRect(), lastKitchenTimes.y / scale,
                $"Adaptive · {lastKitchenTimes.y:F1} s");
        }

        Rect titles = EditorGUILayout.GetControlRect();
        float width = Mathf.Max(1f, (titles.width - Gap) * .5f);
        Rect row = GUILayoutUtility.GetRect(1f, width * Height / Width, GUILayout.ExpandWidth(true));
        Rect left = new Rect(row.x, row.y, width, row.height);
        Rect right = new Rect(row.x + width + Gap, row.y, width, row.height);
        EditorGUI.LabelField(new Rect(titles.x, titles.y, width, titles.height), "Clean reference", EditorStyles.boldLabel);
        EditorGUI.LabelField(new Rect(titles.x + width + Gap, titles.y, width, titles.height), "Simulated view", EditorStyles.boldLabel);
        GUI.DrawTexture(left, sceneImage, ScaleMode.ScaleToFit, false);
        GUI.DrawTexture(right, simulationImage, ScaleMode.ScaleToFit, false);
        DrawGazeRing(left);
        DrawGazeRing(right);
        if (Event.current.type == EventType.Repaint)
        {
            GUI.BeginGroup(right);
            var bounds = new Rect(0,0,right.width,right.height);
            if (showMaskOutline)
                DrawOutline(bounds, maskOutline, new Color(1f,.27f,.27f));
            if (showMagnifierOutline)
                DrawOutline(bounds, magnifierOutline, magnifierOccluded ? new Color(1f,.27f,.27f) : new Color(.24f,.95f,.50f));
            GUI.EndGroup();
        }
    }

    void DrawOutline(Rect bounds, Vector2[] vertices, Color color)
    {
        for (int index = 0; index < vertices.Length; index++)
            overlayPoints[index] = new Vector3(vertices[index].x * bounds.width, (1f - vertices[index].y) * bounds.height);
        Handles.BeginGUI();
        Color previous = Handles.color;
        Handles.color = color;
        for (int index = 1; index < vertices.Length; index++)
            Handles.DrawLine(overlayPoints[index - 1], overlayPoints[index], 2f);
        Handles.color = previous;
        Handles.EndGUI();
    }

    void DrawGazeRing(Rect bounds)
    {
        if (gazeInImage.x < 0f || gazeInImage.x > 1f || gazeInImage.y < 0f || gazeInImage.y > 1f
            || Event.current.type != EventType.Repaint)
            return;

        var center = new Vector3(bounds.x + gazeInImage.x * bounds.width,
            bounds.y + (1f - gazeInImage.y) * bounds.height, 0f);
        Handles.BeginGUI();
        Color previous = Handles.color;
        Handles.color = Color.black;
        Handles.DrawWireDisc(center, Vector3.forward, 6f, 3f);
        Handles.color = Color.white;
        Handles.DrawWireDisc(center, Vector3.forward, 6f, 1.2f);
        Handles.color = previous;
        Handles.EndGUI();
    }

    void SaveFigure(bool comparison, bool clean = false)
    {
        string name = captureScene + (comparison ? "-comparison" : clean ? "-clean" : "-simulated-view");
        string path = EditorUtility.SaveFilePanel("Save recording frame", "", name, "png");
        if (string.IsNullOrEmpty(path))
            return;

        RenderTexture[] frames = comparison
            ? new[] { gazeImage, maskImage, simulationImage }
            : new[] { clean ? sceneImage : simulationImage };
        var output = new Texture2D(Width * frames.Length, Height, TextureFormat.RGB24, false);
        RenderTexture previous = RenderTexture.active;
        try
        {
            for (int i = 0; i < frames.Length; i++)
            {
                RenderTexture.active = frames[i];
                output.ReadPixels(new Rect(0, 0, Width, Height), i * Width, 0, false);
            }
            output.Apply(false);
            System.IO.File.WriteAllBytes(path, output.EncodeToPNG());
        }
        catch (System.IO.IOException exception)
        {
            EditorUtility.DisplayDialog("Could not save recording frame", exception.Message, "OK");
        }
        finally
        {
            RenderTexture.active = previous;
            DestroyImmediate(output);
        }
    }

    static bool SupportsScene(string scene) => scene == MaskTestScene || scene == ReadingDemoScene || scene == KitchenScene;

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
