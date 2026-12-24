using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Accepted action artwork. Resources are loaded only when an action is used.</summary>
internal static class ActionMotion55
{
    internal const string SlingshotFire = "Slingshot_Fire";
    internal const int SlingshotFrames = 43;
    internal const int SlingshotRelease = 21;
    internal const float SlingshotWindup = SlingshotRelease / 30f;
    internal const float SlingshotRecovery = (SlingshotFrames - SlingshotRelease) / 30f;

    private static readonly Vector2[] SlingshotMuzzles =
    {
        new(-0.07831863f, -0.37286232f),
        new(0.31143313f, -0.29376565f),
        new(0.51875151f, -0.01208066f),
        new(0.42219235f, 0.30718524f),
        new(0.07831854f, 0.47701064f),
        new(-0.31143313f, 0.39791388f),
        new(-0.51875160f, 0.11622898f),
        new(-0.42219244f, -0.20303692f),
    };

    internal static Vector2 SlingshotMuzzle(Vector2Int facing) => SlingshotMuzzles[FacingIndex(facing)];

    internal const string CookCollect = "Cook_Collect";
    internal const string CookMix = "Cook_Mix";
    internal const int CookMixFrameCount = 72;
    internal const float CookMixDuration = CookMixFrameCount / 30f;
    internal const string CookCreate = "Cook_Create";
    internal const string CookCreateFormation = "Cook_CreateFormation";
    internal const string BuilderFill = "Builder_Fill";
    internal const string BuilderDig = "Builder_Dig";
    internal const string BuilderRepairBridge = "Builder_RepairBridge";

    internal readonly struct BuilderTerrainClip
    {
        private const float Fps = 30f;
        internal readonly int FrameCount;
        internal readonly int CommitFrame;

        internal BuilderTerrainClip(int frameCount, int commitFrame)
        {
            FrameCount = frameCount;
            CommitFrame = commitFrame;
        }

        internal float RecoverySeconds => (FrameCount - CommitFrame) / Fps;

        internal int FrameAt(float elapsed, float workSeconds)
        {
            return elapsed < workSeconds
                ? Mathf.Clamp(Mathf.FloorToInt(elapsed / workSeconds * CommitFrame), 0, CommitFrame - 1)
                : Mathf.Min(FrameCount - 1, CommitFrame + Mathf.FloorToInt((elapsed - workSeconds) * Fps));
        }
    }

    internal static readonly BuilderTerrainClip FillClip = new(97, 83);
    internal static readonly BuilderTerrainClip DigClip = new(104, 93);
    internal static readonly BuilderTerrainClip RepairBridgeClip = new(153, 111);

    internal static bool IsBuilderTerrainAction(string action) =>
        action == BuilderFill || action == BuilderDig || action == BuilderRepairBridge;

    internal static readonly string[] Directions = { "S", "SE", "E", "NE", "N", "NW", "W", "SW" };
    private static readonly Dictionary<string, Sprite[]> Cache = new();
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset() => Cache.Clear();

    internal static int FacingIndex(Vector2Int facing) => facing == Vector2Int.zero ? 0 :
        (Mathf.RoundToInt(Mathf.Atan2(facing.x, -facing.y) * Mathf.Rad2Deg / 45f) + 8) % 8;

    internal static Sprite[] Frames(string action, Vector2Int facing)
    {
        if (action == "Builder_Build") return BuilderWallMotion50.Frames(facing);
        int index = FacingIndex(facing);
        string direction = action.EndsWith("_Attack", StringComparison.Ordinal) || action == "FX_Explosion" ? "N" : Directions[index];
        string path = "ActionMotion55/" + action + "/" + direction;
        if (!Cache.TryGetValue(path, out var frames))
        {
            frames = Resources.LoadAll<Sprite>(path);
            Array.Sort(frames, (a,b) => string.CompareOrdinal(a.name,b.name));
            Cache[path] = frames;
            int expected = action switch
            {
                SlingshotFire => SlingshotFrames,
                CookCollect => CookCollectVisual.FrameCount,
                CookMix => CookMixFrameCount,
                CookCreate => CookCreateVisual.CookFrameCount,
                CookCreateFormation => CookCreateVisual.FormationFrameCount,
                BuilderFill => FillClip.FrameCount,
                BuilderDig => DigClip.FrameCount,
                BuilderRepairBridge => RepairBridgeClip.FrameCount,
                _ => 48
            };
            if (frames.Length != expected)
                Debug.LogError("Missing action frames: " + path + " (" + frames.Length + ")");
        }
        return frames;
    }

    internal static string WeaponAction(WeaponConfig weapon)
    {
        if (weapon == null) return null;
        return weapon.id switch
        {
            "Weapon_Slingshot" => SlingshotFire,
            "Weapon_WaterBalloons" => "WaterBalloon_Throw",
            "Weapon_Bazooka" => "Bazooka_Fire",
            "Weapon_Dynamite" => "Dynamite_Throw",
            "Weapon_WaterRifle" => "WaterRifle_Fire",
            "Weapon_Flamethrower" => "Flamethrower_Fire",
            _ => null
        };
    }

    internal static void Pose(GameObject unit, string action, Vector2Int facing, float progress)
    {
        if (unit != null && unit.TryGetComponent<GridMoverAnimatorDriver>(out var driver))
            driver.ShowActionPose(action, facing, progress);
    }
    internal static void PlayCookMix(GameObject unit, Vector2Int facing) =>
        Play(unit, CookMix, facing, CookMixDuration);

    internal static void Clear(GameObject unit)
    {
        if (unit != null && unit.TryGetComponent<GridMoverAnimatorDriver>(out var driver)) driver.ClearActionPose();
    }
    internal static void Play(GameObject unit, string action, Vector2Int facing, float duration = 2f, bool moving = false)
    {
        if (unit != null && unit.TryGetComponent<GridMoverAnimatorDriver>(out var driver))
            driver.PlayAction(action, facing, duration, moving);
    }

    internal static void Effect(string action, Vector3 position, Vector2Int facing, float duration, float size = 1f, Transform follow = null)
    {
        var frames = Frames(action, facing);
        if (frames.Length == 0) return;
        var go = new GameObject(action);
        GameHistory.RegisterFx(go);
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sortingLayerName = "Units"; sr.sortingOrder = 2010;
        sr.sprite = frames[0];
        go.transform.position = position;
        go.transform.localScale = Vector3.one * size;
        ProtoFx.Host.StartCoroutine(EffectRoutine(sr, frames, Mathf.Max(.05f, duration), follow, position));
    }
    private static IEnumerator EffectRoutine(SpriteRenderer sr, Sprite[] frames, float duration, Transform follow, Vector3 origin)
    {
        Vector3 offset = follow != null ? origin - follow.position : Vector3.zero;
        float time = 0;
        while (sr != null && time < duration)
        {
            if (!GameHistory.IsPaused) time += Time.deltaTime;
            sr.sprite = frames[Mathf.Min(frames.Length - 1, (int)(time / duration * frames.Length))];
            if (follow != null) sr.transform.position = follow.position + offset;
            yield return null;
        }
        if (sr != null) UnityEngine.Object.Destroy(sr.gameObject);
    }
}
