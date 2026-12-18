using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Zapisy gry na dysku. Każdy zapis to trzy pliki w folderze „Saves” (Application.persistentDataPath):
///   nazwa.json – opis (nazwa, kraina, etap, data), nazwa.dat – stan planszy, nazwa.png – podgląd.
/// F5 = szybki zapis (jedna, nadpisywana pozycja), F9 = wczytanie szybkiego zapisu.
/// Stan planszy zapisuje i odtwarza GameHistory (ten sam mechanizm co „Cofnij”).
/// </summary>
public class SaveSystem : MonoBehaviour
{
    [Serializable]
    public class Meta
    {
        public string id;
        public string name;
        public bool quick;
        public int world;
        public int stage;
        public string scene;
        public string stageRef; // adres pliku etapu (StageSession), gdy etap był wczytany z pliku; puste = zwykła scena
        public long ticks;      // data zapisu (DateTime.Ticks, czas lokalny)

        public DateTime Date { get { return new DateTime(ticks); } }
        public string DateText { get { return Date.ToString("dd.MM.yyyy HH:mm"); } }
        public string StageText
        {
            get
            {
                if (world < 0 || world >= CampaignData.Worlds.Length) return scene;
                return CampaignData.StageTitle(world, stage);
            }
        }
    }

    public const string QuickId = "quick";
    public const string QuickName = "Szybki zapis";

    /// <summary>Trwa zapisywanie albo wczytywanie.</summary>
    public static bool Busy { get; private set; }

    private static SaveSystem host;
    private static byte[] pendingData;
    private static string pendingScene;

    public static string Folder { get { return Path.Combine(Application.persistentDataPath, "Saves"); } }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Init()
    {
        Busy = false;
        pendingData = null;
        EnsureHost();
    }

    private static void EnsureHost()
    {
        if (host != null) return;
        var go = new GameObject("SaveSystem");
        DontDestroyOnLoad(go);
        host = go.AddComponent<SaveSystem>();
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private static string PathFor(string id, string ext) { return Path.Combine(Folder, id + ext); }

    // ------------------------------------------------------------------
    //  Lista zapisów
    // ------------------------------------------------------------------

    /// <summary>Wszystkie zapisy, od najnowszego.</summary>
    public static List<Meta> List()
    {
        var list = new List<Meta>();
        try
        {
            if (!Directory.Exists(Folder)) return list;
            foreach (var file in Directory.GetFiles(Folder, "*.json"))
            {
                try
                {
                    var m = JsonUtility.FromJson<Meta>(File.ReadAllText(file));
                    if (m == null || string.IsNullOrEmpty(m.id)) continue;
                    if (!File.Exists(PathFor(m.id, ".dat"))) continue;
                    list.Add(m);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[Zapis] Pominięto uszkodzony opis zapisu " + file + ": " + ex.Message);
                }
            }
        }
        catch (Exception ex)
        {
            Debug.LogError("[Zapis] Nie udało się odczytać listy zapisów: " + ex);
        }
        list.Sort((a, b) => b.ticks.CompareTo(a.ticks));
        return list;
    }

    public static Meta FindQuick()
    {
        foreach (var m in List())
            if (m.id == QuickId) return m;
        return null;
    }

    public static Texture2D LoadPreview(Meta m)
    {
        try
        {
            string p = PathFor(m.id, ".png");
            if (!File.Exists(p)) return null;
            var tex = new Texture2D(2, 2, TextureFormat.RGB24, false);
            if (!tex.LoadImage(File.ReadAllBytes(p))) return null;
            return tex;
        }
        catch (Exception) { return null; }
    }

    public static void Delete(Meta m)
    {
        if (m == null || string.IsNullOrEmpty(m.id)) return;
        foreach (var ext in new[] { ".json", ".dat", ".png" })
        {
            try
            {
                string p = PathFor(m.id, ext);
                if (File.Exists(p)) File.Delete(p);
            }
            catch (Exception ex) { Debug.LogWarning("[Zapis] Nie udało się usunąć pliku zapisu: " + ex.Message); }
        }
    }

    // ------------------------------------------------------------------
    //  Zapis
    // ------------------------------------------------------------------

    /// <summary>
    /// Zapisuje bieżący stan etapu. overwriteId = id istniejącego zapisu do nadpisania (null = nowy zapis).
    /// done(udało się, komunikat dla gracza). Zrzut ekranu robiony jest na końcu klatki – okna menu trzeba
    /// schować przed wywołaniem.
    /// </summary>
    public static void Save(string name, string overwriteId, Action<bool, string> done)
    {
        EnsureHost();
        string reason;
        if (Busy) { if (done != null) done(false, "Trwa zapisywanie."); return; }
        if (!GameHistory.CanSave(out reason)) { if (done != null) done(false, reason); return; }
        host.StartCoroutine(host.SaveRoutine(name, overwriteId, done));
    }

    private IEnumerator SaveRoutine(string name, string overwriteId, Action<bool, string> done)
    {
        Busy = true;

        byte[] state = null;
        try { state = GameHistory.SaveState(); }
        catch (Exception ex) { Debug.LogError("[Zapis] Nie udało się zapisać stanu gry: " + ex); }

        if (state == null)
        {
            Busy = false;
            if (done != null) done(false, "Nie udało się zapisać gry (szczegóły w Console).");
            yield break;
        }

        yield return new WaitForEndOfFrame();

        byte[] png = null;
        try { png = CapturePreview(); }
        catch (Exception ex) { Debug.LogWarning("[Zapis] Nie udało się zrobić podglądu: " + ex.Message); }

        bool ok = false;
        try
        {
            Directory.CreateDirectory(Folder);
            string id = !string.IsNullOrEmpty(overwriteId) ? overwriteId : "save_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
            var meta = new Meta
            {
                id = id,
                name = string.IsNullOrEmpty(name) ? "Zapis" : name,
                quick = id == QuickId,
                world = CampaignData.CurrentWorld,
                stage = CampaignData.CurrentStage,
                scene = SceneManager.GetActiveScene().name,
                stageRef = StageSession.CurrentRef ?? "",
                ticks = DateTime.Now.Ticks
            };
            File.WriteAllBytes(PathFor(id, ".dat"), state);
            if (png != null) File.WriteAllBytes(PathFor(id, ".png"), png);
            File.WriteAllText(PathFor(id, ".json"), JsonUtility.ToJson(meta, true));
            ok = true;
        }
        catch (Exception ex)
        {
            Debug.LogError("[Zapis] Nie udało się zapisać plików: " + ex);
        }

        Busy = false;
        if (done != null) done(ok, ok ? "Gra zapisana." : "Nie udało się zapisać gry (szczegóły w Console).");
    }

    private static byte[] CapturePreview()
    {
        var shot = ScreenCapture.CaptureScreenshotAsTexture();
        if (shot == null) return null;
        int h = 270;
        int w = Mathf.Max(1, Mathf.RoundToInt(h * (float)shot.width / Mathf.Max(1, shot.height)));
        var rt = RenderTexture.GetTemporary(w, h, 0);
        var prev = RenderTexture.active;
        Graphics.Blit(shot, rt);
        RenderTexture.active = rt;
        var small = new Texture2D(w, h, TextureFormat.RGB24, false);
        small.ReadPixels(new Rect(0, 0, w, h), 0, 0);
        small.Apply();
        RenderTexture.active = prev;
        RenderTexture.ReleaseTemporary(rt);
        byte[] png = small.EncodeToPNG();
        Destroy(shot);
        Destroy(small);
        return png;
    }

    // ------------------------------------------------------------------
    //  Wczytanie
    // ------------------------------------------------------------------

    /// <summary>Wczytuje zapis: ładuje scenę etapu i nakłada na nią zapisany stan. False = nie da się (error dla gracza).</summary>
    public static bool Load(Meta m, out string error)
    {
        error = null;
        EnsureHost();
        if (Busy) { error = "Poczekaj chwilę."; return false; }
        if (m == null) { error = "Brak zapisu."; return false; }
        if (string.IsNullOrEmpty(m.scene) || !Application.CanStreamedLevelBeLoaded(m.scene))
        {
            error = "Etap z tego zapisu nie jest dostępny w tej wersji gry.";
            return false;
        }
        if (!string.IsNullOrEmpty(m.stageRef) && !StageFiles.Exists(m.stageRef))
        {
            error = "Plik etapu z tego zapisu nie jest już dostępny.";
            return false;
        }
        byte[] data;
        try { data = File.ReadAllBytes(PathFor(m.id, ".dat")); }
        catch (Exception ex)
        {
            Debug.LogError("[Zapis] Nie udało się odczytać pliku zapisu: " + ex);
            error = "Nie udało się odczytać pliku zapisu.";
            return false;
        }

        Busy = true;
        pendingData = data;
        pendingScene = m.scene;
        if (m.world >= 0 && m.world < CampaignData.Worlds.Length)
        {
            CampaignData.CurrentWorld = m.world;
            CampaignData.CurrentStage = m.stage;
        }
        Time.timeScale = 1f;
        if (!string.IsNullOrEmpty(m.stageRef)) StageSession.SetPending(m.stageRef);   // scena „Stage” wczyta ten plik etapu
        SceneManager.LoadScene(m.scene);
        return true;
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (pendingData == null) return;
        var data = pendingData;
        pendingData = null;
        if (host == null || scene.name != pendingScene)
        {
            Busy = false;
            return;
        }
        Time.timeScale = 0f;   // plansza stoi, dopóki stan z zapisu nie zostanie nałożony
        host.StartCoroutine(host.ApplyRoutine(data));
    }

    private IEnumerator ApplyRoutine(byte[] data)
    {
        // dwie klatki: wszystkie obiekty sceny mają za sobą Start()
        yield return null;
        yield return null;

        bool ok = false;
        yield return GameHistory.LoadState(data, r => ok = r);

        Busy = false;
        if (ok) GameHud.Toast("Gra wczytana");
        else
        {
            Time.timeScale = 1f;
            GameHud.Toast("Nie udało się wczytać zapisu – etap zaczyna się od początku");
        }
    }

    // ------------------------------------------------------------------
    //  Szybki zapis / wczytanie
    // ------------------------------------------------------------------

    private void Update()
    {
        if (Busy || TileLogicManager.Instance == null) return;
        if (StageFlow.Active || SaveLoadPanel.IsOpen) return;

        if (Input.GetKeyDown(KeyCode.F5))
        {
            Save(QuickName, QuickId, (ok, msg) => GameHud.Toast(ok ? "Szybki zapis wykonany (F9 wczytuje)" : msg));
        }
        else if (Input.GetKeyDown(KeyCode.F9))
        {
            var m = FindQuick();
            if (m == null) { GameHud.Toast("Brak szybkiego zapisu (F5 zapisuje)"); return; }
            string error;
            if (!Load(m, out error)) GameHud.Toast(error);
        }
    }
}
