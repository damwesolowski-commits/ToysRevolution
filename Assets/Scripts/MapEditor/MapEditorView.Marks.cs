using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// WIDOK MAPY W EDYTORZE – znaczniki ustawień (punkt C11b): numery grup przy przyciskach, klockach i teleportach,
/// linie połączeń zaznaczonego obiektu, trasa z numerami punktów, pole pilnowania strażnika, przedmioty ukryte
/// w kopcach i pod skałami, zmiany kafelków przycisku niespodzianki.
/// Napisy są na płótnie ustawionym w świecie gry (leżą na mapie i przesuwają się razem z nią), reszta to zwykłe obrazki.
/// </summary>
public sealed partial class MapEditorView
{
    private const float LabelScale = 0.01f;        // 100 jednostek płótna = 1 pole

    public static readonly Color GroupYellow = HudUi.Hex(0xffd24a);
    private static readonly Color RouteBlue = HudUi.Hex(0x2f7fc4);
    private static readonly Color GuardOrange = HudUi.Hex(0xe08a2e);

    public struct Badge
    {
        public Vector2Int cell;
        public string text;
        public int style;       // 0 – zwykły, 1 – grupa zaznaczonego obiektu, 2 – ostrzeżenie (brak drugiej strony)
    }

    public struct TileMark
    {
        public Vector2Int cell;
        public string tileKey;  // kafelek, który się pojawi (null przy znikaniu)
        public bool remove;
        public int number;
    }

    private sealed class LabelMark
    {
        public RectTransform rt;
        public Image border, fill;
        public Text text;
    }

    private sealed class LineMark
    {
        public SpriteRenderer outline, inner;
        public Vector2 a, b;
        public float pixels;
    }

    private sealed class DotMark
    {
        public SpriteRenderer outer, inner;
    }

    private Transform marksRoot, hiddenRoot;
    private RectTransform labelRoot;
    private readonly List<LabelMark> badges = new List<LabelMark>();
    private readonly List<LabelMark> notes = new List<LabelMark>();
    private readonly List<LineMark> lines = new List<LineMark>();
    private readonly List<DotMark> dots = new List<DotMark>();
    private readonly List<SpriteRenderer> tileGhosts = new List<SpriteRenderer>();
    private readonly List<Frame> tileFrames = new List<Frame>();
    private readonly Dictionary<Vector2Int, GameObject> hiddenMarks = new Dictionary<Vector2Int, GameObject>();
    private readonly List<Vector2Int> tileCells = new List<Vector2Int>();
    private int linesUsed, tileMarksUsed;
    private Frame guardFrame;
    private SpriteRenderer guardFill;
    private bool guardOn;
    private Vector2Int guardMin, guardMax;

    private void BuildMarks()
    {
        marksRoot = Child("Marks", root);
        hiddenRoot = Child("Hidden", root);

        var go = new GameObject("Labels", typeof(RectTransform));
        go.layer = OverlayLayer;
        go.transform.SetParent(root, false);
        var canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingLayerName = OverlaySorting;
        canvas.sortingOrder = 140;
        var scaler = go.AddComponent<CanvasScaler>();
        scaler.dynamicPixelsPerUnit = 4f;          // ostre napisy także przy dużym przybliżeniu
        labelRoot = (RectTransform)go.transform;
        labelRoot.sizeDelta = Vector2.zero;
        labelRoot.position = Vector3.zero;
        labelRoot.localScale = new Vector3(LabelScale, LabelScale, 1f);

        guardFill = NewRenderer("PolePilnowaniaTlo", white, new Color(GuardOrange.r, GuardOrange.g, GuardOrange.b, 0.16f), 112);
        guardFrame = NewFrame("PolePilnowania", GuardOrange, 113);
        guardFill.gameObject.SetActive(false);
        guardFrame.go.SetActive(false);
    }

    private static void SetLayer(GameObject go, int layer)
    {
        go.layer = layer;
        for (int i = 0; i < go.transform.childCount; i++) SetLayer(go.transform.GetChild(i).gameObject, layer);
    }

    // ------------------------------------------------------------------
    //  Napisy na mapie
    // ------------------------------------------------------------------

    private LabelMark NewLabel()
    {
        Image fill;
        var border = HudUi.BorderBox("Znaczek", labelRoot, HudUi.Cream, HudUi.Ink, 3, 12, out fill);
        var rt = border.rectTransform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        var text = HudUi.Label("Text", border.transform, "", 20, HudUi.Ink, TextAnchor.MiddleCenter);
        HudUi.Stretch(text.rectTransform);
        SetLayer(border.gameObject, OverlayLayer);
        return new LabelMark { rt = rt, border = border, fill = fill, text = text };
    }

    /// <summary>Napis ze środkiem w podanym miejscu mapy; rozmiary w polach.</summary>
    private void PutLabel(List<LabelMark> pool, int index, Vector2 center, float height, string s, Color fill, Color ink, bool boxed)
    {
        while (pool.Count <= index) pool.Add(NewLabel());
        var l = pool[index];
        if (!l.rt.gameObject.activeSelf) l.rt.gameObject.SetActive(true);
        float h = height / LabelScale;
        int n = s != null ? s.Length : 0;
        float w = Mathf.Max(h, h * 0.52f * n + h * 0.5f);
        l.rt.localPosition = new Vector3(center.x / LabelScale, center.y / LabelScale, 0f);
        l.rt.sizeDelta = new Vector2(w, h);
        l.border.enabled = boxed;
        l.fill.enabled = boxed;
        l.fill.color = fill;
        l.text.text = s ?? "";
        l.text.color = ink;
        l.text.fontSize = Mathf.RoundToInt(h * 0.72f);
    }

    private static void HideFrom(List<LabelMark> pool, int from)
    {
        for (int i = from; i < pool.Count; i++)
            if (pool[i].rt.gameObject.activeSelf) pool[i].rt.gameObject.SetActive(false);
    }

    /// <summary>Numery grup w prawym górnym rogu pól.</summary>
    public void SetBadges(List<Badge> list)
    {
        int n = list != null ? list.Count : 0;
        // kilka obiektów z grupą na jednym polu (np. wejście i wyjście teleportu): znaczki jeden pod drugim
        var perCell = new Dictionary<Vector2Int, int>();
        for (int i = 0; i < n; i++)
        {
            var b = list[i];
            int k;
            perCell.TryGetValue(b.cell, out k);
            perCell[b.cell] = k + 1;
            Color fill = b.style == 1 ? GroupYellow : b.style == 2 ? HudUi.Hex(0xf6b6ae) : HudUi.Cream;
            PutLabel(badges, i, new Vector2(b.cell.x + 0.78f, b.cell.y + 0.82f - k * 0.3f), 0.28f, b.text, fill, HudUi.Ink, true);
        }
        HideFrom(badges, n);
    }

    // ------------------------------------------------------------------
    //  Linie i punkty
    // ------------------------------------------------------------------

    private LineMark Line(int index)
    {
        while (lines.Count <= index)
        {
            var l = new LineMark
            {
                outline = NewRenderer("LiniaTlo", white, HudUi.Ink, 134),
                inner = NewRenderer("Linia", white, Color.white, 135)
            };
            l.outline.transform.SetParent(marksRoot, false);
            l.inner.transform.SetParent(marksRoot, false);
            lines.Add(l);
        }
        return lines[index];
    }

    private void PutLine(int index, Vector2 a, Vector2 b, Color color, float pixels)
    {
        var l = Line(index);
        l.a = a; l.b = b; l.pixels = pixels;
        l.inner.color = color;
        if (!l.inner.gameObject.activeSelf) { l.inner.gameObject.SetActive(true); l.outline.gameObject.SetActive(true); }
        PlaceLine(l);
    }

    private void PlaceLine(LineMark l)
    {
        float upp = UnitsPerPixel;
        Stretch(l.outline, l.a, l.b, (l.pixels + 4f) * upp, 2f * upp);
        Stretch(l.inner, l.a, l.b, l.pixels * upp, 0f);
    }

    /// <summary>Rozciąga biały kwadrat (punkt zaczepienia w lewym dolnym rogu) w odcinek od a do b o podanej grubości.</summary>
    private static void Stretch(SpriteRenderer sr, Vector2 a, Vector2 b, float thickness, float extend)
    {
        Vector2 d = b - a;
        float len = d.magnitude;
        Vector2 dir = len > 0.0001f ? d / len : Vector2.right;
        Vector2 perp = new Vector2(-dir.y, dir.x);
        Vector2 from = a - dir * extend - perp * (thickness * 0.5f);
        sr.transform.position = new Vector3(from.x, from.y, 0f);
        sr.transform.rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg);
        sr.transform.localScale = new Vector3(len + 2f * extend, thickness, 1f);
    }

    private void HideLines(int from, int to)
    {
        for (int i = from; i < to && i < lines.Count; i++)
        {
            if (!lines[i].inner.gameObject.activeSelf) continue;
            lines[i].inner.gameObject.SetActive(false);
            lines[i].outline.gameObject.SetActive(false);
        }
    }

    private DotMark Dot(int index)
    {
        while (dots.Count <= index)
        {
            var d = new DotMark
            {
                outer = NewRenderer("PunktTlo", HudUi.Circle, HudUi.Ink, 136),
                inner = NewRenderer("Punkt", HudUi.Circle, Color.white, 137)
            };
            d.outer.transform.SetParent(marksRoot, false);
            d.inner.transform.SetParent(marksRoot, false);
            dots.Add(d);
        }
        return dots[index];
    }

    private void PutDot(int index, Vector2 center, float diameter, Color color)
    {
        var d = Dot(index);
        // koło z HudUi ma średnicę 2,56 jednostki
        d.outer.transform.position = new Vector3(center.x, center.y, 0f);
        d.outer.transform.localScale = Vector3.one * (diameter / 2.56f);
        d.inner.transform.position = new Vector3(center.x, center.y, 0f);
        d.inner.transform.localScale = Vector3.one * ((diameter - 0.09f) / 2.56f);
        d.inner.color = color;
        if (!d.outer.gameObject.activeSelf) { d.outer.gameObject.SetActive(true); d.inner.gameObject.SetActive(true); }
    }

    private void HideDots(int from)
    {
        for (int i = from; i < dots.Count; i++)
        {
            if (!dots[i].outer.gameObject.activeSelf) continue;
            dots[i].outer.gameObject.SetActive(false);
            dots[i].inner.gameObject.SetActive(false);
        }
    }

    /// <summary>
    /// Linie połączeń zaznaczonego obiektu z resztą jego grupy oraz jego trasa (punkty z numerami).
    /// Podawane razem, bo korzystają ze wspólnej puli linii. Położenia = środki pól.
    /// </summary>
    public void SetLinksAndRoute(Vector2 from, List<Vector2> links, bool routeOn, List<Vector2> route, bool loop, int activePoint)
    {
        int n = 0;
        if (links != null)
            foreach (var to in links) PutLine(n++, from, to, GroupYellow, 4f);

        int dotCount = 0, noteCount = tileMarksUsed;
        if (routeOn && route != null && route.Count > 0)
        {
            Vector2 prev = from;
            for (int i = 0; i < route.Count; i++)
            {
                if ((route[i] - prev).sqrMagnitude > 0.0001f) PutLine(n++, prev, route[i], RouteBlue, 4f);
                prev = route[i];
            }
            if (loop && route.Count > 1 && (from - prev).sqrMagnitude > 0.0001f)
                PutLine(n++, prev, from, new Color(RouteBlue.r, RouteBlue.g, RouteBlue.b, 0.45f), 3f);

            for (int i = 0; i < route.Count; i++)
            {
                PutDot(dotCount++, route[i], 0.46f, i == activePoint ? GroupYellow : RouteBlue);
                PutLabel(notes, noteCount++, route[i], 0.3f, (i + 1).ToString(), Color.clear,
                         i == activePoint ? HudUi.Ink : Color.white, false);
            }
        }
        HideLines(n, linesUsed);
        linesUsed = n;
        HideDots(dotCount);
        HideFrom(notes, noteCount);
    }

    /// <summary>Pole pilnowania strażnika: prostokąt pól od min do max (włącznie).</summary>
    public void SetGuard(bool on, Vector2Int min, Vector2Int max)
    {
        guardOn = on;
        guardMin = min;
        guardMax = max;
        if (guardFill.gameObject.activeSelf != on) guardFill.gameObject.SetActive(on);
        if (guardFrame.go.activeSelf != on) guardFrame.go.SetActive(on);
        if (!on) return;
        guardFill.transform.position = new Vector3(min.x, min.y, 0f);
        guardFill.transform.localScale = new Vector3(max.x - min.x + 1, max.y - min.y + 1, 1f);
        Place(guardFrame, min.x, min.y, max.x - min.x + 1, max.y - min.y + 1, 3f);
    }

    // ------------------------------------------------------------------
    //  Zmiany kafelków przycisku niespodzianki
    // ------------------------------------------------------------------

    /// <summary>Pola, na których zaznaczony przycisk niespodzianka zmieni kafelek. Wołać przed SetLinksAndRoute.</summary>
    public void SetTileMarks(List<TileMark> marks)
    {
        int n = marks != null ? marks.Count : 0;
        tileCells.Clear();
        for (int i = 0; i < n; i++)
        {
            var m = marks[i];
            tileCells.Add(m.cell);
            while (tileGhosts.Count <= i)
            {
                var g = NewRenderer("ZmianaKafelka", null, Color.white, 126);
                g.transform.SetParent(marksRoot, false);
                tileGhosts.Add(g);
                var f = NewFrame("ZmianaRamka", GroupYellow, 127);
                f.go.transform.SetParent(marksRoot, false);
                tileFrames.Add(f);
            }
            var ghost = tileGhosts[i];
            Sprite sprite = null;
            Color color = Color.white;
            if (!m.remove && m.tileKey != null)
            {
                var tile = TileFor(m.tileKey);
                if (tile != null)
                {
                    var cell = new Vector3Int(0, 0, 0);
                    scratch.SetTile(cell, tile);
                    sprite = scratch.GetSprite(cell);
                    color = scratch.GetColor(cell);
                    scratch.SetTile(cell, null);
                }
            }
            ghost.sprite = sprite;
            ghost.color = new Color(color.r, color.g, color.b, 0.6f);
            ghost.transform.position = new Vector3(m.cell.x + 0.5f, m.cell.y + 0.5f, 0f);
            ghost.gameObject.SetActive(sprite != null);

            var frame = tileFrames[i];
            Color fc = m.remove ? HudUi.HpRed : GroupYellow;
            foreach (var s in frame.sides) s.color = fc;
            frame.go.SetActive(true);
            Place(frame, m.cell.x + 0.06f, m.cell.y + 0.06f, 0.88f, 0.88f, 3f);

            PutLabel(notes, i, new Vector2(m.cell.x + 0.76f, m.cell.y + 0.8f), 0.28f, m.number.ToString(),   // prawy górny róg (Damian, 21.12.2026)
                     m.remove ? HudUi.Hex(0xf6b6ae) : GroupYellow, HudUi.Ink, true);
        }
        for (int i = n; i < tileGhosts.Count; i++)
        {
            if (tileGhosts[i].gameObject.activeSelf) tileGhosts[i].gameObject.SetActive(false);
            if (tileFrames[i].go.activeSelf) tileFrames[i].go.SetActive(false);
        }
        tileMarksUsed = n;
    }

    // ------------------------------------------------------------------
    //  Ukryte przedmioty
    // ------------------------------------------------------------------

    private void ClearHidden()
    {
        foreach (var g in hiddenMarks.Values) if (g != null) Object.Destroy(g);
        hiddenMarks.Clear();
    }

    /// <summary>Przedmiot schowany na polu: mały obrazek przedmiotu na ciemnym kółku (w grze go nie widać).</summary>
    private void OnHidden(Vector2Int cell)
    {
        GameObject old;
        if (hiddenMarks.TryGetValue(cell, out old))
        {
            hiddenMarks.Remove(cell);
            if (old != null) Object.Destroy(old);
        }
        if (model == null) return;
        string key = model.HiddenAt(cell);
        if (key == null) return;

        var go = new GameObject("Ukryty " + cell.x + "," + cell.y);
        go.layer = OverlayLayer;
        go.transform.SetParent(hiddenRoot, false);
        go.transform.position = new Vector3(cell.x + 0.5f, cell.y + 0.5f, 0f);

        var back = NewRenderer("Tlo", HudUi.Circle, new Color(0.12f, 0.07f, 0.04f, 0.78f), 104);
        back.transform.SetParent(go.transform, false);
        back.transform.localScale = Vector3.one * (0.62f / 2.56f);

        Color color;
        Vector3 scale;
        Sprite sprite = IconOf(MapElements.Find(key), out color, out scale);
        if (sprite == null) missing.Add(key);
        var icon = NewRenderer("Przedmiot", sprite != null ? sprite : HudUi.Circle, sprite != null ? color : new Color(0.9f, 0.2f, 0.2f, 1f), 105);
        icon.transform.SetParent(go.transform, false);
        float size = sprite != null ? Mathf.Max(sprite.bounds.size.x, sprite.bounds.size.y) : 2.56f;
        icon.transform.localScale = Vector3.one * (size > 0.001f ? 0.44f / size : 1f);
        hiddenMarks[cell] = go;
    }

    // ------------------------------------------------------------------
    //  Co klatkę
    // ------------------------------------------------------------------

    /// <summary>Linie i ramki mają stałą grubość na ekranie – po zmianie przybliżenia trzeba je przeliczyć.</summary>
    public void UpdateMarks()
    {
        for (int i = 0; i < linesUsed && i < lines.Count; i++) PlaceLine(lines[i]);
        if (guardOn)
            Place(guardFrame, guardMin.x, guardMin.y, guardMax.x - guardMin.x + 1, guardMax.y - guardMin.y + 1, 3f);
        for (int i = 0; i < tileMarksUsed && i < tileFrames.Count && i < tileCells.Count; i++)
            Place(tileFrames[i], tileCells[i].x + 0.06f, tileCells[i].y + 0.06f, 0.88f, 0.88f, 3f);
    }
}
