using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Trasy dla jednostki z Jetpackiem: najkrótsza droga, w której wolno przelatywać nad polami śliskimi, zabijającymi,
/// wodą, dziurami i kolcami – o ile starczy paliwa (1 pole = 1 paliwo). Cel może być nad takim polem (wiszenie).
/// Gdy nie ma paliwa albo trasy, GridMover używa zwykłego A*.
/// </summary>
public static class JetpackPathPlanner
{
    private enum Kind : byte { Blocked, Walk, Fly }

    private const int Margin = 15;
    private const int MaxExpansions = 20000;
    private const float UnitCost = 25f;

    private static readonly Vector2Int[] Dirs =
    {
        Vector2Int.up, Vector2Int.down, Vector2Int.left, Vector2Int.right,
        new Vector2Int(1, 1), new Vector2Int(1, -1), new Vector2Int(-1, 1), new Vector2Int(-1, -1)
    };

    private struct State
    {
        public Vector2Int tile;
        public int used;
        public State(Vector2Int t, int u) { tile = t; used = u; }
    }

    public static bool TryPlan(GridMover mover, Vector2Int start, Vector2Int goal, int fuel, bool startFlying,
        out List<Vector2Int> path)
    {
        path = null;
        var tl = TileLogicManager.Instance;
        if (tl == null || tl.groundTilemap == null || tl.gridData == null) return false;
        if (start == goal || fuel < 1) return false;

        int minX = Mathf.Min(start.x, goal.x) - Margin, maxX = Mathf.Max(start.x, goal.x) + Margin;
        int minY = Mathf.Min(start.y, goal.y) - Margin, maxY = Mathf.Max(start.y, goal.y) + Margin;

        var cache = new Dictionary<Vector2Int, (Kind kind, float extra)>();
        (Kind kind, float extra) Get(Vector2Int t)
        {
            if (cache.TryGetValue(t, out var c)) return c;
            var v = Classify(tl, t, minX, maxX, minY, maxY);
            cache[t] = v;
            return v;
        }

        if (Get(goal).kind == Kind.Blocked) return false;

        int startUsed = 0;
        // jeśli wisimy nad polem, wylot z niego kosztuje paliwo
        if (startFlying) startUsed = 0; // liczone przy wejściu na kolejne pole niżej

        var best = new Dictionary<State, float>();
        var came = new Dictionary<State, State>();
        var open = new SortedSet<(float f, int id, State s)>(Comparer<(float f, int id, State s)>.Create((a, b) =>
        {
            int c = a.f.CompareTo(b.f);
            return c != 0 ? c : a.id.CompareTo(b.id);
        }));
        int ids = 0;

        var s0 = new State(start, startUsed);
        best[s0] = 0f;
        open.Add((H(start, goal), ids++, s0));

        int exp = 0;
        while (open.Count > 0 && exp < MaxExpansions)
        {
            var top = open.Min;
            open.Remove(top);
            var cur = top.s;
            float g = best[cur];
            if (top.f > g + H(cur.tile, goal) + 0.0001f) continue;   // przestarzały wpis
            exp++;

            if (cur.tile == goal)
            {
                path = new List<Vector2Int> { cur.tile };
                var c = cur;
                while (came.TryGetValue(c, out var p)) { path.Add(p.tile); c = p; }
                path.Reverse();
                return path.Count > 1;
            }

            bool curIsFly = cur.tile == start ? startFlying : Get(cur.tile).kind == Kind.Fly;

            foreach (var d in Dirs)
            {
                var n = cur.tile + d;
                var info = Get(n);
                if (info.kind == Kind.Blocked) continue;

                bool diag = d.x != 0 && d.y != 0;
                if (diag && (IsHard(tl, new Vector2Int(cur.tile.x + d.x, cur.tile.y)) ||
                             IsHard(tl, new Vector2Int(cur.tile.x, cur.tile.y + d.y)))) continue;

                // paliwo: wlot nad pole lotu kosztuje 1 (trzeba mieć min. 1 w baku); wylot nic nie kosztuje
                int used = cur.used;
                if (info.kind == Kind.Fly)
                {
                    if (used + 1 > fuel) continue;
                    used += 1;
                }

                float cost = (diag ? 1.4142f : 1f) + info.extra;
                if (GridMover.IsTileOccupiedOrReservedByOther(n, mover)) cost += UnitCost;

                var ns = new State(n, used);
                float ng = g + cost;
                if (best.TryGetValue(ns, out var old) && old <= ng) continue;
                best[ns] = ng;
                came[ns] = cur;
                open.Add((ng + H(n, goal), ids++, ns));
            }
        }
        return false;
    }

    private static float H(Vector2Int a, Vector2Int b) => Vector2.Distance(a, b);

    private static bool IsHard(TileLogicManager tl, Vector2Int t)
    {
        var d = tl.GetCellDataAt(tl.groundTilemap.GetCellCenterWorld(new Vector3Int(t.x, t.y, 0)));
        return d != null && d.isObstacleHard;
    }

    private static (Kind, float) Classify(TileLogicManager tl, Vector2Int t, int minX, int maxX, int minY, int maxY)
    {
        if (t.x < minX || t.x > maxX || t.y < minY || t.y > maxY) return (Kind.Blocked, 0f);
        if (tl.gridData.GetCell(t) == null) return (Kind.Blocked, 0f);

        var d = tl.GetCellDataAt(tl.groundTilemap.GetCellCenterWorld(new Vector3Int(t.x, t.y, 0)));
        if (d == null || d.isObstacleHard || d.isObstacleSoft) return (Kind.Blocked, 0f);

        if (JetpackFlyer.IsFlyTile(tl, t)) return (Kind.Fly, 0f);
        if (!d.walkable && !d.isArrow) return (Kind.Blocked, 0f);

        float extra = 0f;
        if (d.isArrow) extra += 3f;
        if (d.hasTeleport) extra += 10f;
        return (Kind.Walk, extra);
    }
}
