using System.Collections;
using UnityEngine;

/// <summary>Wspólne klocki do prototypowych efektów rysowanych kodem (kropki, kwadraty, cząstki).</summary>
public static class ProtoFx
{
    private class Runner : MonoBehaviour { }
    private static Runner runner;
    private static Sprite dot, square;

    /// <summary>Obiekt, na którym uruchamiamy korutyny efektów (żyje przez całą grę).</summary>
    public static MonoBehaviour Host
    {
        get
        {
            if (runner == null)
            {
                var go = new GameObject("ProtoFxRunner");
                Object.DontDestroyOnLoad(go);
                runner = go.AddComponent<Runner>();
            }
            return runner;
        }
    }

    public static Sprite Dot
    {
        get
        {
            if (dot != null) return dot;
            const int s = 32;
            var tex = new Texture2D(s, s);
            for (int x = 0; x < s; x++)
                for (int y = 0; y < s; y++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(s / 2f, s / 2f));
                    tex.SetPixel(x, y, d < s / 2f ? Color.white : Color.clear);
                }
            tex.Apply();
            dot = Sprite.Create(tex, new Rect(0, 0, s, s), new Vector2(0.5f, 0.5f), s);
            return dot;
        }
    }

    public static Sprite Square
    {
        get
        {
            if (square != null) return square;
            var tex = new Texture2D(1, 1);
            tex.SetPixel(0, 0, Color.white);
            tex.Apply();
            square = Sprite.Create(tex, new Rect(0, 0, 1, 1), new Vector2(0.5f, 0.5f), 1);
            return square;
        }
    }

    /// <summary>Tworzy obiekt ze sprite'em. Z parent: pos to pozycja lokalna.</summary>
    public static SpriteRenderer Make(string name, Sprite sprite, Vector3 pos, Vector3 scale, Color color, int order,
        string layer = "Units", Transform parent = null)
    {
        var go = new GameObject(name);
        if (parent != null)
        {
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
        }
        else
        {
            go.transform.position = pos;
            GameHistory.RegisterFx(go);   // chwilowy efekt – przy cofnięciu gry jest usuwany
        }
        go.transform.localScale = scale;

        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = sprite;
        sr.color = color;
        sr.sortingLayerName = layer;
        sr.sortingOrder = order;
        return sr;
    }

    /// <summary>Zatrzymuje wszystkie efekty uruchomione na Host (przy cofnięciu gry; obiekty efektów usuwa GameHistory).</summary>
    public static void StopAll()
    {
        if (runner != null) runner.StopAllCoroutines();
    }

    /// <summary>Cząstka: leci z prędkością velocity, zmienia rozmiar (endScale = mnożnik) i zanika.</summary>
    public static void Puff(Vector3 pos, Color color, float size, Vector2 velocity, float life, float endScale = 1.5f, int order = 2000)
    {
        var sr = Make("ProtoPuff", Dot, pos, Vector3.one * size, color, order);
        Host.StartCoroutine(PuffRoutine(sr, velocity, life, endScale));
    }

    /// <summary>Rozprysk cząstek na wszystkie strony (dwa kolory na zmianę).</summary>
    public static void Burst(Vector3 pos, Color a, Color b, int count, float speed, float size, float life, int order = 2000)
    {
        for (int i = 0; i < count; i++)
        {
            float ang = (i / (float)Mathf.Max(1, count)) * Mathf.PI * 2f + Random.Range(-0.3f, 0.3f);
            Vector2 dir = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
            Puff(pos, i % 2 == 0 ? a : b, size * Random.Range(0.7f, 1.3f), dir * speed * Random.Range(0.5f, 1.2f),
                life * Random.Range(0.7f, 1.2f), 1.4f, order);
        }
    }

    private static IEnumerator PuffRoutine(SpriteRenderer sr, Vector2 velocity, float life, float endScale)
    {
        if (sr == null) yield break;
        var go = sr.gameObject;
        Vector3 s0 = go.transform.localScale;
        Color c0 = sr.color;
        float t = 0f;
        while (t < life && go != null)
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / life);
            go.transform.position += (Vector3)(velocity * Time.deltaTime);
            go.transform.localScale = s0 * Mathf.Lerp(1f, endScale, k);
            var c = c0; c.a = c0.a * (1f - k); sr.color = c;
            yield return null;
        }
        if (go != null) Object.Destroy(go);
    }
}
