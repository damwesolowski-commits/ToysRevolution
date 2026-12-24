using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Przepływ pojedynczego etapu: wykrywa zwycięstwo (wszystkie kawałki mapy dostarczone) i porażkę
/// (nie został żaden żołnierz), pokazuje ekran końcowy i zapisuje wynik w kampanii.
/// Tworzy się sam w każdej scenie gry (jak panel gry) i żyje razem ze sceną.
/// Zwycięstwo: Następny etap / Zagraj ponownie / Menu. Porażka: Cofnij ruch / Zacznij od nowa / Menu.
/// </summary>
public class StageFlow : MonoBehaviour
{
    /// <summary>Ekran końcowy jest widoczny – sterowanie mapą i panelem jest wstrzymane.</summary>
    public static bool Active { get; private set; }

    private enum State { Playing, Won, Lost, Paused }

    private class Btn
    {
        public RectTransform rt;
        public Image bg;
        public Color normal, hover;
        public Action click;
    }

    private const float LossDelay = 1.5f;     // czas na animację śmierci ostatniego żołnierza
    private const float VictoryWaitLimit = 9f; // obejmuje obrót i celebrację
    private const float WinDelay = 1.2f;      // czas na zobaczenie komunikatu „Etap ukończony!”

    private State state = State.Playing;
    private bool hadSoldiers;
    private float lossSince = -1f;
    private float winAt = -1f;
    private float victoryWaitUntil = -1f;
    private float nextCheck;
    private Canvas canvas;
    private GameObject panel;
    private readonly List<Btn> buttons = new List<Btn>();

    private static StageFlow instance;

    // Trwały obiekt (jak GameHud): przy każdym załadowaniu sceny zaczyna etap od nowa.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        if (instance == null) instance = FindFirstObjectByType<StageFlow>();
        OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);   // scena uruchomiona wprost (Play w edytorze)
    }

#if UNITY_EDITOR
    [UnityEditor.InitializeOnLoadMethod]
    private static void RestoreAfterScriptReload()
    {
        UnityEditor.EditorApplication.delayCall += () =>
        {
            // Scene callbacks are cleared by a domain reload while Play continues.
            if (Application.isPlaying) Init();
        };
    }
#endif

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        bool gameScene = FindFirstObjectByType<TileLogicManager>() != null;
        if (instance == null && gameScene)
        {
            var go = new GameObject("StageFlow");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<StageFlow>();
        }
        if (instance != null) instance.ResetForScene(gameScene);
    }

    private bool inGame;

    private void ResetForScene(bool gameScene)
    {
        Close();
        state = State.Playing;
        hadSoldiers = false;
        lossSince = -1f;
        winAt = -1f;
        victoryWaitUntil = -1f;
        nextCheck = 0f;
        lastLoggedCount = -1;
        busyPrev = false;
        inGame = gameScene;
        Active = false;
    }

    private void OnDestroy()
    {
        Active = false;
        if (instance == this) instance = null;
    }

    private void Update()
    {
        if (!inGame) return;

        if (state != State.Playing)
        {
            // okno zapisu / wczytywania jest na wierzchu; klatkę po jego zamknięciu jeszcze nie reagujemy
            if (SaveLoadPanel.IsOpen) { panelFrame = Time.frameCount; return; }
            if (Time.frameCount <= panelFrame + 1) return;
            if (state == State.Paused && Input.GetKeyDown(KeyCode.Escape) && Time.frameCount != pauseFrame) { Resume(); return; }
            UpdateButtons();
            return;
        }

        if (SaveSystem.Busy) { lossSince = -1f; return; }   // trwa zapis albo wczytywanie

        // Esc = pauza (o ile Esc nie anuluje właśnie przedmiotu albo celowania)
        bool busy = GameHud.BlocksWorldInput || RangedShooter.TargetingShooter != null || TntCarrier.TargetingCarrier != null;
        if (Input.GetKeyDown(KeyCode.Escape) && !busy && !busyPrev)
        {
            ShowPause(null);
            return;
        }
        busyPrev = busy;

        // w trakcie cofania obiekty na chwilę znikają – nie oceniamy stanu
        if (GameHistory.IsRestoring) { lossSince = -1f; return; }

        var goals = StageGoals.Exists ? StageGoals.Instance : null;
        if (goals != null && goals.StageCompleted)
        {
            if (winAt < 0f)
            {
                winAt = Time.unscaledTime + WinDelay;
                victoryWaitUntil = Time.unscaledTime + VictoryWaitLimit;
                UnitVoice.Victory();
            }
            // A queued or interrupted visual must not prevent stage completion indefinitely.
            if (Time.unscaledTime < victoryWaitUntil)
            {
                foreach (var carrier in QuestCarrier.All)
                {
                    if (carrier != null && carrier.TryGetComponent<GridMoverAnimatorDriver>(out var visuals) &&
                        visuals.IsPlayingMapVictory)
                        return;
                }
            }
            if (Time.unscaledTime >= winAt) ShowWin(goals);
            return;
        }

        winAt = -1f;
        victoryWaitUntil = -1f;

        if (Time.unscaledTime < nextCheck) return;
        nextCheck = Time.unscaledTime + 0.2f;

        if (CountSoldiers() > 0)
        {
            hadSoldiers = true;
            lossSince = -1f;
        }
        else if (hadSoldiers)
        {
            if (lossSince < 0f) lossSince = Time.unscaledTime;
            else if (Time.unscaledTime - lossSince >= LossDelay) ShowLoss();
        }
    }

    private int lastLoggedCount = -1;
    private int panelFrame = -10;
    private int pauseFrame = -10;
    private bool busyPrev;

    /// <summary>Chowa / pokazuje ekran pauzy (na czas zrzutu ekranu do podglądu zapisu).</summary>
    public static void SetOverlayVisible(bool visible)
    {
        if (instance != null && instance.canvas != null) instance.canvas.enabled = visible;
    }

    // ---------------- pauza ----------------

    private void ShowPause(string note)
    {
        Close();
        state = State.Paused;
        pauseFrame = Time.frameCount;
        int w = CampaignData.CurrentWorld, s = CampaignData.CurrentStage;

        var lines = new List<string>();
        if (!string.IsNullOrEmpty(note)) lines.Add(note);

        var actions = new List<KeyValuePair<string, Action>>();
        if (MapEditorSession.Testing)
        {
            // test z edytora map: bez zapisu gry, za to z powrotem do edytora
            actions.Add(new KeyValuePair<string, Action>("Wznów test", Resume));
            actions.Add(new KeyValuePair<string, Action>("Zacznij od nowa", () => Load(w, s)));
            actions.Add(new KeyValuePair<string, Action>("Wróć do edytora", MapEditorSession.ReturnToEditor));
            BuildScreen("Pauza", HudUi.Ink, TestTitle(), lines, actions);
            return;
        }
        actions.Add(new KeyValuePair<string, Action>("Wznów grę", Resume));
        actions.Add(new KeyValuePair<string, Action>("Zapisz grę", OpenSave));
        actions.Add(new KeyValuePair<string, Action>("Wczytaj grę", () => SaveLoadPanel.Open(SaveLoadPanel.Mode.Load)));
        actions.Add(new KeyValuePair<string, Action>("Zacznij od nowa", () => Load(w, s)));
        actions.Add(new KeyValuePair<string, Action>("Menu główne", GoToMenu));

        BuildScreen("Pauza", HudUi.Ink, CampaignData.StageTitle(w, s), lines, actions);
    }

    /// <summary>Podtytuł ekranów w teście etapu z edytora map.</summary>
    private static string TestTitle()
    {
        var d = StageSession.Current;
        string name = d != null && !string.IsNullOrEmpty(d.name) ? d.name : "Etap";
        return name + " – test z edytora";
    }

    private void OpenSave()
    {
        string reason;
        if (!GameHistory.CanSave(out reason)) { ShowPause(reason); return; }
        SaveLoadPanel.Open(SaveLoadPanel.Mode.Save);
    }

    private void Resume()
    {
        Close();
        state = State.Playing;
        busyPrev = true;
        Time.timeScale = GameHistory.IsPaused ? 0f : 1f;   // po „Cofnij” / wczytaniu gra nadal czeka na rozkaz
    }

    private int CountSoldiers()
    {
        int n = 0;
        var names = new List<string>();
        foreach (var p in GameObject.FindGameObjectsWithTag("Player"))
        {
            if (p == null || !p.activeInHierarchy || p.GetComponent<UnitInventory>() == null) continue;
            var dh = p.GetComponent<UnitDeathHandler>();
            if (dh != null && dh.IsDead) continue;
            var hp = p.GetComponent<Health>();
            if (hp == null || hp.CurrentHP > 0) { n++; names.Add(p.name); }
        }
        lastLoggedCount = n;
        return n;
    }

    // ---------------- zwycięstwo ----------------

    private void ShowWin(StageGoals g)
    {
        state = State.Won;
        int w = CampaignData.CurrentWorld, s = CampaignData.CurrentStage;
        bool test = MapEditorSession.Testing;   // test z edytora map nie zapisuje wyniku w kampanii
        // etap spoza kampanii (plik z „Moich etapów”, eksport sceny) też nie – inaczej wynik trafiłby do ostatnio granego etapu kampanii
        string stageRef = StageSession.CurrentRef;
        bool campaign = stageRef == null || stageRef.StartsWith(StageFiles.CampaignPrefix, StringComparison.Ordinal);
        bool unlockedSecret = !test && campaign && CampaignData.RecordStageResult(w, s, g.StarsFound, g.SecretCodeDelivered);

        var lines = new List<string>();
        lines.Add("Kawałki mapy: " + g.MapPiecesDelivered + " / " + g.MapPiecesTotal);
        if (g.StarsTotal > 0) lines.Add("Gwiazdki: " + g.StarsFound + " / " + g.StarsTotal);
        if (g.SecretCodeExists) lines.Add(g.SecretCodeDelivered ? "Tajemny kod: dostarczony" : "Tajemny kod: nie znaleziono");
        if (unlockedSecret) lines.Add("Odblokowano tajny etap tej krainy!");

        var actions = new List<KeyValuePair<string, Action>>();
        if (test)
        {
            actions.Add(new KeyValuePair<string, Action>("Wróć do edytora", MapEditorSession.ReturnToEditor));
            actions.Add(new KeyValuePair<string, Action>("Zagraj ponownie", () => Load(w, s)));
            BuildScreen("Etap ukończony!", HudUi.Green, TestTitle(), lines, actions);
            return;
        }
        if (campaign && CampaignData.TryGetNext(w, s, out int nw, out int ns) && CampaignData.IsWorldUnlocked(nw)
            && StageSession.CanStartCampaign(nw, ns))
        {
            actions.Add(new KeyValuePair<string, Action>("Następny etap", () => Load(nw, ns)));
        }
        actions.Add(new KeyValuePair<string, Action>("Zagraj ponownie", () => Load(w, s)));
        actions.Add(new KeyValuePair<string, Action>("Menu", GoToMenu));

        string title = CampaignData.StageTitle(w, s);
        if (!campaign)
        {
            var d = StageSession.Current;
            title = d != null && !string.IsNullOrEmpty(d.name) ? d.name : "Etap spoza kampanii";
        }
        BuildScreen("Etap ukończony!", HudUi.Green, title, lines, actions);
    }

    // ---------------- porażka ----------------

    private void ShowLoss()
    {
        state = State.Lost;
        int w = CampaignData.CurrentWorld, s = CampaignData.CurrentStage;

        var actions = new List<KeyValuePair<string, Action>>();
        if (GameHistory.CanUndo) actions.Add(new KeyValuePair<string, Action>("Cofnij ruch", UndoLoss));
        if (MapEditorSession.Testing)
        {
            actions.Add(new KeyValuePair<string, Action>("Zacznij od nowa", () => Load(w, s)));
            actions.Add(new KeyValuePair<string, Action>("Wróć do edytora", MapEditorSession.ReturnToEditor));
            BuildScreen("Porażka", HudUi.HpRed, TestTitle(), new List<string> { "Wszyscy żołnierze polegli." }, actions);
            return;
        }
        if (SaveSystem.List().Count > 0)
            actions.Add(new KeyValuePair<string, Action>("Wczytaj grę", () => SaveLoadPanel.Open(SaveLoadPanel.Mode.Load)));
        actions.Add(new KeyValuePair<string, Action>("Zacznij od nowa", () => Load(w, s)));
        actions.Add(new KeyValuePair<string, Action>("Menu", GoToMenu));

        BuildScreen("Porażka", HudUi.HpRed, CampaignData.StageTitle(w, s),
            new List<string> { "Wszyscy żołnierze polegli." }, actions);
    }

    private void UndoLoss()
    {
        Close();
        state = State.Playing;
        lossSince = -1f;
        nextCheck = Time.unscaledTime + 0.5f;
        GameHistory.Undo();   // wstrzymuje grę do pierwszego rozkazu
    }

    // ---------------- przejścia ----------------

    private static void Load(int world, int stage)
    {
        // ten sam etap jeszcze raz: tak, jak został uruchomiony (plik etapu albo scena)
        if (world == CampaignData.CurrentWorld && stage == CampaignData.CurrentStage && StageSession.CurrentRef != null)
        {
            StageSession.Restart();
            return;
        }
        StageSession.StartCampaign(world, stage);
    }

    private static void GoToMenu()
    {
        Time.timeScale = 1f;
        MainMenu.ReturnToWorld = CampaignData.CurrentWorld;
        SceneManager.LoadScene(MainMenu.SceneName);
    }

    // ---------------- ekran końcowy ----------------

    private void Close()
    {
        if (panel != null) Destroy(panel);
        panel = null;
        buttons.Clear();
        Active = false;
    }

    private void BuildScreen(string title, Color titleColor, string subtitle, List<string> lines,
        List<KeyValuePair<string, Action>> actions)
    {
        Active = true;
        Time.timeScale = 0f;

        if (canvas == null)
        {
            var cg = new GameObject("StageFlowCanvas");
            cg.transform.SetParent(transform, false);
            canvas = cg.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 500;
            var scaler = cg.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 1f;
        }

        panel = NewRect("Overlay", canvas.transform, Vector2.zero, Vector2.zero).gameObject;
        var prt = (RectTransform)panel.transform;
        prt.anchorMin = Vector2.zero; prt.anchorMax = Vector2.one; prt.offsetMin = prt.offsetMax = Vector2.zero;
        var dim = panel.AddComponent<Image>();
        dim.color = new Color(0f, 0f, 0f, 0.6f);

        float height = 420f + actions.Count * 110f + lines.Count * 50f;
        var box = NewRect("Box", panel.transform, Vector2.zero, new Vector2(860f, height));
        var boxImg = box.gameObject.AddComponent<Image>();
        boxImg.sprite = HudUi.Rounded(28); boxImg.type = Image.Type.Sliced;
        boxImg.color = HudUi.Panel;
        boxImg.raycastTarget = false;

        float y = height / 2f - 110f;
        Label(box, title, 90, new Vector2(0, y), new Vector2(800f, 120f), titleColor);
        y -= 90f;
        Label(box, subtitle, 40, new Vector2(0, y), new Vector2(800f, 60f), HudUi.LabelBrown);
        y -= 80f;
        foreach (var l in lines)
        {
            Label(box, l, 36, new Vector2(0, y), new Vector2(800f, 50f), HudUi.Ink);
            y -= 50f;
        }
        y -= 70f;
        for (int i = 0; i < actions.Count; i++)
        {
            MakeButton(box, actions[i].Key, new Vector2(0, y), new Vector2(560f, 90f), actions[i].Value);
            y -= 110f;
        }
    }

    private void UpdateButtons()
    {
        if (!Active) return;
        Vector2 m = Input.mousePosition;
        Btn hovered = null;
        for (int i = buttons.Count - 1; i >= 0; i--)
            if (RectTransformUtility.RectangleContainsScreenPoint(buttons[i].rt, m, null)) { hovered = buttons[i]; break; }
        foreach (var b in buttons) b.bg.color = b == hovered ? b.hover : b.normal;
        if (hovered != null && Input.GetMouseButtonDown(0)) hovered.click();
    }

    private void MakeButton(Transform parent, string text, Vector2 pos, Vector2 size, Action click)
    {
        var rt = NewRect("Button", parent, pos, size);
        var img = rt.gameObject.AddComponent<Image>();
        img.sprite = HudUi.Rounded(18); img.type = Image.Type.Sliced;
        img.color = HudUi.Orange;
        buttons.Add(new Btn { rt = rt, bg = img, normal = HudUi.Orange, hover = Color.Lerp(HudUi.Orange, Color.white, 0.25f), click = click });
        Label(rt, text, 46, Vector2.zero, size, HudUi.Ink);
    }

    private static Text Label(Transform parent, string text, int fontSize, Vector2 pos, Vector2 size, Color color)
    {
        var rt = NewRect("Text", parent, pos, size);
        var t = rt.gameObject.AddComponent<Text>();
        t.font = HudUi.Font;
        t.text = text;
        t.fontSize = fontSize;
        t.fontStyle = FontStyle.Bold;
        t.alignment = TextAnchor.MiddleCenter;
        t.color = color;
        t.horizontalOverflow = HorizontalWrapMode.Wrap;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        t.raycastTarget = false;
        return t;
    }

    private static RectTransform NewRect(string name, Transform parent, Vector2 pos, Vector2 size)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        return rt;
    }
}
