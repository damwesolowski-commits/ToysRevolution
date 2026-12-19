using UnityEditor;
using UnityEditor.SceneManagement;

/// <summary>
/// Unity: menu „Toys Revolution → Edytor map (uruchom)” – włącza grę od razu w edytorze map,
/// bez przechodzenia przez menu główne. Niezależnie od tego, która scena jest otwarta.
/// Przy okazji odświeża katalog zasobów etapów, żeby w palecie były też świeżo dodane prefaby i kafelki.
/// W samej grze edytor otwiera przycisk „Edytor map” w menu głównym.
/// </summary>
[InitializeOnLoad]
public static class MapEditorMenu
{
    private const string ResetStartSceneKey = "TR_ResetPlayModeStartScene_MapEditor";

    static MapEditorMenu()
    {
        EditorApplication.playModeStateChanged += state =>
        {
            if (state != PlayModeStateChange.EnteredEditMode) return;
            // po zatrzymaniu gry zwykły przycisk Play ma znów uruchamiać otwartą scenę, a nie edytor map
            SessionState.SetBool(MapEditorSession.EditorStartKey, false);
            if (SessionState.GetBool(ResetStartSceneKey, false))
            {
                SessionState.SetBool(ResetStartSceneKey, false);
                EditorSceneManager.playModeStartScene = null;
            }
        };
    }

    [MenuItem("Toys Revolution/Edytor map (uruchom)", priority = 50)]
    private static void OpenMapEditor()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorUtility.DisplayDialog("Edytor map", "Gra już działa. W grze edytor otwiera przycisk „Edytor map” w menu głównym.", "OK");
            return;
        }
        if (!StageSceneBuilder.SceneExists)
        {
            EditorUtility.DisplayDialog("Edytor map",
                "Nie ma jeszcze sceny „Stage”. Użyj: Toys Revolution → Etap z pliku → Utwórz scenę etapu z otwartej sceny.", "OK");
            return;
        }
        var sceneAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(StageSceneBuilder.ScenePath);
        if (sceneAsset == null) return;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        // paleta edytora pokazuje to, co jest w katalogu zasobów – przed startem dopisujemy nowe prefaby i kafelki
        // (najpierw kafelki dla nowych obrazków terenu automatycznego, żeby też trafiły do katalogu)
        TerrainTileBuilder.CreateMissing(false);
        StageCatalogBuilder.Refresh();

        SessionState.SetBool(MapEditorSession.EditorStartKey, true);
        SessionState.SetBool(ResetStartSceneKey, true);
        EditorSceneManager.playModeStartScene = sceneAsset;
        EditorApplication.EnterPlaymode();
    }
}
