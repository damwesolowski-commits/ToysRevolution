using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Approved v4 wall-building sequence (342 frames at 30fps). Transparent source pixels, original world scale and pivot.</summary>
[UndoIgnore]
internal static class BuilderWallMotion50
{
    internal const int FrameCount = 342;
    internal const int WallFrame = 210;
    internal const float FramesPerSecond = 30f;
    internal const int IdleLeadFrames = 12;
    internal const int IdleTailFrames = 24;
    internal const float WorkSeconds = WallFrame / FramesPerSecond;
    internal const float RecoverySeconds = (FrameCount - WallFrame) / FramesPerSecond;
    internal const float DurationSeconds = FrameCount / FramesPerSecond;
    private static readonly string[] Directions = { "S", "SE", "E", "NE", "N", "NW", "W", "SW" };
    private static readonly Dictionary<string, Sprite[]> Cache = new();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset() => Cache.Clear();

    internal static string DirectionName(Vector2Int facing)
    {
        int index = facing == Vector2Int.zero ? 0 :
            (Mathf.RoundToInt(Mathf.Atan2(facing.x, -facing.y) * Mathf.Rad2Deg / 45f) + 8) % 8;
        return Directions[index];
    }

    internal static Sprite[] Frames(Vector2Int facing)
    {
        string direction = DirectionName(facing);
        if (!Cache.TryGetValue(direction, out var frames))
        {
            frames = Resources.LoadAll<Sprite>("BuilderWall50/" + direction);
            Array.Sort(frames, (a,b) => string.CompareOrdinal(a.name,b.name));
            if (frames.Length != FrameCount)
            {
                Debug.LogError($"BuilderWall50/{direction}: expected {FrameCount} frames, loaded {frames.Length}.");
                return Array.Empty<Sprite>();
            }
            Cache[direction] = frames;
        }
        return frames;
    }

    internal static int FrameAt(float elapsed, float workSeconds)
    {
        workSeconds = Mathf.Max(.1f, workSeconds);
        return elapsed < workSeconds
            ? Mathf.Clamp(Mathf.FloorToInt(elapsed / workSeconds * WallFrame), 0, WallFrame - 1)
            : Mathf.Clamp(WallFrame + Mathf.FloorToInt((elapsed - workSeconds) * FramesPerSecond), WallFrame, FrameCount - 1);
    }
}
