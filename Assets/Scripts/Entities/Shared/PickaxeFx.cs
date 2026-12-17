using System.Collections;
using UnityEngine;

/// <summary>
/// Efekty rozbijania kilofem (PROTOTYPY rysowane kodem, do podmiany bez zmiany kodu):
///  - Chop: zamach kilofem znad głowy w stronę przeszkody (docelowo: PickaxeAbility.swingPrefab),
///  - Strike: uderzenie w przeszkodę – iskry, odłamki, kurz (docelowo: hitFxPrefab / breakFxPrefab
///    przy kafelku w BreakableTilesConfig),
///  - Progress: kropki nad przeszkodą, po jednej na każde potrzebne uderzenie.
/// Drżenie przeszkody robi PickaxeBreaker (przesuwa sam kafelek na mapie).
/// </summary>
public static class PickaxeFx
{
    /// <summary>Czas zamachu; uderzenie następuje na jego końcu.</summary>
    public const float ChopTime = 0.3f;

    public static readonly Color DefaultDebris = new Color(0.62f, 0.58f, 0.52f, 1f);

    // ---------------- zamach ----------------

    public static void Chop(GameObject unit, Vector3 target, Sprite icon, float duration, GameObject prefab, float prefabLifetime)
    {
        if (unit == null) return;
        Vector3 from = unit.transform.position;
        Vector3 dir = target - from;
        dir.z = 0f;
        dir = dir.sqrMagnitude > 0.0001f ? dir.normalized : Vector3.right;

        if (prefab != null)
        {
            float angle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;
            var fx = Object.Instantiate(prefab, from, Quaternion.Euler(0f, 0f, angle));
            GameHistory.RegisterFx(fx);
            Object.Destroy(fx, Mathf.Max(0.05f, prefabLifetime));
            return;
        }
        ProtoFx.Host.StartCoroutine(ChopRoutine(unit.transform, from, dir, icon, Mathf.Max(0.08f, duration)));
    }

    private static IEnumerator ChopRoutine(Transform unit, Vector3 from, Vector3 dir, Sprite icon, float dur)
    {
        SpriteRenderer sr;
        if (icon != null)
        {
            float size = Mathf.Max(icon.bounds.size.x, icon.bounds.size.y);
            sr = ProtoFx.Make("PickaxeChop", icon, from, Vector3.one * (size > 0.001f ? 0.5f / size : 1f), Color.white, 2012);
        }
        else
        {
            sr = ProtoFx.Make("PickaxeChop", ProtoFx.Square, from, new Vector3(0.08f, 0.4f, 1f), new Color(0.55f, 0.4f, 0.25f), 2012);
        }
        var go = sr.gameObject;

        float side = dir.x >= 0f ? 1f : -1f;               // zamach zawsze „znad głowy” w stronę celu
        float baseAngle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;
        float t = 0f;
        while (t < dur && go != null)
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / dur);
            float e = k * k;                                 // przyspiesza do uderzenia

            Vector3 origin = unit != null ? unit.position : from;
            Vector3 pos = origin + dir * Mathf.Lerp(0.15f, 0.62f, e) + Vector3.up * Mathf.Lerp(0.38f, 0.05f, e);
            go.transform.position = pos;
            go.transform.rotation = Quaternion.Euler(0f, 0f, baseAngle + side * Mathf.Lerp(115f, -20f, e));

            if (k > 0.55f)
                ProtoFx.Puff(pos, new Color(1f, 1f, 1f, 0.45f), 0.09f, Vector2.zero, 0.12f, 0.3f, 2011);
            yield return null;
        }

        // krótka chwila „w przeszkodzie”, potem znika
        float hold = 0.08f;
        while (hold > 0f && go != null)
        {
            hold -= Time.deltaTime;
            yield return null;
        }
        if (go != null) Object.Destroy(go);
    }

    // ---------------- uderzenie ----------------

    /// <summary>Uderzenie w przeszkodę. final = ostatnie uderzenie (przeszkoda się rozpada).</summary>
    public static void Strike(Vector3 center, Vector3 fromUnit, Color debris, bool final, GameObject prefab, float prefabLifetime)
    {
        if (prefab != null)
        {
            var fx = Object.Instantiate(prefab, center, Quaternion.identity);
            GameHistory.RegisterFx(fx);
            Object.Destroy(fx, Mathf.Max(0.05f, prefabLifetime));
            return;
        }

        if (debris.a <= 0.01f) debris = DefaultDebris;
        Color dark = Color.Lerp(debris, Color.black, 0.35f);

        // punkt styku: brzeg przeszkody od strony jednostki
        Vector3 toUnit = fromUnit - center;
        toUnit.z = 0f;
        toUnit = toUnit.sqrMagnitude > 0.0001f ? toUnit.normalized : Vector3.down;
        Vector3 contact = center + toUnit * (final ? 0.1f : 0.32f);

        // iskry
        ProtoFx.Burst(contact, new Color(1f, 0.95f, 0.55f), Color.white, final ? 6 : 5, 1.6f, 0.06f, 0.18f, 2014);

        // odłamki: lecą w górę i spadają
        int chips = final ? 16 : 6;
        for (int i = 0; i < chips; i++)
        {
            Vector2 v;
            if (final)
            {
                float a = Random.Range(0f, Mathf.PI * 2f);
                v = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * Random.Range(1.2f, 2.6f) + Vector2.up * 1.2f;
            }
            else
            {
                // odpryskują w stronę jednostki
                v = (Vector2)toUnit * Random.Range(0.6f, 1.6f) + new Vector2(Random.Range(-0.9f, 0.9f), Random.Range(1.2f, 2.4f));
            }
            float size = Random.Range(0.06f, final ? 0.16f : 0.11f);
            var sr = ProtoFx.Make("PickaxeChip", ProtoFx.Square, final ? center : contact, Vector3.one * size,
                i % 3 == 0 ? dark : debris, 2013);
            ProtoFx.Host.StartCoroutine(ChipRoutine(sr, v, Random.Range(-540f, 540f), Random.Range(0.45f, 0.75f)));
        }

        // kurz
        int dust = final ? 7 : 3;
        for (int i = 0; i < dust; i++)
        {
            Vector2 drift = new Vector2(Random.Range(-0.35f, 0.35f), Random.Range(0.05f, 0.3f));
            ProtoFx.Puff((final ? center : contact) + (Vector3)Random.insideUnitCircle * (final ? 0.3f : 0.1f),
                new Color(0.85f, 0.8f, 0.72f, 0.55f), final ? 0.32f : 0.18f, drift, final ? 0.7f : 0.45f, 2.2f, 2010);
        }
    }

    private static IEnumerator ChipRoutine(SpriteRenderer sr, Vector2 v, float spin, float life)
    {
        if (sr == null) yield break;
        var go = sr.gameObject;
        Color c0 = sr.color;
        float t = 0f;
        float floorY = go.transform.position.y - 0.35f;
        while (t < life && go != null)
        {
            float dt = Time.deltaTime;
            t += dt;
            v.y -= 7f * dt;                                   // grawitacja
            var p = go.transform.position + (Vector3)(v * dt);
            if (p.y < floorY) { p.y = floorY; v.y = -v.y * 0.3f; v.x *= 0.6f; }
            go.transform.position = p;
            go.transform.Rotate(0f, 0f, spin * dt);
            float k = t / life;
            var c = c0; c.a = k < 0.7f ? 1f : 1f - (k - 0.7f) / 0.3f; sr.color = c;
            yield return null;
        }
        if (go != null) Object.Destroy(go);
    }

    // ---------------- kropki postępu ----------------

    /// <summary>Kropki nad przeszkodą: ile uderzeń potrzeba i ile już zrobiono.</summary>
    public sealed class Progress
    {
        private readonly GameObject root;
        private readonly SpriteRenderer[] fills;
        private static readonly Color Empty = new Color(1f, 1f, 1f, 0.28f);
        private static readonly Color Done = new Color(0.95f, 0.6f, 0.18f, 1f);

        public Progress(Vector3 center, int total, int done)
        {
            total = Mathf.Clamp(total, 1, 12);
            root = ProtoFx.Make("PickaxeProgress", null, center + new Vector3(0f, 0.62f, 0f), Vector3.one, Color.white, 2020).gameObject;
            fills = new SpriteRenderer[total];
            const float step = 0.2f;
            float x0 = -(total - 1) * step / 2f;
            for (int i = 0; i < total; i++)
            {
                var pos = new Vector3(x0 + i * step, 0f, 0f);
                ProtoFx.Make("Back", ProtoFx.Dot, pos, Vector3.one * 0.17f, new Color(0.12f, 0.08f, 0.05f, 0.75f), 2020, "Units", root.transform);
                fills[i] = ProtoFx.Make("Fill", ProtoFx.Dot, pos, Vector3.one * 0.11f, Empty, 2021, "Units", root.transform);
            }
            Set(done, false);
        }

        /// <summary>Wypełnia „done” kropek; pop = ostatnio wypełniona kropka podskakuje.</summary>
        public void Set(int done, bool pop = true)
        {
            if (root == null) return;
            for (int i = 0; i < fills.Length; i++)
            {
                if (fills[i] == null) continue;
                fills[i].color = i < done ? Done : Empty;
                fills[i].transform.localScale = Vector3.one * 0.11f;
            }
            int last = Mathf.Clamp(done - 1, 0, fills.Length - 1);
            if (pop && done > 0 && fills[last] != null)
                ProtoFx.Host.StartCoroutine(PopRoutine(fills[last].transform));
        }

        private static IEnumerator PopRoutine(Transform t)
        {
            float time = 0f;
            const float dur = 0.22f;
            while (time < dur && t != null)
            {
                time += Time.deltaTime;
                float k = Mathf.Clamp01(time / dur);
                t.localScale = Vector3.one * (0.11f * (1f + 0.8f * Mathf.Sin(k * Mathf.PI)));
                yield return null;
            }
            if (t != null) t.localScale = Vector3.one * 0.11f;
        }

        public void Destroy()
        {
            if (root != null) Object.Destroy(root);
        }
    }
}
