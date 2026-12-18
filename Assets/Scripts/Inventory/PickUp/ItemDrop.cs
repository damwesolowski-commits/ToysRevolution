using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Odkładanie przedmiotów na mapę (GDD, „Plecak jednostki”): przybór oraz kawałek mapy / tajemny kod.
///  - na jednym polu leży najwyżej jeden przedmiot; zajęte pole → najbliższe wolne pole obok (decyzja Damiana z 17.12.2026),
///  - przedmiot nie ląduje na przeszkodzie, pułapce, wodzie, strzałce, kolcach ani pod inną jednostką.
/// Używają tego: „Odłóż” w plecaku (RangedShooter), zamiana przyboru przy podnoszeniu (ItemWorldPickup),
/// przydział z plecaka wspólnego (SharedBackpack) i zamiana kawałka mapy / kodu (QuestPickupBase).
/// </summary>
public static class ItemDrop
{
    private static readonly Vector2Int[] Dirs8 =
    {
        new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1),
        new Vector2Int(1, 1), new Vector2Int(1, -1), new Vector2Int(-1, 1), new Vector2Int(-1, -1)
    };

    public static Vector3 Center(Vector2Int tile)
    {
        var tl = TileLogicManager.Instance;
        if (tl != null && tl.groundTilemap != null) return tl.groundTilemap.GetCellCenterWorld(new Vector3Int(tile.x, tile.y, 0));
        return new Vector3(tile.x + 0.5f, tile.y + 0.5f, 0f);
    }

    /// <summary>Czy na tym polu można położyć przedmiot. allowUnit = jednostka, która może na tym polu stać (np. odkładający).</summary>
    public static bool IsFree(Vector2Int tile, GameObject allowUnit)
    {
        if (!IsGroundForItem(tile)) return false;
        var occ = GridMover.GetOccupantOrReserver(tile);
        if (occ != null && (allowUnit == null || occ.gameObject != allowUnit)) return false;
        if (GridPickupManager.Instance != null && GridPickupManager.Instance.HasPickupAt(tile)) return false;
        return true;
    }

    /// <summary>Pole, na którym przedmiot może leżeć (bez sprawdzania innych przedmiotów i jednostek).</summary>
    public static bool IsGroundForItem(Vector2Int tile)
    {
        var tl = TileLogicManager.Instance;
        if (tl == null || tl.gridData == null || tl.groundTilemap == null || tl.gridData.GetCell(tile) == null) return false;
        Vector3 w = Center(tile);
        var cell = tl.GetCellDataAt(w);
        if (cell == null || !cell.walkable || cell.isObstacleHard || cell.isObstacleSoft) return false;
        if (cell.isSpike || cell.isArrow) return false;
        if (cell.isDeadly && !tl.IsTileNeutralized(w)) return false;
        if (tl.IsWaterTile(tile)) return false;
        if (ColorBlock.IsDeadlyBlockAt(tile)) return false;
        return true;
    }

    /// <summary>Najbliższe wolne pole (zaczynając od wskazanego), idąc po polach, po których da się chodzić (do 6 kroków).</summary>
    public static bool FindFreeTile(Vector2Int start, GameObject allowUnit, out Vector2Int result)
    {
        result = start;
        if (IsFree(start, allowUnit)) return true;

        var seen = new HashSet<Vector2Int> { start };
        var queue = new Queue<(Vector2Int t, int d)>();
        queue.Enqueue((start, 0));
        while (queue.Count > 0)
        {
            var (cur, d) = queue.Dequeue();
            if (d >= 6) continue;
            for (int i = 0; i < Dirs8.Length; i++)
            {
                Vector2Int n = cur + Dirs8[i];
                if (!seen.Add(n)) continue;
                if (IsFree(n, allowUnit)) { result = n; return true; }
                if (IsGroundForItem(n)) queue.Enqueue((n, d + 1));   // dalej szukamy tylko przez pola, po których się chodzi
            }
        }
        return false;
    }

    /// <summary>Kładzie przybór na mapie (prefab z ItemConfig.worldPrefab) na wskazanym polu albo najbliższym wolnym.</summary>
    public static bool SpawnItem(ItemConfig item, Vector2Int preferred, GameObject allowUnit)
    {
        if (item == null || item.worldPrefab == null) return false;
        if (!FindFreeTile(preferred, allowUnit, out var tile)) return false;

        Vector3 pos = Center(tile);
        pos.z = item.worldPrefab.transform.position.z;
        // obiekt główny sceny „…(Clone)” – zapis gry odtworzy go z prefabu
        Object.Instantiate(item.worldPrefab, pos, item.worldPrefab.transform.rotation);
        ProtoFx.Burst(pos, new Color(1f, 0.95f, 0.7f), Color.white, 8, 1.2f, 0.08f, 0.35f, 2004);
        return true;
    }

    /// <summary>Czy przybór da się odłożyć (ma prefab do położenia na mapie; resztki Kucharza – nie).</summary>
    public static bool CanDrop(ItemConfig item)
    {
        return item != null && item.worldPrefab != null && !item.stackable && item.itemType != ItemType.Remains;
    }
}
