using UnityEngine;

public class PlayerMeleeAttack : MonoBehaviour, IUndoAware
{
    [Header("Parametry ataku")]
    public int damage = 10;
    public float cooldown = 1.5f;
    public float attackRange = 1.6f;

    [Header("Ruch podczas gonienia przeciwnika")]
    public GridMover gridMover;        // przeciągnij tu komponent GridMover z Playera
    [Tooltip("Jak bardzo musi zmienić się pozycja celu, aby przeliczyć ścieżkę")]
    public float reChaseDistance = 0.2f;

    [Header("Z kim Player może walczyć")]
    public LayerMask enemyLayers;

    [Header("Opóźnienie po otrzymaniu ciosu")]
    public float hitReactionDelay = 1f;

    // stan walki
    private Transform currentTarget;
    private Health currentTargetHealth;
    private bool inCombat = false;
    /// <summary>Jednostka jest w trybie walki (atakuje albo goni cel).</summary>
    public bool IsInCombat => inCombat;
    [UndoTime] private float lastAttackTime = -999f;
    private UnitInventory inventory;
    private UnitEffects unitEffects;
    private GridMoverAnimatorDriver animatorDriver;
    [UndoIgnore] private bool windingUp;
    [UndoIgnore] private bool windingUpItem;
    [UndoIgnore] private WeaponConfig windingUpWeapon;
    [UndoIgnore] private float strikeImpactAt;
    [UndoIgnore] private Vector2Int strikeDirection;

    // Czy w tym trybie walki możemy gonić cel,
    // gdy wyjdzie poza attackRange?
    private bool chaseWhenOutOfRange = true;

    // zapamiętana pozycja celu, do której ostatnio liczyliśmy path
    private Vector3 lastChaseTarget;

    // nasze własne zdrowie – potrzebne, żeby reagować na otrzymany cios
    private Health selfHealth;

    [UndoTime] private float lastHitTime = -Mathf.Infinity;

    // po kradzieży (zestaw złodziejski) pasek ładowania liczy się z czasu zestawu, nie z ukradzionej broni
    private float cooldownOverride = -1f;

    // idziemy właśnie za celem (pościg) – po dojściu na pozycję ataku trzeba stanąć
    private bool chasing;

    [Header("UI – cooldown ataku")]
    [SerializeField] private CooldownBar cooldownBar;

    private void Awake()
    {
        inventory = GetComponent<UnitInventory>();
        selfHealth = GetComponent<Health>();
        animatorDriver = GetComponent<GridMoverAnimatorDriver>();

        Debug.Log("[PlayerMeleeAttack] Awake() - selfHealth = " + selfHealth);

        if (selfHealth != null)
        {
            // subskrypcja: ktoś nas uderzył
            selfHealth.OnDamagedBy += OnDamagedBy;

            Debug.Log("[PlayerMeleeAttack] Subskrybuję OnDamagedBy");
        }
        else
        {
            Debug.LogError("[PlayerMeleeAttack] BRAK Health na tym obiekcie Playera!");
        }
    }


    private void OnDisable() => CancelWindup();

    public void OnUndoBeforeRestore() => CancelWindup();

    public void OnUndoRestored() { }

    private void OnDestroy()
    {
        if (selfHealth != null)
        {
            selfHealth.OnDamagedBy -= OnDamagedBy;
        }
    }

    void Update()
    {
        if (GameHistory.IsPaused) return;   // gra stoi po cofnięciu – nikt nie atakuje
        if (!inCombat) return;

        // martwa jednostka nie atakuje
        if (selfHealth != null && selfHealth.CurrentHP <= 0)
        {
            StopCombat();
            return;
        }

        // jeśli nie mamy celu albo cel umarł → koniec walki
        if (currentTarget == null || !currentTarget.gameObject.activeInHierarchy || currentTargetHealth == null || currentTargetHealth.CurrentHP <= 0)
        {
            StopCombat();
            return;
        }

        // ✅ najpierw pobierz staty (z broni albo fallback "pięści")
        GetAttackStats(out _, out float finalCooldown, out float finalRange);

        // odległość do celu
        float distance = Vector2.Distance(transform.position, currentTarget.position);

        // jeśli jesteśmy poza zasięgiem (użyj finalRange) albo z tego pola nie da się zaatakować
        // (miotacz ognia wymaga celu w linii prostej / na skos)
        if (distance > finalRange || !WeaponAttacks.CanAttackFromHere(transform, currentTarget, inventory))
        {
            CancelWindup();
            if (chaseWhenOutOfRange)
            {
                ChaseTarget();
            }
            else
            {
                StopCombat();
            }
            return;
        }

        // doszliśmy na pozycję ataku w trakcie pościgu → stajemy (ważne dla broni dystansowych)
        if (chasing)
        {
            chasing = false;
            CancelMovement();
        }

        var direction = WeaponAttacks.Dir8(currentTarget.position - transform.position);
        var weapon = inventory != null ? inventory.EquippedWeapon : null;
        bool reacted = Time.time >= lastHitTime + hitReactionDelay;
        if (windingUp)
        {
            if (windingUpWeapon != weapon || direction != strikeDirection ||
                !reacted || HasPendingItem() != windingUpItem || (gridMover != null && gridMover.IsMoving()))
            {
                CancelWindup();
                return;
            }

            if (Time.time >= strikeImpactAt)
            {
                windingUp = false;
                bool overheadImpact = false;
                if (windingUpItem) animatorDriver.ShowWeaponImpact();
                else if (weapon == null) overheadImpact = animatorDriver.ShowFistImpact();
                else animatorDriver.ShowWeaponImpact();
                DoAttack(swingAnimated: true, overheadImpact: overheadImpact);
            }
            return;
        }

        if (Time.time < lastAttackTime + finalCooldown || !reacted) return;
        if (HasPendingItem() || weapon == null || weapon.HasAbility<PickaxeAbility>() || UnitMotion55.HasEquippedAttackArt(weapon))
        {
            if (gridMover != null && gridMover.IsMoving()) return;
            if (animatorDriver == null) animatorDriver = GetComponent<GridMoverAnimatorDriver>();
            if (animatorDriver != null)
            {
                animatorDriver.FaceDirection(direction);
                float windup;
                bool usingItem = HasPendingItem();
                bool started = usingItem ? animatorDriver.BeginItemUse(out windup) :
                    weapon == null ? animatorDriver.BeginFistSwing(out windup) :
                    animatorDriver.BeginWeaponSwing(weapon, out windup);
                if (started)
                {
                    windingUp = true;
                    windingUpWeapon = weapon;
                    windingUpItem = usingItem;
                    strikeDirection = direction;
                    strikeImpactAt = Time.time + windup;
                    return;
                }
            }
        }
        DoAttack();
    }

    private bool HasPendingItem()
    {
        if (unitEffects == null) unitEffects = GetComponent<UnitEffects>();
        return unitEffects != null && unitEffects.HasPendingItem;
    }

    private void CancelWindup()
    {
        if (!windingUp) return;
        windingUp = false;
        if (windingUpItem) animatorDriver?.CancelPickaxeSwing();
        else if (windingUpWeapon == null) animatorDriver?.CancelFistSwing();
        else animatorDriver?.CancelPickaxeSwing();
        windingUpWeapon = null;
    }

    /// <summary>
    /// Pomocniczo: zatrzymaj ruch i wyczyść zapamiętane komendy GridMovera.
    /// Używamy tego przy każdym wejściu/wyjściu z trybu walki.
    /// </summary>
    private void CancelMovement()
    {
        if (gridMover == null) return;

        // zatrzymaj aktualny ruch (z zachowaniem niepodzielności kroku A→B)
        gridMover.StopMoving();

        // skasuj wszystkie zapamiętane pendingCommand / stare cele
        gridMover.ClearQueuedCommands();
    }

    /// <summary>
    /// Rozpocznij tryb walki z podanym celem
    /// </summary>
    public void StartCombat(Transform target, bool allowChase)
    {
        var builder = GetComponent<BuilderBuilder>();
        if (builder != null)
        {
            if (builder.IsRecoveringWall) return;
            if (builder.IsBuilding) builder.Cancel();
        }
        if (target == null) return;

        // 🧨 z beczką TNT nie walczymy wręcz (atak TNT obsługuje TntCarrier)
        var tnt = GetComponent<TntCarrier>();
        if (tnt != null && (tnt.HasTnt || tnt.IsCommitted)) return;

        // Wejście w walkę zawsze przerywa wcześniejszy rozkaz ruchu
        CancelMovement();
        var fxStart = GetComponent<UnitEffects>();
        if (fxStart != null) fxStart.ClearPendingItemUnless(target);

        if (currentTarget != target) CancelWindup();
        currentTarget = target;
        currentTargetHealth = target.GetComponent<Health>();

        if (currentTargetHealth == null)
        {
            currentTarget = null;
            return;
        }

        // ustawiamy, czy ta walka ma prawo gonić poza zasięg
        chaseWhenOutOfRange = allowChase;

        inCombat = true;
        lastChaseTarget = currentTarget.position;
    }

    // stara wersja jako wygodny wrapper – domyślnie z pościgiem
    public void StartCombat(Transform target)
    {
        StartCombat(target, true);
    }

    /// <summary>
    /// Zatrzymaj tryb walki (np. przy nowym rozkazie ruchu)
    /// </summary>
    public void StopCombat()
    {
        CancelWindup();
        inCombat = false;
        chasing = false;
        var fxStop = GetComponent<UnitEffects>();
        if (fxStop != null) fxStop.ClearPendingItem();

        currentTarget = null;
        currentTargetHealth = null;

        // wyczyść ruch po zakończeniu walki
        CancelMovement();
    }

    /// <summary>Czy pasek akcji jest naładowany (można wykonać akcję bronią, np. zbudować mur).</summary>
    public bool IsActionReady()
    {
        GetAttackStats(out _, out float cd, out _);
        return !windingUp && Time.time >= lastAttackTime + cd;
    }

    /// <summary>Wykonano akcję (np. budowę): pasek ładowania zaczyna się od zera.</summary>
    public void StartActionCooldown()
    {
        CancelWindup();
        cooldownOverride = -1f;
        GetAttackStats(out _, out float cd, out _);
        lastAttackTime = Time.time;

        if (cooldownBar != null)
            cooldownBar.StartCooldown(cd);
    }

    /// <summary>Jak wyżej, ale z podanym czasem ładowania (np. kradzież: czas zestawu złodziejskiego, a nie nowej broni).</summary>
    public void StartActionCooldown(float seconds)
    {
        CancelWindup();
        cooldownOverride = seconds;
        lastAttackTime = Time.time;

        if (cooldownBar != null)
            cooldownBar.StartCooldown(seconds);
    }

    private void DoAttack(bool swingAnimated = false, bool overheadImpact = false)
    {
        if (selfHealth != null && selfHealth.CurrentHP <= 0) return;

        // bierzemy staty z broni (lub pięści) – już bez nadpisania po poprzedniej kradzieży
        cooldownOverride = -1f;
        GetAttackStats(out int finalDamage, out float finalCooldown, out _);

        // jeśli cel żyje → zadaj obrażenia
        if (currentTargetHealth != null && currentTargetHealth.CurrentHP > 0)
        {
            // każda broń atakuje po swojemu (cios, pocisk, ogień, spychanie, kradzież) – patrz WeaponAttacks
            WeaponConfig weaponBefore = inventory != null ? inventory.EquippedWeapon : null;
            var result = WeaponAttacks.AttackUnit(gameObject, inventory, currentTargetHealth, finalDamage, swingAnimated, overheadImpact);

            // kradzież: broń już jest inna, ale czekamy tyle, ile ładuje się zestaw złodziejski
            if (result == AttackResult.Stole)
                cooldownOverride = finalCooldown;
            // towarzysz złodziej zabrał nam broń tuż przed ciosem → uderzyliśmy pięścią, pasek ładuje się jak dla pięści
            else if (inventory != null && inventory.EquippedWeapon != weaponBefore)
                GetAttackStats(out _, out finalCooldown, out _);

            // start paska cooldownu
            if (cooldownBar != null)
            {
                cooldownBar.StartCooldown(finalCooldown);
            }

            // zapamiętaj czas ataku (musi być na końcu)
            lastAttackTime = Time.time;
        }
    }

    private void GetAttackStats(out int finalDamage, out float finalCooldown, out float finalRange)
    {
        GetAttackStatsBase(out finalDamage, out finalCooldown, out finalRange);

        var fx = GetComponent<UnitEffects>();
        if (fx == null) return;
        if (fx.HasPendingItem) finalRange = 1.6f;                                  // przedmiot używamy z sąsiedniego pola
        if (fx.SpeedFactor > 1f) finalCooldown /= fx.SpeedFactor;                  // eliksir szybkości
    }

    private void GetAttackStatsBase(out int finalDamage, out float finalCooldown, out float finalRange)
    {
        // fallback: wartości "bez broni" z inspektora
        finalDamage = damage;
        finalCooldown = cooldown;
        finalRange = attackRange;

        if (inventory == null) inventory = GetComponent<UnitInventory>();
        if (inventory == null) return;

        var weapon = inventory.EquippedWeapon;
        if (weapon == null) return;

        // broń nadpisuje staty
        finalDamage = weapon.damage;
        finalCooldown = cooldownOverride > 0f ? cooldownOverride : weapon.cooldownSeconds;
        finalRange = weapon.range;
    }

    private void ChaseTarget()
    {
        if (gridMover == null || currentTarget == null)
            return;

        Vector3 targetPos = currentTarget.position;

        // jeśli nie idziemy albo cel wyraźnie się przesunął → licz nową ścieżkę
        if (!gridMover.IsMoving() || Vector3.Distance(lastChaseTarget, targetPos) > reChaseDistance)
        {
            lastChaseTarget = targetPos;
            chasing = true;
            gridMover.RequestPathTo(targetPos);
        }
    }

    /// <summary>
    /// Reakcja na otrzymanie obrażeń
    /// </summary>
    private void OnDamagedBy(Transform attacker)
    {
        Debug.Log($"[PlayerMeleeAttack] OnDamagedBy od: {attacker?.name}, layer={attacker?.gameObject.layer}");
        if (attacker == null) return;

        // czy to wróg?
        if ((enemyLayers.value & (1 << attacker.gameObject.layer)) == 0)
            return;

        // 🔵 Zarejestruj moment otrzymania ciosu – od teraz przez
        // hitReactionDelay sekund NIE możemy wykonać swojego ataku.
        lastHitTime = Time.time;
        Debug.Log("[PlayerMeleeAttack] lastHitTime ustawiony = " + lastHitTime);

        // 🔒 Jeśli JUŻ jesteśmy w trybie walki (z kimkolwiek),
        // NIE zmieniamy celu – priorytet ma aktualny target / rozkaz gracza.
        if (inCombat)
            return;

        // 📏 dystans do napastnika
        float dist = Vector2.Distance(transform.position, attacker.position);

        GetAttackStats(out _, out _, out float finalRange);

        if (dist <= finalRange)
        {
            StartCombat(attacker, false);
        }
    }
}
