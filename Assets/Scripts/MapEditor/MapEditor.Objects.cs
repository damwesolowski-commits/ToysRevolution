using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// EDYTOR MAP – ustawienia obiektów (punkt C11b). Dół prawego panelu pokazuje ustawienia zaznaczonego obiektu
/// i rośnie razem z nimi (paleta robi się wtedy niższa). Do tego tryby pracy na mapie:
///  - łączenie: klik w przycisk, potem w jego klocki (albo w drugi teleport) – dostają ten sam numer grupy,
///  - trasa: kolejne kliknięcia dodają punkty, punkty da się przeciągać, PPM usuwa punkt,
///  - pole pilnowania strażnika: przeciągnięcie prostokąta,
///  - zmiany kafelków przycisku niespodzianki: kafelek z palety i klik w pole.
/// Przedmiot postawiony na kopcu albo na skale zostaje w nich ukryty.
/// Wszystko zapisuje się w tych samych danych, które czyta gra (ustawienia i podobiekty obiektu w pliku etapu).
/// </summary>
public sealed partial class MapEditor
{
    private enum Mode { None, Link, Route, Guard, Secret }

    private const float MaxBottomH = 620f;
    private const int MaxRoutePoints = 30, MaxSecretChanges = 30, MaxCycleSteps = 10, MaxGroup = 999;

    private Mode mode = Mode.None;
    private readonly List<Hot> bottomHots = new List<Hot>();
    private RectTransform bottomRt, div2Rt, bottomBody;
    private float bottomH = BottomH;
    private int dragPoint = -1;
    private bool hiddenToastShown;
    private readonly List<MapEditorView.Badge> badgeList = new List<MapEditorView.Badge>();
    private readonly List<MapEditorView.BallMark> ballList = new List<MapEditorView.BallMark>();
    private readonly List<MapEditorView.TimerMark> timerList = new List<MapEditorView.TimerMark>();

    /// <summary>Sekundy krótko, po polsku: 2, 0,5, 1,25.</summary>
    private static string Seconds(float v)
    {
        v = Mathf.Round(v * 100f) / 100f;
        return v.ToString("0.##", CultureInfo.InvariantCulture).Replace('.', ',');
    }

    // wpisywanie liczby w polu ustawień
    private string typeId, typeText = "";
    private bool typeFresh;
    private Text typeLabel;
    private MapSetting typeSetting;
    private StageObject typeObject;

    private static float PanelCw { get { return ContentW - 28f; } }

    // ------------------------------------------------------------------
    //  Dół panelu
    // ------------------------------------------------------------------

    private void ClearBottom()
    {
        if (hovered != null && bottomHots.Contains(hovered)) hovered = null;
        bottomHots.Clear();
        typeLabel = null;
        if (bottomBody == null) return;
        for (int i = bottomBody.childCount - 1; i >= 0; i--)
        {
            var g = bottomBody.GetChild(i).gameObject;
            g.SetActive(false);
            Destroy(g);
        }
    }

    private void RefreshBottom()
    {
        if (bottomBody == null) return;
        ClearBottom();
        var before = buildList;
        buildList = bottomHots;
        float y;
        try { y = selected != null ? BuildSelected() : tileSelected ? BuildTileSelected() : BuildIdle(); }
        finally { buildList = before; }
        LayoutBottom(Mathf.Clamp(y + 12f, BottomH, MaxBottomH));
    }

    /// <summary>Wysokość dolnej części panelu; paleta zajmuje resztę miejsca nad nią.</summary>
    private void LayoutBottom(float h)
    {
        bottomH = h;
        float by = RefHeight - h;
        HudUi.Place(div2Rt, 0f, by - 5f, ContentW, 5f);
        HudUi.Place(bottomRt, 0f, by, ContentW, h);
        gridH = Mathf.Max(60f, RefHeight - h - 5f - GridTop - 10f);
        HudUi.Place(gridViewRt, 14f, GridTop, PanelCw, gridH);
        HudUi.Place(trackRt, PanelCw - ScrollW, 0f, ScrollW, gridH);
        ApplyScroll();
    }

    private void PanelCaption(string text)
    {
        var t = HudUi.Label("Caption", bottomBody, text, 12, HudUi.LabelBrown);
        HudUi.Place(t.rectTransform, 14f, 10f, PanelCw, 18f);
    }

    private void PanelHeader(string name, string sub, Sprite sprite, Color color)
    {
        Image iconFill;
        var iconBox = HudUi.BorderBox("IconBox", bottomBody, HudUi.Cream, HudUi.Ink, 3, 10, out iconFill);
        HudUi.Place(iconBox, 14f, 32f, 46f, 46f);
        if (sprite != null)
        {
            var icon = HudUi.Img("Icon", iconFill.transform, sprite, color);
            icon.preserveAspect = true;
            HudUi.Stretch(icon.rectTransform, 4f, 4f, 4f, 4f);
        }
        var n = HudUi.Label("Name", bottomBody, "", 18, HudUi.Ink);
        HudUi.Place(n.rectTransform, 70f, 32f, ContentW - 84f, 24f);
        FitText(n, name, ContentW - 84f);
        var s = HudUi.Label("Sub", bottomBody, sub, 13, HudUi.LabelBrown);
        HudUi.Place(s.rectTransform, 70f, 57f, ContentW - 84f, 20f);
    }

    /// <summary>Tekst zawijany na szerokość panelu; zwraca y pod nim.</summary>
    private float PanelInfo(float y, string text)
    {
        var t = HudUi.Label("Info", bottomBody, text, 13, HudUi.LabelBrown, TextAnchor.UpperLeft, false);
        t.horizontalOverflow = HorizontalWrapMode.Wrap;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        HudUi.Place(t.rectTransform, 14f, y, PanelCw, 20f);
        float h = Mathf.Max(18f, Mathf.Ceil(t.preferredHeight));
        HudUi.Place(t.rectTransform, 14f, y, PanelCw, h);
        return y + h;
    }

    /// <summary>
    /// Przycisk w panelu: style 0 – zwykły, 1 – niebieski (wejście w tryb), 2 – żółty (tryb trwa),
    /// 3 – trzeciorzędny: sam napis bez tła i ramki (tło pojawia się dopiero pod kursorem), np. „Usuń obiekt”.
    /// </summary>
    private void PanelButton(float x, float y, float w, string text, int style, Action click, string tip = null)
    {
        Color fill = style == 1 ? SelectBlue : style == 2 ? MapEditorView.GroupYellow : style == 3 ? Color.clear : HudUi.Cream;
        Color ink = style == 1 ? Color.white : HudUi.Ink;
        int size = TextWidth(text, 16) > w - 16f ? 14 : 16;
        var hot = Button("Action", bottomBody, x, y, w, 40f, text, size, fill, ink, click, null, 12, tip);
        if (style == 3)
        {
            hot.normal = Color.clear;
            hot.hover = HudUi.InkA(0.1f);
            if (hot.bg != null) hot.bg.color = Color.clear;
            if (hot.outer != null) hot.outer.color = Color.clear;
            if (hot.label != null) hot.label.color = HudUi.InkA(0.8f);
        }
    }

    /// <summary>Wiersz z liczbą: nazwa, minus, wartość (klik = wpisywanie z klawiatury), plus. Zwraca y następnego wiersza.</summary>
    private float PanelNumber(float y, string label, string id, string shown, string plain, MapSetting setting, Action<int> step)
    {
        var b = bottomBody;
        var t = HudUi.Label("Label", b, label, 16, HudUi.Ink);
        HudUi.Place(t.rectTransform, 14f, y, 154f, 44f);

        float x = 14f + PanelCw - 148f;
        Button("Minus", b, x, y, 40f, 44f, "–", 22, HudUi.Cream, HudUi.Ink, () => step(-StepSize));

        bool typing = typeId == id && typeObject == selected;
        Color back = typing && typeFresh ? HudUi.Hex(0xcfe3f5) : Color.white;
        Image fill;
        var box = HudUi.BorderBox("Value", b, back, typing ? SelectBlue : HudUi.Ink, 3, 12, out fill);
        HudUi.Place(box, x + 44f, y, 60f, 44f);
        var vt = HudUi.Label("Text", box.transform, typing ? typeText : shown, 17, HudUi.Ink, TextAnchor.MiddleCenter);
        HudUi.Stretch(vt.rectTransform, 2f, 0f, 2f, 0f);
        var hot = AddHot(box.rectTransform, () => StartTyping(id, setting, plain), fill, back, "Kliknij i wpisz liczbę");
        hot.hover = back;
        hot.tag = id;
        if (typing) typeLabel = vt;

        Button("Plus", b, x + 108f, y, 40f, 44f, "+", 22, HudUi.Cream, HudUi.Ink, () => step(StepSize));
        return y + 50f;
    }

    private float PanelSetting(float y, MapSetting s)
    {
        var o = selected;
        if (s.type == MapSetting.Choice) y = PanelChoice(y, s);
        else
        {
            float v = MapObjects.NumberOf(o, s);
            string plain = s.type == MapSetting.Fraction ? MapObjects.Fraction(v) : Mathf.RoundToInt(v).ToString(CultureInfo.InvariantCulture);
            y = PanelNumber(y, s.label, s.id, MapObjects.Text(v, s), plain, s, d => ApplyNumber(o, s, v + d * s.step));
        }
        if (!string.IsNullOrEmpty(s.note))
        {
            // uwaga pod wierszem, na całą szerokość panelu i zawijana (21.12.2026: długie uwagi były ucinane)
            var t = HudUi.Label("Note", bottomBody, s.note, 14, HudUi.InkA(0.7f));
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            float w = ContentW - 28f;
            HudUi.Place(t.rectTransform, 14f, y - 6f, w, 22f);
            float h = Mathf.Max(20f, Mathf.Ceil(t.preferredHeight));
            HudUi.Place(t.rectTransform, 14f, y - 6f, w, h);
            y += h - 2f;
        }
        return y;
    }

    /// <summary>Wiersz z wyborem: dwie możliwości przełącza klik, więcej – lista.</summary>
    private const string LinkMarksPref = "TR_EditorLinkMarks", OldLinkLinesPref = "TR_EditorLinkLines";
    private static readonly string[] LinkMarksNames = { "pokazuj wszystko", "bez linii", "bez linii i znaczków" };

    /// <summary>
    /// Oznaczenia przycisków i połączonych z nimi elementów (ustawienie edytora, zapamiętywane; 22.12.2026):
    /// 0 – wszystko, 1 – bez żółtych linii do reszty grupy, 2 – bez linii i bez znaczków (numery grup, liczby czasów)
    /// przy przyciskach i elementach połączonych z przyciskami (teleporty zostają).
    /// </summary>
    private static int LinkMarksMode
    {
        get
        {
            if (PlayerPrefs.HasKey(LinkMarksPref)) return Mathf.Clamp(PlayerPrefs.GetInt(LinkMarksPref), 0, 2);
            return PlayerPrefs.GetInt(OldLinkLinesPref, 1) == 1 ? 0 : 1;
        }
        set { PlayerPrefs.SetInt(LinkMarksPref, value); PlayerPrefs.Save(); }
    }

    private static bool ShowLinkLines { get { return LinkMarksMode == 0; } }

    /// <summary>Czy w trybie „bez linii i znaczków” chować znaczki tego obiektu (przyciski i ich klocki, mosty, przełączniki).</summary>
    private static bool HideButtonMarks(MapObjectKind k)
    {
        return LinkMarksMode == 2 && k.family != null && !k.family.StartsWith("tp", StringComparison.Ordinal);
    }

    /// <summary>Wiersz „etykieta – przełącznik” w panelu (wygląd jak przełącznik ustawienia z dwiema możliwościami).</summary>
    private float PanelToggleRow(float y, string label, string value, Action click, string tip, Action back = null)
    {
        var b = bottomBody;
        var t = HudUi.Label("Label", b, label, 16, HudUi.Ink);
        HudUi.Place(t.rectTransform, 14f, y, 108f, 44f);
        const float x = 124f;
        float w = ContentW - 14f - x;
        var hot = Button("Toggle", b, x, y, w, 44f, null, 16, HudUi.Cream, HudUi.Ink, click, null, 12, tip);
        hot.rightClick = back ?? click;
        var lt = HudUi.Label("Text", hot.rt, "", 16, HudUi.Ink);
        HudUi.Stretch(lt.rectTransform, 12f, 0f, 36f, 0f);
        FitText(lt, value, w - 50f);
        var icon = HudUi.Img("Chevron", hot.rt, HudUi.Icon("redo", 2.6f), HudUi.Ink);
        HudUi.Place(icon, w - 14f - 18f, 13f, 18f, 18f);
        return y + 50f;
    }

    private float PanelChoice(float y, MapSetting s)
    {
        var o = selected;
        var b = bottomBody;
        var t = HudUi.Label("Label", b, s.label, 16, HudUi.Ink);
        HudUi.Place(t.rectTransform, 14f, y, 108f, 44f);

        const float x = 124f;
        float w = ContentW - 14f - x;
        int cur = MapObjects.OptionIndex(o, s);
        bool toggle = s.options.Count == 2;
        Action click;
        if (toggle) click = () => ApplyOption(o, s, cur == 0 ? 1 : 0);
        else click = () => OpenChoicePopup(s, x, y + 46f, w);
        var hot = Button("Choice", b, x, y, w, 44f, null, 16, HudUi.Cream, HudUi.Ink, click, null, 12, toggle ? "Kliknij, żeby zmienić" : null);
        var lt = HudUi.Label("Text", hot.rt, "", 16, HudUi.Ink);
        HudUi.Stretch(lt.rectTransform, 12f, 0f, 36f, 0f);
        string curIcon = cur >= 0 ? s.options[cur].icon : null;
        if (curIcon != null)
        {
            // kierunek: sama strzałka (opis słowny w podpowiedzi)
            var arrow = HudUi.Img("Arrow", hot.rt, HudUi.Icon(curIcon, 2.8f), HudUi.Ink);
            HudUi.Place(arrow, 12f, 8f, 28f, 28f);
            hot.tip = s.options[cur].name;
        }
        else FitText(lt, cur >= 0 ? s.options[cur].name : "inne", w - 50f);
        var icon = HudUi.Img("Chevron", hot.rt, HudUi.Icon(toggle ? "redo" : "down", toggle ? 2.6f : 3f), HudUi.Ink);
        HudUi.Place(icon, w - 14f - 18f, 13f, 18f, 18f);
        return y + 50f;
    }

    private void OpenChoicePopup(MapSetting s, float x, float y, float w)
    {
        var o = selected;
        if (o == null) return;
        var list = new List<PopupItem>();
        for (int i = 0; i < s.options.Count; i++)
        {
            int k = i;
            list.Add(new PopupItem { text = s.options[i].icon != null ? "" : s.options[i].name, icon = s.options[i].icon, action = () => ApplyOption(o, s, k) });
        }
        OpenPopup(canvasW - ContentW + x, RefHeight - bottomH + y, w, 34f, list, MapObjects.OptionIndex(o, s));
    }

    private float BuildIdle()
    {
        if (held == null)
        {
            PanelCaption("NIC NIE WYBRANO");
            PanelInfo(34f, "Wybierz element z palety, żeby go stawiać, albo kliknij obiekt na mapie, żeby go zaznaczyć i zmienić jego ustawienia.");
            return BottomH - 12f;
        }

        Color color;
        Sprite sprite = view.IconOf(held, out color);
        PanelCaption("WYBRANY ELEMENT");
        PanelHeader(held.name, held.terrain != null ? "teren · dobiera się sam" : held.isTile ? "kafelek · " + MapElements.LayerName(held.layer) : "obiekt",
                    sprite, color);
        string info = tool == Tool.Rect ? "Przeciągnij po mapie, żeby wypełnić prostokąt." : "Klikaj albo przeciągaj po mapie, żeby stawiać.";
        if (held.sculpt > 0)
            info = "Kliknij pole, żeby je podnieść: zostanie trawą, a pola dookoła dostaną skarpę. Przeciągnij, żeby podnieść więcej pól na ten sam poziom. Kliknięcie na wzniesieniu buduje piętro.";
        else if (held.sculpt < 0)
            info = "Kliknij pole, żeby je obniżyć: zostanie trawą, a pola dookoła dostaną skarpę (dołek). Przeciągnij, żeby obniżyć więcej pól na ten sam poziom.";
        else if (held.arrowDraw)
            info = "Przeciągnij LPM, żeby narysować linię strzałek – każda wskaże kierunek ruchu kursora, na zakrętach skręcą same. Pojedyncze kliknięcie stawia strzałkę w ostatnim kierunku.";
        else if (held.bridgeMiddle != null)
            info = "Maluj most na wodzie, przepaści albo lawie. Pole przy brzegu dostanie kładkę, pozostałe – " + held.name.ToLowerInvariant() + ".";
        else if (held.stairs)
            info = "Kliknij prostą skarpę klifu (nie róg). Przeciągnij wzdłuż skarpy, żeby schody były szersze – zakończenia staną same. Gumka zdejmuje po jednym polu.";
        else if (held.terrain != null)
            info += held.terrain.height ? " Zamaluj pola wzniesienia albo obrysuj je zamkniętą linią – środek wypełni się sam. Zacznij na wzniesieniu, żeby zbudować piętro. Gumka obniża. Kliknięcie w skarpę odwraca ją na drugą stronę (klif, który się nie zamyka) – przeciągnij, żeby odwrócić kilka." : " Kafelki same dopasowują się do sąsiednich pól.";
        if (!held.isTile && MapObjects.Of(held.key).pickup) info += " Na kopcu albo skale przedmiot zostanie w nich ukryty.";
        string chainInfo = TeleChainInfo();
        if (chainInfo != null) info = chainInfo;
        if (autoLink != null && held.Id == autoLink.elementId)
            info = "Klikaj na mapie, żeby stawiać. Każdy postawiony element dostaje numer grupy " + autoLink.group +
                   (autoLink.family.StartsWith("tp", StringComparison.Ordinal) ? " – jest połączony z tym teleportem."
                    : " – jest połączony z przyciskiem" + (autoLink.family == "yellow" ? "." : " i na początku wysunięty.")) + " Esc kończy.";
        float y = Mathf.Max(PanelInfo(84f, info) + 8f, BottomH - 12f - 40f);
        PanelButton(14f, y, PanelCw, "Odłóż element (Esc)", 0, () => Hold(null));
        return y + 40f;
    }

    private float BuildSelected()
    {
        var o = selected;
        var k = MapObjects.Of(o);
        var c = MapModel.CellOf(o.position);
        shownSelectedCell = c;

        Color color;
        Sprite sprite = view.IconOf(MapElements.Find(o.prefab), out color);
        PanelCaption("ZAZNACZONY OBIEKT");
        PanelHeader(MapElements.NameOf(o.prefab),
            "pole " + (c.x - model.Origin.x + 1) + ", " + (model.Origin.y + model.Size.y - c.y) + " · nr " + o.id, sprite, color);

        float y = 88f;
        if (k.family != null)
        {
            int g = MapObjects.GroupOf(o, k);
            string gs = g.ToString(CultureInfo.InvariantCulture);
            y = PanelNumber(y, "Numer grupy", "group", gs, gs, null, d => SetGroup(o, g + d));
        }
        y = PanelArrowType(y, o, k);
        y = PanelDisarmType(y, o);
        y = PanelHoleLook(y, o);
        foreach (var s in k.settings) y = PanelSetting(y, s);
        if (k.hasRoute && k.routeMode != null) y = PanelSetting(y, k.routeMode);

        string info = InfoText(o, k);
        if (info.Length > 0) y = PanelInfo(y + 2f, info) + 8f;

        float half = Mathf.Floor((PanelCw - 6f) / 2f);
        float x2 = 14f + half + 6f;

        if (k.family != null)
        {
            // „Dodaj klocek / most / przełącznik / wyjście / wejście / wyzwalacz”: stawianie elementów od razu
            // połączonych z tym obiektem – na górze (jeden przycisk na całą szerokość, dwa obok siebie)
            var adds = mode == Mode.None ? LinkedAdds(k) : new List<KeyValuePair<string, MapElement>>();
            // przycisk czasowy: „Uruchom” – podgląd cyklu na mapie (MapEditor.TimePreview.cs)
            if (mode == Mode.None && k.family == "time" && k.role == LinkRole.Controller)
            {
                var btn = o;
                bool running = TimePreviewRunning(btn);
                PanelButton(14f, y, PanelCw, running ? "Zatrzymaj" : "Uruchom", running ? 2 : 1, () => ToggleTimePreview(btn),
                            "Pokaż na mapie, jak działa cykl tego przycisku (tylko podgląd – nic się nie zmienia)");
                y += 46f;
            }
            if (adds.Count > 0)
            {
                var src = o;
                float bw = adds.Count == 1 ? PanelCw : (PanelCw - 8f) / 2f;
                for (int i = 0; i < adds.Count && i < 2; i++)
                {
                    var target = adds[i].Value;
                    PanelButton(14f + i * (bw + 8f), y, bw, adds[i].Key, 1, () => StartAddLinked(src, target),
                                "Klikaj na mapie, żeby stawiać – każdy dostaje numer grupy tego elementu");
                }
                y += 46f;
            }

            // łączenie z istniejącymi elementami – zwykły przycisk (kremowy)
            if (mode == Mode.Link) PanelButton(14f, y, PanelCw, "Zakończ łączenie (Esc)", 2, ExitMode);
            else PanelButton(14f, y, PanelCw, k.linkLabel, 0, () => EnterMode(Mode.Link),
                             "Klikaj na mapie elementy, które mają mieć ten sam numer grupy");
            y += 46f;

            // oznaczenia: wszystko / bez linii / bez linii i znaczków (ustawienie edytora, dla wszystkich obiektów; 22.12.2026)
            int lm = LinkMarksMode;
            y = PanelToggleRow(y, "Oznaczenia", LinkMarksNames[lm], () =>
            {
                LinkMarksMode = (LinkMarksMode + 1) % 3;
                RefreshMarks();
                RefreshAll();
            }, "Kliknij, żeby zmienić: wszystko → bez linii → bez linii i znaczków (PPM – wstecz)",
            () =>
            {
                LinkMarksMode = (LinkMarksMode + 2) % 3;
                RefreshMarks();
                RefreshAll();
            });
        }

        if (k.hasRoute)
        {
            string routeWord = k.creature ? "trasę" : "ścieżkę";
            if (mode == Mode.Route)
            {
                PanelButton(14f, y, half, "Zakończ (Esc)", 2, ExitMode);
                PanelButton(x2, y, half, "Wyczyść", 0, () => ClearRoute(o), "Usuwa wszystkie punkty");
            }
            else if (mode == Mode.Guard)
            {
                PanelButton(14f, y, PanelCw, "Zakończ (Esc)", 2, ExitMode);
            }
            else if (k.guard)
            {
                PanelButton(14f, y, half, "Edytuj " + routeWord, 1, () => EnterMode(Mode.Route));
                PanelButton(x2, y, half, "Pole pilnowania", 1, () => EnterMode(Mode.Guard), "Przeciągnij na mapie prostokąt, którego pilnuje strażnik");
            }
            else PanelButton(14f, y, PanelCw, "Edytuj " + routeWord, 1, () => EnterMode(Mode.Route));
            y += 46f;
        }

        if (k.timedComponent != null)
        {
            PanelButton(14f, y, PanelCw, "Cykl klocka…", 0, OpenCycleDialog, "Kroki wykonywane po naciśnięciu przycisku czasowego");
            y += 46f;
        }

        if (k.secretComponent != null)
        {
            if (mode == Mode.Secret) PanelButton(14f, y, half, "Zakończ (Esc)", 2, ExitMode);
            else PanelButton(14f, y, half, "Dodaj zmiany", 1, () => EnterMode(Mode.Secret), "Wskaż na mapie kafelki, które zmienią się po naciśnięciu");
            PanelButton(x2, y, half, "Lista zmian…", 0, OpenSecretDialog, "Opóźnienie i czas trwania każdej zmiany");
            y += 46f;
        }

        y = PanelMound(y, o, k);   // kopiec: „Dodaj przedmiot” (MapEditor.Hidden.cs)

        PanelButton(14f, y, PanelCw, "Usuń obiekt (Delete)", 3, DeleteSelected);
        return y + 40f;
    }

    /// <summary>Kilka zdań o zaznaczonym obiekcie: grupa, trasa, pole pilnowania, cykl, ukryty przedmiot.</summary>
    private string InfoText(StageObject o, MapObjectKind k)
    {
        var lines = new List<string>();

        if (k.family != null)
        {
            int g = MapObjects.GroupOf(o, k);
            int controllers, targets;
            CountGroup(k.family, g, out controllers, out targets);
            if (g == 0 && controllers == 0)
            {
                // numer 0 dostają nowe klocki, strzałki i wyjścia – znaczy „jeszcze bez grupy”
                lines.Add("Numer 0 – jeszcze bez grupy. " + k.missingText);
            }
            else
            {
                string s = "Grupa " + g + ": " + k.controllersName + " – " + controllers;
                if (k.targetsName != null) s += ", " + k.targetsName + " – " + targets;
                s += ".";
                if (Lonely(k, controllers, targets)) s += " " + k.missingText;
                lines.Add(s);
            }
            if (k.family == "gray" && k.role == LinkRole.Controller)
                lines.Add("Działa, gdy wciśnięte są naraz wszystkie szare przyciski grupy.");
        }

        if (k.hasRoute)
        {
            int n = RouteCells(o).Count;
            if (n == 0) lines.Add(k.creature ? "Bez trasy – istota stoi w miejscu." : "Bez ścieżki – stoi w miejscu.");
            else lines.Add((k.creature ? "Trasa: " : "Ścieżka: ") + Plural(n, "punkt", "punkty", "punktów") + ".");
        }

        Vector2Int min, max;
        if (GuardCells(o, out min, out max))
        {
            var c = MapModel.CellOf(o.position);
            bool inside = c.x >= min.x && c.x <= max.x && c.y >= min.y && c.y <= max.y;
            lines.Add("Pole pilnowania: " + (max.x - min.x + 1) + "×" + (max.y - min.y + 1) + "." + (inside ? "" : " Strażnik stoi poza nim."));
        }

        if (k.timedComponent != null) lines.Add("Cykl: " + CycleSummary(CycleOf(o, k)) + ".");
        if (k.secretComponent != null)
            lines.Add("Zmiany kafelków po naciśnięciu: " + ReadSecret(o, k).Count + ".");

        if (k.mound)
        {
            string hidden = model.HiddenAt(MapModel.CellOf(o.position));
            lines.Add(hidden != null ? "W kopcu ukryte: " + MapElements.NameOf(hidden) + "."
                                     : "Kopiec jest pusty – „Dodaj przedmiot” albo postaw na nim przedmiot z palety.");
        }
        return string.Join("\n", lines.ToArray());
    }

    // ------------------------------------------------------------------
    //  Wpisywanie liczby
    // ------------------------------------------------------------------

    private void StartTyping(string id, MapSetting s, string text)
    {
        if (typeId == id && typeObject == selected)
        {
            if (typeFresh) { typeFresh = false; RefreshBottom(); }   // drugi klik: dopisywanie na końcu
            return;
        }
        CommitTyping();
        typeId = id;
        typeSetting = s;
        typeObject = selected;
        typeText = text ?? "";
        typeFresh = true;
        RefreshBottom();
    }

    private void CancelTyping()
    {
        if (typeId == null) return;
        typeId = null;
        typeSetting = null;
        typeObject = null;
        RefreshBottom();
    }

    private void CommitTyping()
    {
        if (typeId == null) return;
        string text = typeText;
        var s = typeSetting;
        var o = typeObject;
        typeId = null;
        typeSetting = null;
        typeObject = null;

        float v;
        if (o != null && o == selected && model.Data.objects.Contains(o) &&
            float.TryParse((text ?? "").Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v))
        {
            if (s == null) SetGroup(o, Mathf.RoundToInt(v));
            else ApplyNumber(o, s, v);
        }
        RefreshBottom();
    }

    /// <summary>Klawiatura w polu z liczbą. True = trwa wpisywanie (skróty edytora w tej klatce nie działają).</summary>
    private bool UpdateTyping()
    {
        if (typeId == null) return false;
        if (typeObject != selected) { CancelTyping(); return false; }
        if (Input.GetKeyDown(KeyCode.Escape)) { CancelTyping(); return true; }
        if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.Tab))
        {
            CommitTyping();
            return true;
        }

        bool fraction = typeSetting != null && typeSetting.type == MapSetting.Fraction;
        bool wasFresh = typeFresh;
        foreach (char ch in Input.inputString ?? "")
        {
            if (ch == '\b')
            {
                if (typeFresh) { typeText = ""; typeFresh = false; }
                else if (typeText.Length > 0) typeText = typeText.Substring(0, typeText.Length - 1);
                continue;
            }
            bool separator = fraction && (ch == ',' || ch == '.');
            if (!char.IsDigit(ch) && !separator) continue;
            if (typeFresh) { typeText = ""; typeFresh = false; }
            if (separator && typeText.IndexOf(',') >= 0) continue;
            if (separator && typeText.Length == 0) typeText = "0";   // „,5” = „0,5”
            if (typeText.Length < 6) typeText += separator ? ',' : ch;
        }
        if (wasFresh != typeFresh) RefreshBottom();
        if (typeLabel != null)
        {
            bool caret = !typeFresh && (int)(Time.unscaledTime * 2f) % 2 == 0;
            typeLabel.text = typeText + (caret ? "|" : "");
        }
        return true;
    }

    // ------------------------------------------------------------------
    //  Zmiana ustawień
    // ------------------------------------------------------------------

    private void ApplyNumber(StageObject o, MapSetting s, float v)
    {
        if (o == null || !model.Data.objects.Contains(o)) return;
        v = MapObjects.Clamp(v, s);
        object value = s.type == MapSetting.Whole ? (object)(double)Mathf.RoundToInt(v) : Math.Round((double)v, 2);
        EndStroke(false);
        OpenStep(s.label + ": " + MapElements.NameOf(o.prefab));
        model.SetProp(o, s.path, s.component, s.field, value);
        CloseStep();
        RefreshBottom();
    }

    private void ApplyOption(StageObject o, MapSetting s, int index)
    {
        if (o == null || !model.Data.objects.Contains(o) || index < 0 || index >= s.options.Count) return;
        var opt = s.options[index];
        EndStroke(false);
        OpenStep(s.label + ": " + MapElements.NameOf(o.prefab));
        model.SetProp(o, s.path, s.component, s.field, opt.value);
        if (s.field2 != null) model.SetProp(o, s.path, s.component, s.field2, opt.value2);
        if (s.field == "isExtendedAtStart") FitCycle(o, MapObjects.Of(o));   // kroki cyklu zaczynają od przeciwnego stanu
        // dekoracja z powrotem „do siatki” – wraca na środek swojego pola
        if (s.field == "snapToGrid" && opt.value is bool && (bool)opt.value)
            model.MoveObject(o, MapModel.CellCenter(MapModel.CellOf(o.position)));
        CloseStep();
        RefreshBottom();
    }

    private void SetGroup(StageObject o, int group)
    {
        var k = MapObjects.Of(o);
        if (k.family == null || !model.Data.objects.Contains(o)) return;
        group = Mathf.Clamp(group, 0, MaxGroup);
        EndStroke(false);
        OpenStep("Numer grupy: " + MapElements.NameOf(o.prefab));
        model.SetProp(o, "", k.groupComponent, "groupId", (double)group);
        CloseStep();
        RefreshBottom();
    }

    // ------------------------------------------------------------------
    //  Grupy i łączenie
    // ------------------------------------------------------------------

    private void CountGroup(string family, int group, out int controllers, out int targets)
    {
        controllers = 0;
        targets = 0;
        foreach (var o in model.Data.objects)
        {
            var k = MapObjects.Of(o);
            if (k.family != family || MapObjects.GroupOf(o, k) != group) continue;
            if (k.role == LinkRole.Controller) controllers++; else targets++;
        }
    }

    /// <summary>Obiekt bez drugiej strony: przycisk bez klocków, klocek bez przycisku, teleport bez pary.</summary>
    private static bool Lonely(MapObjectKind k, int controllers, int targets)
    {
        if (k.targetsName == null) return controllers < 2;
        return k.role == LinkRole.Controller ? targets == 0 : controllers == 0;
    }

    /// <summary>Najmniejszy numer grupy (od 1), którego w tej rodzinie nikt nie używa.</summary>
    private int FreshGroup(string family, StageObject except)
    {
        var used = new HashSet<int>();
        foreach (var o in model.Data.objects)
        {
            if (o == except) continue;
            var k = MapObjects.Of(o);
            if (k.family == family) used.Add(MapObjects.GroupOf(o, k));
        }
        int n = 1;
        while (used.Contains(n)) n++;
        return n;
    }

    /// <summary>
    /// Nowy obiekt z palety: przycisk (wejście teleportu…) dostaje własny, wolny numer grupy, a klocek (wyjście…)
    /// numer 0 – dzięki temu nic nie łączy się samo; połączenia robi autor. Nowa istota zabijająca nie ma trasy.
    /// </summary>
    private void InitPlaced(StageObject o)
    {
        var k = MapObjects.Of(o);
        // nowa jednostka zawsze bez broni (Damian, 21.12.2026) – broń wybiera się w panelu
        foreach (var s in k.settings)
            if (s.field == "equippedWeapon" && MapObjects.Get(o, s) != null) model.SetProp(o, s.path, s.component, s.field, null);
        if (k.family != null)
            model.SetProp(o, "", k.groupComponent, "groupId", (double)(k.role == LinkRole.Controller ? FreshGroup(k.family, o) : 0));
        if (autoLink != null && held != null && held.Id == autoLink.elementId && k.family == autoLink.family)
        {
            // stawiany z przycisku „Dodaj …”: grupa przycisku i na początku wysunięty (klocki, mosty)
            model.SetProp(o, "", k.groupComponent, "groupId", (double)autoLink.group);
            foreach (var s in k.settings)
                if (s.field == "isExtendedAtStart") model.SetProp(o, s.path, s.component, s.field, true);
            FitCycle(o, k);
        }
        if (k.creature)
            for (int i = 1; i < k.routeFixed.Count; i++)
                model.SetProp(o, k.routeFixed[i], "Transform", "localPosition", Vec(0f, 0f));
    }

    private static List<object> Vec(float x, float y) { return StageJson.Arr((double)x, (double)y, 0d); }

    // ------------------------------------------------------------------
    //  Strzałka zmienna: typ góra-dół ↔ prawo-lewo (prośba Damiana z 20.12.2026)
    // ------------------------------------------------------------------

    /// <summary>Druga strzałka zmienna (inny typ, ta sama rodzina) z palety albo null.</summary>
    private static MapElement OtherArrowType(MapObjectKind k)
    {
        if (k == null || k.family != "yellow" || k.role != LinkRole.Target) return null;
        foreach (var e in MapElements.All)
        {
            if (e.isTile || e.category == null) continue;
            var tk = MapObjects.Of(e.key);
            if (tk.family == "yellow" && tk.role == LinkRole.Target && tk.groupComponent != k.groupComponent) return e;
        }
        return null;
    }

    private static string ArrowTypeName(MapObjectKind k)
    {
        return k.groupComponent != null && k.groupComponent.Contains("UpDown") ? "góra i dół" : "prawo i lewo";
    }

    /// <summary>Wiersz „Typ” przy strzałce zmiennej – klik przełącza (jak „Na początku” przy klocku).</summary>
    private float PanelArrowType(float y, StageObject o, MapObjectKind k)
    {
        var other = OtherArrowType(k);
        if (other == null) return y;
        var t = HudUi.Label("Label", bottomBody, "Typ", 16, HudUi.Ink);
        HudUi.Place(t.rectTransform, 14f, y, 108f, 44f);
        const float x = 124f;
        float w = ContentW - 14f - x;
        var hot = Button("ArrowType", bottomBody, x, y, w, 44f, null, 16, HudUi.Cream, HudUi.Ink, () => SwapArrowType(o, other), null, 12,
                         "Kliknij, żeby zmienić na „" + ArrowTypeName(MapObjects.Of(other.key)) + "”");
        hot.rightClick = () => SwapArrowType(o, other);   // dwa typy – PPM robi to samo co LPM
        var lt = HudUi.Label("Text", hot.rt, "", 16, HudUi.Ink);
        HudUi.Stretch(lt.rectTransform, 12f, 0f, 36f, 0f);
        FitText(lt, ArrowTypeName(k), w - 50f);
        var icon = HudUi.Img("Chevron", hot.rt, HudUi.Icon("redo", 2.6f), HudUi.Ink);
        HudUi.Place(icon, w - 14f - 18f, 13f, 18f, 18f);
        return y + 50f;
    }

    /// <summary>
    /// Zamienia strzałkę na drugi typ: ten sam numer obiektu, miejsce i numer grupy; kierunek na początku wraca do
    /// domyślnego nowego typu (góra-dół: w górę, prawo-lewo: w prawo).
    /// </summary>
    private void SwapArrowType(StageObject o, MapElement other)
    {
        if (o == null || other == null || !model.Data.objects.Contains(o)) return;
        var k = MapObjects.Of(o);
        int g = MapObjects.GroupOf(o, k);
        EndStroke(false);
        OpenStep("Typ strzałki: " + MapElements.NameOf(o.prefab));
        foreach (var p in new List<StageProp>(o.props))
            if (p.component == k.groupComponent) model.ClearProp(o, p.path, p.component, p.field);
        model.SetPrefab(o, other.key, MapElements.FileName(other.key));
        var nk = MapObjects.Of(o);
        if (nk.groupComponent != null && g != nk.groupDefault) model.SetProp(o, "", nk.groupComponent, "groupId", (double)g);
        CloseStep();
        RefreshAll();
    }

    // ------------------------------------------------------------------
    //  Pole rozbrojenia: jednorazowe ↔ wielorazowe (prośba Damiana z 20.12.2026)
    // ------------------------------------------------------------------

    private const string DisarmSingle = "Disarm_Single", DisarmReusable = "Disarm_Reusable";

    /// <summary>Wiersz „Rodzaj” przy polu rozbrojenia – klik (LPM albo PPM) zamienia na drugi rodzaj.</summary>
    private float PanelDisarmType(float y, StageObject o)
    {
        string file = MapElements.FileName(o.prefab);
        bool single = file == DisarmSingle;
        if (!single && file != DisarmReusable) return y;
        MapElement other = null;
        string want = single ? DisarmReusable : DisarmSingle;
        foreach (var e in MapElements.All)
            if (!e.isTile && MapElements.FileName(e.key) == want) { other = e; break; }
        if (other == null) return y;
        var t = HudUi.Label("Label", bottomBody, "Rodzaj", 16, HudUi.Ink);
        HudUi.Place(t.rectTransform, 14f, y, 108f, 44f);
        const float x = 124f;
        float w = ContentW - 14f - x;
        System.Action swap = () => SwapDisarm(o, other);
        var hot = Button("DisarmType", bottomBody, x, y, w, 44f, null, 16, HudUi.Cream, HudUi.Ink, swap, null, 12,
                         "Kliknij, żeby zmienić na „" + (single ? "wielorazowe" : "jednorazowe") + "”");
        hot.rightClick = swap;
        var lt = HudUi.Label("Text", hot.rt, "", 16, HudUi.Ink);
        HudUi.Stretch(lt.rectTransform, 12f, 0f, 36f, 0f);
        FitText(lt, single ? "jednorazowe" : "wielorazowe", w - 50f);
        var icon = HudUi.Img("Chevron", hot.rt, HudUi.Icon("redo", 2.6f), HudUi.Ink);
        HudUi.Place(icon, w - 14f - 18f, 13f, 18f, 18f);
        return y + 50f;
    }

    /// <summary>Wiersz „Wygląd” przy dziurze i kopcu – jak przy małej skale: LPM następny, PPM poprzedni (Damian, 23.12.2026).</summary>
    private float PanelHoleLook(float y, StageObject o)
    {
        var looks = view.HoleLooks(o);
        int count = looks != null ? looks.CompleteCount : 0;
        if (count < 2) return y;   // np. dziura w lodzie ma tylko jeden wygląd
        var saved = o.FindProp(nameof(Hole), "appearanceVariantIndex");
        int index = looks.PickVariant(saved != null ? System.Convert.ToInt32(saved.value) : -1, o.id);
        var t = HudUi.Label("Label", bottomBody, "Wygląd", 16, HudUi.Ink);
        HudUi.Place(t.rectTransform, 14f, y, 108f, 44f);
        const float x = 124f;
        float w = ContentW - 14f - x;
        var hot = Button("HoleLook", bottomBody, x, y, w, 44f, null, 16, HudUi.Cream, HudUi.Ink, () => SetHoleLook(o, (index + 1) % count), null, 12,
                         "LPM: następny wygląd · PPM: poprzedni");
        hot.rightClick = () => SetHoleLook(o, (index - 1 + count) % count);
        var lt = HudUi.Label("Text", hot.rt, "", 16, HudUi.Ink);
        HudUi.Stretch(lt.rectTransform, 12f, 0f, 36f, 0f);
        FitText(lt, "wygląd " + (index + 1) + " z " + count, w - 50f);
        var icon = HudUi.Img("Chevron", hot.rt, HudUi.Icon("redo", 2.6f), HudUi.Ink);
        HudUi.Place(icon, w - 14f - 18f, 13f, 18f, 18f);
        return y + 50f;
    }

    private void SetHoleLook(StageObject o, int index)
    {
        if (o == null || !model.Data.objects.Contains(o)) return;
        EndStroke(false);
        OpenStep("Wygląd: " + MapElements.NameOf(o.prefab));
        model.SetProp(o, "", nameof(Hole), "appearanceVariantIndex", (double)index);
        CloseStep();
        RefreshAll();
    }

    /// <summary>Podmiana prefabu pola rozbrojenia: ten sam numer obiektu, miejsce i ustawienia; z „Cofnij”.</summary>
    private void SwapDisarm(StageObject o, MapElement other)
    {
        if (o == null || other == null || !model.Data.objects.Contains(o)) return;
        EndStroke(false);
        OpenStep("Rodzaj rozbrojenia: " + MapElements.NameOf(o.prefab));
        model.SetPrefab(o, other.key, MapElements.FileName(other.key));
        CloseStep();
        RefreshAll();
    }

    // ------------------------------------------------------------------
    //  „Dodaj klocek / most / przełącznik” przy przycisku (prośba Damiana z 20.12.2026)
    // ------------------------------------------------------------------

    private sealed class AutoLink
    {
        public string family, elementId;
        public int group;
    }

    private AutoLink autoLink;   // stawianie elementów połączonych z przyciskiem; kończy się przy odłożeniu elementu

    /// <summary>
    /// Przyciski „Dodaj …” dla zaznaczonego obiektu: przycisk – klocek / most / przełącznik; teleport jednokierunkowy
    /// i jednorazowy (wejście) – wyjście; dwukierunkowy – drugi teleport („Dodaj wyjście”); tajne przejście – dwie
    /// pozostałe części (wejście, wyjście, wyzwalacz). Prośba Damiana z 20.12.2026.
    /// </summary>
    private List<KeyValuePair<string, MapElement>> LinkedAdds(MapObjectKind k)
    {
        var list = new List<KeyValuePair<string, MapElement>>();
        if (k == null || k.family == null) return list;
        switch (k.family)
        {
            case "tp1":
            case "tp3":
                if (k.role == LinkRole.Controller) AddPart(list, "Dodaj wyjście", k.family, k.groupComponent + "_Exit");
                break;
            case "tp2":
                AddPart(list, "Dodaj wyjście", k.family, k.groupComponent);
                break;
            case "tpm":
                if (k.groupComponent != "Teleport_MysteryEntrance") AddPart(list, "Dodaj wejście", k.family, "Teleport_MysteryEntrance");
                if (k.groupComponent != "Teleport_MysteryExit") AddPart(list, "Dodaj wyjście", k.family, "Teleport_MysteryExit");
                if (k.groupComponent != "Teleport_MysteryTrigger") AddPart(list, "Dodaj wyzwalacz", k.family, "Teleport_MysteryTrigger");
                break;
            default:
                var target = LinkedTargetFor(k);
                if (target != null) list.Add(new KeyValuePair<string, MapElement>(AddLinkedLabel(k.family), target));
                break;
        }
        return list;
    }

    /// <summary>Element z palety z tej rodziny, którego skrypt grupy nazywa się component (np. Teleport_OneWay_Exit).</summary>
    private static void AddPart(List<KeyValuePair<string, MapElement>> list, string label, string family, string component)
    {
        foreach (var e in MapElements.All)
        {
            if (e.isTile) continue;   // także elementy schowane z palety (wyjścia i wyzwalacz teleportów)
            var tk = MapObjects.Of(e.key);
            if (tk.family == family && tk.groupComponent == component)
            {
                list.Add(new KeyValuePair<string, MapElement>(label, e));
                return;
            }
        }
    }

    private static string AddLinkedLabel(string family)
    {
        return family == "blue" ? "Dodaj most" : family == "yellow" ? "Dodaj przełącznik" : "Dodaj klocek";
    }

    /// <summary>
    /// Element z palety, który przycisk steruje (ta sama rodzina, rola „klocek”), albo null. Przy kilku wariantach:
    /// strzałka zmienna góra-dół, a dla klocków – wariant z ustawieniem „Na początku” (wysunięty / schowany).
    /// </summary>
    private MapElement LinkedTargetFor(MapObjectKind k)
    {
        if (k == null || k.role != LinkRole.Controller || k.family == null || k.family.StartsWith("tp", StringComparison.Ordinal)) return null;
        MapElement best = null;
        int bestScore = int.MinValue;
        foreach (var e in MapElements.All)
        {
            if (e.isTile || e.category == null || !MapElements.AppliesToWorld(e, model.Data.world)) continue;
            var tk = MapObjects.Of(e.key);
            if (tk.family != k.family || tk.role != LinkRole.Target) continue;
            int score = 0;
            if (tk.groupComponent != null && tk.groupComponent.Contains("UpDown")) score += 10;
            foreach (var s in tk.settings) if (s.field == "isExtendedAtStart") score += 5;
            if (e.key.Contains("Hidden")) score -= 3;
            if (score > bestScore) { best = e; bestScore = score; }
        }
        return best;
    }

    private void StartAddLinked(StageObject button, MapElement target)
    {
        var k = MapObjects.Of(button);
        if (k.family == null || target == null || !model.Data.objects.Contains(button)) return;
        int g = MapObjects.GroupOf(button, k);
        if (g == 0)
        {
            g = FreshGroup(k.family, button);
            SetGroup(button, g);
        }
        Hold(target);
        if (tool != Tool.Brush) SetTool(Tool.Brush);
        autoLink = new AutoLink { family = k.family, group = g, elementId = target.Id };
        RefreshBottom();
        Toast("Klikaj na mapie, żeby stawiać: " + target.name.ToLower() + " – grupa " + g + ". Esc kończy.");
    }

    /// <summary>Tryb łączenia: klik w element tej samej rodziny dołącza go do grupy zaznaczonego obiektu albo odłącza.</summary>
    private void LinkClick(Vector2Int cell, bool detachOnly)
    {
        var k = MapObjects.Of(selected);
        if (k.family == null) return;

        StageObject target = null;
        MapObjectKind tk = null;
        var objs = model.ObjectsAt(cell);
        for (int i = objs.Count - 1; i >= 0; i--)
        {
            if (objs[i] == selected) continue;
            var ok = MapObjects.Of(objs[i]);
            if (ok.family != k.family) continue;
            target = objs[i];
            tk = ok;
            break;
        }
        if (target == null)
        {
            if (!detachOnly && cell != MapModel.CellOf(selected.position))
                Toast("Tu nie ma nic, co da się połączyć z tym obiektem (" + k.linkHint.Replace("LPM – ", "") + ").");
            return;
        }

        int g = MapObjects.GroupOf(selected, k);
        int tg = MapObjects.GroupOf(target, tk);
        bool member = tg == g && g != 0;      // grupa 0 to „bez grupy”
        string name = MapElements.NameOf(target.prefab);

        // Liczy się numer przycisku (wejścia): gdy zaznaczony jest klocek, a kliknięty przycisk, to klocek zmienia grupę.
        bool selectedFollows = k.role == LinkRole.Target && tk.role == LinkRole.Controller;
        var mover = selectedFollows ? selected : target;
        var moverKind = selectedFollows ? k : tk;

        if (member)
        {
            OpenStep("Odłączenie: " + name);
            model.SetProp(mover, "", moverKind.groupComponent, "groupId",
                          (double)(moverKind.role == LinkRole.Controller ? FreshGroup(k.family, mover) : 0));
            CloseStep();
            Toast("Odłączono: " + name + ".");
            return;
        }
        if (detachOnly) return;

        OpenStep("Połączenie: " + name);
        var keeper = selectedFollows ? target : selected;
        var keeperKind = selectedFollows ? tk : k;
        int group = selectedFollows ? tg : g;
        if (group == 0)
        {
            // ten, którego numer ma zostać, nie ma jeszcze grupy – dostaje własny, wolny numer
            group = FreshGroup(k.family, null);
            model.SetProp(keeper, "", keeperKind.groupComponent, "groupId", (double)group);
        }
        model.SetProp(mover, "", moverKind.groupComponent, "groupId", (double)group);
        CloseStep();
        Toast("Połączono: " + name + " – grupa " + group + ".");
    }

    // ------------------------------------------------------------------
    //  Tryby
    // ------------------------------------------------------------------

    private void EnterMode(Mode m)
    {
        if (selected == null) return;
        EndStroke(false);
        CommitTyping();
        if (m != Mode.Secret) held = null;
        if (m == Mode.Secret && tool == Tool.Rect) tool = Tool.Brush;
        mode = m;
        dragPoint = -1;
        RefreshAll();
    }

    private void ExitMode()
    {
        if (mode == Mode.None) return;
        EndStroke(false);
        mode = Mode.None;
        dragPoint = -1;
        RefreshAll();
    }

    /// <summary>Mysz na mapie, gdy trwa któryś z trybów (zamiast zwykłego stawiania i zaznaczania).</summary>
    private void BeginModeStroke(int button, Vector2Int cell)
    {
        var k = MapObjects.Of(selected);
        switch (mode)
        {
            case Mode.Link:
                LinkClick(cell, button == 1);
                break;

            case Mode.Route:
                if (!k.hasRoute) break;
                var route = RouteCells(selected);
                int at = route.LastIndexOf(cell);
                if (button == 1)
                {
                    if (at >= 0) RemoveRoutePoint(selected, k, route, at);
                    break;
                }
                if (at >= 0)
                {
                    stroke = Stroke.RoutePoint;
                    dragPoint = at;
                    RefreshMarks();
                }
                else AddRoutePoint(selected, k, route, cell);
                break;

            case Mode.Guard:
                if (button == 0 && k.guard) stroke = Stroke.GuardRect;
                break;

            case Mode.Secret:
                if (k.secretComponent != null) SecretClick(selected, k, cell, button == 1);
                break;
        }
    }

    // ------------------------------------------------------------------
    //  Trasy
    // ------------------------------------------------------------------

    private Vector2Int RouteStart(StageObject o)
    {
        var info = view.InfoOf(o);
        return MapModel.CellOf(o.position + (info != null ? (Vector3)info.start : Vector3.zero));
    }

    /// <summary>Punkty trasy po punkcie startu (pola mapy), bez powtórzeń pod rząd – tak jak policzy je gra.</summary>
    private List<Vector2Int> RouteCells(StageObject o)
    {
        var list = new List<Vector2Int>();
        var info = view.InfoOf(o);
        if (info == null) return list;
        Vector2Int prev = RouteStart(o);
        foreach (var p in info.route)
        {
            var c = MapModel.CellOf(o.position + (Vector3)p);
            if (c == prev) continue;
            list.Add(c);
            prev = c;
        }
        return list;
    }

    private bool RouteLoops(StageObject o, MapObjectKind k)
    {
        if (k.routeMode == null) return false;
        return MapObjects.Get(o, k.routeMode) as string == "Loop";
    }

    private void AddRoutePoint(StageObject o, MapObjectKind k, List<Vector2Int> route, Vector2Int cell)
    {
        if (!model.InBounds(cell)) return;
        Vector2Int last = route.Count > 0 ? route[route.Count - 1] : RouteStart(o);
        if (cell == last) return;
        if (route.Count >= MaxRoutePoints) { Toast("Trasa może mieć najwyżej " + MaxRoutePoints + " punktów.", true); return; }
        route.Add(cell);
        OpenStep("Trasa: nowy punkt");
        WriteRoute(o, k, route);
        CloseStep();
    }

    private void RemoveRoutePoint(StageObject o, MapObjectKind k, List<Vector2Int> route, int index)
    {
        route.RemoveAt(index);
        OpenStep("Trasa: usunięty punkt");
        WriteRoute(o, k, route);
        CloseStep();
    }

    private void ClearRoute(StageObject o)
    {
        var k = MapObjects.Of(o);
        if (!k.hasRoute || RouteCells(o).Count == 0) return;
        EndStroke(false);
        OpenStep("Trasa: wyczyszczona");
        WriteRoute(o, k, new List<Vector2Int>());
        CloseStep();
    }

    /// <summary>Przeciąganie punktu trasy (w ramach jednego kroku „Cofnij”). Punkt nie wchodzi na sąsiedni punkt trasy.</summary>
    private void DragRoutePoint(Vector2Int cell)
    {
        var k = MapObjects.Of(selected);
        var route = RouteCells(selected);
        if (dragPoint < 0 || dragPoint >= route.Count || !model.InBounds(cell)) return;
        Vector2Int prev = dragPoint > 0 ? route[dragPoint - 1] : RouteStart(selected);
        if (cell == prev || (dragPoint + 1 < route.Count && cell == route[dragPoint + 1])) return;
        route[dragPoint] = cell;
        OpenStep("Trasa: przesunięty punkt");
        WriteRoute(selected, k, route);
        RefreshMarks();
    }

    /// <summary>
    /// Zapisuje trasę w danych obiektu tak, jak czyta ją gra. Towarzysz: punkty to podobiekty „PatrolPoints”
    /// (jego własne pole jest początkiem). Istota zabijająca: pierwszy punkt to jej pole; punkty, które prefab
    /// już ma („Point 1”, „Point 2”), dostają położenia, kolejne są dopisywane jako podobiekty.
    /// </summary>
    private void WriteRoute(StageObject o, MapObjectKind k, List<Vector2Int> extra)
    {
        // kolejne takie same pola nic nie znaczą
        for (int i = extra.Count - 1; i > 0; i--)
            if (extra[i] == extra[i - 1]) extra.RemoveAt(i);

        var added = new List<StageChild>();
        Vector2Int start = RouteStart(o);
        while (extra.Count > 0 && extra[0] == start) extra.RemoveAt(0);

        if (k.creature)
        {
            // istota stoi na swoim pierwszym punkcie – sprowadzamy ją tam razem z obrazkiem i początkiem trasy
            Vector3 startPos = MapModel.CellCenter(start);
            startPos.z = o.position.z;
            if (o.position != startPos) model.MoveObject(o, startPos);
            foreach (string path in k.zeroPaths) model.SetProp(o, path, "Transform", "localPosition", Vec(0f, 0f));

            var all = new List<Vector2Int> { start };
            all.AddRange(extra);
            for (int i = 0; i < k.routeFixed.Count; i++)
            {
                var c = all[Mathf.Min(i, all.Count - 1)];
                model.SetProp(o, k.routeFixed[i], "Transform", "localPosition", Vec(c.x - start.x, c.y - start.y));
            }
            for (int i = k.routeFixed.Count; i < all.Count; i++)
                added.Add(new StageChild
                {
                    parent = k.routeParent, name = "Point " + (i + 1), siblingIndex = i,
                    localPosition = new Vector3(all[i].x - start.x, all[i].y - start.y, 0f)
                });
        }
        else
        {
            for (int i = 0; i < extra.Count; i++)
                added.Add(new StageChild
                {
                    parent = k.routeParent, name = "Point " + (i + 1), siblingIndex = i,
                    localPosition = new Vector3(extra[i].x - start.x, extra[i].y - start.y, 0f)
                });
        }
        model.SetChildren(o, MergeChildren(o.children, k.routeParent, added));
    }

    /// <summary>Lista podobiektów z podmienionymi punktami jednej trasy; pozostałe podobiekty zostają.</summary>
    private static List<StageChild> MergeChildren(List<StageChild> old, string parentPath, List<StageChild> added)
    {
        var result = new List<StageChild>();
        var map = new Dictionary<int, int>();
        for (int i = 0; i < old.Count; i++)
        {
            var ch = old[i];
            string p = ch.parent ?? "";
            if (p == parentPath) continue;
            if (p.StartsWith("@", StringComparison.Ordinal))
            {
                int n, nn;
                if (!int.TryParse(p.Substring(1), out n) || !map.TryGetValue(n, out nn)) continue;   // podobiekt usuniętego punktu
                ch = new StageChild { parent = "@" + nn, name = ch.name, localPosition = ch.localPosition, siblingIndex = ch.siblingIndex };
            }
            map[i] = result.Count;
            result.Add(ch);
        }
        result.AddRange(added);
        return result;
    }

    // ------------------------------------------------------------------
    //  Pole pilnowania
    // ------------------------------------------------------------------

    private bool GuardCells(StageObject o, out Vector2Int min, out Vector2Int max)
    {
        min = max = Vector2Int.zero;
        var info = o != null ? view.InfoOf(o) : null;
        if (info == null || !info.hasGuard || !MapObjects.Of(o).guard) return false;
        var a = MapModel.CellOf(o.position + (Vector3)info.cornerA);
        var b = MapModel.CellOf(o.position + (Vector3)info.cornerB);
        min = Vector2Int.Min(a, b);
        max = Vector2Int.Max(a, b);
        return true;
    }

    private void ApplyGuard(Vector2Int a, Vector2Int b)
    {
        var o = selected;
        var k = MapObjects.Of(o);
        if (o == null || !k.guard) return;
        var org = model.Origin;
        var size = model.Size;
        a = new Vector2Int(Mathf.Clamp(a.x, org.x, org.x + size.x - 1), Mathf.Clamp(a.y, org.y, org.y + size.y - 1));
        b = new Vector2Int(Mathf.Clamp(b.x, org.x, org.x + size.x - 1), Mathf.Clamp(b.y, org.y, org.y + size.y - 1));
        Vector3 pa = MapModel.CellCenter(a) - o.position, pb = MapModel.CellCenter(b) - o.position;

        OpenStep("Pole pilnowania");
        model.SetProp(o, k.cornerA, "Transform", "localPosition", Vec(pa.x, pa.y));
        model.SetProp(o, k.cornerB, "Transform", "localPosition", Vec(pb.x, pb.y));
        CloseStep();

        var min = Vector2Int.Min(a, b);
        var max = Vector2Int.Max(a, b);
        var c = MapModel.CellOf(o.position);
        if (c.x < min.x || c.x > max.x || c.y < min.y || c.y > max.y)
            Toast("Strażnik stoi poza swoim polem pilnowania – w grze zachowa się jak atakująco-powracający.", true);
    }

    // ------------------------------------------------------------------
    //  Ukryte przedmioty
    // ------------------------------------------------------------------

    /// <summary>Czy na polu jest kopiec (zasypana dziura) albo skała, którą da się rozbić.</summary>
    private bool CanHide(Vector2Int c)
    {
        var objs = model.ObjectsAt(c);
        for (int i = 0; i < objs.Count; i++)
            if (MapObjects.Of(objs[i]).mound) return true;
        foreach (var l in model.Data.layers)
        {
            string key;
            if (l.tiles.TryGetValue(c, out key) && MapObjects.IsBreakable(key)) return true;
        }
        return false;
    }

    /// <summary>Po zmianie na polu: przedmiot nie może być ukryty w niczym.</summary>
    private void FixHidden(Vector2Int c)
    {
        if (model.HiddenAt(c) != null && !CanHide(c)) model.SetHidden(c, null);
    }

    private void HideItem(MapElement e, Vector2Int c)
    {
        if (!model.SetHidden(c, catalog.SharedKey(e.key) ?? e.key) || hiddenToastShown) return;
        hiddenToastShown = true;
        Toast("Przedmiot został ukryty – pojawi się w grze po odkopaniu kopca albo rozbiciu skały.");
    }

    // ------------------------------------------------------------------
    //  Klocek czasowy: kroki cyklu
    // ------------------------------------------------------------------

    private sealed class CycleStep
    {
        public bool show;
        public float duration;
        public bool wait;   // „czekanie na początku”: krok w stanie początkowym przed pierwszą zmianą (22.12.2026)
    }

    /// <summary>Kroki cyklu w postaci, w jakiej je widać (na przemian od stanu początkowego).</summary>
    private static List<CycleStep> CycleOf(StageObject o, MapObjectKind k)
    {
        var steps = ReadCycle(o, k);
        Alternate(steps, StartsExtended(o, k));
        return steps;
    }

    /// <summary>Opis pola pod kursorem: wszystkie kroki klocka czasowego (do 10).</summary>
    private static string CycleHover(StageObject o, MapObjectKind k)
    {
        return k.timedComponent == null ? null : CycleSummary(CycleOf(o, k), MaxCycleSteps);
    }

    private static List<CycleStep> ReadCycle(StageObject o, MapObjectKind k)
    {
        var list = new List<CycleStep>();
        var p = o.FindProp(k.timedComponent, "cycleSteps", "");
        var src = StageJson.AsList(p != null ? p.value : k.timedDefault);
        if (src == null) return list;
        foreach (var item in src)
        {
            var d = StageJson.AsObj(item);
            if (d == null) continue;
            object action = StageJson.Get(d, "action");
            bool show = action is string ? (string)action == "Show" : StageJson.ToInt(action) == 1;
            list.Add(new CycleStep { show = show, duration = StageJson.GetFloat(d, "duration") });
        }
        return list;
    }

    /// <summary>Czy klocek jest na początku etapu wysunięty (ustawienie „Na początku”).</summary>
    private static bool StartsExtended(StageObject o, MapObjectKind k)
    {
        foreach (var s in k.settings)
            if (s.field == "isExtendedAtStart")
            {
                object v = MapObjects.Get(o, s);
                return v is bool ? (bool)v : StageJson.ToInt(v) == 1;
            }
        return false;
    }

    /// <summary>
    /// Kroki cyklu na przemian, zaczynając od stanu przeciwnego do początkowego (prośba Damiana z 20.12.2026):
    /// wysunięty na początku → schowaj, wysuń, schowaj…; schowany → wysuń, schowaj, wysuń…
    /// </summary>
    /// <param name="steps">kroki z pliku; pierwszy krok w stanie początkowym to „czekanie” (zostaje jak jest)</param>
    private static void Alternate(List<CycleStep> steps, bool extendedAtStart)
    {
        float wait = SplitWait(steps, extendedAtStart);
        AlternateRest(steps, extendedAtStart);
        if (wait > 0f) steps.Insert(0, new CycleStep { show = extendedAtStart, duration = wait, wait = true });
    }

    /// <summary>Kroki po „czekaniu”: na przemian, pierwszy przeciwny do stanu początkowego.</summary>
    private static void AlternateRest(List<CycleStep> steps, bool extendedAtStart)
    {
        for (int i = 0; i < steps.Count; i++) { steps[i].show = (i % 2 == 0) != extendedAtStart; steps[i].wait = false; }
    }

    /// <summary>
    /// Zdejmuje z listy „czekanie na początku” i zwraca jego czas (0 = brak). W pliku to zwykły krok z akcją równą
    /// stanowi początkowemu (np. „Show” przy klocku wysuniętym) – w grze klocek po prostu zostaje, jak był.
    /// </summary>
    private static float SplitWait(List<CycleStep> steps, bool extendedAtStart)
    {
        if (steps.Count == 0 || steps[0].show != extendedAtStart) return 0f;
        float d = steps[0].duration;
        steps.RemoveAt(0);
        return d;
    }

    private static List<object> CycleValue(List<CycleStep> steps)
    {
        var value = new List<object>();
        foreach (var s in steps)
            value.Add(StageJson.Obj("action", s.show ? "Show" : "Hide", "duration", Math.Round((double)Mathf.Clamp(s.duration, 0f, 600f), 2)));
        return value;
    }

    /// <summary>Poprawia zapisane kroki do zasady naprzemienności (w otwartym kroku „Cofnij”); bez zmian nic nie zapisuje.</summary>
    private void FitCycle(StageObject o, MapObjectKind k)
    {
        if (o == null || k == null || k.timedComponent == null) return;
        var steps = ReadCycle(o, k);
        var fixedSteps = ReadCycle(o, k);
        Alternate(fixedSteps, StartsExtended(o, k));
        bool changed = steps.Count != fixedSteps.Count;
        for (int i = 0; !changed && i < steps.Count; i++)
            if (steps[i].show != fixedSteps[i].show) changed = true;
        if (changed) model.SetProp(o, "", k.timedComponent, "cycleSteps", CycleValue(fixedSteps));
    }

    /// <summary>
    /// Kroki klocka czasowego na mapie: czas każdego kroku, czerwony = wysuń (zamyka pole), zielony = schowaj.
    /// Więcej niż 3 kroki: dwa pierwsze i ciemny znaczek „+N”; całość w opisie pola pod kursorem i w panelu.
    /// </summary>
    private static MapEditorView.TimerMark CycleMark(StageObject o, MapObjectKind k)
    {
        var steps = CycleOf(o, k);
        int shown = steps.Count <= 3 ? steps.Count : 2;
        var t = new MapEditorView.TimerMark { cell = MapModel.CellOf(o.position), values = new string[Mathf.Min(3, steps.Count)] };
        t.tones = new int[t.values.Length];
        for (int i = 0; i < shown; i++)
        {
            t.values[i] = Seconds(steps[i].duration);
            t.tones[i] = steps[i].wait ? 0 : steps[i].show ? 1 : 2;   // jasna – czekanie na początku
        }
        if (steps.Count > 3)
        {
            t.values[2] = "+" + (steps.Count - 2);
            t.tones[2] = 3;
        }
        return t;
    }

    private void WriteCycle(StageObject o, MapObjectKind k, List<CycleStep> steps, string label)
    {
        Alternate(steps, StartsExtended(o, k));
        var value = new List<object>();
        foreach (var s in steps)
            value.Add(StageJson.Obj("action", s.show ? "Show" : "Hide", "duration", Math.Round((double)Mathf.Clamp(s.duration, 0f, 600f), 2)));
        OpenStep(label);
        model.SetProp(o, "", k.timedComponent, "cycleSteps", value);
        CloseStep();
        dialogDirty = true;
    }

    private static string CycleSummary(List<CycleStep> steps)
    {
        return CycleSummary(steps, 4);
    }

    private static string CycleSummary(List<CycleStep> steps, int max)
    {
        if (steps.Count == 0) return "brak kroków";
        var parts = new List<string>();
        for (int i = 0; i < steps.Count && i < max; i++)
            parts.Add((steps[i].wait ? "czeka " : steps[i].show ? "wysuń na " : "schowaj na ") + MapObjects.Fraction(steps[i].duration) + " s");
        if (steps.Count > max) parts.Add("…");
        return string.Join(" → ", parts.ToArray());
    }

    private void OpenCycleDialog()
    {
        if (selected == null || MapObjects.Of(selected).timedComponent == null) return;
        // starsze etapy mogły mieć kroki nie na przemian – poprawka jako osobny krok „Cofnij”
        EndStroke(false);
        OpenStep("Cykl klocka: wysuń / schowaj na przemian");
        FitCycle(selected, MapObjects.Of(selected));
        CloseStep();
        ShowDialog(BuildCycleDialog);
    }

    private void BuildCycleDialog()
    {
        var o = selected;
        var k = MapObjects.Of(o);
        bool ok = o != null && k.timedComponent != null;
        bool ext = ok && StartsExtended(o, k);
        var steps = ok ? ReadCycle(o, k) : new List<CycleStep>();
        // „czekanie na początku” osobnym wierszem; reszta kroków na przemian (wysuń / schowaj wynikają ze stanu początkowego)
        float wait = SplitWait(steps, ext);
        AlternateRest(steps, ext);
        System.Action<string> write = label =>
        {
            var all = new List<CycleStep>();
            if (wait > 0f) all.Add(new CycleStep { show = ext, duration = wait, wait = true });
            all.AddRange(steps);
            WriteCycle(o, k, all, label);
        };

        const float W = 640f;
        float H = 88f + 62f + 24f + 52f + steps.Count * 52f + 60f + 86f;
        var c = DialogBox("Cykl klocka czasowego", W, H);
        dialogEnter = CloseDialog;
        Paragraph(c, "Po naciśnięciu przycisku czasowego klocek najpierw czeka (zostaje " + (ext ? "wysunięty" : "schowany") +
                     "), potem wykonuje kroki po kolei – każdy trwa podany czas – a na końcu wraca do stanu z początku etapu. " +
                     "Wysuń i schowaj idą na przemian.",
                  28f, 78f, W - 66f, 74f, 15, HudUi.LabelBrown);

        float y = 88f + 62f + 24f - 12f;
        float total = wait;
        // czekanie na początku (0 = pierwsza zmiana od razu po naciśnięciu przycisku)
        RowLabel(c, "Najpierw", 28f, y, 80f);
        var waitLabel = HudUi.Label("Wait", c, ext ? "czeka wysunięty" : "czeka schowany", 16, HudUi.Ink, TextAnchor.MiddleCenter);
        HudUi.Place(waitLabel.rectTransform, 112f, y, 206f, 44f);
        Stepper(c, 338f, y, "cyw", MapObjects.Fraction(wait),
            d => { wait = Mathf.Clamp(wait + d * 0.5f, 0f, 600f); write("Cykl klocka: czekanie"); },
            v => { float f; if (float.TryParse(v.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out f)) { wait = Mathf.Clamp(f, 0f, 600f); write("Cykl klocka: czekanie"); } });
        RowLabel(c, "s", 496f, y, 20f);
        y += 52f;

        for (int i = 0; i < steps.Count; i++)
        {
            int n = i;
            var st = steps[i];
            total += st.duration;
            RowLabel(c, "Krok " + (i + 1), 28f, y, 80f);
            // bez wyboru: wysuń / schowaj ustawia edytor; liczba = jak długo ten stan trwa
            var act = HudUi.Label("Action", c, st.show ? "wysuń na" : "schowaj na", 16, HudUi.Ink, TextAnchor.MiddleCenter);
            HudUi.Place(act.rectTransform, 112f, y, 206f, 44f);
            Stepper(c, 338f, y, "cy" + i, MapObjects.Fraction(st.duration),
                d => { steps[n].duration = Mathf.Clamp(steps[n].duration + d * 0.5f, 0f, 600f); write("Cykl klocka"); },
                v => { float f; if (float.TryParse(v.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out f)) { steps[n].duration = Mathf.Clamp(f, 0f, 600f); write("Cykl klocka"); } });
            RowLabel(c, "s", 496f, y, 20f);
            Button("Remove", c, 540f, y, 44f, 44f, "×", 22, HudUi.Cream, HudUi.Ink,
                () => { steps.RemoveAt(n); focusId = null; write("Cykl klocka: usunięty krok"); }, null, 12, "Usuń krok");
            y += 52f;
        }

        if (ok && steps.Count < MaxCycleSteps)
            Button("Add", c, 28f, y + 4f, 190f, 44f, "+ Dodaj krok", 16, HudUi.Cream, HudUi.Ink, () =>
            {
                steps.Add(new CycleStep { duration = 2f });
                write("Cykl klocka: nowy krok");
            });
        var sum = HudUi.Label("Total", c, "Razem: " + MapObjects.Fraction(total) + " s", 16, HudUi.LabelBrown, TextAnchor.MiddleRight);
        HudUi.Place(sum.rectTransform, W - 66f - 200f + 28f, y + 4f, 200f, 44f);

        DialogButton(c, W - 10f - 28f - 190f, H - 10f - 24f - 52f, 190f, "Zamknij", 1, CloseDialog);
    }

    // ------------------------------------------------------------------
    //  Przycisk niespodzianka: zmiany kafelków
    // ------------------------------------------------------------------

    private sealed class SecretChange
    {
        public string layer = "";
        public Vector2Int cell;
        public string tileKey;       // null = nic do postawienia
        public bool remove;
        public float delay, duration = 5f;
    }

    private static List<SecretChange> ReadSecret(StageObject o, MapObjectKind k)
    {
        var list = new List<SecretChange>();
        var p = o.FindProp(k.secretComponent, "secretTiles", "");
        var src = StageJson.AsList(p != null ? p.value : k.secretDefault);
        if (src == null) return list;
        foreach (var item in src)
        {
            var d = StageJson.AsObj(item);
            if (d == null) continue;
            var map = StageJson.AsObj(StageJson.Get(d, "targetTilemap"));
            var pos = StageJson.AsList(StageJson.Get(d, "position"));
            list.Add(new SecretChange
            {
                layer = map != null ? StageJson.GetString(map, "$scene", "") : "",
                cell = pos != null && pos.Count >= 2 ? new Vector2Int(StageJson.ToInt(pos[0]), StageJson.ToInt(pos[1])) : Vector2Int.zero,
                tileKey = MapObjects.AssetKey(StageJson.Get(d, "tileToPlace")),
                remove = StageJson.GetBool(d, "removeOnActivate"),
                delay = StageJson.GetFloat(d, "startDelay"),
                duration = StageJson.GetFloat(d, "effectDuration", 5f)
            });
        }
        return list;
    }

    private void WriteSecret(StageObject o, MapObjectKind k, List<SecretChange> changes, string label)
    {
        var value = new List<object>();
        foreach (var ch in changes)
        {
            value.Add(StageJson.Obj(
                "targetTilemap", string.IsNullOrEmpty(ch.layer) ? null : StageJson.Obj("$scene", ch.layer, "c", "Tilemap"),
                "position", StageJson.Arr((double)ch.cell.x, (double)ch.cell.y, 0d),
                "tileToPlace", ch.tileKey != null ? StageJson.Obj("$asset", ch.tileKey) : null,
                "removeOnActivate", ch.remove,
                "startDelay", Math.Round((double)Mathf.Clamp(ch.delay, 0f, 600f), 2),
                "effectDuration", Math.Round((double)Mathf.Clamp(ch.duration, 0f, 600f), 2)));
        }
        OpenStep(label);
        model.SetProp(o, "", k.secretComponent, "secretTiles", value);
        CloseStep();
        dialogDirty = true;
    }

    /// <summary>
    /// Tryb zmian przycisku niespodzianki. LPM z kafelkiem z palety: ten kafelek pojawi się na polu. LPM z gumką:
    /// kafelek leżący na wierzchu pola zniknie. PPM: usuwa zmianę zapisaną na tym polu.
    /// </summary>
    private void SecretClick(StageObject o, MapObjectKind k, Vector2Int cell, bool removeChange)
    {
        var changes = ReadSecret(o, k);
        if (removeChange)
        {
            for (int i = changes.Count - 1; i >= 0; i--)
            {
                if (changes[i].cell != cell) continue;
                changes.RemoveAt(i);
                WriteSecret(o, k, changes, "Niespodzianka: usunięta zmiana");
                return;
            }
            return;
        }
        if (!model.InBounds(cell)) return;

        SecretChange made = null;
        if (tool == Tool.Eraser)
        {
            foreach (string layer in MapElements.EraseOrder)
            {
                if (model.GetTile(layer, cell) == null) continue;
                made = new SecretChange { layer = layer, cell = cell, remove = true };
                break;
            }
            if (made == null) { Toast("Na tym polu nie ma kafelka, który mógłby zniknąć."); return; }
        }
        else if (held != null && held.isTile)
        {
            made = new SecretChange { layer = held.layer, cell = cell, tileKey = held.key };
        }
        else
        {
            Toast("Wybierz z palety kafelek, który ma się pojawić, albo gumkę – wtedy kafelek z klikniętego pola zniknie.");
            return;
        }

        // jedna zmiana na pole i warstwę: nowa zastępuje starą, zachowując jej czasy
        for (int i = 0; i < changes.Count; i++)
        {
            if (changes[i].cell != cell || changes[i].layer != made.layer) continue;
            made.delay = changes[i].delay;
            made.duration = changes[i].duration;
            changes[i] = made;
            WriteSecret(o, k, changes, "Niespodzianka: zmiana kafelka");
            return;
        }
        if (changes.Count >= MaxSecretChanges) { Toast("Przycisk może mieć najwyżej " + MaxSecretChanges + " zmian.", true); return; }
        changes.Add(made);
        WriteSecret(o, k, changes, "Niespodzianka: nowa zmiana");
    }

    private string SecretText(SecretChange ch)
    {
        string where = "pole " + (ch.cell.x - model.Origin.x + 1) + ", " + (model.Origin.y + model.Size.y - ch.cell.y);
        if (ch.remove)
        {
            string now = model.GetTile(ch.layer, ch.cell);
            return where + " · " + (now != null ? MapElements.NameOf(now) : MapElements.LayerName(ch.layer)) + " – znika";
        }
        return where + " · " + (ch.tileKey != null ? MapElements.NameOf(ch.tileKey) : "?") + " – pojawia się";
    }

    private void OpenSecretDialog()
    {
        if (selected == null || MapObjects.Of(selected).secretComponent == null) return;
        dlgPage = 0;
        ShowDialog(BuildSecretDialog);
    }

    private void BuildSecretDialog()
    {
        var o = selected;
        var k = MapObjects.Of(o);
        bool ok = o != null && k.secretComponent != null;
        var changes = ok ? ReadSecret(o, k) : new List<SecretChange>();

        const int perPage = 8;
        int pages = Mathf.Max(1, (changes.Count + perPage - 1) / perPage);
        dlgPage = Mathf.Clamp(dlgPage, 0, pages - 1);
        int first = dlgPage * perPage, last = Mathf.Min(changes.Count, first + perPage);

        const float W = 930f;
        float H = 88f + 62f + 22f + Mathf.Max(1, last - first) * 52f + 24f + 86f;
        var c = DialogBox("Niespodzianka: zmiany kafelków", W, H);
        dialogEnter = CloseDialog;
        Paragraph(c, "Każda zmiana zaczyna się po podanym czasie od naciśnięcia przycisku i trwa podany czas – potem pole wraca do poprzedniego wyglądu. " +
                     "Na mapie przy każdej zmianie z lewej: po ilu sekundach (jasna) i na ile (ciemna); numer zmiany w prawym górnym rogu.",
                  28f, 78f, W - 66f, 72f, 15, HudUi.LabelBrown);

        float y = 88f + 62f + 22f - 12f;
        if (changes.Count == 0)
            Paragraph(c, "Ten przycisk nie ma jeszcze żadnych zmian. Zamknij okno, kliknij „Dodaj zmiany” i wskaż pola na mapie.",
                      28f, y + 6f, W - 66f, 44f, 16, HudUi.Ink);

        for (int i = first; i < last; i++)
        {
            int n = i;
            var ch = changes[i];
            var t = RowLabel(c, "", 28f, y, 372f);
            FitText(t, (i + 1) + ". " + SecretText(ch), 372f);

            RowLabel(c, "po", 410f, y, 28f);
            Stepper(c, 440f, y, "sd" + i, MapObjects.Fraction(ch.delay),
                d => { changes[n].delay = Mathf.Clamp(changes[n].delay + d * 0.5f, 0f, 600f); WriteSecret(o, k, changes, "Niespodzianka: opóźnienie"); },
                v => { int whole; if (int.TryParse(v, out whole)) { changes[n].delay = whole; WriteSecret(o, k, changes, "Niespodzianka: opóźnienie"); } });
            RowLabel(c, "s  na", 598f, y, 50f);
            Stepper(c, 650f, y, "se" + i, MapObjects.Fraction(ch.duration),
                d => { changes[n].duration = Mathf.Clamp(changes[n].duration + d * 0.5f, 0.5f, 600f); WriteSecret(o, k, changes, "Niespodzianka: czas trwania"); },
                v => { int whole; if (int.TryParse(v, out whole)) { changes[n].duration = Mathf.Max(1, whole); WriteSecret(o, k, changes, "Niespodzianka: czas trwania"); } });
            RowLabel(c, "s", 808f, y, 16f);
            Button("Remove", c, 838f, y, 44f, 44f, "×", 22, HudUi.Cream, HudUi.Ink,
                () => { changes.RemoveAt(n); focusId = null; WriteSecret(o, k, changes, "Niespodzianka: usunięta zmiana"); }, null, 12, "Usuń zmianę");
            y += 52f;
        }

        float by = H - 10f - 24f - 52f;
        if (pages > 1)
        {
            DialogButton(c, 28f, by, 60f, "<", 0, () => { dlgPage--; focusId = null; dialogDirty = true; });
            var pt = HudUi.Label("Page", c, (dlgPage + 1) + " / " + pages, 17, HudUi.Ink, TextAnchor.MiddleCenter);
            HudUi.Place(pt.rectTransform, 92f, by, 80f, 52f);
            DialogButton(c, 176f, by, 60f, ">", 0, () => { dlgPage++; focusId = null; dialogDirty = true; });
        }
        DialogButton(c, W - 10f - 28f - 190f, by, 190f, "Zamknij", 1, CloseDialog);
    }

    // ------------------------------------------------------------------
    //  Znaczniki na mapie
    // ------------------------------------------------------------------

    /// <summary>Numery grup, linie połączeń, trasa, pole pilnowania i zmiany kafelków – po każdej zmianie etapu albo zaznaczenia.</summary>
    private void RefreshMarks()
    {
        if (view == null || model == null) return;
        var sk = selected != null ? MapObjects.Of(selected) : null;
        bool grouped = sk != null && sk.family != null;
        int sg = grouped ? MapObjects.GroupOf(selected, sk) : 0;

        // ile przycisków i klocków ma każda grupa (do zaznaczenia samotnych)
        var counts = new Dictionary<string, int[]>();
        foreach (var o in model.Data.objects)
        {
            var k = MapObjects.Of(o);
            if (k.family == null) continue;
            string key = k.family + "#" + MapObjects.GroupOf(o, k);
            int[] n;
            if (!counts.TryGetValue(key, out n)) counts[key] = n = new int[2];
            n[k.role == LinkRole.Controller ? 0 : 1]++;
        }

        badgeList.Clear();
        List<Vector2> links = null;
        foreach (var o in model.Data.objects)
        {
            var k = MapObjects.Of(o);
            if (k.family == null) continue;
            int g = MapObjects.GroupOf(o, k);
            var cell = MapModel.CellOf(o.position);
            bool mine = grouped && k.family == sk.family && g == sg;
            int[] n = counts[k.family + "#" + g];
            if (!HideButtonMarks(k))
            badgeList.Add(new MapEditorView.Badge
            {
                cell = cell, text = g.ToString(CultureInfo.InvariantCulture),
                style = mine ? 1 : Lonely(k, n[0], n[1]) ? 2 : 0
            });
            if (mine && o != selected && ShowLinkLines)
            {
                if (links == null) links = new List<Vector2>();
                links.Add(MapModel.CellCenter(cell));
            }
        }
        view.SetBadges(badgeList);

        // kule: strzałka kierunku i prędkość na kuli (MapEditorView.Balls.cs)
        ballList.Clear();
        foreach (var o in model.Data.objects)
        {
            var k = MapObjects.Of(o);
            if (k.ballDirection == null) continue;
            int di = MapObjects.OptionIndex(o, k.ballDirection);
            string icon = di >= 0 ? k.ballDirection.options[di].icon : null;
            int speed = k.ballSpeed != null ? Mathf.RoundToInt(MapObjects.NumberOf(o, k.ballSpeed)) : 0;
            ballList.Add(new MapEditorView.BallMark { cell = MapModel.CellOf(o.position), arrow = icon, speed = speed });
        }
        view.SetBallMarks(ballList);

        // gejzery, mosty cykliczne i klocki czasowe: czasy w liczbach (MapEditorView.Balls.cs)
        timerList.Clear();
        foreach (var o in model.Data.objects)
        {
            var k = MapObjects.Of(o);
            if (k.cycleTimes != null)
            {
                var t = new MapEditorView.TimerMark
                {
                    cell = MapModel.CellOf(o.position), values = new string[3],
                    tones = k.cycleSafeFirst ? new[] { 0, 2, 1 } : new[] { 0, 1, 2 }   // zielona = bezpiecznie
                };
                for (int i = 0; i < 3; i++)
                    t.values[i] = k.cycleTimes[i] != null ? Seconds(MapObjects.NumberOf(o, k.cycleTimes[i])) : null;
                timerList.Add(t);
            }
            else if (k.timedComponent != null && !HideButtonMarks(k)) timerList.Add(CycleMark(o, k));
        }
        // przyciski czasowe: długość całego cyklu = najdłuższy cykl klocków czasowych jego grupy (jak liczy TimeButton)
        Dictionary<int, float> longest = null;
        foreach (var o in model.Data.objects)
        {
            var k = MapObjects.Of(o);
            if (k.timedComponent == null || k.family == null) continue;
            float total = 0f;
            foreach (var st in ReadCycle(o, k)) total += st.duration;
            if (longest == null) longest = new Dictionary<int, float>();
            int g = MapObjects.GroupOf(o, k);
            float had;
            if (!longest.TryGetValue(g, out had) || total > had) longest[g] = total;
        }
        if (longest != null)
            foreach (var o in model.Data.objects)
            {
                var k = MapObjects.Of(o);
                float cycle;
                if (k.family != "time" || k.role != LinkRole.Controller || !longest.TryGetValue(MapObjects.GroupOf(o, k), out cycle)) continue;
                if (HideButtonMarks(k) && !TimePreviewRunning(o)) continue;   // odliczanie podczas „Uruchom” widać zawsze
                int left = TimePreviewCountdown(o);   // podgląd „Uruchom”: odliczanie zamiast długości cyklu
                timerList.Add(new MapEditorView.TimerMark
                {
                    cell = MapModel.CellOf(o.position),
                    values = new[] { left >= 0 ? left.ToString() : Seconds(cycle) + " s" }, tones = new[] { left >= 0 ? 1 : 0 }
                });
            }
        view.SetTimerMarks(timerList);

        List<MapEditorView.TileMark> tiles = null;
        if (sk != null && sk.secretComponent != null)
        {
            tiles = new List<MapEditorView.TileMark>();
            var changes = ReadSecret(selected, sk);
            for (int i = 0; i < changes.Count; i++)
            {
                tiles.Add(new MapEditorView.TileMark { cell = changes[i].cell, tileKey = changes[i].tileKey, remove = changes[i].remove, number = i + 1 });
                // z lewej (numer zmiany w prawym górnym rogu): po ilu sekundach (jasna) i na ile (ciemna) – prośba Damiana z 20.12.2026
                timerList.Add(new MapEditorView.TimerMark
                {
                    cell = changes[i].cell,
                    values = new[] { Seconds(changes[i].delay), Seconds(changes[i].duration) },
                    tones = new[] { 0, 3 }
                });
            }
            view.SetTimerMarks(timerList);
        }
        view.SetTileMarks(tiles);

        bool routeOn = sk != null && sk.hasRoute;
        List<Vector2> points = null;
        Vector2 from = selected != null ? (Vector2)MapModel.CellCenter(MapModel.CellOf(selected.position)) : Vector2.zero;
        if (routeOn)
        {
            from = MapModel.CellCenter(RouteStart(selected));
            points = new List<Vector2>();
            foreach (var c in RouteCells(selected)) points.Add(MapModel.CellCenter(c));
        }
        view.SetLinksAndRoute(from, links, routeOn, points, routeOn && RouteLoops(selected, sk), stroke == Stroke.RoutePoint ? dragPoint : -1);

        Vector2Int min, max;
        if (selected != null && GuardCells(selected, out min, out max)) view.SetGuard(true, min, max);
        else view.SetGuard(false, Vector2Int.zero, Vector2Int.zero);
    }

    private string ModeHint()
    {
        var k = MapObjects.Of(selected);
        switch (mode)
        {
            case Mode.Link: return (k.linkHint ?? "LPM łączy") + " · kliknięty jeszcze raz – odłącza · Esc kończy";
            case Mode.Route: return "LPM – nowy punkt, przeciągnij punkt, żeby go przesunąć · PPM usuwa punkt · Esc kończy";
            case Mode.Guard: return "Przeciągnij LPM prostokąt, którego pilnuje strażnik · Esc kończy";
            case Mode.Secret: return "LPM – kafelek z palety pojawi się tu · gumka + LPM – kafelek zniknie · PPM usuwa zmianę · Esc kończy";
        }
        return "";
    }
}
