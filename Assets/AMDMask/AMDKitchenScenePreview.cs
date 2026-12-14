#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Displays the same kitchen geometry in the Scene view without running trial code.</summary>
[InitializeOnLoad]
internal static class AMDKitchenScenePreview
{
    const string SceneName = "AMDKitchen";
    static readonly Dictionary<int, GameObject> Rooms = new();

    static AMDKitchenScenePreview()
    {
        EditorSceneManager.sceneOpened += (_, _) => ScheduleRefresh();
        EditorSceneManager.sceneClosed += RemoveRoom;
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
        AssemblyReloadEvents.beforeAssemblyReload += ClearRooms;
        ScheduleRefresh();
    }

    static void OnPlayModeChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.ExitingEditMode)
            ClearRooms();
        else if (state == PlayModeStateChange.EnteredEditMode)
            ScheduleRefresh();
    }

    [MenuItem("Window/XR/Refresh AMD Kitchen Scene Preview")]
    static void Refresh()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            return;

        ClearRooms();
        ScheduleRefresh();
    }

    static void ScheduleRefresh()
    {
        EditorApplication.delayCall -= ShowRooms;
        EditorApplication.delayCall += ShowRooms;
    }

    static void ShowRooms()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            return;

        for (int index = 0; index < SceneManager.sceneCount; index++)
        {
            Scene scene = SceneManager.GetSceneAt(index);
            if (!scene.isLoaded || scene.name != SceneName
                || (Rooms.TryGetValue(scene.handle, out var existing) && existing))
                continue;

            AMDKitchenStudy study = null;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                study = root.GetComponentInChildren<AMDKitchenStudy>();
                if (study != null)
                    break;
            }
            if (study == null)
                continue;

            var room = new GameObject("AMD Kitchen (Scene Preview)");
            SceneManager.MoveGameObjectToScene(room, scene);
            try
            {
                study.BuildLayout(room.transform, editorPreview: true);
                foreach (Transform part in room.GetComponentsInChildren<Transform>(true))
                    part.gameObject.hideFlags = HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild | HideFlags.NotEditable;
                Rooms[scene.handle] = room;
            }
            catch (System.Exception exception)
            {
                Object.DestroyImmediate(room);
                Debug.LogException(exception, study);
            }
        }

        SceneView.RepaintAll();
    }

    static void RemoveRoom(Scene scene)
    {
        if (Rooms.Remove(scene.handle, out GameObject room) && room)
            Object.DestroyImmediate(room);
    }

    static void ClearRooms()
    {
        EditorApplication.delayCall -= ShowRooms;
        foreach (GameObject room in Rooms.Values)
        {
            if (room)
                Object.DestroyImmediate(room);
        }
        Rooms.Clear();
    }
}
#endif
