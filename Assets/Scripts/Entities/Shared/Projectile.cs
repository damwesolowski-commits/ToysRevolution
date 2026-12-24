using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Pocisk broni dystansowej (proca, balony z wodą, dynamit, bazuka). Leci prosto na pole celu, nic go nie blokuje.
/// Po dolocie, zależnie od ustawień RangedAbility:
///  - zwykły pocisk: rani jednostkę stojącą na polu (inaczej pudło), trafiona zatrzymuje się na chwilę,
///  - pushOnHit (balony): rani i spycha jednostkę o 1 pole w kierunku lotu albo przesuwa skrzynię,
///  - explodeAfterSeconds (dynamit): leży na polu, po czasie wybucha na 3x3 pola.
/// Wygląd: prefaby z RangedAbility, a gdy puste – prototyp rysowany kodem (prototypeLook).
/// </summary>
public static class Projectile
{
    /// <summary>Pole, na którym jednostka fizycznie jest teraz.</summary>
    public static Vector2Int TileOf(Transform t)
    {
        var tl = TileLogicManager.Instance;
        if (t == null || tl == null || tl.groundTilemap == null) return Vector2Int.zero;
        return (Vector2Int)tl.groundTilemap.WorldToCell(t.position);
    }

    public static void Launch(GameObject shooter, Vector2Int targetTile, int damage, RangedAbility ability,
        bool slingshot = false)
    {
        var tl = TileLogicManager.Instance;
        if (tl == null || tl.groundTilemap == null || shooter == null || ability == null) return;
        var sh = shooter.GetComponent<Health>();
        if (sh != null && sh.CurrentHP <= 0) return;   // martwy nie strzela

        Vector3 from = shooter.transform.position;
        Vector3 to = tl.groundTilemap.GetCellCenterWorld(new Vector3Int(targetTile.x, targetTile.y, 0));
        Vector2Int origin = TileOf(shooter.transform);
        Vector2Int dir = WeaponAttacks.Dir8(new Vector2(targetTile.x - origin.x, targetTile.y - origin.y));

        ProtoFx.Host.StartCoroutine(Fly(new FlyState
        {
            shooter = shooter, from = from, to = to, targetTile = targetTile, dir = dir, damage = damage, ab = ability,
            slingshot = slingshot
        }));
    }

    /// <summary>Dane i postęp lecącego pocisku („Cofnij” wznawia lot od zapisanego miejsca).</summary>
    private class FlyState
    {
        public GameObject shooter;
        public Vector3 from, to;
        public Vector2Int targetTile, dir;
        public int damage;
        public RangedAbility ab;
        public bool slingshot;
        public float t;              // czas lotu do tej pory
    }

    /// <summary>Dane i postęp palącego się lontu dynamitu.</summary>
    private class FuseState
    {
        public GameObject shooter;
        public Vector2Int tile;
        public Vector3 at;
        public int damage;
        public RangedAbility ab;
        public float t;              // ile lont już się pali
    }

    private static IEnumerator Fly(FlyState s)
    {
        // lot zgłaszamy do GameHistory – po „Cofnij” pocisk leci dalej od zapisanego miejsca
        var handle = GameHistory.BeginEffect(s, o => Fly((FlyState)o));

        GameObject shooter = s.shooter;
        Vector3 from = s.from, to = s.to;
        Vector2Int targetTile = s.targetTile, dir = s.dir;
        int damage = s.damage;
        RangedAbility ab = s.ab;

        float distance = Vector2.Distance(from, to);
        float duration = Mathf.Max(0.05f, distance * ab.secondsPerTile);
        float arc = distance * ab.arcHeightPerTile;

        // --- wygląd ---
        bool custom = ab.projectilePrefab != null;
        var look = ab.prototypeLook;
        GameObject proj, shadow = null;
        if (custom)
        {
            proj = Object.Instantiate(ab.projectilePrefab, from, Quaternion.identity);
            GameHistory.RegisterFx(proj);
        }
        else proj = MakePrototype(ab, from, out shadow, s.slingshot);

        Vector3 muzzle = s.slingshot ? (Vector3)ActionMotion55.SlingshotMuzzle(dir) : Vector3.zero;
        if (s.slingshot && s.t <= 0f && proj != null)
        {
            proj.transform.position = from + muzzle;
            yield return null;
        }

        bool faceDirection = custom ? ab.rotateToDirection : look == RangedAbility.ProtoLook.Rocket;
        bool spin = !s.slingshot && !custom && look != RangedAbility.ProtoLook.Rocket && look != RangedAbility.ProtoLook.Balloon;
        float spinSpeed = look == RangedAbility.ProtoLook.Dynamite ? 720f : 540f;
        bool smokeTrail = !custom && look == RangedAbility.ProtoLook.Rocket;
        float trailTimer = 0f;

        if (faceDirection && proj != null)
        {
            Vector3 d0 = to - from;
            if (d0.sqrMagnitude > 0.0001f)
                proj.transform.rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(d0.y, d0.x) * Mathf.Rad2Deg);
        }

        // --- lot ---
        float t = s.t;
        Vector3 prev = from;
        while (t < duration)
        {
            t += Time.deltaTime;
            s.t = t;
            float k = Mathf.Clamp01(t / duration);
            Vector3 ground = Vector3.Lerp(from, to, k);
            float h = Mathf.Sin(k * Mathf.PI) * arc;
            Vector3 pos = ground + new Vector3(0f, h, 0f) + muzzle * (1f - k);

            if (proj != null)
            {
                proj.transform.position = pos;
                if (faceDirection)
                {
                    Vector3 d = pos - prev;
                    if (d.sqrMagnitude > 0.000001f)
                        proj.transform.rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
                }
                else if (spin)
                    proj.transform.Rotate(0f, 0f, spinSpeed * Time.deltaTime);
            }

            if (shadow != null)
            {
                shadow.transform.position = ground + new Vector3(0f, -0.08f, 0f);
                float lift = arc > 0.01f ? h / arc : 0f;
                shadow.transform.localScale = new Vector3(0.18f, 0.07f, 1f) * Mathf.Lerp(1f, 0.6f, lift);
            }

            if (smokeTrail)
            {
                trailTimer -= Time.deltaTime;
                if (trailTimer <= 0f)
                {
                    trailTimer = 0.04f;
                    ProtoFx.Puff(pos, new Color(0.75f, 0.75f, 0.75f, 0.7f), 0.12f, Random.insideUnitCircle * 0.2f, 0.5f, 2.2f, 1998);
                    ProtoFx.Puff(pos, new Color(1f, 0.6f, 0.1f), 0.1f, Random.insideUnitCircle * 0.15f, 0.2f, 0.4f, 1999);
                }
            }

            prev = pos;
            yield return null;
        }

        GameHistory.EndEffect(handle);
        if (proj != null) Object.Destroy(proj);
        if (shadow != null) Object.Destroy(shadow);

        // --- po dolocie ---
        if (ab.explodeAfterSeconds > 0f)
        {
            // dynamit: leży na polu i wybucha po czasie
            ProtoFx.Host.StartCoroutine(Fuse(new FuseState
            {
                shooter = shooter, tile = targetTile, at = to, damage = damage, ab = ab
            }));
            yield break;
        }

        Transform attacker = shooter != null ? shooter.transform : ProtoFx.Host.transform;
        if (ab.pushOnHit) HitAndPush(shooter, attacker, targetTile, dir, damage, ab);
        else Hit(shooter, attacker, targetTile, damage, ab);

        Impact(to, ab);
    }

    // ==================================================================
    //  Trafienie
    // ==================================================================

    /// <summary>Jednostka stojąca na polu (albo właśnie na nie wchodząca), poza atakującym. Null = nikogo.</summary>
    public static Health FindVictimAt(GameObject attacker, Vector2Int tile)
    {
        var tl = TileLogicManager.Instance;
        if (tl == null || tl.groundTilemap == null) return null;
        Vector3 center = tl.groundTilemap.GetCellCenterWorld(new Vector3Int(tile.x, tile.y, 0));

        Health victim = null;
        float bestDist = float.MaxValue;
        foreach (var h in FindVictimsAt(attacker, tile))
        {
            float d = Vector2.Distance(h.transform.position, center);
            if (d < bestDist) { bestDist = d; victim = h; }
        }
        return victim;
    }

    /// <summary>Wszystkie żywe jednostki na polu (albo właśnie na nie wchodzące), poza wskazaną.</summary>
    public static List<Health> FindVictimsAt(GameObject exclude, Vector2Int tile)
    {
        var result = new List<Health>();
        var tl = TileLogicManager.Instance;
        if (tl == null || tl.groundTilemap == null) return result;
        Vector3 center = tl.groundTilemap.GetCellCenterWorld(new Vector3Int(tile.x, tile.y, 0));

        foreach (var h in Object.FindObjectsByType<Health>(FindObjectsSortMode.None))
        {
            if (h == null || h.CurrentHP <= 0) continue;
            if (exclude != null && h.gameObject == exclude) continue;

            var gm = h.GetComponent<GridMover>();
            bool onTile = gm != null && (gm.GetCurrentTile() == tile || gm.GetEnteringOrCurrentTile() == tile);
            if (onTile || Vector2.Distance(h.transform.position, center) < 0.5f)
                result.Add(h);
        }
        return result;
    }

    /// <summary>Zwykły pocisk: rani jednostkę stojącą na polu w chwili dolotu.</summary>
    private static void Hit(GameObject shooter, Transform attacker, Vector2Int tile, int damage, RangedAbility ab)
    {
        var victim = FindVictimAt(shooter, tile);
        if (victim == null) return;   // pudło

        victim.TakeDamage(damage, attacker, isRanged: true);
        if (victim != null && victim.CurrentHP > 0)
            HitReaction(victim, ab.hitStopSeconds, ab.hitReactionPrefab);
    }

    /// <summary>Balon z wodą: rani i spycha jednostkę (albo przesuwa skrzynię) o 1 pole w kierunku lotu.</summary>
    private static void HitAndPush(GameObject shooter, Transform attacker, Vector2Int tile, Vector2Int dir, int damage, RangedAbility ab)
    {
        var victim = FindVictimAt(shooter, tile);
        if (victim != null)
        {
            bool pushed = WaterPush.Push(attacker, victim, damage, dir, ab.extraDamageWhenBlocked, ab.pushSpeedMultiplier);
            // zepchnięta jednostka nie staje (jedzie na nowe pole) – tylko animacja uderzenia
            if (victim != null && victim.CurrentHP > 0)
                HitReaction(victim, pushed ? 0f : ab.hitStopSeconds, ab.hitReactionPrefab);
            return;
        }

        // skrzynia na polu → przesuwamy ją jak przy pchnięciu
        var tl = TileLogicManager.Instance;
        var occ = GridMover.GetOccupantOrReserver(tile);
        if (tl != null && occ != null && occ.moverType == GridMover.GridMoverType.Chest && dir != Vector2Int.zero)
            tl.PushBox(occ.gameObject, dir);
    }

    /// <summary>Reakcja na trafienie bronią dystansową: zatrzymanie na chwilę i animacja uderzenia.</summary>
    public static void HitReaction(Health victim, float stopSeconds, GameObject reactionPrefab)
    {
        if (victim == null) return;
        var gm = victim.GetComponent<GridMover>();
        if (gm != null && stopSeconds > 0f) gm.PauseFor(stopSeconds);

        float visual = Mathf.Max(0.4f, stopSeconds);
        if (reactionPrefab != null)
        {
            var fx = Object.Instantiate(reactionPrefab, victim.transform);
            GameHistory.RegisterFx(fx);
            fx.transform.localPosition = Vector3.zero;
            Object.Destroy(fx, visual);
            return;
        }

        // Błysk, gwiazdki i liczba obrażeń pojawiają się przy każdej utracie HP (Health → CombatFx).
    }

    // ==================================================================
    //  Dynamit: leży na polu, potem wybuch 3x3
    // ==================================================================

    private static IEnumerator Fuse(FuseState s)
    {
        // lont zgłaszamy do GameHistory – po „Cofnij” pali się dalej od zapisanego miejsca
        var handle = GameHistory.BeginEffect(s, o => Fuse((FuseState)o));

        GameObject shooter = s.shooter;
        Vector2Int tile = s.tile;
        Vector3 at = s.at;
        int damage = s.damage;
        RangedAbility ab = s.ab;

        GameObject lying;
        SpriteRenderer spark = null;
        Color sparkA = new Color(1f, 0.95f, 0.4f), sparkB = new Color(1f, 0.4f, 0.1f);

        if (ab.fusePrefab != null)
        {
            lying = Object.Instantiate(ab.fusePrefab, at, Quaternion.identity);
            GameHistory.RegisterFx(lying);
        }
        else
        {
            // prototyp: czerwona laska dynamitu z migającą iskrą lontu
            var body = ProtoFx.Make("DynamiteOnGround", ProtoFx.Square, at, new Vector3(0.36f, 0.13f, 1f),
                new Color(0.85f, 0.15f, 0.1f), 50, "Shadows");
            lying = body.gameObject;
            lying.transform.rotation = Quaternion.Euler(0f, 0f, 20f);
            spark = ProtoFx.Make("Spark", ProtoFx.Dot, new Vector3(0.62f, 0f, 0f), new Vector3(0.3f, 0.85f, 1f),
                sparkA, 51, "Shadows", lying.transform);
        }

        float t = s.t, sparkTimer = 0f;
        while (t < ab.explodeAfterSeconds)
        {
            t += Time.deltaTime;
            s.t = t;
            if (spark != null)
            {
                // im bliżej wybuchu, tym szybciej miga
                float speed = Mathf.Lerp(8f, 30f, t / ab.explodeAfterSeconds);
                spark.color = Mathf.Sin(t * speed) > 0f ? sparkA : sparkB;

                sparkTimer -= Time.deltaTime;
                if (sparkTimer <= 0f)
                {
                    sparkTimer = 0.12f;
                    ProtoFx.Puff(spark.transform.position, sparkA, 0.06f, Random.insideUnitCircle * 0.5f + Vector2.up * 0.3f,
                        0.3f, 0.3f, 2001);
                }
            }
            yield return null;
        }

        GameHistory.EndEffect(handle);
        if (lying != null) Object.Destroy(lying);

        TntExplosion.RunAt(shooter != null ? shooter.transform : null, tile, damage,
            ab.explosionBreakableTiles, ab.explosionBigRockTiles, ab.explosionFxPrefab, ab.explosionFxLifetime, 0f);
    }

    // ==================================================================
    //  Wygląd prototypowy
    // ==================================================================

    private static GameObject MakePrototype(RangedAbility ab, Vector3 from, out GameObject shadow, bool slingshot)
    {
        GameObject proj;
        switch (ab.prototypeLook)
        {
            case RangedAbility.ProtoLook.Balloon:
            {
                var b = ProtoFx.Make("WaterBalloon", ProtoFx.Dot, from, new Vector3(0.26f, 0.3f, 1f), ab.projectileColor, 2000);
                proj = b.gameObject;
                ProtoFx.Make("Shine", ProtoFx.Dot, new Vector3(-0.18f, 0.2f, 0f), Vector3.one * 0.3f,
                    new Color(1f, 1f, 1f, 0.7f), 2001, "Units", proj.transform);
                break;
            }
            case RangedAbility.ProtoLook.Dynamite:
            {
                var b = ProtoFx.Make("DynamiteStick", ProtoFx.Square, from, new Vector3(0.34f, 0.12f, 1f),
                    new Color(0.85f, 0.15f, 0.1f), 2000);
                proj = b.gameObject;
                ProtoFx.Make("Spark", ProtoFx.Dot, new Vector3(0.62f, 0f, 0f), new Vector3(0.3f, 0.85f, 1f),
                    new Color(1f, 0.9f, 0.3f), 2001, "Units", proj.transform);
                break;
            }
            case RangedAbility.ProtoLook.Rocket:
            {
                var b = ProtoFx.Make("Rocket", ProtoFx.Square, from, new Vector3(0.38f, 0.13f, 1f),
                    new Color(0.5f, 0.55f, 0.6f), 2000);
                proj = b.gameObject;
                // czerwony czubek z przodu (oś X = kierunek lotu)
                ProtoFx.Make("Nose", ProtoFx.Dot, new Vector3(0.5f, 0f, 0f), new Vector3(0.4f, 1.1f, 1f),
                    new Color(0.9f, 0.2f, 0.15f), 2001, "Units", proj.transform);
                break;
            }
            default:
            {
                var sprite = slingshot ? Resources.Load<Sprite>("ActionMotion55/SlingshotStone") : null;
                if (sprite != null)
                {
                    proj = ProtoFx.Make("SlingStone", sprite, from, Vector3.one, Color.white, 2000).gameObject;
                    break;
                }
                var b = ProtoFx.Make("SlingStone", ProtoFx.Dot, from, Vector3.one * 0.2f, ab.projectileColor, 2000);
                proj = b.gameObject;
                ProtoFx.Make("Shine", ProtoFx.Dot, new Vector3(-0.15f, 0.15f, 0f), Vector3.one * 0.35f,
                    new Color(1f, 1f, 1f, 0.6f), 2001, "Units", proj.transform);
                break;
            }
        }

        shadow = ProtoFx.Make("ProjectileShadow", ProtoFx.Dot, from + new Vector3(0f, -0.08f, 0f), new Vector3(0.18f, 0.07f, 1f),
            new Color(0f, 0f, 0f, 0.3f), 1999).gameObject;
        return proj;
    }

    private static void Impact(Vector3 at, RangedAbility ab)
    {
        if (ab.impactPrefab != null)
        {
            var fx = Object.Instantiate(ab.impactPrefab, at, Quaternion.identity);
            GameHistory.RegisterFx(fx);
            Object.Destroy(fx, ab.impactLifetime);
            return;
        }

        switch (ab.prototypeLook)
        {
            case RangedAbility.ProtoLook.Balloon:   // plusk wody
                ProtoFx.Burst(at, new Color(0.4f, 0.75f, 1f, 0.9f), new Color(0.85f, 0.95f, 1f, 0.9f), 14, 1.4f, 0.12f, 0.4f, 2003);
                break;
            case RangedAbility.ProtoLook.Rocket:    // mały wybuch rakiety
                ProtoFx.Burst(at, new Color(1f, 0.85f, 0.25f), new Color(1f, 0.4f, 0.05f), 14, 1.6f, 0.2f, 0.4f, 2003);
                ProtoFx.Burst(at, new Color(0.6f, 0.6f, 0.6f, 0.7f), new Color(0.4f, 0.4f, 0.4f, 0.7f), 6, 0.6f, 0.25f, 0.8f, 2002);
                break;
            case RangedAbility.ProtoLook.Dynamite:
                break;
            default:                                // kurz po kamyku
                ProtoFx.Burst(at, new Color(0.8f, 0.75f, 0.65f, 0.8f), new Color(0.7f, 0.65f, 0.55f, 0.8f), 5, 0.6f, 0.11f, 0.4f, 1998);
                break;
        }
    }
}
