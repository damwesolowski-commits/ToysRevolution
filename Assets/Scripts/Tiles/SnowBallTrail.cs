using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>Stores completed track segments in a tilemap so GameHistory can restore them.</summary>
internal sealed class SnowBallTrail : IDisposable
{
    private const string SnowTileName = "Winter_Ground";
    private const string TileFolder = "WinterBallTracks/";
    private const int SnowOnly = -1;
    private const int OtherSurface = -2;

    private static readonly int NewRect = Shader.PropertyToID("_NewRect");
    private static readonly int OldRect = Shader.PropertyToID("_OldRect");
    private static readonly int RoadRect = Shader.PropertyToID("_RoadRect");
    private static readonly int RoadAxes = Shader.PropertyToID("_RoadAxes");
    private static readonly int Front = Shader.PropertyToID("_Front");
    private static readonly Vector4 NoFront = new Vector4(-1, -1, -1, -1);

    private readonly TileLogicManager logic;
    private readonly Tilemap ground;
    private readonly Tilemap tracks;
    private readonly Material material;
    private readonly int sortingLayer;
    private readonly int sortingOrder;
    private readonly RuleTile[] tiles = new RuleTile[16];
    private readonly Vector4[] atlasRects = new Vector4[16];
    private readonly Dictionary<Vector3Int, SpriteRenderer> displays = new();
    private readonly Dictionary<RollingBall, Progress> moving = new();
    private readonly MaterialPropertyBlock properties = new();

    private readonly struct Progress
    {
        public readonly Vector3Int Cell;
        public readonly int Edge;
        public readonly int Heading;
        public readonly float Front;

        public Progress(Vector3Int cell, int edge, int heading, float front)
        {
            Cell = cell;
            Edge = edge;
            Heading = heading;
            Front = front;
        }
    }

    public SnowBallTrail(TileLogicManager logic)
    {
        this.logic = logic;
        ground = logic.groundTilemap;
        if (ground == null || !ground.TryGetComponent(out TilemapRenderer groundRenderer)) return;

        material = Resources.Load<Material>(TileFolder + "Winter_BallTrail");
        if (material == null) return;
        for (int mask = 1; mask < tiles.Length; mask++)
        {
            var tile = Resources.Load<RuleTile>(TileFolder + "Winter_BallTrack_" + mask.ToString("D2"));
            if (tile == null || tile.m_DefaultSprite == null) return;
            tiles[mask] = tile;
            Sprite sprite = tile.m_DefaultSprite;
            Rect rect = sprite.rect;
            atlasRects[mask] = new Vector4(rect.x / sprite.texture.width, rect.y / sprite.texture.height,
                                           rect.width / sprite.texture.width, rect.height / sprite.texture.height);
        }

        var layer = new GameObject("Winter Ball Tracks", typeof(Tilemap));
        Transform source = ground.transform;
        layer.transform.SetParent(source.parent, false);
        layer.transform.SetLocalPositionAndRotation(source.localPosition, source.localRotation);
        layer.transform.localScale = source.localScale;
        layer.layer = ground.gameObject.layer;

        tracks = layer.GetComponent<Tilemap>();
        tracks.tileAnchor = ground.tileAnchor;
        tracks.orientation = ground.orientation;
        if (ground.orientation == Tilemap.Orientation.Custom)
            tracks.orientationMatrix = ground.orientationMatrix;

        sortingLayer = groundRenderer.sortingLayerID;
        sortingOrder = groundRenderer.sortingOrder + 1;
        GameHistory.Restored += RefreshRestoredTracks;
    }

    public void Dispose()
    {
        GameHistory.Restored -= RefreshRestoredTracks;
        if (tracks != null)
            UnityEngine.Object.Destroy(tracks.gameObject);
    }

    public void Advance(RollingBall ball, Vector3 from, Vector3 to, float previous, float current)
    {
        if (tracks == null || ground == null || current <= 0f) return;
        Vector3Int departure = ground.WorldToCell(from);
        Vector3Int arrival = ground.WorldToCell(to);
        int heading = (arrival - departure) switch
        {
            { x: 0, y: 1, z: 0 } => 0,
            { x: 1, y: 0, z: 0 } => 1,
            { x: 0, y: -1, z: 0 } => 2,
            { x: -1, y: 0, z: 0 } => 3,
            _ => -1
        };
        if (heading < 0) return;

        int exit = 1 << heading;
        int entrance = 1 << ((heading + 2) % 4);
        bool hadPrevious = moving.TryGetValue(ball, out Progress last);
        int departureSurface = SurfaceAt(departure);
        int arrivalSurface = SurfaceAt(arrival);

        if (previous < 0.5f && current >= 0.5f && departureSurface != OtherSurface)
            Commit(departure, exit);
        if (previous < 1f && current >= 1f && arrivalSurface != OtherSurface)
            Commit(arrival, entrance);

        if (current < 0.5f && departureSurface != OtherSurface)
            moving[ball] = new Progress(departure, exit, heading, 0.5f + current);
        else if (current >= 0.5f && current < 1f && arrivalSurface != OtherSurface)
            moving[ball] = new Progress(arrival, entrance, heading, current - 0.5f);
        else
            moving.Remove(ball);

        Draw(departure, departureSurface);
        Draw(arrival, arrivalSurface);
        if (hadPrevious && last.Cell != departure && last.Cell != arrival)
            Draw(last.Cell, SurfaceAt(last.Cell));
    }

    public void ClearProgress(RollingBall ball)
    {
        if (!moving.Remove(ball, out Progress last) || tracks == null || ground == null) return;
        Draw(last.Cell, SurfaceAt(last.Cell));
    }

    private void Commit(Vector3Int cell, int edge)
    {
        int oldMask = CommittedMask(cell);
        int nextMask = oldMask | edge;
        if (oldMask != nextMask) tracks.SetTile(cell, tiles[nextMask]);
    }

    private int CommittedMask(Vector3Int cell)
    {
        return Math.Max(0, Array.IndexOf<TileBase>(tiles, tracks.GetTile(cell)));
    }

    private void Draw(Vector3Int cell, int road)
    {
        int committed = CommittedMask(cell);
        int visible = committed;
        Vector4 fronts = NoFront;
        foreach (Progress mark in moving.Values)
        {
            if (mark.Cell != cell) continue;
            visible |= mark.Edge;
            fronts[mark.Heading] = Mathf.Max(fronts[mark.Heading], mark.Front);
        }

        displays.TryGetValue(cell, out SpriteRenderer renderer);
        if (road == OtherSurface || visible == 0)
        {
            if (renderer != null) renderer.enabled = false;
            return;
        }

        if (renderer == null)
        {
            var display = new GameObject("Snow track", typeof(SpriteRenderer));
            display.layer = tracks.gameObject.layer;
            display.transform.SetParent(tracks.transform, false);
            display.transform.localPosition = tracks.GetCellCenterLocal(cell);
            display.transform.localScale = new Vector3(ground.cellSize.x, ground.cellSize.y, 1f);
            renderer = display.GetComponent<SpriteRenderer>();
            renderer.sharedMaterial = material;
            renderer.sortingLayerID = sortingLayer;
            renderer.sortingOrder = sortingOrder;
            displays[cell] = renderer;
        }

        // Without an active reveal the committed sprite is used across the entire cell.
        renderer.sprite = tiles[visible].m_DefaultSprite;
        renderer.enabled = true;
        properties.SetVector(NewRect, atlasRects[visible]);
        properties.SetVector(OldRect, atlasRects[committed]);
        properties.SetVector(Front, fronts);
        properties.SetVector(RoadRect, RoadMaskRect(road));
        if (road >= 0)
        {
            Matrix4x4 matrix = ground.GetTransformMatrix(cell).inverse;
            properties.SetVector(RoadAxes, new Vector4(matrix.m00, matrix.m01, matrix.m10, matrix.m11));
        }
        renderer.SetPropertyBlock(properties);
    }

    private void RefreshRestoredTracks()
    {
        if (tracks == null || ground == null) return;
        foreach (var display in displays.Values)
            if (display != null) display.enabled = false;
        foreach (Vector3Int cell in tracks.cellBounds.allPositionsWithin)
            if (tracks.HasTile(cell)) Draw(cell, SurfaceAt(cell));
        foreach (Progress mark in moving.Values)
            Draw(mark.Cell, SurfaceAt(mark.Cell));
    }

    // Each road artwork contributes a different mask of the loose snow alongside it.
    private static int RoadMaskIndex(string name)
    {
        const string prefix = "Winter_Road_";
        return name switch
        {
            "Winter_Road" => 0,
            "Winter_Road_Horizontal" => 1,
            "Winter_Road_Vertical" => 2,
            "Winter_Road_LeftUp" => 3,
            "Winter_Road_RightUp" => 4,
            "Winter_Road_DownLeft" => 5,
            "Winter_Road_RightDown" => 6,
            _ when name.StartsWith(prefix, StringComparison.Ordinal)
                && int.TryParse(name.AsSpan(prefix.Length), out int variant) && variant >= 1 && variant <= 40 => 6 + variant,
            _ => OtherSurface
        };
    }

    private static Vector4 RoadMaskRect(int slot)
    {
        if (slot < 0) return Vector4.zero;
        const float stride = 132f;
        const float width = stride * 8f;
        const float height = stride * 6f;
        return new Vector4((slot % 8 * stride + 2f) / width,
                           ((5 - slot / 8) * stride + 2f) / height,
                           128f / width, 128f / height);
    }

    private int SurfaceAt(Vector3Int cell)
    {
        TileBase surface = ground.GetTile(cell);
        if (surface == null) return OtherSurface;
        int index = surface.name == SnowTileName ? SnowOnly : RoadMaskIndex(surface.name);
        if (index == OtherSurface) return index;

        Vector3 world = ground.GetCellCenterWorld(cell);
        return HasSurface(logic.bridgesTilemap, world) || HasSurface(logic.deadlyTilemap, world)
            || HasSurface(logic.slipperyTilemap, world) || HasSurface(logic.buildFieldsTilemap, world)
            ? OtherSurface : index;
    }

    private static bool HasSurface(Tilemap layer, Vector3 world)
    {
        return layer != null && layer.HasTile(layer.WorldToCell(world));
    }
}
