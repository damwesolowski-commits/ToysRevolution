using UnityEngine;
using Pathfinding;

public class ClickToMove2D : MonoBehaviour
{
    [SerializeField] private GridMover gridMover;                  // ruch tej jednostki
    [SerializeField] private PlayerMeleeAttack playerMeleeAttack;  // jej atak
    [SerializeField] private SelectableHighlight selectable;       // info, czy jest zaznaczona
    private BuilderBuilder builderBuilder;                           // budowanie muru (dodawany automatycznie)
    private PickaxeBreaker pickaxeBreaker;                         // rozbijanie przeszkód kilofem (dodawany automatycznie)
    private TntCarrier tntCarrier;
    private RangedShooter rangedShooter;
    private bool tntPressed;                                        // LPM wciśnięty w trybie celowania TNT
    private Vector2 tntPressScreen;
    private bool backpackWasOpenAtPress;
    private UnitBackpackPopup backpackPopup;                       // plecak nad jednostką (LPM na zaznaczonej jednostce)
    private bool wasSelectedAtPress;
    private CookSummoner cookSummoner;                             // zbieranie resztek i tworzenie żołnierzy (dodawany automatycznie)

    private Camera mainCam;

    private void Start()
    {
        mainCam = Camera.main;

        if (gridMover == null)
            gridMover = GetComponent<GridMover>();

        if (playerMeleeAttack == null)
            playerMeleeAttack = GetComponent<PlayerMeleeAttack>();

        if (selectable == null)
            selectable = GetComponent<SelectableHighlight>();

        // komponent do rozbijania kilofem – dodajemy sami, żeby nie trzeba było zmieniać prefabu
        pickaxeBreaker = GetComponent<PickaxeBreaker>();
        if (pickaxeBreaker == null)
            pickaxeBreaker = gameObject.AddComponent<PickaxeBreaker>();

        builderBuilder = GetComponent<BuilderBuilder>();
        if (builderBuilder == null)
            builderBuilder = gameObject.AddComponent<BuilderBuilder>();

        cookSummoner = GetComponent<CookSummoner>();
        if (cookSummoner == null)
            cookSummoner = gameObject.AddComponent<CookSummoner>();

        rangedShooter = GetComponent<RangedShooter>();
        if (rangedShooter == null && !CompareTag("Enemy"))
            rangedShooter = gameObject.AddComponent<RangedShooter>();

        tntCarrier = GetComponent<TntCarrier>();
        if (tntCarrier == null && !CompareTag("Enemy"))
            tntCarrier = gameObject.AddComponent<TntCarrier>();

        backpackPopup = GetComponent<UnitBackpackPopup>();
        if (backpackPopup == null && !CompareTag("Enemy"))
            backpackPopup = gameObject.AddComponent<UnitBackpackPopup>();
    }

    private const float ClickDragThreshold = 15f; // jak w SelectionManager: dalej = przeciąganie ramki zaznaczenia

    private Vector2 leftPressScreen;
    private bool leftPressOverUi;

    private void Update()
    {
        if (builderBuilder != null && builderBuilder.IsRecoveringWall)
        {
            leftPressOverUi = true;
            tntPressed = false;
            return;
        }
        // Panel gry właśnie obsługuje kliknięcie w mapę (np. przydzielanie przedmiotu z plecaka)
        if (GameHud.BlocksWorldInput)
            return;

        // Tryb celowania beczką TNT (wybranej w plecaku) przejmuje mysz
        if (tntCarrier != null && tntCarrier.IsTargeting)
        {
            HandleTntTargeting();
            return;
        }

        // Tryb celowania bronią dystansową (wybraną w plecaku)
        if (rangedShooter != null && rangedShooter.IsTargeting)
        {
            HandleRangedTargeting();
            return;
        }

        // po podpaleniu TNT jednostka nie przyjmuje rozkazów
        if (tntCarrier != null && tntCarrier.IsCommitted)
            return;

        // LPM = użycie zdolności broni (kilof, Budowniczy...)
        HandleAbilityClick();

        // PPM = ruch lub atak
        if (!Input.GetMouseButtonDown(1))
            return;

        // PPM nad otwartym plecakiem albo nad panelem gry nie jest rozkazem
        if (UnitBackpackPopup.IsMouseOverAny() || GameHud.IsPointerOverUi())
            return;

        // TYLKO zaznaczona jednostka przyjmuje rozkaz
        if (selectable != null && !selectable.IsSelected)
            return;

        // rozkaz gracza (ruch / atak): zapis stanu gry dla „Cofnij” i wznowienie gry zatrzymanej po cofnięciu
        GameHistory.BeforeOrder(this);

        Vector3 clickPos = GetWorldClickPosition();

        // 1) Najpierw spróbuj wydać rozkaz ataku
        if (TryIssueAttackCommand(clickPos))
        {
            if (pickaxeBreaker != null) pickaxeBreaker.Cancel();
            if (builderBuilder != null) builderBuilder.Cancel();
            if (cookSummoner != null) cookSummoner.Cancel();
            UnitVoice.AttackOrdered(this);
            return;
        }

        // 2) Jeśli nie kliknęliśmy w wroga → rozkaz ruchu na wskazane pole.
        //    Pole, na które nie wejdzie → odmawia głosem.
        var grid = TileLogicManager.Instance != null ? TileLogicManager.Instance.groundTilemap : null;
        if (grid != null)
        {
            var cell = (Vector2Int)grid.WorldToCell(clickPos);
            UnitVoice.MoveOrdered(this, cell, FindReaction(cell, clickPos));
        }
        IssueMoveCommand(clickPos);
    }

    /// <summary>Co żołnierz od razu powie o klikniętym polu: odmowa i jej powód albo strach (null = zwykłe „Idę!”).</summary>
    private VoiceSituation? FindReaction(Vector2Int cell, Vector3 clickPos)
    {
        if (AbilityCursor.IsForbiddenCell(cell))
        {
            // przeszkoda do rozbicia: podpowiedź; żołnierz z kilofem sam proponuje rozbicie (LPM)
            if (PickaxeBreaker.IsBreakableAt((Vector3Int)cell, UnitVoice.BreakableTiles))
                return pickaxeBreaker != null && pickaxeBreaker.CanUseAt(clickPos)
                    ? VoiceSituation.BreakableReady : VoiceSituation.Breakable;
            if (PickaxeBreaker.IsSolidWallAt((Vector3Int)cell)) return VoiceSituation.Wall;
            if (ColorBlock.IsDeadlyBlockAt(cell)) return VoiceSituation.Block;
            return VoiceSituation.Refuse;                                                      // skarpa, ozdoba, poza mapą
        }
        if (gridMover != null && gridMover.IsWaterClosed(cell)) return VoiceSituation.Water;   // woda bez dętki

        if (gridMover != null && gridMover.IsDeadlyFor(cell)) return VoiceSituation.Fear;      // idzie, ale się boi

        // kolega stoi na tym polu; gdy właśnie idzie, pole może się zwolnić – wtedy bez odmowy
        var other = GridMover.GetOccupantOrReserver(cell);
        if (other != null && other != gridMover && other.moverType != GridMover.GridMoverType.Chest &&
            other.CompareTag("Player") && !other.IsMoving())
            return VoiceSituation.Occupied;
        return null;
    }

    /// <summary>
    /// LPM (zwykłe kliknięcie, bez przeciągania ramki zaznaczenia) na polu, na którym zaznaczona jednostka
    /// może użyć zdolności swojej broni: rozbicie przeszkody kilofem albo budowa muru.
    /// </summary>
    private void HandleAbilityClick()
    {
        if (Input.GetMouseButtonDown(0))
        {
            leftPressScreen = Input.mousePosition;
            leftPressOverUi = (UnityEngine.EventSystems.EventSystem.current != null &&
                               UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject()) ||
                              UnitBackpackPopup.IsMouseOverAny() || GameHud.IsPointerOverUi();
            // plecak otwiera się tylko, gdy jednostka była zaznaczona JUŻ przed kliknięciem
            wasSelectedAtPress = selectable == null || selectable.IsSelected;
            // ponowny LPM na jednostce przy otwartym plecaku zamyka go (nie otwiera od nowa)
            backpackWasOpenAtPress = backpackPopup != null && backpackPopup.WasOpenAtPress;
        }

        if (!Input.GetMouseButtonUp(0))
            return;

        // klik w interfejs albo przeciąganie ramki zaznaczenia → to nie jest użycie zdolności
        if (leftPressOverUi)
            return;
        if (Vector2.Distance(leftPressScreen, (Vector2)Input.mousePosition) > ClickDragThreshold)
            return;

        if (selectable != null && !selectable.IsSelected)
            return;

        Vector3 clickPos = GetWorldClickPosition();

        // klik w samą (wcześniej zaznaczoną) jednostkę → plecak
        if (backpackPopup != null && wasSelectedAtPress && gridMover != null &&
            TileLogicManager.Instance != null && TileLogicManager.Instance.groundTilemap != null &&
            (Vector2Int)TileLogicManager.Instance.groundTilemap.WorldToCell(clickPos) == gridMover.GetCurrentTile())
        {
            if (!backpackWasOpenAtPress) backpackPopup.Open();
            return;
        }

        if (pickaxeBreaker != null && pickaxeBreaker.TryStartBreaking(clickPos))
            return;

        if (builderBuilder != null && builderBuilder.TryStartBuilding(clickPos))
            return;

        if (cookSummoner != null && cookSummoner.TryUse(clickPos))
            return;
    }

    /// <summary>
    /// Celowanie TNT: LPM na pole = atak; PPM / Esc / odznaczenie jednostki = anuluj.
    /// </summary>
    private void HandleTntTargeting()
    {
        if ((selectable != null && !selectable.IsSelected) ||
            Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(1))
        {
            tntCarrier.CancelTargeting();
            tntPressed = false;
            return;
        }

        if (Input.GetMouseButtonDown(0))
        {
            bool overUi = (UnityEngine.EventSystems.EventSystem.current != null &&
                           UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject()) ||
                          GameHud.IsPointerOverUi();
            tntPressed = !overUi;
            tntPressScreen = Input.mousePosition;
        }

        if (!Input.GetMouseButtonUp(0) || !tntPressed)
            return;
        tntPressed = false;

        if (Vector2.Distance(tntPressScreen, (Vector2)Input.mousePosition) > ClickDragThreshold)
            return;

        var tl = TileLogicManager.Instance;
        if (tl == null || tl.groundTilemap == null) return;

        Vector2Int tile = (Vector2Int)tl.groundTilemap.WorldToCell(GetWorldClickPosition());
        if (tntCarrier.StartAttack(tile))   // StartAttack kończy też celowanie
            UnitVoice.AttackOrdered(this);
    }

    /// <summary>
    /// Celowanie bronią dystansową: LPM na pole w zasięgu = strzał; PPM / Esc / odznaczenie = anuluj.
    /// </summary>
    private void HandleRangedTargeting()
    {
        if ((selectable != null && !selectable.IsSelected) ||
            Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(1))
        {
            rangedShooter.CancelTargeting();
            tntPressed = false;
            return;
        }

        if (Input.GetMouseButtonDown(0))
        {
            bool overUi = (UnityEngine.EventSystems.EventSystem.current != null &&
                           UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject()) ||
                          GameHud.IsPointerOverUi();
            tntPressed = !overUi;
            tntPressScreen = Input.mousePosition;
        }

        if (!Input.GetMouseButtonUp(0) || !tntPressed)
            return;
        tntPressed = false;

        if (Vector2.Distance(tntPressScreen, (Vector2)Input.mousePosition) > ClickDragThreshold)
            return;

        var tl = TileLogicManager.Instance;
        if (tl == null || tl.groundTilemap == null) return;

        Vector2Int tile = (Vector2Int)tl.groundTilemap.WorldToCell(GetWorldClickPosition());
        rangedShooter.TryShootAt(tile);   // poza zasięgiem – nic się nie dzieje, celowanie trwa dalej
    }

    /// <summary>
    /// Zwraca pozycję kliknięcia w świecie (z=0).
    /// </summary>
    private Vector3 GetWorldClickPosition()
    {
        Vector3 clickPos = mainCam.ScreenToWorldPoint(Input.mousePosition);
        clickPos.z = 0f;
        return clickPos;
    }

    /// <summary>
    /// Jeśli kliknięto w wroga, wydaje rozkaz ataku i zwraca true.
    /// </summary>
    private bool TryIssueAttackCommand(Vector3 clickPos)
    {
        RaycastHit2D hit = Physics2D.Raycast(clickPos, Vector2.zero);
        if (hit.collider == null)
            return false;

        bool isEnemy =
            hit.collider.CompareTag("Enemy") ||
            hit.collider.gameObject.layer == LayerMask.NameToLayer("Enemies");

        if (!isEnemy)
            return false;

        var enemyHealth = hit.collider.GetComponentInParent<Health>();

        // 🧨 z beczką TNT PPM na wroga = atak TNT na jego pole
        if (enemyHealth != null && tntCarrier != null && tntCarrier.HasTnt)
        {
            var eg = enemyHealth.GetComponent<GridMover>();
            Vector2Int targetTile = eg != null ? eg.GetCurrentTile()
                : (Vector2Int)TileLogicManager.Instance.groundTilemap.WorldToCell(enemyHealth.transform.position);
            tntCarrier.StartAttack(targetTile);
            return true;
        }

        if (enemyHealth != null && playerMeleeAttack != null)
        {
            // NOWY ROZKAZ ATAKU.
            // StartCombat samo zatrzyma ruch i wyczyści kolejkę w GridMoverze.
            playerMeleeAttack.StartCombat(enemyHealth.transform);
        }

        // przy rozkazie ataku NIE wydajemy rozkazu ruchu – ściganiem zajmuje się PlayerMeleeAttack
        return true;
    }

    /// <summary>
    /// Wydaje zwykły rozkaz ruchu do klikniętej pozycji.
    /// </summary>
    private void IssueMoveCommand(Vector3 clickPos)
    {
        // nowy rozkaz ruchu przerywa rozbijanie
        if (pickaxeBreaker != null)
            pickaxeBreaker.Cancel();

        if (builderBuilder != null)
            builderBuilder.Cancel();

        if (cookSummoner != null)
            cookSummoner.Cancel();

        if (tntCarrier != null)
            tntCarrier.CancelApproach();

        if (rangedShooter != null)
            rangedShooter.CancelShot();

        // przerwij ewentualny tryb walki (StopCombat zatrzyma ruch i wyczyści kolejkę)
        if (playerMeleeAttack != null)
        {
            playerMeleeAttack.StopCombat();
        }

        if (gridMover == null)
            return;

        var p = clickPos;

        // snap do środka kafelka
        p.x = Mathf.Floor(p.x) + 0.5f;
        p.y = Mathf.Floor(p.y) + 0.5f;

        // dopasuj do najbliższego walkable node'a w grafie A*
        var nn = AstarPath.active.GetNearest(p, NNConstraint.Default);
        if (nn.node != null && nn.node.Walkable)
            p = (Vector3)nn.position;

        // bezpośrednio każemy GridMoverowi iść w to miejsce
        gridMover.RequestPathTo(p);
    }
}
