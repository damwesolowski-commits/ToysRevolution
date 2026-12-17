using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Stan Jetpacka jednostki: paliwo, czy jednostka jest w powietrzu, efekt lotu i pasek paliwa.
/// Dodawany automatycznie przez UnitInventory; działa tylko z bronią ze zdolnością JetpackAbility.
/// </summary>
public class JetpackFlyer : MonoBehaviour, IUndoAware
{
    private UnitInventory inventory;
    private GridMover gridMover;
    private SelectableHighlight selectable;
    private Health health;

    // cząstki (płomienie, dym) żyją na osobnym obiekcie – znikną same, nawet gdy jednostka zostanie usunięta
    private class ParticleRunner : MonoBehaviour { }
    private static ParticleRunner particleRunner;
    private static ParticleRunner Runner
    {
        get
        {
            if (particleRunner == null)
            {
                var go = new GameObject("JetpackParticles");
                DontDestroyOnLoad(go);
                particleRunner = go.AddComponent<ParticleRunner>();
            }
            return particleRunner;
        }
    }

    private float fuel;
    private Vector2Int? flyingOver;     // pole, nad którym jednostka teraz leci / wisi
    private bool flyingPaid;            // paliwo za to pole już pobrane (np. zawalił się most pod jednostką)
    [UndoIgnore] private GameObject visual;   // odtwarzany ze stanu po cofnięciu (OnUndoRestored)
    private float flameTimer;

    public bool HasJetpack => TryGetAbility(out _);
    public float Fuel => fuel;
    public int MaxFuel => TryGetAbility(out var a) ? a.maxFuel : 0;
    public bool IsFlying => flyingOver.HasValue;
    public bool IsFlyingOver(Vector2Int tile) => flyingOver.HasValue && flyingOver.Value == tile;
    /// <summary>Leci nad polem, za które paliwo zostanie pobrane dopiero przy wylocie.</summary>
    public bool IsFlyingOverUnpaid(Vector2Int tile) => IsFlyingOver(tile) && !flyingPaid;

    private void Awake()
    {
        inventory = GetComponent<UnitInventory>();
        gridMover = GetComponent<GridMover>();
        selectable = GetComponent<SelectableHighlight>();
        if (inventory != null) inventory.OnWeaponChanged += HandleWeaponChanged;
        if (HasJetpack) fuel = MaxFuel;
    }

    private void OnDestroy()
    {
        if (inventory != null) inventory.OnWeaponChanged -= HandleWeaponChanged;
    }

    private void HandleWeaponChanged(WeaponConfig w)
    {
        // nowy Jetpack = pełny bak; inna broń = koniec lotu
        if (HasJetpack) fuel = MaxFuel;
        else SetFlying(null);
    }

    /// <summary>Pełny bak? (wtedy kolejnego Jetpacka nie da się podnieść)</summary>
    public bool IsFuelFull => HasJetpack && fuel >= MaxFuel - 0.001f;

    public void Refuel() { if (HasJetpack) fuel = MaxFuel; }

    // ==================================================================
    //  Pola, nad którymi się lata
    // ==================================================================

    /// <summary>Pole, nad którym Jetpack się włącza: śliskie, zabijające (niezneutralizowane), woda, dziura, kolce.</summary>
    public static bool IsFlyTile(TileLogicManager tl, Vector2Int tile)
    {
        if (tl == null || tl.groundTilemap == null) return false;
        Vector3 w = tl.groundTilemap.GetCellCenterWorld(new Vector3Int(tile.x, tile.y, 0));
        var d = tl.GetCellDataAt(w);
        if (d == null) return false;
        if (d.isObstacleHard || d.isObstacleSoft) return false;
        if (d.isSpike || d.isSlippery) return true;
        bool neutral = tl.IsTileNeutralized(w);
        if (d.isDeadly && !neutral) return true;
        if (tl.IsWaterTile(tile) && !neutral) return true;
        if (BridgeFalling.GetCollapsedAt(tile) != null) return true;
        return false;
    }

    /// <summary>Czy jednostka może teraz wlecieć nad to pole (ma Jetpack i paliwo).</summary>
    public bool CanFlyInto(Vector2Int tile)
    {
        return HasJetpack && fuel >= 1f && IsFlyTile(TileLogicManager.Instance, tile);
    }

    /// <summary>
    /// Wołane przez TileLogicManager, gdy jednostka staje na polu. Zwraca true = jednostka jest w powietrzu,
    /// pole jej nie dotyczy (bez kolców, ślizgu, śmierci, przycisków).
    /// </summary>
    public bool HandleArrive(Vector2Int tile)
    {
        // ponowne sprawdzenie pola, na którym jednostka JUŻ stoi (np. zawalił się pod nią most)
        bool sameTileAgain = lastTile.HasValue && lastTile.Value == tile;
        lastTile = tile;

        if (sameTileAgain && !IsFlyingOver(tile))
        {
            if (TryHover(tile)) return true;   // Jetpack włącza się od razu i pobiera paliwo
            SetFlying(null);
            return false;
        }

        // już lecimy nad tym polem (np. ponowne sprawdzenie po strzałce) – nic nie pobieramy
        if (IsFlyingOver(tile)) return true;

        // paliwo pobierane PRZY WLOCIE nad pole (1 pole = 1 paliwo). Przy 0 można jeszcze wisieć / wylądować,
        // ale wlot nad kolejne niebezpieczne pole bez paliwa = pole działa normalnie (spadek, kolce...)
        if (HasJetpack && fuel >= 1f && IsFlyTile(TileLogicManager.Instance, tile))
        {
            fuel = Mathf.Max(0f, fuel - 1f);
            flyingPaid = true;
            SetFlying(tile);
            return true;
        }

        SetFlying(null);
        return false;   // brak paliwa / zwykłe pole → pole działa normalnie
    }

    private Vector2Int? lastTile;

    /// <summary>Pole pod stojącą / wiszącą jednostką zmieniło się w niebezpieczne – wisi w powietrzu, jeśli ma paliwo.</summary>
    public bool TryHover(Vector2Int tile)
    {
        if (HasJetpack && fuel >= 1f && IsFlyTile(TileLogicManager.Instance, tile))
        {
            // pole zniknęło spod nóg (np. zawalił się most) → Jetpack włącza się od razu i zużywa paliwo za to pole
            if (!IsFlyingOver(tile))
            {
                fuel = Mathf.Max(0f, fuel - 1f);
                flyingPaid = true;
            }
            SetFlying(tile);
            return true;
        }
        return false;
    }

    // --- Cofnij / Ponów ---
    public void OnUndoBeforeRestore() { }

    public void OnUndoRestored()
    {
        // cień / efekt lotu ma zgadzać się z odtworzonym stanem
        bool on = flyingOver.HasValue && HasJetpack;
        if (on && visual == null) CreateVisual();
        if (visual != null) visual.SetActive(on);
    }

    /// <summary>Zatrzymuje animacje płomieni i dymu (przy cofnięciu gry cząstki są usuwane).</summary>
    public static void StopParticles()
    {
        if (particleRunner != null) particleRunner.StopAllCoroutines();
    }

    private void SetFlying(Vector2Int? tile)
    {
        flyingOver = tile;
        bool on = tile.HasValue;
        if (on && visual == null) CreateVisual();
        if (visual != null) visual.SetActive(on);
    }

    private void Update()
    {
        // martwa jednostka nie leci – koniec płomieni i dymu
        if (health == null) health = GetComponent<Health>();
        if (health != null && health.CurrentHP <= 0)
        {
            if (flyingOver.HasValue) SetFlying(null);
            return;
        }

        // pole przestało być niebezpieczne (np. most) – lądujemy bez zużycia
        if (flyingOver.HasValue && gridMover != null && !gridMover.IsMoving() &&
            gridMover.GetCurrentTile() == flyingOver.Value &&
            !IsFlyTile(TileLogicManager.Instance, flyingOver.Value))
            SetFlying(null);

        if (!IsFlying || visual == null || prefabVisual) return;

        // prototyp: płomienie i dym spod zabawki
        flameTimer -= Time.deltaTime;
        if (flameTimer <= 0f)
        {
            flameTimer = 0.035f;
            SpawnFlame();
        }
        smokeTimer -= Time.deltaTime;
        if (smokeTimer <= 0f)
        {
            smokeTimer = 0.09f;
            SpawnSmoke();
        }
    }

    // ==================================================================
    //  Wygląd (prototyp; docelowo JetpackAbility.flyingVisualPrefab)
    // ==================================================================

    [UndoIgnore] private bool prefabVisual;
    private float smokeTimer;
    private static Sprite dot;

    private void CreateVisual()
    {
        TryGetAbility(out var a);
        if (a != null && a.flyingVisualPrefab != null)
        {
            visual = Instantiate(a.flyingVisualPrefab, transform);
            visual.transform.localPosition = Vector3.zero;
            prefabVisual = true;
            return;
        }

        // cień pod jednostką – widać, że jest w powietrzu
        visual = new GameObject("JetpackShadow");
        visual.transform.SetParent(transform, false);
        visual.transform.localPosition = new Vector3(0f, -0.42f, 0f);
        visual.transform.localScale = new Vector3(0.55f, 0.18f, 1f);
        var sr = visual.AddComponent<SpriteRenderer>();
        sr.sprite = GetDot();
        sr.color = new Color(0f, 0f, 0f, 0.35f);
        var body = GetComponent<SpriteRenderer>();
        sr.sortingLayerName = "Units";
        sr.sortingOrder = body != null ? body.sortingOrder - 1 : -1;
        prefabVisual = false;
    }

    private void SpawnFlame()
    {
        var f = new GameObject("JetpackFlame");
        GameHistory.RegisterFx(f);
        f.transform.position = transform.position + new Vector3(Random.Range(-0.12f, 0.12f), -0.3f, 0f);
        f.transform.localScale = Vector3.one * Random.Range(0.18f, 0.28f);
        var sr = f.AddComponent<SpriteRenderer>();
        sr.sprite = GetDot();
        float r = Random.value;
        sr.color = r < 0.35f ? new Color(1f, 0.95f, 0.5f) : r < 0.7f ? new Color(1f, 0.7f, 0.1f) : new Color(1f, 0.35f, 0.05f);
        sr.sortingLayerName = "Units";
        var body = GetComponent<SpriteRenderer>();
        sr.sortingOrder = body != null ? body.sortingOrder + 2 : 2;   // przed postacią – dobrze widoczne
        Runner.StartCoroutine(PuffRoutine(f, sr, 0.35f, new Vector3(Random.Range(-0.2f, 0.2f), -1.2f, 0f), 0.2f));
    }

    private void SpawnSmoke()
    {
        var s = new GameObject("JetpackSmoke");
        GameHistory.RegisterFx(s);
        s.transform.position = transform.position + new Vector3(Random.Range(-0.15f, 0.15f), -0.45f, 0f);
        s.transform.localScale = Vector3.one * Random.Range(0.2f, 0.3f);
        var sr = s.AddComponent<SpriteRenderer>();
        sr.sprite = GetDot();
        float g = Random.Range(0.55f, 0.8f);
        sr.color = new Color(g, g, g, 0.7f);
        sr.sortingLayerName = "Units";
        var body = GetComponent<SpriteRenderer>();
        sr.sortingOrder = body != null ? body.sortingOrder + 1 : 1;
        Runner.StartCoroutine(PuffRoutine(s, sr, 0.9f, new Vector3(Random.Range(-0.4f, 0.4f), -0.35f, 0f), 2.2f));
    }

    /// <summary>Cząstka: leci z prędkością vel, zmienia rozmiar (endScale = mnożnik) i zanika.</summary>
    private static System.Collections.IEnumerator PuffRoutine(GameObject f, SpriteRenderer sr, float life, Vector3 vel, float endScale)
    {
        float t = 0f;
        Vector3 s0 = f.transform.localScale;
        Color c0 = sr.color;
        while (t < life && f != null)
        {
            t += Time.deltaTime;
            float k = t / life;
            f.transform.position += vel * Time.deltaTime;
            f.transform.localScale = s0 * Mathf.Lerp(1f, endScale, k);
            var c = c0; c.a = c0.a * (1f - k); sr.color = c;
            yield return null;
        }
        if (f != null) Destroy(f);
    }

    private static Sprite GetDot()
    {
        if (dot != null) return dot;
        const int s = 16;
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

    // ==================================================================
    //  Pasek paliwa (prototyp, OnGUI) – pod jednostką, gdy zaznaczona albo bak niepełny
    // ==================================================================

    private static Texture2D white;

    private void OnGUI()
    {
        if (!HasJetpack || Camera.main == null) return;
        bool selected = selectable != null && selectable.IsSelected;
        if (!selected && IsFuelFull) return;

        // pod paskiem zdrowia (pasek zdrowia: 0,75 nad środkiem postaci, 0,8 x 0,1 pola)
        var cam = Camera.main;
        Vector3 center = transform.position + Vector3.up * 0.62f;
        Vector3 sp = cam.WorldToScreenPoint(center);
        if (sp.z < 0f || sp.x > Camera.main.pixelRect.xMax) return;   // poza widokiem mapy (pod panelem gry)
        Vector3 spRight = cam.WorldToScreenPoint(center + Vector3.right * 0.4f);
        Vector3 spUp = cam.WorldToScreenPoint(center + Vector3.up * 0.04f);
        float w = Mathf.Max(20f, (spRight.x - sp.x) * 2f);
        float h = Mathf.Max(4f, (spUp.y - sp.y) * 2f);
        if (white == null) { white = new Texture2D(1, 1); white.SetPixel(0, 0, Color.white); white.Apply(); }

        var r = new Rect(sp.x - w / 2f, Screen.height - sp.y - h / 2f, w, h);
        var old = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, 0.6f);
        GUI.DrawTexture(r, white);
        float k = MaxFuel > 0 ? fuel / MaxFuel : 0f;
        GUI.color = FuelColor();
        GUI.DrawTexture(new Rect(r.x + 1, r.y + 1, (w - 2) * k, h - 2), white);
        GUI.color = old;
    }

    /// <summary>4 kolory, zmiana co 5 jednostek paliwa: 16–20 niebieski, 11–15 zielony, 6–10 pomarańczowy, 0–5 czerwony.</summary>
    private Color FuelColor()
    {
        if (fuel > 15f) return new Color(0.3f, 0.75f, 1f);
        if (fuel > 10f) return new Color(0.35f, 0.9f, 0.35f);
        if (fuel > 5f) return new Color(1f, 0.65f, 0.15f);
        return new Color(1f, 0.25f, 0.2f);
    }

    private bool TryGetAbility(out JetpackAbility ability)
    {
        ability = null;
        if (inventory == null) inventory = GetComponent<UnitInventory>();
        return inventory != null && inventory.TryGetWeaponAbility(out ability);
    }
}
