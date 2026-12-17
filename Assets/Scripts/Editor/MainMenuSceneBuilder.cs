#if UNITY_EDITOR
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Sam tworzy scenę Assets/Scenes/MainMenu.unity (jeśli jej brak) i ustawia ją jako pierwszą w Build Settings.
/// Można też wywołać ręcznie: menu Toys Revolution → Utwórz scenę menu głównego.
/// </summary>
[InitializeOnLoad]
public static class MainMenuSceneBuilder
{
    private const string ScenePath = "Assets/Scenes/MainMenu.unity";

    static MainMenuSceneBuilder()
    {
        EditorApplication.delayCall += () => Ensure(false);
    }

    [MenuItem("Toys Revolution/Utwórz scenę menu głównego")]
    private static void Manual() { Ensure(true); }

    private static void Ensure(bool force)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) return;

        if (force || !File.Exists(ScenePath))
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            var go = new GameObject("MainMenu", typeof(MainMenu));
            SceneManager.MoveGameObjectToScene(go, scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorSceneManager.CloseScene(scene, true);
            AssetDatabase.Refresh();
        }

        var list = EditorBuildSettings.scenes.ToList();
        int i = list.FindIndex(s => s.path == ScenePath);
        if (i == 0) return;
        if (i > 0) list.RemoveAt(i);
        list.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
        EditorBuildSettings.scenes = list.ToArray();
    }
}
#endif
