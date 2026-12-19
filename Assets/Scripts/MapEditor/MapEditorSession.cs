using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// EDYTOR MAP – to, co ma przetrwać przejścia między scenami: etap w edycji (z historią zmian), widok kamery,
/// wybrane narzędzie oraz to, czy trwa test etapu uruchomiony z edytora.
/// Edytor działa w scenie „Stage” (tej samej, w której gra wczytuje etapy z plików): Open() ładuje ją w trybie edytora.
/// </summary>
public static class MapEditorSession
{
    /// <summary>Nazwa pliku z kopią roboczą – zapisywana przed każdym testem (folder etapów gracza).</summary>
    public const string TestName = "_kopia-robocza";

    /// <summary>Tylko w Unity: menu „Toys Revolution → Edytor map” uruchamia grę od razu w edytorze.</summary>
    public const string EditorStartKey = "TR_StartMapEditor";

    public static string TestRef { get { return StageFiles.UserPrefix + TestName; } }

    private static bool editorRequested;
    private static bool testing;

    /// <summary>Trwa test etapu uruchomiony z edytora (gra pokazuje pasek powrotu do edytora, nie zapisuje wyniku ani gry).</summary>
    public static bool Testing { get { return testing && StageSession.CurrentRef == TestRef; } }

    /// <summary>Etap otwarty w edytorze; null = edytor zacznie od ostatnio otwartego pliku albo nowej mapy.</summary>
    public static MapModel Model;

    public static bool HasView;
    public static Vector3 ViewPosition;
    public static float ViewZoom;

    public static string Tool;
    public static string Category;
    public static string ElementKey;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        editorRequested = false;
        testing = false;
        Model = null;
        HasView = false;
        Tool = null;
        Category = null;
        ElementKey = null;
    }

    public static bool CanOpen { get { return StageSession.SceneAvailable; } }

    /// <summary>Otwiera edytor map (ładuje scenę „Stage” w trybie edytora).</summary>
    public static void Open()
    {
        editorRequested = true;
        testing = false;
        Time.timeScale = 1f;
        SceneManager.LoadScene(StageSession.SceneName);
    }

    /// <summary>Pyta StageLoader przy starcie sceny „Stage”: czy to ma być edytor.</summary>
    public static bool TakeEditorRequest()
    {
        bool r = editorRequested;
        editorRequested = false;
#if UNITY_EDITOR
        if (!r && UnityEditor.SessionState.GetBool(EditorStartKey, false))
        {
            UnityEditor.SessionState.SetBool(EditorStartKey, false);
            r = true;
        }
#endif
        return r;
    }

    /// <summary>Uruchamia test etapu zapisanego przed chwilą jako kopia robocza.</summary>
    public static void StartTest()
    {
        testing = true;
        StageSession.Start(TestRef);
    }

    /// <summary>Koniec testu bez powrotu do edytora (np. wyjście do menu).</summary>
    public static void EndTest() { testing = false; }

    /// <summary>
    /// Pyta StageLoader, gdy wczytuje etap: czy to test z edytora. Wczytanie innego etapu (np. z zapisu gry) kończy test.
    /// </summary>
    public static bool IsTestStage(string stageRef)
    {
        if (testing && stageRef == TestRef) return true;
        testing = false;
        return false;
    }

    /// <summary>Z testu z powrotem do edytora – etap, historia zmian i widok zostają takie, jak przed testem.</summary>
    public static void ReturnToEditor() { Open(); }

    /// <summary>Test zaczyna się w tym miejscu mapy, na które patrzył edytor.</summary>
    public static void ApplyTestCamera(StageBuilder.Built built)
    {
        if (built == null || !HasView) return;
        foreach (var cc in built.index.All<CameraController>())
        {
            var p = cc.transform.position;
            cc.transform.position = new Vector3(ViewPosition.x, ViewPosition.y, p.z);
            cc.startZoom = Mathf.Clamp(ViewZoom, cc.minZoom, cc.maxZoom);
        }
    }
}
