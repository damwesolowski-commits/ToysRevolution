using UnityEngine;

/// <summary>
/// Obrazki kursorów kontekstowych. Jeśli w Assets/Resources/Cursors/ leży sprite o danej nazwie
/// (Shovel, PushArrow, Forbidden), używany jest on; inaczej prototyp rysowany kodem.
/// Strzałka ma być skierowana w prawo (kursor sam ją obraca).
/// </summary>
public static class CursorSprites
{
    private static Sprite shovel, pushArrow, forbidden;

    public static Sprite Shovel { get { return shovel != null ? shovel : (shovel = Load("Shovel") ?? Draw(DrawShovel)); } }
    public static Sprite PushArrow { get { return pushArrow != null ? pushArrow : (pushArrow = Load("PushArrow") ?? Draw(DrawArrow)); } }
    public static Sprite Forbidden { get { return forbidden != null ? forbidden : (forbidden = Load("Forbidden") ?? Draw(DrawForbidden)); } }

    private static Sprite Load(string name)
    {
        var s = Resources.Load<Sprite>("Cursors/" + name);
        return s;
    }

    private const int S = 96;

    private static Sprite Draw(System.Func<float, float, Color> pixel)
    {
        var tex = new Texture2D(S, S, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
        var px = new Color[S * S];
        for (int y = 0; y < S; y++)
            for (int x = 0; x < S; x++)
            {
                // 4 próbki na piksel – gładkie krawędzie
                Color acc = Color.clear;
                for (int sy = 0; sy < 2; sy++)
                    for (int sx = 0; sx < 2; sx++)
                    {
                        float u = (x + 0.25f + sx * 0.5f) / S * 2f - 1f;
                        float v = (y + 0.25f + sy * 0.5f) / S * 2f - 1f;
                        acc += pixel(u, v);
                    }
                px[y * S + x] = acc / 4f;
            }
        tex.SetPixels(px);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, S, S), new Vector2(0.5f, 0.5f), S);
    }

    private static readonly Color Ink = new Color(0.18f, 0.12f, 0.08f, 1f);

    // u, v w zakresie -1..1, środek obrazka = (0,0)

    /// <summary>Zakaz w stylu kursora myszy: czarne kółko z ukośną kreską, biała obwódka, środek przezroczysty.</summary>
    private static Color DrawForbidden(float u, float v)
    {
        float r = Mathf.Sqrt(u * u + v * v);
        // przekątna z lewego górnego do prawego dolnego
        float dLine = Mathf.Abs(u + v) / 1.4142f;
        bool ring = r < 0.8f && r > 0.56f;
        bool bar = r < 0.62f && dLine < 0.12f;
        if (ring || bar) return Color.black;
        bool outline = (r < 0.94f && r >= 0.8f) ||
                       (r <= 0.56f && r > 0.44f && dLine >= 0.12f) ||
                       (r < 0.6f && dLine >= 0.12f && dLine < 0.24f);
        if (outline) return Color.white;
        return Color.clear;
    }

    private static Color DrawArrow(float u, float v)
    {
        // grot: trójkąt z wierzchołkiem po prawej; trzon: prostokąt
        var fill = new Color(1f, 0.62f, 0.12f, 1f);
        bool head = u > 0.05f && u < 0.9f && Mathf.Abs(v) < (0.9f - u) * 0.95f;
        bool shaft = u > -0.85f && u <= 0.1f && Mathf.Abs(v) < 0.22f;
        if (head || shaft)
        {
            bool edgeHead = head && (u < 0.12f && Mathf.Abs(v) > 0.22f || Mathf.Abs(v) > (0.9f - u) * 0.95f - 0.11f);
            bool edgeShaft = shaft && (Mathf.Abs(v) > 0.14f || u < -0.77f);
            if ((head && !edgeHead) || (shaft && !edgeShaft && !head)) return fill;
            return Ink;
        }
        return Color.clear;
    }

    private static Color DrawShovel(float u, float v)
    {
        // obrót o 45°: łopata ukośnie, ostrze w lewym dolnym rogu
        float a = 0.7071f;
        float x = (u + v) * a;       // wzdłuż trzonka
        float y = (v - u) * a;       // w poprzek
        var wood = new Color(0.62f, 0.4f, 0.2f, 1f);
        var metal = new Color(0.72f, 0.75f, 0.8f, 1f);

        // uchwyt (poprzeczka na końcu)
        if (x > 0.62f && x < 0.8f && Mathf.Abs(y) < 0.22f) return Mathf.Abs(y) > 0.15f || x > 0.74f ? Ink : wood;
        // trzonek
        if (x > -0.25f && x <= 0.62f && Mathf.Abs(y) < 0.08f) return Mathf.Abs(y) > 0.04f ? Ink : wood;
        // ostrze: zaokrąglone, szersze
        float bx = x + 0.55f;
        float w = 0.3f * Mathf.Sqrt(Mathf.Clamp01(1f - Mathf.Pow(Mathf.Clamp(-(bx) / 0.4f, -1f, 1f), 2f)));
        if (x <= -0.25f && x > -0.95f && Mathf.Abs(y) < Mathf.Min(0.3f, w + (x > -0.55f ? 0.3f : 0f)))
        {
            float lim = Mathf.Min(0.3f, w + (x > -0.55f ? 0.3f : 0f));
            return Mathf.Abs(y) > lim - 0.06f || x < -0.89f || x > -0.31f ? Ink : metal;
        }
        return Color.clear;
    }
}
