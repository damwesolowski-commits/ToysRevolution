using System.Collections;
using System.Collections.Generic;
using Pathfinding;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// Rozbijanie przeszkód kilofem. Dodawany automatycznie do jednostki przez ClickToMove2D.
/// LPM na rozbijalną przeszkodę: żołnierz podchodzi do niej i rozbija ją w jednej akcji
/// (bez paska cooldownu); liczba machnięć i czasy pochodzą z BreakableTilesConfig.
/// </summary>
public class PickaxeBreaker : MonoBehaviour, IUndoAware
{
    [Header("Ustawienia")]
    [Tooltip("Maks. czas (sek.) na podejście do przeszkody")]
    [SerializeField] private float approachTimeout = 20f;

    [Tooltip("Jak długo (sek.) jednostka może stać bez ruchu w trakcie podchodzenia, zanim uznamy, że nie ma drogi")]
    [SerializeField] private float maxIdleWhileApproaching = 1.0f;

    [SerializeField] private bool logDebug = false;

    private GridMover gridMover;
    private UnitInventory inventory;
    private PlayerMeleeAttack melee;
    private Health health;
    private Coroutine routine;
    private bool finishing;   // true w trakcie "domykania" rozbicia – wtedy nie wolno przerwać

    public bool IsBreaking => routine != null;

    private void Awake()
    {
        gridMover = GetComponent<GridMover>();
        inventory = GetComponent<UnitInventory>();
        melee = GetComponent<PlayerMeleeAttack>();
        health = GetComponent<Health>();
    }

    /// <summary>
    /// Wywoływane po kliknięciu LPM. Zwraca true, jeśli kliknięto rozbijalną przeszkodę
    /// i jednostka ma kilof (wtedy rozpoczyna się rozbijanie).
    /// </summary>
    public bool TryStartBreaking(Vector3 worldClick)
    {
        var tl = TileLogicManager.Instance;
        if (tl == null || tl.groundTilemap == null || inventory == null || gridMover == null)
            return false;

        if (!inventory.TryGetWeaponAbility(out PickaxeAbility ability) || ability.breakableTiles == null)
            return false;

        Vector3Int cell = tl.groundTilemap.WorldToCell(worldClick);

        if (!FindBreakable(tl, cell, ability.breakableTiles, out _, out _, out _))
            return false;

        GameHistory.BeforeOrder(this);   // rozkaz gracza: zapis stanu gry dla „Cofnij”
        Cancel();

        // rozbijanie przerywa walkę
        if (melee != null) melee.StopCombat();

        UnitVoice.WorkOrdered(this, VoiceSituation.Break);
        routine = StartCoroutine(Tracked(cell));
        return true;
    }

    // --- Cofnij / Ponów: pamiętamy, które pole rozbijamy; po cofnięciu akcja zaczyna się od nowa ---
    private bool undoActive;
    private Vector3Int undoCell;

    private IEnumerator Tracked(Vector3Int cell)
    {
        undoActive = true;
        undoCell = cell;
        yield return BreakRoutine(cell);
        undoActive = false;
        ClearVisuals();
    }

    public void OnUndoBeforeRestore()
    {
        GetComponent<GridMoverAnimatorDriver>()?.CancelPickaxeSwing();
        ClearVisuals();
    }

    // --- efekty: drżenie przeszkody i kropki postępu (nie są stanem gry) ---
    private const float ShakeTime = 0.2f;
    [UndoIgnore] private Tilemap shakeMap;
    [UndoIgnore] private Vector3Int shakeCell;
    [UndoIgnore] private Matrix4x4 shakeOrigMatrix;
    [UndoIgnore] private TileFlags shakeOrigFlags;
    [UndoIgnore] private float shakeUntil = -1f;
    [UndoIgnore] private PickaxeFx.Progress progress;

    private void StartShake(Tilemap map, Vector3Int cell)
    {
        ResetShake();
        if (map == null || !map.HasTile(cell)) return;
        shakeMap = map;
        shakeCell = cell;
        shakeOrigFlags = map.GetTileFlags(cell);
        shakeOrigMatrix = map.GetTransformMatrix(cell);
        map.SetTileFlags(cell, shakeOrigFlags & ~TileFlags.LockTransform);
        shakeUntil = Time.time + ShakeTime;
    }

    private void UpdateShake()
    {
        if (shakeMap == null) return;
        float left = shakeUntil - Time.time;
        if (left <= 0f || !shakeMap.HasTile(shakeCell)) { ResetShake(); return; }
        float k = left / ShakeTime;
        var off = new Vector3(Mathf.Sin(Time.time * 95f) * 0.06f * k, Mathf.Cos(Time.time * 70f) * 0.025f * k, 0f);
        shakeMap.SetTransformMatrix(shakeCell, shakeOrigMatrix * Matrix4x4.Translate(off));
    }

    private void ResetShake()
    {
        if (shakeMap != null && shakeMap.HasTile(shakeCell))
        {
            shakeMap.SetTransformMatrix(shakeCell, shakeOrigMatrix);
            shakeMap.SetTileFlags(shakeCell, shakeOrigFlags);
        }
        shakeMap = null;
        shakeUntil = -1f;
    }

    [UndoIgnore] private DamageTransitionTile damageTransition;
    [UndoIgnore] private Tilemap damageMap;
    [UndoIgnore] private Vector3Int damageCell;
    [UndoIgnore] private float damageStartedAt;

    private void StopDamageTransition()
    {
        if (damageTransition != null)
            damageTransition.StopAt(damageMap, damageCell, damageStartedAt);
        damageTransition = null;
        damageMap = null;
    }

    private void OnDisable() => ClearVisuals();

    private void ClearVisuals()
    {
        StopDamageTransition();
        ResetShake();
        if (progress != null) progress.Destroy();
        progress = null;
    }

    private void FaceTarget(Vector2Int target)
    {
        var drv = GetComponent<GridMoverAnimatorDriver>();
        if (drv == null || gridMover == null) return;
        Vector2Int me = gridMover.GetCurrentTile();
        drv.FaceDirection(new Vector2Int(System.Math.Sign(target.x - me.x), System.Math.Sign(target.y - me.y)));
    }

    public void OnUndoRestored()
    {
        routine = null;
        bool wasFinishing = finishing;
        finishing = false;
        if (!undoActive || !isActiveAndEnabled) return;

        var tl = TileLogicManager.Instance;
        if (wasFinishing && tl != null)
        {
            // zapis trafił w chwilę, gdy kafelek był już usunięty, a mapa jeszcze nieodświeżona → domykamy
            undoActive = false;
            GraphCellUpdater.OnCellChanged(tl, undoCell);
            if (melee != null) melee.StartActionCooldown();
            return;
        }

        routine = StartCoroutine(Tracked(undoCell));
    }

    /// <summary>Czy na polu stoi przeszkoda, którą da się rozbić – bez względu na to, czy ktoś ma teraz kilof.</summary>
    public static bool IsBreakableAt(Vector3Int cell, BreakableTilesConfig tiles)
    {
        var tl = TileLogicManager.Instance;
        return tl != null && tiles != null && FindBreakable(tl, cell, tiles, out _, out _, out _);
    }

    /// <summary>Czy na polu stoi mur (kafelek twardej przeszkody z „Wall” w nazwie). Rozbijalne sprawdzaj wcześniej (IsBreakableAt).</summary>
    public static bool IsSolidWallAt(Vector3Int cell)
    {
        var map = TileLogicManager.Instance != null ? TileLogicManager.Instance.obstaclesHardTilemap : null;
        var tile = map != null ? map.GetTile(cell) : null;
        return tile != null && tile.name.IndexOf("Wall", System.StringComparison.OrdinalIgnoreCase) >= 0;
    }

    /// <summary>Czy ta jednostka może teraz rozbić przeszkodę na polu we wskazanym miejscu (używane też do zmiany kursora).</summary>
    public bool CanUseAt(Vector3 worldPos)
    {
        var tl = TileLogicManager.Instance;
        if (tl == null || tl.groundTilemap == null || inventory == null || gridMover == null)
            return false;

        if (!inventory.TryGetWeaponAbility(out PickaxeAbility ability) || ability.breakableTiles == null)
            return false;

        return FindBreakable(tl, tl.groundTilemap.WorldToCell(worldPos), ability.breakableTiles, out _, out _, out _);
    }

    /// <summary>Przerywa rozbijanie (np. przy nowym rozkazie ruchu lub ataku).</summary>
    public void Cancel()
    {
        if (finishing) return;
        GetComponent<GridMoverAnimatorDriver>()?.CancelPickaxeSwing();
        undoActive = false;

        if (routine != null)
        {
            StopAllCoroutines();
            routine = null;
            if (logDebug) Debug.Log("[PickaxeBreaker] Przerwano rozbijanie.");
        }
        ClearVisuals();
    }

    // ------------------------------------------------------------------

    private IEnumerator BreakRoutine(Vector3Int cell)
    {
        var tl = TileLogicManager.Instance;
        Vector2Int target = (Vector2Int)cell;

        // 1) PODEJŚCIE do przeszkody
        if (!IsInRange(target))
        {
            if (!WalkNextTo(tl, target))
            {
                if (logDebug) Debug.Log("[PickaxeBreaker] Brak wolnego pola obok przeszkody.");
                routine = null;
                yield break;
            }

            float elapsed = 0f;
            float idle = 0f;

            while (!IsInRange(target))
            {
                elapsed += Time.deltaTime;
                idle = gridMover.IsMoving() ? 0f : idle + Time.deltaTime;

                if (elapsed > approachTimeout || idle > maxIdleWhileApproaching || IsUnitDead())
                {
                    if (logDebug) Debug.Log("[PickaxeBreaker] Nie udało się podejść do przeszkody.");
                    routine = null;
                    yield break;
                }
                yield return null;
            }

            // jesteśmy w zasięgu → zatrzymaj ruch i poczekaj na dokończenie kroku
            gridMover.StopMoving();
            gridMover.ClearQueuedCommands();

            float wait = 0f;
            while (gridMover.IsMoving() && wait < 2f)
            {
                wait += Time.deltaTime;
                yield return null;
            }
        }

        // 1b) PASEK AKCJI musi być naładowany (po poprzednim zniszczeniu przeszkody ładuje się od zera)
        while (melee != null && !melee.IsActionReady())
        {
            if (IsUnitDead() || !IsInRange(target) || !inventory.HasWeaponAbility<PickaxeAbility>())
            {
                routine = null;
                yield break;
            }
            yield return null;
        }

        // 2) ROZBIJANIE
        if (!inventory.TryGetWeaponAbility(out PickaxeAbility ability) || ability.breakableTiles == null)
        {
            routine = null;
            yield break;
        }

        if (!FindBreakable(tl, cell, ability.breakableTiles, out Tilemap map, out var entry, out int swingsDone))
        {
            routine = null;
            yield break;
        }

        int totalSwings = Mathf.Max(1, entry.swings);
        float perSwing = Mathf.Max(0.1f, ability.secondsPerSwing);
        float windup = Mathf.Min(0.56f, perSwing * 0.7f);
        float recovery = Mathf.Min(0.20f, perSwing - windup);
        var animatorDriver = GetComponent<GridMoverAnimatorDriver>();
        Vector3 center = tl.groundTilemap.GetCellCenterWorld(new Vector3Int(cell.x, cell.y, 0));
        Sprite icon = inventory.EquippedWeapon != null ? inventory.EquippedWeapon.icon : null;
        float fxLife = entry.fxLifetime > 0f ? entry.fxLifetime : 1f;

        // kropki: ile uderzeń potrzeba i ile już zrobiono (np. beton po wcześniejszych uderzeniach)
        ClearVisuals();
        progress = new PickaxeFx.Progress(center, totalSwings, swingsDone);
        FaceTarget(target);

        for (int swing = swingsDone + 1; swing <= totalSwings; swing++)
        {
            float t = 0f;
            bool chopped = false;
            while (t < perSwing)
            {
                if (!StillValid(target, map, cell))
                {
                    animatorDriver?.CancelPickaxeSwing();
                    routine = null;
                    yield break;
                }
                if (!chopped && t >= perSwing - windup)
                {
                    chopped = true;
                    FaceTarget(target);
                    if (animatorDriver == null || !animatorDriver.BeginPickaxeSwing(perSwing - t))
                        PickaxeFx.Chop(gameObject, center, icon, perSwing - t, ability.swingPrefab, ability.swingLifetime);
                }
                t += Time.deltaTime;
                if (damageTransition != null && Time.time - damageStartedAt >= damageTransition.Duration)
                    StopDamageTransition();
                UpdateShake();
                yield return null;
            }

            if (!StillValid(target, map, cell))
            {
                animatorDriver?.CancelPickaxeSwing();
                routine = null;
                yield break;
            }

            animatorDriver?.ShowPickaxeImpact(recovery);
            bool last = swing == totalSwings;
            PickaxeFx.Strike(center, transform.position, entry.debrisColor, last,
                last ? entry.breakFxPrefab : entry.hitFxPrefab, fxLife);
            if (progress != null) progress.Set(swing);

            StopDamageTransition();
            // Zmień stan kafelka od razu, a przejście odtwórz tylko jako efekt wizualny.
            if (!last &&
                entry.damagedStages != null &&
                swing - 1 < entry.damagedStages.Length &&
                entry.damagedStages[swing - 1] != null)
            {
                ResetShake();
                var damagedTile = entry.damagedStages[swing - 1];
                if (damagedTile is DamageTransitionTile transition && transition.Duration > 0f)
                {
                    damageTransition = transition;
                    damageMap = map;
                    damageCell = cell;
                    damageStartedAt = Time.time;
                    transition.SetAfterHit(map, cell, damageStartedAt);
                }
                else
                {
                    map.SetTile(cell, damagedTile);
                }
            }
            if (!last && damageTransition == null) StartShake(map, cell);
        }

        // 3) ROZBITE: usuń kafelek, odśwież logikę mapy i graf A*
        finishing = true;
        ClearVisuals();
        map.SetTile(cell, null);

        // Poczekaj, aż Unity przebuduje collidery kafelków. Bez tego fizyka jeszcze "widzi" starą
        // przeszkodę i graf A* dostałby błędną karę za ruch na tym polu.
        yield return null;
        yield return new WaitForFixedUpdate();

        OnTileRemoved(tl, cell);

        if (logDebug) Debug.Log($"[PickaxeBreaker] Rozbito przeszkodę na polu {cell} ({totalSwings} machnięć).");

        // pasek akcji zaczyna ładowanie od zera (zanim ewentualnie zniszczy się kilof)
        if (melee != null) melee.StartActionCooldown();

        // beton psuje kilof
        if (entry.destroysTool)
        {
            inventory.ClearWeapon();
            UnitVoice.PickaxeBroken(this);
        }

        finishing = false;
        routine = null;
    }

    // ------------------------------------------------------------------

    private bool StillValid(Vector2Int target, Tilemap map, Vector3Int cell)
    {
        if (IsUnitDead()) return false;
        if (!IsInRange(target)) return false;
        if (map == null || map.GetTile(cell) == null) return false;
        return inventory.HasWeaponAbility<PickaxeAbility>();
    }

    private bool IsUnitDead() => health != null && health.CurrentHP <= 0;

    /// <summary>W zasięgu = sąsiednie pole (także po przekątnej) lub to samo pole.</summary>
    private bool IsInRange(Vector2Int target)
    {
        Vector2Int me = gridMover.GetCurrentTile();
        return Mathf.Abs(me.x - target.x) <= 1 && Mathf.Abs(me.y - target.y) <= 1;
    }

    /// <summary>
    /// Szuka rozbijalnego kafelka na polu w warstwach przeszkód.
    /// Jeśli na polu jest przeszkoda spoza listy (np. duża skała) → false.
    /// </summary>
    private static bool FindBreakable(TileLogicManager tl, Vector3Int cell, BreakableTilesConfig tiles,
                               out Tilemap map, out BreakableTilesConfig.Entry entry, out int swingsDone)
    {
        map = null;
        entry = null;
        swingsDone = 0;

        Tilemap[] maps =
        {
            tl.obstaclesHardTilemap, tl.obstaclesHardDebugTilemap,
            tl.obstaclesSoftTilemap, tl.obstaclesSoftDebugTilemap
        };

        foreach (var m in maps)
        {
            if (m == null) continue;
            var tile = m.GetTile(cell);
            if (tile == null) continue;

            // pierwszy napotkany kafelek przeszkody decyduje
            if (tiles.TryGetEntry(tile, out entry, out swingsDone))
            {
                map = m;
                return true;
            }
            return false;
        }
        return false;
    }

    /// <summary>Wybiera wolne pole obok przeszkody (najbliższe jednostce) i wysyła tam jednostkę.</summary>
    private bool WalkNextTo(TileLogicManager tl, Vector2Int target)
    {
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

    /// <summary>Po usunięciu kafelka: odśwież dane siatki i graf A*, żeby pole stało się przechodnie.</summary>
    private void OnTileRemoved(TileLogicManager tl, Vector3Int cell)
    {
        GraphCellUpdater.OnCellChanged(tl, cell);
        HiddenItems.Reveal((Vector2Int)cell);   // przedmiot ukryty pod skałą
    }
}
