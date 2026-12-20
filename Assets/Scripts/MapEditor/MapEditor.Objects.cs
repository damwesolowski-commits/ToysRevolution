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
        try { y = selected != null ? BuildSelected() : BuildIdle(); }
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

    /// <summary>Przycisk w panelu: style 0 – zwykły, 1 – niebieski (wejście w tryb), 2 – żółty (tryb trwa).</summary>
    private void PanelButton(float x, float y, float w, string text, int style, Action click, string tip = null)
    {
        Color fill = style == 1 ? SelectBlue : style == 2 ? MapEditorView.GroupYellow : HudUi.Cream;
        Color ink = style == 1 ? Color.white : HudUi.Ink;
        int size = TextWidth(text, 16) > w - 16f ? 14 : 16;
        Button("Action", bottomBody, x, y, w, 40f, text, size, fill, ink, click, null, 12, tip);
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
        if (s.type == MapSetting.Choice) return PanelChoice(y, s);
        float v = MapObjects.NumberOf(o, s);
        string plain = s.type == MapSetting.Fraction ? MapObjects.Fraction(v) : Mathf.RoundToInt(v).ToString(CultureInfo.InvariantCulture);
        return PanelNumber(y, s.label, s.id, MapObjects.Text(v, s), plain, s, d => ApplyNumber(o, s, v + d * s.step));
    }

    /// <summary>Wiersz z wyborem: dwie możliwości przełącza klik, więcej – lista.</summary>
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
        FitText(lt, cur >= 0 ? s.options[cur].name : "inne", w - 50f);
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
            list.Add(new PopupItem { text = s.options[i].name, action = () => ApplyOption(o, s, k) });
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
        else if (held.stairs)
            info = "Kliknij prostą skarpę klifu (nie róg). Przeciągnij wzdłuż skarpy, żeby schody były szersze – zakończenia staną same. Gumka zdejmuje po jednym polu.";
        else if (held.terrain != null)
            info += held.terrain.height ? " Zamaluj pola wzniesienia albo obrysuj je zamkniętą linią – środek wypełni się sam. Zacznij na wzniesieniu, żeby zbudować piętro. Gumka obniża. Kliknięcie w skarpę odwraca ją na drugą stronę (klif, który się nie zamyka) – przeciągnij, żeby odwrócić kilka." : " Kafelki same dopasowują się do sąsiednich pól.";
        if (!held.isTile && MapObjects.Of(held.key).pickup) info += " Na kopcu albo skale przedmiot zostanie w nich ukryty.";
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
        foreach (var s in k.settings) y = PanelSetting(y, s);
        if (k.hasRoute && k.routeMode != null) y = PanelSetting(y, k.routeMode);

        string info = InfoText(o, k);
        if (info.Length > 0) y = PanelInfo(y + 2f, info) + 8f;

        float half = Mathf.Floor((PanelCw - 6f) / 2f);
        float x2 = 14f + half + 6f;

        if (k.family != null)
        {
            if (mode == Mode.Link) PanelButton(14f, y, PanelCw, "Zakończ łączenie (Esc)", 2, ExitMode);
            else PanelButton(14f, y, PanelCw, k.linkLabel, 1, () => EnterMode(Mode.Link),
                             "Klikaj na mapie elementy, które mają mieć ten sam numer grupy");
            y += 46f;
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

        PanelButton(14f, y, PanelCw, "Usuń obiekt (Delete)", 0, DeleteSelected);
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

        if (k.timedComponent != null) lines.Add("Cykl: " + CycleSummary(ReadCycle(o, k)) + ".");
        if (k.secretComponent != null)
            lines.Add("Zmiany kafelków po naciśnięciu: " + ReadSecret(o, k).Count + ".");

        if (k.mound)
        {
            string hidden = model.HiddenAt(MapModel.CellOf(o.position));
            lines.Add(hidden != null ? "W kopcu ukryte: " + MapElements.NameOf(hidden) + "."
                                     : "Postaw na kopcu przedmiot z palety, żeby go w nim schować.");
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
            if (separator && (typeText.IndexOf(',') >= 0 || typeText.Length == 0)) continue;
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
        if (k.family != null)
            model.SetProp(o, "", k.groupComponent, "groupId", (double)(k.role == LinkRole.Controller ? FreshGroup(k.family, o) : 0));
        if (k.creature)
            for (int i = 1; i < k.routeFixed.Count; i++)
                model.SetProp(o, k.routeFixed[i], "Transform", "localPosition", Vec(0f, 0f));
    }

    private static List<object> Vec(float x, float y) { return StageJson.Arr((double)x, (double)y, 0d); }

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
        if (!model.SetHidden(c, e.key) || hiddenToastShown) return;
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

    private void WriteCycle(StageObject o, MapObjectKind k, List<CycleStep> steps, string label)
    {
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
        if (steps.Count == 0) return "brak kroków";
        var parts = new List<string>();
        for (int i = 0; i < steps.Count && i < 4; i++)
            parts.Add((steps[i].show ? "wysuń " : "schowaj ") + MapObjects.Fraction(steps[i].duration) + " s");
        if (steps.Count > 4) parts.Add("…");
        return string.Join(" → ", parts.ToArray());
    }

    private void OpenCycleDialog()
    {
        if (selected == null || MapObjects.Of(selected).timedComponent == null) return;
        ShowDialog(BuildCycleDialog);
    }

    private void BuildCycleDialog()
    {
        var o = selected;
        var k = MapObjects.Of(o);
        bool ok = o != null && k.timedComponent != null;
        var steps = ok ? ReadCycle(o, k) : new List<CycleStep>();

        const float W = 640f;
        float H = 88f + 62f + steps.Count * 52f + 60f + 86f;
        var c = DialogBox("Cykl klocka czasowego", W, H);
        dialogEnter = CloseDialog;
        Paragraph(c, "Po naciśnięciu przycisku czasowego klocek wykonuje kroki po kolei, a na końcu wraca do stanu z początku etapu.",
                  28f, 78f, W - 66f, 50f, 15, HudUi.LabelBrown);

        float y = 88f + 62f - 12f;
        float total = 0f;
        for (int i = 0; i < steps.Count; i++)
        {
            int n = i;
            var st = steps[i];
            total += st.duration;
            RowLabel(c, "Krok " + (i + 1), 28f, y, 80f);
            Chip(c, 112f, y, 100f, 44f, "wysuń", st.show, () => { steps[n].show = true; WriteCycle(o, k, steps, "Cykl klocka"); });
            Chip(c, 218f, y, 100f, 44f, "schowaj", !st.show, () => { steps[n].show = false; WriteCycle(o, k, steps, "Cykl klocka"); });
            Stepper(c, 338f, y, "cy" + i, MapObjects.Fraction(st.duration),
                d => { steps[n].duration = Mathf.Clamp(steps[n].duration + d * 0.5f, 0f, 600f); WriteCycle(o, k, steps, "Cykl klocka"); },
                v => { int whole; if (int.TryParse(v, out whole)) { steps[n].duration = whole; WriteCycle(o, k, steps, "Cykl klocka"); } });
            RowLabel(c, "s", 496f, y, 20f);
            Button("Remove", c, 540f, y, 44f, 44f, "×", 22, HudUi.Cream, HudUi.Ink,
                () => { steps.RemoveAt(n); focusId = null; WriteCycle(o, k, steps, "Cykl klocka: usunięty krok"); }, null, 12, "Usuń krok");
            y += 52f;
        }

        if (ok && steps.Count < MaxCycleSteps)
            Button("Add", c, 28f, y + 4f, 190f, 44f, "+ Dodaj krok", 16, HudUi.Cream, HudUi.Ink, () =>
            {
                bool show = steps.Count == 0 || !steps[steps.Count - 1].show;
                steps.Add(new CycleStep { show = show, duration = 2f });
                WriteCycle(o, k, steps, "Cykl klocka: nowy krok");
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
        float H = 88f + 62f + Mathf.Max(1, last - first) * 52f + 24f + 86f;
        var c = DialogBox("Niespodzianka: zmiany kafelków", W, H);
        dialogEnter = CloseDialog;
        Paragraph(c, "Każda zmiana zaczyna się po podanym czasie od naciśnięcia przycisku i trwa podany czas – potem pole wraca do poprzedniego wyglądu.",
                  28f, 78f, W - 66f, 50f, 15, HudUi.LabelBrown);

        float y = 88f + 62f - 12f;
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
            badgeList.Add(new MapEditorView.Badge
            {
                cell = cell, text = g.ToString(CultureInfo.InvariantCulture),
                style = mine ? 1 : Lonely(k, n[0], n[1]) ? 2 : 0
            });
            if (mine && o != selected)
            {
                if (links == null) links = new List<Vector2>();
                links.Add(MapModel.CellCenter(cell));
            }
        }
        view.SetBadges(badgeList);

        List<MapEditorView.TileMark> tiles = null;
        if (sk != null && sk.secretComponent != null)
        {
            tiles = new List<MapEditorView.TileMark>();
            var changes = ReadSecret(selected, sk);
            for (int i = 0; i < changes.Count; i++)
                tiles.Add(new MapEditorView.TileMark { cell = changes[i].cell, tileKey = changes[i].tileKey, remove = changes[i].remove, number = i + 1 });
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
