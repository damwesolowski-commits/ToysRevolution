using System.Collections;
using System.Collections.Generic;
using Pathfinding;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// Rozbijanie przeszkód kilofem. Dodawany automatycznie do jednostki przez ClickToMove2D.
/// PPM na rozbijalną przeszkodę: żołnierz podchodzi do niej i rozbija ją w jednej akcji
/// (bez paska cooldownu); liczba machnięć i czasy pochodzą z BreakableTilesConfig.
/// </summary>
public class PickaxeBreaker : MonoBehaviour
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
    /// Wywoływane po kliknięciu PPM. Zwraca true, jeśli kliknięto rozbijalną przeszkodę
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

        if (!FindBreakable(tl, cell, ability, out _, out _, out _))
            return false;

        Cancel();

        // rozbijanie przerywa walkę
        if (melee != null) melee.StopCombat();

        routine = StartCoroutine(BreakRoutine(cell));
        return true;
    }

    /// <summary>Przerywa rozbijanie (np. przy nowym rozkazie ruchu lub ataku).</summary>
    public void Cancel()
    {
        if (finishing) return;

        if (routine != null)
        {
            StopCoroutine(routine);
            routine = null;
            if (logDebug) Debug.Log("[PickaxeBreaker] Przerwano rozbijanie.");
        }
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

        // 2) ROZBIJANIE
        if (!inventory.TryGetWeaponAbility(out PickaxeAbility ability) || ability.breakableTiles == null)
        {
            routine = null;
            yield break;
        }

        if (!FindBreakable(tl, cell, ability, out Tilemap map, out var entry, out int swingsDone))
        {
            routine = null;
            yield break;
        }

        int totalSwings = Mathf.Max(1, entry.swings);
        float perSwing = Mathf.Max(0.1f, ability.secondsPerSwing);

        for (int swing = swingsDone + 1; swing <= totalSwings; swing++)
        {
            float t = 0f;
            while (t < perSwing)
            {
                if (!StillValid(target, map, cell))
                {
                    routine = null;
                    yield break;
                }
                t += Time.deltaTime;
                yield return null;
            }

            // po machnięciu (ale nie po ostatnim) pokaż "rozkruszony" wygląd, jeśli jest zdefiniowany
            if (swing < totalSwings &&
                entry.damagedStages != null &&
                swing - 1 < entry.damagedStages.Length &&
                entry.damagedStages[swing - 1] != null)
            {
                map.SetTile(cell, entry.damagedStages[swing - 1]);
            }
        }

        // 3) ROZBITE: usuń kafelek, odśwież logikę mapy i graf A*
        finishing = true;
        map.SetTile(cell, null);

        // Poczekaj, aż Unity przebuduje collidery kafelków. Bez tego fizyka jeszcze "widzi" starą
        // przeszkodę i graf A* dostałby błędną karę za ruch na tym polu.
        yield return null;
        yield return new WaitForFixedUpdate();

        OnTileRemoved(tl, cell);

        if (logDebug) Debug.Log($"[PickaxeBreaker] Rozbito przeszkodę na polu {cell} ({totalSwings} machnięć).");

        // beton psuje kilof
        if (entry.destroysTool)
            inventory.ClearWeapon();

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
    private bool FindBreakable(TileLogicManager tl, Vector3Int cell, PickaxeAbility ability,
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
            if (ability.breakableTiles.TryGetEntry(tile, out entry, out swingsDone))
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
        tl.RefreshTileLogic(cell);

        if (AstarPath.active == null) return;

        var data = tl.gridData != null ? tl.gridData.GetCell((Vector2Int)cell) : null;
        bool walkable = data == null || data.walkable;

        Vector3 center = tl.groundTilemap.GetCellCenterWorld(cell);
        // GraphUpdateObject w A* przy aktualizacji pola RESETUJE kary i tagi węzłów w jego okolicy
        // (skały miały karę 1000000 – po aktualizacji spadała do 0 i A* zaczynał prowadzić trasy przez nie).
        // Dlatego zapamiętujemy kary i tagi okolicy i po aktualizacji je przywracamy.
        var savedNodes = new System.Collections.Generic.List<(Pathfinding.GraphNode node, uint penalty, uint tag)>();
        Pathfinding.GraphNode clearedNode = null;
        foreach (var graph in AstarPath.active.data.graphs)
        {
            var gg = graph as GridGraph;
            if (gg == null) continue;
            clearedNode = gg.GetNearest(center).node;
            for (int dy = -5; dy <= 5; dy++)
                for (int dx = -5; dx <= 5; dx++)
                {
                    var n = gg.GetNearest(center + new Vector3(dx, dy, 0)).node;
                    if (n != null) savedNodes.Add((n, n.Penalty, n.Tag));
                }
        }

        var guo = new GraphUpdateObject(new Bounds(center, new Vector3(0.4f, 0.4f, 1f)))
        {
            updatePhysics = false,
            modifyWalkability = true,
            setWalkability = walkable
        };

        AstarPath.active.UpdateGraphs(guo);
        AstarPath.active.FlushGraphUpdates();

        foreach (var sn in savedNodes)
        {
            if (sn.node == clearedNode) continue; // rozbite pole dostaje nową karę/tag niżej
            sn.node.Penalty = sn.penalty;
            sn.node.Tag = sn.tag;
        }


        // WAŻNE: pola przeszkód miały w grafie A* tag "Deadly" (są oznaczone jako zabijające).
        // Samo odblokowanie pola nie wystarcza – ścieżki wielopolowe omijały je lub urywały się przed nim.
        // Ustawiamy tag zgodnie z aktualnymi danymi pola (zwykle 0 = zwykłe pole).
        var setter = GraphPenaltySetter.Instance;
        uint deadlyTag = setter != null ? (uint)setter.deadlyTag : 1u;
        uint spikesTag = setter != null ? (uint)setter.spikesTag : 2u;

        uint newTag = 0u;
        if (data != null)
        {
            if (data.isSpike) newTag = spikesTag;
            else if (data.isDeadly) newTag = deadlyTag;
        }

        foreach (var graph in AstarPath.active.data.graphs)
        {
            var gridGraph = graph as GridGraph;
            if (gridGraph == null) continue;

            var node = gridGraph.GetNearest(center).node;
            if (node != null) node.Tag = newTag;
        }

        // przelicz też karę za ruch (woda, mosty, soft-maski) dla tego pola
        if (setter != null)
            setter.RefreshPenaltyAtPosition(center);
    }
}
