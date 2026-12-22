using System.Collections;
using UnityEngine;

/// <summary>Jak skończyła się kula (do animacji): zgnieciona przez klocek, wpadła do dziury, wpadła do wody.</summary>
public enum BallEnd { None, Crushed, FallInHole, Drown }

/// <summary>
/// Prototypowe animacje końca kuli rysowane kodem. Kula jest od razu odkładana z gry (jak dotąd), a w jej miejscu gra
/// krótka „kopia wizualna”, którą ten skrypt animuje i usuwa. Zasada projektu: każdą animację-prototyp da się podmienić
/// na docelową grafikę – tu wystarczy zamienić ciało metody Play (albo dodać prefaby) bez zmian w logice kuli.
/// </summary>
public static class BallFx
{
    public static void Play(RollingBall ball, BallEnd end, Vector3 target)
    {
        if (ball == null || end == BallEnd.None) return;

        var src = ball.GetComponentInChildren<SpriteRenderer>();
        var go = new GameObject("BallDeathVisual");
        go.transform.position = ball.transform.position;
        go.transform.rotation = ball.transform.rotation;
        go.transform.localScale = ball.transform.lossyScale;
        GameHistory.RegisterFx(go);   // chwilowy efekt – przy cofnięciu gry jest usuwany

        var sr = go.AddComponent<SpriteRenderer>();
        if (src != null)
        {
            sr.sprite = src.sprite;
            if (src.sharedMaterial != null && src.sharedMaterial.HasProperty("_StoneRotation"))
            {
                sr.sharedMaterial = src.sharedMaterial;
                var properties = new MaterialPropertyBlock();
                src.GetPropertyBlock(properties);
                sr.SetPropertyBlock(properties);
            }
            sr.color = src.color;
            sr.sortingLayerID = src.sortingLayerID;
            sr.sortingOrder = src.sortingOrder;
        }
        else
        {
            sr.sprite = ProtoFx.Dot;
            sr.color = new Color(0.9f, 0.5f, 0.2f);
            sr.sortingLayerName = "Units";
        }

        ProtoFx.Host.StartCoroutine(Run(go, sr, end, target));
    }

    private static IEnumerator Run(GameObject go, SpriteRenderer sr, BallEnd end, Vector3 target)
    {
        // 1) kula dotacza się do miejsca zdarzenia (środek pola z wodą/dziurą albo krawędź klocka)
        Vector3 from = go.transform.position;
        Vector3 to = new Vector3(target.x, target.y, from.z);
        float dist = Vector2.Distance(from, to);
        if (dist > 0.01f)
        {
            float dur = Mathf.Clamp(dist * 0.45f, 0.1f, 0.35f);
            float t = 0f;
            while (t < dur && go != null)
            {
                t += Time.deltaTime;
                go.transform.position = Vector3.Lerp(from, to, Mathf.Clamp01(t / dur));
                go.transform.Rotate(0f, 0f, -360f * Time.deltaTime / dur * 0.5f);
                yield return null;
            }
        }
        if (go == null) yield break;

        switch (end)
        {
            case BallEnd.Crushed: yield return Crush(go, sr); break;
            case BallEnd.FallInHole: yield return Fall(go, sr); break;
            case BallEnd.Drown: yield return Sink(go, sr); break;
        }

        if (go != null) Object.Destroy(go);
    }

    /// <summary>Zgniecenie: kula spłaszcza się o klocek, po czym pryska kawałkami i obłoczkiem.</summary>
    private static IEnumerator Crush(GameObject go, SpriteRenderer sr)
    {
        Vector3 s0 = go.transform.localScale;
        Vector3 p = go.transform.position;
        float t = 0f;
        const float squash = 0.14f;
        while (t < squash && go != null)
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / squash);
            go.transform.localScale = new Vector3(s0.x * Mathf.Lerp(1f, 1.45f, k), s0.y * Mathf.Lerp(1f, 0.3f, k), s0.z);
            go.transform.position = p + new Vector3(0f, -s0.y * 0.35f * k * 0.5f, 0f);
            yield return null;
        }
        yield return new WaitForSeconds(0.06f);

        if (go == null) yield break;
        Vector3 at = go.transform.position;
        Color baseCol = sr.color;
        ProtoFx.Burst(at, baseCol, Color.Lerp(baseCol, Color.white, 0.6f), 12, 1.7f, 0.1f, 0.5f, sr.sortingOrder + 3);
        ProtoFx.Burst(at, new Color(0.85f, 0.85f, 0.85f, 0.8f), new Color(0.6f, 0.6f, 0.6f, 0.8f), 6, 0.8f, 0.16f, 0.45f, sr.sortingOrder + 2);
    }

    /// <summary>Dziura / przepaść: kula kręci się, maleje, zapada się i znika.</summary>
    private static IEnumerator Fall(GameObject go, SpriteRenderer sr)
    {
        Vector3 s0 = go.transform.localScale;
        Vector3 p = go.transform.position;
        Color c0 = sr.color;
        const float dur = 0.75f;
        float t = 0f;
        while (t < dur && go != null)
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / dur);
            float e = k * k;
            go.transform.localScale = s0 * Mathf.Lerp(1f, 0.05f, e);
            go.transform.position = p + new Vector3(0f, Mathf.Sin(Mathf.Min(k * 3f, 1f) * Mathf.PI) * 0.06f - 0.14f * e, 0f);
            go.transform.Rotate(0f, 0f, 540f * Time.deltaTime);
            float shade = Mathf.Lerp(1f, 0.25f, e);
            sr.color = new Color(c0.r * shade, c0.g * shade, c0.b * shade, k > 0.7f ? c0.a * (1f - (k - 0.7f) / 0.3f) : c0.a);
            yield return null;
        }
        if (go != null)
            ProtoFx.Puff(p, new Color(0.75f, 0.7f, 0.65f, 0.6f), 0.22f, new Vector2(0f, 0.3f), 0.4f, 1.8f, sr.sortingOrder + 1);
    }

    /// <summary>Woda: plusk, kula tonie, kręgi na wodzie i bąbelki.</summary>
    private static IEnumerator Sink(GameObject go, SpriteRenderer sr)
    {
        Vector3 s0 = go.transform.localScale;
        Vector3 p = go.transform.position;
        Color c0 = sr.color;
        Color splashA = new Color(0.45f, 0.75f, 1f, 0.9f), splashB = new Color(0.9f, 0.97f, 1f, 0.9f);

        // plusk
        ProtoFx.Burst(p + new Vector3(0f, -0.05f, 0f), splashA, splashB, 12, 1.5f, 0.09f, 0.5f, sr.sortingOrder + 3);

        // krąg na wodzie (spłaszczona kropka rozchodzi się i zanika)
        var ripple = ProtoFx.Make("BallRipple", ProtoFx.Dot, p + new Vector3(0f, -0.05f, 0f), new Vector3(0.3f, 0.14f, 1f),
            new Color(0.8f, 0.93f, 1f, 0.55f), sr.sortingOrder - 1);
        ProtoFx.Host.StartCoroutine(Ripple(ripple));

        const float dur = 0.9f;
        float t = 0f, bubbleTimer = 0f;
        while (t < dur && go != null)
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / dur);
            go.transform.localScale = s0 * Mathf.Lerp(1f, 0.7f, k);
            go.transform.position = p + new Vector3(Mathf.Sin(t * 18f) * 0.015f * (1f - k), -0.2f * k + Mathf.Sin(Mathf.Min(k * 4f, 1f) * Mathf.PI) * 0.05f, 0f);
            go.transform.Rotate(0f, 0f, 90f * Time.deltaTime * (1f - k));
            var tint = Color.Lerp(c0, new Color(0.35f, 0.55f, 0.85f, c0.a), k);
            tint.a = c0.a * (1f - Mathf.Clamp01((k - 0.4f) / 0.6f));
            sr.color = tint;

            bubbleTimer -= Time.deltaTime;
            if (bubbleTimer <= 0f && k < 0.85f)
            {
                bubbleTimer = 0.09f;
                ProtoFx.Puff(p + new Vector3(Random.Range(-0.15f, 0.15f), -0.05f, 0f), new Color(0.85f, 0.95f, 1f, 0.8f),
                    Random.Range(0.05f, 0.09f), new Vector2(Random.Range(-0.05f, 0.05f), 0.45f), 0.55f, 1.3f, sr.sortingOrder + 2);
            }
            yield return null;
        }
    }

    private static IEnumerator Ripple(SpriteRenderer sr)
    {
        if (sr == null) yield break;
        var go = sr.gameObject;
        Vector3 s0 = go.transform.localScale;
        Color c0 = sr.color;
        const float dur = 0.9f;
        float t = 0f;
        while (t < dur && go != null)
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / dur);
            go.transform.localScale = new Vector3(Mathf.Lerp(s0.x, 1.1f, k), Mathf.Lerp(s0.y, 0.5f, k), 1f);
            var c = c0; c.a = c0.a * (1f - k); sr.color = c;
            yield return null;
        }
        if (go != null) Object.Destroy(go);
    }
}
