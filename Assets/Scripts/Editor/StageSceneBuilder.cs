#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

/// <summary>
/// Co w scenie gry jest „etapem” (trafia do pliku etapu), a co stałym wyposażeniem sceny (zostaje w scenie „Stage”).
///  - obiekt etapu = każdy obiekt postawiony z prefabu (najbardziej zewnętrzny obiekt prefabu),
///  - „luźny” obiekt = obiekt mapy bez prefabu (np. przedmiot zrobiony ręcznie) albo sam obrazek na najwyższym
///    poziomie – nie da się go zapisać w pliku etapu, eksport o nim ostrzega,
///  - wszystko inne (kamera, tilemapy, rejestry, AstarPath…) to stałe wyposażenie sceny.
/// </summary>
public static class StageSceneRules
{
    public static bool IsLooseContent(GameObject go)
    {
        if (PrefabUtility.IsPartOfPrefabInstance(go)) return false;
        if (go.GetComponent<GridPickupBase>() != null || go.GetComponent<ButtonBase>() != null ||
            go.GetComponent<ColorBlock>() != null || go.GetComponent<YellowArrowBase>() != null ||
            go.GetComponent<TeleportBase>() != null || go.GetComponent<GridMover>() != null ||
            go.GetComponent<KillerCreature>() != null || go.GetComponent<RollingBall>() != null ||
            go.GetComponent<Hole>() != null || go.GetComponent<BridgeFalling>() != null ||
            go.GetComponent<BridgeCyclic>() != null || go.GetComponent<CyclicDeathTile>() != null ||
            go.GetComponent<DisarmField>() != null || go.GetComponent<GeneralTit>() != null)
            return true;

        // sam obrazek na najwyższym poziomie, bez żadnego skryptu
        return go.transform.parent == null && go.GetComponent<SpriteRenderer>() != null &&
               go.GetComponents<MonoBehaviour>().Length == 0;
    }

    /// <summary>Przechodzi scenę i rozdziela: obiekty etapu, luźne obiekty mapy i tilemapy stałej części sceny.</summary>
    public static void Collect(Scene scene, List<GameObject> stageObjects, List<GameObject> loose, List<Tilemap> tilemaps)
    {
        foreach (var r in scene.GetRootGameObjects())
            Walk(r.transform, stageObjects, loose, tilemaps);
    }

    private static void Walk(Transform t, List<GameObject> stageObjects, List<GameObject> loose, List<Tilemap> tilemaps)
    {
        var go = t.gameObject;
        if (PrefabUtility.IsPrefabAssetMissing(go)) { loose.Add(go); return; }   // obiekt po usuniętym prefabie
        if (PrefabUtility.IsOutermostPrefabInstanceRoot(go)) { stageObjects.Add(go); return; }
        if (IsLooseContent(go)) { loose.Add(go); return; }

        var tm = go.GetComponent<Tilemap>();
        if (tm != null) tilemaps.Add(tm);

        for (int i = 0; i < t.childCount; i++)
            Walk(t.GetChild(i), stageObjects, loose, tilemaps);
    }
}

/// <summary>
/// Tworzy scenę Assets/Scenes/Stage.unity – jedną scenę gry dla wszystkich etapów z plików.
/// Robi kopię otwartej sceny gry, usuwa z niej kafelki i wszystkie obiekty etapu (zostaje stałe wyposażenie:
/// kamera, puste tilemapy, TileLogicManager, AstarPath, rejestry…), dodaje obiekt „StageLoader” i dopisuje scenę
/// do Build Settings. Menu: Toys Revolution → Etap z pliku → Utwórz scenę etapu z otwartej sceny.
/// Gdy w scenie gry zmieni się stałe wyposażenie (np. dojdzie nowy rejestr), scenę „Stage” trzeba utworzyć od nowa.
/// </summary>
[InitializeOnLoad]
public static class StageSceneBuilder
{
    public const string ScenePath = "Assets/Scenes/Stage.unity";

    static StageSceneBuilder()
    {
        // scena „Stage” musi być na liście scen gry (inaczej „Zacznij od nowa” i wczytanie zapisu jej nie otworzą)
        EditorApplication.delayCall += () =>
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) return;
            if (SceneExists) AddToBuildSettings();
        };
    }

    public static bool SceneExists { get { return File.Exists(ScenePath); } }

    [MenuItem("Toys Revolution/Etap z pliku/Utwórz scenę etapu z otwartej sceny", priority = 121)]
    private static void BuildMenu()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorUtility.DisplayDialog("Scena etapu", "Najpierw zatrzymaj grę (Play).", "OK");
            return;
        }
        var active = SceneManager.GetActiveScene();
        if (!IsGameScene(active))
        {
            EditorUtility.DisplayDialog("Scena etapu",
                "Otwórz scenę gry, z której ma powstać scena etapu (np. SampleScene), i spróbuj ponownie.", "OK");
            return;
        }
        if (SceneExists && !EditorUtility.DisplayDialog("Scena etapu",
                "Scena „Stage” już istnieje. Utworzyć ją od nowa z otwartej sceny „" + active.name + "”?",
                "Utwórz od nowa", "Anuluj"))
            return;
        Build();
    }

    public static bool IsGameScene(Scene scene)
    {
        if (!scene.IsValid() || string.IsNullOrEmpty(scene.path) || scene.path == ScenePath) return false;
        foreach (var r in scene.GetRootGameObjects())
            if (r.GetComponentInChildren<TileLogicManager>(true) != null) return true;
        return false;
    }

    /// <summary>Tworzy scenę „Stage” z aktywnej sceny. Na koniec wraca do sceny, która była otwarta.</summary>
    public static bool Build()
    {
        var source = SceneManager.GetActiveScene();
        if (!IsGameScene(source)) return false;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return false;

        string sourcePath = source.path;
        string sourceName = source.name;

        // kopia sceny pod nową nazwą (otwarta scena zostaje, jaka była)
        if (!EditorSceneManager.SaveScene(source, ScenePath, true))
        {
            Debug.LogError("[Etap] Nie udało się zapisać kopii sceny jako " + ScenePath);
            return false;
        }
        AssetDatabase.ImportAsset(ScenePath);

        var stage = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        var stageObjects = new List<GameObject>();
        var loose = new List<GameObject>();
        var tilemaps = new List<Tilemap>();
        StageSceneRules.Collect(stage, stageObjects, loose, tilemaps);

        foreach (var tm in tilemaps)
        {
            tm.ClearAllTiles();
            tm.CompressBounds();
            EditorUtility.SetDirty(tm);
        }
        foreach (var go in stageObjects)
            if (go != null) Object.DestroyImmediate(go);
        foreach (var go in loose)
            if (go != null) Object.DestroyImmediate(go);

        foreach (var r in stage.GetRootGameObjects())
            foreach (var h in r.GetComponentsInChildren<HiddenItems>(true))
            {
                h.entries.Clear();
                EditorUtility.SetDirty(h);
            }

        var loader = new GameObject("StageLoader");
        SceneManager.MoveGameObjectToScene(loader, stage);
        loader.transform.position = Vector3.zero;
        loader.AddComponent<StageLoader>();
        loader.AddComponent<StageLoaderLate>();

        EditorSceneManager.MarkSceneDirty(stage);
        bool saved = EditorSceneManager.SaveScene(stage);
        AddToBuildSettings();

        EditorSceneManager.OpenScene(sourcePath, OpenSceneMode.Single);

        if (saved)
            Debug.Log("[Etap] Utworzono scenę „Stage” (" + ScenePath + ") ze sceny „" + sourceName + "”: usunięto " +
                      stageObjects.Count + " obiektów etapu, " + loose.Count + " luźnych obiektów i kafelki z " +
                      tilemaps.Count + " warstw. Scena jest w Build Settings.");
        else
            Debug.LogError("[Etap] Nie udało się zapisać sceny " + ScenePath);
        return saved;
    }

    private static void AddToBuildSettings()
    {
        const string settingsFile = "ProjectSettings/EditorBuildSettings.asset";
        var list = EditorBuildSettings.scenes.ToList();
        bool inMemory = list.Any(s => s.path == ScenePath);
        bool onDisk = false;
        try { onDisk = File.Exists(settingsFile) && File.ReadAllText(settingsFile).Contains(ScenePath); }
        catch (IOException) { }
        if (inMemory && onDisk) return;

        if (!inMemory) list.Add(new EditorBuildSettingsScene(ScenePath, true));
        EditorBuildSettings.scenes = list.ToArray();
        AssetDatabase.SaveAssets();   // zapis listy scen na dysk (ProjectSettings/EditorBuildSettings.asset)
    }
}
#endif
