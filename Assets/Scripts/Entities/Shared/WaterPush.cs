using System.Collections;
using UnityEngine;

/// <summary>Atak karabinem na wodę: obrażenia + zepchnięcie o 1 pole albo dodatkowe obrażenia, gdy nie ma gdzie.</summary>
public static class WaterPush
{
    private class Runner : MonoBehaviour { }
    private static Runner runner;
    private static Sprite dot;

    public static void Apply(GameObject attacker, Health victim, int damage, PushAbility ab)
    {
        var tl = TileLogicManager.Instance;
        if (victim == null || attacker == null || tl == null || tl.groundTilemap == null) return;
        var ah = attacker.GetComponent<Health>();
        if (ah != null && ah.CurrentHP <= 0) return;   // martwy nie strzela
        EnsureRunner();

        var vm0 = victim.GetComponent<GridMover>();
        Vector2Int from = (Vector2Int)tl.groundTilemap.WorldToCell(attacker.transform.position);
        Vector2Int at0 = vm0 != null ? vm0.GetCurrentTile() : (Vector2Int)tl.groundTilemap.WorldToCell(victim.transform.position);
        Vector2Int dir0 = new Vector2Int(System.Math.Sign(at0.x - from.x), System.Math.Sign(at0.y - from.y));

        Spray(attacker.transform.position, victim.transform.position, ab);
        Push(attacker.transform, victim, damage, dir0, ab.extraDamageWhenBlocked, ab.pushSpeedMultiplier);
    }

    /// <summary>
    /// Obrażenia + zepchnięcie o 1 pole w podanym kierunku (karabin na wodę, balony z wodą).
    /// Zwraca true, gdy jednostka została zepchnięta; false, gdy nie było gdzie (wtedy dostaje dodatkowe obrażenia).
    /// </summary>
    public static bool Push(Transform attacker, Health victim, int damage, Vector2Int dir, int extraDamageWhenBlocked, float speedMultiplier)
    {
        var tl = TileLogicManager.Instance;
        if (victim == null || tl == null || tl.groundTilemap == null) return false;
        EnsureRunner();
        if (attacker == null) attacker = runner.transform;   // strzelec już nie istnieje (pocisk w locie)

        var vm = victim.GetComponent<GridMover>();
        Vector2Int at = vm != null ? vm.GetCurrentTile() : (Vector2Int)tl.groundTilemap.WorldToCell(victim.transform.position);
        if (dir == Vector2Int.zero) dir = Vector2Int.right;
        Vector2Int dest = at + dir;

        string why = "";
        bool canPush = vm != null && vm.moverType != GridMover.GridMoverType.Chest && CanBePushedInto(tl, at, dest, vm, out why);
        Debug.Log($"[WaterPush] {attacker.name} → {victim.name}: z {at} na {dest} (kierunek {dir}) – " +
                  (canPush ? "spycham" : $"zablokowane ({why}), +{extraDamageWhenBlocked} HP"));

        if (!canPush)
        {
            // uderzenie wody + uderzenie o pole, na które nie da się wejść
            victim.TakeDamage(damage + extraDamageWhenBlocked, attacker, isRanged: true);
            return false;
        }

        victim.TakeDamage(damage, attacker, isRanged: true);
        if (victim == null || victim.CurrentHP <= 0) return true;

        // zepchnięcie = szybki krok na pole dest (po dojściu pole działa normalnie).
        // Na czas zepchnięcia blokujemy rozkazy jednostki (AI wroga i walka nie mogą go zatrzymać).
        var melee = victim.GetComponent<PlayerMeleeAttack>();
        if (melee != null) melee.StopCombat();
        vm.ForceRunStep(dest);
        runner.StartCoroutine(PushRoutine(vm, speedMultiplier));
        return true;
    }

    /// <summary>Czy na pole można zepchnąć: istnieje, nie jest przeszkodą / wodą / niechodliwe, nikt na nim nie stoi.</summary>
    private static bool CanBePushedInto(TileLogicManager tl, Vector2Int from, Vector2Int to, GridMover who, out string why)
    {
        why = "";
        if (tl.gridData != null && tl.gridData.GetCell(to) == null) { why = "poza mapą"; return false; }
        if (GridMover.IsTileOccupiedOrReservedByOther(to, who)) { why = "jednostka/skrzynia"; return false; }

        Vector3 w = tl.groundTilemap.GetCellCenterWorld(new Vector3Int(to.x, to.y, 0));
        var d = tl.GetCellDataAt(w);
        if (d == null) { why = "brak danych pola"; return false; }
        if (d.isObstacleHard || d.isObstacleSoft) { why = "przeszkoda"; return false; }

        bool neutral = tl.IsTileNeutralized(w);
        if (tl.IsWaterTile(to) && !neutral) { why = "woda"; return false; }
        if (!d.walkable && !d.isArrow && !d.isDeadly && !neutral) { why = "pole niechodliwe"; return false; }

        if (from.x != to.x && from.y != to.y)
        {
            if (IsHard(tl, new Vector2Int(to.x, from.y)) || IsHard(tl, new Vector2Int(from.x, to.y))) { why = "róg muru"; return false; }
        }
        return true;
    }

    private static bool IsHard(TileLogicManager tl, Vector2Int t)
    {
        var d = tl.GetCellDataAt(tl.groundTilemap.GetCellCenterWorld(new Vector3Int(t.x, t.y, 0)));
        return d != null && d.isObstacleHard;
    }

    private static IEnumerator PushRoutine(GridMover vm, float mult)
    {
        if (vm == null) yield break;
        float oldSpeed = vm.externalSpeedMultiplier;
        bool wasLocked = vm.CommandsLocked;
        vm.externalSpeedMultiplier = Mathf.Max(oldSpeed, mult);
        vm.CommandsLocked = true;

        yield return new WaitForFixedUpdate();
        float t = 0f;
        while (vm != null && vm.IsMoving() && !vm.IsInForcedMotion && t < 2f) { t += Time.deltaTime; yield return null; }

        if (vm != null)
        {
            if (Mathf.Approximately(vm.externalSpeedMultiplier, Mathf.Max(oldSpeed, mult)))
                vm.externalSpeedMultiplier = oldSpeed;
            var tnt = vm.GetComponent<TntCarrier>();
            if (!wasLocked && !(tnt != null && tnt.IsCommitted))   // podpalone TNT zostawia swoją blokadę
                vm.CommandsLocked = false;
        }
    }

    // ------------------------------------------------------------------
    //  Strumień wody (prototyp; docelowo PushAbility.sprayPrefab)
    // ------------------------------------------------------------------

    private static void Spray(Vector3 from, Vector3 to, PushAbility ab)
    {
        if (ab.sprayPrefab == null)
        {
            Vector2Int direction = WeaponAttacks.Dir8(to - from);
            ActionMotion55.Effect("FX_Water", (from + to) * .5f, direction, Mathf.Max(.25f, ab.sprayLifetime),
                Mathf.Max(1f, Vector3.Distance(from, to)));
            return;
        }
        if (ab.sprayPrefab != null)
        {
            Vector3 d = to - from;
            var fx = Object.Instantiate(ab.sprayPrefab, from, Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg));
            GameHistory.RegisterFx(fx);
            Object.Destroy(fx, ab.sprayLifetime);
            return;
        }
    }

    private static IEnumerator Drop(Vector3 from, Vector3 to, float delay)
    {
        yield return new WaitForSeconds(delay);
        var p = new GameObject("WaterDrop");
        GameHistory.RegisterFx(p);
        p.transform.localScale = Vector3.one * Random.Range(0.09f, 0.15f);
        var sr = p.AddComponent<SpriteRenderer>();
        sr.sprite = Dot();
        sr.color = Random.value < 0.5f ? new Color(0.4f, 0.75f, 1f, 0.9f) : new Color(0.8f, 0.95f, 1f, 0.9f);
        sr.sortingLayerName = "Units";
        sr.sortingOrder = 2003;

        Vector3 jitter = (Vector3)(Random.insideUnitCircle * 0.12f);
        float t = 0f, life = 0.18f;
        while (t < life && p != null)
        {
            t += Time.deltaTime;
            p.transform.position = Vector3.Lerp(from, to + jitter, t / life);
            yield return null;
        }
        // rozprysk
        Vector2 v = Random.insideUnitCircle.normalized * 0.9f;
        t = 0f;
        while (t < 0.25f && p != null)
        {
            t += Time.deltaTime;
            p.transform.position += (Vector3)(v * Time.deltaTime);
            var c = sr.color; c.a = 0.9f * (1f - t / 0.25f); sr.color = c;
            yield return null;
        }
        if (p != null) Object.Destroy(p);
    }

    private static Sprite Dot()
    {
        if (dot != null) return dot;
        const int s = 16;
        var tex = new Texture2D(s, s);
        for (int x = 0; x < s; x++)
            for (int y = 0; y < s; y++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(s / 2f, s / 2f));
                tex.SetPixel(x, y, d < s / 2f ? Color.white : Color.clear);
            }
        tex.Apply();
        dot = Sprite.Create(tex, new Rect(0, 0, s, s), new Vector2(0.5f, 0.5f), s);
        return dot;
    }

    /// <summary>Zatrzymuje strumienie wody i trwające zepchnięcia (przy cofnięciu gry).</summary>
    public static void StopAll()
    {
        if (runner != null) runner.StopAllCoroutines();
    }

    private static void EnsureRunner()
    {
        if (runner != null) return;
        var go = new GameObject("WaterPushRunner");
        Object.DontDestroyOnLoad(go);
        runner = go.AddComponent<Runner>();
    }
}
