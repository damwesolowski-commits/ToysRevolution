using Pathfinding;
using UnityEngine;

/// <summary>
/// Aktualizuje graf A* po zmianie pojedynczego pola mapy (rozbita skała, postawiony mur itp.).
/// Odświeża dane siatki gry (GridData) i przejezdność węzła A*, a kary ruchu i tagi okolicy zostają nietknięte.
/// </summary>
public static class GraphCellUpdater
{
    /// <summary>
    /// FlushGraphUpdates z A* czasem rzuca ArgumentException "This lock has already been released",
    /// ale dopiero po wykonaniu wszystkich aktualizacji (to błąd zwalniania blokady w bibliotece).
    /// Bez przechwycenia wyjątek przerywał OnCellChanged przed przywróceniem kar i tagów okolicy.
    /// </summary>
    private static void FlushSafely()
    {
        try
        {
            AstarPath.active.FlushGraphUpdates();
        }
        catch (System.ArgumentException e) when (e.Message.Contains("already been released"))
        {
            // aktualizacja grafu jest już wykonana – kontynuujemy
        }
    }

    public static void OnCellChanged(TileLogicManager tl, Vector3Int cell)
    {
        tl.RefreshTileLogic(cell);

        if (AstarPath.active == null) return;

        var data = tl.gridData != null ? tl.gridData.GetCell((Vector2Int)cell) : null;
        bool walkable = data == null || data.walkable;

        Vector3 center = tl.groundTilemap.GetCellCenterWorld(cell);

        // GraphUpdateObject w A* przy aktualizacji pola RESETUJE kary i tagi węzłów w jego okolicy
        // (skały miały karę 1000000 – po aktualizacji spadała do 0 i A* zaczynał prowadzić trasy przez nie).
        // Dlatego zapamiętujemy kary i tagi okolicy i po aktualizacji je przywracamy.
        var savedNodes = new System.Collections.Generic.List<(GraphNode node, uint penalty, uint tag)>();
        GraphNode changedNode = null;
        foreach (var graph in AstarPath.active.data.graphs)
        {
            var gg = graph as GridGraph;
            if (gg == null) continue;
            changedNode = gg.GetNearest(center).node;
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
        FlushSafely();

        foreach (var sn in savedNodes)
        {
            if (sn.node == changedNode) continue; // zmienione pole dostaje nową karę/tag niżej
            sn.node.Penalty = sn.penalty;
            sn.node.Tag = sn.tag;
        }

        // Tag zmienionego pola zgodnie z aktualnymi danymi pola (zwykle 0 = zwykłe pole).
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
