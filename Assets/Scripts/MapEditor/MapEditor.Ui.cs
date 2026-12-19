using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// EDYTOR MAP – ekran. Budowany kodem tak jak panel gry (te same kolory i klocki z HudUi), bez EventSystemu:
/// każdy przycisk to „gorący” prostokąt sprawdzany względem pozycji myszy.
///  - pasek u góry: Plik, Cofnij, Ponów, narzędzia, nazwa i rozmiar etapu, Test,
///  - prawy panel (tej samej szerokości co panel gry): minimapa, paleta z listą kategorii, opis wybranego elementu
///    albo zaznaczonego obiektu,
///  - na mapie: opis pola pod kursorem, podpowiedź do myszy, krótkie komunikaty.
/// </summary>
public sealed partial class MapEditor
{
    private const float BarH = 64f;
    private const float BottomH = 178f;
    private const float GridTop = 301f;
    private const float ScrollW = 10f;

    private static readonly Color TestGreen = HudUi.Hex(0x2f7d47);
    private static readonly Color SelectBlue = HudUi.Hex(0x1f5f99);
    private static readonly Color PillDark = new Color(45f / 255f, 26f / 255f, 14f / 255f, 0.92f);

    /// <summary>Klikalny prostokąt (przycisk, pole listy, element palety).</summary>
    private sealed class Hot
    {
        public RectTransform rt, clip;   // clip: obszar, poza którym element jest ucięty (lista przewijana)
        public Action click;
        public Image bg, outer, icon;
        public Text label;
        public Color normal, hover;
        public bool enabled = true;
        public string tip;
    }

    private sealed class PaletteCell
    {
        public MapElement element;
        public Image border, fill;
        public Hot hot;
    }

    private GameObject canvasGo;
    private RectTransform mainLayer, popupLayer, dialogLayer, tipLayer;
    private RectTransform barRt, panelRt, contentRt, gridViewRt, gridContentRt, thumbRt, trackRt;
    private float canvasW, barW;
    private int builtWidth = -1, builtHeight = -1;
    private readonly List<Hot> mainHots = new List<Hot>();
    private readonly List<Hot> paletteHots = new List<Hot>();
    private readonly List<PaletteCell> cells = new List<PaletteCell>();
    private List<Hot> buildList;
    private Hot hovered;
    private Text measure;
    private MapEditorMinimap minimap;

    // pasek u góry
    private Hot fileHot, undoHot, redoHot, testHot;
    private readonly Hot[] toolHots = new Hot[3];
    private Text nameText, sizeText;
    private float nameWidth, fileX;
    private bool shownCanUndo, shownCanRedo;
    private string shownName, shownSize, shownUndoLabel, shownRedoLabel;

    // paleta
    private Hot categoryHot;
    private float gridH, contentH, scroll, thumbTop, thumbH;

    // dół panelu
    private Text bottomCaption, bottomName, bottomSub, bottomInfo;
    private Image bottomIcon;
    private GameObject bottomIconBox;
    private Hot bottomHot;
    private Vector2Int shownSelectedCell;

    // podpowiedzi i komunikaty
    private RectTransform statusPill, hintPill, toastPill, tipPill;
    private Text statusText, hintText, toastText, tipText;
    private Image toastFill;
    private string statusNow = "", statusShown, hintShown, tipShown, toastMessage;
    private float statusW, hintW, tipW, toastUntil;
    private bool toastError;

    // ------------------------------------------------------------------
    //  Budowa ekranu
    // ------------------------------------------------------------------

    private void BuildUi()
    {
        builtWidth = Screen.width;
        builtHeight = Screen.height;
        canvasW = Screen.width / UiScale;
        barW = canvasW - PanelW;

        if (canvasGo != null) { canvasGo.SetActive(false); Destroy(canvasGo); }
        mainHots.Clear();
        paletteHots.Clear();
        cells.Clear();
        popupHots.Clear();
        dialogHots.Clear();
        fields.Clear();
        hovered = null;
        popupRoot = null;
        dialogRoot = null;
        statusShown = hintShown = tipShown = null;
        shownName = shownSize = shownUndoLabel = shownRedoLabel = null;

        canvasGo = new GameObject("MapEditorCanvas");
        canvasGo.transform.SetParent(transform, false);
        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 450;
        canvas.pixelPerfect = true;
        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, RefHeight);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 1f;   // jak panel gry: skala według wysokości ekranu
        ApplyScaleNow(scaler);

        mainLayer = Layer("Main");
        popupLayer = Layer("Popup");
        dialogLayer = Layer("Dialog");
        tipLayer = Layer("Tip");

        measure = HudUi.Label("Measure", canvasGo.transform, "", 16, Color.clear);
        measure.enabled = false;

        buildList = mainHots;
        BuildTopBar();
        BuildPanel();
        BuildPills();
        BuildPalette();

        if (dialogBuilder != null) dialogDirty = true;
        if (Time.unscaledTime < toastUntil) ShowToast();
        if (ready) RefreshAll();
    }

    /// <summary>
    /// CanvasScaler ustawia skalę przy włączeniu, a potem dopiero w swoim Update – po zmianie ustawień włączamy go
    /// więc jeszcze raz, żeby ekran od pierwszej klatki miał właściwą skalę (i klikalne pola były tam, gdzie je widać).
    /// </summary>
    private static void ApplyScaleNow(CanvasScaler scaler)
    {
        scaler.enabled = false;
        scaler.enabled = true;
    }

    private RectTransform Layer(string name)
    {
        var rt = HudUi.Node(name, canvasGo.transform);
        HudUi.Stretch(rt);
        return rt;
    }

    private float TextWidth(string text, int size, bool bold = true)
    {
        measure.fontSize = size;
        measure.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
        measure.text = text ?? "";
        return Mathf.Ceil(measure.preferredWidth);
    }

    /// <summary>Wpisuje tekst skrócony tak, żeby zmieścił się w podanej szerokości.</summary>
    private void FitText(Text t, string s, float maxWidth)
    {
        s = s ?? "";
        int size = t.fontSize;
        bool bold = t.fontStyle == FontStyle.Bold;
        if (TextWidth(s, size, bold) > maxWidth)
        {
            int n = s.Length;
            while (n > 3 && TextWidth(s.Substring(0, n) + "…", size, bold) > maxWidth) n--;
            s = s.Substring(0, n) + "…";
        }
        t.text = s;
    }

    private static float CanvasY(Vector2 screen) { return (Screen.height - screen.y) / UiScale; }

    // ------------------------------------------------------------------
    //  Klocki
    // ------------------------------------------------------------------

    private static Color Lighter(Color c)
    {
        if (c.a < 0.05f) return new Color(1f, 1f, 1f, 0.4f);
        if (c.r + c.g + c.b > 2.5f) return Color.white;
        var l = Color.Lerp(c, Color.white, 0.3f);
        l.a = c.a;
        return l;
    }

    private Hot AddHot(RectTransform rt, Action click, Image bg, Color normal, string tip = null)
    {
        var h = new Hot { rt = rt, click = click, bg = bg, normal = normal, hover = Lighter(normal), tip = tip };
        buildList.Add(h);
        return h;
    }

    /// <summary>Przycisk z obramowaniem: ikona, napis albo jedno i drugie. Pozycja od lewego górnego rogu rodzica.</summary>
    private Hot Button(string name, Transform parent, float x, float y, float w, float h, string text, int fontSize,
        Color fill, Color ink, Action click, string icon = null, int radius = 12, string tip = null)
    {
        Image fillImage;
        var box = HudUi.BorderBox(name, parent, fill, fill.a < 0.05f ? Color.clear : HudUi.Ink, 3, radius, out fillImage);
        HudUi.Place(box, x, y, w, h);
        var hot = AddHot(box.rectTransform, click, fillImage, fill, tip);
        hot.outer = box;

        bool hasText = !string.IsNullOrEmpty(text);
        const float iconSize = 20f;
        if (icon != null)
        {
            hot.icon = HudUi.Img("Icon", box.transform, HudUi.Icon(icon, 2.6f), ink);
            if (hasText) HudUi.Place(hot.icon, 12f, (h - iconSize) / 2f, iconSize, iconSize);
            else HudUi.Center(hot.icon.rectTransform, iconSize + 2f, iconSize + 2f);
        }
        if (hasText)
        {
            hot.label = HudUi.Label("Text", box.transform, text, fontSize, ink, TextAnchor.MiddleCenter);
            HudUi.Stretch(hot.label.rectTransform, icon != null ? 12f + iconSize + 2f : 4f, 0f, icon != null ? 10f : 4f, 0f);
        }
        return hot;
    }

    private float ButtonWidth(string text, int fontSize, bool icon)
    {
        float w = TextWidth(text, fontSize);
        return icon ? 12f + 20f + 6f + w + 14f : w + 32f;
    }

    private void Paint(Hot h)
    {
        if (h != null && h.bg != null) h.bg.color = hovered == h && h.enabled ? h.hover : h.normal;
    }

    /// <summary>Włącza / wyłącza jasny przycisk (Cofnij, Ponów).</summary>
    private void SetEnabled(Hot h, bool on)
    {
        if (h == null) return;
        h.enabled = on;
        Color ink = on ? HudUi.Ink : HudUi.InkA(0.3f);
        if (h.label != null) h.label.color = ink;
        if (h.icon != null) h.icon.color = ink;
        if (h.outer != null) h.outer.color = on ? HudUi.Ink : HudUi.InkA(0.3f);
        h.normal = on ? HudUi.Cream : HudUi.Panel;
        h.hover = on ? Color.white : HudUi.Panel;
        Paint(h);
    }

    private static Hot HotIn(List<Hot> list, Vector2 mouse)
    {
        for (int i = list.Count - 1; i >= 0; i--)
        {
            var h = list[i];
            if (h.rt == null || !h.rt.gameObject.activeInHierarchy) continue;
            if (h.clip != null && !RectTransformUtility.RectangleContainsScreenPoint(h.clip, mouse, null)) continue;
            if (RectTransformUtility.RectangleContainsScreenPoint(h.rt, mouse, null)) return h;
        }
        return null;
    }

    private Hot HotAt(Vector2 mouse)
    {
        return HotIn(paletteHots, mouse) ?? HotIn(mainHots, mouse);
    }

    private void SetHover(Hot h)
    {
        if (hovered == h) return;
        var old = hovered;
        hovered = h;
        Paint(old);
        Paint(h);
    }

    // ------------------------------------------------------------------
    //  Pasek u góry
    // ------------------------------------------------------------------

    private void BuildTopBar()
    {
        barRt = HudUi.Node("TopBar", mainLayer);
        barRt.anchorMin = new Vector2(0f, 1f);
        barRt.anchorMax = new Vector2(1f, 1f);
        barRt.pivot = new Vector2(0f, 1f);
        barRt.offsetMin = new Vector2(0f, -BarH);
        barRt.offsetMax = new Vector2(-PanelW, 0f);
        var edge = barRt.gameObject.AddComponent<Image>();   // ciemna krawędź na dole (reszta przykryta tłem)
        edge.color = HudUi.Ink;
        edge.raycastTarget = false;
        var fill = HudUi.Img("Fill", barRt, null, HudUi.Panel);
        HudUi.Stretch(fill.rectTransform, 0f, 0f, 0f, 5f);

        bool narrow = barW < 1290f;   // wąski ekran: narzędzia bez podpisów
        bool tiny = barW < 1010f;     // bardzo wąski: bez tytułu i podpisów Cofnij / Ponów
        float x = 14f;
        const float by = 8f, bh = 44f;

        if (!tiny)
        {
            float tw = TextWidth("Edytor map", 24);
            var title = HudUi.Label("Title", barRt, "Edytor map", 24, HudUi.Ink);
            HudUi.Place(title.rectTransform, x, 0f, tw + 4f, BarH - 5f);
            x += tw + 18f;
        }

        float w = TextWidth("Plik", 16) + 14f + 6f + 16f + 14f;
        fileX = x;
        fileHot = Button("File", barRt, x, by, w, bh, "Plik", 16, HudUi.Cream, HudUi.Ink, ToggleFileMenu, null, 12,
            "Nowa mapa, otwieranie, zapis, rozmiar mapy");
        HudUi.Stretch(fileHot.label.rectTransform, 4f, 0f, 24f, 0f);
        var chev = HudUi.Img("Chevron", fileHot.rt, HudUi.Icon("down", 3f), HudUi.Ink);
        HudUi.Place(chev, w - 14f - 16f, (bh - 16f) / 2f, 16f, 16f);
        x += w + 10f;

        w = tiny ? 52f : ButtonWidth("Cofnij", 16, true);
        undoHot = Button("Undo", barRt, x, by, w, bh, tiny ? null : "Cofnij", 16, HudUi.Cream, HudUi.Ink, Undo, "undo", 12, "Cofnij (Ctrl+Z)");
        x += w + 10f;
        w = tiny ? 52f : ButtonWidth("Ponów", 16, true);
        redoHot = Button("Redo", barRt, x, by, w, bh, tiny ? null : "Ponów", 16, HudUi.Cream, HudUi.Ink, Redo, "redo", 12, "Ponów (Ctrl+Y)");
        x += w + 10f;

        var div = HudUi.Img("Divider", barRt, null, HudUi.InkA(0.3f));
        HudUi.Place(div, x + 2f, 12f, 3f, 36f);
        x += 17f;

        // narzędzia
        string[] names = { "Pędzel", "Gumka", "Prostokąt" };
        string[] icons = { "brush", "eraser", "rect" };
        string[] tips =
        {
            "Pędzel (B) – stawia element, przeciągnięcie stawia wiele",
            "Gumka (G) – usuwa to, co leży na wierzchu pola",
            "Prostokąt (R) – wypełnia albo czyści przeciągnięty prostokąt"
        };
        var widths = new float[3];
        float total = 8f;
        for (int i = 0; i < 3; i++)
        {
            widths[i] = narrow ? 48f : ButtonWidth(names[i], 16, true);
            total += widths[i] + (i > 0 ? 6f : 0f);
        }
        var group = HudUi.RoundBox("Tools", barRt, HudUi.PanelDark, 14);
        HudUi.Place(group, x, 4f, total, 52f);
        float tx = 4f;
        for (int i = 0; i < 3; i++)
        {
            int k = i;
            toolHots[i] = Button("Tool" + i, group.transform, tx, 4f, widths[i], 44f, narrow ? null : names[i], 16,
                Color.clear, HudUi.Ink, () => SetTool((Tool)k), icons[i], 10, tips[i]);
            tx += widths[i] + 6f;
        }
        x += total + 14f;

        // prawa strona: Test, a na lewo od niego nazwa i rozmiar etapu
        float testW = ButtonWidth("Test", 20, true) + 14f;
        float testX = Mathf.Max(x, barW - 14f - testW);
        testHot = Button("Test", barRt, testX, 6f, testW, 48f, "Test", 20, TestGreen, Color.white, StartTest, "play", 14,
            "Test etapu (Tab). Ten sam klawisz wraca z testu do edytora.");

        nameWidth = testX - 16f - x;
        nameText = null;
        sizeText = null;
        if (nameWidth >= 130f)
        {
            nameText = HudUi.Label("StageName", barRt, "", 17, HudUi.Ink, TextAnchor.MiddleRight);
            HudUi.Place(nameText.rectTransform, x, 8f, nameWidth, 24f);
            sizeText = HudUi.Label("StageSize", barRt, "", 13, HudUi.LabelBrown, TextAnchor.MiddleRight);
            HudUi.Place(sizeText.rectTransform, x, 32f, nameWidth, 18f);
            float aw = Mathf.Min(nameWidth, 340f);
            var area = HudUi.Node("StageInfo", barRt);
            HudUi.Place(area, x + nameWidth - aw, 6f, aw, 48f);
            AddHot(area, OpenResizeDialog, null, Color.clear, "Kliknij, żeby zmienić rozmiar mapy");
        }
    }

    private void RefreshBar()
    {
        shownCanUndo = model.CanUndo;
        shownCanRedo = model.CanRedo;
        shownUndoLabel = model.UndoLabel;
        shownRedoLabel = model.RedoLabel;
        SetEnabled(undoHot, shownCanUndo);
        SetEnabled(redoHot, shownCanRedo);
        if (undoHot != null)
            undoHot.tip = shownCanUndo && shownUndoLabel.Length > 0 ? "Cofnij: " + shownUndoLabel + " (Ctrl+Z)" : "Cofnij (Ctrl+Z)";
        if (redoHot != null)
            redoHot.tip = shownCanRedo && shownRedoLabel.Length > 0 ? "Ponów: " + shownRedoLabel + " (Ctrl+Y)" : "Ponów (Ctrl+Y)";

        shownName = StageTitle(model.Data);
        shownSize = MapElements.WorldName(model.Data.world) + " · " + SizeName(model.Size) + (model.Dirty ? " · niezapisane zmiany" : "");
        if (nameText != null)
        {
            FitText(nameText, shownName, nameWidth);
            FitText(sizeText, shownSize, nameWidth);
        }
    }

    private void RefreshTools()
    {
        for (int i = 0; i < toolHots.Length; i++)
        {
            var h = toolHots[i];
            if (h == null) continue;
            bool on = (int)tool == i;
            if (h.outer != null) h.outer.color = on ? HudUi.Ink : Color.clear;
            h.normal = on ? HudUi.Cream : Color.clear;
            h.hover = on ? Color.white : new Color(1f, 1f, 1f, 0.4f);
            Paint(h);
        }
    }

    // ------------------------------------------------------------------
    //  Prawy panel
    // ------------------------------------------------------------------

    private void BuildPanel()
    {
        panelRt = HudUi.Node("RightPanel", mainLayer);
        panelRt.anchorMin = new Vector2(1f, 0f);
        panelRt.anchorMax = new Vector2(1f, 1f);
        panelRt.pivot = new Vector2(1f, 0.5f);
        panelRt.anchoredPosition = Vector2.zero;
        panelRt.sizeDelta = new Vector2(PanelW, 0f);
        var edge = panelRt.gameObject.AddComponent<Image>();   // ciemna krawędź po lewej
        edge.color = HudUi.Ink;
        edge.raycastTarget = false;

        var shadow = HudUi.Img("Shadow", panelRt, null, new Color(0f, 0f, 0f, 0.18f));
        shadow.rectTransform.anchorMin = new Vector2(0f, 0f);
        shadow.rectTransform.anchorMax = new Vector2(0f, 1f);
        shadow.rectTransform.pivot = new Vector2(1f, 0.5f);
        shadow.rectTransform.anchoredPosition = Vector2.zero;
        shadow.rectTransform.sizeDelta = new Vector2(8f, 0f);

        var bg = HudUi.Img("Content", panelRt, null, HudUi.Panel);
        contentRt = bg.rectTransform;
        HudUi.Stretch(contentRt, GameHud.PanelBorder, 0f, 0f, 0f);

        // minimapa
        minimap = MapEditorMinimap.Create(contentRt, 12f, 12f, ContentW - 24f, 176f, cam);
        var div1 = HudUi.Img("Divider1", contentRt, null, HudUi.Ink);
        HudUi.Place(div1, 0f, 200f, ContentW, 5f);

        // paleta: tytuł, lista kategorii, przewijana siatka elementów
        var title = HudUi.Label("PaletteTitle", contentRt, "Paleta", 20, HudUi.Ink);
        HudUi.Place(title.rectTransform, 14f, 213f, 200f, 28f);

        float cw = ContentW - 28f;
        categoryHot = Button("Category", contentRt, 14f, 247f, cw, 44f, category, 16, HudUi.Cream, HudUi.Ink, ToggleCategoryMenu);
        if (categoryHot.label == null)
        {
            categoryHot.label = HudUi.Label("Text", categoryHot.rt, "", 16, HudUi.Ink);
        }
        categoryHot.label.alignment = TextAnchor.MiddleLeft;
        HudUi.Stretch(categoryHot.label.rectTransform, 14f, 0f, 40f, 0f);
        var chev = HudUi.Img("Chevron", categoryHot.rt, HudUi.Icon("down", 3f), HudUi.Ink);
        HudUi.Place(chev, cw - 14f - 18f, 13f, 18f, 18f);

        gridH = RefHeight - BottomH - 5f - GridTop - 10f;
        gridViewRt = HudUi.Node("PaletteView", contentRt);
        HudUi.Place(gridViewRt, 14f, GridTop, cw, gridH);
        gridViewRt.gameObject.AddComponent<RectMask2D>();
        gridContentRt = HudUi.Node("Items", gridViewRt);
        trackRt = HudUi.RoundBox("Track", gridViewRt, HudUi.InkA(0.12f), 4).rectTransform;
        HudUi.Place(trackRt, cw - ScrollW, 0f, ScrollW, gridH);
        thumbRt = HudUi.RoundBox("Thumb", gridViewRt, HudUi.InkA(0.55f), 4).rectTransform;

        // dół: zaznaczony obiekt albo wybrany element
        float by = RefHeight - BottomH;
        var div2 = HudUi.Img("Divider2", contentRt, null, HudUi.Ink);
        HudUi.Place(div2, 0f, by - 5f, ContentW, 5f);
        var bottom = HudUi.Img("Bottom", contentRt, null, HudUi.PanelDark);
        HudUi.Place(bottom, 0f, by, ContentW, BottomH);
        var b = bottom.transform;

        bottomCaption = HudUi.Label("Caption", b, "", 12, HudUi.LabelBrown);
        HudUi.Place(bottomCaption.rectTransform, 14f, 10f, cw, 18f);

        Image iconFill;
        var iconBox = HudUi.BorderBox("IconBox", b, HudUi.Cream, HudUi.Ink, 3, 10, out iconFill);
        HudUi.Place(iconBox, 14f, 32f, 46f, 46f);
        bottomIconBox = iconBox.gameObject;
        bottomIcon = HudUi.Img("Icon", iconFill.transform, null, Color.white);
        bottomIcon.preserveAspect = true;
        HudUi.Stretch(bottomIcon.rectTransform, 4f, 4f, 4f, 4f);

        bottomName = HudUi.Label("Name", b, "", 18, HudUi.Ink);
        HudUi.Place(bottomName.rectTransform, 70f, 32f, ContentW - 84f, 24f);
        bottomSub = HudUi.Label("Sub", b, "", 13, HudUi.LabelBrown);
        HudUi.Place(bottomSub.rectTransform, 70f, 57f, ContentW - 84f, 20f);

        bottomInfo = HudUi.Label("Info", b, "", 13, HudUi.LabelBrown, TextAnchor.UpperLeft, false);
        bottomInfo.horizontalOverflow = HorizontalWrapMode.Wrap;
        bottomInfo.verticalOverflow = VerticalWrapMode.Truncate;
        HudUi.Place(bottomInfo.rectTransform, 14f, 84f, cw, 40f);

        bottomHot = Button("BottomAction", b, 14f, BottomH - 12f - 40f, cw, 40f, "Usuń obiekt", 16, HudUi.Cream, HudUi.Ink, BottomAction);
    }

    private void BottomAction()
    {
        if (selected != null) DeleteSelected();
        else if (held != null) Hold(null);
    }

    private void RefreshBottom()
    {
        if (bottomCaption == null) return;
        Sprite sprite = null;
        Color color = Color.white;
        string button = null;

        if (selected != null)
        {
            var c = MapModel.CellOf(selected.position);
            shownSelectedCell = c;
            bottomCaption.text = "ZAZNACZONY OBIEKT";
            FitText(bottomName, MapElements.NameOf(selected.prefab), ContentW - 84f);
            bottomSub.text = "pole " + (c.x - model.Origin.x + 1) + ", " + (model.Origin.y + model.Size.y - c.y) + " · nr " + selected.id;
            bottomInfo.text = "Przeciągnij, żeby przesunąć. Ustawienia i połączenia obiektów dojdą w następnym kroku.";
            sprite = view.IconOf(MapElements.Find(selected.prefab), out color);
            button = "Usuń obiekt (Delete)";
        }
        else if (held != null)
        {
            bottomCaption.text = "WYBRANY ELEMENT";
            FitText(bottomName, held.name, ContentW - 84f);
            bottomSub.text = held.isTile ? "kafelek · " + MapElements.LayerName(held.layer) : "obiekt";
            bottomInfo.text = tool == Tool.Rect
                ? "Przeciągnij po mapie, żeby wypełnić prostokąt."
                : "Klikaj albo przeciągaj po mapie, żeby stawiać.";
            sprite = view.IconOf(held, out color);
            button = "Odłóż element (Esc)";
        }
        else
        {
            bottomCaption.text = "NIC NIE WYBRANO";
            bottomName.text = "";
            bottomSub.text = "";
            bottomInfo.text = "";
        }

        bool any = selected != null || held != null;
        bottomIconBox.SetActive(any);
        bottomIcon.sprite = sprite;
        bottomIcon.color = sprite != null ? color : Color.clear;
        if (!any)
        {
            // bez ikony tekst zajmuje jej miejsce
            bottomInfo.text = "Wybierz element z palety, żeby go stawiać, albo kliknij obiekt na mapie, żeby go zaznaczyć.";
        }
        HudUi.Place(bottomInfo.rectTransform, 14f, any ? 84f : 34f, ContentW - 28f, any ? 40f : 80f);

        bottomHot.rt.gameObject.SetActive(button != null);
        if (button != null && bottomHot.label != null) bottomHot.label.text = button;
    }

    // ------------------------------------------------------------------
    //  Paleta
    // ------------------------------------------------------------------

    private void BuildPalette()
    {
        for (int i = gridContentRt.childCount - 1; i >= 0; i--)
        {
            var g = gridContentRt.GetChild(i).gameObject;
            g.SetActive(false);
            Destroy(g);
        }
        if (hovered != null && paletteHots.Contains(hovered)) hovered = null;
        paletteHots.Clear();
        cells.Clear();
        if (categoryHot != null && categoryHot.label != null) categoryHot.label.text = category;

        var items = MapElements.InCategory(category);
        bool compact = items.Count > 0;
        foreach (var e in items) if (!e.compact) { compact = false; break; }

        float gridW = ContentW - 28f - ScrollW - 6f;
        int cols = compact ? 4 : 3;
        float gap = compact ? 6f : 8f;
        float cw = Mathf.Floor((gridW - (cols - 1) * gap) / cols);
        float ch = compact ? cw : 106f;
        float iconSize = compact ? cw - 18f : 46f;

        var before = buildList;
        buildList = paletteHots;
        for (int i = 0; i < items.Count; i++)
        {
            var e = items[i];
            float x = (i % cols) * (cw + gap), y = (i / cols) * (ch + gap);
            var border = HudUi.RoundBox("Item", gridContentRt, HudUi.Ink, 12);
            HudUi.Place(border, x, y, cw, ch);
            var fill = HudUi.RoundBox("Fill", border.transform, HudUi.Cream, 10);
            HudUi.Stretch(fill.rectTransform, 2f, 2f, 2f, 2f);

            Color color;
            Sprite sprite = view.IconOf(e, out color);
            float iy = compact ? (ch - iconSize) / 2f : 8f;
            if (sprite != null)
            {
                var icon = HudUi.Img("Icon", border.transform, sprite, color);
                icon.preserveAspect = true;
                HudUi.Place(icon, (cw - iconSize) / 2f, iy, iconSize, iconSize);
            }
            else
            {
                var q = HudUi.Label("NoIcon", border.transform, "?", 26, HudUi.InkA(0.45f), TextAnchor.MiddleCenter);
                HudUi.Place(q.rectTransform, (cw - iconSize) / 2f, iy, iconSize, iconSize);
            }
            if (!compact)
            {
                var t = HudUi.Label("Name", border.transform, e.name, 12, HudUi.Ink, TextAnchor.UpperCenter);
                t.horizontalOverflow = HorizontalWrapMode.Wrap;
                t.verticalOverflow = VerticalWrapMode.Truncate;
                t.lineSpacing = 0.9f;
                HudUi.Place(t.rectTransform, 4f, 58f, cw - 8f, ch - 62f);
            }

            var element = e;
            var hot = AddHot(border.rectTransform, () => Hold(held == element ? null : element), fill, HudUi.Cream, e.name);
            hot.clip = gridViewRt;
            cells.Add(new PaletteCell { element = e, border = border, fill = fill, hot = hot });
        }
        buildList = before;

        int rows = (items.Count + cols - 1) / cols;
        contentH = rows > 0 ? rows * (ch + gap) - gap : 0f;
        HudUi.Place(gridContentRt, 0f, 0f, gridW, Mathf.Max(1f, contentH));
        ApplyScroll();
        RefreshPaletteSelection();
    }

    private void RefreshPaletteSelection()
    {
        foreach (var c in cells)
        {
            bool on = held == c.element;
            c.border.color = on ? SelectBlue : HudUi.Ink;
            float b = on ? 4f : 2f;
            HudUi.Stretch(c.fill.rectTransform, b, b, b, b);
            c.hot.normal = on ? Color.white : HudUi.Cream;
            c.hot.hover = Color.white;
            Paint(c.hot);
        }
    }

    private void ApplyScroll()
    {
        float max = Mathf.Max(0f, contentH - gridH);
        scroll = Mathf.Clamp(scroll, 0f, max);
        gridContentRt.anchoredPosition = new Vector2(0f, scroll);
        bool need = max > 0.5f;
        if (trackRt.gameObject.activeSelf != need) trackRt.gameObject.SetActive(need);
        if (thumbRt.gameObject.activeSelf != need) thumbRt.gameObject.SetActive(need);
        if (!need) return;
        thumbH = Mathf.Max(40f, gridH * gridH / contentH);
        thumbTop = (gridH - thumbH) * (scroll / max);
        HudUi.Place(thumbRt, ContentW - 28f - ScrollW, thumbTop, ScrollW, thumbH);
    }

    private void ScrollPalette(float delta)
    {
        scroll += delta;
        ApplyScroll();
    }

    private void DragScroll(Vector2 mouse)
    {
        float max = Mathf.Max(0f, contentH - gridH);
        if (max <= 0f) return;
        float top = CanvasY(mouse) - scrollGrab;
        scroll = max * Mathf.Clamp01(top / Mathf.Max(1f, gridH - thumbH));
        ApplyScroll();
    }

    private void SetCategory(string c)
    {
        if (category == c) return;
        category = c;
        scroll = 0f;
        BuildPalette();
    }

    private void ToggleCategoryMenu()
    {
        var items = new List<PopupItem>();
        int selectedIndex = -1;
        for (int i = 0; i < MapElements.Categories.Count; i++)
        {
            string c = MapElements.Categories[i];
            if (c == category) selectedIndex = i;
            items.Add(new PopupItem { text = c, action = () => SetCategory(c) });
        }
        OpenPopup(canvasW - ContentW + 14f, 247f + 48f, ContentW - 28f, 40f, items, selectedIndex);
    }

    // ------------------------------------------------------------------
    //  Opis pola, podpowiedź, komunikaty
    // ------------------------------------------------------------------

    private RectTransform Pill(string name, Transform parent, Color color, int fontSize, out Text text, out Image fill)
    {
        fill = HudUi.RoundBox(name, parent, color, 17);
        var rt = fill.rectTransform;
        rt.anchorMin = rt.anchorMax = Vector2.zero;
        rt.pivot = Vector2.zero;
        text = HudUi.Label("Text", rt, "", fontSize, HudUi.Cream, TextAnchor.MiddleCenter);
        HudUi.Stretch(text.rectTransform);
        rt.gameObject.SetActive(false);
        return rt;
    }

    private void BuildPills()
    {
        Image unused;
        statusPill = Pill("Status", mainLayer, PillDark, 15, out statusText, out unused);
        hintPill = Pill("Hint", mainLayer, PillDark, 15, out hintText, out unused);

        toastPill = Pill("Toast", tipLayer, HudUi.Green, 17, out toastText, out toastFill);
        toastPill.anchorMin = toastPill.anchorMax = new Vector2(0f, 1f);
        toastPill.pivot = new Vector2(0.5f, 1f);
        toastText.horizontalOverflow = HorizontalWrapMode.Wrap;
        HudUi.Stretch(toastText.rectTransform, 18f, 6f, 18f, 6f);

        tipPill = HudUi.RoundBox("Tip", tipLayer, PillDark, 10).rectTransform;
        tipText = HudUi.Label("Text", tipPill, "", 14, HudUi.Cream, TextAnchor.MiddleCenter);
        HudUi.Stretch(tipText.rectTransform);
        tipPill.gameObject.SetActive(false);
    }

    private void UpdateStatus(bool blocked)
    {
        string s = blocked ? "" : statusNow;
        string h = blocked ? "" : HintNow();
        bool changed = false;
        if (s != statusShown)
        {
            statusShown = s;
            changed = true;
            statusPill.gameObject.SetActive(s.Length > 0);
            if (s.Length > 0)
            {
                statusText.text = s;
                statusW = TextWidth(s, 15) + 28f;
                statusPill.sizeDelta = new Vector2(statusW, 34f);
                statusPill.anchoredPosition = new Vector2(14f, 14f);
            }
        }
        if (h != hintShown)
        {
            hintShown = h;
            changed = true;
            if (h.Length > 0)
            {
                hintText.text = h;
                hintW = TextWidth(h, 15) + 28f;
                hintPill.sizeDelta = new Vector2(hintW, 34f);
            }
        }
        if (!changed) return;
        float x = 14f + (statusShown.Length > 0 ? statusW + 10f : 0f);
        bool show = hintShown.Length > 0 && x + hintW <= barW - 14f;
        hintPill.gameObject.SetActive(show);
        hintPill.anchoredPosition = new Vector2(x, 14f);
    }

    /// <summary>Krótki komunikat u góry mapy (zielony; błędy czerwone i dłużej).</summary>
    private void Toast(string message, bool error = false)
    {
        if (string.IsNullOrEmpty(message)) return;
        if (error) Debug.LogWarning("[Edytor] " + message);
        toastMessage = message;
        toastError = error;
        toastUntil = Time.unscaledTime + (error ? 7f : 2.6f);
        ShowToast();
    }

    private void ShowToast()
    {
        if (toastPill == null || string.IsNullOrEmpty(toastMessage)) return;
        toastFill.color = toastError ? HudUi.HpRed : HudUi.Green;
        toastText.text = toastMessage;
        float maxW = Mathf.Max(300f, barW - 120f);
        float w = Mathf.Min(maxW, TextWidth(toastMessage, 17) + 40f);
        toastPill.sizeDelta = new Vector2(w, 40f);
        float h = Mathf.Max(40f, toastText.preferredHeight + 16f);   // długi komunikat zawija się na kilka linii
        toastPill.sizeDelta = new Vector2(w, h);
        toastPill.anchoredPosition = new Vector2(barW * 0.5f, -(BarH + 14f));
        toastPill.gameObject.SetActive(true);
    }

    private void UpdateToast()
    {
        if (toastPill != null && toastPill.gameObject.activeSelf && Time.unscaledTime >= toastUntil)
            toastPill.gameObject.SetActive(false);
    }

    private void UpdateTip(Vector2 mouse)
    {
        string tip = hovered != null && stroke == Stroke.None ? hovered.tip : null;
        if (string.IsNullOrEmpty(tip))
        {
            if (tipPill.gameObject.activeSelf) tipPill.gameObject.SetActive(false);
            tipShown = null;
            return;
        }
        if (tip != tipShown)
        {
            tipShown = tip;
            tipText.text = tip;
            tipW = TextWidth(tip, 14) + 24f;
        }
        float cx = mouse.x / UiScale, cy = CanvasY(mouse);
        float x = cx - tipW - 14f;
        if (x < 8f) x = Mathf.Max(8f, Mathf.Min(cx + 18f, canvasW - tipW - 8f));
        float y = Mathf.Min(cy + 18f, RefHeight - 38f);
        HudUi.Place(tipPill, x, y, tipW, 30f);
        if (!tipPill.gameObject.activeSelf) tipPill.gameObject.SetActive(true);
    }

    // ------------------------------------------------------------------
    //  Odświeżanie
    // ------------------------------------------------------------------

    private void RefreshAll()
    {
        if (canvasGo == null || model == null) return;
        RefreshBar();
        RefreshTools();
        RefreshPaletteSelection();
        RefreshBottom();
    }

    /// <summary>Koniec klatki: to, co zmienia się samo (stan Cofnij / Ponów, nazwa, opis pola), i minimapa.</summary>
    private void EndFrame(Vector2 mouse, bool blocked)
    {
        if (model.CanUndo != shownCanUndo || model.CanRedo != shownCanRedo || model.UndoLabel != shownUndoLabel ||
            model.RedoLabel != shownRedoLabel || StageTitle(model.Data) != shownName ||
            (MapElements.WorldName(model.Data.world) + " · " + SizeName(model.Size) + (model.Dirty ? " · niezapisane zmiany" : "")) != shownSize)
            RefreshBar();
        if (selected != null && MapModel.CellOf(selected.position) != shownSelectedCell) RefreshBottom();

        UpdateStatus(blocked);
        UpdateToast();
        UpdateTip(mouse);
        if (minimap != null) minimap.Tick(model.Origin, model.Size, cam.transform.position, ViewHalf);
    }

    // ------------------------------------------------------------------
    //  Gdy edytor nie może się uruchomić
    // ------------------------------------------------------------------

    private bool fatal;
    private Hot fatalHot;

    private void Fatal(string message)
    {
        fatal = true;
        ready = false;
        Debug.LogError("[Edytor] " + message);

        if (canvasGo != null) { canvasGo.SetActive(false); Destroy(canvasGo); }
        canvasGo = new GameObject("MapEditorCanvas");
        canvasGo.transform.SetParent(transform, false);
        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 450;
        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, RefHeight);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 1f;
        ApplyScaleNow(scaler);

        var dim = HudUi.Img("Dim", canvasGo.transform, null, HudUi.Hex(0x2a1b10));
        HudUi.Stretch(dim.rectTransform);
        Image fill;
        var box = HudUi.BorderBox("Box", canvasGo.transform, HudUi.Panel, HudUi.Ink, 5, 24, out fill);
        HudUi.Center(box.rectTransform, 900f, 360f);
        var title = HudUi.Label("Title", fill.transform, "Edytor map", 34, HudUi.Ink, TextAnchor.MiddleCenter);
        HudUi.Place(title.rectTransform, 30f, 26f, 830f, 50f);
        var text = HudUi.Label("Text", fill.transform, message, 20, HudUi.Ink, TextAnchor.UpperCenter, false);
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        HudUi.Place(text.rectTransform, 40f, 100f, 810f, 130f);

        mainHots.Clear();
        buildList = mainHots;
        fatalHot = Button("Menu", fill.transform, 315f, 262f, 260f, 56f, "Menu główne", 22, HudUi.Orange, HudUi.Ink, LeaveAfterFatal, null, 16);
    }

    private void UpdateFatal()
    {
        if (fatalHot == null) return;
        Vector2 mouse = Input.mousePosition;
        bool over = PointIn(fatalHot.rt, mouse);
        SetHover(over ? fatalHot : null);
        if ((over && Input.GetMouseButtonDown(0)) || Input.GetKeyDown(KeyCode.Escape)) LeaveAfterFatal();
    }

    private void LeaveAfterFatal()
    {
        if (leaving || !Application.CanStreamedLevelBeLoaded(MainMenu.SceneName)) return;
        leaving = true;
        SceneManager.LoadScene(MainMenu.SceneName);
    }
}
