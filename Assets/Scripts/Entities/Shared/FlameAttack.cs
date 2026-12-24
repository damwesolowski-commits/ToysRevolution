using System.Collections;
using UnityEngine;

/// <summary>Atak miotaczem ognia: płomień leci pole po polu w linii i rani wszystkich na swojej drodze.</summary>
public static class FlameAttack
{
    public static void Fire(GameObject attacker, Vector2Int origin, Vector2Int dir, int damage, FlameAbility ab)
    {
        if (attacker == null || ab == null || dir == Vector2Int.zero) return;
        ProtoFx.Host.StartCoroutine(Routine(new FlameState
        {
            attacker = attacker, fromWorld = attacker.transform.position, origin = origin, dir = dir,
            damage = damage, ab = ab, tileIndex = 1, prev = attacker.transform.position
        }));
    }

    /// <summary>Dane i postęp płomienia („Cofnij” wznawia go od zapisanego pola).</summary>
    private class FlameState
    {
        public GameObject attacker;
        public Vector3 fromWorld;
        public Vector2Int origin, dir;
        public int damage;
        public FlameAbility ab;
        public int tileIndex;        // do którego pola płomień teraz leci (1 = pierwsze)
        public float t;              // czas lotu na to pole
        public Vector3 prev;         // skąd leci (środek poprzedniego pola)
        public bool started;         // efekt z prefabu już pokazany
    }

    private static IEnumerator Routine(FlameState s)
    {
        // płomień zgłaszamy do GameHistory – po „Cofnij” leci dalej od zapisanego pola
        var handle = GameHistory.BeginEffect(s, o => Routine((FlameState)o));

        GameObject attacker = s.attacker;
        Vector3 fromWorld = s.fromWorld;
        Vector2Int origin = s.origin, dir = s.dir;
        int damage = s.damage;
        FlameAbility ab = s.ab;

        var tl = TileLogicManager.Instance;
        if (tl == null || tl.groundTilemap == null)
        {
            GameHistory.EndEffect(handle);
            yield break;
        }

        bool proto = ab.flamePrefab == null;
        if (!proto && !s.started)
        {
            var fx = Object.Instantiate(ab.flamePrefab, fromWorld,
                Quaternion.Euler(0f, 0f, Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg));
            GameHistory.RegisterFx(fx);
            Object.Destroy(fx, ab.flameLifetime);
        }
        if (proto && !s.started)
            ActionMotion55.Effect("FX_Flame", fromWorld + (Vector3)(Vector2)dir * (ab.lengthTiles * .5f), dir,
                ab.secondsPerTile * ab.lengthTiles + .2f, Mathf.Max(1f, ab.lengthTiles));
        s.started = true;

        Vector3 prev = s.prev;
        for (int i = s.tileIndex; i <= ab.lengthTiles; i++)
        {
            s.tileIndex = i;
            Vector2Int tile = origin + dir * i;
            Vector3 center = tl.groundTilemap.GetCellCenterWorld(new Vector3Int(tile.x, tile.y, 0));

            // przeszkoda zatrzymuje ogień
            if (ab.blockedByObstacles && IsObstacle(tl, tile, center))
            {
                if (proto)
                    ProtoFx.Burst(Vector3.Lerp(prev, center, 0.5f), new Color(1f, 0.9f, 0.3f), new Color(1f, 0.45f, 0.1f),
                        6, 0.8f, 0.14f, 0.3f, 2005);
                GameHistory.EndEffect(handle);
                yield break;
            }

            // płomień leci na kolejne pole
            float t = s.t;
            while (t < ab.secondsPerTile)
            {
                t += Time.deltaTime;
                s.t = t;
                if (proto)
                {
                    Vector3 head = Vector3.Lerp(prev, center, Mathf.Clamp01(t / ab.secondsPerTile));
                    // The accepted directional stream above supplies the visual; damage still advances per tile.
                }
                yield return null;
            }
            s.t = 0f;

            // obrażenia dla wszystkich na polu (także własnych jednostek)
            Transform atk = attacker != null ? attacker.transform : ProtoFx.Host.transform;
            foreach (var h in Projectile.FindVictimsAt(attacker, tile))
            {
                if (h == null || h.CurrentHP <= 0) continue;
                h.TakeDamage(damage, atk, isRanged: true);
                if (h != null && h.CurrentHP > 0)
                    Projectile.HitReaction(h, ab.hitStopSeconds, ab.hitReactionPrefab);
            }

            if (proto)
                ProtoFx.Burst(center, new Color(1f, 0.85f, 0.25f), new Color(1f, 0.4f, 0.05f), 8, 0.7f, 0.16f, 0.4f, 2005);
            prev = center;
            s.prev = prev;
            s.tileIndex = i + 1;
        }

        GameHistory.EndEffect(handle);
    }

    private static bool IsObstacle(TileLogicManager tl, Vector2Int tile, Vector3 center)
    {
        if (tl.gridData != null && tl.gridData.GetCell(tile) == null) return true;   // poza mapą
        var d = tl.GetCellDataAt(center);
        return d != null && (d.isObstacleHard || d.isObstacleSoft);
    }

    private static void SpawnFlame(Vector3 pos)
    {
        float r = Random.value;
        Color c = r < 0.35f ? new Color(1f, 0.95f, 0.5f) : r < 0.7f ? new Color(1f, 0.7f, 0.1f) : new Color(1f, 0.35f, 0.05f);
        ProtoFx.Puff(pos + (Vector3)(Random.insideUnitCircle * 0.12f), c, Random.Range(0.14f, 0.24f),
            Random.insideUnitCircle * 0.4f + Vector2.up * 0.3f, Random.Range(0.25f, 0.4f), 0.3f, 2005);
    }
}
