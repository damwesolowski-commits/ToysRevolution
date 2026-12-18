#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

/// <summary>
/// EKSPORT SCENY DO PLIKU ETAPU. Menu „Toys Revolution → Etap z pliku”:
///  1. „Eksportuj otwartą scenę do pliku etapu” – zapisuje kafelki, obiekty z prefabów (z ustawieniami, trasami,
///     polami pilnowania), ukryte przedmioty i początek kamery do pliku StageExports/NazwaSceny.json
///     (folder obok Assets, poza grą). Scena nie jest zmieniana.
///  2. „Graj w wyeksportowany etap” – uruchamia grę w scenie „Stage” z tym plikiem (otwarta scena zostaje otwarta).
///  3. „Wstaw wyeksportowany etap do kampanii” – kopiuje plik na miejsce etapu w kampanii
///     (Assets/StreamingAssets/Stages/Campaign); od tej chwili menu kampanii uruchamia ten etap z pliku.
/// </summary>
[InitializeOnLoad]
public static class StageExporter
{
    public const string ExportFolderName = "StageExports";

    private const string LastExportKey = "TR_LastStageExport";
    private const string ResetStartSceneKey = "TR_ResetPlayModeStartScene";

    static StageExporter()
    {
        EditorApplication.playModeStateChanged += state =>
        {
            // po „Graj w wyeksportowany etap” zwykły przycisk Play ma znów uruchamiać otwartą scenę
            if (state == PlayModeStateChange.EnteredEditMode && SessionState.GetBool(ResetStartSceneKey, false))
            {
                SessionState.SetBool(ResetStartSceneKey, false);
                EditorSceneManager.playModeStartScene = null;
            }
        };
    }

    public static string ExportFolder { get { return Path.Combine(StageFiles.ProjectFolder, ExportFolderName); } }

    private static string LastExportPath
    {
        get
        {
            string p = SessionState.GetString(LastExportKey, "");
            if (string.IsNullOrEmpty(p)) p = EditorPrefs.GetString(LastExportKey + "_" + Application.dataPath.GetHashCode(), "");
            if (string.IsNullOrEmpty(p))
            {
                // domyślnie: plik o nazwie otwartej sceny
                string guess = Path.Combine(ExportFolder, SceneManager.GetActiveScene().name + StageFiles.Extension);
                if (File.Exists(guess)) p = guess;
            }
            return string.IsNullOrEmpty(p) || !File.Exists(p) ? null : p;
        }
        set
        {
            SessionState.SetString(LastExportKey, value ?? "");
            EditorPrefs.SetString(LastExportKey + "_" + Application.dataPath.GetHashCode(), value ?? "");
        }
    }

    // ------------------------------------------------------------------
    //  Menu
    // ------------------------------------------------------------------

    [MenuItem("Toys Revolution/Etap z pliku/Eksportuj otwartą scenę do pliku etapu", priority = 100)]
    private static void ExportMenu()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorUtility.DisplayDialog("Eksport etapu", "Najpierw zatrzymaj grę (Play).", "OK");
            return;
        }
        var scene = SceneManager.GetActiveScene();
        if (!StageSceneBuilder.IsGameScene(scene))
        {
            EditorUtility.DisplayDialog("Eksport etapu", "Otwórz scenę gry z etapem (np. SampleScene) i spróbuj ponownie.", "OK");
            return;
        }

        var catalog = StageCatalogBuilder.Refresh();
        var warnings = new List<string>();
        StageData data;
        try
        {
            data = Collect(scene, catalog, warnings);
        }
        finally
        {
            StageCatalogBuilder.Save(catalog);
        }

        string path = Path.Combine(ExportFolder, scene.name + StageFiles.Extension);
        string error;
        if (!StageFiles.SaveToPath(path, data, out error))
        {
            Debug.LogError("[Etap] " + error);
            EditorUtility.DisplayDialog("Eksport etapu", error, "OK");
            return;
        }
        LastExportPath = path;

        var sb = new StringBuilder();
        sb.Append("[Etap] Wyeksportowano scenę „").Append(scene.name).Append("” do pliku ").Append(path).Append('\n');
        sb.Append("Nazwa etapu: ").Append(data.name).Append(". Kafelków: ").Append(data.TileCount)
          .Append(" (warstw: ").Append(data.layers.Count).Append("), obiektów: ").Append(data.objects.Count)
          .Append(", ukrytych przedmiotów: ").Append(data.hidden.Count).Append(". Mapa: ")
          .Append(data.size.x).Append("×").Append(data.size.y).Append(" pól.");
        Debug.Log(sb.ToString());

        if (warnings.Count > 0)
        {
            var w = new StringBuilder();
            w.Append("[Etap] Uwagi do eksportu (").Append(warnings.Count).Append(") – tych rzeczy nie ma w pliku etapu albo wymagają sprawdzenia:");
            int shown = Mathf.Min(warnings.Count, 60);
            for (int i = 0; i < shown; i++) w.Append("\n - ").Append(warnings[i]);
            if (warnings.Count > shown) w.Append("\n - …i ").Append(warnings.Count - shown).Append(" kolejnych.");
            Debug.LogWarning(w.ToString());
        }

        if (!StageSceneBuilder.SceneExists &&
            EditorUtility.DisplayDialog("Eksport etapu",
                "Etap zapisany. Nie ma jeszcze sceny „Stage”, w której gra wczytuje etapy z plików.\n\nUtworzyć ją teraz z tej sceny?",
                "Utwórz scenę „Stage”", "Później"))
        {
            StageSceneBuilder.Build();
        }
    }

    [MenuItem("Toys Revolution/Etap z pliku/Graj w wyeksportowany etap", priority = 101)]
    private static void PlayMenu()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;

        string path = LastExportPath;
        if (path == null)
        {
            EditorUtility.DisplayDialog("Etap z pliku", "Najpierw wyeksportuj scenę: Toys Revolution → Etap z pliku → Eksportuj otwartą scenę do pliku etapu.", "OK");
            return;
        }
        if (!StageSceneBuilder.SceneExists)
        {
            EditorUtility.DisplayDialog("Etap z pliku", "Nie ma jeszcze sceny „Stage”. Użyj: Toys Revolution → Etap z pliku → Utwórz scenę etapu z otwartej sceny.", "OK");
            return;
        }
        var sceneAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(StageSceneBuilder.ScenePath);
        if (sceneAsset == null) return;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        SessionState.SetString(StageSession.EditorPendingKey, StageFiles.FilePrefix + path);
        SessionState.SetBool(ResetStartSceneKey, true);
        EditorSceneManager.playModeStartScene = sceneAsset;
        EditorApplication.EnterPlaymode();
    }

    [MenuItem("Toys Revolution/Etap z pliku/Wstaw wyeksportowany etap do kampanii", priority = 102)]
    private static void InstallMenu()
    {
        string path = LastExportPath;
        if (path == null)
        {
            EditorUtility.DisplayDialog("Etap z pliku", "Najpierw wyeksportuj scenę do pliku etapu.", "OK");
            return;
        }
        string error;
        var data = StageFiles.Load(StageFiles.FilePrefix + path, out error);
        if (data == null)
        {
            EditorUtility.DisplayDialog("Etap z pliku", error, "OK");
            return;
        }
        if (data.world < 0 || data.world >= CampaignData.Worlds.Length || data.stage == 0)
        {
            EditorUtility.DisplayDialog("Etap z pliku",
                "Ten etap nie ma miejsca w kampanii (scena, z której powstał, nie jest etapem z listy kampanii).", "OK");
            return;
        }

        string title = CampaignData.StageTitle(data.world, data.stage);
        string dest = StageFiles.CampaignPath(data.world, data.stage);
        string question = File.Exists(dest)
            ? "„" + title + "” jest już uruchamiany z pliku. Zastąpić ten plik nowym eksportem?"
            : "Od tej chwili menu kampanii będzie uruchamiać „" + title + "” z pliku etapu zamiast ze sceny.\n\nŻeby wrócić do sceny, wystarczy usunąć plik:\n" + dest;
        if (!EditorUtility.DisplayDialog("Etap z pliku", question, "Wstaw", "Anuluj")) return;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            File.Copy(path, dest, true);
            AssetDatabase.Refresh();
            Debug.Log("[Etap] „" + title + "” jest teraz uruchamiany z pliku " + dest);
        }
        catch (System.Exception ex)
        {
            Debug.LogError("[Etap] Nie udało się skopiować pliku etapu: " + ex.Message);
        }
    }

    // ------------------------------------------------------------------
    //  Zbieranie danych ze sceny
    // ------------------------------------------------------------------

    public static StageData Collect(Scene scene, StageCatalog catalog, List<string> warnings)
    {
        var data = new StageData();

        // nazwa i miejsce w kampanii (jeśli scena jest etapem z listy kampanii)
        int world, stage;
        if (FindCampaignSlot(scene.name, out world, out stage))
        {
            data.world = world;
            data.stage = stage;
            data.name = CampaignData.StageTitle(world, stage);
        }
        else data.name = scene.name;

        var stageObjects = new List<GameObject>();
        var loose = new List<GameObject>();
        var tilemaps = new List<Tilemap>();
        StageSceneRules.Collect(scene, stageObjects, loose, tilemaps);

        foreach (var go in loose)
        {
            if (PrefabUtility.IsPrefabAssetMissing(go))
                warnings.Add("Obiekt „" + go.name + "”: jego prefab został usunięty z projektu – obiekt pominięty (postaw go od nowa z istniejącego prefabu).");
            else if (go.GetComponents<MonoBehaviour>().Length == 0)
                warnings.Add("Obiekt „" + go.name + "” to sam obrazek bez prefabu – pominięty.");
            else
                warnings.Add("Obiekt „" + go.name + "” nie pochodzi z prefabu – pominięty (zamień go na obiekt z prefabu).");
        }

        // ---------- kafelki ----------
        bool any = false;
        int minX = 0, minY = 0, maxX = 0, maxY = 0;
        foreach (var tm in tilemaps)
        {
            var layer = new StageLayer { path = StagePath.InScene(tm.transform) };
            int otherZ = 0;
            foreach (var p in tm.cellBounds.allPositionsWithin)
            {
                var tile = tm.GetTile(p);
                if (tile == null) continue;
                if (p.z != 0) { otherZ++; continue; }
                string key = StageCatalogBuilder.EnsureKey(catalog, tile);
                if (key == null)
                {
                    warnings.Add("Warstwa „" + layer.path + "”: kafelek „" + tile.name + "” nie jest zasobem projektu – pominięty.");
                    continue;
                }
                layer.tiles[new Vector2Int(p.x, p.y)] = key;

                if (!any) { minX = maxX = p.x; minY = maxY = p.y; any = true; }
                else
                {
                    if (p.x < minX) minX = p.x;
                    if (p.x > maxX) maxX = p.x;
                    if (p.y < minY) minY = p.y;
                    if (p.y > maxY) maxY = p.y;
                }
            }
            if (otherZ > 0) warnings.Add("Warstwa „" + layer.path + "”: " + otherZ + " kafelków leży poza poziomem Z = 0 – pominięte.");
            data.layers.Add(layer);
        }
        data.layers.Sort((a, b) => string.CompareOrdinal(a.path, b.path));
        if (any)
        {
            data.origin = new Vector2Int(minX, minY);
            data.size = new Vector2Int(maxX - minX + 1, maxY - minY + 1);
        }

        // ---------- obiekty ----------
        var roots = new Dictionary<Transform, int>();
        var prefabs = new Dictionary<GameObject, GameObject>();
        int nextId = 1;
        foreach (var go in stageObjects)
        {
            string prefabPath = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(go);
            var prefab = string.IsNullOrEmpty(prefabPath) ? null : AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null)
            {
                warnings.Add("Obiekt „" + go.name + "”: nie znaleziono jego prefabu – pominięty.");
                continue;
            }
            prefabs[go] = prefab;
            roots[go.transform] = nextId++;
        }

        var ctx = new StageCodec.Context
        {
            catalog = catalog,
            assetKey = a => StageCatalogBuilder.EnsureKey(catalog, a),
            objectRoots = roots,
            isAddedChild = t => PrefabUtility.IsAddedGameObjectOverride(t.gameObject),
            warnings = warnings
        };

        foreach (var go in stageObjects)
        {
            GameObject prefab;
            if (!prefabs.TryGetValue(go, out prefab)) continue;

            var so = new StageObject
            {
                id = roots[go.transform],
                prefab = StageCatalogBuilder.EnsureKey(catalog, prefab),
                name = go.name,
                position = go.transform.position
            };

            var parent = go.transform.parent;
            if (parent != null)
            {
                bool insideOther = false;
                for (var p = parent; p != null; p = p.parent)
                    if (roots.ContainsKey(p)) { insideOther = true; break; }
                if (insideOther)
                    warnings.Add("Obiekt „" + go.name + "” jest podpięty pod inny obiekt etapu – w pliku trafia na najwyższy poziom.");
                else
                    so.parent = StagePath.InScene(parent);
            }

            ctx.label = "Obiekt „" + go.name + "”";
            try
            {
                StageCodec.Capture(go, prefab, ctx, so.props, so.children);
            }
            catch (System.Exception ex)
            {
                warnings.Add(ctx.label + ": błąd przy odczycie ustawień (" + ex.GetType().Name + ": " + ex.Message + ") – zapisany bez ustawień.");
                so.props.Clear();
                so.children.Clear();
            }
            AuditOverrides(go, prefab, warnings);
            data.objects.Add(so);
        }
        data.nextId = nextId;

        // ---------- ukryte przedmioty ----------
        foreach (var r in scene.GetRootGameObjects())
        {
            foreach (var h in r.GetComponentsInChildren<HiddenItems>(true))
            {
                foreach (var e in h.entries)
                {
                    if (e == null || e.prefab == null) continue;
                    string key = StageCatalogBuilder.EnsureKey(catalog, e.prefab);
                    if (key == null) { warnings.Add("Ukryty przedmiot „" + e.prefab.name + "” nie jest prefabem z projektu – pominięty."); continue; }
                    data.hidden.Add(new StageHidden { cell = e.cell, prefab = key });
                }
            }
        }

        // ---------- kamera ----------
        foreach (var r in scene.GetRootGameObjects())
        {
            var cam = r.GetComponentInChildren<CameraController>(true);
            if (cam == null) continue;
            data.hasCamera = true;
            data.cameraPosition = cam.transform.position;
            data.cameraZoom = cam.startZoom;
            break;
        }

        return data;
    }

    // ------------------------------------------------------------------
    //  Kontrola: czego plik etapu nie przenosi
    // ------------------------------------------------------------------

    private static readonly HashSet<string> CarriedGameObject = new HashSet<string>
        { "m_IsActive", "m_Layer", "m_TagString", "m_StaticEditorFlags", "m_Icon", "m_NavMeshLayer" };
    private static readonly HashSet<string> CarriedTransform = new HashSet<string>
        { "m_LocalPosition", "m_LocalRotation", "m_LocalScale", "m_LocalEulerAnglesHint", "m_RootOrder", "m_ConstrainProportionsScale" };
    private static readonly HashSet<string> CarriedSprite = new HashSet<string>
        { "m_Sprite", "m_Color", "m_FlipX", "m_FlipY", "m_SortingLayerID", "m_SortingLayer", "m_SortingOrder", "m_Materials", "m_Size", "m_WasSpriteAssigned" };
    private static readonly HashSet<string> CarriedAudio = new HashSet<string>
        { "m_audioClip", "m_Resource", "m_Volume", "m_Pitch", "Loop", "m_PlayOnAwake", "Mute", "MinDistance", "MaxDistance", "panLevelCustomCurve" };
    private static readonly HashSet<string> ScriptBookkeeping = new HashSet<string>
        { "m_Script", "m_Name", "m_EditorHideFlags", "m_EditorClassIdentifier" };

    /// <summary>
    /// Unity pamięta każdą zmianę obiektu względem prefabu. Tu przechodzimy tę listę i ostrzegamy o zmianach,
    /// których plik etapu nie zapisuje (np. zmieniony rozmiar kolidera) – żeby nic nie ginęło po cichu.
    /// Wpisy po polach, których skrypt już nie ma, są pomijane (Unity też je pomija).
    /// </summary>
    private static void AuditOverrides(GameObject instance, GameObject prefab, List<string> warnings)
    {
        try
        {
            var mods = PrefabUtility.GetPropertyModifications(instance);
            if (mods == null) return;
            var seen = new HashSet<string>();
            foreach (var m in mods)
            {
                if (m == null || m.target == null || string.IsNullOrEmpty(m.propertyPath)) continue;
                string root = m.propertyPath;
                int dot = root.IndexOf('.');
                if (dot > 0) root = root.Substring(0, dot);

                if (IsCarried(m.target, root, prefab)) continue;

                // nieaktualny wpis: w prefabie nie ma już takiej właściwości
                bool exists;
                using (var so = new SerializedObject(m.target)) exists = so.FindProperty(root) != null;
                if (!exists) continue;

                string what = m.target.GetType().Name + "." + root;
                if (seen.Add(what))
                    warnings.Add("Obiekt „" + instance.name + "”: zmiana względem prefabu (" + what + ") nie jest zapisywana w pliku etapu.");
            }
        }
        catch (System.Exception ex)
        {
            warnings.Add("Obiekt „" + instance.name + "”: nie udało się sprawdzić listy zmian względem prefabu (" + ex.GetType().Name + ").");
        }
    }

    private static bool IsCarried(Object target, string root, GameObject prefab)
    {
        var go = target as GameObject;
        if (go != null)
        {
            if (root == "m_Name") return go == prefab;   // nazwa obiektu głównego jest zapisywana; zmiana nazwy podobiektu – nie
            return CarriedGameObject.Contains(root);
        }
        if (target is Transform) return CarriedTransform.Contains(root);
        if (root == "m_Enabled") return target is Behaviour || target is Renderer;

        var mb = target as MonoBehaviour;
        if (mb != null)
        {
            if (ScriptBookkeeping.Contains(root)) return true;
            return StageCodec.IsUserType(mb.GetType()) && StageCodec.FindField(mb.GetType(), root) != null;
        }
        if (target is SpriteRenderer) return CarriedSprite.Contains(root);
        if (target is AudioSource) return CarriedAudio.Contains(root);
        if (target is Collider2D) return root == "m_SpriteTilingProperty";   // zapis pomocniczy Unity, bez wpływu na grę
        return false;
    }

    /// <summary>Czy scena o tej nazwie jest etapem z listy kampanii (CampaignData.SceneFor).</summary>
    private static bool FindCampaignSlot(string sceneName, out int world, out int stage)
    {
        for (int w = 0; w < CampaignData.Worlds.Length; w++)
        {
            var cw = CampaignData.Worlds[w];
            for (int s = 1; s <= cw.stages; s++)
                if (CampaignData.SceneFor(w, s) == sceneName) { world = w; stage = s; return true; }
            if (cw.hasSecretStage && CampaignData.SceneFor(w, CampaignData.SecretStage) == sceneName)
            { world = w; stage = CampaignData.SecretStage; return true; }
            if (cw.hasSuperSecretStage && CampaignData.SceneFor(w, CampaignData.SuperSecretStage) == sceneName)
            { world = w; stage = CampaignData.SuperSecretStage; return true; }
        }
        world = -1;
        stage = 0;
        return false;
    }
}
#endif
