using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Resztki po pokonanej jednostce (Player albo Enemy). Zbiera je wyłącznie Kucharz (akcją LPM z pola obok,
/// patrz CookSummoner). Dziedziczy po GridPickupBase, więc leżą w rejestrze przedmiotów (np. Budowniczy
/// nie postawi na nich muru), ale automatyczne podnoszenie jest wyłączone dla wszystkich jednostek.
///
/// Wygląd: prefab Assets/Prefabs/Objects/Remains.prefab (w edytorze znajdowany sam; w buildzie wpisz go
/// w polu Remains Prefab komponentu GridPickupManager). Bez prefabu tworzy się prosty tymczasowy sprite
/// (skrzyżowane kości) rysowany kodem.
/// </summary>
public class RemainsPickup : GridPickupBase, IUndoAware
{
    private static readonly Dictionary<Vector2Int, RemainsPickup> Registry = new();
    private static Sprite placeholderSprite;

    private Vector2Int tile;
    private bool inRegistry;
    private string toySkin;
    private Color toyTint = Color.white;

    /// <summary>Resztki leżące na tym polu (albo null).</summary>
    public static RemainsPickup GetAt(Vector2Int cell)
    {
        // resztki zebrane przez Kucharza są odkładane (nieaktywne), a nie niszczone – wtedy ich tu „nie ma”
        return Registry.TryGetValue(cell, out var r) && r != null && r.gameObject.activeInHierarchy ? r : null;
    }

    /// <summary>
    /// Tworzy resztki na polu. Nie tworzy ich na polach, na których jednostka by "zatonęła" (śmiercionośne, niechodzalne).
    /// sourceRenderer = sprite zmarłej jednostki (do ustawienia warstwy rysowania).
    /// </summary>
    public static RemainsPickup SpawnAt(Vector2Int cell, SpriteRenderer sourceRenderer = null, string landedToySkin = null)
    {
        var tl = TileLogicManager.Instance;
        if (tl == null || tl.groundTilemap == null) return null;

        var data = tl.gridData != null ? tl.gridData.GetCell(cell) : null;
        // kolce też są „deadly”, ale resztki na nich zostają (zginęło się, a nie utonęło / spadło)
        if (data != null && ((data.isDeadly && !data.isSpike) || !data.walkable)) return null;

        // jedno pole = jedne resztki (np. dwie jednostki zginęły w tym samym miejscu)
        if (GetAt(cell) != null) return null;

        Vector3 pos = tl.groundTilemap.GetCellCenterWorld(new Vector3Int(cell.x, cell.y, 0));

        GameObject go;
        GameObject prefab = GridPickupManager.Instance != null ? GridPickupManager.Instance.remainsPrefab : null;
#if UNITY_EDITOR
        // w edytorze działa bez przypisywania; w buildzie prefab musi być wpisany w GridPickupManager
        if (prefab == null)
            prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Objects/Remains.prefab");
#endif
        if (prefab != null)
        {
            go = Instantiate(prefab, pos, Quaternion.identity);
        }
        else
        {
            go = new GameObject("Remains");
            go.transform.position = pos;

            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = UnitMotion55.RemainsFrame("Gracz") ?? GetPlaceholderSprite();
            go.transform.localScale = Vector3.one;

            if (sourceRenderer != null)
            {
                sr.sortingLayerID = sourceRenderer.sortingLayerID;
                sr.sortingOrder = sourceRenderer.sortingOrder - 1;
            }
        }

        var remains = go.GetComponent<RemainsPickup>();
        if (remains == null) remains = go.AddComponent<RemainsPickup>();
        if (!string.IsNullOrEmpty(landedToySkin))
        {
            remains.toySkin = landedToySkin;
            remains.toyTint = sourceRenderer != null ? sourceRenderer.color : Color.white;
            remains.ApplyToyAppearance();
        }
        else
        {
            remains.StartCoroutine(remains.Appear(0.6f));
        }
        return remains;
    }

    /// <summary>
    /// Szczątki rozsypują się i znikają (np. wysunął się pod nimi śmiercionośny klocek). Prototyp: obłoczek kawałków;
    /// docelowo można dodać prefab efektu. Szczątki są odkładane, więc „Cofnij” je przywraca.
    /// </summary>
    public void Crumble()
    {
        if (!gameObject.activeInHierarchy) return;
        ProtoFx.Burst(transform.position, new Color(0.93f, 0.9f, 0.8f), new Color(0.65f, 0.6f, 0.5f), 14, 1.3f, 0.1f, 0.6f, 2004);
        GameHistory.Retire(gameObject);
    }

    /// <summary>Płynne pojawienie się: przezroczystość 0→1 i lekkie „wyrośnięcie” z mniejszego rozmiaru.</summary>
    private System.Collections.IEnumerator Appear(float duration)
    {
        var renderers = GetComponentsInChildren<SpriteRenderer>();
        var baseAlpha = new float[renderers.Length];
        for (int i = 0; i < renderers.Length; i++)
        {
            baseAlpha[i] = renderers[i].color.a;
            var c = renderers[i].color; c.a = 0f; renderers[i].color = c;
        }

        Vector3 baseScale = transform.localScale;
        appearBaseScale = baseScale;
        appearing = true;
        transform.localScale = baseScale * 0.6f;

        float t = 0f;
        while (t < duration)
        {
            t += Time.deltaTime;
            float k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / duration));
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] == null) continue;
                var c = renderers[i].color; c.a = baseAlpha[i] * k; renderers[i].color = c;
            }
            transform.localScale = Vector3.LerpUnclamped(baseScale * 0.6f, baseScale, k);
            yield return null;
        }

        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] == null) continue;
            var c = renderers[i].color; c.a = baseAlpha[i]; renderers[i].color = c;
        }
        transform.localScale = baseScale;
        appearing = false;
    }

    private void ApplyToyAppearance()
    {
        if (string.IsNullOrEmpty(toySkin)) return;
        var sprite = UnitMotion55.RemainsFrame(toySkin);
        var renderer = GetComponentInChildren<SpriteRenderer>(true);
        if (sprite == null || renderer == null) return;
        renderer.sprite = sprite;
        renderer.color = toyTint;
    }

    // --- Cofnij / Ponów ---
    private bool appearing;            // trwa płynne pojawianie się
    private Vector3 appearBaseScale;

    public void OnUndoBeforeRestore() { }

    public void OnUndoRestored()
    {
        ApplyToyAppearance();
        // zapis trafił w trakcie pojawiania się resztek → pokazujemy je od razu w pełni
        if (!appearing) return;
        appearing = false;
        transform.localScale = appearBaseScale;
        foreach (var r in GetComponentsInChildren<SpriteRenderer>(true))
        {
            var c = r.color; c.a = 1f; r.color = c;
        }
    }

    protected override void Start()
    {
        base.Start();
        RegisterTile();

        // prefab bez sprite'a (np. Resources/Remains) dostaje tymczasowy sprite rysowany kodem
        var sr = GetComponentInChildren<SpriteRenderer>();
        if (sr != null && sr.sprite == null)
            sr.sprite = GetPlaceholderSprite();
    }

    private void RegisterTile()
    {
        if (inRegistry) return;

        var tl = TileLogicManager.Instance;
        if (tl == null || tl.groundTilemap == null) return;

        tile = tl.WorldToGrid(transform.position);
        Registry[tile] = this;
        inRegistry = true;
    }

    protected override void OnDestroy()
    {
        if (inRegistry && Registry.TryGetValue(tile, out var r) && r == this)
            Registry.Remove(tile);
        inRegistry = false;

        base.OnDestroy();
    }

    // Nikt nie podnosi resztek przez samo wejście na pole – Kucharz zbiera je akcją.
    protected override bool OnTryPickup(GameObject unit) => false;

    // ------------------------------------------------------------------

    private static Sprite GetPlaceholderSprite()
    {
        if (placeholderSprite != null) return placeholderSprite;

        const int size = 64;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };

        var clear = new Color(0, 0, 0, 0);
        var bone = new Color(0.93f, 0.9f, 0.8f, 1f);
        var outline = new Color(0.25f, 0.2f, 0.15f, 1f);

        // dwie skrzyżowane kości: odcinek + zaokrąglone końce
        Vector2 a1 = new Vector2(12, 12), b1 = new Vector2(52, 52);
        Vector2 a2 = new Vector2(12, 52), b2 = new Vector2(52, 12);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                var p = new Vector2(x + 0.5f, y + 0.5f);
                float d = Mathf.Min(DistToBone(p, a1, b1), DistToBone(p, a2, b2));

                if (d <= 5f) tex.SetPixel(x, y, bone);
                else if (d <= 7f) tex.SetPixel(x, y, outline);
                else tex.SetPixel(x, y, clear);
            }
        }
        tex.Apply();

        placeholderSprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
        placeholderSprite.name = "Remains_Placeholder";
        return placeholderSprite;
    }

    /// <summary>Odległość od kości: odcinek z zgrubieniami na końcach.</summary>
    private static float DistToBone(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
        float shaft = Vector2.Distance(p, a + ab * t) * 1.8f;

        // zgrubienia (kłykcie) na końcach
        float knobA = Vector2.Distance(p, a) - 3f;
        float knobB = Vector2.Distance(p, b) - 3f;

        return Mathf.Min(shaft, Mathf.Min(knobA, knobB));
    }
}
