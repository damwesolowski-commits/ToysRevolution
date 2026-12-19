using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Menu główne: Kampania / Wczytaj grę / Edytor map / Wyjście. Kampania → wybór krainy → wybór etapu (wg GDD).
/// Cały interfejs buduje się kodem (jak panel gry), obsługa myszy bez EventSystemu.
/// Wystarczy obiekt z tym komponentem w scenie „MainMenu” (tworzy ją skrypt edytora MainMenuSceneBuilder).
/// </summary>
public class MainMenu : MonoBehaviour
{
    public const string SceneName = "MainMenu";

    /// <summary>Ustawiane przy powrocie z etapu: menu od razu pokazuje wybór etapu tej krainy (-1 = zwykłe menu główne).</summary>
    public static int ReturnToWorld = -1;

    private enum Screen { Main, Worlds, Stages }

    private class Btn
    {
        public RectTransform rt;
        public Image bg;
        public Color normal;
        public Color hover;
        public Action click;
    }

    private Canvas canvas;
    private GameObject screenRoot;
    private readonly List<Btn> buttons = new List<Btn>();
    private Screen screen = Screen.Main;
    private int selectedWorld;
    private Text toast;
    private float toastUntil;
    private int panelFrame = -10;

    private void Awake()
    {
        Time.timeScale = 1f;
        MapEditorSession.EndTest();   // wyjście do menu kończy test etapu z edytora map
        if (Camera.main == null)
        {
            var cam = new GameObject("Main Camera", typeof(Camera)).GetComponent<Camera>();
            cam.tag = "MainCamera";
            cam.orthographic = true;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = HudUi.Hex(0x2a1b10);
        }
        var go = new GameObject("MenuCanvas");
        go.transform.SetParent(transform, false);
        canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        var scaler = go.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 1f;
        if (ReturnToWorld >= 0 && ReturnToWorld < CampaignData.Worlds.Length)
        {
            selectedWorld = ReturnToWorld;
            ReturnToWorld = -1;
            Show(Screen.Stages);
        }
        else
        {
            ReturnToWorld = -1;
            Show(Screen.Main);
        }

        // etap z pliku nie dał się wczytać – powód pokazujemy tutaj
        if (!string.IsNullOrEmpty(StageSession.LastError))
        {
            Toast(StageSession.LastError);
            StageSession.LastError = null;
        }
    }

    // ---------------- ekrany ----------------

    private void Show(Screen s)
    {
        screen = s;
        if (screenRoot != null) Destroy(screenRoot);
        buttons.Clear();
        screenRoot = NewRect("Screen", canvas.transform, Vector2.zero, Vector2.zero).gameObject;
        var rt = (RectTransform)screenRoot.transform;
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero;

        var bg = screenRoot.AddComponent<Image>();
        bg.color = HudUi.Hex(0x2a1b10);
        bg.raycastTarget = false;

        switch (s)
        {
            case Screen.Main: BuildMain(); break;
            case Screen.Worlds: BuildWorlds(); break;
            case Screen.Stages: BuildStages(); break;
        }
        toast = Label(screenRoot.transform, "", 34, new Vector2(0, -470), new Vector2(1400, 60), HudUi.HpYellow);
    }

    private void BuildMain()
    {
        Label(screenRoot.transform, "TOYS REVOLUTION", 130, new Vector2(0, 290), new Vector2(1600, 180), HudUi.Cream);
        Label(screenRoot.transform, "Rewolucja zabawek", 40, new Vector2(0, 190), new Vector2(1000, 60), HudUi.Panel);
        MakeButton("Kampania", new Vector2(0, 70), new Vector2(560, 100), OpenCampaign);
        MakeButton("Wczytaj grę", new Vector2(0, -50), new Vector2(560, 100), () => SaveLoadPanel.Open(SaveLoadPanel.Mode.Load));
        MakeButton("Edytor map", new Vector2(0, -170), new Vector2(560, 100), OpenEditor);
        MakeButton("Wyjście", new Vector2(0, -290), new Vector2(560, 100), Quit);
    }

    private void BuildWorlds()
    {
        Label(screenRoot.transform, "Kampania – wybierz krainę", 70, new Vector2(0, 440), new Vector2(1600, 100), HudUi.Cream);
        const int cols = 5;
        Vector2 size = new Vector2(320, 300);
        float gap = 30f;
        for (int i = 0; i < CampaignData.Worlds.Length; i++)
        {
            int idx = i;
            var w = CampaignData.Worlds[i];
            bool unlocked = CampaignData.IsWorldUnlocked(i);
            int col = i % cols, row = i / cols;
            float x = (col - (cols - 1) / 2f) * (size.x + gap);
            float y = 190 - row * (size.y + gap);
            var b = MakeButton("", new Vector2(x, y), size, () => OpenWorld(idx), unlocked ? HudUi.PanelDark : HudUi.DisabledButton);
            var swatch = NewRect("Swatch", b.rt, new Vector2(0, 85), new Vector2(size.x - 30, 100)).gameObject.AddComponent<Image>();
            swatch.sprite = HudUi.Rounded(14); swatch.type = Image.Type.Sliced;
            swatch.color = unlocked ? w.color : HudUi.Hex(0x7a6650);
            swatch.raycastTarget = false;
            Label(b.rt, w.name, 36, new Vector2(0, -20), new Vector2(size.x - 24, 90), HudUi.Ink);
            string info = unlocked
                ? CampaignData.StagesDone(i) + " / " + w.stages + " etapów"
                : "Zablokowana";
            Label(b.rt, info, 30, new Vector2(0, -105), new Vector2(size.x - 24, 50), HudUi.LabelBrown);
        }
        MakeButton("Wróć", new Vector2(0, -460), new Vector2(360, 80), () => Show(Screen.Main));
    }

    private void BuildStages()
    {
        var w = CampaignData.Worlds[selectedWorld];
        Label(screenRoot.transform, w.name, 80, new Vector2(0, 360), new Vector2(1600, 110), HudUi.Cream);
        Label(screenRoot.transform, "Wybierz etap", 40, new Vector2(0, 270), new Vector2(1000, 60), HudUi.Panel);

        int count = w.stages + (w.hasSecretStage ? 1 : 0) + (w.hasSuperSecretStage ? 1 : 0);
        float step = 270f;
        float x0 = -(count - 1) * step / 2f;
        int n = 0;
        for (int s = 1; s <= w.stages; s++)
        {
            int stage = s;
            AddStageButton(stage, "Etap " + s, new Vector2(x0 + n * step, 60), false);
            n++;
        }
        if (w.hasSecretStage) { AddStageButton(CampaignData.SecretStage, "Tajny etap", new Vector2(x0 + n * step, 60), true); n++; }
        if (w.hasSuperSecretStage) { AddStageButton(CampaignData.SuperSecretStage, "Supertajny etap", new Vector2(x0 + n * step, 60), true); n++; }

        MakeButton("Wróć", new Vector2(0, -460), new Vector2(360, 80), () => Show(Screen.Worlds));
    }

    private void AddStageButton(int stage, string title, Vector2 pos, bool secret)
    {
        bool unlocked = !secret || CampaignData.IsSecretUnlocked(selectedWorld, stage);
        bool done = CampaignData.IsStageDone(selectedWorld, stage);
        var b = MakeButton("", pos, new Vector2(240, 240), () => StartStage(stage), unlocked ? HudUi.PanelDark : HudUi.DisabledButton);
        Label(b.rt, title, 38, new Vector2(0, 30), new Vector2(220, 120), HudUi.Ink);
        string sub = !unlocked ? "Zablokowany" : done ? "Ukończony" : "Do przejścia";
        Label(b.rt, sub, 30, new Vector2(0, -70), new Vector2(220, 50), done ? HudUi.Green : HudUi.LabelBrown);
    }

    // ---------------- akcje ----------------

    private void OpenCampaign() { Show(Screen.Worlds); }

    private void OpenWorld(int world)
    {
        if (!CampaignData.IsWorldUnlocked(world))
        {
            Toast("Ukończ wszystkie etapy poprzedniej krainy, aby odblokować tę.");
            return;
        }
        selectedWorld = world;
        Show(Screen.Stages);
    }

    private void StartStage(int stage)
    {
        if ((stage == CampaignData.SecretStage || stage == CampaignData.SuperSecretStage) && !CampaignData.IsSecretUnlocked(selectedWorld, stage))
        {
            Toast(stage == CampaignData.SecretStage
                ? "Znajdź wszystkie tajne kody w tej krainie, aby odblokować ten etap."
                : "Zbierz wszystkie gwiazdki w całej kampanii, aby odblokować ten etap.");
            return;
        }
        // etap z pliku (scena „Stage”), a gdy pliku jeszcze nie ma – po staremu z własnej sceny
        if (!StageSession.CanStartCampaign(selectedWorld, stage))
        {
            Toast("Ten etap jest jeszcze w przygotowaniu.");
            return;
        }
        StageSession.StartCampaign(selectedWorld, stage);
    }

    private void OpenEditor()
    {
        // edytor działa w scenie „Stage” – tej samej, w której gra wczytuje etapy z plików
        if (!MapEditorSession.CanOpen)
        {
            Toast("Edytor map potrzebuje sceny „Stage” (Unity: Toys Revolution → Etap z pliku → Utwórz scenę etapu).");
            return;
        }
        MapEditorSession.Open();
    }

    private void Quit()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    private void Toast(string msg)
    {
        if (toast == null) return;
        toast.text = msg;
        toastUntil = Time.unscaledTime + 3f;
    }

    // ---------------- mysz i klawiatura ----------------

    private void Update()
    {
        if (toast != null && toast.text.Length > 0 && Time.unscaledTime > toastUntil) toast.text = "";

        // okno „Wczytaj grę” jest na wierzchu; klatkę po jego zamknięciu jeszcze nie reagujemy
        if (SaveLoadPanel.IsOpen) { panelFrame = Time.frameCount; return; }
        if (Time.frameCount <= panelFrame + 1) return;

        if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (screen == Screen.Stages) { Show(Screen.Worlds); return; }
            if (screen == Screen.Worlds) { Show(Screen.Main); return; }
        }

        Vector2 m = Input.mousePosition;
        Btn hovered = null;
        for (int i = buttons.Count - 1; i >= 0; i--)
        {
            if (RectTransformUtility.RectangleContainsScreenPoint(buttons[i].rt, m, null)) { hovered = buttons[i]; break; }
        }
        foreach (var b in buttons) b.bg.color = b == hovered ? b.hover : b.normal;

        if (hovered != null && Input.GetMouseButtonDown(0)) hovered.click();
    }

    // ---------------- klocki UI ----------------

    private Btn MakeButton(string text, Vector2 pos, Vector2 size, Action click, Color? color = null)
    {
        var rt = NewRect("Button", screenRoot.transform, pos, size);
        var img = rt.gameObject.AddComponent<Image>();
        img.sprite = HudUi.Rounded(18); img.type = Image.Type.Sliced;
        Color c = color ?? HudUi.Orange;
        img.color = c;
        var b = new Btn { rt = rt, bg = img, normal = c, hover = Color.Lerp(c, Color.white, 0.25f), click = click };
        buttons.Add(b);
        if (!string.IsNullOrEmpty(text)) Label(rt, text, 52, Vector2.zero, size, HudUi.Ink);
        return b;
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
