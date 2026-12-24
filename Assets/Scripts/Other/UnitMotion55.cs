using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Arkusze renderowane z góry. Jedna pętla to dwa kroki na jednostkę drogi.</summary>
internal static class UnitMotion55
{
    private static readonly string[] Directions = { "S", "SE", "E", "NE", "N", "NW", "W", "SW" };
    private static readonly string[] Enemies = Enum.GetNames(typeof(EnemyType));
    private static readonly Dictionary<(string, int), Sprite[]> Sheets = new();
    private const int Idle = -1;
    private const int FrameCount = 18;
    private const int EnemyGearStanceFrameCount = 3;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetCache() => Sheets.Clear();

    public static Sprite Frame(EnemyAI enemy, WeaponConfig weapon, Vector2Int facing, bool walking, float phase,
        out Sprite shadow, float idleSeconds = 0f, bool allowWeaponIdle = true)
    {
        int direction = DirectionIndex(facing);
        int step = walking ? Mathf.Min((int)(phase * FrameCount), FrameCount - 1) : -1;
        // Jeden wiersz na kierunek, najpierw gracz, potem marsz. Kolumna 0 to postój.
        if (!Sheets.TryGetValue(("ContactShadows55", Idle), out var shadows))
        {
            shadows = LoadFrames("UnitMotion55/ContactShadows55", 2 * Directions.Length * (FrameCount + 1));
            Sheets[("ContactShadows55", Idle)] = shadows;
        }
        int row = direction + (enemy == null ? 0 : Directions.Length);
        bool customSprite = enemy == null && weapon != null && weapon.holderSpriteOverride != null;
        shadow = shadows.Length == 0 ? null : shadows[row * (FrameCount + 1) + (customSprite ? 0 : step + 1)];

        if (enemy != null && enemy.colorByType && enemy.hatSprite == null && (walking || allowWeaponIdle))
        {
            var armed = EnemyGearFrames(enemy.type, weapon, direction);
            if (armed.Length != 0)
            {
                int stance = Mathf.RoundToInt(Mathf.PingPong(idleSeconds * 1.5f, EnemyGearStanceFrameCount - 1));
                return armed[walking ? step : FrameCount + stance];
            }
        }

        if (allowWeaponIdle && !walking && enemy == null)
        {
            var stance = WeaponIdleFrames(weapon, facing);
            if (stance.Length != 0)
            {
                int breath = Mathf.RoundToInt(Mathf.PingPong(idleSeconds * 2f, WeaponStanceFrameCount - 1));
                return stance[breath];
            }
        }

        string walkVariant = walking && enemy == null && weapon != null ? WeaponArtName(weapon) : null;
        if (walkVariant is "RunningShoes" or "WaterBalloons" or "WaterRifle" or "Slingshot" or "Bazooka" or "Flamethrower" or "Jetpack" or "Tube" or "Stilts" or "Camouflage" or "Builder" or "Cook" or "Lightsaber" or "TNT" or "Dynamite" or "Armor" or "SpikedFlail" or "ThievesSet")
        {
            string walkPath = "WeaponWalk/" + walkVariant;
            var key = (walkPath, direction);
            if (!Sheets.TryGetValue(key, out var equippedWalk))
            {
                equippedWalk = LoadFrames("UnitMotion55/" + walkPath + "/" + Directions[direction], FrameCount, optional: true);
                Sheets[key] = equippedWalk;
            }
            if (equippedWalk.Length != 0) return equippedWalk[step];
        }

        if (customSprite)
            return weapon.holderSpriteOverride;

        bool pickaxe = weapon != null && weapon.HasAbility<PickaxeAbility>();
        string skin;
        if (enemy != null)
        {
            // Zachowaj ręcznie ustawione grafiki i osobne nakrycia głowy.
            if (!enemy.colorByType || enemy.hatSprite != null) return null;
            skin = Enemies[(int)enemy.type];
            if (pickaxe)
                skin = "EnemyPickaxe/" + skin;
        }
        else
        {
            skin = pickaxe ? "Gracz" : "Unarmed";
        }

        bool armedIdle = !walking && enemy != null && pickaxe;
        const int StanceFrameCount = 3;
        int sheet = walking ? direction : Idle;
        if (!Sheets.TryGetValue((skin, sheet), out var frames))
        {
            string path = "UnitMotion55/" + skin + "/" + (walking ? Directions[direction] : "Idle");
            frames = LoadFrames(path, walking ? FrameCount : Directions.Length * (armedIdle ? StanceFrameCount : 1));
            Sheets[(skin, sheet)] = frames;
        }
        if (frames.Length == 0) return null;
        if (armedIdle)
        {
            int stance = Mathf.RoundToInt(Mathf.PingPong(Time.time * 1.5f, StanceFrameCount - 1));
            return frames[direction * StanceFrameCount + stance];
        }
        return frames[walking ? step : direction];
    }

    public const int IdleGestureFrameCount = 12;

    public static Sprite[] IdleGestureFrames(string gesture, bool pickaxe, Vector2Int facing)
    {
        int direction = DirectionIndex(facing);
        string variant = pickaxe ? "Pickaxe" : "Unarmed";
        string path = "IdleGestures/" + variant + "/" + gesture;
        var key = (path, direction);
        if (!Sheets.TryGetValue(key, out var frames))
        {
            frames = LoadFrames("UnitMotion55/" + path + "/" + Directions[direction], IdleGestureFrameCount);
            Sheets[key] = frames;
        }
        return frames;
    }

    public static Sprite[] EnemyIdleGestureFrames(EnemyType type, string gesture, Vector2Int facing)
    {
        int direction = DirectionIndex(facing);
        string path = "EnemyIdleGestures/" + type + "/" + gesture;
        var key = (path, direction);
        if (!Sheets.TryGetValue(key, out var frames))
        {
            frames = LoadFrames("UnitMotion55/" + path + "/" + Directions[direction], IdleGestureFrameCount);
            Sheets[key] = frames;
        }
        return frames;
    }

    public const int PickaxePickupFrameCount = 36;

    public static Sprite[] PickaxePickupFrames(Vector2Int facing)
    {
        int direction = DirectionIndex(facing);
        var key = ("PickaxePickup", direction);
        if (!Sheets.TryGetValue(key, out var frames))
        {
            frames = LoadFrames("UnitMotion55/PickaxePickup/" + Directions[direction], PickaxePickupFrameCount);
            Sheets[key] = frames;
        }
        return frames;
    }

    public const int WeaponPickupFrameCount = 20;
    public const int WeaponPickupContactFrame = 5;
    public const float WeaponPickupDuration = 2f;

    public static Sprite[] WeaponPickupFrames(WeaponConfig weapon, Vector2Int facing)
    {
        if (weapon == null) return Array.Empty<Sprite>();
        if (weapon.HasAbility<PickaxeAbility>()) return PickaxePickupFrames(facing);

        string name = WeaponArtName(weapon);
        if (name == null) return Array.Empty<Sprite>();
        int direction = DirectionIndex(facing);
        string path = "WeaponPickup/" + name;
        var key = (path, direction);
        if (!Sheets.TryGetValue(key, out var frames))
        {
            frames = LoadFrames("UnitMotion55/" + path + "/" + Directions[direction], WeaponPickupFrameCount, optional: true);
            Sheets[key] = frames;
        }
        return frames;
    }

    public const int WeaponStanceFrameCount = 4;
    public const int WeaponGestureFrameCount = 8;

    public static Sprite[] WeaponIdleFrames(WeaponConfig weapon, Vector2Int facing)
    {
        if (weapon == null || weapon.HasAbility<PickaxeAbility>()) return Array.Empty<Sprite>();
        string name = WeaponArtName(weapon);
        if (name == null) return Array.Empty<Sprite>();
        int direction = DirectionIndex(facing);
        string path = "WeaponIdle/" + name;
        var key = (path, direction);
        if (!Sheets.TryGetValue(key, out var frames))
        {
            frames = LoadFrames("UnitMotion55/" + path + "/" + Directions[direction],
                WeaponStanceFrameCount + 2 * WeaponGestureFrameCount, optional: true);
            Sheets[key] = frames;
        }
        return frames;
    }

    public const int EquippedImpactFrame = 7;
    private const int EquippedAttackFrameCount = 12;
    public const float EquippedRecoverySeconds = 0.26f;

    public static float EquippedWindupSeconds(WeaponConfig weapon) => WeaponArtName(weapon) switch
    {
        "Builder" or "SpikedFlail" => 0.44f,
        "Armor" or "Stilts" or "Tube" => 0.37f,
        "Camouflage" or "Jetpack" or "ThievesSet" => 0.27f,
        _ => 0.33f
    };

    private static bool HasEquippedAttackArt(string variant) => variant is
        "Armor" or "Builder" or "Camouflage" or "Cook" or "Jetpack" or "Lightsaber" or
        "RunningShoes" or "SpikedFlail" or "ThievesSet" or "Tube" or "Stilts";

    public static bool HasEquippedAttackArt(WeaponConfig weapon) =>
        weapon != null && (ActionMotion55.WeaponAction(weapon) != null || HasEquippedAttackArt(WeaponArtName(weapon)));

    public static Sprite[] EquippedAttackFrames(WeaponConfig weapon, Vector2Int facing)
    {
        if (!HasEquippedAttackArt(weapon)) return Array.Empty<Sprite>();
        int direction = DirectionIndex(facing);
        string path = "WeaponAttack/" + WeaponArtName(weapon);
        var key = (path, direction);
        if (!Sheets.TryGetValue(key, out var frames))
        {
            frames = LoadFrames("UnitMotion55/" + path + "/" + Directions[direction], EquippedAttackFrameCount);
            Sheets[key] = frames;
        }
        return frames;
    }

    internal static bool HasEnemyGear(EnemyType enemy, WeaponConfig weapon, Vector2Int facing) =>
        EnemyGearFrames(enemy, weapon, DirectionIndex(facing)).Length != 0;

    private static Sprite[] EnemyGearFrames(EnemyType enemy, WeaponConfig weapon, int direction)
    {
        if (weapon == null || weapon.HasAbility<PickaxeAbility>()) return Array.Empty<Sprite>();
        string variant = WeaponArtName(weapon);
        if (variant == null) return Array.Empty<Sprite>();

        string path = "EnemyGear/" + enemy + "/" + variant;
        var key = (path, direction);
        if (!Sheets.TryGetValue(key, out var frames))
        {
            frames = LoadFrames("UnitMotion55/" + path + "/" + Directions[direction],
                FrameCount + EnemyGearStanceFrameCount, optional: true);
            Sheets[key] = frames;
        }
        return frames;
    }

    private static string WeaponArtName(WeaponConfig weapon)
    {
        const string prefix = "Weapon_";
        return !string.IsNullOrEmpty(weapon.id) && weapon.id.StartsWith(prefix, StringComparison.Ordinal)
            ? weapon.id.Substring(prefix.Length)
            : null;
    }

    private const int PickaxeSwing = -2;
    public const int PickaxeImpactFrame = 16;
    public const float PickaxeWindupSeconds = 0.56f;
    public const float PickaxeRecoverySeconds = 0.20f;
    public const int PickaxeLastFrame = 24;

    public static Sprite[] PickaxeFrames(EnemyAI enemy, Vector2Int facing)
    {
        if (enemy != null && (!enemy.colorByType || enemy.hatSprite != null))
            return Array.Empty<Sprite>();

        int direction = DirectionIndex(facing);
        string path = enemy == null
            ? "PickaxeSwing/"
            : "EnemyPickaxe/" + Enemies[(int)enemy.type] + "/Swing/";
        var key = (path, PickaxeSwing - direction);
        if (!Sheets.TryGetValue(key, out var frames))
        {
            frames = LoadFrames("UnitMotion55/" + path + Directions[direction], PickaxeLastFrame + 1);
            Sheets[key] = frames;
        }
        return frames;
    }

    public const int FistImpactFrame = 7;
    public const float FistWindupSeconds = 0.24f;
    public const float FistRecoverySeconds = 0.17f;

    public static Sprite[] FistFrames(EnemyAI enemy, Vector2Int facing)
    {
        string skin = enemy != null ? enemy.type.ToString() : "Unarmed";
        int direction = DirectionIndex(facing);
        var key = ("Fist/" + skin, direction);
        if (!Sheets.TryGetValue(key, out var frames))
        {
            frames = LoadFrames("UnitMotion55/Fist/" + skin + "/" + Directions[direction], 12);
            Sheets[key] = frames;
        }
        return frames;
    }

    public const int OverheadImpactFrame = 9;
    public const float OverheadWindupSeconds = 0.41f;
    public const float OverheadRecoverySeconds = 0.24f;

    public static Sprite[] OverheadFrames(EnemyAI enemy, Vector2Int facing)
    {
        string skin = enemy != null ? enemy.type.ToString() : "Unarmed";
        int direction = DirectionIndex(facing);
        var key = ("OverheadFist/" + skin, direction);
        if (!Sheets.TryGetValue(key, out var frames))
        {
            frames = LoadFrames("UnitMotion55/OverheadFist/" + skin + "/" + Directions[direction], 15);
            Sheets[key] = frames;
        }
        return frames;
    }

    public const int HeadReactionFrameCount = 6;

    public static Sprite[] HeadReactionFrames(EnemyAI enemy, WeaponConfig weapon, Vector2Int facing, bool overheadImpact, out int firstFrame)
    {
        int heading = DirectionIndex(facing);
        string armed = ArmedEnemyReactionPath(enemy, weapon);
        if (armed != null)
        {
            firstFrame = overheadImpact ? HeadReactionFrameCount : 0;
            return ReactionFrames(armed + "/Head/" + Directions[heading], 2 * HeadReactionFrameCount);
        }

        firstFrame = heading * HeadReactionFrameCount;
        string skin = ReactionSkin(enemy, weapon);
        if (skin == null) return Array.Empty<Sprite>();
        string path = (overheadImpact ? "HeadNod/" : "HeadReaction/") + skin;
        return ReactionFrames(path, HeadReactionFrameCount * Directions.Length);
    }

    public const int DirectedReactionFrameCount = 4;

    public static Sprite[] DirectedReactionFrames(EnemyAI enemy, WeaponConfig weapon, Vector2Int facing,
        Vector2Int push, out int firstFrame, out bool mirrored)
    {
        int heading = DirectionIndex(facing);
        int relative = (DirectionIndex(push) - heading) & 7;
        string armed = ArmedEnemyReactionPath(enemy, weapon);
        if (armed != null)
        {
            // Mirroring would move the pickaxe to the other hand.
            mirrored = false;
            firstFrame = relative * DirectedReactionFrameCount;
            return ReactionFrames(armed + "/Directed/" + Directions[heading],
                DirectedReactionFrameCount * Directions.Length);
        }

        // Lustro zachowuje geometrię i kierunek ciosu w zachodnich widokach.
        mirrored = heading > 4;
        if (mirrored)
        {
            heading = 8 - heading;
            relative = (-relative) & 7;
        }
        firstFrame = relative * DirectedReactionFrameCount;
        string skin = ReactionSkin(enemy, weapon);
        if (skin == null) return Array.Empty<Sprite>();
        string path = "DirectedHead/" + skin + "/" + Directions[heading];
        return ReactionFrames(path, DirectedReactionFrameCount * Directions.Length);
    }

    private static string ArmedEnemyReactionPath(EnemyAI enemy, WeaponConfig weapon) =>
        enemy != null && enemy.colorByType && enemy.hatSprite == null &&
        weapon != null && weapon.HasAbility<PickaxeAbility>()
            ? "EnemyPickaxeHit/" + Enemies[(int)enemy.type]
            : null;

    private static Sprite[] ReactionFrames(string path, int count)
    {
        var key = (path, Idle);
        if (!Sheets.TryGetValue(key, out var frames))
        {
            frames = LoadFrames("UnitMotion55/" + path, count);
            Sheets[key] = frames;
        }
        return frames;
    }

    private static string ReactionSkin(EnemyAI enemy, WeaponConfig weapon)
    {
        if (enemy != null) return enemy.colorByType && enemy.hatSprite == null ? enemy.type.ToString() : null;
        if (weapon != null && weapon.holderSpriteOverride != null) return null;
        return weapon != null && weapon.HasAbility<PickaxeAbility>() ? "Gracz" : "Unarmed";
    }

    public const int ToyFallFrameCount = 18;
    public const int ToyHeadFadeFrameCount = 12;

    public static Sprite[] DeathFrames(string skin)
    {
        var key = ("Death/" + skin, Idle);
        if (!Sheets.TryGetValue(key, out var frames))
        {
            frames = LoadFrames("UnitMotion55/Death/" + skin, ToyFallFrameCount + ToyHeadFadeFrameCount);
            Sheets[key] = frames;
        }
        return frames;
    }

    public static Sprite RemainsFrame(string skin)
    {
        var frames = DeathFrames(skin);
        return frames.Length == 0 ? null : frames[frames.Length - 1];
    }

    private static int DirectionIndex(Vector2Int facing) =>
        Mathf.RoundToInt(Mathf.Atan2(facing.x, -facing.y) * (4f / Mathf.PI)) & 7;

    public static Sprite[] CollectiblePickupFrames(string clip, int count)
    {
        string path = clip + "Pickup";
        var key = (path, Idle);
        if (!Sheets.TryGetValue(key, out var frames))
        {
            frames = LoadFrames("UnitMotion55/" + path, count, optional: true);
            Sheets[key] = frames;
        }
        return frames;
    }

    public static Sprite[] CollectibleReturnFrames(string clip, Vector2Int facing, int count)
    {
        int direction = DirectionIndex(facing);
        if (direction == 0) return Array.Empty<Sprite>();

        string path = clip + "Return";
        var key = (path, direction);
        if (!Sheets.TryGetValue(key, out var frames))
        {
            frames = LoadFrames("UnitMotion55/" + path + "/" + Directions[direction], count);
            Sheets[key] = frames;
        }
        return frames;
    }

    public static Sprite[] MapVictoryFrames(Vector2Int facing)
    {
        int direction = DirectionIndex(facing);
        var key = ("Victory", direction);
        if (Sheets.TryGetValue(key, out var cached)) return cached;
        var celebration = LoadFrames("UnitMotion55/Victory/Celebration", 195);
        var turn = LoadFrames("UnitMotion55/Victory/Turn/" + Directions[direction], 14);
        if (celebration.Length == 0 || turn.Length == 0) return Array.Empty<Sprite>();

        // The final turn frame is the same south-facing pose as celebration frame zero.
        int turnLength = direction == 0 ? 0 : turn.Length - 1;
        var frames = new Sprite[turnLength + celebration.Length];
        Array.Copy(turn, frames, turnLength);
        Array.Copy(celebration, 0, frames, turnLength, celebration.Length);
        Sheets[key] = frames;
        return frames;
    }

    private static Sprite[] LoadFrames(string path, int expected, bool optional = false)
    {
        var frames = Resources.LoadAll<Sprite>(path);
        if (frames.Length != expected)
        {
            if (!optional || frames.Length != 0)
                Debug.LogError($"Brak klatek w {path}. Oczekiwano {expected}, wczytano {frames.Length}.");
            return Array.Empty<Sprite>();
        }
        // Kolejność podobiektów zwracanych przez Resources nie jest gwarantowana.
        Array.Sort(frames, (a, b) => string.CompareOrdinal(a.name, b.name));
        return frames;
    }
}

/// <summary>Plays short idle gestures between stretches of ordinary idle.</summary>
internal sealed class IdleGestures55
{
    private static readonly (string Name, float Duration)[] Gestures =
    {
        ("Yawn", 1.52f),
        ("Scratch", 1.55f),
        ("Look", 1.26f),
        ("Wave", 1.72f),
        ("Nose", 1.23f),
        ("Foot", 1.32f),
    };

    private static readonly (string Name, float Duration)[] PickaxeGestures =
    {
        ("Inspect", 1.50f),
        ("DustOff", 1.38f),
        ("RestOnPickaxe", 1.83f),
    };

    private static readonly (string Name, float Duration)[] WeaponGestures =
    {
        ("Look", 1.26f),
        ("Inspect", 1.54f),
    };

    private static readonly (string Name, float Duration)[] EnemyGestures =
    {
        ("Scan", 2.40f),
        ("CheckFeet", 1.43f),
    };

    private readonly System.Random random = new();

    public IdleGestures55(bool isEnemy) => IsEnemy = isEnemy;

    public bool IsEnemy { get; }
    private int lastGesture = -1;
    private float nextGestureAt = -1f;
    private float start;
    private float duration;
    private Sprite[] frames;
    private int firstFrame;
    private int frameCount;
    private Vector2Int facing;
    private WeaponConfig weapon;
    private EnemyType? enemyType;

    public void Reset()
    {
        frames = null;
        nextGestureAt = -1f;
    }

    public Sprite Frame(bool canGesture, WeaponConfig equipped, Vector2Int direction, float now, EnemyType? appearance)
    {
        // Unarmed gestures must not hide equipped gear during a pause.
        if (appearance.HasValue && equipped != null &&
            (equipped.HasAbility<PickaxeAbility>() || UnitMotion55.HasEnemyGear(appearance.Value, equipped, direction)))
            canGesture = false;

        if (!canGesture || direction != facing || equipped != weapon || appearance != enemyType)
        {
            Reset();
            facing = direction;
            weapon = equipped;
            enemyType = appearance;
            if (!canGesture) return null;
        }

        if (nextGestureAt < 0f)
            Wait(now);

        if (frames == null && now >= nextGestureAt)
        {
            bool pickaxe = equipped != null && equipped.HasAbility<PickaxeAbility>();
            var armedFrames = appearance.HasValue ? null : UnitMotion55.WeaponIdleFrames(equipped, direction);
            bool armed = armedFrames != null && armedFrames.Length != 0;
            var main = appearance.HasValue ? EnemyGestures : armed ? WeaponGestures : Gestures;
            int available = main.Length + (!appearance.HasValue && pickaxe ? PickaxeGestures.Length : 0);
            bool excludeLast = lastGesture >= 0 && lastGesture < available;
            int index = random.Next(available - (excludeLast ? 1 : 0));
            if (excludeLast && index >= lastGesture)
                index++;

            lastGesture = index;
            var gesture = index < main.Length ? main[index] : PickaxeGestures[index - main.Length];
            frames = armed ? armedFrames : appearance.HasValue
                ? UnitMotion55.EnemyIdleGestureFrames(appearance.Value, gesture.Name, direction)
                : UnitMotion55.IdleGestureFrames(gesture.Name, pickaxe, direction);
            firstFrame = armed ? UnitMotion55.WeaponStanceFrameCount + index * UnitMotion55.WeaponGestureFrameCount : 0;
            frameCount = armed ? UnitMotion55.WeaponGestureFrameCount : frames.Length;
            start = now;
            duration = gesture.Duration;
            if (frames.Length == 0)
            {
                frames = null;
                Wait(now);
            }
        }

        if (frames == null) return null;

        float progress = (now - start) / duration;
        if (progress < 1f)
            return frames[firstFrame + (int)(Mathf.Max(0f, progress) * frameCount)];

        frames = null;
        Wait(now);
        return null;
    }

    private void Wait(float now)
    {
        float min = IsEnemy ? 5f : 4f;
        nextGestureAt = now + min + (float)random.NextDouble() * (IsEnemy ? 5f : 4f);
    }
}
