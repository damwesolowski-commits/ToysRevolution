using System.Collections;
using UnityEngine;

public enum AttackResult
{
    None,       // nic się nie stało (np. martwy atakujący)
    Attacked,   // wykonano atak / strzał (także cios w powietrze)
    Stole       // zestaw złodziejski zabrał broń (pasek ładowania liczy się z czasu zestawu)
}

/// <summary>
/// Jedno miejsce, w którym każda broń wykonuje swój atak – używają go: rozkaz ataku gracza (PlayerMeleeAttack),
/// zachowanie wrogów (EnemyAI) i atak wskazany z plecaka (RangedShooter).
/// Kolejność: miotacz ognia → pocisk (proca, balony, dynamit, bazuka) → kradzież (zestaw złodziejski)
/// → karabin na wodę → zwykły cios.
/// </summary>
public static class WeaponAttacks
{
    /// <summary>Najbliższy z 8 kierunków (prosto / skos) dla wektora.</summary>
    public static Vector2Int Dir8(Vector2 v)
    {
        if (v.sqrMagnitude < 0.0001f) return Vector2Int.zero;
        int idx = Mathf.RoundToInt(Mathf.Atan2(v.y, v.x) * Mathf.Rad2Deg / 45f);
        idx = ((idx % 8) + 8) % 8;
        switch (idx)
        {
            case 0: return new Vector2Int(1, 0);
            case 1: return new Vector2Int(1, 1);
            case 2: return new Vector2Int(0, 1);
            case 3: return new Vector2Int(-1, 1);
            case 4: return new Vector2Int(-1, 0);
            case 5: return new Vector2Int(-1, -1);
            case 6: return new Vector2Int(0, -1);
            default: return new Vector2Int(1, -1);
        }
    }

    /// <summary>Czy pole b leży w linii prostej lub na skos od a, najwyżej maxTiles pól dalej.</summary>
    public static bool IsInLine(Vector2Int a, Vector2Int b, int maxTiles)
    {
        if (a == b) return false;
        int dx = Mathf.Abs(a.x - b.x), dy = Mathf.Abs(a.y - b.y);
        return (dx == 0 || dy == 0 || dx == dy) && Mathf.Max(dx, dy) <= maxTiles;
    }

    /// <summary>
    /// Czy z obecnego pola da się zaatakować cel (poza samym zasięgiem broni). Miotacz ognia wymaga,
    /// żeby cel stał w linii prostej lub na skos, najwyżej tyle pól, ile sięga ogień. Inne bronie – zawsze tak.
    /// </summary>
    public static bool CanAttackFromHere(Transform attacker, Transform target, UnitInventory inv)
    {
        if (attacker == null || target == null || inv == null) return true;
        var fx = attacker.GetComponent<UnitEffects>();
        if (fx != null && fx.HasPendingItem) return true;   // przedmiot używamy z sąsiedniego pola
        if (!inv.TryGetWeaponAbility(out FlameAbility flame)) return true;
        return IsInLine(Projectile.TileOf(attacker), Projectile.TileOf(target), flame.lengthTiles);
    }

    /// <summary>Atak na jednostkę (rozkaz ataku, AI).</summary>
    public static AttackResult AttackUnit(GameObject attacker, UnitInventory inv, Health target, int damage, bool swingAnimated = false, bool overheadImpact = false)
    {
        if (target == null) return AttackResult.None;
        return Attack(attacker, inv, target, Projectile.TileOf(target.transform), damage, swingAnimated, overheadImpact);
    }

    /// <summary>Atak na pole (wskazany z plecaka). Broń do walki wręcz uderza jednostkę stojącą na tym polu.</summary>
    public static AttackResult AttackTile(GameObject attacker, UnitInventory inv, Vector2Int tile, int damage, bool swingAnimated = false)
    {
        return Attack(attacker, inv, Projectile.FindVictimAt(attacker, tile), tile, damage, swingAnimated);
    }

    private static AttackResult Attack(GameObject attacker, UnitInventory inv, Health victim, Vector2Int tile, int damage, bool swingAnimated, bool overheadImpact = false)
    {
        if (attacker == null) return AttackResult.None;
        var self = attacker.GetComponent<Health>();
        if (self != null && self.CurrentHP <= 0) return AttackResult.None;   // martwy nie atakuje

        // 🧤 towarzysz złodziej (GDD) zabiera broń, ZANIM zostanie zaatakowany → ten atak idzie już gołymi rękami
        if (victim != null && EnemyAI.TryPreemptiveSteal(victim, attacker))
        {
            damage = BareHandDamage(attacker);
            swingAnimated = false;
        }

        // 🍫 przedmiot wskazany z plecaka (czekolada, farba, rozpuszczalnik) zamiast ciosu
        var itemFx = attacker.GetComponent<UnitEffects>();
        if (itemFx != null && itemFx.TryUsePendingItem(victim)) return AttackResult.Attacked;

        if (inv != null)
        {
            var action = ActionMotion55.WeaponAction(inv.EquippedWeapon);
            bool slingshot = action == ActionMotion55.SlingshotFire;
            if (!swingAnimated && action != null)
            {
                var facing = Dir8(TileCenter(tile) - attacker.transform.position);
                if (!slingshot)
                    ActionMotion55.Play(attacker, action, facing, 1.2f);
                else if (attacker.TryGetComponent<GridMoverAnimatorDriver>(out var driver))
                {
                    driver.FaceDirection(facing);
                    if (driver.BeginWeaponSwing(inv.EquippedWeapon, out _)) driver.ShowWeaponImpact();
                }
            }
            // 🔥 miotacz ognia: ogień w linii od strzelca w stronę wskazanego pola
            if (inv.TryGetWeaponAbility(out FlameAbility flame))
            {
                Vector2Int origin = Projectile.TileOf(attacker.transform);
                Vector2Int dir = Dir8(new Vector2(tile.x - origin.x, tile.y - origin.y));
                if (dir == Vector2Int.zero) return AttackResult.None;
                FlameAttack.Fire(attacker, origin, dir, damage, flame);
                return AttackResult.Attacked;
            }

            // 🎯 pocisk: proca, balony z wodą, dynamit, bazuka
            if (inv.TryGetWeaponAbility(out RangedAbility ranged))
            {
                Projectile.Launch(attacker, tile, damage, ranged, slingshot);
                return AttackResult.Attacked;
            }

            if (victim == null)
            {
                // cios w powietrze (pole wskazane z plecaka jest puste)
                if (!swingAnimated) CombatFx.Swing(attacker, TileCenter(tile), inv.EquippedWeapon != null ? inv.EquippedWeapon.icon : null);
                return AttackResult.Attacked;
            }

            // 🧤 zestaw złodziejski: zabiera broń zamiast bić
            if (inv.TryGetWeaponAbility(out ThiefAbility thief) && TrySteal(attacker, inv, victim, thief))
                return AttackResult.Stole;

            // 💧 karabin na wodę: spycha o 1 pole
            if (inv.TryGetWeaponAbility(out PushAbility push))
            {
                WaterPush.Apply(attacker, victim, damage, push);
                return AttackResult.Attacked;
            }
        }

        // zwykły cios (także gołymi rękami): zamach + obrażenia
        if (victim != null)
        {
            Sprite icon = inv != null && inv.EquippedWeapon != null ? inv.EquippedWeapon.icon : null;
            if (!swingAnimated) CombatFx.Swing(attacker, victim.transform.position, icon);
            HitReactionKind reaction = overheadImpact ? HitReactionKind.Overhead :
                inv == null || inv.EquippedWeapon == null ? HitReactionKind.Fist : HitReactionKind.Default;
            victim.TakeDamage(damage, attacker.transform, reaction);
        }
        return AttackResult.Attacked;
    }

    /// <summary>Obrażenia jednostki bez broni (pięści).</summary>
    private static int BareHandDamage(GameObject unit)
    {
        var pm = unit.GetComponent<PlayerMeleeAttack>();
        if (pm != null) return pm.damage;
        var ai = unit.GetComponent<EnemyAI>();
        return ai != null ? ai.bareDamage : 10;
    }

    private static Vector3 TileCenter(Vector2Int tile)
    {
        var tl = TileLogicManager.Instance;
        if (tl == null || tl.groundTilemap == null) return new Vector3(tile.x + 0.5f, tile.y + 0.5f, 0f);
        return tl.groundTilemap.GetCellCenterWorld(new Vector3Int(tile.x, tile.y, 0));
    }

    // ==================================================================
    //  Zestaw złodziejski
    // ==================================================================

    /// <summary>Zabiera broń ofierze. False = nie ma czego ukraść (brak broni albo ofiara też ma zestaw złodziejski).</summary>
    private static bool TrySteal(GameObject attacker, UnitInventory thiefInv, Health victim, ThiefAbility thief)
    {
        var victimInv = victim.GetComponent<UnitInventory>();
        if (victimInv == null || victimInv.EquippedWeapon == null) return false;
        if (victimInv.HasWeaponAbility<ThiefAbility>()) return false;
        return StealCore(attacker, thiefInv, victim, victimInv, thief.stealFxPrefab, thief.stealFxLifetime);
    }

    /// <summary>
    /// Towarzysz złodziej (GDD): zabiera broń gołymi rękami, bez zestawu złodziejskiego.
    /// False = nie ma czego ukraść.
    /// </summary>
    public static bool StealBareHanded(GameObject thiefUnit, UnitInventory thiefInv, Health victim)
    {
        if (thiefUnit == null || thiefInv == null || victim == null) return false;
        var victimInv = victim.GetComponent<UnitInventory>();
        if (victimInv == null || victimInv.EquippedWeapon == null) return false;
        return StealCore(thiefUnit, thiefInv, victim, victimInv, null, 1f);
    }

    /// <summary>Przeniesienie broni z ofiary na złodzieja, efekt i skutki dla ofiary (wspólne dla obu rodzajów kradzieży).</summary>
    private static bool StealCore(GameObject attacker, UnitInventory thiefInv, Health victim, UnitInventory victimInv,
        GameObject fxPrefab, float fxLifetime)
    {
        WeaponConfig loot = victimInv.EquippedWeapon;

        // czy ofiara wisi teraz w powietrzu na Jetpacku (po kradzieży spadnie)
        var jet = victim.GetComponent<JetpackFlyer>();
        bool wasFlying = jet != null && jet.IsFlying;

        victimInv.ClearWeapon();
        thiefInv.EquipWeapon(loot);   // ukradziona broń zastępuje to, co złodziej miał (np. zestaw złodziejski)
        Debug.Log($"[Thief] {attacker.name} zabiera broń '{loot.displayName}' jednostce {victim.name}");

        // efekt
        if (fxPrefab != null)
        {
            var fx = Object.Instantiate(fxPrefab, victim.transform.position, Quaternion.identity);
            GameHistory.RegisterFx(fx);
            Object.Destroy(fx, Mathf.Max(0.05f, fxLifetime));
        }
        else if (loot.icon != null)
        {
            ProtoFx.Host.StartCoroutine(FlyIcon(loot.icon, victim.transform.position, attacker.transform));
        }

        // ofiara bez broni na polu, na którym trzymała ją tylko broń (Jetpack nad przepaścią, dętka na wodzie)
        // → pole zaczyna działać normalnie
        var tl = TileLogicManager.Instance;
        var gm = victim.GetComponent<GridMover>();
        if (tl != null && tl.groundTilemap != null && gm != null && !gm.IsMoving())
        {
            Vector3 w = victim.transform.position;
            var d = tl.GetCellDataAt(w);
            bool deadlyHere = d != null && ((d.isDeadly && !d.isSpike) || tl.IsWaterTile(Projectile.TileOf(victim.transform)));
            if (wasFlying || deadlyHere)
            {
                if (gm.moverType == GridMover.GridMoverType.Player) tl.HandlePlayerOnTile(victim.gameObject);
                else tl.HandleUnitOnTile(victim.gameObject);
            }
        }

        // okradziony towarzysz traktuje kradzież jak atak (pacyfista, cwaniak)
        EnemyAI.NotifyRobbed(victim.gameObject, attacker);
        return true;
    }

    /// <summary>Prototyp: ikona ukradzionej broni leci od ofiary do złodzieja.</summary>
    private static IEnumerator FlyIcon(Sprite icon, Vector3 from, Transform to)
    {
        float size = Mathf.Max(icon.bounds.size.x, icon.bounds.size.y);
        float scale = size > 0.001f ? 0.5f / size : 1f;
        var sr = ProtoFx.Make("StolenWeapon", icon, from, Vector3.one * scale, Color.white, 2010);
        var go = sr.gameObject;

        float t = 0f, dur = 0.45f;
        while (t < dur && go != null)
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / dur);
            Vector3 target = to != null ? to.position : from;
            go.transform.position = Vector3.Lerp(from, target, k) + new Vector3(0f, Mathf.Sin(k * Mathf.PI) * 0.5f, 0f);
            go.transform.Rotate(0f, 0f, 360f * Time.deltaTime);
            yield return null;
        }
        if (go != null) Object.Destroy(go);
    }
}
