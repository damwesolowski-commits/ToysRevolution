using UnityEngine;

[RequireComponent(typeof(GridMover))]
public class GridMoverAnimatorDriver : MonoBehaviour, IUndoAware
{
    [Header("References")]
    [SerializeField] private Animator animator;

    [Header("Animator parameter names")]
    [SerializeField] private string moveXParam = "MoveX";
    [SerializeField] private string moveYParam = "MoveY";
    [SerializeField] private string speedParam = "Speed";

    [Header("Tuning")]
    [Tooltip("Jak mały ruch na klatkę uznajemy za 'zero' (żeby nie gubić kierunku).")]
    [SerializeField] private float deltaEps = 0.00005f;

    private const float WalkDiagonalTurnSeconds = 0.08f;
    private const float WalkTurnSeconds = 0.1f;
    private const float WalkUTurnSeconds = 0.18f;
    internal static float WalkTurnDuration(int steps) => steps switch
    {
        1 => WalkDiagonalTurnSeconds,
        4 => WalkUTurnSeconds,
        _ => WalkTurnSeconds
    };

    private static readonly Vector2Int[] WalkDirections =
    {
        new(0, -1), new(1, -1), new(1, 0), new(1, 1),
        new(0, 1), new(-1, 1), new(-1, 0), new(-1, -1)
    };

    [UndoIgnore] private int spriteFacingIndex = -1;
    [UndoIgnore] private int turnFromIndex;
    [UndoIgnore] private int turnTargetIndex;
    [UndoIgnore] private float turnStart;
    [UndoIgnore] private SpriteRenderer turnOverlay;

    private GridMover mover;
    private Vector3 lastPos;
    private SpriteRenderer body;
    [UndoIgnore] private SpriteRenderer groundShadow;
    [UndoIgnore] private UnitHitReaction hitReaction;
    [UndoIgnore] private bool priorityHeadReaction;
    [UndoIgnore] private Sprite[] pickupFrames;
    [UndoIgnore] private WeaponConfig pickupWeapon;
    [UndoIgnore] private bool pickupIsCollectible;
    [UndoIgnore] private SpriteRenderer pickupRecovery;
    [UndoIgnore] private Vector2Int pickupReturnFacing;
    [UndoIgnore] private Sprite[] pickupReturnFrames;
    [UndoIgnore] private float pickupStart;
    [UndoIgnore] private Vector3 pickupAnchor;
    [UndoIgnore] private float pickupDuration;
    [UndoIgnore] private SpriteRenderer pickupOnGround;
    [UndoIgnore] private AudioClip pickupBurp;
    [UndoIgnore] private bool pickupBurped;

    public bool IsPickingUpWeapon => IsPlayingPickup && !pickupIsCollectible;
    public bool IsPlayingPickup => pickupFrames != null && Time.time - pickupStart < pickupDuration;

    public void PlayStarPickup() => PlayCollectiblePickup("Star", 40, 0, Vector2Int.down);

    public void PlayChocolatePickup() => PlayCollectiblePickup("Chocolate", 40, 6, Vector2Int.down);

    public void PlaySolventPickup() => PlayCollectiblePickup("Solvent", 40, 6, Vector2Int.down);

    public void PlayOrangePaintPickup() => PlayCollectiblePickup("OrangePaint", 40, 6, Vector2Int.down);

    public void PlaySpeedElixirPickup() => PlayCollectiblePickup("SpeedElixir", 40, 0, Vector2Int.down);

    public void PlayMilkPickup() => PlayCollectiblePickup("Milk", 40, 0, Vector2Int.down);

    public void PlayMapPiecePickup() => PlayCollectiblePickup("MapPiece", 40, 0, Vector2Int.down);

    public void PlayEnvelopePickup(Sprite envelope)
    {
        string clip = envelope?.name switch
        {
            "SecretEnvelope_Purple" => "PurpleEnvelope",
            "SecretEnvelope_Black" => "BlackEnvelope",
            "SecretEnvelope_Green" => "GreenEnvelope",
            "SecretEnvelope_Pink" => "PinkEnvelope",
            "SecretEnvelope_Red" => "RedEnvelope",
            "SecretEnvelope_Yellow" => "YellowEnvelope",
            _ => null
        };
        if (clip != null) PlayCollectiblePickup(clip, 40, 0, Vector2Int.down);
    }

    private void PlayCollectiblePickup(string clip, int frameCount, int returnFrameCount, Vector2Int? returnFacing = null)
    {
        if (!CompareTag("Player") || body == null || !body.enabled || body.forceRenderingOff ||
            !isActiveAndEnabled || mover == null || mover.IsInForcedMotion ||
            (jetpack != null && jetpack.IsFlying) || (death != null && death.IsDead))
            return;

        var frames = UnitMotion55.CollectiblePickupFrames(clip, frameCount);
        if (frames.Length == 0) return;

        ClearWeaponPickup();
        pickupFrames = frames;
        pickupIsCollectible = true;
        pickupBurp = clip == "Milk" ? Resources.Load<AudioClip>("UnitMotion55/MilkBurp") : null;
        pickupReturnFacing = returnFacing ?? mover.GetLastDirection();
        if (pickupReturnFacing == Vector2Int.zero) pickupReturnFacing = lastNonZeroDir;
        FaceDirection(pickupReturnFacing);
        pickupReturnFrames = UnitMotion55.CollectibleReturnFrames(clip, pickupReturnFacing, returnFrameCount);
        pickupDuration = UnitMotion55.WeaponPickupDuration;
        pickupStart = Time.time;
        pickupAnchor = transform.position;
        pickupWeapon = inventory != null ? inventory.EquippedWeapon : null;
        strikeFrames = null;
        idleGestures?.Reset();
    }

    public void PlayWeaponPickup(WeaponConfig equipped, SpriteRenderer floorSprite)
    {
        if (body == null || !body.enabled || body.forceRenderingOff || !isActiveAndEnabled ||
            mover == null || mover.IsInForcedMotion || (jetpack != null && jetpack.IsFlying) ||
            (death != null && death.IsDead))
            return;

        Vector2Int facing = mover.GetLastDirection();
        if (facing == Vector2Int.zero) facing = lastNonZeroDir;
        var frames = UnitMotion55.WeaponPickupFrames(equipped, facing);
        ClearWeaponPickup();
        pickupReturnFacing = Vector2Int.down;
        if (frames.Length == 0)
        {
            FaceDirection(pickupReturnFacing);
            return;
        }

        bool isPickaxe = equipped.HasAbility<PickaxeAbility>();
        if (facing != pickupReturnFacing)
        {
            var forwardFrames = UnitMotion55.WeaponPickupFrames(equipped, pickupReturnFacing);
            if (forwardFrames.Length == frames.Length)
            {
                // All directions share the same front-facing pose at the start of the settle.
                int settleFrame = isPickaxe ? 31 : 16;
                pickupReturnFrames = new Sprite[forwardFrames.Length - settleFrame];
                System.Array.Copy(forwardFrames, settleFrame, pickupReturnFrames, 0, pickupReturnFrames.Length);
            }
        }

        pickupDuration = UnitMotion55.WeaponPickupDuration;
        if (!isPickaxe && floorSprite != null && floorSprite.sprite != null)
        {
            // The prefab retires as soon as the inventory changes. Keep its image
            // at the original anchor until the baked hands make contact.
            pickupOnGround = ProtoFx.Make("WeaponBeforeGrip", floorSprite.sprite, floorSprite.transform.position,
                floorSprite.transform.lossyScale, floorSprite.color, floorSprite.sortingOrder, floorSprite.sortingLayerName);
            pickupOnGround.transform.rotation = floorSprite.transform.rotation;
            pickupOnGround.gameObject.layer = floorSprite.gameObject.layer;
            pickupOnGround.sharedMaterial = floorSprite.sharedMaterial;
            pickupOnGround.flipX = floorSprite.flipX;
            pickupOnGround.flipY = floorSprite.flipY;
        }

        FaceDirection(facing);
        pickupFrames = frames;
        pickupWeapon = equipped;
        pickupStart = Time.time;
        pickupAnchor = transform.position;
    }

    private void RemovePickupOnGround()
    {
        if (pickupOnGround == null) return;
        pickupOnGround.enabled = false;
        Destroy(pickupOnGround.gameObject);
        pickupOnGround = null;
    }

    private void ClearWeaponPickup()
    {
        pickupFrames = null;
        pickupWeapon = null;
        pickupIsCollectible = false;
        pickupBurp = null;
        pickupBurped = false;
        pickupReturnFrames = null;
        RemovePickupOnGround();
        if (pickupRecovery != null)
        {
            pickupRecovery.enabled = false;
            Destroy(pickupRecovery.gameObject);
            pickupRecovery = null;
        }
    }

    private void BlendPickupRecovery(Sprite normal, float remainingSeconds)
    {
        float blendSeconds = 2f * pickupDuration / pickupFrames.Length;
        if (remainingSeconds > blendSeconds || !body.enabled || body.forceRenderingOff) return;

        if (!pickupIsCollectible)
            normal = UnitMotion55.Frame(null, pickupWeapon, pickupReturnFacing, false, 0f, out _);
        if (normal == null) return;

        if (pickupRecovery == null)
        {
            pickupRecovery = ProtoFx.Make("PickupRecovery", normal, Vector3.zero, Vector3.one,
                Color.clear, body.sortingOrder + 1, body.sortingLayerName, body.transform);
            pickupRecovery.gameObject.layer = body.gameObject.layer;
            pickupRecovery.sharedMaterial = body.sharedMaterial;
        }

        Color tint = body.color;
        tint.a *= Mathf.SmoothStep(0f, 1f, 1f - remainingSeconds / blendSeconds);
        pickupRecovery.sprite = normal;
        pickupRecovery.flipX = body.flipX;
        pickupRecovery.flipY = body.flipY;
        pickupRecovery.color = tint;
    }

    public void PlayHitReaction(HitReactionKind reaction, Vector2 push, bool faceAttacker)
    {
        if (body == null || !body.enabled) return;
        ClearWeaponPickup();
        var appearance = enemy != null && !CompareTag("Player") ? enemy : null;
        var weapon = inventory != null ? inventory.EquippedWeapon : null;
        var pushDirection = WeaponAttacks.Dir8(push);
        if (faceAttacker && pushDirection != Vector2Int.zero)
            FaceDirection(-pushDirection);
        bool directed = reaction == HitReactionKind.Fist && pushDirection != Vector2Int.zero;
        bool mirrored = false;
        int firstFrame;
        var frames = directed
            ? UnitMotion55.DirectedReactionFrames(appearance, weapon, lastNonZeroDir, pushDirection, out firstFrame, out mirrored)
            : UnitMotion55.HeadReactionFrames(appearance, weapon, lastNonZeroDir, reaction == HitReactionKind.Overhead, out firstFrame);
        if (frames.Length == 0) return;
        if (hitReaction == null) hitReaction = UnitHitReaction.Create(body);
        bool enemyWithPickaxe = appearance != null && weapon != null && weapon.HasAbility<PickaxeAbility>();
        priorityHeadReaction = faceAttacker || reaction != HitReactionKind.Default || enemyWithPickaxe;
        hitReaction.Play(frames, firstFrame,
            directed ? UnitMotion55.DirectedReactionFrameCount : UnitMotion55.HeadReactionFrameCount, mirrored);
    }

    public void StopHitReaction()
    {
        SetOverheadSorting(false);
        if (hitReaction != null) hitReaction.Stop();
    }
    [UndoIgnore] private JetpackFlyer jetpack;
    private EnemyAI enemy;
    private UnitInventory inventory;
    private UnitDeathHandler death;
    private PlayerMeleeAttack melee;
    private UnitEffects effects;
    [UndoIgnore] private IdleGestures55 idleGestures;
    private float phase;
    [UndoIgnore] private float idleSeconds;
    private bool hasMoved;
    [UndoIgnore] private Sprite[] strikeFrames;
    [UndoIgnore] private bool fistStrike;
    [UndoIgnore] private WeaponConfig equippedStrike;
    [UndoIgnore] private bool overheadFist;
    private bool nextFistOverhead;

    // Przesunięcie stóp nad planszą z animacji Blendera, w jednostkach modelu.
    private static readonly float[] OverheadLunge =
        { 0f, -.12f, -.22f, -.06f, .37f, .72f, 1.40f, 2.13f, 2.82f, 3.39f, 3.20f, 2.92f, 1.71f, .68f, 0f };
    private static readonly Vector3 GroundShadowOrigin = Vector3.down * (56f / 198f);
    [UndoIgnore] private int? normalSortingOrder;

    private void SetOverheadSorting(bool overhead)
    {
        if (body == null) return;
        if (overhead && !normalSortingOrder.HasValue)
        {
            normalSortingOrder = body.sortingOrder;
            body.sortingOrder++;
        }
        else if (!overhead && normalSortingOrder.HasValue)
        {
            body.sortingOrder = normalSortingOrder.Value;
            normalSortingOrder = null;
        }
    }

    public void OnUndoBeforeRestore()
    {
        spriteFacingIndex = -1;
        if (turnOverlay != null) turnOverlay.enabled = false;
        ClearWeaponPickup();
        idleSeconds = 0f;
        idleGestures?.Reset();
        strikeFrames = null;
        SetOverheadSorting(false);
    }

    public void OnUndoRestored() { }

    private Vector3 OverheadShadowOffset(int frame)
    {
        float lunge = OverheadLunge[frame];
        bool diagonal = lastNonZeroDir.x != 0 && lastNonZeroDir.y != 0;
        if (diagonal) lunge += 2.34f * Mathf.Pow(Mathf.Max(0f, lunge) / 3.39f, 1.12f);
        Vector2 heading = ((Vector2)lastNonZeroDir).normalized;
        heading.y *= .819152f;
        return heading * (lunge * .82f * (320f / 9.6f / 198f));
    }
    [UndoIgnore] private float strikeStart;
    [UndoIgnore] private float strikeWindup;
    [UndoIgnore] private float strikeImpact = -1f;
    [UndoIgnore] private float strikeRecovery;
    [UndoIgnore] private int impactFrame;

    public bool BeginPickaxeSwing(float windup)
    {
        if (body == null || !isActiveAndEnabled) return false;
        var appearance = enemy != null && !CompareTag("Player") ? enemy : null;
        return BeginStrike(UnitMotion55.PickaxeFrames(appearance, lastNonZeroDir), false, windup, UnitMotion55.PickaxeImpactFrame);
    }

    public bool BeginWeaponSwing(WeaponConfig weapon, out float windup)
    {
        windup = UnitMotion55.PickaxeWindupSeconds;
        if (weapon.HasAbility<PickaxeAbility>()) return BeginPickaxeSwing(windup);
        if (!CompareTag("Player") || body == null || !isActiveAndEnabled) return false;

        windup = UnitMotion55.EquippedWindupSeconds(weapon);
        if (!BeginStrike(UnitMotion55.EquippedAttackFrames(weapon, lastNonZeroDir),
                false, windup, UnitMotion55.EquippedImpactFrame))
            return false;
        equippedStrike = weapon;
        return true;
    }

    public void ShowWeaponImpact() =>
        ShowPickaxeImpact(equippedStrike != null ? UnitMotion55.EquippedRecoverySeconds : UnitMotion55.PickaxeRecoverySeconds);

    public bool BeginFistSwing(out float windup)
    {
        windup = UnitMotion55.FistWindupSeconds;
        if (body == null || !isActiveAndEnabled) return false;
        var appearance = enemy != null && !CompareTag("Player") ? enemy : null;
        overheadFist = false;
        if (nextFistOverhead &&
            BeginStrike(UnitMotion55.OverheadFrames(appearance, lastNonZeroDir), true,
                UnitMotion55.OverheadWindupSeconds, UnitMotion55.OverheadImpactFrame))
        {
            windup = UnitMotion55.OverheadWindupSeconds;
            overheadFist = true;
            return true;
        }
        return BeginStrike(UnitMotion55.FistFrames(appearance, lastNonZeroDir), true,
            windup, UnitMotion55.FistImpactFrame);
    }

    private bool BeginStrike(Sprite[] frames, bool fist, float windup, int contact)
    {
        if (frames.Length == 0) return false;
        strikeFrames = frames;
        equippedStrike = null;
        fistStrike = fist;
        strikeStart = Time.time;
        strikeWindup = Mathf.Max(0.001f, windup);
        strikeImpact = -1f;
        impactFrame = contact;
        return true;
    }

    public void ShowPickaxeImpact(float recovery)
    {
        if (!fistStrike) ShowStrikeImpact(recovery);
    }

    public bool ShowFistImpact()
    {
        if (!fistStrike || strikeFrames == null || strikeImpact >= 0f) return false;
        ShowStrikeImpact(overheadFist ? UnitMotion55.OverheadRecoverySeconds : UnitMotion55.FistRecoverySeconds);
        nextFistOverhead = !overheadFist;
        return overheadFist;
    }

    private void ShowStrikeImpact(float recovery)
    {
        if (strikeFrames == null) return;
        strikeImpact = Time.time;
        strikeRecovery = Mathf.Max(0.001f, recovery);
        body.sprite = strikeFrames[impactFrame];
    }

    public void CancelPickaxeSwing()
    {
        if (!fistStrike) strikeFrames = null;
    }

    public void CancelFistSwing()
    {
        if (fistStrike) strikeFrames = null;
    }

    private Sprite StrikeFrame(out int frame)
    {
        frame = 0;
        if (strikeFrames == null) return null;
        if (strikeImpact < 0f)
        {
            float progress = Mathf.Clamp01((Time.time - strikeStart) / strikeWindup);
            frame = Mathf.Min((int)(progress * impactFrame), impactFrame - 1);
            return strikeFrames[frame];
        }

        float afterImpact = (Time.time - strikeImpact) / strikeRecovery;
        if (afterImpact >= 1f)
        {
            strikeFrames = null;
            return null;
        }
        int recoveryFrames = strikeFrames.Length - impactFrame;
        frame = impactFrame + (int)(afterImpact * recoveryFrames);
        return strikeFrames[frame];
    }

    // ostatni sensowny kierunek (dla idle + gdy delta chwilowo 0)
    private Vector2Int lastNonZeroDir = new Vector2Int(0, -1); // S

    private void Awake()
    {
        mover = GetComponent<GridMover>();
        if (animator == null) animator = GetComponentInChildren<Animator>();
        body = GetComponent<SpriteRenderer>();
        enemy = GetComponent<EnemyAI>();
        inventory = GetComponent<UnitInventory>();
        death = GetComponent<UnitDeathHandler>();
        if (CompareTag("Player"))
        {
            idleGestures = new IdleGestures55(isEnemy: false);
            melee = GetComponent<PlayerMeleeAttack>();
        }
        else if (enemy != null)
        {
            idleGestures = new IdleGestures55(isEnemy: true);
        }
        lastPos = transform.position;
    }

    /// <summary>Obraca postać w miejscu (np. Kucharz odwraca się do pola, na którym tworzy żołnierza).</summary>
    public void FaceDirection(Vector2Int dir)
    {
        if (dir != Vector2Int.zero)
            lastNonZeroDir = dir;
    }

    private void Start()
    {
        if (body == null) return;
        jetpack = GetComponent<JetpackFlyer>();
        effects = GetComponent<UnitEffects>();
        // Pivot sylwetki jest na wysokości 176 px, płaszczyzna stóp na 120 px.
        groundShadow = ProtoFx.Make("UnitGroundShadow", null, GroundShadowOrigin,
            Vector3.one, new Color(0.065f, 0.045f, 0.025f, 0.94f), -1, "Shadows", transform);
        groundShadow.gameObject.layer = gameObject.layer;
        if (enemy != null || animator == null) return;
        var idle = UnitMotion55.Frame(null, null, lastNonZeroDir, false, 0f, out _);
        if (idle == null) return;

        // Stary kontroler obsługuje tylko Idle i Walk. Nie pozwól, żeby drugie
        // źródło klatek nadpisywało postać przed obsługą trafień lub zapisu.
        if (TryGetComponent<AnimationVariantRandomizer>(out var variants))
            variants.enabled = false;
        animator.enabled = false;
    }

    private void OnDisable()
    {
        spriteFacingIndex = -1;
        if (turnOverlay != null) turnOverlay.enabled = false;
        ClearWeaponPickup();
        idleGestures?.Reset();
        StopHitReaction();
        strikeFrames = null;
        if (groundShadow != null) groundShadow.enabled = false;
    }

    private Vector2Int TurnSpriteFacing(Vector2Int facing, bool canTurn, out bool turning)
    {
        turning = false;
        if (!canTurn)
        {
            spriteFacingIndex = -1;
            return facing;
        }

        int target = System.Array.IndexOf(WalkDirections, facing);
        if (target < 0)
        {
            spriteFacingIndex = -1;
            return facing;
        }

        if (spriteFacingIndex < 0)
            spriteFacingIndex = turnFromIndex = turnTargetIndex = target;

        if (target != turnTargetIndex)
        {
            turnFromIndex = spriteFacingIndex;
            turnTargetIndex = target;
            turnStart = Time.time;
        }

        // Use the shorter arc, choosing a consistent direction for a U-turn.
        int turnSteps = (target - turnFromIndex + 8) % 8;
        if (turnSteps > 4) turnSteps -= 8;
        int distance = Mathf.Abs(turnSteps);
        float duration = WalkTurnDuration(distance);
        float progress = (Time.time - turnStart) / duration;
        turning = distance > 0 && progress < 1f;
        if (distance <= 1 || !turning)
            spriteFacingIndex = target;
        else
        {
            int intermediate = 1 + Mathf.FloorToInt(progress * (distance - 1));
            spriteFacingIndex = (turnFromIndex + (turnSteps < 0 ? -intermediate : intermediate) + 8) % 8;
        }

        return WalkDirections[spriteFacingIndex];
    }

    private void BlendDiagonalTurn(Sprite currentFrame, WeaponConfig weapon, EnemyAI appearance, bool showWalk)
    {
        if (turnOverlay != null) turnOverlay.enabled = false;
        if (spriteFacingIndex < 0 || currentFrame == null || !body.enabled || body.forceRenderingOff)
            return;

        int gap = Mathf.Abs(turnTargetIndex - turnFromIndex);
        if (gap != 1 && gap != WalkDirections.Length - 1) return;

        float progress = (Time.time - turnStart) / WalkDiagonalTurnSeconds;
        if (progress >= 1f) return;

        // Match the step or idle phase on both sides of the blend.
        Sprite previousFrame = UnitMotion55.Frame(appearance, weapon, WalkDirections[turnFromIndex],
            showWalk, phase, out _, idleSeconds);
        if (previousFrame == null || previousFrame == currentFrame) return;

        if (turnOverlay == null)
        {
            turnOverlay = ProtoFx.Make("FacingTurnBlend", previousFrame, Vector3.zero, Vector3.one,
                Color.clear, body.sortingOrder + 1, body.sortingLayerName, body.transform);
        }

        Color tint = body.color;
        tint.a *= 1f - Mathf.SmoothStep(0f, 1f, progress);
        turnOverlay.gameObject.layer = body.gameObject.layer;
        turnOverlay.sortingLayerID = body.sortingLayerID;
        turnOverlay.sortingOrder = body.sortingOrder + 1;
        turnOverlay.sharedMaterial = body.sharedMaterial;
        turnOverlay.sprite = previousFrame;
        turnOverlay.flipX = body.flipX;
        turnOverlay.flipY = body.flipY;
        turnOverlay.color = tint;
        turnOverlay.enabled = true;
    }

    // GridMover przesuwa postać w FixedUpdate. Pomiędzy krokami fizyki
    // utrzymujemy klatkę, a po zmianie prędkości stopy dalej nadążają za ruchem.
    private void LateUpdate()
    {
        Vector2 delta = transform.position - lastPos;
        lastPos = transform.position;
        if (body == null || mover == null || (death != null && death.IsDead))
        {
            spriteFacingIndex = -1;
            if (turnOverlay != null) turnOverlay.enabled = false;
            strikeFrames = null;
            ClearWeaponPickup();
            idleGestures?.Reset();
            StopHitReaction();
            if (groundShadow != null) groundShadow.enabled = false;
            return;
        }

        bool walking = mover.IsMoving() && !mover.IsPaused && mover.enabled;
        if (!walking || delta.sqrMagnitude > 1f)
        {
            phase = 0f;
            hasMoved = false;
        }
        else if (delta.sqrMagnitude > deltaEps * deltaEps)
        {
            int dx = Mathf.Abs(delta.x) > deltaEps ? (int)Mathf.Sign(delta.x) : 0;
            int dy = Mathf.Abs(delta.y) > deltaEps ? (int)Mathf.Sign(delta.y) : 0;
            FaceDirection(new Vector2Int(dx, dy));
            phase = Mathf.Repeat(phase + delta.magnitude, 1f);
            hasMoved = true;
        }

        var weapon = inventory != null ? inventory.EquippedWeapon : null;
        var appearance = enemy != null && CompareTag("Player") ? null : enemy;
        // A successful theft changes the inventory at impact. Finish showing that strike.
        bool invalidStrike = equippedStrike != null
            ? strikeImpact < 0f && weapon != equippedStrike
            : fistStrike ? weapon != null : weapon == null || !weapon.HasAbility<PickaxeAbility>();
        if (invalidStrike) strikeFrames = null;
        Sprite swing = StrikeFrame(out int swingFrame);
        if (pickupFrames != null &&
            (!IsPlayingPickup || weapon != pickupWeapon || swing != null || transform.position != pickupAnchor))
        {
            if (!IsPlayingPickup && transform.position == pickupAnchor && swing == null)
                FaceDirection(pickupReturnFacing);
            ClearWeaponPickup();
        }

        bool reacting = priorityHeadReaction && hitReaction != null && hitReaction.IsPlaying;
        bool overhead = swing != null && fistStrike && overheadFist && !reacting;
        SetOverheadSorting(overhead);
        bool canStandArmed = !mover.IsInForcedMotion && (jetpack == null || !jetpack.IsFlying);
        if (!canStandArmed || walking || pickupFrames != null || swing != null ||
            delta.sqrMagnitude > deltaEps * deltaEps)
            idleSeconds = 0f;
        else if (!GameHistory.IsPaused)
            idleSeconds += Time.deltaTime;
        bool playerFlying = appearance == null && jetpack != null && jetpack.IsFlying;
        bool showWalk = swing == null && pickupFrames == null && walking && hasMoved && !playerFlying;
        Vector2Int spriteFacing = pickupIsCollectible ? pickupReturnFacing : lastNonZeroDir;
        // A stationary turn can use the start of the windup without changing attack timing.
        bool canTurn = canStandArmed && pickupFrames == null && delta.sqrMagnitude <= 1f &&
            (swing == null || (!walking && strikeImpact < 0f)) &&
            !(hitReaction != null && hitReaction.IsPlaying);
        spriteFacing = TurnSpriteFacing(spriteFacing, canTurn, out bool turning);
        var frame = UnitMotion55.Frame(appearance, weapon, spriteFacing, showWalk,
            phase, out var shadowFrame, idleSeconds, canStandArmed || playerFlying);
        if (swing != null && (!turning || frame == null)) frame = swing;
        if (pickupFrames != null)
        {
            float elapsed = (Time.time - pickupStart) / pickupDuration;
            int pickupFrame = Mathf.Clamp((int)(elapsed * pickupFrames.Length), 0, pickupFrames.Length - 1);
            // Frame 32 of the authored 40-frame / two-second milk sequence.
            if (pickupBurp != null && !pickupBurped && elapsed >= 31f / 40f)
            {
                pickupBurped = true;
                AudioSource.PlayClipAtPoint(pickupBurp, transform.position, .6f);
            }
            if (pickupFrame >= UnitMotion55.WeaponPickupContactFrame)
                RemovePickupOnGround();
            BlendPickupRecovery(frame, pickupDuration - (Time.time - pickupStart));
            int returnIndex = pickupFrame - (pickupFrames.Length - (pickupReturnFrames?.Length ?? 0));
            frame = pickupReturnFrames != null && returnIndex >= 0 &&
                returnIndex < pickupReturnFrames.Length
                ? pickupReturnFrames[returnIndex]
                : pickupFrames[pickupFrame];
        }
        if (idleGestures != null)
        {
            bool idleRole = idleGestures.IsEnemy
                ? appearance != null && appearance.isActiveAndEnabled && appearance.CurrentTarget == null &&
                  (appearance.CurrentMode == EnemyAI.Mode.Idle || appearance.CurrentMode == EnemyAI.Mode.Patrol)
                : CompareTag("Player") && (melee == null || !melee.IsInCombat);
            bool canGesture = idleRole && !turning && frame != null && swing == null && pickupFrames == null && body.enabled && !body.forceRenderingOff &&
                mover.enabled && !mover.IsMoving() && !mover.IsPaused &&
                !mover.CommandsLocked && !mover.IsInForcedMotion &&
                delta.sqrMagnitude <= deltaEps * deltaEps && !GameHistory.IsPaused &&
                (hitReaction == null || !hitReaction.IsPlaying) &&
                (jetpack == null || !jetpack.IsFlying) &&
                (effects == null || (!effects.IsAsleep && !effects.HasPendingItem)) &&
                (weapon == null || weapon.holderSpriteOverride == null ||
                 UnitMotion55.WeaponIdleFrames(weapon, lastNonZeroDir).Length != 0);

            var gesture = idleGestures.Frame(canGesture, weapon, lastNonZeroDir, Time.time, appearance?.type);
            if (gesture != null) frame = gesture;
        }
        if (hitReaction != null && hitReaction.IsPlaying && walking && hasMoved && (swing == null || reacting))
            UnitMotion55.Frame(appearance, weapon, lastNonZeroDir, false, phase, out shadowFrame);
        if (groundShadow != null)
        {
            // Jetpack ma osobny efekt podczas lotu.
            bool visible = body.enabled && (!body.forceRenderingOff || (hitReaction != null && hitReaction.IsPlaying)) &&
                body.color.a > 0f &&
                shadowFrame != null && (jetpack == null || !jetpack.IsFlying);
            if (groundShadow.enabled != visible) groundShadow.enabled = visible;
            if (visible && groundShadow.sprite != shadowFrame) groundShadow.sprite = shadowFrame;
            groundShadow.transform.localPosition = GroundShadowOrigin +
                (overhead ? OverheadShadowOffset(swingFrame) : Vector3.zero);
        }
        if (frame != null)
        {
            if (body.sprite != frame) body.sprite = frame;
        }
        else if (animator != null && animator.isActiveAndEnabled)
        {
            animator.SetFloat(speedParam, walking ? 1f : 0f);
            animator.SetFloat(moveXParam, lastNonZeroDir.x);
            animator.SetFloat(moveYParam, lastNonZeroDir.y);
        }

        BlendDiagonalTurn(frame, weapon, appearance, showWalk);
        if (hitReaction != null) hitReaction.Refresh(swing == null || reacting);
    }
}
