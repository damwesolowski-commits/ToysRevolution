using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Klocki do budowania panelu gry kodem: kolory z projektu („skórzany brąz”), zaokrąglone prostokąty,
/// koła, pierścienie, proste ikony liniowe oraz pomocnicze funkcje układu (pozycje jak w projekcie: od lewego górnego rogu).
/// Wszystko jest prototypem rysowanym kodem – docelowo można to zastąpić gotowymi grafikami.
/// </summary>
public static class HudUi
{
    // ---------- kolory z projektu ----------
    public static readonly Color Ink = Hex(0x3a2517);          // ciemny brąz: obramowania, tekst
    public static readonly Color Panel = Hex(0xdcc09c);        // tło panelu
    public static readonly Color PanelDark = Hex(0xc2a077);    // tło sekcji celu i przycisków
    public static readonly Color Cream = Hex(0xf8ecd8);        // jasne pola
    public static readonly Color LabelBrown = Hex(0x5d3f26);   // małe nagłówki
    public static readonly Color Orange = Hex(0xc8832c);       // „zrobione”, gwiazdki
    public static readonly Color Blue = Hex(0x2f7fc4);         // podpowiedź, upuszczanie
    public static readonly Color Green = Hex(0x4aa564);        // plecak, komunikat
    public static readonly Color SelectGreen = Hex(0x3fbf5f);  // zaznaczenie
    public static readonly Color HpYellow = Hex(0xf2c53d);
    public static readonly Color HpRed = Hex(0xe2564a);
    public static readonly Color DotOrange = Hex(0xe08a2e);
    public static readonly Color MinimapBg = Hex(0x2b4a7a);
    public static readonly Color DisabledButton = Hex(0xad8a63);

    public static Color Hex(int rgb, float a = 1f)
    {
        return new Color(((rgb >> 16) & 0xff) / 255f, ((rgb >> 8) & 0xff) / 255f, (rgb & 0xff) / 255f, a);
    }

    public static Color InkA(float a) { return new Color(Ink.r, Ink.g, Ink.b, a); }

    // ---------- czcionka ----------
    private static Font builtinFont;

    public static Font Font
    {
        get
        {
            var s = GameHudSettings.Instance;
            if (s != null && s.font != null) return s.font;
            if (builtinFont == null) builtinFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            return builtinFont;
        }
    }

    // ---------- kształty ----------
    private static readonly Dictionary<int, Sprite> rounded = new Dictionary<int, Sprite>();
    private static readonly Dictionary<int, Sprite> outlines = new Dictionary<int, Sprite>();
    private static readonly Dictionary<int, Sprite> rings = new Dictionary<int, Sprite>();
    private static readonly Dictionary<string, Sprite> icons = new Dictionary<string, Sprite>();
    private static Sprite circle;

    /// <summary>Biały, wypełniony prostokąt z zaokrąglonymi rogami (9-slice) – kolor nadaje Image.color.</summary>
    public static Sprite Rounded(int radius)
    {
        radius = Mathf.Clamp(radius, 0, 60);
        if (rounded.TryGetValue(radius, out var s) && s != null) return s;
        s = MakeRounded(radius, 0);
        rounded[radius] = s;
        return s;
    }

    /// <summary>Sama ramka z zaokrąglonymi rogami (9-slice), o podanej grubości.</summary>
    public static Sprite Outline(int radius, int thickness)
    {
        radius = Mathf.Clamp(radius, 0, 60);
        thickness = Mathf.Clamp(thickness, 1, 20);
        int key = radius * 100 + thickness;
        if (outlines.TryGetValue(key, out var s) && s != null) return s;
        s = MakeRounded(radius, thickness);
        outlines[key] = s;
        return s;
    }

    private static Sprite MakeRounded(int radius, int outlineThickness)
    {
        // Tekstura rysowana K razy gęściej niż układ odniesienia 1080p – krawędzie są ostre także na ekranach
        // 4K / Retina, gdzie panel jest powiększany.
        const int K = 4;
        int edge = Mathf.Max(radius, outlineThickness) + 2;
        int size = edge * 2 + 2;
        int texSize = size * K;
        var tex = new Texture2D(texSize, texSize, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        float half = size / 2f;

        for (int y = 0; y < texSize; y++)
            for (int x = 0; x < texSize; x++)
            {
                // odległość (ze znakiem) od krawędzi zaokrąglonego prostokąta: ujemna w środku
                float px = Mathf.Abs((x + 0.5f) / K - half) - (half - radius);
                float py = Mathf.Abs((y + 0.5f) / K - half) - (half - radius);
                float outside = new Vector2(Mathf.Max(px, 0f), Mathf.Max(py, 0f)).magnitude;
                float inside = Mathf.Min(Mathf.Max(px, py), 0f);
                float d = outside + inside - radius;

                float a = Mathf.Clamp01(0.5f - d * K);
                if (outlineThickness > 0)
                    a *= Mathf.Clamp01(0.5f + (d + outlineThickness) * K);
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
        tex.Apply();

        return Sprite.Create(tex, new Rect(0, 0, texSize, texSize), new Vector2(0.5f, 0.5f), 100f * K, 0,
            SpriteMeshType.FullRect, new Vector4(edge * K, edge * K, edge * K, edge * K));
    }

    /// <summary>Białe, wypełnione koło.</summary>
    public static Sprite Circle
    {
        get
        {
            if (circle != null) return circle;
            const int s = 256;
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(s / 2f, s / 2f));
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(s / 2f - d)));
                }
            tex.Apply();
            circle = Sprite.Create(tex, new Rect(0, 0, s, s), new Vector2(0.5f, 0.5f), 100f);
            return circle;
        }
    }

    /// <summary>Biały pierścień (okrąg) o grubości podanej w pikselach tekstury 128 px.</summary>
    public static Sprite Ring(int thickness)
    {
        thickness = Mathf.Clamp(thickness, 2, 40);
        if (rings.TryGetValue(thickness, out var r) && r != null) return r;
        const int s = 256;        // grubość podawana dla 128 px – rysujemy 2x gęściej
        int key = thickness;
        thickness *= 2;
        var tex = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (int y = 0; y < s; y++)
            for (int x = 0; x < s; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(s / 2f, s / 2f));
                float a = Mathf.Clamp01(s / 2f - d) * Mathf.Clamp01(d - (s / 2f - thickness));
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
        tex.Apply();
        r = Sprite.Create(tex, new Rect(0, 0, s, s), new Vector2(0.5f, 0.5f), 100f);
        rings[key] = r;
        return r;
    }

    // ---------- ikony liniowe (współrzędne jak w projekcie: pole 24x24, y w dół) ----------
    private static readonly Dictionary<string, float[][]> iconLines = new Dictionary<string, float[][]>
    {
        { "map", new[] {
            new float[] { 9,4, 3,6, 3,20, 9,18, 15,20, 21,18, 21,4, 15,6, 9,4 },
            new float[] { 9,4, 9,18 }, new float[] { 15,6, 15,20 } } },
        { "flag", new[] { new float[] { 5,20, 5,4, 14,7, 11,10, 14,13, 5,16 } } },
        { "arrow", new[] { new float[] { 5,12, 18,12 }, new float[] { 13,7, 18,12, 13,17 } } },
        { "bag", new[] {
            new float[] { 8,6, 8,5, 8.5f,3, 10,1.6f, 12,1.1f, 14,1.6f, 15.5f,3, 16,5, 16,6 },
            new float[] { 5,6, 19,6, 20,20, 4,20, 5,6 } } },
        { "doc", new[] {
            new float[] { 6,4, 15,4, 18,7, 18,20, 6,20, 6,4 }, new float[] { 15,4, 15,8, 18,8 },
            new float[] { 9,12, 15,12 }, new float[] { 9,16, 13,16 } } },
        { "undo", new[] {
            new float[] { 9,14, 4,9, 9,4 },
            new float[] { 4,9, 13,9, 16,9.8f, 18.2f,12, 19,15, 18.2f,18, 16,20.2f, 13,21, 10,21 } } },
        { "redo", new[] {
            new float[] { 15,14, 20,9, 15,4 },
            new float[] { 20,9, 11,9, 8,9.8f, 5.8f,12, 5,15, 5.8f,18, 8,20.2f, 11,21, 14,21 } } },
        { "check", new[] { new float[] { 5,12.5f, 10,17.5f, 19,7 } } },
        // edytor map
        { "brush", new[] { new float[] { 4,20, 5,16, 16,5, 19,8, 8,19, 4,20 }, new float[] { 13.5f,7.5f, 16.5f,10.5f } } },
        { "eraser", new[] { new float[] { 4,15, 12,7, 19,14, 13,20, 9,20, 4,15 }, new float[] { 8,11, 15,18 }, new float[] { 13,20, 20,20 } } },
        { "rect", new[] { new float[] { 4,6, 20,6, 20,18, 4,18, 4,6 } } },
        { "play", new[] { new float[] { 7,4, 20,12, 7,20, 7,4 } } },
        { "down", new[] { new float[] { 6,9, 12,15, 18,9 } } },
        { "left", new[] { new float[] { 15,6, 9,12, 15,18 } } },
        { "right", new[] { new float[] { 9,6, 15,12, 9,18 } } },
        // strzałki kierunku (kula, strzałka zmienna w edytorze map)
        { "arrowR", new[] { new float[] { 4,12, 19,12 }, new float[] { 13,6, 19,12, 13,18 } } },
        { "arrowL", new[] { new float[] { 20,12, 5,12 }, new float[] { 11,6, 5,12, 11,18 } } },
        { "arrowU", new[] { new float[] { 12,20, 12,5 }, new float[] { 6,11, 12,5, 18,11 } } },
        { "arrowD", new[] { new float[] { 12,4, 12,19 }, new float[] { 6,13, 12,19, 18,13 } } },
        { "star", new[] { new float[] {
            12,3.5f, 14.6f,8.9f, 20.5f,9.7f, 16.2f,13.8f, 17.2f,19.7f, 12,16.9f, 6.8f,19.7f, 7.8f,13.8f, 3.5f,9.7f, 9.4f,8.9f, 12,3.5f } } },
    };

    /// <summary>Ikona liniowa (biała – kolor nadaje Image.color). Nazwy: map, flag, arrow, bag, doc, undo, redo, check, star,
    /// brush, eraser, rect, play, down, left, right, arrowR, arrowL, arrowU, arrowD.</summary>
    public static Sprite Icon(string name, float stroke = 2.2f)
    {
        string key = name + "|" + stroke;
        if (icons.TryGetValue(key, out var s) && s != null) return s;
        if (!iconLines.TryGetValue(name, out var lines)) return Circle;
        s = Rasterize(lines, stroke, false);
        icons[key] = s;
        return s;
    }

    /// <summary>Wypełniona gwiazdka (biała – kolor nadaje Image.color).</summary>
    public static Sprite StarFilled
    {
        get
        {
            const string key = "star|fill";
            if (icons.TryGetValue(key, out var s) && s != null) return s;
            s = Rasterize(iconLines["star"], 1.6f, true);
            icons[key] = s;
            return s;
        }
    }

    private static Sprite Rasterize(float[][] lines, float stroke, bool fillFirst)
    {
        const int S = 192;
        float scale = S / 24f;
        var tex = new Texture2D(S, S, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };

        for (int y = 0; y < S; y++)
            for (int x = 0; x < S; x++)
            {
                // punkt w układzie 24x24 (y w dół, jak w SVG)
                var p = new Vector2((x + 0.5f) / scale, 24f - (y + 0.5f) / scale);

                float d = float.MaxValue;
                foreach (var line in lines)
                    for (int i = 0; i + 3 < line.Length; i += 2)
                        d = Mathf.Min(d, DistToSegment(p, new Vector2(line[i], line[i + 1]), new Vector2(line[i + 2], line[i + 3])));

                float a = Mathf.Clamp01((stroke * 0.5f - d) * scale + 0.5f);
                if (fillFirst && InsidePolygon(p, lines[0])) a = 1f;
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, S, S), new Vector2(0.5f, 0.5f), 100f);
    }

    private static float DistToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float len = ab.sqrMagnitude;
        float t = len > 0.0001f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / len) : 0f;
        return Vector2.Distance(p, a + ab * t);
    }

    private static bool InsidePolygon(Vector2 p, float[] poly)
    {
        bool inside = false;
        int n = poly.Length / 2;
        for (int i = 0, j = n - 1; i < n; j = i++)
        {
            float xi = poly[i * 2], yi = poly[i * 2 + 1], xj = poly[j * 2], yj = poly[j * 2 + 1];
            if ((yi > p.y) != (yj > p.y) && p.x < (xj - xi) * (p.y - yi) / (yj - yi) + xi)
                inside = !inside;
        }
        return inside;
    }

    // ---------- budowanie elementów ----------

    /// <summary>Pusty element z RectTransform.</summary>
    public static RectTransform Node(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    public static Image Img(string name, Transform parent, Sprite sprite, Color color)
    {
        var rt = Node(name, parent);
        var img = rt.gameObject.AddComponent<Image>();
        img.sprite = sprite;
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    /// <summary>Zaokrąglone pole (9-slice).</summary>
    public static Image RoundBox(string name, Transform parent, Color color, int radius)
    {
        var img = Img(name, parent, Rounded(radius), color);
        img.type = Image.Type.Sliced;
        return img;
    }

    /// <summary>Zaokrąglone pole z obramowaniem: zwraca obramowanie (rodzica), fill to środek.</summary>
    public static Image BorderBox(string name, Transform parent, Color fill, Color border, int borderWidth, int radius, out Image fillImage)
    {
        var outer = RoundBox(name, parent, border, radius);
        fillImage = RoundBox("Fill", outer.transform, fill, Mathf.Max(0, radius - borderWidth));
        Stretch(fillImage.rectTransform, borderWidth, borderWidth, borderWidth, borderWidth);
        return outer;
    }

    /// <summary>Sama ramka (bez wypełnienia).</summary>
    public static Image Frame(string name, Transform parent, Color color, int thickness, int radius)
    {
        var img = Img(name, parent, Outline(radius, thickness), color);
        img.type = Image.Type.Sliced;
        return img;
    }

    public static Text Label(string name, Transform parent, string text, int size, Color color,
        TextAnchor anchor = TextAnchor.MiddleLeft, bool bold = true)
    {
        var rt = Node(name, parent);
        var t = rt.gameObject.AddComponent<Text>();
        t.font = Font;
        t.text = text;
        t.fontSize = size;
        t.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
        t.color = color;
        t.alignment = anchor;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        t.raycastTarget = false;
        t.alignByGeometry = false;
        return t;
    }

    // ---------- układ ----------

    /// <summary>Pozycja jak w projekcie: (x, y) od lewego górnego rogu rodzica, szerokość i wysokość.</summary>
    public static void Place(RectTransform rt, float x, float y, float w, float h)
    {
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = new Vector2(x, -y);
        rt.sizeDelta = new Vector2(w, h);
    }

    public static void Place(Graphic g, float x, float y, float w, float h) { Place(g.rectTransform, x, y, w, h); }

    /// <summary>Jak Place, ale obrazek z preserveAspect (szeroki albo wysoki) staje na środku pola, a nie przy jego górnej krawędzi.</summary>
    public static void PlaceCentered(Graphic g, float x, float y, float w, float h)
    {
        Place(g.rectTransform, x, y, w, h);
        g.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        g.rectTransform.anchoredPosition = new Vector2(x + w / 2f, -(y + h / 2f));
    }

    /// <summary>Rozciągnięcie na całego rodzica z marginesami.</summary>
    public static void Stretch(RectTransform rt, float left = 0f, float top = 0f, float right = 0f, float bottom = 0f)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = new Vector2(left, bottom);
        rt.offsetMax = new Vector2(-right, -top);
    }

    /// <summary>Wyśrodkowanie w rodzicu z podanym rozmiarem i przesunięciem.</summary>
    public static void Center(RectTransform rt, float w, float h, float dx = 0f, float dy = 0f)
    {
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = new Vector2(dx, dy);
        rt.sizeDelta = new Vector2(w, h);
    }
}
