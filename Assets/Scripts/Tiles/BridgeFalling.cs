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
    private const float WarningFramesPerSecond = 48f;
    private const float WarningSeconds = 0.56f;
    private const float CollapseAnimationSeconds = 0.73f;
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
                collapseProgress = Mathf.MoveTowards(collapseProgress, 1f, Time.deltaTime / CollapseAnimationSeconds);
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
        if (bridgeRenderer == null || collapseFrames == null || collapseFrames.Length == 0) return;
        int index = Mathf.RoundToInt(collapseProgress * (collapseFrames.Length - 1));
        Sprite frame = collapseFrames[index];
        if (frame == null) return;
        bridgeRenderer.enabled = true;
        bridgeRenderer.sprite = frame;
    }

    private bool IsSomethingOnBridge()
    {
        Vector3Int bridgeCell = tileLogic.groundTilemap.WorldToCell(transform.position);

        // 🟦 Player
        foreach (var player in GameObject.FindGameObjectsWithTag("Player"))
        {
            Vector3Int playerCell = tileLogic.groundTilemap.WorldToCell(player.transform.position);
            if (playerCell == bridgeCell)
                return true;
        }

        // 🔴 Enemy
        foreach (var enemy in GameObject.FindGameObjectsWithTag("Enemy"))
        {
            Vector3Int enemyCell = tileLogic.groundTilemap.WorldToCell(enemy.transform.position);
            if (enemyCell == bridgeCell)
                return true;
        }

        // 🔵 Ball (kula)
        foreach (var ball in GameObject.FindGameObjectsWithTag("Ball"))
        {
            Vector3Int ballCell = tileLogic.groundTilemap.WorldToCell(ball.transform.position);
            if (ballCell == bridgeCell)
                return true;
        }

        // 🟫 Box (skrzynia)
        foreach (var chest in GameObject.FindGameObjectsWithTag("Chest"))
        {
            Vector3Int chestCell = tileLogic.groundTilemap.WorldToCell(chest.transform.position);
            if (chestCell == bridgeCell)
                return true;
        }

        return false;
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

        // 🔹 Zniszcz jednostki, które stoją na moście
        Vector2 size = new Vector2(0.9f, 0.9f);
        var hits = Physics2D.OverlapBoxAll(transform.position, size, 0f);
        foreach (var h in hits)
        {
            if (h.CompareTag("Player") || h.CompareTag("Ball"))
            {
                TileLogicManager.Instance.HandlePlayerOnTile(h.gameObject);
            }
        }

        // 🟫 Sprawdź skrzynie na tym samym polu co most (bez użycia fizyki)
        Vector3Int bridgeCell = tileLogic.groundTilemap.WorldToCell(transform.position);

        foreach (var chest in GameObject.FindGameObjectsWithTag("Chest"))
        {
            Vector3Int chestCell = tileLogic.groundTilemap.WorldToCell(chest.transform.position);
            if (chestCell == bridgeCell)
            {
                TileLogicManager.Instance.HandleUnitOnTile(chest);
            }
        }

        // 🔹 Zamień sprite na „zawalony most” (ustawiany w prefabie)
        if (sr != null && brokenSprite != null)
        {
            sr.enabled = true;
            sr.sprite = brokenSprite;
        }
        if (collapseFrames != null && collapseFrames.Length > 0)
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
            if (brokenSprite != null) { sr.enabled = true; sr.sprite = brokenSprite; }
            else sr.enabled = false;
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
