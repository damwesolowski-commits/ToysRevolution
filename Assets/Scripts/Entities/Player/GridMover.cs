using Pathfinding;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Tilemaps;
using static GridData;

public class GridMover : MonoBehaviour, IUndoAware
{
    public enum GridMoverType
    {
        Player,
        Enemy,
        Chest
    }
    [Header("Typ obiektu")]
    public GridMoverType moverType = GridMoverType.Player;

    [SerializeField, Tooltip("Most tworzony przez tę skrzynię po wpadnięciu do wody.")]
    private TileBase chestWaterBridgeTile;
    internal TileBase ChestWaterBridgeTile => chestWaterBridgeTile;

    [Header("Ruch")]
    public float tilesPerSecond = 1.666f;
    [Tooltip("Pola śliskie")]
    public float slipperyTilesPerSecond = 2.5f;
    public float arriveEps = 0.12f;

    [Header("Planowanie / Blokady")]
    public float blockRepathDelay = 0.35f;
    public int maxRepathAttempts = 5;
    public bool logDebug = false;

    public bool IsMoving() => moving;

    // === Krótkie zatrzymanie (np. trafienie pociskiem) ===
    [UndoTime] private float pausedUntil = -1f;
    /// <summary>Zatrzymuje jednostkę na podany czas: dokończy bieżący krok, potem stoi; po pauzie idzie dalej swoją trasą.</summary>
    public void PauseFor(float seconds) => pausedUntil = Mathf.Max(pausedUntil, Time.time + seconds);
    public bool IsPaused => Time.time < pausedUntil;

    // === TNT (i inne akcje przejmujące sterowanie) ===
    /// <summary>Gdy true, rozkazy z zewnątrz (RequestPathTo, StopMoving, ClearQueuedCommands) są ignorowane.</summary>
    [System.NonSerialized] public bool CommandsLocked;

    /// <summary>
    /// Opcjonalny „zakaz kroku”: zwraca false dla pola, na które jednostka nie chce teraz wejść (np. generał –
    /// zaraz przejedzie tamtędy kula). Wtedy jednostka zatrzymuje się na środku swojego pola i czeka na nową trasę.
    /// Nie dotyczy ślizgu i strzałek (tam ruch jest wymuszony).
    /// </summary>
    [System.NonSerialized] public System.Func<Vector2Int, bool> StepVeto;
    /// <summary>Dodatkowy mnożnik prędkości (np. bieg z beczką TNT = 2).</summary>
    [System.NonSerialized] public float externalSpeedMultiplier = 1f;
    [UndoIgnore] private UnitEffects unitEffects;
    /// <summary>Jednostka ślizga się / jedzie po strzałkach (ruch wymuszony przez pola).</summary>
    public bool IsInForcedMotion => isSliding || isOnArrowChain || pendingArrowSlide;

    /// <summary>Jeden krok na wskazane sąsiednie pole bez sprawdzania (sprawdza wywołujący). Działa też przy CommandsLocked.</summary>
    public void ForceRunStep(Vector2Int next)
    {
        pendingCommand = null;
        ClearAllReservationsOwnedBy(this);
        nextTile = null;
        pathTiles.Clear();
        pathIndex = 0;
        repathAttempts = 0;
        lastGoalWorld = TileToWorld(next);
        pathTiles.Add(next);
        moving = true;
    }

    private Seeker seeker;
    private SelectableHighlight highlight;

    private List<Vector2Int> pathTiles = new();
    private int pathIndex = 0;
    private bool moving = false;

    private bool isOnArrowChain = false;

    private Vector2Int currentTile;
    private Vector2Int? nextTile;
    private bool atTileCenter = true;   // czy stoimy dokładnie na środku kafelka
    private Vector2Int lastDirection = Vector2Int.zero;
    // 🔒 Blokada przyjmowania nowych rozkazów podczas ślizgania
    private bool isSliding = false;
    // 🔒 Blokada ślizgania się po pchnięciu skrzyni
    private bool justPushedBox = false;
    // 🔄 Zaplanowany ślizg z pola strzałki (wykonywany w następnym FixedUpdate)
    private bool pendingArrowSlide = false;
    private Vector2Int pendingArrowSlideDir = Vector2Int.zero;
    private Vector3? pendingCommand = null;

    public void ScheduleArrowSlide(Vector2Int dir)
    {
        pendingArrowSlide = true;
        pendingArrowSlideDir = dir;
    }

    public void SetSliding(bool value) => isSliding = value;

    private float arrowMoveCooldown = 0f;
    private float blockTimer = 0f;
    private int repathAttempts = 0;

    private Vector3 lastGoalWorld; // ostatni zapamiętany cel (do ponownego przeliczenia trasy)

    private static readonly Dictionary<Vector2Int, GridMover> OccupiedBy = new();
    private static readonly Dictionary<Vector2Int, GridMover> ReservedBy = new();
    private static readonly List<Vector2Int> s_tempTiles = new(16);

    /// <summary>Czy na tym polu stoi (lub zaraz wejdzie) jakakolwiek jednostka albo skrzynia.</summary>
    public static bool IsTileOccupiedOrReserved(Vector2Int tile)
    {
        return (OccupiedBy.TryGetValue(tile, out var occ) && occ != null)
            || (ReservedBy.TryGetValue(tile, out var res) && res != null);
    }

    /// <summary>To samo co wyżej, ale pomija pole zajęte lub zarezerwowane przez wskazaną jednostkę (np. samego budowniczego).</summary>
    public static bool IsTileOccupiedOrReservedByOther(Vector2Int tile, GridMover ignore)
    {
        return (OccupiedBy.TryGetValue(tile, out var occ) && occ != null && occ != ignore)
            || (ReservedBy.TryGetValue(tile, out var res) && res != null && res != ignore);
    }

    /// <summary>
    /// Blokuje wolne pole (nikt inny na nie nie wejdzie) np. na czas tworzenia żołnierza przez Kucharza.
    /// Blokada znika po UnlockTile, a także przy StopMoving/nowej ścieżce tej jednostki.
    /// </summary>
    /// <summary>Jednostka, która stoi na polu albo właśnie na nie wchodzi (rezerwacja). Null = nikt.</summary>
    public static GridMover GetOccupantOrReserver(Vector2Int tile)
    {
        if (OccupiedBy.TryGetValue(tile, out var o) && o != null) return o;
        if (ReservedBy.TryGetValue(tile, out var r) && r != null) return r;
        return null;
    }

    public bool TryLockTile(Vector2Int tile)
    {
        if (!CanReserve(tile, this)) return false;
        Reserve(tile, this);
        return true;
    }

    public void UnlockTile(Vector2Int tile) => ClearReservationIfOwnedBy(tile, this);

    void Awake()
    {
        seeker = GetComponent<Seeker>();
        highlight = GetComponent<SelectableHighlight>();

        Vector3 pos = transform.position;

        // wymuś ustawienie skrzyni dokładnie na środek kafelka
        Vector2 rounded = SnapCenter(pos);
        transform.position = new Vector3(rounded.x, rounded.y, pos.z);

        // teraz pobierz aktualny tile
        currentTile = WorldToTile(rounded);

        // i ZAJMIJ go w OccupiedBy
        Occupy(currentTile, this);
    }

    void OnDisable()
    {
        ClearAllReservationsOwnedBy(this);
        ReleaseIfOccupiedBy(currentTile, this);
    }

    void OnDestroy()
    {
        ClearAllReservationsOwnedBy(this);
        ReleaseIfOccupiedBy(currentTile, this);
    }

    void Update()
    {
        // Wszystkie rozkazy ruchu (klik PPM, pogoń za wrogiem itd.)
        // obsługujemy przez ClickToMove2D + RequestPathTo.
        // Tutaj nic nie robimy.
    }

    void FixedUpdate()
    {
        if (arrowMoveCooldown > 0f)
            arrowMoveCooldown -= Time.fixedDeltaTime;

        // 👉 Strzałka stojąca na lodzie mogła zaplanować ślizg
        if (pendingArrowSlide)
        {
            pendingArrowSlide = false;
            lastDirection = pendingArrowSlideDir;
            // Ślizg wystartuje od BIEŻĄCEGO kafla, w kierunku strzałki
            SlideForward();
        }

        if (!moving)
        {
            // Stoimy → jesteśmy na środku kafelka
            // ...ale tylko jeśli nie ma zaplanowanego kroku.
            if (nextTile == null)
                atTileCenter = true;

            // Jeśli stoimy i jest zapamiętany rozkaz – wystartuj nową ścieżkę,
            // ALE tylko wtedy, gdy nie jesteśmy w ślizgu ani na łańcuchu strzałek.
            if (pendingCommand.HasValue)
            {
                // 🔒 Strzałki / śliskie pola mają wyższy priorytet niż pendingCommand.
                // Jeśli jednostka jest w ślizgu lub na łańcuchu strzałek,
                // to zostawiamy pendingCommand na później.
                if (isSliding || isOnArrowChain)
                {
                    if (logDebug)
                        Debug.Log($"{name}: pendingCommand wstrzymany – ślizg / łańcuch strzałek ma priorytet.");
                }
                else
                {
                    Vector3 cmd = pendingCommand.Value;
                    pendingCommand = null;
                    RequestPathTo(cmd);
                }
            }
            return;
        }

        // Trwające animacje na polu opóźniają następny krok, zachowując wybraną trasę.
        if (nextTile == null && !isSliding && !isOnArrowChain &&
            (IsPaused || (TryGetComponent<GridMoverAnimatorDriver>(out var visuals) && visuals.IsPlayingPickup)))
            return;

        // 1) Rezerwacja następnego kafla
        if (nextTile == null && pathIndex < pathTiles.Count)
        {
            Vector2Int candidate = pathTiles[pathIndex];

            // 🚫 jednostka nie chce teraz wejść na to pole (StepVeto) – staje i czeka na nową trasę
            if (StepVeto != null && !isSliding && !isOnArrowChain && !StepVeto(candidate))
            {
                moving = false;
                pathTiles.Clear();
                pathIndex = 0;
                return;
            }

            // --- SKOK (szczudła): krok o 2 pola w linii prostej przez niebezpieczne pole ---
            if (IsJumpStep(currentTile, candidate))
            {
                Vector2Int mid = (currentTile + candidate) / 2;

                // bez szczudeł (np. broń się zmieniła w trakcie trasy), nad jednostką albo skrzynią
                // oraz na zajęte pole lądowania nie skaczemy
                bool landingTaken = OccupiedBy.TryGetValue(candidate, out var landOcc) && landOcc != null && landOcc != this;
                if (!TryGetStilts(out _) || IsTileOccupiedOrReservedByOther(mid, this) || landingTaken)
                {
                    ClearAllReservationsOwnedBy(this);
                    TryRepath("JUMP_BLOCKED");
                    return;
                }
            }

            // --- BOX PUSH LOGIC ---
            if (OccupiedBy.TryGetValue(candidate, out var occ) && occ != null)
            {
                var mover = occ.GetComponent<GridMover>();
                if (mover != null && mover.moverType == GridMoverType.Chest)
                {
                    // kierunek ruchu playera
                    Vector2Int direction = candidate - currentTile;

                    // spróbuj popchnąć skrzynię
                    if (!TileLogicManager.Instance.PushBox(occ.gameObject, direction))
                    {
                        // nie da się popchnąć → zatrzymaj playera
                        moving = false;
                        ClearAllReservationsOwnedBy(this);
                        UnitVoice.BoxStuck(this);
                        return;
                    }
                    else
                    {
                        justPushedBox = true;
                        ActionMotion55.Play(gameObject, "Player_Push", direction, .7f, moving: true);
                        // ✅ skrzynia zaczęła się ruszać – zwolnij JEJ STARY kafel,
                        // żeby player mógł wejść na miejsce po skrzyni
                        ReleaseIfOccupiedBy(candidate, mover);
                    }
                }
            }
            // --- END BOX PUSH ---

            if (CanReserve(candidate, this))
            {
                Vector2 candidateCenter = TileToWorld(candidate);

                // ❗ Skos zablokowany tylko, gdy narożniki Hard.
                //    Dla dwóch Softów po skosie – zezwól (to nasz przypadek).
                if (IsDiagonalMoveBlocked(currentTile, candidate))
                {
                    if (BothSidesSoft(currentTile, candidate))
                    {
                        // pozwól przejść — nie przerywamy, nie robimy repathu
                    }
                    else
                    {
                        if (logDebug) Debug.Log($"{name}: Diagonal blocked between {currentTile} and {candidate}");
                        ClearAllReservationsOwnedBy(this);
                        TryRepath("DiagonalBlock");
                        return;
                    }
                }


                /// 🧭 Pobieramy dane o kafelku
                var candidateData = TileLogicManager.Instance.GetCellDataAt(TileToWorld(candidate));

                // 🔹 Jeśli nic nie zwrócono – traktujemy jako pole przechodnie
                if (candidateData == null)
                {
                    if (logDebug) Debug.Log($"{name}: candidate {candidate} has no data → treating as walkable");
                }
                else
                {
                    if (moverType == GridMoverType.Chest)
                    {
                        // ⚙️ Dla skrzyni używamy specjalnych zasad:
                        // może wejść na wodę / deadly bez kolców, ale nie na ściany itp.
                        if (!TileLogicManager.Instance.CanChestEnter(candidateData))
                        {
                            ClearAllReservationsOwnedBy(this);
                            TryRepath("CHEST_CANT_ENTER");
                            return;
                        }
                    }
                    else
                    {
                        // Hard obstacles = nieprzechodnie
                        if (candidateData.isObstacleHard)
                        {
                            ClearAllReservationsOwnedBy(this);
                            TryRepath("HARD");
                            return;
                        }

                        // Soft obstacles = omijaj
                        if (candidateData.isObstacleSoft)
                        {
                            ClearAllReservationsOwnedBy(this);
                            TryRepath("SOFT");
                            return;
                        }

                        if (!candidateData.walkable && !candidateData.isArrow)
                        {
                            // ✅ wyjątek: woda + koło do pływania
                            if (!CanEnterNonWalkableTile(candidateData, candidate))
                            {
                                ClearAllReservationsOwnedBy(this);
                                TryRepath("NOT WALKABLE");
                                return;
                            }
                        }
                    }
                }

                // 🔸 Jeżeli wszystko OK — rezerwuj
                Reserve(candidate, this);
                nextTile = candidate;
                if (logDebug) Debug.Log($"{name}: Reserve {candidate}");
            }
            else
            {
                // ⬇️ JESTEŚMY NA STRZAŁCE? – pozwól ruszyć bez rezerwacji,
                // zabijemy i zajmiemy kafel przy dojeździe (patrz punkt 2B)
                var currentData = TileLogicManager.Instance.GetCellDataAt(TileToWorld(currentTile));
                if (currentData != null && currentData.isArrow)
                {
                    nextTile = candidate;              // jedziemy bez rezerwacji
                    if (logDebug) Debug.Log($"{name}: Leaving ARROW -> moving to {candidate} without reserve.");
                    // nie rób replanów – wracamy, by przejść do sekcji ruchu
                    return;
                }

                // 🔁 standardowe zachowanie (blokada + próby replanów)
                blockTimer += Time.fixedDeltaTime;
                if (blockTimer >= blockRepathDelay)
                {
                    blockTimer = 0f;
                    repathAttempts++;

                    if (repathAttempts > maxRepathAttempts)
                    {
                        moving = false;
                        ClearAllReservationsOwnedBy(this);
                        Debug.LogWarning($"{name}: Stopped after too many blocked attempts.");
                        UnitVoice.MoveFailed(this);
                        return;
                    }

                    // przelicz ścieżkę od bieżącej pozycji do zapamiętanego celu, NIE resetując licznika
                    if (pathTiles.Count > 0)
                    {
                        Vector2Int goal = pathTiles[^1];
                        lastGoalWorld = TileToWorld(goal); // podtrzymujemy ostatni cel
                    }

                    if (logDebug) Debug.Log($"{name}: Blocked → Repath ({repathAttempts}/{maxRepathAttempts})");
                    StartPathFor(transform.position, lastGoalWorld);
                }
            }
        }

        // 2) Ruch do nextTile
        if (nextTile != null)
        {
            // Opuszczamy środek kafla → jesteśmy "pomiędzy"
            atTileCenter = false;

            Vector2 nextCenter = TileToWorld(nextTile.Value);

            // 🧊 Jeśli jesteśmy na polu śliskim – użyj innej prędkości
            float currentSpeed = tilesPerSecond;

            // Ustal pozycję kafelka, na którym aktualnie stoi gracz
            Vector3 worldPos = TileToWorld(currentTile);
            var cellData = TileLogicManager.Instance.GetCellDataAt(worldPos);

            // Jeśli kafelek jest śliski – zwiększ prędkość
            // (lecąc Jetpackiem nad lodem się nie ślizgamy – zwykła prędkość)
            if (cellData != null && cellData.isSlippery && !(Jet != null && Jet.IsFlyingOver(currentTile)))
                currentSpeed = slipperyTilesPerSecond;
            // 🛡️ Zbroja: wolniejszy chód (ślizg bez zmian)
            else if (TryGetArmor(out var armor))
                currentSpeed = 1f / armor.secondsPerTile;
            // 👟 Buty do biegania: szybszy chód (ślizg bez zmian)
            else if (stiltsInventory != null && stiltsInventory.TryGetWeaponAbility(out RunningShoesAbility shoes))
                currentSpeed = 1f / shoes.secondsPerTile;

            // 🦿 Skok na szczudłach: 2 pola dystansu lecimy szybciej (domyślnie 2x), więc trwa tyle co jeden krok
            if (IsJumpStep(currentTile, nextTile.Value) && TryGetStilts(out var jumpAbility))
                currentSpeed *= jumpAbility.jumpSpeedMultiplier;

            // 🧨 np. bieg z beczką TNT
            currentSpeed *= Mathf.Max(0.01f, externalSpeedMultiplier);

            // 🧪 eliksir szybkości
            if (unitEffects == null) unitEffects = GetComponent<UnitEffects>();
            if (unitEffects != null) currentSpeed *= unitEffects.SpeedFactor;

            float step = currentSpeed * Time.fixedDeltaTime;
            Vector2 newPos = Vector2.MoveTowards(transform.position, nextCenter, step);
            transform.position = newPos;

            Debug.DrawLine(transform.position, nextCenter, Color.green, 0.02f);


            float dist = Vector2.Distance(newPos, nextCenter);
            float fullDist = Vector2.Distance(SnapCenter(TileToWorld(currentTile)), nextCenter);

            // (A) Zwolnij obecny kafel trochę wcześniej – ok. 55% drogi
            float progressEarlyRelease = 0.55f;
            if (fullDist > 0.0001f && (1f - (dist / fullDist)) >= progressEarlyRelease)
            {
                ReleaseIfOccupiedBy(currentTile, this);
            }

            // (B) Gdy jesteśmy blisko środka następnego kafla
            if (dist <= step) // zamiast arriveEps
            {
                // płynne „dosunięcie” — bez skoku
                transform.position = nextCenter;

                // 🔸 Jeśli na poprzednim kafelku był przycisk — powiadom go o zejściu
                var previousCell = TileLogicManager.Instance.GetCellDataAt(TileToWorld(currentTile));
                if (previousCell != null && previousCell.hasButton && !(Jet != null && Jet.IsFlyingOver(currentTile)))
                {
                    previousCell.button.HandleUnitStepOff(gameObject);
                }

                // 🔸 Jeśli na poprzednim kafelku był teleport — powiadom go o zejściu
                if (previousCell != null && previousCell.hasTeleport)
                {
                    previousCell.teleport.HandleUnitStepOff(gameObject);
                }

                if (TryOccupy(nextTile.Value, this))
                {
                    // 🟦 ZAPAMIĘTAJ KIERUNEK zanim podmienisz currentTile
                    Vector2Int enteredDir = nextTile.Value - currentTile;

                    ClearReservationIfOwnedBy(nextTile.Value, this);
                    currentTile = nextTile.Value;
                    // po skoku (szczudła) krok ma 2 pola – kierunek zapamiętujemy jako jednostkowy
                    lastDirection = new Vector2Int(Mathf.Clamp(enteredDir.x, -1, 1), Mathf.Clamp(enteredDir.y, -1, 1));

                    // --- JESTEŚMY DOKŁADNIE NA ŚRODKU NOWEGO KAFELKA ---
                    atTileCenter = true;

                    // 🔹 Sprawdź logikę pola (np. kolce, śliskie, strzałki)
                    if (TileLogicManager.Instance != null)
                    {
                        if (moverType == GridMover.GridMoverType.Player)
                        {
                            TileLogicManager.Instance.HandlePlayerOnTile(gameObject);
                        }
                        else
                        {
                            TileLogicManager.Instance.HandleUnitOnTile(gameObject);
                        }
                    }

                    // 🕐 Ustaw cooldown tylko jeśli aktualne pole to strzałka
                    var arrivedCell = TileLogicManager.Instance.GetCellDataAt(TileToWorld(currentTile));
                    if (arrivedCell != null && arrivedCell.isArrow)
                        arrowMoveCooldown = 0.05f;
                    else
                        arrowMoveCooldown = 0f;

                    // --- zakończyliśmy krok A→B ---
                    nextTile = null;
                    pathIndex++;
                    blockTimer = 0f;
                    repathAttempts = 0;

                    // 🔚 Czy skończyliśmy starą ścieżkę?
                    bool reachedEndOfCurrentPath = pathIndex >= pathTiles.Count;

                    // --- Po dojściu do środka kafelka sprawdź, czy był zapamiętany rozkaz ---
                    if (pendingCommand.HasValue)
                    {
                        // 🔎 Sprawdź, czy obecny kafelek wymusza ruch (strzałka / lód)
                        bool forcedTile = false;
                        var cellNow = TileLogicManager.Instance != null
                            ? TileLogicManager.Instance.GetCellDataAt(TileToWorld(currentTile))
                            : null;

                        if (cellNow != null && (cellNow.isArrow || cellNow.isSlippery))
                            forcedTile = true;

                        // Jeżeli:
                        //  - jesteśmy w ślizgu LUB
                        //  - jesteśmy na łańcuchu strzałek LUB
                        //  - stoimy na kafelku wymuszającym ruch,
                        // to NIE wykonujemy jeszcze pendingCommand – zostawiamy go na później.
                        if (isSliding || isOnArrowChain || forcedTile)
                        {
                            if (logDebug)
                                Debug.Log($"{name}: pendingCommand wstrzymany – priorytet ma kafelek (strzałka / lód).");
                        }
                        else
                        {
                            Vector3 cmd = pendingCommand.Value;
                            pendingCommand = null;

                            // 🔄 Kończymy starą ścieżkę i czyścimy stan ruchu
                            moving = false;
                            pathTiles.Clear();
                            pathIndex = 0;
                            nextTile = null;

                            if (logDebug)
                                Debug.Log($"{name}: Arrived {currentTile} (pending command – requesting new path)");

                            // ✅ NOWA ŚCIEŻKA startuje Z TEGO kafelka (na którym właśnie stoimy)
                            InternalRequestPathTo(cmd);

                            // ❗ Nie wchodzimy już w logikę końca starej ścieżki poniżej
                            return;
                        }
                    }

                    // Jeżeli NIE ma zapamiętanego rozkazu, obsługujemy normalne zakończenie ścieżki
                    if (reachedEndOfCurrentPath)
                    {
                        moving = false;

                        if (logDebug) Debug.Log($"{name}: Arrived {currentTile}");

                        // 🔓 Odblokuj sterowanie dopiero po zejściu z lodu
                        var arrivedCell2 = TileLogicManager.Instance.GetCellDataAt(TileToWorld(currentTile));

                        // 🔧 Jeśli skrzynia była na innym typie pola niż lód – resetujemy blokadę ślizgu
                        if (arrivedCell2 != null && !arrivedCell2.isSlippery)
                            justPushedBox = false;

                        bool stillOnIce = arrivedCell2 != null && arrivedCell2.isSlippery;
                        if (!stillOnIce)
                            isSliding = false;
                    }
                }
            }
        }

        // --- Bezpieczne wyrównanie po zakończeniu ruchu ---
        if (!moving && nextTile == null)
        {
            Vector2 correctCenter = TileToWorld(currentTile);
            float offset = Vector2.Distance(transform.position, correctCenter);
            if (offset > 0.001f)
            {
                transform.position = correctCenter;
            }
        }
    }

    // ===============================================
    // 🔹 Ręczne czyszczenie zapamiętanych rozkazów
    //    (używane przy nowym rozkazie gracza)
    // ===============================================
    public void ClearQueuedCommands()
    {
        if (CommandsLocked) return;
        // zapomnienie ostatniego pendingCommand
        pendingCommand = null;

        // opcjonalnie możesz też zresetować cel repathu:
        lastGoalWorld = transform.position;

        if (logDebug)
            Debug.Log($"{name}: ClearQueuedCommands – wyczyszczono pendingCommand i lastGoalWorld.");
    }

    // === ŚCIEŻKI ===
    public void RequestPathTo(Vector3 worldTarget)
    {
        // 🚫 Akcja (np. bieg z TNT) przejęła sterowanie
        if (CommandsLocked) return;

        // 🚫 Jeśli jednostka się ślizga, ignorujemy zewnętrzne rozkazy ruchu
        if (isSliding)
        {
            if (logDebug)
                Debug.Log($"{name}: Ignoruję RequestPathTo – jednostka jest w ślizgu.");
            return;
        }

        // 🚫 Jeśli jednostka jest na łańcuchu strzałek – też ignorujemy zewnętrzne rozkazy
        if (isOnArrowChain)
        {
            if (logDebug)
                Debug.Log($"{name}: Ignoruję RequestPathTo – jednostka jest na łańcuchu strzałek.");
            return;
        }

        // 🔍 Środek aktualnego kafelka
        Vector2 center = TileToWorld(currentTile);
        float distFromCenter = Vector2.Distance(transform.position, center);
        const float centerTolerance = 0.01f;

        // 👉 JEŚLI JESTEŚMY W RUCHU i NIE stoimy dokładnie na środku kafla,
        // to TYLKO buforujemy rozkaz i NIE liczymy teraz nowej ścieżki.
        if (moving && distFromCenter > centerTolerance)
        {
            pendingCommand = worldTarget;

            if (logDebug)
            {
                Debug.Log(
                    $"{name}: RequestPathTo W RUCHU → pendingCommand (dist={distFromCenter:F3})");
            }

            return;
        }

        // 🩹 Jeśli NIE RUSZAMY SIĘ, ale pozycja jest minimalnie „brudna”
        if (!moving && distFromCenter > centerTolerance)
        {
            // 👇 Specjalny przypadek: mamy zaplanowany nextTile, ale moving==false.
            // To oznacza, że jesteśmy w POŁOWIE kroku A→B i ktoś nas zatrzymał.
            // Zgodnie z zasadą: krok A→B musi być niepodzielny.
            if (nextTile != null && !atTileCenter)
            {
                // traktujemy to jak "w trakcie ruchu" → tylko buforujemy rozkaz
                pendingCommand = worldTarget;

                if (logDebug)
                {
                    Debug.Log(
                        $"{name}: RequestPathTo W PÓŁ KROKU (moving==false, nextTile={nextTile}) " +
                        $"→ zapisuję pendingCommand, najpierw dokończę krok.");
                }

                // upewnij się, że dalej jedziemy do nextTile
                moving = true;
                return;
            }

            // zwykły przypadek: stoimy krzywo na środku kafla → dociągamy
            transform.position = center;
            if (logDebug)
                Debug.Log($"{name}: Korekta pozycji → dociągam do środka kafelka przed RequestPathTo.");
        }

        // ✅ Stoimy na środku kafelka → można od razu liczyć ścieżkę
        if (logDebug)
        {
            Debug.Log($"{name}: RequestPathTo NA ŚRODKU kafla → liczę nową ścieżkę");
        }

        pendingCommand = null;
        InternalRequestPathTo(worldTarget);
    }

    // Wewnętrzna wersja – używana np. przez SlideForward, Arrow itp.
    private void InternalRequestPathTo(Vector3 worldTarget)
    {
        atTileCenter = false;

        lastGoalWorld = worldTarget; // zapamiętaj nowy cel

        ClearAllReservationsOwnedBy(this);
        nextTile = null;
        moving = false;
        pathTiles.Clear();
        pathIndex = 0;
        repathAttempts = 0;

        // Startuj ścieżkę tylko po jednym grafie (DiagonalGraph)
        StartPathFor(transform.position, worldTarget);
    }

    private void TryRepath(string reason)
    {
        // Jeśli jednostka jest w ślizgu – NIE zmieniamy już kierunku.
        // Zamiast tego przerywamy ślizg w miejscu.
        if (isSliding)
        {
            if (logDebug)
                Debug.Log($"{name}: Blokada w ślizgu ({reason}) → przerywam ślizg bez repathu.");
            moving = false;
            ClearAllReservationsOwnedBy(this);
            isSliding = false;
            return;
        }

        moving = false;
        repathAttempts++;

        if (repathAttempts > maxRepathAttempts)
        {
            Debug.LogWarning($"{name}: Stopped after too many blocked attempts.");
            UnitVoice.MoveFailed(this);
            return;
        }

        if (logDebug)
            Debug.Log($"{name}: Blocked by {reason} → Repath ({repathAttempts}/{maxRepathAttempts})");

        // przelicz ścieżkę od bieżącej pozycji do zapamiętanego celu
        StartPathFor(transform.position, lastGoalWorld);
    }

    // === ZBROJA ===
    private bool TryGetArmor(out ArmorAbility ability)
    {
        ability = null;
        if (stiltsInventory == null) stiltsInventory = GetComponent<UnitInventory>();
        return stiltsInventory != null && stiltsInventory.TryGetWeaponAbility(out ability);
    }

    // === SZCZUDŁA ===
    private UnitInventory stiltsInventory;

    private bool TryGetStilts(out StiltsAbility ability)
    {
        ability = null;
        if (stiltsInventory == null) stiltsInventory = GetComponent<UnitInventory>();
        return stiltsInventory != null && stiltsInventory.TryGetWeaponAbility(out ability);
    }

    /// <summary>Skok = krok o 2 pola w linii prostej (po kolcach / dziurze / wodzie / przepaści).</summary>
    private static bool IsJumpStep(Vector2Int from, Vector2Int to)
    {
        int dx = Mathf.Abs(from.x - to.x), dy = Mathf.Abs(from.y - to.y);
        // prosto (2,0 / 0,2) albo po skosie (2,2)
        return (dx == 2 && (dy == 0 || dy == 2)) || (dx == 0 && dy == 2);
    }

    /// <summary>Zwykła trasa z A*; jednostka ze szczudłami dostaje trasę ze skokami z StiltsPathPlanner (a gdy jej brak, z A*).</summary>
    private void StartPathFor(Vector3 from, Vector3 to)
    {
        // każde nowe zlecenie trasy unieważnia poprzednie (spóźniona odpowiedź A* jest pomijana – także po cofnięciu gry)
        int token = ++pathToken;
        awaitingPath = false;

        if (TryStiltsPath(to)) return;
        if (TryJetpackPath(to)) return;

        awaitingPath = true;
        seeker.StartPath(from, to, p => { if (token == pathToken) OnPathComplete(p); });
    }

    // === COFNIJ / PONÓW ===
    // Ruch jednostki opiera się na polach tej klasy, więc zapis i odtworzenie robi GameHistory automatycznie
    // (jednostka w połowie kroku po cofnięciu dalej idzie swoją trasą). Tu tylko to, czego pola nie załatwią.
    [UndoIgnore] private int pathToken;      // numer ostatniego zlecenia trasy
    private bool awaitingPath;               // czekamy na trasę z A*
    private Vector2Int? undoArrowDir;        // strzałka ruszy jednostkę w następnej klatce fizyki

    /// <summary>TileLogicManager zapisuje, że strzałka zaraz ruszy jednostkę (na wypadek zapisu gry w tej chwili).</summary>
    public void NoteArrowMove(Vector2Int dir) { undoArrowDir = dir; }

    public void OnUndoBeforeRestore()
    {
        pathToken++;   // odpowiedź A* zamówiona przed cofnięciem już nas nie dotyczy
    }

    public void OnUndoRestored()
    {
        if (!isActiveAndEnabled) return;

        // blokada rozkazów bez właściciela (np. przerwane zepchnięcie wodą) – zdejmujemy
        if (CommandsLocked)
        {
            var tnt = GetComponent<TntCarrier>();
            var builder = GetComponent<BuilderBuilder>();
            if ((tnt == null || !tnt.IsCommitted) && (builder == null || !builder.IsAnimatingWall))
            {
                CommandsLocked = false;
                externalSpeedMultiplier = 1f;
            }
        }

        if (undoArrowDir.HasValue)
        {
            // strzałka miała właśnie ruszyć jednostkę
            Vector2Int d = undoArrowDir.Value;
            undoArrowDir = null;
            ForceMove(d);
        }
        else if (awaitingPath)
        {
            // trasa była w trakcie liczenia – zamawiamy ją jeszcze raz
            StartPathFor(transform.position, lastGoalWorld);
        }
    }

    // === JETPACK ===
    private JetpackFlyer jetpack;
    private JetpackFlyer Jet => jetpack != null ? jetpack : (jetpack = GetComponent<JetpackFlyer>());

    /// <summary>Jednostka z Jetpackiem i paliwem: najkrótsza trasa z przelotami nad polami (JetpackPathPlanner).</summary>
    private bool TryJetpackPath(Vector3 worldTarget)
    {
        if (moverType == GridMoverType.Chest) return false;
        if (isSliding || isOnArrowChain) return false;
        var jet = Jet;
        if (jet == null || !jet.HasJetpack || jet.Fuel < 1f) return false;

        Vector2Int goal = WorldToTile(SnapCenter(worldTarget));
        if (!JetpackPathPlanner.TryPlan(this, currentTile, goal, Mathf.FloorToInt(jet.Fuel), jet.IsFlyingOverUnpaid(currentTile), out var tiles))
            return false;

        ApplyPathTiles(tiles);
        return true;
    }

    private bool TryStiltsPath(Vector3 worldTarget)
    {
        if (moverType == GridMoverType.Chest) return false;
        if (!TryGetStilts(out var stilts)) return false;

        // Na lodzie i strzałkach szczudła nie zmieniają nic: ślizg i trasy liczy zwykły A*, jak u normalnej postaci
        if (isSliding || isOnArrowChain) return false;
        var here = TileLogicManager.Instance != null ? TileLogicManager.Instance.GetCellDataAt(TileToWorld(currentTile)) : null;
        if (here != null && (here.isSlippery || here.isArrow)) return false;

        Vector2Int goal = WorldToTile(SnapCenter(worldTarget));
        if (!StiltsPathPlanner.TryPlan(this, currentTile, goal, stilts.jumpSpeedMultiplier, out var tiles))
            return false;

        ApplyPathTiles(tiles);
        return true;
    }

    private void OnPathComplete(Path p)
    {
        awaitingPath = false;
        if (p.error || p.vectorPath == null || p.vectorPath.Count == 0)
        {
            moving = false;
            Debug.LogWarning($"{name}: Pathfinding error: {p.errorLog}");
            ClearAllReservationsOwnedBy(this);
            UnitVoice.MoveFailed(this);
            return;
        }

        // 1) Konwersja ścieżki na kafelki
        var tiles = new List<Vector2Int>(p.vectorPath.Count);
        foreach (var v in p.vectorPath)
            tiles.Add(WorldToTile(SnapCenter(v)));

        ApplyPathTiles(tiles);
    }

    /// <summary>Przyjmuje listę kafelków trasy (z A* albo z planera szczudeł) i rusza w drogę.</summary>
    private void ApplyPathTiles(List<Vector2Int> tiles)
    {
        // 2) Reguły diagonalne
        tiles = EnforceDiagonalRules(tiles);

        // 3) Usuń duplikaty następujące po sobie
        for (int i = tiles.Count - 2; i >= 0; i--)
        {
            if (tiles[i] == tiles[i + 1])
                tiles.RemoveAt(i + 1);
        }

        // 4) Usuń z początku ścieżki aktualny kafelek (stoimy już na nim)
        while (tiles.Count > 0 && tiles[0] == currentTile)
            tiles.RemoveAt(0);

        pathTiles = tiles;
        pathIndex = 0;
        nextTile = null;
        moving = pathTiles.Count > 0;

        if (isSliding && moving)
        {
            // Blokuj przyjmowanie rozkazów do końca ślizgu
            isSliding = true;
        }

        if (logDebug) Debug.Log($"{name}: New path ({pathTiles.Count} tiles)");
        AstarPath.active.FlushGraphUpdates();
    }

    // === STANY PÓL ===
    private static bool CanReserve(Vector2Int tile, GridMover who)
    {
        if (OccupiedBy.TryGetValue(tile, out var occ) && occ != who) return false;
        if (ReservedBy.TryGetValue(tile, out var res) && res != who) return false;
        return true;
    }

    private static void Reserve(Vector2Int tile, GridMover who) => ReservedBy[tile] = who;

    private static void ClearReservationIfOwnedBy(Vector2Int tile, GridMover who)
    {
        if (ReservedBy.TryGetValue(tile, out var owner) && owner == who)
            ReservedBy.Remove(tile);
    }

    private static void ClearAllReservationsOwnedBy(GridMover who)
    {
        s_tempTiles.Clear();
        foreach (var kv in ReservedBy)
            if (kv.Value == who) s_tempTiles.Add(kv.Key);
        foreach (var t in s_tempTiles) ReservedBy.Remove(t);
        s_tempTiles.Clear();
    }

    private static void Occupy(Vector2Int tile, GridMover who)
    {
        // 1) Zapisz, że kafelek jest zajęty
        OccupiedBy[tile] = who;

        // 2) Przelicz karę ruchu w grafie A* dla tego pola
        if (GraphPenaltySetter.Instance != null)
        {
            Vector3 worldPos = TileToWorld(tile);
            GraphPenaltySetter.Instance.RefreshPenaltyAtPosition(worldPos);
        }
    }
    private static void ReleaseIfOccupiedBy(Vector2Int tile, GridMover who)
    {
        if (OccupiedBy.TryGetValue(tile, out var owner) && owner == who)
        {
            // 1) Usuń z mapy zajętości
            OccupiedBy.Remove(tile);

            // 2) Przelicz karę ruchu w grafie A* dla tego pola
            if (GraphPenaltySetter.Instance != null)
            {
                Vector3 worldPos = TileToWorld(tile);
                GraphPenaltySetter.Instance.RefreshPenaltyAtPosition(worldPos);
            }
        }
    }

    private bool TryOccupy(Vector2Int tile, GridMover owner)
    {
        // Jeśli ktoś już stoi na tym polu i to NIE my → nie wchodzimy
        if (OccupiedBy.TryGetValue(tile, out var other) && other != owner)
            return false;

        // Zajmujemy kafelek
        OccupiedBy[tile] = owner;

        // 🔄 PRZELICZ KARĘ RUCHU dla tego pola w grafie A*
        if (GraphPenaltySetter.Instance != null)
        {
            Vector3 worldPos = TileToWorld(tile);
            GraphPenaltySetter.Instance.RefreshPenaltyAtPosition(worldPos);
        }

        return true;
    }

    // === NARZĘDZIA ===
    private static Vector2 SnapCenter(Vector2 worldPos)
    {
        return new Vector2(Mathf.Floor(worldPos.x) + 0.5f, Mathf.Floor(worldPos.y) + 0.5f);
    }

    private static Vector3 TileToWorld(Vector2Int tile)
    {
        return new Vector3(tile.x + 0.5f, tile.y + 0.5f, 0f);
    }

    private static Vector2Int WorldToTile(Vector2 world)
    {
        return new Vector2Int(Mathf.FloorToInt(world.x), Mathf.FloorToInt(world.y));
    }

    private static bool IsDiagonalMoveBlocked(Vector2Int from, Vector2Int to)
    {
        // Ruch po prostej nigdy nie jest blokowany
        if (from.x == to.x || from.y == to.y) return false;

        // Skok na szczudłach po skosie (2,2) – boki sprawdza planer
        if (Mathf.Abs(from.x - to.x) > 1 || Mathf.Abs(from.y - to.y) > 1) return false;

        Vector2Int sideA = new(to.x, from.y);
        Vector2Int sideB = new(from.x, to.y);

        var dataA = TileLogicManager.Instance.GetCellDataAt(TileToWorld(sideA));
        var dataB = TileLogicManager.Instance.GetCellDataAt(TileToWorld(sideB));

        bool hardA = dataA != null && dataA.isObstacleHard;
        bool hardB = dataB != null && dataB.isObstacleHard;
        bool softA = dataA != null && dataA.isObstacleSoft;
        bool softB = dataB != null && dataB.isObstacleSoft;

        // 💡 Nowa logika:
        // Blokuj tylko jeśli którakolwiek ze stron to Hard.
        // Jeśli obie są Soft – NIE blokuj.
        if (hardA || hardB)
            return true;
        if (softA && softB)
            return false;

        // 🔹 NIE BLOKUJ, jeśli przeszkodą są tylko jednostki (Playerzy / Enemies)
        bool sideA_unit = OccupiedBy.ContainsKey(sideA);
        bool sideB_unit = OccupiedBy.ContainsKey(sideB);
        if (sideA_unit && sideB_unit)
            return false;

        // Domyślnie brak blokady
        return false;
    }


    private static bool BothSidesSoft(Vector2Int from, Vector2Int to)
    {
        if (from.x == to.x || from.y == to.y) return false; // nie jest ruchem po skosie

        Vector2Int sideA = new(to.x, from.y);
        Vector2Int sideB = new(from.x, to.y);

        var dataA = TileLogicManager.Instance.GetCellDataAt(TileToWorld(sideA));
        var dataB = TileLogicManager.Instance.GetCellDataAt(TileToWorld(sideB));

        bool softA = dataA != null && dataA.isObstacleSoft;
        bool softB = dataB != null && dataB.isObstacleSoft;

        return softA && softB;
    }
    /// <summary>Pole jest wodą (bez mostu), a ta jednostka na nią nie wejdzie: nie ma dętki ani jetpacka z paliwem.</summary>
    public bool IsWaterClosed(Vector2Int tile)
    {
        var tl = TileLogicManager.Instance;
        return tl != null && tl.IsWaterTile(tile) && !CanEnterNonWalkableTile(null, tile);
    }

    /// <summary>
    /// Pole zabije tę jednostkę, gdy na nie wejdzie: lawa, przepaść, bagno, dziura… bez mostu i bez jetpacka z paliwem.
    /// Woda osobno (IsWaterClosed), kolce tylko ranią.
    /// </summary>
    public bool IsDeadlyFor(Vector2Int tile)
    {
        var tl = TileLogicManager.Instance;
        if (tl == null || tl.IsWaterTile(tile)) return false;
        Vector3 world = TileToWorld(tile);
        var cell = tl.GetCellDataAt(world);
        if (cell == null || !cell.isDeadly || cell.isSpike) return false;
        if (tl.IsTileNeutralized(world) || tl.IsBridgeAt(world)) return false;
        return Jet == null || !Jet.CanFlyInto(tile);
    }

    private bool CanEnterNonWalkableTile(CellData cell, Vector2Int tile)
    {
        // tylko Player/Enemy (skrzynia ma swoje zasady)
        if (moverType == GridMoverType.Chest) return false;

        // Jetpack z paliwem → przelatujemy nad wodą / polami zabijającymi
        if (Jet != null && Jet.CanFlyInto(tile))
            return true;

        // Jeśli to WODA i mamy koło (float) → można wejść
        var inv = GetComponent<UnitInventory>();
        if (inv != null && inv.HasFloatEquipped)
        {
            if (TileLogicManager.Instance != null && TileLogicManager.Instance.IsWaterTile(tile))
                return true;
        }

        return false;
    }

    // ======================================================
    // 🔹 OBSŁUGA RUCHU NA POLACH ŚLISKICH
    // ======================================================
    public void SlideForward()
    {
        // brak kierunku = brak ślizgu
        if (lastDirection == Vector2Int.zero)
        {
            isSliding = false;
            return;
        }

        // 🧹 Rozpoczęcie ślizgu kasuje wszystkie wcześniejsze rozkazy
        pendingCommand = null;

        // --- SPECJALNA BLOKADA ŚLIZGANIA DLA PLAYERA ---
        if (moverType == GridMoverType.Player)
        {
            Vector2Int next = currentTile + lastDirection;
            var nextData = TileLogicManager.Instance.GetCellDataAt(TileToWorld(next));

            // Jeśli pierwszy krok ślizgu jest zablokowany → nie ślizgamy się
            // strzałka ma w danych siatki walkable = false (warstwa „Arrows”), ale wejść na nią wolno – jak w zwykłym ruchu
            if (nextData == null ||
                (!nextData.walkable && !nextData.isArrow && !CanEnterNonWalkableTile(nextData, next)) ||
                nextData.isObstacleHard ||
                nextData.isObstacleSoft ||
                !CanReserve(next, this))
            {
                isSliding = false;
                return;
            }
        }

        Vector2Int dir = lastDirection;
        Vector2Int probe = currentTile;         // start
        Vector2Int lastValid = currentTile;     // ostatni bezpieczny kafelek

        while (true)
        {
            Vector2Int next = probe + dir;
            Vector3 nextWorld = TileToWorld(next);

            var nextData = TileLogicManager.Instance.GetCellDataAt(nextWorld);
            var currentData = TileLogicManager.Instance.GetCellDataAt(TileToWorld(probe));

            // brak danych → koniec na ostatnim bezpiecznym
            if (nextData == null) break;

            // przeszkody twarde/miękkie lub nieprzechodnie → koniec PRZED nimi
            // (strzałka ma walkable = false w danych siatki, ale wjeżdżamy na nią – 21.12.2026: na lodzie jednostka omijała strzałki)
            if ((!nextData.walkable && !nextData.isArrow && !CanEnterNonWalkableTile(nextData, next)) || nextData.isObstacleHard || nextData.isObstacleSoft)
                break;

            // zajęty cel → koniec (nie wjeżdżamy na jednostkę)
            if (!CanReserve(next, this))
                break;

            // --- sprawdzenie narożnika dla ruchu po skosie ---
            Vector2Int sideA = new(next.x, probe.y);
            Vector2Int sideB = new(probe.x, next.y);

            var dataA = TileLogicManager.Instance.GetCellDataAt(TileToWorld(sideA));
            var dataB = TileLogicManager.Instance.GetCellDataAt(TileToWorld(sideB));

            bool hardCorner = (dataA != null && dataA.isObstacleHard) || (dataB != null && dataB.isObstacleHard);
            bool bothSoft = (dataA != null && dataA.isObstacleSoft) && (dataB != null && dataB.isObstacleSoft);

            // Hard blokuje, ale dwa Softy już NIE
            if (hardCorner) break;
            if (bothSoft) { /* kontynuuj, nie przerywaj */ }

            // (Soft+Soft już nie blokuje – nic tu nie rób)

            // w pozostałych przypadkach możemy rozważyć ignorowanie blokady:
            bool sideA_unit = OccupiedBy.TryGetValue(sideA, out var moverA) && moverA != null;
            bool sideB_unit = OccupiedBy.TryGetValue(sideB, out var moverB) && moverB != null;
            bool softA = dataA != null && dataA.isObstacleSoft;
            bool softB = dataB != null && dataB.isObstacleSoft;
            bool singleSoft = softA ^ softB;

            // 🔒 Specjalny zakaz dla skrzyni — skrzynia NIE MOŻE wejść na "walkable", które nie jest jej dozwolone
            if (moverType == GridMoverType.Chest)
            {
                if (!TileLogicManager.Instance.CanChestEnter(nextData))
                {
                    break; // zatrzymaj ślizg przed wejściem na niedozwolony kafel
                }
            }

            // next jest przechodni → zapamiętujemy go jako ostatni bezpieczny
            lastValid = next;

            // strzałka (także na lodzie) kończy ślizg na sobie – dalej prowadzi logika strzałek
            if (nextData.isArrow && moverType != GridMoverType.Chest) break;

            // jeżeli next nie jest śliski - OBSŁUGA ŚLIZGU → różne zasady dla Player i Chest
            if (!nextData.isSlippery)
            {
                if (moverType == GridMoverType.Chest)
                {
                    // ❌ skrzynia NIE MOŻE wejść na to pole — koniec ślizgu
                    if (!TileLogicManager.Instance.CanChestEnter(nextData))
                    {
                        // zostajemy na ostatnim "legalnym" slipper
                        break;
                    }
                }

                // ✔️ tutaj wiemy, że skrzynia MOŻE wejść
                lastValid = next;
                break;
            }

            // inaczej sondę przesuwamy dalej po lodzie
            probe = next;
        }

        // jeśli nie ma gdzie jechać – koniec ślizgu
        if (lastValid == currentTile)
        {
            isSliding = false;
            return;
        }

        // jedziemy do ustalonego kafelka (ostatni po lodzie lub pierwszy poza nim)
        if (!isSliding) UnitVoice.SlideStarted(this);
        isSliding = true;
        atTileCenter = false;
        InternalRequestPathTo(TileToWorld(lastValid));
        moving = true;
    }
    public bool HasJustPushedBox()
    {
        bool value = justPushedBox;
        justPushedBox = false;
        return value;
    }
    public void MarkJustPushedBox()
    {
        justPushedBox = true;
    }

    // ===============================================
    // 🔧 Naprawa ścieżek — blokady diagonalne Hard
    // ===============================================
    private static bool IsTileWalkable(Vector2Int t)
    {
        var d = TileLogicManager.Instance.GetCellDataAt(TileToWorld(t));
        bool blockedByTile = d != null && (d.isObstacleHard || d.isObstacleSoft);
        bool blockedByUnit = OccupiedBy.ContainsKey(t) || ReservedBy.ContainsKey(t);
        return !blockedByTile && !blockedByUnit;
    }

    private static bool IsHard(Vector2Int t)
    {
        var d = TileLogicManager.Instance.GetCellDataAt(TileToWorld(t));
        return d != null && d.isObstacleHard;
    }

    private static List<Vector2Int> EnforceDiagonalRules(List<Vector2Int> raw)
    {
        if (raw == null || raw.Count < 2) return raw;
        var result = new List<Vector2Int> { raw[0] };

        for (int i = 1; i < raw.Count; i++)
        {
            var from = result[result.Count - 1];
            var to = raw[i];

            bool isDiagonal = (from.x != to.x) && (from.y != to.y)
                              && Mathf.Abs(from.x - to.x) == 1 && Mathf.Abs(from.y - to.y) == 1;
            if (isDiagonal && IsDiagonalMoveBlocked(from, to))
            {
                var sideA = new Vector2Int(to.x, from.y);
                var sideB = new Vector2Int(from.x, to.y);

                if (IsTileWalkable(sideA) && !IsHard(sideA))
                {
                    result.Add(sideA);
                    result.Add(to);
                }
                else if (IsTileWalkable(sideB) && !IsHard(sideB))
                {
                    result.Add(sideB);
                    result.Add(to);
                }
                else
                {
                    if (IsTileWalkable(sideA)) result.Add(sideA);
                    if (IsTileWalkable(sideB)) result.Add(sideB);
                    result.Add(to);
                }
            }
            else
            {
                result.Add(to);
            }
        }
        return result;
    }
    // ======================================================
    // 🧩 FUNKCJE POMOCNICZE DLA STRZAŁEK (Arrow Tiles)
    // ======================================================
    public Vector2Int GetLastDirection()
    {
        return lastDirection;
    }
    public void ForceMove(Vector2Int direction)
    {
        undoArrowDir = null;

        // 🧹 Ruch wymuszony przez strzałkę kasuje wcześniejsze rozkazy
        pendingCommand = null;

        // 🔹 Wymuszenie natychmiastowego ruchu o jedno pole
        Vector2Int next = currentTile + direction;

        // 🔸 Sprawdź kafelek docelowy w logice siatki
        var targetData = TileLogicManager.Instance.GetCellDataAt(
            new Vector3(next.x + 0.5f, next.y + 0.5f, 0));

        bool blocked = false;

        if (targetData == null)
        {
            blocked = true;
        }
        else if (moverType == GridMoverType.Chest)
        {
            // Skrzynia korzysta z własnych zasad (może wejść np. na wodę)
            if (!TileLogicManager.Instance.CanChestEnter(targetData))
                blocked = true;
        }
        else
        {
            // Player / Enemy – klasyczne zasady
            if ((!targetData.walkable && !CanEnterNonWalkableTile(targetData, next)) || targetData.isObstacleHard)
                blocked = true;
        }

        if (blocked)
        {
            Debug.Log($"{name}: ForceMove zablokowany – nie można wejść na {next}");
            return;
        }

        // ✅ Jeśli nie ma blokady – ustaw prostą ścieżkę na JEDEN kafelek
        ClearAllReservationsOwnedBy(this);
        nextTile = null;
        pathTiles.Clear();
        pathIndex = 0;
        repathAttempts = 0;

        pathTiles.Add(next);
        moving = true;
    }

    public void SetArrowChain(bool value)
    {
        isOnArrowChain = value;
    }
    public bool IsOnArrowChain()
    {
        return isOnArrowChain;
    }
    public bool IsArrowOnCooldown()
    {
        return arrowMoveCooldown > 0f;
    }
    /// <summary>Pole, na które jednostka właśnie wchodzi (w trakcie kroku), a jeśli stoi – pole, na którym stoi.</summary>
    public Vector2Int GetEnteringOrCurrentTile() => nextTile ?? currentTile;

    public Vector2Int GetCurrentTile()
    {
        return currentTile;
    }

    // ===============================================
    // 🔹 Zatrzymanie ruchu z zewnątrz (np. przy zmianie rozkazu)
    // ===============================================
    public void StopMoving()
    {
        if (CommandsLocked) return;

        // ❌ Podczas ślizgu lub jazdy po łańcuchu strzałek
        // ignorujemy próby zatrzymania z zewnątrz.
        if (isSliding || isOnArrowChain)
        {
            if (logDebug)
                Debug.Log($"{name}: StopMoving zignorowane – jednostka ślizga się / jest na łańcuchu strzałek.");
            return;
        }

        // 🧱 KLUCZOWA ZMIANA:
        // Jeśli jesteśmy w trakcie kroku A→B (nextTile != null i NIE jesteśmy w centrum kafla),
        // to NIE przerywamy ruchu w połowie.
        // Po prostu czyścimy dalszą ścieżkę i pozwalamy dokończyć dojście do B.
        if (nextTile != null && !atTileCenter)
        {
            pathTiles.Clear();
            pathIndex = 0;
            // po dojściu do B reachedEndOfCurrentPath będzie true → moving=false samo się ustawi
            if (logDebug)
                Debug.Log($"{name}: StopMoving odroczone – dokończę krok do {nextTile.Value} i zatrzymam się na nim.");
            return;
        }

        // klasyczne zatrzymanie (stoimy na kafelku)
        ClearAllReservationsOwnedBy(this);
        nextTile = null;
        moving = false;
        pathTiles.Clear();
        pathIndex = 0;
    }

    // ======================================================
    // 🔄 TELEPORTACJA – używane przez TeleportEntry
    // ======================================================
    public void TeleportTo(Vector3 worldPos)
    {
        // 1) Zwolnij stary kafelek w systemie OccupiedBy
        ReleaseIfOccupiedBy(currentTile, this);

        // 2) Przeskocz na nowy środek kafelka
        Vector2 snapped = SnapCenter(worldPos);
        transform.position = snapped;

        // 3) Zaktualizuj współrzędne kafelka
        currentTile = WorldToTile(snapped);

        // 🔥 Najpierw sprawdź: czy na polu stoi skrzynia?
        GridMover previousOccupier = null;
        OccupiedBy.TryGetValue(currentTile, out previousOccupier);

        // Jeżeli Player wylądował na skrzyni → natychmiast ginie
        if (moverType == GridMoverType.Player && previousOccupier != null)
        {
            if (previousOccupier.moverType == GridMoverType.Chest)
            {
                var hp = GetComponent<Health>();
                if (hp != null) hp.TakeDamage(hp.MaxHP);
                return;
            }
        }

        // 4) Zajmij nowy kafelek
        Occupy(currentTile, this);

        // 5) Wyczyść ścieżkę i stany ruchu
        pathTiles.Clear();
        pathIndex = 0;
        nextTile = null;
        moving = false;

        // 🧊 Po teleportacji NIE ma ślizgu,
        // a poprzedni kierunek ruchu jest zapominany
        isSliding = false;
        lastDirection = Vector2Int.zero;

        // 🧹 Skasuj też wszystkie wcześniej zapamiętane rozkazy
        pendingCommand = null;

        // po teleportacji stoimy IDEALNIE w środku kafelka
        atTileCenter = true;

        if (TileLogicManager.Instance != null)
        {
            var currentCellData = TileLogicManager.Instance.GetCellDataAt(TileToWorld(currentTile));

            // 🌀 TELEPORT — obsługa wejścia
            if (currentCellData != null && currentCellData.hasTeleport)
            {
                currentCellData.teleport.HandleUnitStepOn(gameObject);
            }

            // 🔹 standardowa logika pól
            TileLogicManager.Instance.HandlePlayerOnTile(gameObject);
        }
    }
    public static bool IsCellOccupied(Vector2Int tile)
    {
        return OccupiedBy.ContainsKey(tile);
    }
}