using UnityEngine;

[RequireComponent(typeof(Health))]
public class UnitDeathHandler : MonoBehaviour, IUndoAware
{
    [Header("Szczątki")]
    [Tooltip("Czy po zniknięciu jednostki zostają po niej szczątki (zbiera je Kucharz)")]
    [SerializeField] private bool leaveRemains = true;

    [Tooltip("Po ilu sekundach jednostka znika, a w jej miejscu pojawiają się szczątki")]
    [SerializeField] private float removeDelay = 1f;

    private Health health;
    private bool isDead;
    public bool IsDead => isDead;

    // przyczyna śmierci (animacja). Cios / wybuch ustawiają ją tuż przed śmiercią.
    private DeathCause pendingCause = DeathCause.Other;
    private int pendingCauseFrame = -1;
    [UndoIgnore] private Transform lastAttacker;
    private int attackedFrame = -1;     // kiedy ostatnio zraniła ją inna jednostka (głos: śmierć w walce)

    private void Awake()
    {
        health = GetComponent<Health>();
        health.OnDamagedBy += HandleDamagedBy;
        health.OnDied += HandleDeath;
    }

    private void OnDestroy()
    {
        if (health != null)
        {
            health.OnDamagedBy -= HandleDamagedBy;
            health.OnDied -= HandleDeath;
        }
    }

    /// <summary>Zabija jednostkę z wybraną animacją śmierci (np. kula, strzałka, klocek).</summary>
    public static void Kill(Health hp, DeathCause cause, int damage = -1)
    {
        if (hp == null || hp.CurrentHP <= 0) return;
        var dh = hp.GetComponent<UnitDeathHandler>();
        if (dh != null) dh.SetDeathCause(cause);
        hp.TakeDamage(damage > 0 ? damage : hp.MaxHP);
    }

    /// <summary>Ustaw przyczynę śmierci tuż przed zadaniem śmiertelnych obrażeń (np. wybuch TNT).</summary>
    public void SetDeathCause(DeathCause cause)
    {
        pendingCause = cause;
        pendingCauseFrame = Time.frameCount;
    }

    private void HandleDamagedBy(Transform attacker)
    {
        attackedFrame = Time.frameCount;
        lastAttacker = attacker;
        // obrażenia od jednostki: cios albo jej wybuch (TntCarrier ustawia Explosion przed zadaniem obrażeń)
        if (pendingCauseFrame == Time.frameCount && pendingCause == DeathCause.Explosion) return;
        if (attacker != null && attacker.GetComponent<TntCarrier>() is TntCarrier t && t.IsExploding)
            SetDeathCause(DeathCause.Explosion);
        else
            SetDeathCause(DeathCause.Combat);
    }

    private void HandleDeath()
    {
        if (isDead) return;
        isDead = true;

        Debug.Log($"{gameObject.name} został zniszczony.");


        // 🔹 Wyłącz komponenty ruchu i interakcji
        var mover = GetComponent<GridMover>();
        if (mover != null) mover.enabled = false;

        var clickMove = GetComponent<ClickToMove2D>();
        if (clickMove != null) clickMove.enabled = false;

        var selector = GetComponent<SelectableHighlight>();
        if (selector != null) selector.enabled = false;

        // 🔹 Martwa jednostka nie walczy: wyłącz atak gracza i zachowanie wroga (EnemyAI)
        var melee = GetComponent<PlayerMeleeAttack>();
        if (melee != null) melee.enabled = false;
        foreach (var b in GetComponents<Behaviour>())
            if (b is EnemyAI) b.enabled = false;

        // 🔹 Pole, na którym jednostka zginęła (zapamiętujemy zanim ruch zostanie wyłączony).
        //    Jeśli była w trakcie kroku – pole, na które wchodziła.
        Vector2Int tile = mover != null
            ? mover.GetEnteringOrCurrentTile()
            : (TileLogicManager.Instance != null ? TileLogicManager.Instance.WorldToGrid(transform.position) : Vector2Int.zero);

        // 🔹 Animacja śmierci (prototyp) – tylko gdy przyczyna jest z tej samej klatki.
        //    Przy walce wręcz kawałki lądują na polu resztek.
        DeathCause cause = pendingCauseFrame == Time.frameCount ? pendingCause : DeathCause.Other;
        UnitVoice.Died(this, cause, attackedFrame == Time.frameCount || cause == DeathCause.Explosion);
        if (CompareTag("Enemy") && attackedFrame == Time.frameCount) UnitVoice.EnemyKilled(lastAttacker);
        var tlm = TileLogicManager.Instance;

        // Śmierć na polu zabijającym: animacja i pole śmierci tam, gdzie jednostka faktycznie zginęła.
        // W połowie kroku (np. most się schował) jest to pole, na którym stoi, a nie pole docelowe na lądzie.
        bool fieldDeath = cause == DeathCause.FallInHole || cause == DeathCause.Lava || cause == DeathCause.Swamp
            || cause == DeathCause.Grease || cause == DeathCause.InductionHob || cause == DeathCause.Drown;
        if (fieldDeath && mover != null && tlm != null && tlm.groundTilemap != null)
        {
            var cur = mover.GetCurrentTile();
            if (!IsDeadlyField(tlm, tile) && IsDeadlyField(tlm, cur)) tile = cur;
        }

        Vector3? tileCenter = tlm != null && tlm.groundTilemap != null
            ? tlm.groundTilemap.GetCellCenterWorld(new Vector3Int(tile.x, tile.y, 0))
            : (Vector3?)null;

        // 🔹 Wybuch nie zostawia resztek: ani po jednostce z beczką TNT, ani po jednostkach w zasięgu
        var tnt = GetComponent<TntCarrier>();
        bool blownUp = cause == DeathCause.Explosion || cause == DeathCause.Dissolve || (tnt != null && (tnt.IsExploding || tnt.HasTnt));

        // 🔹 Śmierć na polu zabijającym (dziura, przepaść, lawa, bagno, smar, płyta, woda) nie zostawia szczątków (GDD).
        //    Decyduje przyczyna śmierci, a nie pole obok: jednostka w połowie kroku (np. na moście, który się schował)
        //    ginie na polu, na którym stoi, a „pole docelowe” bywa lądem.
        bool diedOnDeadlyField = cause == DeathCause.FallInHole || cause == DeathCause.Lava || cause == DeathCause.Swamp
            || cause == DeathCause.Grease || cause == DeathCause.InductionHob || cause == DeathCause.Drown;

        // 🔹 Po chwili jednostka znika, a w jej miejscu zostają szczątki
        removalPending = true;
        removalTile = tile;
        removalAllowRemains = !blownUp && !diedOnDeadlyField;
        bool leavesPile = leaveRemains && removalAllowRemains && RemainsPickup.GetAt(tile) == null;
        removalToySkin = DeathAnimations.Play(gameObject, cause, tileCenter, removeDelay, leavesPile);
        removalRemaining = removalToySkin == null ? removeDelay : Mathf.Max(0.02f, removeDelay) + DeathAnimations.ToyHeadFadeSeconds;
        StartCoroutine(RemoveAfterDelay());
    }

    private static bool IsDeadlyField(TileLogicManager tlm, Vector2Int t)
    {
        var center = tlm.groundTilemap.GetCellCenterWorld(new Vector3Int(t.x, t.y, 0));
        var d = tlm.GetCellDataAt(center);
        return d != null && d.isDeadly && !tlm.IsTileNeutralized(center);
    }

    // Odliczanie do zniknięcia trzymamy w polach (a nie w parametrach korutyny), żeby „Cofnij” mogło je wznowić.
    private bool removalPending;
    private float removalRemaining;
    private Vector2Int removalTile;
    private bool removalAllowRemains;
    private string removalToySkin;

    private System.Collections.IEnumerator RemoveAfterDelay()
    {
        while (removalRemaining > 0f)
        {
            removalRemaining -= Time.deltaTime;
            yield return null;
        }
        removalPending = false;

        if (leaveRemains && removalAllowRemains)
            RemainsPickup.SpawnAt(removalTile, GetComponent<SpriteRenderer>(), removalToySkin);

        // jednostka znika z gry, ale nie jest niszczona – „Cofnij” może ją przywrócić
        GameHistory.Retire(gameObject);
    }

    // --- Cofnij / Ponów ---
    [UndoIgnore] private bool undoWasDead;

    public void OnUndoBeforeRestore() { undoWasDead = isDead; }

    public void OnUndoRestored()
    {
        if (!isDead)
        {
            // jednostka znów żyje: animator mógł zostać w animacji śmierci
            if (undoWasDead)
            {
                var an = GetComponent<Animator>();
                if (an != null && an.isActiveAndEnabled)
                {
                    an.Rebind();
                    an.Update(0f);
                }
            }
            return;
        }

        // zapis trafił między śmiercią a zniknięciem jednostki → dokańczamy odliczanie
        if (removalPending && gameObject.activeInHierarchy)
            StartCoroutine(RemoveAfterDelay());
    }
}
