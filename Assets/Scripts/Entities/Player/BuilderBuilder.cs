using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// Budowanie muru przez Budowniczego. Dodawany automatycznie do jednostki przez ClickToMove2D.
/// LPM na wolne pole do budowy: żołnierz podchodzi, czeka aż naładuje się pasek akcji, buduje mur
/// (secondsPerBuild), a potem pasek ładowania zaczyna się od zera.
/// PPM na to pole to zwykły ruch (żołnierz wchodzi na pole).
/// </summary>
public class BuilderBuilder : MonoBehaviour, IUndoAware
{
    [Header("Ustawienia")]
    [Tooltip("Maks. czas (sek.) na podejście do pola")]
    [SerializeField] private float approachTimeout = 20f;

    [Tooltip("Jak długo (sek.) jednostka może stać bez ruchu w trakcie podchodzenia, zanim uznamy, że nie ma drogi")]
    [SerializeField] private float maxIdleWhileApproaching = 1.0f;

    [SerializeField] private bool logDebug = false;

    private GridMover gridMover;
    private UnitInventory inventory;
    private PlayerMeleeAttack melee;
    private Health health;
    private Coroutine routine;
    private bool finishing;   // true w trakcie stawiania muru – wtedy nie wolno przerwać

    public bool IsBuilding => routine != null;

    private void Awake()
    {
        gridMover = GetComponent<GridMover>();
        inventory = GetComponent<UnitInventory>();
        melee = GetComponent<PlayerMeleeAttack>();
        health = GetComponent<Health>();
    }

    /// <summary>
    /// Wywoływane po kliknięciu LPM. Zwraca true, jeśli kliknięto wolne pole do budowy
    /// i jednostka ma narzędzie Budowniczego (wtedy rozpoczyna się budowa).
    /// </summary>
    public bool TryStartBuilding(Vector3 worldClick)
    {
        if (!CanUseAt(worldClick))
            return false;

        var tl = TileLogicManager.Instance;
        Vector3Int cell = tl.groundTilemap.WorldToCell(worldClick);

        // przy samym budowaniu obowiązuje ścisła zasada: nikt (także ten żołnierz) nie stoi na polu
        if (!CanBuildOrRebuildAt(tl, cell, null))
            return false;

        GameHistory.BeforeOrder(this);   // rozkaz gracza: zapis stanu gry dla „Cofnij”
        Cancel();

        // budowanie przerywa walkę
        if (melee != null) melee.StopCombat();

        routine = StartCoroutine(Tracked(cell));
        return true;
    }

    // --- Cofnij / Ponów: pamiętamy, na którym polu budujemy; po cofnięciu akcja zaczyna się od nowa ---
    private bool undoActive;
    private Vector3Int undoCell;

    private IEnumerator Tracked(Vector3Int cell)
    {
        undoActive = true;
        undoCell = cell;
        yield return BuildRoutine(cell);
        undoActive = false;
    }

    public void OnUndoBeforeRestore() { }

    public void OnUndoRestored()
    {
        routine = null;
        bool wasFinishing = finishing;
        finishing = false;
        if (!undoActive || !isActiveAndEnabled) return;

        var tl = TileLogicManager.Instance;
        if (wasFinishing && tl != null)
        {
            // zapis trafił w chwilę, gdy mur już stał, a mapa była jeszcze nieodświeżona → domykamy
            undoActive = false;
            GraphCellUpdater.OnCellChanged(tl, undoCell);
            if (melee != null) melee.StartActionCooldown();
            return;
        }

        routine = StartCoroutine(Tracked(undoCell));
    }

    /// <summary>Czy ta jednostka może teraz zbudować mur na polu we wskazanym miejscu (używane też do zmiany kursora).</summary>
    public bool CanUseAt(Vector3 worldPos)
    {
        var tl = TileLogicManager.Instance;
        if (tl == null || tl.groundTilemap == null || tl.obstaclesHardTilemap == null ||
            inventory == null || gridMover == null)
            return false;

        if (!inventory.TryGetWeaponAbility(out BuilderAbility ability))
            return false;

        // do kursora: pole zajęte/zarezerwowane przez tego samego żołnierza (idzie na nie po PPM) nadal się liczy
        return CanBuildOrRebuildAt(tl, tl.groundTilemap.WorldToCell(worldPos), gridMover);
    }

    /// <summary>Czy na tym polu jest dziura do zakopania / odkopania (kursor łopaty).</summary>
    public bool IsHoleTarget(Vector3 worldPos)
    {
        var tl = TileLogicManager.Instance;
        if (tl == null || tl.groundTilemap == null) return false;
        return IsHoleAt(tl.groundTilemap.WorldToCell(worldPos));
    }

    /// <summary>Przerywa budowanie (np. przy nowym rozkazie ruchu lub ataku).</summary>
    public void Cancel()
    {
        if (finishing) return;
        undoActive = false;

        if (routine != null)
        {
            StopAllCoroutines();
            routine = null;
            if (logDebug) Debug.Log("[BuilderBuilder] Przerwano budowanie.");
        }
    }

    // ------------------------------------------------------------------

    private IEnumerator BuildRoutine(Vector3Int cell)
    {
        var tl = TileLogicManager.Instance;
        Vector2Int target = (Vector2Int)cell;

        // 1) PODEJŚCIE do pola
        if (!IsInRange(target))
        {
            if (!WalkNextTo(tl, target))
            {
                if (logDebug) Debug.Log("[BuilderBuilder] Brak wolnego pola obok miejsca budowy.");
                routine = null;
                yield break;
            }

            float elapsed = 0f;
            float idle = 0f;

            while (!IsInRange(target))
            {
                elapsed += Time.deltaTime;
                idle = gridMover.IsMoving() ? 0f : idle + Time.deltaTime;

                if (elapsed > approachTimeout || idle > maxIdleWhileApproaching ||
                    IsUnitDead() || !CanBuildOrRebuildAt(tl, cell, null))
                {
                    if (logDebug) Debug.Log("[BuilderBuilder] Nie udało się podejść do miejsca budowy.");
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

        // 2) PASEK AKCJI musi być naładowany
        while (melee != null && !melee.IsActionReady())
        {
            if (!StillValid(tl, cell))
            {
                routine = null;
                yield break;
            }
            yield return null;
        }

        // 3) BUDOWA
        if (!StillValid(tl, cell, out BuilderAbility ability))
        {
            routine = null;
            yield break;
        }

        float perBuild = Mathf.Max(0.1f, IsHoleAt(cell) ? ability.secondsPerDig : ability.secondsPerBuild);
        float t = 0f;
        while (t < perBuild)
        {
            if (!StillValid(tl, cell))
            {
                routine = null;
                yield break;
            }
            t += Time.deltaTime;
            yield return null;
        }

        // ostatnie sprawdzenie tuż przed postawieniem muru
        if (!StillValid(tl, cell, out ability))
        {
            routine = null;
            yield break;
        }

        // 4b) DZIURA: zasyp otwartą albo odkop zasypaną
        var hole = Hole.GetAt((Vector2Int)cell);
        if (hole != null)
        {
            finishing = true;
            // kopiec z ukrytym przedmiotem znika i odsłania przedmiot; zwykły kopiec / dziura – jak dotąd
            if (!hole.TryDigOutHiddenItem()) hole.Toggle();

            if (logDebug) Debug.Log($"[BuilderBuilder] Dziura na polu {cell}: {(hole.IsOpen ? "odkopana" : "zasypana")}.");

            if (melee != null) melee.StartActionCooldown();

            finishing = false;
            routine = null;
            yield break;
        }

        // 4a) ODBUDUJ MOST (pole po zawalonym moście)
        var collapsed = BridgeFalling.GetCollapsedAt((Vector2Int)cell);
        if (collapsed != null)
        {
            finishing = true;
            collapsed.Rebuild();

            if (logDebug) Debug.Log($"[BuilderBuilder] Odbudowano most na polu {cell}.");

            if (melee != null) melee.StartActionCooldown();

            finishing = false;
            routine = null;
            yield break;
        }

        // 4) POSTAW MUR: kafelek, dane siatki, graf A*
        finishing = true;
        tl.obstaclesHardTilemap.SetTile(cell, ability.wallTile);

        // Poczekaj, aż Unity przebuduje collidery kafelków (jak przy rozbijaniu kilofem).
        yield return null;
        yield return new WaitForFixedUpdate();

        GraphCellUpdater.OnCellChanged(tl, cell);

        if (logDebug) Debug.Log($"[BuilderBuilder] Postawiono mur na polu {cell}.");

        // pasek akcji zaczyna ładowanie od zera
        if (melee != null) melee.StartActionCooldown();

        finishing = false;
        routine = null;
    }

    // ------------------------------------------------------------------

    private bool StillValid(TileLogicManager tl, Vector3Int cell) => StillValid(tl, cell, out _);

    private bool StillValid(TileLogicManager tl, Vector3Int cell, out BuilderAbility ability)
    {
        ability = null;
        if (IsUnitDead()) return false;
        if (!IsInRange((Vector2Int)cell)) return false;
        if (!CanBuildOrRebuildAt(tl, cell, null)) return false;
        if (!inventory.TryGetWeaponAbility(out ability)) return false;

        // mur wymaga kafelka muru w zdolności; odbudowa mostu i dziury go nie potrzebują
        return IsBridgeRebuild(cell) || IsHoleAt(cell) || ability.wallTile != null;
    }

    private static bool IsHoleAt(Vector3Int cell)
    {
        return Hole.GetAt((Vector2Int)cell) != null;
    }

    private static bool IsBridgeRebuild(Vector3Int cell)
    {
        return BridgeFalling.GetCollapsedAt((Vector2Int)cell) != null;
    }

    /// <summary>
    /// Czy na tym polu można coś zbudować: mur na polu do budowy albo odbudować zawalony most.
    /// ignoreUnit = jednostka, której zajmowanie/rezerwacja pola nie przeszkadza (tylko dla kursora).
    /// </summary>
    private bool CanBuildOrRebuildAt(TileLogicManager tl, Vector3Int cell, GridMover ignoreUnit)
    {
        // zawalony most do odbudowy albo dziura do zasypania/odkopania
        if (IsBridgeRebuild(cell) || IsHoleAt(cell))
            return !GridMover.IsTileOccupiedOrReservedByOther((Vector2Int)cell, ignoreUnit);

        if (!inventory.TryGetWeaponAbility(out BuilderAbility ability) || ability.wallTile == null)
            return false;

        return CanBuildAt(tl, cell, ignoreUnit);
    }

    private bool IsUnitDead() => health != null && health.CurrentHP <= 0;

    /// <summary>W zasięgu = sąsiednie pole (także po przekątnej).</summary>
    private bool IsInRange(Vector2Int target)
    {
        Vector2Int me = gridMover.GetCurrentTile();
        return Mathf.Abs(me.x - target.x) <= 1 && Mathf.Abs(me.y - target.y) <= 1;
    }

    /// <summary>
    /// Czy na tym polu można postawić mur: to pole do budowy, nie ma tam już przeszkody,
    /// nie stoi na nim ani nie wchodzi na nie żadna jednostka/skrzynia i nie leży tam przedmiot.
    /// </summary>
    private static bool CanBuildAt(TileLogicManager tl, Vector3Int cell, GridMover ignoreUnit = null)
    {
        if (tl.buildFieldsTilemap == null || tl.buildFieldsTilemap.GetTile(cell) == null)
            return false;

        Tilemap[] maps =
        {
            tl.obstaclesHardTilemap, tl.obstaclesHardDebugTilemap,
            tl.obstaclesSoftTilemap, tl.obstaclesSoftDebugTilemap
        };
        foreach (var m in maps)
        {
            if (m != null && m.GetTile(cell) != null)
                return false;
        }

        // strzałka zajmuje pole, dopóki tam jest (kolce NIE blokują budowy muru)
        if (tl.arrowsTilemap != null && tl.arrowsTilemap.GetTile(cell) != null)
            return false;

        var tile = (Vector2Int)cell;
        if (GridMover.IsTileOccupiedOrReservedByOther(tile, ignoreUnit))
            return false;

        // przedmiot do wzięcia: najpierw rejestr przedmiotów, a dla pewności także fizyczne sprawdzenie na środku pola
        if (GridPickupManager.Instance != null && GridPickupManager.Instance.HasPickupAt(tile))
            return false;

        Vector3 center = tl.groundTilemap.GetCellCenterWorld(cell);
        var hits = Physics2D.OverlapPointAll(new Vector2(center.x, center.y));
        for (int i = 0; i < hits.Length; i++)
        {
            if (hits[i] != null && hits[i].GetComponentInParent<GridPickupBase>() != null)
                return false;
        }

        return true;
    }

    /// <summary>Wybiera wolne pole obok miejsca budowy (najbliższe jednostce) i wysyła tam jednostkę.</summary>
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
}
