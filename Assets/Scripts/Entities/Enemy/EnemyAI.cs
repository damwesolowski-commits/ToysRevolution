using System.Collections.Generic;
using UnityEngine;

/// <summary>Typ towarzysza (wroga) według GDD.</summary>
public enum EnemyType
{
    [InspectorName("Atakująco-powracający")] AttackReturn,
    [InspectorName("Atakujący")] Attack,
    [InspectorName("Strażnik")] Guard,
    [InspectorName("Generał")] General,
    [InspectorName("Pacyfista")] Pacifist,
    [InspectorName("Cwaniak")] Sly,
    [InspectorName("Złodziej")] Thief
}

public enum EnemyPatrolMode
{
    [InspectorName("W kółko")] Loop,
    [InspectorName("Tam i z powrotem")] PingPong
}

/// <summary>
/// ZACHOWANIE TOWARZYSZA (WROGA) – wszystkie 7 typów z GDD w jednym skrypcie. Typ wybiera się z listy w Inspectorze.
///
///  - Atakująco-powracający: stoi (albo chodzi po ścieżce); żołnierza w zasięgu ściga i atakuje, dopóki ten nie zginie
///    albo nie znajdzie się w miejscu niedostępnym; potem wraca na swoje miejsce (albo na ścieżkę).
///  - Atakujący: jak wyżej, ale po pościgu zostaje tam, gdzie pościg się skończył.
///  - Strażnik: ściga tylko żołnierzy stojących w jego polu pilnowania i sam z niego nie wychodzi
///    (pole = prostokąt między narożnikami „GuardArea/Corner A” i „Corner B”). Żołnierza w zasięgu ciosu atakuje zawsze.
///  - Generał: atakuje, a potem ucieka, dopóki ładuje się jego pasek akcji; potem atakuje znowu.
///  - Pacyfista: nie zaczepia nikogo. Zaatakowany (albo okradziony) ściga i atakuje tylko tego żołnierza.
///  - Cwaniak: zaczepia tylko żołnierzy ze słabszą bronią niż jego; wobec pozostałych zachowuje się jak pacyfista.
///  - Złodziej: gdy sam nie ma broni, zabiera broń pierwszemu żołnierzowi, z którym ma kontakt – zawsze zanim
///    ten zdąży go uderzyć. Poza tym jak atakująco-powracający.
///
/// Ustawienia (GDD): zasięg, pole pilnowania (strażnik), ścieżka, uzbrojenie (UnitInventory) i życie (Health).
/// Ścieżka: towarzysz chodzi ze swojego miejsca przez kolejne punkty (dzieci obiektu „PatrolPoints”) i w kółko
/// albo tam i z powrotem; bez punktów stoi w miejscu.
///
/// Cały stan jest w polach tego skryptu (bez korutyn), więc „Cofnij” i zapis gry
/// odtwarzają go same. Zasady pościgu z GDD (omijanie dziur, strzałek, kolców) nie są tu jeszcze zrobione –
/// trasę wyznacza GridMover tak jak dla wszystkich jednostek.
/// </summary>
[RequireComponent(typeof(GridMover))]
[RequireComponent(typeof(Health))]
public class EnemyAI : MonoBehaviour, IUndoAware
{
    public enum Mode { Idle, Patrol, Chase, Fight, Retreat, Return, Dodge }

    // ------------------------------------------------------------------
    //  Ustawienia
    // ------------------------------------------------------------------

    [Header("Typ towarzysza")]
    public EnemyType type = EnemyType.AttackReturn;

    [Header("Zasięg")]
    [Tooltip("Ile pól w każdą stronę (w poziomie, w pionie i po skosie) sięga wzrok towarzysza. " +
             "Obszar zauważania to kwadrat: 4 = kwadrat 9×9 pól z towarzyszem w środku.")]
    [Min(1)] public int detectionRange = 4;

    [Header("Ścieżka")]
    [Tooltip("Obiekt, którego dzieci są kolejnymi punktami ścieżki. Puste = obiekt podrzędny „PatrolPoints”. " +
             "Towarzysz chodzi ze swojego miejsca przez kolejne punkty. Bez punktów stoi w miejscu.")]
    public Transform patrolRoot;
    public EnemyPatrolMode patrolMode = EnemyPatrolMode.Loop;

    [Header("Pole pilnowania (tylko strażnik)")]
    [Tooltip("Dwa przeciwległe narożniki prostokąta. Puste = obiekty „GuardArea/Corner A” i „GuardArea/Corner B”.")]
    public Transform guardCornerA;
    public Transform guardCornerB;

    [Header("Walka bez broni")]
    public int bareDamage = 10;
    public float bareCooldown = 3f;
    public float bareRange = 1.6f;
    [Tooltip("Ile sekund po otrzymaniu ciosu towarzysz nie może zaatakować.")]
    public float hitReactionDelay = 1f;

    [Header("Generał: ucieczka, gdy ładuje się pasek akcji")]
    [Tooltip("Jak daleko (w polach) szuka miejsca do ucieczki.")]
    [Min(1f)] public float fleeDistance = 3f;

    [Header("Generał: unikanie kul i istot zabijających")]
    [Tooltip("Generał schodzi z drogi toczącym się kulom i istotom zabijającym (pająk, karaluch, duch) " +
             "i nie wyznacza tras przez pola, na które zaraz wjadą.")]
    public bool avoidMovingDangers = true;
    [Tooltip("Na ile sekund naprzód generał przewiduje ruch kul i istot.")]
    [Range(0.5f, 4f)] public float dangerLookAhead = 1.5f;

    [Header("Wygląd typu")]
    [Tooltip("Każdy typ ma ciało w swoim kolorze (obrazki w Resources/EnemyTypes/<Typ>.png). " +
             "Wyłącz, żeby zostawić obrazek ustawiony ręcznie w SpriteRenderer.")]
    public bool colorByType = true;
    [Tooltip("Prototypowy znaczek z nazwą typu pod towarzyszem.")]
    public bool showTypeBadge = true;
    [Tooltip("OPCJONALNIE: docelowa czapka tego typu. Gdy ustawiona, zastępuje znaczek.")]
    public Sprite hatSprite;
    public Vector2 hatOffset = new Vector2(0f, 0.38f);
    [Min(0.05f)] public float hatSize = 0.5f;

    // ------------------------------------------------------------------
    //  Stan (zapisywany przez „Cofnij” i zapis gry)
    // ------------------------------------------------------------------

    private const float GiveUpFar = 2.5f;    // tyle sekund stoi bez drogi do celu, zanim zrezygnuje
    private const float GiveUpNear = 6f;     // jak wyżej, gdy cel jest tuż obok (np. za plecami innego towarzysza)

    private bool initialized;
    private Mode mode;
    private GameObject target;
    private List<GameObject> provokers = new List<GameObject>();   // żołnierze, którzy go zaatakowali

    private Vector2Int homeTile;
    private List<Vector2Int> patrol = new List<Vector2Int>();
    private int patrolIndex;
    private int patrolDir = 1;
    private bool hasGuardArea;
    private Vector2Int guardMin, guardMax;
    private bool stayPut;                    // typ „atakujący” po zakończonym pościgu
    private volatile bool guardActive;       // strażnik w pościgu: trasy tylko w polu pilnowania (czyta to także wątek A*)

    private float attackCooldownLeft;        // > 0: pasek akcji się ładuje
    private float hitDelayLeft;
    private float repathIn;
    private float stuckTime;
    private float fleeThinkIn;
    private bool hasDestination;
    private Vector3 lastDestination;

    private GameObject ignoreTarget;         // cel, do którego nie dało się dojść
    private Vector2Int ignoreTile;
    private float ignoreLeft;
    private float ignoreSameTileLeft;

    [UndoIgnore] private GridMover mover;
    [UndoIgnore] private Health health;
    [UndoIgnore] private UnitInventory inventory;
    [UndoIgnore] private TntCarrier tnt;
    [UndoIgnore] private CooldownBar cooldownBar;
    [UndoIgnore] private GuardAreaProvider guardProvider;
    [UndoIgnore] private GameObject[] soldiers = new GameObject[0];
    [UndoIgnore] private float scanIn;
    [UndoIgnore] private Pathfinding.Seeker seeker;
    [UndoIgnore] private readonly HashSet<Vector2Int> danger = new HashSet<Vector2Int>();      // pola zagrożone (wszystkie)
    [UndoIgnore] private volatile HashSet<Vector2Int> dangerForPaths;                          // to samo bez pola generała – czyta wątek A*
    [UndoIgnore] private readonly List<Vector2Int> predictBuffer = new List<Vector2Int>();
    [UndoIgnore] private float dangerScanIn;
    private float dodgeThinkIn;

    [UndoIgnore] private GridMoverAnimatorDriver animatorDriver;
    [UndoIgnore] private GameObject windupTarget;
    [UndoIgnore] private Vector2Int windupDirection;
    [UndoIgnore] private float windupImpactAt;
    [UndoIgnore] private WeaponConfig windupWeapon;

    public void OnUndoBeforeRestore() => CancelMeleeWindup();
    public void OnUndoRestored() { }

    private void CancelMeleeWindup()
    {
        if (ReferenceEquals(windupTarget, null)) return;
        windupTarget = null;
        if (ReferenceEquals(windupWeapon, null))
            animatorDriver?.CancelFistSwing();
        else
            animatorDriver?.CancelPickaxeSwing();
        windupWeapon = null;
    }

    public Mode CurrentMode => mode;
    public GameObject CurrentTarget => target;

    // ------------------------------------------------------------------
    //  Życie komponentu
    // ------------------------------------------------------------------

    private void Awake()
    {
        mover = GetComponent<GridMover>();
        health = GetComponent<Health>();
        inventory = GetComponent<UnitInventory>();
        cooldownBar = GetComponentInChildren<CooldownBar>(true);
        if (health != null) health.OnDamagedBy += OnDamagedBy;

        ApplyTypeSprite();
        if (colorByType && hatSprite == null && mover != null && !TryGetComponent<GridMoverAnimatorDriver>(out _))
            gameObject.AddComponent<GridMoverAnimatorDriver>();
        if (hatSprite != null) BuildHat();
        else if (showTypeBadge && GetComponent<EnemyTypeBadge>() == null) gameObject.AddComponent<EnemyTypeBadge>();

        HideEditMarkers();
        AttachGuardProvider();

        // generał nie zaczyna kroku na pole, przez które zaraz przejedzie kula albo przejdzie istota zabijająca
        if (mover != null)
            mover.StepVeto = t => !(type == EnemyType.General && avoidMovingDangers && isActiveAndEnabled && danger.Contains(t));
    }

    private void Start()
    {
        Init();
    }

    private void OnDisable()
    {
        CancelMeleeWindup();
        // wyłączone zachowanie (sen, zielona farba, śmierć) nie ogranicza tras tej jednostki
        guardActive = false;
        if (seeker != null) seeker.traversableTags = -1;
    }

    private void OnDestroy()
    {
        if (health != null) health.OnDamagedBy -= OnDamagedBy;
        guardActive = false;
        if (guardProvider != null)
        {
            var seeker = GetComponent<Pathfinding.Seeker>();
            if (seeker != null && ReferenceEquals(seeker.traversalProvider, guardProvider)) seeker.traversalProvider = null;
        }
    }

    private Transform FindPatrolRoot()
    {
        return patrolRoot != null ? patrolRoot : transform.Find("PatrolPoints");
    }

    private Transform FindCorner(Transform assigned, string cornerName)
    {
        return assigned != null ? assigned : transform.Find("GuardArea/" + cornerName);
    }

    /// <summary>Zamienia punkty ścieżki i narożniki pola na pola mapy. Robione raz – punkty są dziećmi towarzysza.</summary>
    private void Init()
    {
        if (initialized) return;
        if (mover == null) mover = GetComponent<GridMover>();

        homeTile = TileOf(transform.position);

        // ścieżka: miejsce startu, a potem kolejne punkty (dzieci obiektu „PatrolPoints”)
        patrol.Clear();
        Transform root = FindPatrolRoot();
        if (root != null && root != transform && root.childCount > 0)
        {
            patrol.Add(homeTile);
            for (int i = 0; i < root.childCount; i++)
            {
                Vector2Int t = TileOf(root.GetChild(i).position);
                if (patrol[patrol.Count - 1] != t) patrol.Add(t);
            }
        }
        if (patrolMode == EnemyPatrolMode.Loop && patrol.Count > 1 && patrol[patrol.Count - 1] == patrol[0])
            patrol.RemoveAt(patrol.Count - 1);
        if (patrol.Count < 2) patrol.Clear();   // wszystkie punkty pod towarzyszem = brak ścieżki, stoi w miejscu
        patrolIndex = 0;
        patrolDir = 1;

        hasGuardArea = false;
        Transform a = FindCorner(guardCornerA, "Corner A");
        Transform b = FindCorner(guardCornerB, "Corner B");
        if (a != null && b != null)
        {
            Vector2Int ta = TileOf(a.position), tb = TileOf(b.position);
            guardMin = Vector2Int.Min(ta, tb);
            guardMax = Vector2Int.Max(ta, tb);
            hasGuardArea = type == EnemyType.Guard;
        }
        if (type == EnemyType.Guard && !hasGuardArea)
            Debug.LogWarning("[EnemyAI] " + name + ": strażnik bez pola pilnowania (brak narożników „GuardArea/Corner A” i „Corner B”) " +
                             "– zachowuje się jak atakująco-powracający.", this);
        else if (hasGuardArea && !InGuardArea(homeTile))
            Debug.LogWarning("[EnemyAI] " + name + ": strażnik stoi poza swoim polem pilnowania.", this);

        initialized = true;
    }

    /// <summary>
    /// Znaczniki punktów ścieżki i narożników pola są tylko do edycji mapy – w grze ich nie widać
    /// (także w gotowej grze, gdzie EditorOnlyMarker nie działa). Robione w Awake, czyli także po wczytaniu zapisu.
    /// </summary>
    private void HideEditMarkers()
    {
        Transform root = FindPatrolRoot();
        if (root != null && root != transform) HideMarkers(root);
        Transform a = FindCorner(guardCornerA, "Corner A");
        Transform b = FindCorner(guardCornerB, "Corner B");
        if (a != null && a != transform) HideMarkers(a);
        if (b != null && b != transform) HideMarkers(b);
    }

    private static void HideMarkers(Transform root)
    {
        foreach (var r in root.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
    }

    /// <summary>Ciało w kolorze typu: obrazek Resources/EnemyTypes/&lt;Typ&gt;.png (np. Guard.png).</summary>
    public void ApplyTypeSprite()
    {
        if (!colorByType) return;
        var body = GetComponent<SpriteRenderer>();
        if (body == null) return;
        var sprite = Resources.Load<Sprite>("EnemyTypes/" + type);
        if (sprite != null && body.sprite != sprite) body.sprite = sprite;
    }

#if UNITY_EDITOR
    private void OnValidate()
    {
        // zmiana typu w Inspectorze od razu zmienia kolor w oknie Scene
        if (Application.isPlaying) return;
        UnityEditor.EditorApplication.delayCall += () =>
        {
            if (this == null) return;
            var body = GetComponent<SpriteRenderer>();
            Sprite before = body != null ? body.sprite : null;
            ApplyTypeSprite();
            if (body != null && body.sprite != before) UnityEditor.EditorUtility.SetDirty(body);
        };
    }
#endif

    private void BuildHat()
    {
        var body = DeathAnimations.FindBodyRenderer(gameObject);
        if (body == null) body = GetComponent<SpriteRenderer>();
        var go = new GameObject("TypeHat");
        go.transform.SetParent(transform, false);
        go.transform.localPosition = new Vector3(hatOffset.x, hatOffset.y, 0f);
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = hatSprite;
        float size = Mathf.Max(hatSprite.bounds.size.x, hatSprite.bounds.size.y);
        go.transform.localScale = Vector3.one * (size > 0.0001f ? hatSize / size : 1f);
        if (body != null)
        {
            sr.sortingLayerID = body.sortingLayerID;
            sr.sortingOrder = body.sortingOrder + 2;
        }
    }

    // ------------------------------------------------------------------
    //  Główna pętla
    // ------------------------------------------------------------------

    private void Update()
    {
        if (!initialized) { Init(); if (!initialized) return; }
        if (GameHistory.IsPaused || GameHistory.IsRestoring) return;   // gra stoi po cofnięciu / wczytaniu
        if (health != null && health.CurrentHP <= 0) return;

        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        if (attackCooldownLeft > 0f) attackCooldownLeft -= dt;
        if (hitDelayLeft > 0f) hitDelayLeft -= dt;
        if (repathIn > 0f) repathIn -= dt;
        if (fleeThinkIn > 0f) fleeThinkIn -= dt;
        if (ignoreLeft > 0f) ignoreLeft -= dt;
        if (ignoreSameTileLeft > 0f) ignoreSameTileLeft -= dt;

        if (guardProvider == null) AttachGuardProvider();
        UpdateAllowedTags();

        // 🧨 bieg z podpaloną beczką TNT prowadzi TntCarrier
        if (tnt == null) tnt = GetComponent<TntCarrier>();
        if (tnt != null && tnt.IsCommitted)
        {
            CancelMeleeWindup();
            return;
        }

        bool scanned = false;
        scanIn -= dt;
        if (scanIn <= 0f)
        {
            scanIn = 0.2f;
            scanned = true;
            soldiers = GameObject.FindGameObjectsWithTag("Player");
            PruneProvokers();
        }

        if (type == EnemyType.Thief) StealOnContact();

        // generał: najpierw schodzi z drogi kulom i istotom zabijającym
        if (type == EnemyType.General && avoidMovingDangers)
        {
            UpdateDanger(dt);
            if (Dodge(dt))
            {
                CancelMeleeWindup();
                return;
            }
        }
        else if (dangerForPaths != null)
        {
            dangerForPaths = null;
            danger.Clear();
        }

        if (target != null && !IsValidTarget(target, false)) LoseTarget(false);
        if (target == null && scanned)
        {
            GameObject found = FindTarget();
            if (found != null) Acquire(found);
        }

        if (target != null) Engage(dt);
        else Routine(dt);
    }

    // ------------------------------------------------------------------
    //  Wybór celu
    // ------------------------------------------------------------------

    private GameObject FindTarget()
    {
        GameObject best = null;
        float bestSqr = float.MaxValue;
        Vector3 me = transform.position;
        for (int i = 0; i < soldiers.Length; i++)
        {
            GameObject s = soldiers[i];
            if (!IsValidTarget(s, true)) continue;
            float d = ((Vector2)(s.transform.position - me)).sqrMagnitude;
            if (d < bestSqr) { bestSqr = d; best = s; }
        }
        return best;
    }

    /// <summary>
    /// Czy ten żołnierz może być celem. acquiring = dopiero go zauważamy (musi być w zasięgu);
    /// cel już ścigany zostaje celem także poza zasięgiem (GDD: towarzysz nie przestaje ścigać).
    /// </summary>
    private bool IsValidTarget(GameObject go, bool acquiring)
    {
        if (go == null || go == gameObject || !go.activeInHierarchy) return false;
        if (!go.CompareTag("Player")) return false;
        var hp = go.GetComponent<Health>();
        if (hp == null || hp.CurrentHP <= 0) return false;
        if (Camouflage.IsHiddenFrom(go, transform)) return false;   // 🌳 kamuflaż: widać go dopiero z 1 pola

        Vector2Int tt = TileOf(go.transform.position);
        switch (type)
        {
            case EnemyType.Pacifist:
                if (!provokers.Contains(go)) return false;
                break;
            case EnemyType.Sly:
                if (!provokers.Contains(go) && !IsWeaker(go)) return false;
                break;
            case EnemyType.Guard:
                if (hasGuardArea && !InGuardArea(tt) && !InAttackReach(go)) return false;
                break;
        }

        if (acquiring)
        {
            // cel, do którego przed chwilą nie dało się dojść: czekamy, aż ruszy się z miejsca
            if (go == ignoreTarget && (ignoreLeft > 0f || (ignoreSameTileLeft > 0f && tt == ignoreTile))) return false;

            // obszar zauważania: kwadrat (2·zasięg+1) × (2·zasięg+1) pól wokół towarzysza
            Vector2Int me = TileOf(transform.position);
            if (Mathf.Abs(tt.x - me.x) > detectionRange || Mathf.Abs(tt.y - me.y) > detectionRange) return false;
        }
        return true;
    }

    private void Acquire(GameObject go)
    {
        target = go;
        hasDestination = false;
        stuckTime = 0f;
        repathIn = 0f;
        fleeThinkIn = 0f;
        mode = Mode.Chase;
    }

    /// <summary>Koniec pościgu. unreachable = do celu nie dało się dojść (przez chwilę go nie zauważamy).</summary>
    private void LoseTarget(bool unreachable)
    {
        CancelMeleeWindup();
        if (unreachable && target != null)
        {
            ignoreTarget = target;
            ignoreTile = TileOf(target.transform.position);
            ignoreLeft = 1.5f;
            ignoreSameTileLeft = 10f;
        }
        target = null;
        hasDestination = false;
        stuckTime = 0f;
        SetGuardActive(false);
        StopMoving();
        if (type == EnemyType.Attack) stayPut = true;   // „atakujący” nie wraca na swoje miejsce
        mode = Mode.Idle;
    }

    private void PruneProvokers()
    {
        for (int i = provokers.Count - 1; i >= 0; i--)
        {
            GameObject p = provokers[i];
            if (p == null) { provokers.RemoveAt(i); continue; }
            var hp = p.GetComponent<Health>();
            if (hp != null && hp.CurrentHP <= 0) provokers.RemoveAt(i);
        }
    }

    /// <summary>Czy żołnierz ma słabszą broń niż ten towarzysz (cwaniak).</summary>
    private bool IsWeaker(GameObject soldier)
    {
        GetAttackStats(out int mine, out _, out _);
        return DamageOf(soldier) < mine;
    }

    private static int DamageOf(GameObject unit)
    {
        var inv = unit.GetComponent<UnitInventory>();
        if (inv != null && inv.EquippedWeapon != null) return inv.EquippedWeapon.damage;
        var pm = unit.GetComponent<PlayerMeleeAttack>();
        if (pm != null) return pm.damage;
        var ai = unit.GetComponent<EnemyAI>();
        return ai != null ? ai.bareDamage : 10;
    }

    // ------------------------------------------------------------------
    //  Walka i pościg
    // ------------------------------------------------------------------

    private void Engage(float dt)
    {
        GetAttackStats(out _, out _, out float range);
        Transform tt = target.transform;
        float dist = Vector2.Distance(transform.position, tt.position);
        bool inRange = dist <= range && WeaponAttacks.CanAttackFromHere(transform, tt, inventory);
        WeaponConfig weapon = inventory != null ? inventory.EquippedWeapon : null;

        if (!ReferenceEquals(windupTarget, null))
        {
            var direction = WeaponAttacks.Dir8(tt.position - transform.position);
            if (!inRange || target != windupTarget || direction != windupDirection || hitDelayLeft > 0f ||
                attackCooldownLeft > 0f || mover.IsMoving() || !ReferenceEquals(weapon, windupWeapon))
            {
                CancelMeleeWindup();
            }
            else
            {
                if (Time.time >= windupImpactAt)
                {
                    windupTarget = null;
                    windupWeapon = null;
                    if (weapon != null)
                    {
                        animatorDriver.ShowWeaponImpact();
                        DoAttack(swingAnimated: true);
                    }
                    else
                    {
                        bool overheadImpact = animatorDriver.ShowFistImpact();
                        DoAttack(swingAnimated: true, overheadImpact: overheadImpact);
                    }
                }
                return;
            }
        }

        // 🧨 beczka TNT: zamiast ciosu atak z podpaleniem i biegiem
        if (inRange && tnt != null && tnt.HasTnt)
        {
            var tgm = target.GetComponent<GridMover>();
            tnt.StartAttack(tgm != null ? tgm.GetCurrentTile() : TileOf(tt.position));
            return;
        }

        // generał: po ataku ucieka, dopóki ładuje się pasek akcji
        if (type == EnemyType.General && attackCooldownLeft > 0f)
        {
            Retreat();
            return;
        }

        if (inRange)
        {
            mode = Mode.Fight;
            SetGuardActive(false);
            if (hasDestination || mover.IsMoving())
            {
                StopMoving();
                hasDestination = false;
            }
            stuckTime = 0f;
            if (attackCooldownLeft <= 0f && hitDelayLeft <= 0f)
            {
                if (weapon == null || weapon.HasAbility<PickaxeAbility>() || ActionMotion55.WeaponAction(weapon) != null)
                {
                    if (mover.IsMoving()) return;
                    if (BeginMeleeWindup(weapon, WeaponAttacks.Dir8(tt.position - transform.position)))
                        return;
                }
                DoAttack();
            }
            return;
        }

        // strażnik nie goni żołnierza, który wyszedł z pola pilnowania
        if (type == EnemyType.Guard && hasGuardArea && !InGuardArea(TileOf(tt.position)))
        {
            LoseTarget(false);
            return;
        }

        Chase(dt, dist);
    }

    private bool BeginMeleeWindup(WeaponConfig weapon, Vector2Int direction)
    {
        if (animatorDriver == null) animatorDriver = GetComponent<GridMoverAnimatorDriver>();
        if (animatorDriver == null) return false;

        animatorDriver.FaceDirection(direction);
        float windup = UnitMotion55.PickaxeWindupSeconds;
        bool started = weapon == null
            ? animatorDriver.BeginFistSwing(out windup)
            : animatorDriver.BeginWeaponSwing(weapon, out windup);
        if (!started) return false;

        windupTarget = target;
        windupDirection = direction;
        windupWeapon = weapon;
        windupImpactAt = Time.time + windup;
        return true;
    }

    private void DoAttack(bool swingAnimated = false, bool overheadImpact = false)
    {
        var victim = target.GetComponent<Health>();
        if (victim == null || victim.CurrentHP <= 0) return;

        GetAttackStats(out int dmg, out float cd, out _);

        // każda broń atakuje po swojemu (cios, pocisk, ogień, spychanie, kradzież) – patrz WeaponAttacks
        var result = WeaponAttacks.AttackUnit(gameObject, inventory, victim, dmg, swingAnimated, overheadImpact);
        if (result == AttackResult.None) return;

        // pasek akcji ładuje się tyle, ile broń, którą wykonano atak (po kradzieży zestawem: czas zestawu)
        attackCooldownLeft = cd;
        if (cooldownBar != null) cooldownBar.StartCooldown(cd);
    }

    private void GetAttackStats(out int dmg, out float cd, out float range)
    {
        dmg = bareDamage;
        cd = bareCooldown;
        range = bareRange;

        if (inventory == null) inventory = GetComponent<UnitInventory>();
        WeaponConfig weapon = inventory != null ? inventory.EquippedWeapon : null;
        if (weapon == null) return;

        dmg = weapon.damage;
        cd = weapon.cooldownSeconds;
        range = weapon.range;
    }

    private void Chase(float dt, float dist)
    {
        mode = Mode.Chase;
        SetGuardActive(true);

        if (repathIn <= 0f)
        {
            // zasady pościgu z GDD: czy po drodze są pułapki i czy obejście mieści się w zasięgu
            Vector2Int goal = target.GetComponent<GridMover>() is GridMover tgm ? tgm.GetCurrentTile() : TileOf(target.transform.position);
            ChasePlan plan = PlanChase(mover.GetCurrentTile(), goal, out Vector2Int waypoint);
            if (plan == ChasePlan.Abort)
            {
                LoseTarget(true);
                return;
            }

            Vector3 dest = plan == ChasePlan.Waypoint ? TileCenter(waypoint) : target.transform.position;
            bool moved = !hasDestination || Vector2.Distance(dest, lastDestination) > 0.5f;
            if (moved || !mover.IsMoving()) RequestPath(dest, moved ? 0.25f : 0.5f);
            else repathIn = 0.25f;
        }

        // nie ma drogi do celu (stoi i nie zbliża się) → rezygnuje i wraca
        if (mover.IsMoving()) stuckTime = 0f;
        else stuckTime += dt;
        if (stuckTime > (dist <= 2.5f ? GiveUpNear : GiveUpFar)) LoseTarget(true);
    }

    // ------------------------------------------------------------------
    //  Zasady pościgu (GDD): pułapki na drodze i obejście w zasięgu
    // ------------------------------------------------------------------

    private enum ChasePlan { Direct, Waypoint, Abort }
    private enum TileKind { Blocked, Safe, Spike, Hazard }

    private const int PlanMargin = 8;   // o ile pól poza prostokąt „towarzysz–cel” sięga szukanie drogi

    /// <summary>
    /// GDD: „Jeżeli podczas pogoni towarzysz natrafi na dziury, bagno, przepaść, płytę indukcyjną lub strzałki, to je omija.
    /// Jeżeli nie będzie mógł ich ominąć, zaprzestaje pościgu. Kolce omija, a gdy nie może – wchodzi na nie.
    /// Towarzysz może skorzystać z ominięcia tylko wtedy, kiedy znajduje się ono w jego zasięgu.”
    ///
    /// Jak to liczymy: najkrótsza droga do celu bez omijania czegokolwiek (tylko mury i skały ją blokują).
    /// Pierwsza pułapka na tej drodze:
    ///  - poza zasięgiem towarzysza → idzie tą drogą do pola przed pułapką (Waypoint) i decyduje, gdy do niej dojdzie;
    ///  - w zasięgu → szuka obejścia (od pola przed pułapką do pola za nią) tylko po polach w swoim zasięgu (kwadrat);
    ///    jest obejście → zwykła trasa A* do celu, która omija pułapki (Direct);
    ///    nie ma: pole zabijające / strzałka → koniec pościgu (Abort), same kolce → wchodzi na kolce (Waypoint).
    /// </summary>
    private ChasePlan PlanChase(Vector2Int me, Vector2Int goal, out Vector2Int waypoint)
    {
        waypoint = goal;
        if (me == goal) return ChasePlan.Direct;

        // 1) najkrótsza droga bez omijania pułapek
        var box = new RectInt(Mathf.Min(me.x, goal.x) - PlanMargin, Mathf.Min(me.y, goal.y) - PlanMargin,
                              Mathf.Abs(me.x - goal.x) + PlanMargin * 2 + 1, Mathf.Abs(me.y - goal.y) + PlanMargin * 2 + 1);
        List<Vector2Int> free = FindTilePath(me, goal, box, false, false);
        if (free == null) return ChasePlan.Direct;   // mury – tym zajmie się A* i rezygnacja po czasie

        // 2) pierwsza pułapka na tej drodze
        int i = -1;
        for (int k = 1; k < free.Count; k++)
            if (KindOf(free[k]) != TileKind.Safe) { i = k; break; }
        if (i < 0) return ChasePlan.Direct;

        bool deadly = false;
        int j = i;
        while (j < free.Count && KindOf(free[j]) != TileKind.Safe)
        {
            if (KindOf(free[j]) == TileKind.Hazard) deadly = true;
            j++;
        }
        if (j >= free.Count)
        {
            // cel stoi na pułapce (np. żołnierz na Jetpacku nad dziurą): na kolce można wejść, na resztę nie
            if (!deadly) return ChasePlan.Direct;
            return ChasePlan.Abort;
        }

        Vector2Int before = free[i - 1], after = free[j];

        // 3) pułapka jeszcze poza zasięgiem – podchodzimy do niej
        if (Chebyshev(free[i], me) > detectionRange)
        {
            waypoint = before;
            return before == me ? ChasePlan.Direct : ChasePlan.Waypoint;
        }

        // 4) obejście tylko po polach w zasięgu towarzysza
        var window = new RectInt(me.x - detectionRange, me.y - detectionRange, detectionRange * 2 + 1, detectionRange * 2 + 1);
        if (FindTilePath(before, after, window, true, true) != null) return ChasePlan.Direct;

        if (deadly) return ChasePlan.Abort;
        waypoint = free[i];   // same kolce bez obejścia w zasięgu: wchodzi na nie
        return ChasePlan.Waypoint;
    }

    private static int Chebyshev(Vector2Int a, Vector2Int b)
    {
        return Mathf.Max(Mathf.Abs(a.x - b.x), Mathf.Abs(a.y - b.y));
    }

    private static readonly Vector2Int[] Dirs8 =
    {
        new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1),
        new Vector2Int(1, 1), new Vector2Int(1, -1), new Vector2Int(-1, 1), new Vector2Int(-1, -1)
    };

    /// <summary>
    /// Najkrótsza droga po polach (8 kierunków, skos nie przecina rogu muru) w obrębie area (start i koniec mogą leżeć poza nim).
    /// avoidTraps = bez kolców, pól zabijających i strzałek. Null = brak drogi.
    /// </summary>
    private List<Vector2Int> FindTilePath(Vector2Int from, Vector2Int to, RectInt area, bool avoidTraps, bool endMayBeOutside)
    {
        var parent = new Dictionary<Vector2Int, Vector2Int>();
        var queue = new Queue<Vector2Int>();
        parent[from] = from;
        queue.Enqueue(from);
        bool found = false;

        while (queue.Count > 0 && parent.Count < 6000)
        {
            Vector2Int cur = queue.Dequeue();
            if (cur == to) { found = true; break; }
            for (int d = 0; d < Dirs8.Length; d++)
            {
                Vector2Int next = cur + Dirs8[d];
                if (parent.ContainsKey(next)) continue;
                bool isEnd = next == to;
                if (!area.Contains(next) && !(isEnd && endMayBeOutside)) continue;

                TileKind kind = KindOf(next);
                if (kind == TileKind.Blocked) continue;
                if (avoidTraps && kind != TileKind.Safe && !isEnd) continue;
                if (d >= 4 && (IsWall(new Vector2Int(next.x, cur.y)) || IsWall(new Vector2Int(cur.x, next.y)))) continue;

                parent[next] = cur;
                queue.Enqueue(next);
            }
        }
        if (!found) return null;

        var path = new List<Vector2Int>();
        for (Vector2Int t = to; ; t = parent[t])
        {
            path.Add(t);
            if (t == from) break;
        }
        path.Reverse();
        return path;
    }

    /// <summary>Węzeł grafu A* dla pola mapy (null = poza grafem).</summary>
    private static Pathfinding.GridNodeBase NodeAt(Vector2Int t)
    {
        var astar = AstarPath.active;
        var gg = astar != null && astar.data != null ? astar.data.gridGraph : null;
        if (gg == null) return null;
        Vector3 local = gg.transform.InverseTransform(new Vector3(t.x + 0.5f, t.y + 0.5f, 0f));
        int x = Mathf.FloorToInt(local.x), z = Mathf.FloorToInt(local.z);
        if (x < 0 || z < 0 || x >= gg.width || z >= gg.depth) return null;
        return gg.GetNode(x, z);
    }

    private static bool IsWall(Vector2Int t)
    {
        var node = NodeAt(t);
        if (node == null || !node.Walkable) return true;
        var tl = TileLogicManager.Instance;
        var cell = tl != null && tl.gridData != null ? tl.gridData.GetCell(t) : null;
        return cell != null && cell.isObstacleHard;
    }

    /// <summary>Rodzaj pola dla zasad pościgu (na podstawie znaczników pól w grafie A* – mosty są już uwzględnione).</summary>
    private TileKind KindOf(Vector2Int t)
    {
        var node = NodeAt(t);
        if (node == null || !node.Walkable) return TileKind.Blocked;
        var tl = TileLogicManager.Instance;
        var cell = tl != null && tl.gridData != null ? tl.gridData.GetCell(t) : null;
        if (cell == null || cell.isObstacleHard || cell.isObstacleSoft) return TileKind.Blocked;
        if (hasGuardArea && guardActive && !InGuardArea(t)) return TileKind.Blocked;

        var setter = GraphPenaltySetter.Instance;
        if (setter == null) return TileKind.Safe;
        uint tag = node.Tag;
        if (tag == setter.spikesTag) return TileKind.Spike;
        if (tag == setter.deadlyTag || tag == setter.arrowTag) return TileKind.Hazard;
        if (tag == setter.waterTag)
            return inventory != null && inventory.HasWeaponAbility<FloatAbility>() ? TileKind.Safe : TileKind.Hazard;
        return TileKind.Safe;
    }

    // ------------------------------------------------------------------
    //  Generał: unikanie kul i istot zabijających
    // ------------------------------------------------------------------

    /// <summary>Co 0,1 s: pola, przez które w ciągu dangerLookAhead sekund przetoczy się kula albo przejdzie istota zabijająca.</summary>
    private void UpdateDanger(float dt)
    {
        dangerScanIn -= dt;
        if (dangerScanIn > 0f) return;
        dangerScanIn = 0.1f;

        danger.Clear();
        predictBuffer.Clear();
        foreach (var ball in FindObjectsByType<RollingBall>(FindObjectsSortMode.None))
            if (ball != null) ball.PredictTiles(dangerLookAhead, predictBuffer);
        foreach (var kc in FindObjectsByType<KillerCreature>(FindObjectsSortMode.None))
            if (kc != null) kc.PredictTiles(dangerLookAhead, predictBuffer);
        for (int i = 0; i < predictBuffer.Count; i++) danger.Add(predictBuffer[i]);

        if (danger.Count == 0)
        {
            dangerForPaths = null;
            return;
        }
        // dla tras: bez pola, na którym generał stoi (inaczej A* nie miałby skąd wyjść)
        var forPaths = new HashSet<Vector2Int>(danger);
        forPaths.Remove(mover.GetCurrentTile());
        dangerForPaths = forPaths;   // nowy zbiór, nigdy nie zmieniany po przypisaniu – bezpieczny dla wątku A*
    }

    /// <summary>
    /// Generał stoi albo wchodzi na pole, przez które zaraz coś przejedzie → idzie na najbliższe bezpieczne pole.
    /// True = w tej klatce zajmuje się tylko unikaniem.
    /// </summary>
    private bool Dodge(float dt)
    {
        if (dodgeThinkIn > 0f) dodgeThinkIn -= dt;
        if (danger.Count == 0) return false;

        Vector2Int here = mover.GetCurrentTile();
        Vector2Int entering = mover.GetEnteringOrCurrentTile();
        if (!danger.Contains(here) && !danger.Contains(entering)) return false;

        mode = Mode.Dodge;
        SetGuardActive(false);
        stuckTime = 0f;
        if (dodgeThinkIn > 0f) return true;
        dodgeThinkIn = 0.25f;

        var tl = TileLogicManager.Instance;
        if (tl == null) return true;

        // najbliższe bezpieczne pole (krok po kroku po bezpiecznych polach, najwyżej 3 kroki)
        Vector2Int from = entering;
        var steps = new Dictionary<Vector2Int, int> { [from] = 0 };
        var queue = new Queue<Vector2Int>();
        queue.Enqueue(from);
        while (queue.Count > 0)
        {
            Vector2Int cur = queue.Dequeue();
            int s = steps[cur];
            if (cur != here && !danger.Contains(cur))
            {
                RequestPath(TileCenter(cur), 0f);
                return true;
            }
            if (s >= 3) continue;
            for (int i = 0; i < Dirs8.Length; i++)
            {
                Vector2Int next = cur + Dirs8[i];
                if (steps.ContainsKey(next) || !IsSafeTile(tl, next)) continue;
                if (i >= 4 && (IsWall(new Vector2Int(next.x, cur.y)) || IsWall(new Vector2Int(cur.x, next.y)))) continue;
                steps[next] = s + 1;
                queue.Enqueue(next);
            }
        }
        return true;   // nie ma dokąd uskoczyć – stoi (i ma nadzieję)
    }

    /// <summary>Generał: odsuwa się od celu na bezpieczne pole, jak najdalej od niego.</summary>
    private void Retreat()
    {
        mode = Mode.Retreat;
        SetGuardActive(false);
        stuckTime = 0f;
        if (fleeThinkIn > 0f) return;
        fleeThinkIn = 0.3f;

        Vector2Int me = mover.GetCurrentTile();
        if (!FindFleeTile(me, out Vector2Int best) || best == me) return;   // nie ma dokąd uciec – stoi

        Vector3 dest = TileCenter(best);
        if (!hasDestination || Vector2.Distance(dest, lastDestination) > 0.5f || !mover.IsMoving())
            RequestPath(dest, 0f);
    }

    private static readonly Vector2Int[] FleeDirs =
    {
        new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1)
    };

    /// <summary>
    /// Szuka pola ucieczki: najdalszego od żołnierza spośród pól, do których naprawdę da się dojść
    /// (krok po kroku po bezpiecznych polach, najwyżej fleeDistance kroków – nigdy „przez ścianę”).
    /// </summary>
    private bool FindFleeTile(Vector2Int me, out Vector2Int best)
    {
        best = me;
        var tl = TileLogicManager.Instance;
        if (tl == null || target == null) return false;

        Vector2 threat = target.transform.position;
        int maxSteps = Mathf.Max(1, Mathf.CeilToInt(fleeDistance));
        float bestScore = Vector2.Distance(TileCenter(me), threat);   // zostać w miejscu też jest wyjściem

        var steps = new Dictionary<Vector2Int, int>();
        var queue = new Queue<Vector2Int>();
        steps[me] = 0;
        queue.Enqueue(me);
        while (queue.Count > 0)
        {
            Vector2Int cur = queue.Dequeue();
            int s = steps[cur];
            if (s >= maxSteps) continue;
            for (int i = 0; i < FleeDirs.Length; i++)
            {
                Vector2Int next = cur + FleeDirs[i];
                if (steps.ContainsKey(next) || !IsSafeTile(tl, next)) continue;
                steps[next] = s + 1;
                queue.Enqueue(next);

                // im dalej od żołnierza, tym lepiej; przy remisie wygrywa dalsza droga
                float score = Vector2.Distance(TileCenter(next), threat) + (s + 1) * 0.05f;
                if (score > bestScore + 0.01f)
                {
                    bestScore = score;
                    best = next;
                }
            }
        }
        return true;
    }

    /// <summary>Pole, na które generał może bezpiecznie uciec (także przed kulą albo istotą zabijającą).</summary>
    private bool IsSafeTile(TileLogicManager tl, Vector2Int t)
    {
        if (tl.gridData == null || tl.gridData.GetCell(t) == null) return false;   // poza mapą
        Vector3 w = TileCenter(t);
        var cell = tl.GetCellDataAt(w);
        if (cell == null || !cell.walkable || cell.isObstacleHard || cell.isObstacleSoft) return false;
        if (cell.isSpike || cell.isArrow) return false;
        if (cell.isDeadly && !tl.IsTileNeutralized(w)) return false;
        if (tl.IsWaterTile(t)) return false;
        if (GridMover.IsTileOccupiedOrReservedByOther(t, mover)) return false;
        if (danger.Contains(t)) return false;   // generał: zaraz przejedzie tędy kula albo istota
        return true;
    }

    // ------------------------------------------------------------------
    //  Bez celu: ścieżka albo powrót na miejsce
    // ------------------------------------------------------------------

    private void Routine(float dt)
    {
        SetGuardActive(false);
        if (type == EnemyType.Attack && stayPut)
        {
            mode = Mode.Idle;
            return;
        }
        if (patrol.Count > 0) Patrol(dt);
        else ReturnHome(dt);
    }

    private void Patrol(float dt)
    {
        mode = Mode.Patrol;
        patrolIndex = Mathf.Clamp(patrolIndex, 0, patrol.Count - 1);
        Vector2Int me = mover.GetCurrentTile();
        Vector2Int goal = patrol[patrolIndex];

        if (me == goal && !mover.IsMoving())
        {
            if (patrol.Count < 2) return;   // jedyny punkt: stoi na nim
            AdvancePatrol();
            goal = patrol[patrolIndex];
            hasDestination = false;
            stuckTime = 0f;
        }

        // punkt, do którego nie da się dojść → następny
        if (!MoveToTile(goal, dt) && patrol.Count >= 2)
        {
            AdvancePatrol();
            hasDestination = false;
            stuckTime = 0f;
        }
    }

    private void AdvancePatrol()
    {
        if (patrolMode == EnemyPatrolMode.Loop)
        {
            patrolIndex = (patrolIndex + 1) % patrol.Count;
            return;
        }
        if (patrolIndex + patrolDir < 0 || patrolIndex + patrolDir >= patrol.Count) patrolDir = -patrolDir;
        patrolIndex = Mathf.Clamp(patrolIndex + patrolDir, 0, patrol.Count - 1);
    }

    private void ReturnHome(float dt)
    {
        Vector2Int me = mover.GetCurrentTile();
        if (me == homeTile)
        {
            hasDestination = false;
            stuckTime = 0f;
            if (!mover.IsMoving()) mode = Mode.Idle;
            return;
        }

        mode = Mode.Return;
        if (!MoveToTile(homeTile, dt))
        {
            // miejsce chwilowo niedostępne – spróbuje za chwilę
            stuckTime = 0f;
            repathIn = 2f;
        }
    }

    /// <summary>Idzie na wskazane pole. False = od dłuższego czasu stoi i nie może tam dojść.</summary>
    private bool MoveToTile(Vector2Int goal, float dt)
    {
        Vector3 dest = TileCenter(goal);
        bool changed = !hasDestination || Vector2.Distance(dest, lastDestination) > 0.01f;
        if (repathIn <= 0f && (changed || !mover.IsMoving()))
            RequestPath(dest, changed ? 0.1f : 0.7f);

        if (mover.IsMoving()) stuckTime = 0f;
        else stuckTime += dt;
        return stuckTime < 4f;
    }

    private void RequestPath(Vector3 dest, float throttle)
    {
        dest.z = transform.position.z;
        mover.RequestPathTo(dest);
        lastDestination = dest;
        hasDestination = true;
        repathIn = throttle;
    }

    private void StopMoving()
    {
        if (mover == null) return;
        mover.StopMoving();
        mover.ClearQueuedCommands();
    }

    // ------------------------------------------------------------------
    //  Reakcja na atak (pacyfista, cwaniak) i kradzież (złodziej)
    // ------------------------------------------------------------------

    private void OnDamagedBy(Transform attacker)
    {
        hitDelayLeft = hitReactionDelay;   // po otrzymaniu ciosu przez chwilę nie atakuje
        if (attacker == null) return;
        if (attacker.CompareTag("Player")) Provoke(attacker.gameObject);
    }

    /// <summary>Żołnierz zaatakował (albo okradł) tego towarzysza.</summary>
    private void Provoke(GameObject soldier)
    {
        if (soldier == null) return;
        if (!provokers.Contains(soldier)) provokers.Add(soldier);

        // zaatakowany pacyfista / cwaniak wie, kto go zaatakował – także gdy napastnik stoi poza zasięgiem
        if ((type == EnemyType.Pacifist || type == EnemyType.Sly) && target == null && isActiveAndEnabled &&
            initialized && IsValidTarget(soldier, false))
            Acquire(soldier);
    }

    /// <summary>Wołane, gdy żołnierz zabrał temu towarzyszowi broń (zestaw złodziejski) – liczy się jak atak.</summary>
    public static void NotifyRobbed(GameObject victim, GameObject thief)
    {
        if (victim == null || thief == null) return;
        var ai = victim.GetComponent<EnemyAI>();
        if (ai == null || !thief.CompareTag("Player")) return;
        ai.Provoke(thief);
    }

    /// <summary>Złodziej bez broni zabiera broń pierwszemu żołnierzowi, z którym ma kontakt.</summary>
    private void StealOnContact()
    {
        if (inventory == null || inventory.EquippedWeapon != null) return;
        for (int i = 0; i < soldiers.Length; i++)
            if (TryStealFrom(soldiers[i])) return;
    }

    private bool TryStealFrom(GameObject soldier)
    {
        if (soldier == null || !soldier.activeInHierarchy || !soldier.CompareTag("Player")) return false;
        if (inventory == null) inventory = GetComponent<UnitInventory>();
        if (inventory == null || inventory.EquippedWeapon != null) return false;
        if (health != null && health.CurrentHP <= 0) return false;

        var victim = soldier.GetComponent<Health>();
        if (victim == null || victim.CurrentHP <= 0) return false;
        var victimInv = soldier.GetComponent<UnitInventory>();
        if (victimInv == null || victimInv.EquippedWeapon == null) return false;
        if (Vector2.Distance(transform.position, soldier.transform.position) > bareRange) return false;

        if (!WeaponAttacks.StealBareHanded(gameObject, inventory, victim)) return false;

        // kradzież jest akcją: pasek akcji ładuje się od zera (czas jak dla gołych rąk)
        attackCooldownLeft = bareCooldown;
        if (cooldownBar != null) cooldownBar.StartCooldown(bareCooldown);
        return true;
    }

    /// <summary>
    /// Wołane tuż przed każdym atakiem (WeaponAttacks): towarzysz złodziej bez broni zabiera broń napastnikowi,
    /// ZANIM ten go uderzy (GDD). True = broń została zabrana, atak idzie już gołymi rękami.
    /// </summary>
    public static bool TryPreemptiveSteal(Health victim, GameObject attacker)
    {
        if (victim == null || attacker == null) return false;
        var ai = victim.GetComponent<EnemyAI>();
        if (ai == null || !ai.isActiveAndEnabled || ai.type != EnemyType.Thief) return false;
        return ai.TryStealFrom(attacker);
    }

    // ------------------------------------------------------------------
    //  Pole pilnowania strażnika
    // ------------------------------------------------------------------

    private bool InGuardArea(Vector2Int t)
    {
        return t.x >= guardMin.x && t.x <= guardMax.x && t.y >= guardMin.y && t.y <= guardMax.y;
    }

    private bool InAttackReach(GameObject go)
    {
        GetAttackStats(out _, out _, out float range);
        return Vector2.Distance(transform.position, go.transform.position) <= range &&
               WeaponAttacks.CanAttackFromHere(transform, go.transform, inventory);
    }

    /// <summary>
    /// Własne zasady tras towarzysza w A* (dodawane każdemu towarzyszowi):
    ///  - przejście po skosie między dwoma polami zabijającymi (np. dziury ułożone w szachownicę) jest dozwolone –
    ///    tak samo jak dla żołnierzy; bez tego A* zamykał skos, bo oba pola obok są dla towarzysza „zakazane”
    ///    (filterDiagonalGridConnections = false; mury i skały nadal blokują skosy, bo to sprawdza sam graf),
    ///  - strażnik w pościgu: trasy tylko w polu pilnowania.
    /// Pola zabijające wyklucza osobno Seeker.traversableTags (UpdateAllowedTags).
    ///
    /// Ograniczenie tras strażnika do pola pilnowania: w czasie pościgu A* nie prowadzi go przez pola poza prostokątem.
    /// Wołane z wątków wyznaczania tras – tylko odczyt zwykłych pól i porównania liczb (bez funkcji Unity).
    /// Stan (guardActive, guardMin, guardMax) jest w polach EnemyAI, więc „Cofnij” i wczytanie gry odtwarzają go same.
    /// </summary>
    private sealed class GuardAreaProvider : Pathfinding.ITraversalProvider
    {
        private readonly EnemyAI owner;

        public GuardAreaProvider(EnemyAI owner)
        {
            this.owner = owner;
        }

        public bool filterDiagonalGridConnections => false;

        public bool CanTraverse(ref Pathfinding.TraversalConstraint traversalConstraint, Pathfinding.GraphNode node)
        {
            Vector3 p = (Vector3)node.position;

            // generał: pola, na które zaraz wjedzie kula albo istota zabijająca
            var d = owner.dangerForPaths;
            if (d != null && d.Contains(new Vector2Int(Mathf.FloorToInt(p.x), Mathf.FloorToInt(p.y)))) return false;

            if (!owner.guardActive) return true;
            return p.x >= owner.guardMin.x && p.x <= owner.guardMax.x + 1f &&
                   p.y >= owner.guardMin.y && p.y <= owner.guardMax.y + 1f;
        }
    }

    /// <summary>
    /// GDD (pościg): towarzysz omija pola zabijające (dziury, przepaść, lawę, bagno, smar, płytę) i strzałki – nie wyznacza
    /// przez nie tras. Gdy nie da się ich obejść, dochodzi najbliżej, jak może, i po chwili przerywa pościg.
    /// Wodę omija, chyba że ma dętkę. Kolce omija dzięki wysokiemu kosztowi w Seekerze, ale wejdzie na nie, gdy musi.
    /// Szczudła i Jetpack mają własne planery tras (GridMover) i tego nie potrzebują.
    /// </summary>
    private void UpdateAllowedTags()
    {
        if (seeker == null) seeker = GetComponent<Pathfinding.Seeker>();
        var setter = GraphPenaltySetter.Instance;
        if (seeker == null || setter == null) return;

        int mask = ~(1 << setter.deadlyTag) & ~(1 << setter.arrowTag);
        bool canSwim = inventory != null && inventory.HasWeaponAbility<FloatAbility>();
        if (!canSwim) mask &= ~(1 << setter.waterTag);
        if (seeker.traversableTags != mask) seeker.traversableTags = mask;
    }

    private void AttachGuardProvider()
    {
        if (guardProvider != null) return;
        var seeker = GetComponent<Pathfinding.Seeker>();
        if (seeker == null) return;
        guardProvider = new GuardAreaProvider(this);
        seeker.traversalProvider = guardProvider;
    }

    /// <summary>Ograniczenie działa tylko w pościgu i tylko gdy strażnik sam stoi w polu (inaczej nie mógłby do niego wrócić).</summary>
    private void SetGuardActive(bool chasing)
    {
        bool on = chasing && hasGuardArea && guardProvider != null && InGuardArea(mover.GetCurrentTile());
        if (guardActive != on) guardActive = on;
    }

    // ------------------------------------------------------------------
    //  Pomocnicze
    // ------------------------------------------------------------------

    private static Vector2Int TileOf(Vector3 p)
    {
        return new Vector2Int(Mathf.FloorToInt(p.x), Mathf.FloorToInt(p.y));
    }

    private static Vector3 TileCenter(Vector2Int t)
    {
        return new Vector3(t.x + 0.5f, t.y + 0.5f, 0f);
    }

    // ------------------------------------------------------------------
    //  Podgląd w oknie Scene: ścieżka, pole pilnowania, zasięg
    // ------------------------------------------------------------------

    private void OnDrawGizmos()
    {
        Color c = EnemyTypeBadge.ColorOf(type);

        // ścieżka: miejsce startu (bez numeru), a potem punkty 1, 2, 3…
        var pts = new List<Vector3>();
        if (Application.isPlaying && initialized)
        {
            foreach (var t in patrol) pts.Add(TileCenter(t));
        }
        else
        {
            Transform root = FindPatrolRoot();
            if (root != null && root != transform && root.childCount > 0)
            {
                pts.Add(TileCenter(TileOf(transform.position)));
                for (int i = 0; i < root.childCount; i++) pts.Add(TileCenter(TileOf(root.GetChild(i).position)));
            }
        }
        if (pts.Count > 1)
        {
            Gizmos.color = c;
            for (int i = 0; i < pts.Count - 1; i++) Gizmos.DrawLine(pts[i], pts[i + 1]);
            if (patrolMode == EnemyPatrolMode.Loop && pts.Count > 2) Gizmos.DrawLine(pts[pts.Count - 1], pts[0]);
            for (int i = 1; i < pts.Count; i++) Gizmos.DrawWireSphere(pts[i], 0.14f);

#if UNITY_EDITOR
            var style = new GUIStyle(UnityEditor.EditorStyles.boldLabel) { alignment = TextAnchor.MiddleCenter, fontSize = 13 };
            style.normal.textColor = c;
            for (int i = 1; i < pts.Count; i++)
                UnityEditor.Handles.Label(pts[i] + new Vector3(0f, 0.45f, 0f), i.ToString(), style);
#endif
        }

        // pole pilnowania strażnika
        if (type == EnemyType.Guard)
        {
            bool has = false;
            Vector2Int min = default, max = default;
            if (Application.isPlaying && initialized)
            {
                has = hasGuardArea;
                min = guardMin;
                max = guardMax;
            }
            else
            {
                Transform a = FindCorner(guardCornerA, "Corner A");
                Transform b = FindCorner(guardCornerB, "Corner B");
                if (a != null && b != null)
                {
                    Vector2Int ta = TileOf(a.position), tb = TileOf(b.position);
                    min = Vector2Int.Min(ta, tb);
                    max = Vector2Int.Max(ta, tb);
                    has = true;
                }
            }
            if (has)
            {
                var size = new Vector3(max.x - min.x + 1, max.y - min.y + 1, 0.01f);
                var center = new Vector3(min.x + size.x / 2f, min.y + size.y / 2f, 0f);
                Gizmos.color = new Color(1f, 0.85f, 0.1f, 0.12f);
                Gizmos.DrawCube(center, size);
                Gizmos.color = new Color(1f, 0.85f, 0.1f, 1f);
                Gizmos.DrawWireCube(center, size);
            }
        }
    }

    private void OnDrawGizmosSelected()
    {
        // generał w grze: pola, które uważa teraz za zagrożone (kula / istota zabijająca)
        if (Application.isPlaying && danger.Count > 0)
        {
            Gizmos.color = new Color(1f, 0.1f, 0.1f, 0.35f);
            foreach (var t in danger) Gizmos.DrawCube(TileCenter(t), new Vector3(0.9f, 0.9f, 0.01f));
        }

        // zasięg zauważania żołnierzy
        Gizmos.color = new Color(1f, 0.35f, 0.25f, 0.9f);
        Vector3 center = TileCenter(TileOf(transform.position));
        float side = detectionRange * 2 + 1;
        Gizmos.DrawWireCube(center, new Vector3(side, side, 0.01f));
        Gizmos.color = new Color(1f, 0.35f, 0.25f, 0.06f);
        Gizmos.DrawCube(center, new Vector3(side, side, 0.01f));
    }
}
