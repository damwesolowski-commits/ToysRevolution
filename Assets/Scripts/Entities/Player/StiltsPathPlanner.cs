using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Planer trasy dla jednostek ze szczudłami. Szuka najszybszej trasy po siatce, w której oprócz zwykłych kroków
/// (góra, dół, lewo, prawo i skosy) są skoki o 2 pola w linii prostej przez JEDNO niebezpieczne pole:
/// kolce, otwartą dziurę, pole śmiercionośne (przepaść, lawa, bagno) albo wodę.
///
/// Reguły:
/// - lądowanie musi być na bezpiecznym polu (nie na kolcach, dziurze, wodzie itp.), dlatego dwa kolce obok siebie
///   nie da się przeskoczyć – wtedy postać po prostu idzie po kolcach (szczudła chronią przed obrażeniami),
/// - nie przeskakujemy przez przeszkody (mury, skały), skrzynie ani jednostki,
/// - skok trwa tyle co jeden krok (2 pola dystansu przy mnożniku 2), więc trasa ze skokiem bywa 2x szybsza.
///
/// Jeśli planer nie znajdzie trasy, GridMover użyje zwykłego A*.
/// </summary>
public static class StiltsPathPlanner
{
    private enum Kind : byte { Blocked, Safe, Spike, Hazard }

    private struct Info
    {
        public Kind kind;
        public float extraCost;   // dodatkowy koszt wejścia (strzałki, śliskie, teleporty)
    }

    private const int Margin = 15;           // o ile pól okno poszukiwań wystaje poza start i cel
    private const int MaxExpansions = 6000;
    private const float UnitCost = 25f;      // pole zajęte przez inną jednostkę: przechodnie, ale niechętnie
    private static readonly Vector2Int[] Dirs4 =
    {
        Vector2Int.up, Vector2Int.down, Vector2Int.left, Vector2Int.right
    };
    private static readonly Vector2Int[] DirsDiag =
    {
        new Vector2Int(1, 1), new Vector2Int(1, -1), new Vector2Int(-1, 1), new Vector2Int(-1, -1)
    };

    public static bool TryPlan(GridMover mover, Vector2Int start, Vector2Int goal, float jumpSpeedMultiplier,
        out List<Vector2Int> path)
    {
        path = null;

        var tl = TileLogicManager.Instance;
        if (tl == null || tl.groundTilemap == null || tl.gridData == null) return false;
        if (start == goal) return false;

        int minX = Mathf.Min(start.x, goal.x) - Margin, maxX = Mathf.Max(start.x, goal.x) + Margin;
        int minY = Mathf.Min(start.y, goal.y) - Margin, maxY = Mathf.Max(start.y, goal.y) + Margin;

        var cache = new Dictionary<Vector2Int, Info>();

        Info Get(Vector2Int t)
        {
            if (cache.TryGetValue(t, out var cached)) return cached;
            var info = Classify(tl, t, minX, maxX, minY, maxY);
            cache[t] = info;
            return info;
        }

        // cel musi być bezpiecznym polem (inaczej niech zadecyduje zwykły A*)
        if (Get(goal).kind != Kind.Safe && Get(goal).kind != Kind.Spike) return false;

        float jumpCost = 2f / Mathf.Max(1f, jumpSpeedMultiplier);   // koszt w "krokach"

        var open = new MinHeap();
        var best = new Dictionary<Vector2Int, float>();
        var cameFrom = new Dictionary<Vector2Int, Vector2Int>();

        best[start] = 0f;
        open.Push(start, Heuristic(start, goal, jumpSpeedMultiplier));

        int expansions = 0;
        while (open.Count > 0 && expansions < MaxExpansions)
        {
            var cur = open.Pop(out _);
            expansions++;

            if (cur == goal)
            {
                path = Rebuild(cameFrom, start, goal);
                return path.Count > 1;
            }

            float curCost = best[cur];

            // zwykłe kroki
            foreach (var d in Dirs4)
                TryStep(mover, cur, cur + d, 1f, curCost, goal, jumpSpeedMultiplier, Get, best, cameFrom, open);

            foreach (var d in DirsDiag)
            {
                // skos tylko, gdy żadne z bocznych pól nie jest przeszkodą (bez cięcia rogów)
                var sideA = new Vector2Int(cur.x + d.x, cur.y);
                var sideB = new Vector2Int(cur.x, cur.y + d.y);
                if (Get(sideA).kind == Kind.Blocked || Get(sideB).kind == Kind.Blocked) continue;

                TryStep(mover, cur, cur + d, 1.4142f, curCost, goal, jumpSpeedMultiplier, Get, best, cameFrom, open);
            }

            // skoki o 2 pola w linii prostej przez 1 niebezpieczne pole
            foreach (var d in Dirs4)
            {
                var mid = cur + d;
                var land = cur + d * 2;

                var midKind = Get(mid).kind;
                if (midKind != Kind.Spike && midKind != Kind.Hazard) continue;
                if (Get(land).kind != Kind.Safe) continue;

                // nad jednostką ani skrzynią nie przeskakujemy
                if (GridMover.IsTileOccupiedOrReservedByOther(mid, mover)) continue;

                float extra = Get(land).extraCost;
                if (GridMover.IsTileOccupiedOrReservedByOther(land, mover)) extra += UnitCost;

                Relax(cur, land, jumpCost + extra, curCost, goal, jumpSpeedMultiplier, best, cameFrom, open);
            }

            // skoki po skosie o (2,2) przez 1 niebezpieczne pole na przekątnej
            foreach (var d in DirsDiag)
            {
                var mid = cur + d;
                var land = cur + d * 2;

                var midKind = Get(mid).kind;
                if (midKind != Kind.Spike && midKind != Kind.Hazard) continue;
                if (Get(land).kind != Kind.Safe) continue;

                // boki obu połówek skoku nie mogą być przeszkodami (bez cięcia rogów)
                if (Get(new Vector2Int(cur.x + d.x, cur.y)).kind == Kind.Blocked ||
                    Get(new Vector2Int(cur.x, cur.y + d.y)).kind == Kind.Blocked ||
                    Get(new Vector2Int(land.x - d.x, land.y)).kind == Kind.Blocked ||
                    Get(new Vector2Int(land.x, land.y - d.y)).kind == Kind.Blocked) continue;

                if (GridMover.IsTileOccupiedOrReservedByOther(mid, mover)) continue;

                float extra = Get(land).extraCost;
                if (GridMover.IsTileOccupiedOrReservedByOther(land, mover)) extra += UnitCost;

                Relax(cur, land, jumpCost * 1.4142f + extra, curCost, goal, jumpSpeedMultiplier, best, cameFrom, open);
            }
        }

        return false;
    }

    // ------------------------------------------------------------------

    private static void TryStep(GridMover mover, Vector2Int cur, Vector2Int next, float baseCost, float curCost,
        Vector2Int goal, float mult, System.Func<Vector2Int, Info> get,
        Dictionary<Vector2Int, float> best, Dictionary<Vector2Int, Vector2Int> cameFrom, MinHeap open)
    {
        var info = get(next);
        // chodzić można po bezpiecznych polach i po kolcach (szczudła chronią)
        if (info.kind != Kind.Safe && info.kind != Kind.Spike) return;

        float cost = baseCost + info.extraCost;
        if (GridMover.IsTileOccupiedOrReservedByOther(next, mover)) cost += UnitCost;

        Relax(cur, next, cost, curCost, goal, mult, best, cameFrom, open);
    }

    private static void Relax(Vector2Int cur, Vector2Int next, float cost, float curCost, Vector2Int goal, float mult,
        Dictionary<Vector2Int, float> best, Dictionary<Vector2Int, Vector2Int> cameFrom, MinHeap open)
    {
        float nc = curCost + cost;
        if (best.TryGetValue(next, out var old) && old <= nc) return;

        best[next] = nc;
        cameFrom[next] = cur;
        open.Push(next, nc + Heuristic(next, goal, mult));
    }

    // Najtańszy możliwy koszt na pole dystansu to skok (1 / mnożnik na pole).
    private static float Heuristic(Vector2Int a, Vector2Int b, float mult)
    {
        return Vector2.Distance(a, b) / Mathf.Max(1f, mult);
    }

    private static List<Vector2Int> Rebuild(Dictionary<Vector2Int, Vector2Int> cameFrom, Vector2Int start, Vector2Int goal)
    {
        var rev = new List<Vector2Int> { goal };
        var c = goal;
        while (c != start && cameFrom.TryGetValue(c, out var p))
        {
            rev.Add(p);
            c = p;
        }
        rev.Reverse();
        return rev;
    }

    /// <summary>Rodzaj pola z punktu widzenia szczudeł.</summary>
    private static Info Classify(TileLogicManager tl, Vector2Int t, int minX, int maxX, int minY, int maxY)
    {
        var blocked = new Info { kind = Kind.Blocked };

        if (t.x < minX || t.x > maxX || t.y < minY || t.y > maxY) return blocked;

        // poza zapisaną siatką mapy nie ma czego szukać
        if (tl.gridData.GetCell(t) == null) return blocked;

        Vector3 center = tl.groundTilemap.GetCellCenterWorld(new Vector3Int(t.x, t.y, 0));
        var d = tl.GetCellDataAt(center);
        if (d == null) return blocked;

        if (d.isObstacleHard || d.isObstacleSoft) return blocked;

        if (d.isSpike) return new Info { kind = Kind.Spike };

        bool neutralized = tl.IsTileNeutralized(center);

        // pola śmiercionośne, otwarte dziury, woda (bez mostu / klocka nad nimi)
        if (d.isDeadly && !neutralized)
            return new Info { kind = Kind.Hazard };

        // zawalony most (dziura po moście)
        if (BridgeFalling.GetCollapsedAt(t) != null)
            return new Info { kind = Kind.Hazard };

        if (!d.walkable && !d.isArrow) return blocked;

        float extra = 0f;
        if (d.isArrow) extra += 3f;
        if (d.isSlippery) extra += 1f;
        if (d.hasTeleport) extra += 10f;

        return new Info { kind = Kind.Safe, extraCost = extra };
    }

    // ------------------------------------------------------------------
    // Prosty kopiec binarny (min-heap) po priorytecie.
    private class MinHeap
    {
        private readonly List<(Vector2Int pos, float pri)> items = new();
        public int Count => items.Count;

        public void Push(Vector2Int pos, float pri)
        {
            items.Add((pos, pri));
            int i = items.Count - 1;
            while (i > 0)
            {
                int p = (i - 1) / 2;
                if (items[p].pri <= items[i].pri) break;
                (items[p], items[i]) = (items[i], items[p]);
                i = p;
            }
        }

        public Vector2Int Pop(out float pri)
        {
            var top = items[0];
            pri = top.pri;

            int last = items.Count - 1;
            items[0] = items[last];
            items.RemoveAt(last);

            int i = 0;
            while (true)
            {
                int l = i * 2 + 1, r = l + 1, m = i;
                if (l < items.Count && items[l].pri < items[m].pri) m = l;
                if (r < items.Count && items[r].pri < items[m].pri) m = r;
                if (m == i) break;
                (items[m], items[i]) = (items[i], items[m]);
                i = m;
            }
            return top.pos;
        }
    }
}
