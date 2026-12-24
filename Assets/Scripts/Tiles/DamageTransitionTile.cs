using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>A RuleTile whose optional hit animation affects only the cell that was struck.</summary>
public sealed class DamageTransitionTile : RuleTile
{
    [SerializeField] private Sprite[] damageFrames;
    private const float FrameSeconds = 0.03f;
    private readonly Dictionary<(Tilemap, Vector3Int), float> playing = new();

    public float Duration => (damageFrames?.Length ?? 0) * FrameSeconds;

    public void SetAfterHit(Tilemap map, Vector3Int cell, float startedAt)
    {
        if (Duration > 0f)
            playing[(map, cell)] = startedAt;

        map.SetTile(cell, this);
        map.RefreshTile(cell);
    }

    public void StopAt(Tilemap map, Vector3Int cell, float startedAt)
    {
        if (!playing.TryGetValue((map, cell), out float currentStart) || currentStart != startedAt)
            return;

        playing.Remove((map, cell));
        if (map != null && map.GetTile(cell) == this)
            map.RefreshTile(cell);
    }

    public override bool GetTileAnimationData(Vector3Int position, ITilemap tilemap,
                                              ref TileAnimationData animationData)
    {
        Tilemap map = tilemap.GetComponent<Tilemap>();
        if (map != null && playing.TryGetValue((map, position), out float startedAt))
        {
            float elapsed = Time.time - startedAt;
            if (elapsed < Duration)
            {
                animationData.animatedSprites = damageFrames;
                animationData.animationSpeed = 1f / (FrameSeconds * Mathf.Max(0.01f, map.animationFrameRate));
                animationData.animationStartTime = elapsed;
                animationData.flags = TileAnimationFlags.LoopOnce;
                return true;
            }
        }

        return base.GetTileAnimationData(position, tilemap, ref animationData);
    }
}
