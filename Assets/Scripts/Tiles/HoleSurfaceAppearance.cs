using UnityEngine;
using UnityEngine.Tilemaps;

internal static class HoleSurfaceAppearance
{
    private const string WinterArt = "Art/Sprites/Props/2. Winter/Holes/Winter_Hole_";
    private const string ForestArt = "Art/Sprites/Props/Forest/Holes/Forest_Hole_Appearances";

    public static HoleAppearanceSet Resolve(StageCatalog catalog, int world, Vector3 position, Tilemap slippery, Tilemap buildFields)
    {
        var ice = catalog.Find<TileBase>("Tiles/Slippery/Slippery_Tile_Ice");
        if (ice != null && slippery != null && slippery.GetTile(slippery.WorldToCell(position)) == ice)
            return catalog.Find<HoleAppearanceSet>(WinterArt + "Ice_Appearance");

        // Każdy kafelek na tej warstwie jest polem do budowy, niezależnie od krainy.
        if (buildFields != null && buildFields.HasTile(buildFields.WorldToCell(position)))
            return catalog.Find<HoleAppearanceSet>(WinterArt + "BuildingField_Appearance");

        return catalog.Find<HoleAppearanceSet>(MapElements.WorldName(world) == "Zima" ? WinterArt + "Appearances" : ForestArt);
    }
}
