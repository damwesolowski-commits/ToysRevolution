using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Liczby straconych HP wyskakujące nad jednostką („-20”): pojawiają się z lekkim powiększeniem, unoszą i znikają.
/// PROTOTYP rysowany przez OnGUI (tworzy się sam). Docelowy wygląd: CombatFxSettings.damageNumberPrefab.
/// </summary>
public class DamageNumbers : MonoBehaviour
{
    private struct Entry
    {
        public Vector3 world;
        public string text;
        public float born;
        public float xJitter;
    }

    private const float Life = 1.0f;

    private static DamageNumbers instance;
    private readonly List<Entry> entries = new List<Entry>();
    private GUIStyle style;

    public static void Show(Vector3 worldPos, int amount)
    {
        if (amount <= 0) return;

        // docelowy prefab (jeśli ustawiony)
        var s = CombatFxSettings.Instance;
        if (s != null && s.damageNumberPrefab != null)
        {
            var go = Instantiate(s.damageNumberPrefab, worldPos + new Vector3(0f, 0.6f, 0f), Quaternion.identity);
            var tm = go.GetComponentInChildren<TextMesh>();
            if (tm != null) tm.text = "-" + amount;
            go.SendMessage("SetDamageAmount", amount, SendMessageOptions.DontRequireReceiver);
            GameHistory.RegisterFx(go);
            Destroy(go, s.damageNumberLifetime);
            return;
        }

        if (instance == null)
        {
            var host = new GameObject("DamageNumbers");
            DontDestroyOnLoad(host);
            instance = host.AddComponent<DamageNumbers>();
        }

        instance.entries.Add(new Entry
        {
            world = worldPos,
            text = "-" + amount,
            born = Time.time,
            xJitter = Random.Range(-0.18f, 0.18f)
        });
    }

    /// <summary>Usuwa wszystkie liczby z ekranu (przy cofnięciu gry).</summary>
    public static void ClearAll()
    {
        if (instance != null) instance.entries.Clear();
    }

    private void Update()
    {
        if (entries.Count > 0)
            entries.RemoveAll(e => Time.time - e.born >= Life);
    }

    private void OnGUI()
    {
        if (entries.Count == 0 || Event.current.type != EventType.Repaint) return;
        var cam = Camera.main;
        if (cam == null) return;

        if (style == null)
        {
            style = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            style.normal.textColor = Color.white;
        }

        var settings = CombatFxSettings.Instance;
        Color color = settings != null ? settings.damageNumberColor : new Color(1f, 0.3f, 0.25f);
        float sizeInTiles = settings != null ? settings.damageNumberSize : 0.32f;

        Color old = GUI.color;
        foreach (var e in entries)
        {
            float t = (Time.time - e.born) / Life;
            if (t < 0f || t >= 1f) continue;

            // unoszenie: szybko na początku, potem coraz wolniej
            float rise = 1f - (1f - t) * (1f - t);
            Vector3 w = e.world + new Vector3(e.xJitter, 0.55f + 0.7f * rise, 0f);
            Vector3 sp = cam.WorldToScreenPoint(w);
            if (sp.z < 0f || sp.x > cam.pixelRect.xMax) continue;   // poza widokiem mapy (pod panelem gry)

            // wielkość cyfr zależna od zoomu kamery (ułamek pola)
            float tilePixels = Mathf.Abs(cam.WorldToScreenPoint(w + Vector3.right).x - sp.x);
            float pop = t < 0.12f ? Mathf.Lerp(1.6f, 1f, t / 0.12f) : 1f;
            style.fontSize = Mathf.RoundToInt(Mathf.Clamp(tilePixels * sizeInTiles, 12f, 48f) * pop);

            float alpha = t < 0.6f ? 1f : 1f - (t - 0.6f) / 0.4f;
            var r = new Rect(sp.x - 80f, Screen.height - sp.y - 30f, 160f, 60f);

            // czarna obwódka, żeby liczba była czytelna na każdym tle
            GUI.color = new Color(0f, 0f, 0f, alpha);
            float o = Mathf.Max(1f, style.fontSize / 14f);
            GUI.Label(new Rect(r.x - o, r.y, r.width, r.height), e.text, style);
            GUI.Label(new Rect(r.x + o, r.y, r.width, r.height), e.text, style);
            GUI.Label(new Rect(r.x, r.y - o, r.width, r.height), e.text, style);
            GUI.Label(new Rect(r.x, r.y + o, r.width, r.height), e.text, style);

            GUI.color = new Color(color.r, color.g, color.b, alpha);
            GUI.Label(r, e.text, style);
        }
        GUI.color = old;
    }
}
