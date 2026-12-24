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
public partial class BuilderBuilder : MonoBehaviour, IUndoAware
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

    public bool IsBuilding => routine != null || wallJobActive;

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
        if (finishing || IsRecoveringWall || !CanUseAt(worldClick))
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

        if (!IsHoleAt(cell) && !IsBridgeRebuild(cell)) UnitVoice.WorkOrdered(this, VoiceSituation.Build);   // dziury i mosty na razie bez głosu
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

    public void OnUndoBeforeRestore()
    {
        GetComponent<GridMoverAnimatorDriver>()?.EndBuilderTerrain();
        ReleaseWallPresentation();
    }

    public void OnUndoRestored()
    {
        routine = null;
        if (wallJobActive && undoActive && isActiveAndEnabled && !IsUnitDead())
        {
            finishing = wallPlaced;
            routine = StartCoroutine(Tracked(undoCell));
            return;
        }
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
        if (IsRecoveringWall || IsUnitDead() ||
            (gridMover != null && (gridMover.IsInForcedMotion || (gridMover.CommandsLocked && !wallJobActive))))
            return false;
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
        if (finishing || IsRecoveringWall) return;
        if (routine == null && !wallJobActive) return;
        undoActive = false;
        StopAllCoroutines();
        routine = null;
        ResetWallJob();
        GetComponent<GridMoverAnimatorDriver>()?.EndBuilderTerrain();
        ActionMotion55.Clear(gameObject);

        if (logDebug) Debug.Log("[BuilderBuilder] Przerwano budowanie.");
    }

    // ------------------------------------------------------------------

    private IEnumerator BuildRoutine(Vector3Int cell)
    {
        var tl = TileLogicManager.Instance;
        Vector2Int target = (Vector2Int)cell;
        if (wallJobActive)
        {
            yield return BuildWallRoutine(cell,null,resume:true);
            routine = null;
            yield break;
        }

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

        // Finish an in-progress step even if the target was already in range when clicked.
        gridMover.StopMoving();
        gridMover.ClearQueuedCommands();
        while (gridMover.IsMoving())
        {
            if (IsUnitDead() || gridMover.IsInForcedMotion) { routine = null; yield break; }
            yield return null;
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

        var hole = Hole.GetAt((Vector2Int)cell);
        var bridge = hole == null ? BridgeFalling.GetCollapsedAt((Vector2Int)cell) : null;
        if (hole == null && bridge == null)
        {
            yield return BuildWallRoutine(cell, ability, resume:false);
            routine = null;
            yield break;
        }

        float workSeconds = Mathf.Max(0.1f, hole != null ? ability.secondsPerDig : ability.secondsPerBuild);
        Vector2Int facing = WeaponAttacks.Dir8(tl.groundTilemap.GetCellCenterWorld(cell) - transform.position);
        yield return WorkTerrainRoutine(tl, cell, hole, bridge, facing, workSeconds);
        routine = null;
    }

    // ------------------------------------------------------------------

    private IEnumerator WorkTerrainRoutine(TileLogicManager tl, Vector3Int cell, Hole hole,
        BridgeFalling bridge, Vector2Int facing, float workSeconds)
    {
        bool repair = bridge != null;
        bool wasOpen = hole != null && hole.IsOpen;
        string action = repair ? ActionMotion55.BuilderRepairBridge :
            wasOpen ? ActionMotion55.BuilderFill : ActionMotion55.BuilderDig;
        var clip = repair ? ActionMotion55.RepairBridgeClip :
            wasOpen ? ActionMotion55.FillClip : ActionMotion55.DigClip;
        var driver = GetComponent<GridMoverAnimatorDriver>();
        driver?.PrepareBuilderAction(facing);
        var origin = transform.position;
        const float turnSeconds = .2f;
        float elapsed = -turnSeconds;
        bool committed = false;
        try
        {
            while (elapsed < workSeconds + clip.RecoverySeconds)
            {
                if (tl == null || IsUnitDead() || gridMover.IsMoving() || gridMover.IsInForcedMotion ||
                    (transform.position - origin).sqrMagnitude > .0001f ||
                    !inventory.TryGetWeaponAbility<BuilderAbility>(out _))
                    yield break;

                if (!committed)
                {
                    bool targetValid = repair
                        ? bridge != null && BridgeFalling.GetCollapsedAt((Vector2Int)cell) == bridge
                        : hole != null && hole.IsOpen == wasOpen && Hole.GetAt((Vector2Int)cell) == hole;
                    if (!targetValid || !StillValid(tl, cell))
                        yield break;
                    if (elapsed >= workSeconds && !GameHistory.IsPaused)
                    {
                        finishing = true;
                        if (repair)
                        {
                            bridge.Rebuild();
                            if (logDebug) Debug.Log($"[BuilderBuilder] Odbudowano most na polu {cell}.");
                        }
                        else
                        {
                            if (wasOpen || !hole.TryDigOutHiddenItem()) hole.Toggle();
                            if (logDebug)
                                Debug.Log($"[BuilderBuilder] Dziura na polu {cell}: {(wasOpen ? "zasypana" : "odkopana")}.");
                        }
                        committed = true;
                        if (melee != null) melee.StartActionCooldown();
                    }
                }

                if (elapsed >= 0f)
                {
                    int frame = clip.FrameAt(elapsed, workSeconds);
                    if (!committed) frame = Mathf.Min(frame, clip.CommitFrame - 1);
                    driver?.ShowBuilderTerrainFrame(action, facing, frame);
                }
                if (!GameHistory.IsPaused)
                    elapsed = elapsed < 0f ? Mathf.Min(0f, elapsed + Time.deltaTime) : elapsed + Time.deltaTime;
                yield return null;
            }

            driver?.ShowBuilderTerrainFrame(action, facing, clip.FrameCount - 1);
            yield return null;
        }
        finally
        {
            driver?.EndBuilderTerrain();
            finishing = false;
        }
    }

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
