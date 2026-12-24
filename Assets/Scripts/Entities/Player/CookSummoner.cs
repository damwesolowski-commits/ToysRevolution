using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// Zdolności Kucharza. Dodawany automatycznie do jednostki przez ClickToMove2D.
///
/// 1) ZBIERANIE RESZTEK: LPM na pole z resztkami. Kucharz podchodzi na sąsiednie pole, czeka na naładowany
///    pasek akcji, zbiera resztki (secondsPerCollect). W plecaku mieści się maks. remainsNeeded resztek;
///    zajmują osobne miejsce niż ekwipunek.
/// 2) TWORZENIE ŻOŁNIERZA: LPM na samego Kucharza, gdy ma komplet resztek, wolne pole obok. Żołnierz pojawia się przed Kucharzem, a jeśli to pole jest zajęte – na dowolnym wolnym
///    polu obok (góra, dół, lewo, prawo, bez skosów). Pole jest zablokowane na czas tworzenia.
///    Atak na Kucharza (każde obrażenia) albo nowy rozkaz gracza przerywa tworzenie, a resztki zostają.
///
/// Tylko jednostki gracza (GridMover.moverType == Player) mogą używać tych zdolności – towarzysze walczą Kucharzem
/// jak zwykłą bronią.
/// </summary>
public class CookSummoner : MonoBehaviour, IUndoAware
{
    [Header("Ustawienia")]
    [Tooltip("Maks. czas (sek.) na podejście do resztek")]
    [SerializeField] private float approachTimeout = 20f;

    [Tooltip("Jak długo (sek.) jednostka może stać bez ruchu w trakcie podchodzenia, zanim uznamy, że nie ma drogi")]
    [SerializeField] private float maxIdleWhileApproaching = 1.0f;

    [SerializeField] private bool showRemainsCounter = true;
    [SerializeField] private bool logDebug = false;

    private GridMover gridMover;
    private UnitInventory inventory;
    private PlayerMeleeAttack melee;
    private Health health;
    private SelectableHighlight selectable;
    private GridMoverAnimatorDriver animatorDriver;
    [UndoIgnore] private CookCollectVisual collectVisual;

    private Coroutine routine;
    private bool finishing;          // krótki moment, w którym nie wolno przerwać (powstaje żołnierz / znikają resztki)
    private bool creating;           // trwa tworzenie żołnierza (blokada pola + efekt)
    private Vector2Int? lockedTile;
    [UndoIgnore] private CookCreateVisual createVisual;
    private int remains;
    private UnitBackpackPopup backpack;

    // ----- publiczne (pod przyszły HUD) -----
    public int RemainsCount => remains;
    public int MaxRemains => TryGetAbility(out var a) ? a.remainsNeeded : 3;
    public bool IsBusy => routine != null;
    public bool IsCreating => creating;
    public event Action<int, int> OnRemainsChanged;   // (ile, maks.)

    /// <summary>Czy jednostka gracza ma teraz broń Kucharza (dla plecaka).</summary>
    public bool IsCookEquipped => IsPlayerCook(out _);

    /// <summary>Czy można teraz stworzyć żołnierza (komplet resztek, wolne pole obok, nie trwa tworzenie).</summary>
    public bool CanCreateSoldierNow => IsPlayerCook(out var a) && CanCreateNow(a);

    /// <summary>Przycisk „Stwórz żołnierza” w plecaku. True = tworzenie ruszyło.</summary>
    public bool TryStartCreateSoldier()
    {
        if (!IsPlayerCook(out var ability) || gridMover == null || !CanCreateNow(ability)) return false;

        GameHistory.BeforeOrder(this);   // rozkaz gracza: zapis stanu gry dla „Cofnij”
        Cancel();
        if (melee != null) melee.StopCombat();
        UnitVoice.WorkOrdered(this, VoiceSituation.CreateSoldier);
        routine = StartCoroutine(Tracked(2, default));
        return true;
    }

    // --- Cofnij / Ponów: pamiętamy, co Kucharz robi; po cofnięciu akcja zaczyna się od nowa ---
    private int undoAction;          // 0 = nic, 1 = zbieranie resztek, 2 = tworzenie żołnierza
    private Vector2Int undoTile;     // pole z resztkami (przy zbieraniu)

    private IEnumerator Tracked(int action, Vector2Int tile)
    {
        undoAction = action;
        undoTile = tile;
        if (action == 1) yield return CollectRoutine(tile);
        else yield return CreateRoutine();
        undoAction = 0;
    }

    public void OnUndoBeforeRestore()
    {
        CleanupCollect();
        CleanupCreation();
    }

    public void OnUndoRestored()
    {
        routine = null;
        finishing = false;

        CleanupCreation();

        OnRemainsChanged?.Invoke(remains, MaxRemains);

        int action = undoAction;
        if (action == 0 || !isActiveAndEnabled || IsDead())
        {
            undoAction = 0;
            return;
        }
        routine = StartCoroutine(Tracked(action, undoTile));
    }

    private void Awake()
    {
        gridMover = GetComponent<GridMover>();
        inventory = GetComponent<UnitInventory>();
        melee = GetComponent<PlayerMeleeAttack>();
        health = GetComponent<Health>();
        selectable = GetComponent<SelectableHighlight>();
        animatorDriver = GetComponent<GridMoverAnimatorDriver>();

        if (health != null)
        {
            health.OnDamaged += HandleDamaged;
            health.OnDied += HandleDied;
        }
    }

    private void OnDisable()
    {
        if (undoAction != 0)
        {
            StopAllCoroutines();
            routine = null;
            undoAction = 0;
        }
        CleanupCollect();
        CleanupCreation();
    }

    private void OnDestroy()
    {
        CleanupCollect();
        if (health != null)
        {
            health.OnDamaged -= HandleDamaged;
            health.OnDied -= HandleDied;
        }
        CleanupCreation();
    }

    // ==================================================================
    //  API dla ClickToMove2D / AbilityCursor
    // ==================================================================

    /// <summary>Czy po kliknięciu w to miejsce Kucharz coś zrobi (zebranie resztek). Tworzenie żołnierza jest w plecaku.</summary>
    public bool CanUseAt(Vector3 worldPos)
    {
        if (!IsPlayerCook(out var ability)) return false;

        var tl = TileLogicManager.Instance;
        if (tl == null || tl.groundTilemap == null || gridMover == null) return false;

        Vector2Int tile = (Vector2Int)tl.groundTilemap.WorldToCell(worldPos);

        return CanCollectAt(tile, ability);
    }

    /// <summary>LPM: zbiera resztki z klikniętego pola. True = akcja ruszyła. (Żołnierza tworzy przycisk w plecaku.)</summary>
    public bool TryUse(Vector3 worldClick)
    {
        if (!IsPlayerCook(out var ability)) return false;

        var tl = TileLogicManager.Instance;
        if (tl == null || tl.groundTilemap == null || gridMover == null) return false;

        Vector2Int tile = (Vector2Int)tl.groundTilemap.WorldToCell(worldClick);

        if (CanCollectAt(tile, ability))
        {
            GameHistory.BeforeOrder(this);   // rozkaz gracza: zapis stanu gry dla „Cofnij”
            Cancel();
            if (melee != null) melee.StopCombat();
            routine = StartCoroutine(Tracked(1, tile));
            return true;
        }

        return false;
    }

    /// <summary>Przerywa zbieranie / tworzenie (nowy rozkaz gracza, obrażenia). Resztki w plecaku zostają.</summary>
    public void Cancel()
    {
        if (finishing) return;
        undoAction = 0;
        CleanupCollect();

        if (routine != null)
        {
            StopAllCoroutines();
            routine = null;
            if (logDebug) Debug.Log("[CookSummoner] Przerwano akcję.");
        }

        CleanupCreation();
    }

    // ==================================================================
    //  Zdarzenia zdrowia
    // ==================================================================

    private void HandleDamaged()
    {
        // GDD: atak na Kucharza w trakcie tworzenia przerywa akcję (resztki nie przepadają)
        Cancel();
    }

    private void HandleDied()
    {
        // GDD: po śmierci Kucharza zostają zawsze jedne resztki (dba o to UnitDeathHandler),
        // a te z plecaka przepadają.
        Cancel();
        SetRemains(0);
    }

    // ==================================================================
    //  Zbieranie
    // ==================================================================

    private IEnumerator CollectRoutine(Vector2Int target)
    {
        // 1) PODEJŚCIE
        if (!IsInRange(target))
        {
            var tl = TileLogicManager.Instance;
            if (!WalkNextTo(tl, target))
            {
                routine = null;
                yield break;
            }

            float elapsed = 0f;
            float idle = 0f;

            while (!IsInRange(target))
            {
                elapsed += Time.deltaTime;
                idle = gridMover.IsMoving() ? 0f : idle + Time.deltaTime;

                if (elapsed > approachTimeout || idle > maxIdleWhileApproaching || IsDead() || !CollectStillValid(target))
                {
                    routine = null;
                    yield break;
                }
                yield return null;
            }

        }

        yield return StopAndSettle();
        FaceTile(target);

        // 2) PASEK AKCJI musi być naładowany
        while (melee != null && !melee.IsActionReady())
        {
            if (IsDead() || !CollectStillValid(target)) { routine = null; yield break; }
            yield return null;
        }

        // 3) ZBIERANIE
        var pile = RemainsPickup.GetAt(target);
        if (pile == null || !TryGetAbility(out var ability)) { routine = null; yield break; }

        Vector2Int facing = target - gridMover.GetCurrentTile();
        if (animatorDriver != null)
            facing = animatorDriver.PrepareCookCollect(facing);

        const float turnSeconds = .2f;
        float collectElapsed = -turnSeconds;
        float duration = Mathf.Max(CookCollectVisual.Duration, ability.secondsPerCollect);
        Vector3 anchor = transform.position;
        var body = animatorDriver != null ? animatorDriver.CookCollectRenderer : null;
        collectVisual = new CookCollectVisual(pile, body, body != null ? body.transform.position : anchor, facing);
        try
        {
            while (collectElapsed < duration)
            {
                if (IsDead() || gridMover.IsMoving() || gridMover.IsInForcedMotion ||
                    (transform.position - anchor).sqrMagnitude > .0001f ||
                    !CollectStillValid(target) || RemainsPickup.GetAt(target) != pile)
                    yield break;

                if (collectElapsed >= 0f)
                {
                    int frame = Mathf.Min(CookCollectVisual.FrameCount - 1,
                        Mathf.FloorToInt(collectElapsed / duration * CookCollectVisual.FrameCount));
                    animatorDriver?.ShowCookCollectFrame(facing, frame);
                    collectVisual.Show(frame);
                }
                if (!GameHistory.IsPaused)
                    collectElapsed = collectElapsed < 0f ? Mathf.Min(0f, collectElapsed + Time.deltaTime) : collectElapsed + Time.deltaTime;
                yield return null;
            }

            if (IsDead() || !CollectStillValid(target) || RemainsPickup.GetAt(target) != pile)
                yield break;

            finishing = true;
            animatorDriver?.ShowCookCollectFrame(facing, CookCollectVisual.FrameCount - 1);
            GameHistory.Retire(pile.gameObject);
            SetRemains(remains + 1);
            if (logDebug) Debug.Log($"[CookSummoner] Zebrano resztki z pola {target} ({remains}/{MaxRemains}).");
            if (ability.collectStartsCooldown && melee != null) melee.StartActionCooldown();
            yield return null;
        }
        finally
        {
            CleanupCollect();
            finishing = false;
            routine = null;
        }
    }

    private void CleanupCollect()
    {
        collectVisual?.Dispose();
        collectVisual = null;
        animatorDriver?.EndCookCollect();
    }

    private bool CollectStillValid(Vector2Int tile)
    {
        return IsPlayerCook(out var ability) && CanCollectAt(tile, ability);
    }

    private bool CanCollectAt(Vector2Int tile, CookAbility ability)
    {
        if (remains >= ability.remainsNeeded) return false;
        return RemainsPickup.GetAt(tile) != null;
    }

    // ==================================================================
    //  Tworzenie żołnierza
    // ==================================================================

    private IEnumerator CreateRoutine()
    {
        var tl = TileLogicManager.Instance;

        // 1) STOP: Kucharz się zatrzymuje (dokańcza ewentualny krok)
        yield return StopAndSettle();

        // 2) PASEK AKCJI musi być naładowany
        while (melee != null && !melee.IsActionReady())
        {
            if (IsDead() || !IsPlayerCook(out var a0) || !CanCreateNow(a0, ignoreBusy: true))
            {
                routine = null;
                yield break;
            }
            yield return null;
        }

        CookAbility ability;
        Vector2Int tile, dir;
        if (IsDead() || !IsPlayerCook(out ability) || !CanCreateNow(ability, ignoreBusy: true) ||
            !TryFindSpawnTile(tl, out tile, out dir))
        {
            routine = null;
            yield break;
        }

        if (!gridMover.TryLockTile(tile))
        {
            routine = null;
            yield break;
        }

        lockedTile = tile;
        creating = true;
        var body = animatorDriver != null ? animatorDriver.CookCollectRenderer : null;
        Vector3 origin = transform.position;
        Vector3 target = tl.groundTilemap.GetCellCenterWorld(new Vector3Int(tile.x, tile.y, 0));
        animatorDriver?.PrepareCookCreate(dir);
        createVisual = new CookCreateVisual(body, body != null ? body.transform.position : origin, target, dir);
        float elapsed = -.2f;
        float duration = Mathf.Max(CookCreateVisual.Duration, ability.secondsPerCreate);
        try
        {
            if (!createVisual.IsReady) yield break;
            while (elapsed < duration)
            {
                if (IsDead() || !IsPlayerCook(out ability) || !IsFreeForSpawn(tl, tile) ||
                    gridMover.IsMoving() || gridMover.IsInForcedMotion ||
                    (transform.position - origin).sqrMagnitude > .0001f)
                    yield break;

                if (elapsed >= 0f)
                {
                    int frame = Mathf.Min(CookCreateVisual.FrameCount - 1,
                        Mathf.FloorToInt(elapsed / duration * CookCreateVisual.FrameCount));
                    animatorDriver?.ShowCookCreateFrame(dir, frame);
                    createVisual.Show(frame);
                }

                if (!GameHistory.IsPaused)
                    elapsed = elapsed < 0f ? Mathf.Min(0f, elapsed + Time.deltaTime) : elapsed + Time.deltaTime;
                yield return null;
            }

            if (IsDead() || !IsPlayerCook(out ability)) yield break;
            finishing = true;
            if (!TrySpawnSoldier(tl, tile, dir, ability)) yield break;
            // The last preview Idle and the real soldier use the same sprite,
            // pivot and tile center. Dispose the preview in this same frame.
            SetRemains(Mathf.Max(0, remains - ability.remainsNeeded));
            if (melee != null) melee.StartActionCooldown();
            if (logDebug) Debug.Log($"[CookSummoner] Utworzono żołnierza na polu {tile}.");
        }
        finally
        {
            CleanupCreation();
            finishing = false;
            routine = null;
        }
    }

    /// <summary>Warunki z GDD: narzędzie, komplet resztek, wolne pole obok.</summary>
    private bool CanCreateNow(CookAbility ability, bool ignoreBusy = false)
    {
        if (ability.soldierPrefab == null) return false;
        if (remains < ability.remainsNeeded) return false;
        if (IsDead()) return false;
        if (!ignoreBusy && creating) return false;

        var tl = TileLogicManager.Instance;
        if (tl == null) return false;

        return TryFindSpawnTile(tl, out _, out _);
    }

    /// <summary>Najpierw pole przed Kucharzem, potem bezpieczne sąsiednie pola.</summary>
    private bool TryFindSpawnTile(TileLogicManager tl, out Vector2Int tile, out Vector2Int dir)
    {
        Vector2Int me = gridMover.GetCurrentTile();
        Vector2Int front = FrontDirection();
        if (front.x != 0 && front.y != 0)
        {
            if (IsFreeForSpawn(tl, me + front) &&
                IsFreeForSpawn(tl, me + new Vector2Int(front.x, 0)) &&
                IsFreeForSpawn(tl, me + new Vector2Int(0, front.y)))
            {
                tile = me + front;
                dir = front;
                return true;
            }
            front = new Vector2Int(front.x, 0);
        }

        var order = new List<Vector2Int> { front };
        // potem boki, na końcu tył
        var left = new Vector2Int(-front.y, front.x);
        var right = new Vector2Int(front.y, -front.x);
        order.Add(left);
        order.Add(right);
        order.Add(-front);

        foreach (var d in order)
        {
            var c = me + d;
            if (IsFreeForSpawn(tl, c))
            {
                tile = c;
                dir = d;
                return true;
            }
        }

        tile = default;
        dir = default;
        return false;
    }

    /// <summary>Kierunek przed Kucharzem: ostatni kierunek ruchu, domyślnie w dół.</summary>
    private Vector2Int FrontDirection()
    {
        Vector2Int d = gridMover.GetLastDirection();
        if (d == Vector2Int.zero) return Vector2Int.down;

        return new Vector2Int(Math.Sign(d.x), Math.Sign(d.y));
    }

    /// <summary>Wolne pole: chodzalne, bez przeszkód, kolców, strzałek, teleportów, otwartych dziur, jednostek i przedmiotów.</summary>
    private bool IsFreeForSpawn(TileLogicManager tl, Vector2Int tile)
    {
        if (tl.groundTilemap == null) return false;

        var cell = new Vector3Int(tile.x, tile.y, 0);
        if (!tl.groundTilemap.HasTile(cell)) return false;

        var data = tl.gridData != null ? tl.gridData.GetCell(tile) : null;
        if (data == null || !data.walkable) return false;
        if (data.isDeadly || data.isSpike || data.isArrow || data.hasTeleport) return false;

        // przeszkody sprawdzamy na żywo na kafelkach (mur mógł być właśnie zbudowany albo rozbity)
        Tilemap[] maps =
        {
            tl.obstaclesHardTilemap, tl.obstaclesHardDebugTilemap,
            tl.obstaclesSoftTilemap, tl.obstaclesSoftDebugTilemap
        };
        foreach (var m in maps)
        {
            if (m != null && m.GetTile(cell) != null) return false;
        }

        if (tl.arrowsTilemap != null && tl.arrowsTilemap.GetTile(cell) != null) return false;
        if (tl.spikesTilemap != null && tl.spikesTilemap.GetTile(cell) != null) return false;

        var hole = Hole.GetAt(tile);
        if (hole != null && hole.IsOpen) return false;
        if (BridgeFalling.GetCollapsedAt(tile) != null) return false;

        if (GridMover.IsTileOccupiedOrReservedByOther(tile, gridMover)) return false;

        if (GridPickupManager.Instance != null && GridPickupManager.Instance.HasPickupAt(tile)) return false;

        return true;
    }

    private bool TrySpawnSoldier(TileLogicManager tl, Vector2Int tile, Vector2Int facing, CookAbility ability)
    {
        if (ability.soldierPrefab == null) return false;

        // pole było zablokowane przez nas; sprawdzamy, czy nic się na nim nie zmieniło (np. ktoś zbudował mur)
        gridMover.UnlockTile(tile);
        lockedTile = null;
        if (!IsFreeForSpawn(tl, tile)) return false;

        Vector3 pos = tl.groundTilemap.GetCellCenterWorld(new Vector3Int(tile.x, tile.y, 0));
        var go = Instantiate(ability.soldierPrefab, pos, Quaternion.identity);

        // nowy żołnierz: bez broni i bez przedmiotu, pełne HP (Health ustawia się samo w Awake)
        var inv = go.GetComponent<UnitInventory>();
        if (inv != null)
        {
            inv.ClearWeapon();
            inv.ClearItem();
        }

        var driver = go.GetComponent<GridMoverAnimatorDriver>();
        driver?.FaceDirection(facing);
        var body = go.GetComponent<SpriteRenderer>();
        if (body != null)
        {
            var idle = UnitMotion55.Frame(null, null, facing, false, 0f, out _);
            if (idle != null) body.sprite = idle;
        }
        return true;
    }

    // ==================================================================
    //  Pomocnicze
    // ==================================================================

    private bool TryGetAbility(out CookAbility ability)
    {
        ability = null;
        return inventory != null && inventory.TryGetWeaponAbility(out ability);
    }

    /// <summary>Tylko jednostka gracza z bronią Kucharza. Towarzysze nigdy nie tworzą postaci.</summary>
    private bool IsPlayerCook(out CookAbility ability)
    {
        ability = null;
        if (gridMover == null || inventory == null) return false;
        if (gridMover.moverType != GridMover.GridMoverType.Player) return false;
        if (!inventory.CanPickupItems) return false;
        return inventory.TryGetWeaponAbility(out ability);
    }

    private bool IsDead() => health != null && health.CurrentHP <= 0;

    /// <summary>W zasięgu = to samo albo sąsiednie pole (także po przekątnej).</summary>
    private bool IsInRange(Vector2Int target)
    {
        Vector2Int me = gridMover.GetCurrentTile();
        return Mathf.Abs(me.x - target.x) <= 1 && Mathf.Abs(me.y - target.y) <= 1;
    }

    /// <summary>Zatrzymuje ruch i czeka (maks. 2 s) na dokończenie rozpoczętego kroku.</summary>
    private IEnumerator StopAndSettle()
    {
        gridMover.StopMoving();
        gridMover.ClearQueuedCommands();

        float wait = 0f;
        while (gridMover.IsMoving() && wait < 2f)
        {
            wait += Time.deltaTime;
            yield return null;
        }
    }

    private void SetRemains(int value)
    {
        value = Mathf.Clamp(value, 0, MaxRemains);
        if (value == remains) return;

        remains = value;
        OnRemainsChanged?.Invoke(remains, MaxRemains);
    }

    private void CleanupCreation()
    {
        if (lockedTile.HasValue && gridMover != null)
            gridMover.UnlockTile(lockedTile.Value);
        lockedTile = null;

        createVisual?.Dispose();
        createVisual = null;
        animatorDriver?.EndCookCreate();
        creating = false;
    }

    private void FaceTile(Vector2Int tile)
    {
        Vector2Int me = gridMover.GetCurrentTile();
        var d = new Vector2Int(Math.Sign(tile.x - me.x), Math.Sign(tile.y - me.y));
        if (d != Vector2Int.zero) FaceDirection(d);
    }

    private void FaceDirection(Vector2Int dir)
    {
        if (animatorDriver != null) animatorDriver.FaceDirection(dir);
    }

    /// <summary>Wybiera wolne pole obok resztek (najbliższe Kucharzowi) i wysyła tam jednostkę.</summary>
    private bool WalkNextTo(TileLogicManager tl, Vector2Int target)
    {
        if (tl == null || tl.groundTilemap == null) return false;

        Vector2Int me = gridMover.GetCurrentTile();
        var candidates = new List<Vector2Int>();

        for (int dx = -1; dx <= 1; dx++)
        {
            for (int dy = -1; dy <= 1; dy++)
            {
                if (dx == 0 && dy == 0) continue;
                var c = new Vector2Int(target.x + dx, target.y + dy);

                var data = tl.gridData != null ? tl.gridData.GetCell(c) : null;
                if (data == null || !data.walkable || data.isDeadly) continue;
                if (GridMover.IsTileOccupiedOrReservedByOther(c, gridMover)) continue;

                candidates.Add(c);
            }
        }

        if (candidates.Count == 0) return false;

        candidates.Sort((a, b) =>
        {
            float da = Vector2.Distance(a, me) + (a.x != target.x && a.y != target.y ? 0.1f : 0f);
            float db = Vector2.Distance(b, me) + (b.x != target.x && b.y != target.y ? 0.1f : 0f);
            return da.CompareTo(db);
        });

        Vector3 world = tl.groundTilemap.GetCellCenterWorld(new Vector3Int(candidates[0].x, candidates[0].y, 0));
        gridMover.RequestPathTo(world);
        return true;
    }

    // ==================================================================
    //  Licznik resztek (tymczasowy, dopóki nie ma HUD): nad jednostką
    // ==================================================================

    private GUIStyle counterStyle;

    private void OnGUI()
    {
        if (!showRemainsCounter || Camera.main == null) return;
        if (!IsPlayerCook(out var ability)) return;

        bool selected = selectable != null && selectable.IsSelected;
        if (remains == 0 && !selected) return;

        // gdy plecak jest otwarty, licznik jest w przycisku „Stwórz żołnierza”
        if (backpack == null) backpack = GetComponent<UnitBackpackPopup>();
        if (backpack != null && backpack.IsOpen) return;

        Vector3 sp = Camera.main.WorldToScreenPoint(transform.position + Vector3.up * 1.35f);
        if (sp.z < 0f || sp.x > Camera.main.pixelRect.xMax) return;   // poza widokiem mapy (pod panelem gry)

        if (counterStyle == null)
        {
            counterStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };
        }

        string text = $"Resztki: {remains}/{ability.remainsNeeded}";
        var rect = new Rect(sp.x - 70f, Screen.height - sp.y - 12f, 140f, 24f);

        var old = GUI.color;
        GUI.color = Color.black;
        GUI.Label(new Rect(rect.x + 1f, rect.y + 1f, rect.width, rect.height), text, counterStyle);
        GUI.color = remains >= ability.remainsNeeded ? new Color(1f, 0.9f, 0.3f) : Color.white;
        GUI.Label(rect, text, counterStyle);
        GUI.color = old;
    }
}
