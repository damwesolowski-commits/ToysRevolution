using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// EDYTOR MAP – listy rozwijane i okna: menu „Plik”, nowa mapa, otwieranie etapu, zapis pod nazwą, rozmiar mapy,
/// pytanie o niezapisane zmiany. Okno jest budowane od nowa po każdej zmianie w nim (dialogDirty) – dzięki temu
/// nie trzeba osobno odświeżać każdego napisu. Pola tekstowe obsługują klawiaturę same (jak okno zapisu gry).
/// </summary>
public sealed partial class MapEditor
{
    // ------------------------------------------------------------------
    //  Lista rozwijana (menu „Plik”, kategorie palety)
    // ------------------------------------------------------------------

    private sealed class PopupItem
    {
        public string text, hint;
        public Action action;
        public int check;        // pole wyboru przed napisem: 0 = brak, 1 = puste, 2 = zaznaczone
        public string icon;      // ikona na początku wiersza (np. strzałka kierunku)
        public bool keepOpen;    // klik nie zamyka listy (wybór kilku pozycji)
    }

    private GameObject popupRoot;
    private readonly List<Hot> popupHots = new List<Hot>();

    private void OpenPopup(float x, float y, float w, float rowH, List<PopupItem> items, int selectedIndex)
    {
        ClosePopup();
        EndStroke(false);

        var rootRt = HudUi.Node("Popup", popupLayer);
        HudUi.Stretch(rootRt);
        popupRoot = rootRt.gameObject;

        float h = items.Count * rowH + 12f;
        y = Mathf.Max(8f, Mathf.Min(y, RefHeight - 14f - h));   // długa lista (np. bronie) nie wychodzi poza ekran
        var shadow = HudUi.RoundBox("Shadow", rootRt, new Color(0f, 0f, 0f, 0.25f), 12);
        HudUi.Place(shadow, x, y + 6f, w, h);
        Image fill;
        var box = HudUi.BorderBox("Box", rootRt, HudUi.Cream, HudUi.Ink, 3, 12, out fill);
        HudUi.Place(box, x, y, w, h);

        var before = buildList;
        buildList = popupHots;
        for (int i = 0; i < items.Count; i++)
        {
            var it = items[i];
            bool on = i == selectedIndex;
            var row = HudUi.RoundBox("Row", box.transform, on ? HudUi.Ink : Color.clear, 8);
            HudUi.Place(row, 6f, 6f + i * rowH, w - 12f, rowH - 2f);
            var t = HudUi.Label("Text", row.transform, it.text, 16, on ? HudUi.Cream : HudUi.Ink);
            HudUi.Stretch(t.rectTransform, it.check != 0 || it.icon != null ? 44f : 12f, 0f, 12f, 0f);
            if (it.icon != null)
            {
                var ic = HudUi.Img("Icon", row.transform, HudUi.Icon(it.icon, 2.8f), on ? HudUi.Cream : HudUi.Ink);
                HudUi.Place(ic, 12f, (rowH - 2f - 24f) / 2f, 24f, 24f);
            }
            if (it.check != 0)
            {
                Image boxFill;
                var cb = HudUi.BorderBox("Check", row.transform, it.check == 2 ? HudUi.Ink : HudUi.Cream, HudUi.Ink, 2, 5, out boxFill);
                HudUi.Place(cb, 12f, (rowH - 2f - 22f) / 2f, 22f, 22f);
                if (it.check == 2)
                {
                    var mark = HudUi.Img("Mark", cb.transform, HudUi.Icon("check", 3f), HudUi.Cream);
                    HudUi.Center(mark.rectTransform, 16f, 16f);
                }
            }
            if (!string.IsNullOrEmpty(it.hint))
            {
                var hint = HudUi.Label("Hint", row.transform, it.hint, 13, on ? HudUi.Panel : HudUi.LabelBrown, TextAnchor.MiddleRight, false);
                HudUi.Stretch(hint.rectTransform, 12f, 0f, 12f, 0f);
            }
            var action = it.action;
            bool keep = it.keepOpen;
            var hot = AddHot(row.rectTransform, () => { if (!keep) ClosePopup(); if (action != null) action(); }, row, on ? HudUi.Ink : Color.clear);
            hot.hover = on ? HudUi.LabelBrown : HudUi.Hex(0xc2a077, 0.6f);
        }
        buildList = before;
    }

    private void ClosePopup()
    {
        if (popupRoot != null) { popupRoot.SetActive(false); Destroy(popupRoot); }
        popupRoot = null;
        popupHots.Clear();
        SetHover(null);
    }

    private void UpdatePopup(Vector2 mouse)
    {
        if (Input.GetKeyDown(KeyCode.Escape)) { ClosePopup(); return; }
        Hot hot = HotIn(popupHots, mouse);
        SetHover(hot);
        if (Input.GetMouseButtonDown(0))
        {
            if (hot != null && hot.click != null) hot.click();
            else ClosePopup();   // klik poza listą tylko ją zamyka
        }
        else if (Input.GetMouseButtonDown(1) || Input.GetMouseButtonDown(2)) ClosePopup();
    }

    private void ToggleFileMenu()
    {
        var items = new List<PopupItem>
        {
            new PopupItem { text = "Nowa mapa…", action = OpenNewMapDialog },
            new PopupItem { text = "Otwórz…", action = OpenOpenDialog },
            new PopupItem { text = "Zapisz", hint = "Ctrl+S", action = Save },
            new PopupItem { text = "Zapisz jako…", action = () => OpenSaveAsDialog(null) },
            new PopupItem { text = "Zapisz w kampanii…", action = OpenCampaignDialog },
            new PopupItem { text = "Ustawienia etapu…", action = OpenStageDialog },
            new PopupItem { text = "Rozmiar mapy…", action = OpenResizeDialog },
            new PopupItem { text = "Cele i uwagi…", action = OpenNotesDialog },
            new PopupItem { text = "Wyjdź do menu", action = () => ConfirmUnsaved(ExitToMenu) },
        };
        OpenPopup(fileX, BarH - 8f, 290f, 42f, items, -1);
    }

    // ------------------------------------------------------------------
    //  Okna – wspólne
    // ------------------------------------------------------------------

    private sealed class Field
    {
        public Text text;
        public string value;
        public bool digits;
        public int max;
        public Action<string> set;
    }

    private Action dialogBuilder;
    private bool dialogDirty;
    private GameObject dialogRoot;
    private readonly List<Hot> dialogHots = new List<Hot>();
    private readonly Dictionary<string, Field> fields = new Dictionary<string, Field>();
    private string focusId;
    private bool focusFresh;          // pole dopiero co kliknięte: pierwsza litera zastępuje całą zawartość
    private Action dialogEnter, dialogEscape;

    // stan okien
    private string dlgName = "";
    private int dlgWorld, dlgW = 40, dlgH = 40, dlgGrowX = 1, dlgGrowY = -1;
    // dozwolony zakres rozmiaru w otwartym oknie (mapa wczytana z pliku może być większa albo mniejsza niż zwykły zakres)
    private int dlgMinW = MinMapSize, dlgMinH = MinMapSize, dlgMaxW = MaxMapSize, dlgMaxH = MaxMapSize;
    private string dlgWText = "40", dlgHText = "40";
    private Action dlgThen;
    private string dlgStatus;
    private bool dlgStatusError, dlgOverwrite;
    private List<FileEntry> dlgFiles;
    private int dlgPage;

    private void ShowDialog(Action builder, string focus = null)
    {
        EndStroke(false);
        ClosePopup();
        dialogBuilder = builder;
        focusId = focus;
        focusFresh = focus != null;
        dialogDirty = true;
    }

    private void CloseDialog()
    {
        dialogBuilder = null;
        if (dialogRoot != null) { dialogRoot.SetActive(false); Destroy(dialogRoot); }
        dialogRoot = null;
        dialogHots.Clear();
        fields.Clear();
        focusId = null;
        dialogEnter = null;
        dialogEscape = null;
        SetHover(null);
    }

    private void RebuildDialog()
    {
        dialogDirty = false;
        if (dialogRoot != null) { dialogRoot.SetActive(false); Destroy(dialogRoot); }
        dialogHots.Clear();
        fields.Clear();
        SetHover(null);
        dialogEnter = null;
        dialogEscape = CloseDialog;

        var rt = HudUi.Node("Dialog", dialogLayer);
        HudUi.Stretch(rt);
        dialogRoot = rt.gameObject;
        var dim = HudUi.Img("Dim", rt, null, new Color(0f, 0f, 0f, 0.55f));
        HudUi.Stretch(dim.rectTransform);

        var before = buildList;
        buildList = dialogHots;
        try
        {
            var b = dialogBuilder;
            if (b != null) b();
        }
        finally { buildList = before; }
    }

    private void UpdateDialog(Vector2 mouse)
    {
        if (dialogDirty) RebuildDialog();
        HandleTyping();

        if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
        {
            var a = dialogEnter;
            if (a != null) a();
        }
        else if (Input.GetKeyDown(KeyCode.Escape))
        {
            var a = dialogEscape;
            if (a != null) a();
        }
        if (dialogBuilder == null || leaving) return;
        if (dialogDirty) RebuildDialog();

        Hot hot = HotIn(dialogHots, mouse);
        SetHover(hot);
        if (Input.GetMouseButtonDown(0))
        {
            if (hot != null)
            {
                if (hot.enabled && hot.click != null) hot.click();
            }
            else if (focusId != null)
            {
                focusId = null;
                dialogDirty = true;
            }
        }
        if (dialogBuilder == null || leaving) return;

        // migający kursor w aktywnym polu
        Field f;
        if (!dialogDirty && focusId != null && fields.TryGetValue(focusId, out f) && f.text != null)
        {
            bool caret = !focusFresh && (int)(Time.unscaledTime * 2f) % 2 == 0;
            f.text.text = f.value + (caret ? "|" : "");
        }
    }

    private void HandleTyping()
    {
        Field f;
        if (focusId == null || !fields.TryGetValue(focusId, out f)) return;
        string input = Input.inputString;
        if (string.IsNullOrEmpty(input)) return;

        string v = f.value;
        bool changed = false;
        foreach (char ch in input)
        {
            if (ch == '\b')
            {
                if (focusFresh) { v = ""; focusFresh = false; changed = true; }
                else if (v.Length > 0) { v = v.Substring(0, v.Length - 1); changed = true; }
            }
            else if (char.IsControl(ch)) continue;
            else if (f.digits && !char.IsDigit(ch)) continue;
            else
            {
                if (focusFresh) { v = ""; focusFresh = false; changed = true; }
                if (v.Length < f.max) { v += ch; changed = true; }
            }
        }
        if (!changed) return;
        f.value = v;
        if (f.set != null) f.set(v);
        dialogDirty = true;
    }

    private void Focus(string id)
    {
        if (focusId == id) focusFresh = false;   // drugi klik: dopisywanie na końcu
        else
        {
            focusId = id;
            focusFresh = true;
            if (id == "w") dlgWText = dlgW.ToString();
            if (id == "h") dlgHText = dlgH.ToString();
        }
        dialogDirty = true;
    }

    /// <summary>Ramka okna z tytułem; zwraca jego wnętrze (pozycje dzieci liczone od lewego górnego rogu).</summary>
    private RectTransform DialogBox(string title, float w, float h)
    {
        Image fill;
        var box = HudUi.BorderBox("Box", dialogRoot.transform, HudUi.Panel, HudUi.Ink, 5, 24, out fill);
        HudUi.Center(box.rectTransform, w, h);
        var t = HudUi.Label("Title", fill.transform, title, 30, HudUi.Ink);
        HudUi.Place(t.rectTransform, 28f, 20f, w - 66f, 40f);
        return fill.rectTransform;
    }

    private static Text RowLabel(Transform parent, string text, float x, float y, float w = 190f)
    {
        var t = HudUi.Label("Label", parent, text, 17, HudUi.Ink);
        HudUi.Place(t.rectTransform, x, y, w, 44f);
        return t;
    }

    private static Text Paragraph(Transform parent, string text, float x, float y, float w, float h, int size, Color color)
    {
        var t = HudUi.Label("Paragraph", parent, text, size, color, TextAnchor.UpperLeft, false);
        t.horizontalOverflow = HorizontalWrapMode.Wrap;
        t.verticalOverflow = VerticalWrapMode.Truncate;
        HudUi.Place(t.rectTransform, x, y, w, h);
        return t;
    }

    /// <summary>Przycisk okna: style 0 – zwykły, 1 – główny (niebieski), 2 – zielony, 3 – czerwony.</summary>
    private Hot DialogButton(Transform parent, float x, float y, float w, string text, int style, Action click)
    {
        Color fill = style == 1 ? SelectBlue : style == 2 ? TestGreen : style == 3 ? HudUi.HpRed : HudUi.Cream;
        Color ink = style == 0 ? HudUi.Ink : Color.white;
        return Button("Button", parent, x, y, w, 52f, text, 18, fill, ink, click, null, 14);
    }

    private void Chip(Transform parent, float x, float y, float w, float h, string text, bool on, Action click, int fontSize = 15)
    {
        var hot = Button("Chip", parent, x, y, w, h, text, fontSize, on ? HudUi.Ink : HudUi.Cream, on ? HudUi.Cream : HudUi.Ink, click);
        if (on) hot.hover = HudUi.LabelBrown;
    }

    private void TextField(Transform parent, string id, float x, float y, float w, float h, string value, bool digits, int max, Action<string> set)
    {
        bool focused = focusId == id;
        Color back = focused && focusFresh ? HudUi.Hex(0xcfe3f5) : Color.white;
        Image fill;
        var box = HudUi.BorderBox("Field", parent, back, focused ? SelectBlue : HudUi.Ink, 3, 12, out fill);
        HudUi.Place(box, x, y, w, h);
        var t = HudUi.Label("Text", box.transform, value ?? "", 20, HudUi.Ink, digits ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft);
        HudUi.Stretch(t.rectTransform, digits ? 4f : 14f, 0f, digits ? 4f : 14f, 0f);
        string fid = id;
        var hot = AddHot(box.rectTransform, () => Focus(fid), fill, back);
        hot.hover = back;
        fields[id] = new Field { text = t, value = value ?? "", digits = digits, max = max, set = set };
    }

    private static int StepSize
    {
        get { return Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) ? 5 : 1; }
    }

    // ------------------------------------------------------------------
    //  Rozmiar: wspólne dla „Nowa mapa” i „Rozmiar mapy”
    // ------------------------------------------------------------------

    private void SetDialogSize(int w, int h)
    {
        dlgW = Mathf.Clamp(w, dlgMinW, dlgMaxW);
        dlgH = Mathf.Clamp(h, dlgMinH, dlgMaxH);
        dlgWText = dlgW.ToString();
        dlgHText = dlgH.ToString();
        if (focusId == "w" || focusId == "h") focusId = null;
        dialogDirty = true;
    }

    private void TypeSize(bool width, string text)
    {
        if (width) dlgWText = text; else dlgHText = text;
        int n;
        if (!int.TryParse(text, out n)) return;
        if (width) dlgW = Mathf.Clamp(n, dlgMinW, dlgMaxW);
        else dlgH = Mathf.Clamp(n, dlgMinH, dlgMaxH);
    }

    /// <summary>Cztery rozmiary z GDD i rząd z własną szerokością i wysokością. Zajmuje 100 jednostek wysokości.</summary>
    private void SizeControls(RectTransform c, float x, float y, float width)
    {
        float cw = Mathf.Floor((width - 3f * 6f) / 4f);
        for (int i = 0; i < PresetSizes.Length; i++)
        {
            int s = PresetSizes[i];
            Chip(c, x + i * (cw + 6f), y, cw, 44f, PresetNames[i] + " " + s + "×" + s, dlgW == s && dlgH == s, () => SetDialogSize(s, s), 14);
        }

        y += 56f;
        RowLabel(c, "Szerokość", x, y, 90f);
        Stepper(c, x + 90f, y, "w", focusId == "w" ? dlgWText : dlgW.ToString(), d => SetDialogSize(dlgW + d, dlgH), v => TypeSize(true, v));
        float x2 = x + 90f + 152f + 18f;
        RowLabel(c, "Wysokość", x2, y, 86f);
        Stepper(c, x2 + 86f, y, "h", focusId == "h" ? dlgHText : dlgH.ToString(), d => SetDialogSize(dlgW, dlgH + d), v => TypeSize(false, v));
    }

    private void Stepper(Transform parent, float x, float y, string id, string shown, Action<int> change, Action<string> typed)
    {
        Button("Minus", parent, x, y, 40f, 44f, "–", 22, HudUi.Cream, HudUi.Ink, () => change(-StepSize));
        TextField(parent, id, x + 44f, y, 64f, 44f, shown, true, 3, typed);
        Button("Plus", parent, x + 112f, y, 40f, 44f, "+", 22, HudUi.Cream, HudUi.Ink, () => change(StepSize));
    }

    // ------------------------------------------------------------------
    //  Nowa mapa
    // ------------------------------------------------------------------

    private void OpenNewMapDialog()
    {
        dlgName = "Nowy etap";
        dlgWorld = model != null ? Mathf.Clamp(model.Data.world, 0, MapElements.WorldCount - 1) : 0;
        dlgMinW = dlgMinH = MinMapSize;
        dlgMaxW = dlgMaxH = MaxMapSize;
        SetDialogSize(40, 40);
        ShowDialog(BuildNewMap, "name");
    }

    private void BuildNewMap()
    {
        const float W = 790f, H = 590f;
        var c = DialogBox("Nowa mapa", W, H);
        const float lx = 28f, fx = 230f, fw = W - 10f - 28f - fx;
        float y = 88f;

        RowLabel(c, "Nazwa etapu", lx, y);
        TextField(c, "name", fx, y, fw, 44f, dlgName, false, 40, v => dlgName = v);
        y += 62f;

        RowLabel(c, "Kraina", lx, y);
        int worlds = MapElements.WorldCount;
        Button("Prev", c, fx, y, 44f, 44f, null, 16, HudUi.Cream, HudUi.Ink, () => { dlgWorld = (dlgWorld + worlds - 1) % worlds; dialogDirty = true; }, "left");
        Image worldFill;
        var worldBox = HudUi.BorderBox("World", c, Color.white, HudUi.Ink, 3, 12, out worldFill);
        HudUi.Place(worldBox, fx + 50f, y, fw - 100f, 44f);
        var worldText = HudUi.Label("Text", worldBox.transform, (dlgWorld + 1) + ". " + MapElements.WorldName(dlgWorld), 20, HudUi.Ink, TextAnchor.MiddleCenter);
        HudUi.Stretch(worldText.rectTransform);
        Button("Next", c, fx + fw - 44f, y, 44f, 44f, null, 16, HudUi.Cream, HudUi.Ink, () => { dlgWorld = (dlgWorld + 1) % worlds; dialogDirty = true; }, "right");
        y += 62f;

        RowLabel(c, "Rozmiar", lx, y);
        SizeControls(c, fx, y, fw);
        y += 100f + 22f;

        Paragraph(c, "Własny rozmiar: od " + MinMapSize + " do " + MaxMapSize + " pól w każdą stronę. Cała mapa zostanie wyłożona podłogą krainy. " +
                     "Rozmiar można potem zmienić (Plik → Rozmiar mapy), krainy nie. " +
                     "Na razie każda kraina ma podłogę lasu – własne kafelki krain dojdą razem z ich grafikami.",
            lx, y, W - 10f - 56f, 70f, 15, HudUi.LabelBrown);

        float by = H - 10f - 26f - 52f;
        DialogButton(c, lx, by, 170f, "Anuluj", 0, CloseDialog);
        DialogButton(c, lx + 182f, by, 250f, "Otwórz zapisany etap…", 0, OpenOpenDialog);
        DialogButton(c, W - 10f - 28f - 250f, by, 250f, "Utwórz mapę", 2, ConfirmNewMap);
        dialogEnter = ConfirmNewMap;
    }

    private void ConfirmNewMap()
    {
        string name = (dlgName ?? "").Trim();
        if (name.Length == 0) name = "Nowy etap";
        int world = dlgWorld, w = dlgW, h = dlgH;
        CloseDialog();
        ConfirmUnsaved(() => CreateNew(name, world, w, h));
    }

    // ------------------------------------------------------------------
    //  Niezapisane zmiany
    // ------------------------------------------------------------------

    /// <summary>Robi „then” od razu albo – gdy etap ma niezapisane zmiany – najpierw pyta, co z nimi zrobić.</summary>
    private void ConfirmUnsaved(Action then)
    {
        if (model == null || !model.Dirty) { then(); return; }
        dlgThen = then;
        ShowDialog(BuildUnsaved);
    }

    private void BuildUnsaved()
    {
        const float W = 790f, H = 310f;
        var c = DialogBox("Niezapisane zmiany", W, H);
        Paragraph(c, "Etap „" + StageTitle(model.Data) + "” ma zmiany, których jeszcze nie zapisano. Co z nimi zrobić?",
            28f, 84f, W - 66f, 80f, 19, HudUi.Ink);

        float by = H - 10f - 26f - 52f;
        DialogButton(c, 28f, by, 180f, "Anuluj", 0, CloseDialog);
        DialogButton(c, W - 10f - 28f - 220f - 12f - 220f, by, 220f, "Nie zapisuj", 0, () =>
        {
            var then = dlgThen;
            CloseDialog();
            if (then != null) then();
        });
        DialogButton(c, W - 10f - 28f - 220f, by, 220f, "Zapisz", 1, SaveThenContinue);
        dialogEnter = SaveThenContinue;
    }

    private void SaveThenContinue()
    {
        var then = dlgThen;
        CloseDialog();
        if (!CanOverwrite(model.FileRef)) { OpenSaveAsDialog(then); return; }
        if (SaveTo(model.FileRef) && then != null) then();
    }

    // ------------------------------------------------------------------
    //  Zapisz jako
    // ------------------------------------------------------------------

    private void OpenSaveAsDialog(Action then)
    {
        dlgName = string.IsNullOrEmpty(model.Data.name) ? "Nowy etap" : model.Data.name;
        dlgThen = then;
        dlgStatus = null;
        dlgStatusError = false;
        dlgOverwrite = false;
        ShowDialog(BuildSaveAs, "save");
    }

    private void BuildSaveAs()
    {
        const float W = 790f, H = 350f;
        var c = DialogBox("Zapisz etap jako", W, H);
        const float lx = 28f, fx = 230f, fw = W - 10f - 28f - fx;

        RowLabel(c, "Nazwa etapu", lx, 88f);
        TextField(c, "save", fx, 88f, fw, 44f, dlgName, false, 40, v => { dlgName = v; dlgOverwrite = false; dlgStatus = null; });

        string status = dlgStatus ?? "Etap trafi do folderu „Moje etapy” na tym komputerze (obok zapisów gry). Znajdziesz go potem w Plik → Otwórz.";
        Paragraph(c, status, lx, 150f, W - 66f, 70f, 15, dlgStatus != null && dlgStatusError ? HudUi.HpRed : HudUi.LabelBrown);

        float by = H - 10f - 26f - 52f;
        DialogButton(c, lx, by, 200f, "Anuluj", 0, CloseDialog);
        DialogButton(c, W - 10f - 28f - 240f, by, 240f, dlgOverwrite ? "Nadpisz" : "Zapisz", dlgOverwrite ? 3 : 1, DoSaveAs);
        dialogEnter = DoSaveAs;
    }

    private void DoSaveAs()
    {
        string name = (dlgName ?? "").Trim();
        string file = FileNameFor(name);
        string target = StageFiles.UserPrefix + file;
        if (file.Length == 0 || StageFiles.PathOf(target) == null)
        {
            dlgStatus = "Wpisz nazwę etapu (litery, cyfry, spacje).";
            dlgStatusError = true;
            dialogDirty = true;
            return;
        }
        if (!dlgOverwrite && target != model.FileRef && StageFiles.Exists(target))
        {
            dlgOverwrite = true;
            dlgStatus = "Etap „" + file + "” już istnieje. Kliknij „Nadpisz”, żeby go zastąpić, albo zmień nazwę.";
            dlgStatusError = true;
            dialogDirty = true;
            return;
        }

        string oldName = model.Data.name;
        model.Data.name = name;
        if (!SaveTo(target))
        {
            model.Data.name = oldName;
            dlgStatus = "Nie udało się zapisać pliku etapu – szczegóły w komunikacie u góry ekranu.";
            dlgStatusError = true;
            dialogDirty = true;
            return;
        }
        var then = dlgThen;
        CloseDialog();
        if (then != null) then();
    }

    // ------------------------------------------------------------------
    //  Otwórz
    // ------------------------------------------------------------------

    private sealed class FileEntry
    {
        public string stageRef, title, group;
        public Vector2Int size;
        public DateTime time;
        public int order;
    }

    private void OpenOpenDialog()
    {
        dlgFiles = ListStageFiles();
        dlgPage = 0;
        ShowDialog(BuildOpen);
    }

    private void BuildOpen()
    {
        const float W = 900f, H = 760f;
        const int PerPage = 7;
        var c = DialogBox("Otwórz etap", W, H);
        var files = dlgFiles ?? new List<FileEntry>();
        int pages = Mathf.Max(1, (files.Count + PerPage - 1) / PerPage);
        dlgPage = Mathf.Clamp(dlgPage, 0, pages - 1);

        if (files.Count == 0)
        {
            Paragraph(c, "Nie ma jeszcze żadnych zapisanych etapów. Zapisz bieżącą mapę (Plik → Zapisz), a pojawi się na tej liście.",
                28f, 100f, W - 66f, 90f, 19, HudUi.Ink);
        }

        float y = 82f;
        for (int i = dlgPage * PerPage; i < files.Count && i < (dlgPage + 1) * PerPage; i++)
        {
            var f = files[i];
            bool current = f.stageRef == model.FileRef;
            Image fill;
            var row = HudUi.BorderBox("File", c, HudUi.Cream, current ? SelectBlue : HudUi.Ink, 3, 14, out fill);
            HudUi.Place(row, 28f, y, W - 66f, 68f);
            var title = HudUi.Label("Title", row.transform, "", 19, HudUi.Ink);
            HudUi.Place(title.rectTransform, 18f, 8f, W - 66f - 36f, 28f);
            FitText(title, f.title, W - 66f - 36f);
            string info = f.group + (f.size.x > 0 ? " · " + f.size.x + "×" + f.size.y : "") + " · " + f.time.ToString("dd.MM.yyyy HH:mm") +
                          (current ? " · otwarty teraz" : "");
            var sub = HudUi.Label("Sub", row.transform, info, 14, HudUi.LabelBrown, TextAnchor.MiddleLeft, false);
            HudUi.Place(sub.rectTransform, 18f, 36f, W - 66f - 36f, 22f);
            string stageRef = f.stageRef;
            AddHot(row.rectTransform, () => ChooseFile(stageRef), fill, HudUi.Cream);
            y += 76f;
        }

        float by = H - 10f - 26f - 52f;
        DialogButton(c, 28f, by, 200f, "Anuluj", 0, CloseDialog);
        if (pages > 1)
        {
            float px = W - 10f - 28f - 52f - 110f - 52f;
            var prev = Button("PrevPage", c, px, by, 52f, 52f, null, 16, HudUi.Cream, HudUi.Ink, () => { dlgPage--; dialogDirty = true; }, "left", 14);
            if (dlgPage <= 0) SetEnabled(prev, false);
            var label = HudUi.Label("Page", c, (dlgPage + 1) + " / " + pages, 18, HudUi.Ink, TextAnchor.MiddleCenter);
            HudUi.Place(label.rectTransform, px + 52f, by, 110f, 52f);
            var next = Button("NextPage", c, px + 162f, by, 52f, 52f, null, 16, HudUi.Cream, HudUi.Ink, () => { dlgPage++; dialogDirty = true; }, "right", 14);
            if (dlgPage >= pages - 1) SetEnabled(next, false);
        }
    }

    private void ChooseFile(string stageRef)
    {
        CloseDialog();
        ConfirmUnsaved(() => OpenRef(stageRef));
    }

    private static List<FileEntry> ListStageFiles()
    {
        var list = new List<FileEntry>();
        AddFolder(list, StageFiles.UserFolder, StageFiles.UserPrefix, false, "Moje etapy", 0);
        AddFolder(list, StageFiles.CampaignFolder, StageFiles.CampaignPrefix, false, "Kampania", 1);
        if (Application.isEditor)   // przy pracy w Unity: także etapy wyeksportowane ze scen
            AddFolder(list, Path.Combine(StageFiles.ProjectFolder, "StageExports"), StageFiles.FilePrefix + "StageExports/", true, "Eksport ze sceny", 2);
        list.Sort((a, b) =>
        {
            int g = a.order.CompareTo(b.order);
            return g != 0 ? g : b.time.CompareTo(a.time);
        });
        return list;
    }

    private static void AddFolder(List<FileEntry> list, string folder, string prefix, bool withExtension, string group, int order)
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            foreach (string path in Directory.GetFiles(folder, "*" + StageFiles.Extension))
            {
                string file = Path.GetFileNameWithoutExtension(path);
                var e = new FileEntry { group = group, order = order };
                if (file.StartsWith("_", StringComparison.Ordinal))
                {
                    if (file != MapEditorSession.TestName) continue;
                    e.group = "Kopia robocza sprzed ostatniego testu";
                    e.order = 3;
                }
                e.stageRef = prefix + (withExtension ? Path.GetFileName(path) : file);
                string name;
                ReadHeader(path, out name, out e.size);
                e.title = string.IsNullOrEmpty(name) ? file : name;
                if (!string.IsNullOrEmpty(name) && FileNameFor(name) != file && e.order != 3) e.title += "  (" + file + ")";
                e.time = File.GetLastWriteTime(path);
                list.Add(e);
            }
        }
        catch (Exception ex) { Debug.LogWarning("[Edytor] Nie udało się przejrzeć folderu " + folder + ": " + ex.Message); }
    }

    /// <summary>Nazwa i rozmiar etapu z początku pliku (bez czytania całości).</summary>
    private static void ReadHeader(string path, out string name, out Vector2Int size)
    {
        name = null;
        size = Vector2Int.zero;
        try
        {
            string head;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                var buf = new byte[1500];
                int n = fs.Read(buf, 0, buf.Length);
                head = Encoding.UTF8.GetString(buf, 0, n);
            }
            var m = Regex.Match(head, "\"name\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            if (m.Success) name = Unescape(m.Groups[1].Value);
            m = Regex.Match(head, "\"size\"\\s*:\\s*\\[\\s*(\\d+)\\s*,\\s*(\\d+)\\s*\\]");
            if (m.Success) size = new Vector2Int(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value));
        }
        catch (Exception) { }
    }

    private static string Unescape(string s)
    {
        if (s.IndexOf('\\') < 0) return s;
        var sb = new StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            char ch = s[i];
            if (ch != '\\' || i + 1 >= s.Length) { sb.Append(ch); continue; }
            char n = s[++i];
            if (n == 'n') sb.Append(' ');
            else if (n == 't') sb.Append(' ');
            else if (n == 'u' && i + 4 < s.Length)
            {
                int code;
                if (int.TryParse(s.Substring(i + 1, 4), System.Globalization.NumberStyles.HexNumber, null, out code)) sb.Append((char)code);
                i += 4;
            }
            else sb.Append(n);
        }
        return sb.ToString();
    }

    // ------------------------------------------------------------------
    //  Rozmiar mapy
    // ------------------------------------------------------------------

    private void OpenResizeDialog()
    {
        // etap wyeksportowany ze sceny bywa większy niż zwykły zakres (np. 114×50) – jego obecny rozmiar też jest dozwolony
        dlgMinW = Mathf.Min(MinMapSize, model.Size.x);
        dlgMinH = Mathf.Min(MinMapSize, model.Size.y);
        dlgMaxW = Mathf.Max(MaxMapSize, model.Size.x);
        dlgMaxH = Mathf.Max(MaxMapSize, model.Size.y);
        SetDialogSize(model.Size.x, model.Size.y);
        dlgGrowX = 1;    // domyślnie: mapa rośnie w prawo i w dół (lewy górny róg zostaje na miejscu)
        dlgGrowY = -1;
        ShowDialog(BuildResize);
    }

    private void BuildResize()
    {
        const float W = 790f, H = 760f;
        var c = DialogBox("Rozmiar mapy", W, H);
        const float lx = 28f, cw = W - 10f - 56f;
        var oldSize = model.Size;
        var oldOrigin = model.Origin;
        var newSize = new Vector2Int(dlgW, dlgH);
        var newOrigin = MapModel.ResizedOrigin(oldOrigin, oldSize, newSize, dlgGrowX, dlgGrowY);
        bool same = newSize == oldSize;

        Paragraph(c, "Teraz: " + oldSize.x + "×" + oldSize.y + " pól. Własny rozmiar: od " + MinMapSize + " do " + MaxMapSize +
                     " pól w każdą stronę. Nowe pola dostaną podłogę krainy.", lx, 66f, cw, 24f, 15, HudUi.LabelBrown);
        SizeControls(c, lx, 102f, cw);

        // strona, po której mapa rośnie albo się kurczy
        var cap = HudUi.Label("Caption", c, "W KTÓRĄ STRONĘ MAPA MA ROSNĄĆ ALBO SIĘ KURCZYĆ", 12, HudUi.LabelBrown);
        HudUi.Place(cap.rectTransform, lx, 222f, cw, 18f);
        const float gy0 = 248f, cell = 50f, cgap = 6f;
        for (int r = 0; r < 3; r++)
            for (int k = 0; k < 3; k++)
            {
                int gx = k - 1, gy = 1 - r;
                bool on = dlgGrowX == gx && dlgGrowY == gy;
                var hot = Button("Dir", c, lx + k * (cell + cgap), gy0 + r * (cell + cgap), cell, cell, null, 16,
                    on ? HudUi.Ink : HudUi.Cream, on ? HudUi.Cream : HudUi.Ink, () => { dlgGrowX = gx; dlgGrowY = gy; dialogDirty = true; },
                    gx == 0 && gy == 0 ? null : "arrow");
                if (on) hot.hover = HudUi.LabelBrown;
                if (hot.icon != null) hot.icon.rectTransform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(gy, gx) * Mathf.Rad2Deg);
                else
                {
                    var dot = HudUi.Img("Dot", hot.rt, HudUi.Circle, on ? HudUi.Cream : HudUi.Ink);
                    HudUi.Center(dot.rectTransform, 12f, 12f);
                }
            }
        float gridSize = 3f * cell + 2f * cgap;
        string side = dlgGrowX == 0 && dlgGrowY == 0 ? "po równo z każdej strony"
                    : (dlgGrowY > 0 ? "u góry" : dlgGrowY < 0 ? "na dole" : "") +
                      (dlgGrowX != 0 && dlgGrowY != 0 ? " i " : "") +
                      (dlgGrowX > 0 ? "po prawej" : dlgGrowX < 0 ? "po lewej" : "");
        Paragraph(c, "Pola przybywają albo znikają: " + side + ".", lx, gy0 + gridSize + 8f, 300f, 44f, 14, HudUi.LabelBrown);

        // podgląd: stara mapa (brąz) i nowa (niebieska ramka)
        float px = lx + gridSize + 24f, pw = cw - gridSize - 24f, ph = gridSize;
        Image prevFill;
        var prevBox = HudUi.BorderBox("Preview", c, HudUi.Cream, HudUi.Ink, 3, 12, out prevFill);
        HudUi.Place(prevBox, px, gy0, pw, ph);
        int ux0 = Mathf.Min(oldOrigin.x, newOrigin.x), uy0 = Mathf.Min(oldOrigin.y, newOrigin.y);
        int ux1 = Mathf.Max(oldOrigin.x + oldSize.x, newOrigin.x + newSize.x), uy1 = Mathf.Max(oldOrigin.y + oldSize.y, newOrigin.y + newSize.y);
        const float pad = 14f;
        float s = Mathf.Min((pw - 2f * pad) / Mathf.Max(1, ux1 - ux0), (ph - 2f * pad) / Mathf.Max(1, uy1 - uy0));
        float offX = (pw - (ux1 - ux0) * s) * 0.5f, offY = (ph - (uy1 - uy0) * s) * 0.5f;
        var oldImg = HudUi.Img("Old", prevBox.transform, null, HudUi.PanelDark);
        HudUi.Place(oldImg, offX + (oldOrigin.x - ux0) * s, offY + (uy1 - oldOrigin.y - oldSize.y) * s, oldSize.x * s, oldSize.y * s);
        var newImg = HudUi.Img("NewFill", prevBox.transform, null, new Color(SelectBlue.r, SelectBlue.g, SelectBlue.b, 0.16f));
        HudUi.Place(newImg, offX + (newOrigin.x - ux0) * s, offY + (uy1 - newOrigin.y - newSize.y) * s, newSize.x * s, newSize.y * s);
        var newFrame = HudUi.Frame("NewFrame", prevBox.transform, SelectBlue, 3, 2);
        HudUi.Place(newFrame, offX + (newOrigin.x - ux0) * s, offY + (uy1 - newOrigin.y - newSize.y) * s, newSize.x * s, newSize.y * s);

        // co wypadnie
        var lost = same ? new List<StageObject>() : model.ObjectsOutside(newOrigin, newSize);
        int lostHidden = 0;
        if (!same)
            foreach (var hdn in model.Data.hidden)
                if (!MapModel.Inside(hdn.cell, newOrigin, newSize)) lostHidden++;
        bool shrinks = newSize.x < oldSize.x || newSize.y < oldSize.y;
        string info;
        if (same) info = "Rozmiar bez zmian.";
        else if (lost.Count == 0 && lostHidden == 0)
            info = "Żaden obiekt nie wypadnie poza mapę." + (shrinks ? " Kafelki z odciętej części zostaną usunięte." : "") + " Zmianę można cofnąć przyciskiem Cofnij.";
        else
        {
            info = "Poza nową mapą " + (lost.Count == 1 ? "zostanie " : "zostaną ") + Plural(lost.Count, "obiekt", "obiekty", "obiektów") + ObjectSummary(lost) +
                   (lostHidden > 0 ? " oraz ukryte przedmioty (" + lostHidden + ")" : "") +
                   ". Zostaną usunięte razem z kafelkami z odciętej części. Zmianę można cofnąć przyciskiem Cofnij.";
        }
        Paragraph(c, info, lx, gy0 + gridSize + 58f, cw, 120f, 16, lost.Count > 0 || lostHidden > 0 ? HudUi.HpRed : HudUi.Ink);

        float by = H - 10f - 26f - 52f;
        DialogButton(c, lx, by, 200f, "Anuluj", 0, CloseDialog);
        int removed = lost.Count + lostHidden;
        var ok = DialogButton(c, W - 10f - 28f - 300f, by, 300f, removed > 0 ? "Zmień i usuń " + removed : "Zmień rozmiar", removed > 0 ? 3 : 1, ConfirmResize);
        if (same)
        {
            ok.enabled = false;
            ok.normal = ok.hover = HudUi.DisabledButton;
            Paint(ok);
        }
        else dialogEnter = ConfirmResize;
    }

    /// <summary>„: Żołnierz ×2, Klocek szary, …” – co wypadnie poza mapę.</summary>
    private static string ObjectSummary(List<StageObject> objects)
    {
        if (objects.Count == 0) return "";
        var counts = new Dictionary<string, int>();
        var order = new List<string>();
        foreach (var o in objects)
        {
            string n = MapElements.NameOf(o.prefab);
            int k;
            if (!counts.TryGetValue(n, out k)) order.Add(n);
            counts[n] = k + 1;
        }
        var sb = new StringBuilder(": ");
        int shown = Mathf.Min(order.Count, 6);
        for (int i = 0; i < shown; i++)
        {
            if (i > 0) sb.Append(", ");
            sb.Append(order[i]);
            if (counts[order[i]] > 1) sb.Append(" ×").Append(counts[order[i]]);
        }
        if (order.Count > shown) sb.Append(" i inne");
        return sb.ToString();
    }

    private void ConfirmResize()
    {
        var newSize = new Vector2Int(dlgW, dlgH);
        if (newSize == model.Size) { CloseDialog(); return; }
        var newOrigin = MapModel.ResizedOrigin(model.Origin, model.Size, newSize, dlgGrowX, dlgGrowY);
        CloseDialog();
        var oldOrigin = model.Origin;
        var oldSize = model.Size;
        model.BeginStep("Rozmiar mapy");
        model.Resize(newOrigin, newSize, MapElements.Ground, MapElements.FloorKey(model.Data.world));
        // droga albo woda przy starej lub nowej krawędzi mapy dostaje (albo traci) brzeg od jej strony
        MapTerrains.FitAfterResize(model, oldOrigin, oldSize);
        model.EndStep();
        if (selected != null && !model.Data.objects.Contains(selected)) selected = null;
        SetView(cam.transform.position, zoom);
        RefreshAll();
        Toast("Rozmiar mapy: " + newSize.x + "×" + newSize.y + ".");
    }
}
