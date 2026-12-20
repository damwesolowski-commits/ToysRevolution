using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>Wygląd małej skały w lesie. Wariant jest stały dla pola mapy.</summary>
public sealed class ForestStoneTile : RuleTile
{
    private const int ForestWorld = 0;
    private const string StoneKey = "Tiles/Objects/Stone";
    private static ForestStoneTile forestTile;

    [SerializeField] private Sprite[] variants;

    public static TileBase Resolve(int world, string key, TileBase original)
    {
        if (world != ForestWorld || key != StoneKey || original == null) return original;
        if (forestTile == null) forestTile = Resources.Load<ForestStoneTile>("Forest_Stone_Small");
        return forestTile != null ? forestTile : original;
    }

    public override void GetTileData(Vector3Int position, ITilemap tilemap, ref TileData tileData)
    {
        base.GetTileData(position, tilemap, ref tileData);
        if (variants == null || variants.Length == 0) return;

        // Rozproszenie po siatce niezależne od kolejności wczytywania i od losowań rozgrywki.
        unchecked
        {
            uint hash = (uint)position.x * 0x9E3779B1u ^ (uint)position.y * 0x85EBCA77u;
            hash ^= hash >> 16;
            hash *= 0x7FEB352Du;
            hash ^= hash >> 15;
            hash *= 0x846CA68Bu;
            hash ^= hash >> 16;
            Sprite sprite = variants[hash % (uint)variants.Length];
            if (sprite != null) tileData.sprite = sprite;
        }
    }
}
