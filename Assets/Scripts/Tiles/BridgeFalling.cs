using UnityEngine;
using UnityEngine.Tilemaps;
using System.Collections.Generic;

[RequireComponent(typeof(SpriteRenderer))]
[RequireComponent(typeof(BoxCollider2D))]
public class BridgeFalling : MonoBehaviour, IUndoAware
{
    [Header("Czas do zapadnięcia (sekundy)")]
    public float collapseDelay = 1.7f;

    [Header("Efekty")]
    public AudioSource crumbleSound;
    public Animator animator;
    [Header("Wygląd po zawaleniu")]
    public Sprite brokenSprite; // sprite zawalonego mostu, ustawiany w prefabie

    [Header("Stan na początku etapu")]
    [Tooltip("Most zawalony od startu etapu – do odbudowy przez Budowniczego (ustawiane w edytorze map: „Na początku: zawalony”).")]
    public bool collapsedAtStart = false;


    [SerializeField] private Sprite[] warningFrames;
    [SerializeField] private Sprite[] collapseFrames;
    [SerializeField, UndoIgnore] private Sprite[] chasmCollapseFrames;
    private const float WarningFramesPerSecond = 48f;
    private const float WarningSeconds = 0.56f;
    private const float CollapseAnimationSeconds = 0.73f;
    private const float ChasmCollapseSeconds = 0.62f;

    private bool UsesChasmAnimation => chasmCollapseFrames != null && chasmCollapseFrames.Length > 0 &&
        tileLogic != null && tileLogic.IsChasmAt(transform.position);

    private Sprite[] ActiveCollapseFrames => UsesChasmAnimation ? chasmCollapseFrames : collapseFrames;
    private float collapseProgress = 1f;
    [UndoIgnore] private SpriteRenderer bridgeRenderer;

    private bool isTriggered = false;
    private bool isCollapsed = false;
    private float timer = 0f;
    private Sprite originalSprite;   // wygląd całego mostu (do odbudowy)

    // Rejestr mostów po polach siatki – po to, żeby Budowniczy mógł znaleźć zawalony most do odbudowy
    private static readonly Dictionary<Vector2Int, BridgeFalling> Registry = new();
    private Vector2Int registeredCell;

    /// <summary>Czy ten most jest teraz zawalony (pole czeka na odbudowę).</summary>
    public bool IsCollapsed => isCollapsed;

    /// <summary>Zwraca zawalony most stojący na tym polu (albo null).</summary>
    public static BridgeFalling GetCollapsedAt(Vector2Int cell)
    {
        return Registry.TryGetValue(cell, out var b) && b != null && b.isCollapsed ? b : null;
    }

    void OnDestroy()
    {
        if (Registry.TryGetValue(registeredCell, out var b) && b == this)
            Registry.Remove(registeredCell);
    }

    private TileLogicManager tileLogic;
    private GraphPenaltySetter graphPenaltySetter;

    void Start()
    {
        tileLogic = TileLogicManager.Instance;
        graphPenaltySetter = GraphPenaltySetter.Instance;

        // 🔹 Ustal pozycję mostu na siatce
        Vector3Int bridgeCell = tileLogic.groundTilemap.WorldToCell(transform.position);
        Vector2Int gridPos = (Vector2Int)bridgeCell;

        bridgeRenderer = GetComponent<SpriteRenderer>();
        if (bridgeRenderer != null) originalSprite = bridgeRenderer.sprite;
        registeredCell = gridPos;
        Registry[gridPos] = this;

        // 🔹 Pobierz lub utwórz dane komórki w GridData
        var cell = tileLogic.gridData.GetCell(gridPos);
        if (cell == null)
        {
            cell = new GridData.CellData()
            {
                position = gridPos,
                walkable = true,
                isObstacleHard = false,
                isObstacleSoft = false,
                isDeadly = false,
                isBridge = true,
                isArrow = false,
                arrowDirection = Vector2Int.zero
            };
            tileLogic.gridData.SetCell(gridPos, cell);
        }
        else
        {
            cell.walkable = true;
            cell.isBridge = true;
            cell.isObstacleHard = false;
            cell.isObstacleSoft = false;
            cell.isDeadly = false;
        }

        // 🔹 Zneutralizuj wodę pod prefabem mostu (dla pathfindingu i logiki)
        tileLogic.SetTileNeutralized(transform.position, true);

        // 🔹 Most zawalony od początku etapu: od razu stan po zawaleniu, bez animacji i dźwięku
        if (collapsedAtStart && !isCollapsed) CollapseAtStart();

        //Debug.Log($"🌉 Most dodany do GridData i zarejestrowany jako przechodni ({transform.position})");
    }

    // --- Cofnij / Ponów: pola (czy ruszył, czy się zawalił, licznik) odtwarzają się same; animator trzeba ustawić ---
    public void OnUndoBeforeRestore() { }

    public void OnUndoRestored()
    {
        if (isCollapsed) DrawCollapseFrame();
        else if (isTriggered) DrawWarningFrame();
        if (animator == null) return;
        animator.Rebind();
        animator.Update(0f);
        if (isTriggered || isCollapsed) animator.SetTrigger("StartCollapse");
        if (isCollapsed) animator.SetTrigger("Collapse");
    }

    void Update()
    {
        if (GameHistory.IsPaused) return;   // gra stoi po cofnięciu
        if (isCollapsed)
        {
            if (collapseProgress < 1f)
            {
                float duration = UsesChasmAnimation ? ChasmCollapseSeconds : CollapseAnimationSeconds;
                collapseProgress = Mathf.MoveTowards(collapseProgress, 1f, Time.deltaTime / duration);
                DrawCollapseFrame();
            }
            return;
        }

        // 🔍 Sprawdź, czy na moście stoi jednostka lub kula
        if (!isTriggered && IsSomethingOnBridge())
        {
            StartCollapse();
        }

        if (isTriggered)
        {
            timer -= Time.deltaTime;
            if (timer <= 0f)
                Collapse();
            else
                DrawWarningFrame();
        }
    }

    private void DrawWarningFrame()
    {
        if (bridgeRenderer == null || warningFrames == null || warningFrames.Length == 0) return;
        float warningDuration = Mathf.Min(WarningSeconds, Mathf.Max(0f, collapseDelay) * 0.4f);
        if (warningDuration <= 0f || timer > warningDuration)
        {
            if (originalSprite != null && bridgeRenderer.sprite != originalSprite)
                bridgeRenderer.sprite = originalSprite;
            return;
        }

        float elapsed = warningDuration - timer;
        int index = Mathf.FloorToInt(elapsed * WarningFramesPerSecond) % warningFrames.Length;
        Sprite frame = warningFrames[index];
        if (frame != null) bridgeRenderer.sprite = frame;
    }

    private void DrawCollapseFrame()
    {
        Sprite[] frames = ActiveCollapseFrames;
        if (bridgeRenderer == null || frames == null || frames.Length == 0) return;
        int index = Mathf.RoundToInt(collapseProgress * (frames.Length - 1));
        Sprite frame = frames[index];
        if (frame == null) return;
        bridgeRenderer.enabled = true;
        bridgeRenderer.sprite = frame;
    }

    private static readonly string[] OccupantTags = { "Player", "Enemy", "Ball", "Chest" };

    private IEnumerable<GameObject> GetBridgeOccupants()
    {
        var ground = tileLogic.groundTilemap;
        Vector3Int bridgeCell = ground.WorldToCell(transform.position);
        foreach (string occupantTag in OccupantTags)
        {
            foreach (var occupant in GameObject.FindGameObjectsWithTag(occupantTag))
            {
                if (ground.WorldToCell(occupant.transform.position) == bridgeCell)
                    yield return occupant;
            }
        }
    }

    private bool IsSomethingOnBridge()
    {
        using var occupants = GetBridgeOccupants().GetEnumerator();
        return occupants.MoveNext();
    }

    private void StartCollapse()
    {
        isTriggered = true;
        timer = collapseDelay;
        DrawWarningFrame();

        if (animator != null)
            animator.SetTrigger("StartCollapse");

        if (crumbleSound != null)
            crumbleSound.Play();

        //Debug.Log($"⏳ Most zaczyna się zapadać ({name})");
    }

    private void Collapse()
    {
        isCollapsed = true;

        // 🔹 przywróć normalny stan pola – już nie jest neutralizowane przez most
        tileLogic.SetTileNeutralized(transform.position, false);

        if (animator != null)
            animator.SetTrigger("Collapse");

        var sr = GetComponent<SpriteRenderer>();
        var col = GetComponent<BoxCollider2D>();
        if (sr) sr.enabled = false;
        if (col) col.enabled = false;

        // 🔹 deadly wraca
        var cell = tileLogic.GetCellDataAt(transform.position);
        if (cell != null)
        {
            cell.isDeadly = true;
            cell.isBridge = false;
        }

        // 🔹 Po zmianie logiki pola (most znika, deadly wraca) przelicz karę za ruch
        if (GraphPenaltySetter.Instance != null)
        {
            GraphPenaltySetter.Instance.RefreshPenaltyAtPosition(transform.position);
        }

        // Sprawdź te same pola siatki co przy uruchamianiu mostu, także dla wrogów.
        foreach (var occupant in GetBridgeOccupants())
        {
            if (occupant.CompareTag("Player") || occupant.CompareTag("Ball"))
                tileLogic.HandlePlayerOnTile(occupant);
            else
                tileLogic.HandleUnitOnTile(occupant);
        }

        // 🔹 Zamień sprite na „zawalony most” (ustawiany w prefabie)
        if (sr != null && brokenSprite != null)
        {
            sr.enabled = true;
            sr.sprite = brokenSprite;
        }
        Sprite[] frames = ActiveCollapseFrames;
        if (frames != null && frames.Length > 0)
        {
            collapseProgress = 0f;
            DrawCollapseFrame();
        }
        //Debug.Log($"💥 Most {name} zawalił się!");
    }

    /// <summary>
    /// Stan „zawalony” od startu etapu (collapsedAtStart): pole znowu zabija, a most czeka na odbudowę Budowniczego.
    /// Bez animacji (animator wyłączony, żeby nie przykrył obrazka zawalonego mostu – Rebuild włącza go z powrotem).
    /// </summary>
    private void CollapseAtStart()
    {
        isCollapsed = true;
        isTriggered = true;
        timer = 0f;
        collapseProgress = 1f;
        tileLogic.SetTileNeutralized(transform.position, false);
        if (animator != null) animator.enabled = false;

        var sr = GetComponent<SpriteRenderer>();
        var col = GetComponent<BoxCollider2D>();
        if (col) col.enabled = false;
        if (sr != null)
        {
            Sprite collapsedSprite = UsesChasmAnimation ? chasmCollapseFrames[chasmCollapseFrames.Length - 1] : brokenSprite;
            sr.enabled = collapsedSprite != null;
            if (sr.enabled) sr.sprite = collapsedSprite;
        }

        var cell = tileLogic.GetCellDataAt(transform.position);
        if (cell != null)
        {
            cell.isDeadly = true;
            cell.isBridge = false;
        }
        if (GraphPenaltySetter.Instance != null)
            GraphPenaltySetter.Instance.RefreshPenaltyAtPosition(transform.position);
    }

    /// <summary>
    /// Odbudowa mostu przez Budowniczego: most znowu jest cały, neutralizuje pole pod sobą
    /// i zawali się ponownie po wejściu jednostki.
    /// </summary>
    public void Rebuild()
    {
        if (!isCollapsed) return;

        isCollapsed = false;
        isTriggered = false;
        timer = 0f;
        collapseProgress = 1f;

        var sr = GetComponent<SpriteRenderer>();
        var col = GetComponent<BoxCollider2D>();
        if (sr != null)
        {
            sr.enabled = true;
            if (originalSprite != null) sr.sprite = originalSprite;
        }
        if (col != null) col.enabled = true;

        if (animator != null)
        {
            animator.enabled = true;   // wyłączony przy moście zawalonym od startu
            animator.Rebind();
            animator.Update(0f);
        }

        // most znowu neutralizuje pole pod sobą (woda/deadly)
        tileLogic.SetTileNeutralized(transform.position, true);

        var cell = tileLogic.GetCellDataAt(transform.position);
        if (cell != null)
        {
            cell.walkable = true;
            cell.isBridge = true;
            cell.isDeadly = false;
            cell.isObstacleHard = false;
            cell.isObstacleSoft = false;
        }

        if (GraphPenaltySetter.Instance != null)
            GraphPenaltySetter.Instance.RefreshPenaltyAtPosition(transform.position);
    }

    public void TriggerCollapse()
    {
        if (!isTriggered && !isCollapsed)
            StartCollapse();
    }
}
