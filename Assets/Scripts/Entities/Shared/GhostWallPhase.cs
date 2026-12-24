using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>Fades the ghost sprite at solid terrain without modifying creature movement or cell data.</summary>
[UndoIgnore]
[DisallowMultipleComponent]
[RequireComponent(typeof(SpriteRenderer))]
public sealed class GhostWallPhase : MonoBehaviour
{
    private static readonly int WallPhase = Shader.PropertyToID("_WallPhase");
    private static readonly int FrameUv = Shader.PropertyToID("_FrameUv");

    private SpriteRenderer visual;
    private MaterialPropertyBlock properties;
    private Sprite previousSprite;
    private Vector4 frameUv = new Vector4(0f, 0f, 1f, 1f);

    private void Awake()
    {
        visual = GetComponent<SpriteRenderer>();
        properties = new MaterialPropertyBlock();
    }

    private void LateUpdate()
    {
        Sprite sprite = visual.sprite;
        if (sprite != null && sprite != previousSprite)
        {
            Rect rect = sprite.textureRect;
            float width = sprite.texture.width;
            float height = sprite.texture.height;
            frameUv = new Vector4(rect.xMin / width, rect.yMin / height, rect.xMax / width, rect.yMax / height);
            previousSprite = sprite;
        }

        visual.GetPropertyBlock(properties);
        properties.SetVector(FrameUv, frameUv);
        properties.SetFloat(WallPhase, MeasureWallPhase(TileLogicManager.Instance, transform.position));
        visual.SetPropertyBlock(properties);
    }

    private static float MeasureWallPhase(TileLogicManager map, Vector3 position)
    {
        if (map == null || map.GameplayTilemap == null) return 0f;

        Tilemap grid = map.GameplayTilemap;
        Vector3 point = grid.LocalToCellInterpolated(grid.transform.InverseTransformPoint(position)) - grid.tileAnchor;
        Vector3Int cell = new Vector3Int(Mathf.FloorToInt(point.x), Mathf.FloorToInt(point.y), 0);
        float x = point.x - cell.x;
        float y = point.y - cell.y;

        // Interpolate between cell centers so neighboring wall tiles act as a continuous wall.
        float lower = Mathf.Lerp(SolidAt(map, cell), SolidAt(map, cell + Vector3Int.right), x);
        float upper = Mathf.Lerp(SolidAt(map, cell + Vector3Int.up),
            SolidAt(map, cell + Vector3Int.right + Vector3Int.up), x);
        float coverage = Mathf.Lerp(lower, upper, y);
        return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.12f, 0.86f, coverage));
    }

    private static float SolidAt(TileLogicManager map, Vector3Int cell)
    {
        return (map.obstaclesHardTilemap != null && map.obstaclesHardTilemap.HasTile(cell)) ||
               (map.obstaclesSoftTilemap != null && map.obstaclesSoftTilemap.HasTile(cell)) ? 1f : 0f;
    }
}
