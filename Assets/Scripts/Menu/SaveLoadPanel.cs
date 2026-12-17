using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Okno „Zapisz grę” / „Wczytaj grę”: lista zapisów (nazwa, kraina i etap, data, podgląd), zapis pod własną nazwą,
/// nadpisywanie i usuwanie. Budowane kodem, obsługa myszy i klawiatury bez EventSystemu (jak reszta menu).
/// </summary>
public class SaveLoadPanel : MonoBehaviour
{
    public enum Mode { Save, Load }

    public static bool IsOpen { get { return current != null; } }

    private static SaveLoadPanel current;

    private class Btn
    {
        public RectTransform rt;
        public Image bg;
        public Color normal, hover;
        public Action click;
    }

    private const int MaxNameLength = 28;

    private Mode mode;
    private Action onClose;
    private Canvas canvas;
    private GameObject root;
    private readonly List<Btn> buttons = new List<Btn>();
    private List<SaveSystem.Meta> saves = new List<SaveSystem.Meta>();
    private int page;
    private string nameText = "";
    private Text nameLabel;
    private string status = "";
    private Color statusColor;
    private string confirmDeleteId;
    private GameObject preview;
    private Texture2D previewTexture;
    private int openedFrame;

    public static void Open(Mode mode, Action onClose = null)
    {
        if (current != null) return;
        var go = new GameObject("SaveLoadPanel");
        current = go.AddComponent<SaveLoadPanel>();
        current.mode = mode;
        current.onClose = onClose;
        current.openedFrame = Time.frameCount;
        current.Build();
    }

    private void OnDestroy()
    {
        if (current == this) current = null;
        if (previewTexture != null) Destroy(previewTexture);
    }

    private void Build()
    {
        var cg = new GameObject("Canvas");
        cg.transform.SetParent(transform, false);
        canvas = cg.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 600;
        var scaler = cg.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 1f;

        if (mode == Mode.Save) nameText = NextDefaultName();
        if (nameText.Length > MaxNameLength) nameText = nameText.Substring(0, MaxNameLength);
        Refresh();
    }

    private void Refresh()
    {
        saves = SaveSystem.List();
        SaveSystem.Meta quick = null;
        var normal = new List<SaveSystem.Meta>();
        foreach (var m in saves)
        {
            if (m.id == SaveSystem.QuickId) quick = m;
            else normal.Add(m);
        }
        int rows = mode == Mode.Load ? 5 : 4;
        int pages = Mathf.Max(1, (normal.Count + rows - 1) / rows);
        page = Mathf.Clamp(page, 0, pages - 1);

        if (root != null) Destroy(root);
        buttons.Clear();
        nameLabel = null;

        root = NewRect("Root", canvas.transform, Vector2.zero, Vector2.zero).gameObject;
        var rrt = (RectTransform)root.transform;
        rrt.anchorMin = Vector2.zero; rrt.anchorMax = Vector2.one; rrt.offsetMin = rrt.offsetMax = Vector2.zero;
        var dim = root.AddComponent<Image>();
        dim.color = new Color(0f, 0f, 0f, 0.7f);

        var box = NewRect("Box", root.transform, Vector2.zero, new Vector2(1280f, 1040f));
        var boxImg = box.gameObject.AddComponent<Image>();
        boxImg.sprite = HudUi.Rounded(28); boxImg.type = Image.Type.Sliced;
        boxImg.color = HudUi.Panel;

        Label(box, mode == Mode.Save ? "Zapisz grę" : "Wczytaj grę", 60, new Vector2(0, 460), new Vector2(1200, 80), HudUi.Ink, TextAnchor.MiddleCenter);

        float y = 380f;
        if (mode == Mode.Save)
        {
            Label(box, "Nazwa zapisu:", 30, new Vector2(-470, y), new Vector2(260, 60), HudUi.LabelBrown, TextAnchor.MiddleLeft);
            var field = NewRect("NameField", box, new Vector2(-30, y), new Vector2(600, 64));
            var fi = field.gameObject.AddComponent<Image>();
            fi.sprite = HudUi.Rounded(14); fi.type = Image.Type.Sliced;
            fi.color = HudUi.Cream;
            nameLabel = Label(field, nameText, 30, Vector2.zero, new Vector2(570, 60), HudUi.Ink, TextAnchor.MiddleLeft);
            MakeButton(box, "Zapisz jako nowy", 28, new Vector2(455, y), new Vector2(310, 64), HudUi.Green, () => DoSave(null));
            y -= 85f;
        }

        // szybki zapis – osobno, nad zwykłymi zapisami
        if (quick != null)
        {
            SectionHeader(box, "SZYBKI ZAPIS (F5 zapisuje, F9 wczytuje)", y);
            y -= 68f;
            BuildRow(box, quick, y);
            y -= 80f;
        }

        SectionHeader(box, "ZAPISY GRY", y);
        y -= 68f;
        if (normal.Count == 0)
        {
            Label(box, "Brak zapisanych gier.", 34, new Vector2(0, y - 60f), new Vector2(1000, 60), HudUi.LabelBrown, TextAnchor.MiddleCenter);
        }
        else
        {
            int first = page * rows;
            for (int i = first; i < normal.Count && i < first + rows; i++)
            {
                BuildRow(box, normal[i], y);
                y -= 106f;
            }
        }

        // dół: komunikat, strony, powrót
        Label(box, status, 28, new Vector2(0, -385), new Vector2(1200, 44), statusColor, TextAnchor.MiddleCenter);
        if (pages > 1)
        {
            MakeButton(box, "<", 40, new Vector2(-560, -455), new Vector2(90, 70), HudUi.PanelDark, () => { page--; Refresh(); });
            Label(box, "Strona " + (page + 1) + " / " + pages, 28, new Vector2(-400, -455), new Vector2(220, 60), HudUi.LabelBrown, TextAnchor.MiddleCenter);
            MakeButton(box, ">", 40, new Vector2(-240, -455), new Vector2(90, 70), HudUi.PanelDark, () => { page++; Refresh(); });
        }
        MakeButton(box, "Wróć", 36, new Vector2(470, -455), new Vector2(280, 70), HudUi.Orange, Close);
    }

    /// <summary>Nagłówek sekcji: napis z cienką linią obok.</summary>
    private void SectionHeader(Transform box, string text, float y)
    {
        Label(box, text, 22, new Vector2(-300, y), new Vector2(600, 32), HudUi.LabelBrown, TextAnchor.MiddleLeft);
        var line = NewRect("Line", box, new Vector2(0, y - 20f), new Vector2(1200, 3)).gameObject.AddComponent<Image>();
        line.color = HudUi.InkA(0.25f);
    }

    /// <summary>Domyślna nazwa nowego zapisu: „Zapis gry N”, gdzie N to kolejny wolny numer.</summary>
    private static string NextDefaultName()
    {
        const string prefix = "Zapis gry ";
        int max = 0;
        foreach (var m in SaveSystem.List())
        {
            if (m.name == null || !m.name.StartsWith(prefix, StringComparison.Ordinal)) continue;
            int n;
            if (int.TryParse(m.name.Substring(prefix.Length).Trim(), out n) && n > max) max = n;
        }
        return prefix + (max + 1);
    }

    private void BuildRow(Transform box, SaveSystem.Meta m, float y)
    {
        var row = NewRect("Row", box, new Vector2(0, y), new Vector2(1200, 96));
        var img = row.gameObject.AddComponent<Image>();
        img.sprite = HudUi.Rounded(16); img.type = Image.Type.Sliced;
        img.color = HudUi.PanelDark;

        Label(row, m.name, 32, new Vector2(-280, 20), new Vector2(600, 44), HudUi.Ink, TextAnchor.MiddleLeft);
        Label(row, m.StageText + "   –   " + m.DateText, 22, new Vector2(-280, -24), new Vector2(600, 34), HudUi.LabelBrown, TextAnchor.MiddleLeft);

        var meta = m;
        if (mode == Mode.Load)
            MakeButton(row, "Wczytaj", 28, new Vector2(140, 0), new Vector2(190, 66), HudUi.Green, () => DoLoad(meta));
        else
            MakeButton(row, "Nadpisz", 28, new Vector2(140, 0), new Vector2(190, 66), HudUi.Orange, () => DoSave(meta));
        MakeButton(row, "Podgląd", 28, new Vector2(340, 0), new Vector2(180, 66), HudUi.Cream, () => ShowPreview(meta));
        bool confirm = confirmDeleteId == m.id;
        MakeButton(row, confirm ? "Na pewno?" : "Usuń", 28, new Vector2(510, 0), new Vector2(150, 66),
            confirm ? HudUi.HpRed : HudUi.DisabledButton, () => DoDelete(meta));
    }

    // ---------------- akcje ----------------

    private void SetStatus(string text, bool good)
    {
        status = text ?? "";
        statusColor = good ? HudUi.Hex(0x2f7a45) : HudUi.Hex(0xa8322a);
    }

    private void DoSave(SaveSystem.Meta overwrite)
    {
        string name = overwrite != null && overwrite.id == SaveSystem.QuickId ? SaveSystem.QuickName : nameText.Trim();
        if (name.Length == 0) { SetStatus("Wpisz nazwę zapisu.", false); Refresh(); return; }

        // na czas zrzutu ekranu chowamy okna, żeby podgląd pokazywał planszę
        confirmDeleteId = null;
        canvas.enabled = false;
        StageFlow.SetOverlayVisible(false);
        SaveSystem.Save(name, overwrite != null ? overwrite.id : null, (ok, msg) =>
        {
            StageFlow.SetOverlayVisible(true);
            if (this == null) return;
            canvas.enabled = true;
            SetStatus(msg, ok);
            if (ok) nameText = NextDefaultName();   // następny zapis dostaje kolejny numer
            page = 0;
            Refresh();
        });
    }

    private void DoLoad(SaveSystem.Meta m)
    {
        string error;
        if (!SaveSystem.Load(m, out error))
        {
            SetStatus(error, false);
            Refresh();
        }
        // przy powodzeniu ładuje się scena etapu, a to okno znika razem ze starą sceną
    }

    private void DoDelete(SaveSystem.Meta m)
    {
        if (confirmDeleteId != m.id)
        {
            confirmDeleteId = m.id;
            SetStatus("Kliknij jeszcze raz, aby usunąć zapis „" + m.name + "”.", false);
        }
        else
        {
            SaveSystem.Delete(m);
            confirmDeleteId = null;
            SetStatus("Zapis usunięty.", true);
        }
        Refresh();
    }

    private void ShowPreview(SaveSystem.Meta m)
    {
        var tex = SaveSystem.LoadPreview(m);
        if (tex == null) { SetStatus("Ten zapis nie ma podglądu.", false); Refresh(); return; }
        ClosePreview();
        previewTexture = tex;

        preview = NewRect("Preview", canvas.transform, Vector2.zero, Vector2.zero).gameObject;
        var prt = (RectTransform)preview.transform;
        prt.anchorMin = Vector2.zero; prt.anchorMax = Vector2.one; prt.offsetMin = prt.offsetMax = Vector2.zero;
        var dim = preview.AddComponent<Image>();
        dim.color = new Color(0f, 0f, 0f, 0.85f);

        float h = 720f;
        float w = h * tex.width / Mathf.Max(1, tex.height);
        var frame = NewRect("Frame", preview.transform, new Vector2(0, 30), new Vector2(w + 16f, h + 16f));
        frame.gameObject.AddComponent<Image>().color = HudUi.Ink;
        var pic = NewRect("Picture", frame, Vector2.zero, new Vector2(w, h));
        pic.gameObject.AddComponent<RawImage>().texture = tex;
        Label(preview.transform, m.name + "   –   " + m.StageText + "   –   " + m.DateText, 30, new Vector2(0, -385), new Vector2(1600, 50), HudUi.Cream, TextAnchor.MiddleCenter);
        Label(preview.transform, "Kliknij, aby zamknąć podgląd", 24, new Vector2(0, -435), new Vector2(1000, 40), HudUi.PanelDark, TextAnchor.MiddleCenter);
    }

    private void ClosePreview()
    {
        if (preview != null) Destroy(preview);
        preview = null;
        if (previewTexture != null) Destroy(previewTexture);
        previewTexture = null;
    }

    private void Close()
    {
        var cb = onClose;
        Destroy(gameObject);
        current = null;
        if (cb != null) cb();
    }

    // ---------------- mysz i klawiatura ----------------

    private void Update()
    {
        if (SaveSystem.Busy || canvas == null || !canvas.enabled) return;
        if (Time.frameCount == openedFrame) return;   // kliknięcie, które otworzyło okno

        if (preview != null)
        {
            if (Input.GetMouseButtonDown(0) || Input.GetKeyDown(KeyCode.Escape)) ClosePreview();
            return;
        }

        if (Input.GetKeyDown(KeyCode.Escape)) { Close(); return; }

        if (mode == Mode.Save) HandleTyping();

        Vector2 m = Input.mousePosition;
        Btn hovered = null;
        for (int i = buttons.Count - 1; i >= 0; i--)
            if (RectTransformUtility.RectangleContainsScreenPoint(buttons[i].rt, m, null)) { hovered = buttons[i]; break; }
        foreach (var b in buttons) b.bg.color = b == hovered ? b.hover : b.normal;
        if (hovered != null && Input.GetMouseButtonDown(0)) hovered.click();
    }

    private void HandleTyping()
    {
        string input = Input.inputString;
        if (!string.IsNullOrEmpty(input))
        {
            foreach (char ch in input)
            {
                if (ch == '\b')
                {
                    if (nameText.Length > 0) nameText = nameText.Substring(0, nameText.Length - 1);
                }
                else if (ch == '\n' || ch == '\r')
                {
                    DoSave(null);
                    return;
                }
                else if (!char.IsControl(ch) && nameText.Length < MaxNameLength)
                {
                    nameText += ch;
                }
            }
        }
        if (nameLabel != null)
        {
            bool caret = (int)(Time.unscaledTime * 2f) % 2 == 0;
            nameLabel.text = nameText + (caret ? "|" : "");
        }
    }

    // ---------------- klocki UI ----------------

    private void MakeButton(Transform parent, string text, int fontSize, Vector2 pos, Vector2 size, Color color, Action click)
    {
        var rt = NewRect("Button", parent, pos, size);
        var img = rt.gameObject.AddComponent<Image>();
        img.sprite = HudUi.Rounded(14); img.type = Image.Type.Sliced;
        img.color = color;
        buttons.Add(new Btn { rt = rt, bg = img, normal = color, hover = Color.Lerp(color, Color.white, 0.3f), click = click });
        Label(rt, text, fontSize, Vector2.zero, size, HudUi.Ink, TextAnchor.MiddleCenter);
    }

    private static Text Label(Transform parent, string text, int fontSize, Vector2 pos, Vector2 size, Color color, TextAnchor anchor)
    {
        var rt = NewRect("Text", parent, pos, size);
        var t = rt.gameObject.AddComponent<Text>();
        t.font = HudUi.Font;
        t.text = text;
        t.fontSize = fontSize;
        t.fontStyle = FontStyle.Bold;
        t.alignment = anchor;
        t.color = color;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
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
