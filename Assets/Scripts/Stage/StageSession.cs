using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// KTÓRY ETAP JEST GRANY. Wszystkie etapy z plików działają w jednej scenie „Stage”; tu zapamiętujemy,
/// który plik ma się w niej wczytać (Start) i który jest wczytany teraz (CurrentRef – trafia do zapisu gry).
/// Kampania: StartCampaign uruchamia etap z pliku, a gdy pliku jeszcze nie ma – starą scenę etapu.
/// </summary>
public static class StageSession
{
    public const string SceneName = "Stage";

    /// <summary>Tylko w edytorze Unity: etap do wczytania, gdy scena „Stage” startuje wprost przyciskiem Play.</summary>
    public const string EditorPendingKey = "TR_PendingStageRef";

    private static string pendingRef;
    private static string currentRef;
    private static StageData current;
    private static int currentSceneHandle;
    private static bool hasCurrent;

    /// <summary>Komunikat dla gracza po nieudanym wczytaniu etapu (pokazuje go menu główne).</summary>
    public static string LastError;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        pendingRef = null;
        currentRef = null;
        current = null;
        hasCurrent = false;
        LastError = null;
    }

    private static bool CurrentValid
    {
        get { return hasCurrent && SceneManager.GetActiveScene().handle == currentSceneHandle; }
    }

    /// <summary>Adres etapu wczytanego w bieżącej scenie; null, gdy gramy w zwykłej scenie (bez pliku).</summary>
    public static string CurrentRef { get { return CurrentValid ? currentRef : null; } }

    /// <summary>Dane etapu wczytanego w bieżącej scenie albo null.</summary>
    public static StageData Current { get { return CurrentValid ? current : null; } }

    public static bool SceneAvailable { get { return Application.CanStreamedLevelBeLoaded(SceneName); } }

    public static bool CanStart(string stageRef) { return SceneAvailable && StageFiles.Exists(stageRef); }

    /// <summary>Wczytuje scenę „Stage” z podanym etapem.</summary>
    public static void Start(string stageRef)
    {
        pendingRef = stageRef;
        Time.timeScale = 1f;
        SceneManager.LoadScene(SceneName);
    }

    /// <summary>Etap, który wczyta scena „Stage” przy najbliższym załadowaniu (np. wczytanie zapisu gry).</summary>
    public static void SetPending(string stageRef) { pendingRef = stageRef; }

    public static string TakePending()
    {
        string r = pendingRef;
        pendingRef = null;
#if UNITY_EDITOR
        if (string.IsNullOrEmpty(r)) r = UnityEditor.SessionState.GetString(EditorPendingKey, "");
#endif
        return string.IsNullOrEmpty(r) ? null : r;
    }

    public static void SetCurrent(string stageRef, StageData data, Scene scene)
    {
        currentRef = stageRef;
        current = data;
        currentSceneHandle = scene.handle;
        hasCurrent = true;
#if UNITY_EDITOR
        UnityEditor.SessionState.SetString(EditorPendingKey, stageRef ?? "");
#endif
    }

    // ------------------------------------------------------------------
    //  Kampania
    // ------------------------------------------------------------------

    /// <summary>Czy etap kampanii da się uruchomić: jest jego plik albo (po staremu) jego scena.</summary>
    public static bool CanStartCampaign(int world, int stage)
    {
        if (CanStart(StageFiles.CampaignRef(world, stage))) return true;
        return Application.CanStreamedLevelBeLoaded(CampaignData.SceneFor(world, stage));
    }

    /// <summary>Uruchamia etap kampanii: z pliku, a gdy go nie ma – ze sceny.</summary>
    public static void StartCampaign(int world, int stage)
    {
        Time.timeScale = 1f;
        CampaignData.CurrentWorld = world;
        CampaignData.CurrentStage = stage;
        string r = StageFiles.CampaignRef(world, stage);
        if (CanStart(r)) Start(r);
        else SceneManager.LoadScene(CampaignData.SceneFor(world, stage));
    }

    /// <summary>Ten sam etap od początku (z pliku albo ze sceny – tak jak został uruchomiony).</summary>
    public static void Restart()
    {
        Time.timeScale = 1f;
        string r = CurrentRef;
        if (r != null && SceneAvailable) Start(r);
        else SceneManager.LoadScene(CampaignData.SceneFor(CampaignData.CurrentWorld, CampaignData.CurrentStage));
    }
}
