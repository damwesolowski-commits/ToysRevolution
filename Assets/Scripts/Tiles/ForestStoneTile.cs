using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>Wygląd małej skały. Wariant jest stały dla pola mapy.</summary>
public sealed class ForestStoneTile : RuleTile
{
    private const int ForestWorld = 0;
    private const string StoneKey = "Tiles/Objects/Stone";
    private const string VariantPrefix = "Resources/Forest_Stone_Small_";
    private const int PlacementVariantCount = 8;
    private static readonly System.Random placementRandom = new();

    [SerializeField] private Sprite[] variants;

    public static string PlacementKey(int world, string key, string current, StageCatalog catalog)
    {
        if (world != ForestWorld || key != StoneKey) return key;

        // Dragging the same brush over an existing variant must not reroll it.
        if (IsPlacementVariant(current)) return current;
        string variantKey = VariantPrefix + placementRandom.Next(1, PlacementVariantCount + 1).ToString("D2");
        return catalog.Find<TileBase>(variantKey) != null ? variantKey : key;
    }

    private static bool IsPlacementVariant(string key) =>
        key != null && key.StartsWith(VariantPrefix, System.StringComparison.Ordinal);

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
