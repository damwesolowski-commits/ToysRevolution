using System.Collections;
using UnityEngine;

public enum HitReactionKind
{
    Default,
    Fist,
    Overhead
}

/// <summary>
/// Animacje walki (PROTOTYPY rysowane kodem; docelowe grafiki: komponent CombatFxSettings na scenie):
///  - Swing: zamach atakującego przy ciosie wręcz – broń (albo pięść) robi wypad w stronę celu,
///  - Hit: krótkie odchylenie i podskok po trafieniu,
///  - liczba straconych HP nad jednostką (DamageNumbers).
/// Trafienie i liczba uruchamiają się same przy KAŻDEJ utracie HP (Health.TakeDamage → OnDamaged).
/// </summary>
public static class CombatFx
{
    /// <summary>Wołane przez Health po odjęciu HP. lost = ile HP jednostka faktycznie straciła.</summary>
    public static void OnDamaged(Health victim, int lost, Transform attacker, HitReactionKind reaction, bool isRanged)
    {
        if (victim == null || lost <= 0) return;

        DamageNumbers.Show(victim.transform.position, lost);

        if (victim.CurrentHP <= 0)
        {
            if (victim.TryGetComponent<GridMoverAnimatorDriver>(out var driver))
                driver.StopHitReaction();
            HitFlash.Stop(victim.gameObject);
            return;
        }

        Vector2 push = attacker != null ? victim.transform.position - attacker.position : Vector3.zero;
        bool faceAttacker = !isRanged && attacker != null && attacker != victim.transform &&
            attacker.GetComponentInParent<GridMover>() != null;
        Hit(victim, reaction, push, faceAttacker);
    }

    /// <summary>Animacja trafienia na jednostce.</summary>
    public static void Hit(Health victim, HitReactionKind reaction = HitReactionKind.Default, Vector2 push = default, bool faceAttacker = false)
    {
        if (victim == null) return;
        if (victim.TryGetComponent<GridMoverAnimatorDriver>(out var driver) && driver.isActiveAndEnabled)
            driver.PlayHitReaction(reaction, push, faceAttacker);
        else
            HitFlash.Play(victim.gameObject, 0.3f);
    }

    /// <summary>Zamach atakującego: broń (ikona) albo pięść robi szybki wypad w stronę celu i wraca.</summary>
    public static void Swing(GameObject attacker, Vector3 target, Sprite weaponIcon)
    {
        if (attacker == null) return;

        Vector3 from = attacker.transform.position;
        Vector3 dir = target - from;
        dir.z = 0f;
        float dist = dir.magnitude;
        dir = dist > 0.01f ? dir / dist : Vector3.right;
        float angle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;

        var s = CombatFxSettings.Instance;
        if (s != null && s.swingPrefab != null)
        {
            var fx = Object.Instantiate(s.swingPrefab, from, Quaternion.Euler(0f, 0f, angle));
            GameHistory.RegisterFx(fx);
            Object.Destroy(fx, s.swingLifetime);
            return;
        }

        ProtoFx.Host.StartCoroutine(SwingRoutine(attacker.transform, from, dir, Mathf.Min(dist, 1.5f), angle, weaponIcon));
    }

    private static IEnumerator SwingRoutine(Transform attacker, Vector3 from, Vector3 dir, float dist, float angle, Sprite icon)
    {
        SpriteRenderer sr;
        if (icon != null)
        {
            float size = Mathf.Max(icon.bounds.size.x, icon.bounds.size.y);
            float scale = size > 0.001f ? 0.45f / size : 1f;
            sr = ProtoFx.Make("SwingWeapon", icon, from, Vector3.one * scale, Color.white, 2010);
        }
        else
        {
            // gołe ręce: pięść
            sr = ProtoFx.Make("SwingFist", ProtoFx.Dot, from, Vector3.one * 0.2f, new Color(1f, 0.85f, 0.7f), 2010);
        }
        var go = sr.gameObject;

        const float dur = 0.24f;
        float t = 0f, trail = 0f;
        while (t < dur && go != null)
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / dur);

            // wypad do celu i powrót (najdalej w połowie), z lekkim łukiem w bok
            float reach = Mathf.Sin(k * Mathf.PI);
            Vector3 origin = attacker != null ? attacker.position : from;
            Vector3 side = new Vector3(-dir.y, dir.x, 0f) * (Mathf.Cos(k * Mathf.PI) * 0.18f);
            Vector3 pos = origin + dir * (0.2f + reach * Mathf.Max(0.35f, dist - 0.3f)) + side;
            go.transform.position = pos;

            // zamach: obrót wokół kierunku ciosu
            go.transform.rotation = Quaternion.Euler(0f, 0f, angle + Mathf.Lerp(-70f, 60f, k));

            // znikanie pod koniec
            var c = sr.color; c.a = k < 0.75f ? 1f : 1f - (k - 0.75f) / 0.25f; sr.color = c;

            // biała smuga za bronią
            trail -= Time.deltaTime;
            if (trail <= 0f)
            {
                trail = 0.02f;
                ProtoFx.Puff(pos, new Color(1f, 1f, 1f, 0.55f), 0.1f, Vector2.zero, 0.16f, 0.3f, 2009);
            }
            yield return null;
        }
        if (go != null) Object.Destroy(go);
    }
}
