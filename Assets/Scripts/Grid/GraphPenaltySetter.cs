using UnityEngine;
using Pathfinding;
using System.Collections;

public class GraphPenaltySetter : MonoBehaviour
{
    public static GraphPenaltySetter Instance { get; private set; }

    [Header("Soft Maski i ich kary (dla wszystkich jednostek)")]
    public LayerMask softMask1;
    public int softPenalty1 = 2000;

    public LayerMask softMask2;
    public int softPenalty2 = 4000;

    public LayerMask softMask3;
    public int softPenalty3 = 6000;

    // SoftMask4 – WODA (duża kara, ale nie blokada)
    [Header("SoftMask4 – WODA (duża kara, ale nie blokada)")]
    public LayerMask softMask4;
    public int softPenalty4 = 1000000;

    [Header("Tagi TileLogic")]
    [Tooltip("Tag dla pól Deadly (np. woda)")]
    [Range(0, 31)] public int deadlyTag = 1;

    [Tooltip("Tag dla kolców (Spikes)")]
    [Range(0, 31)] public int spikesTag = 2;

    [Tooltip("Tag dla wody (osobno od innych pól zabijających, bo towarzysz z dętką może po niej pływać)")]
    [Range(0, 31)] public int waterTag = 3;

    [Tooltip("Tag dla strzałek (towarzysze omijają je w pościgu)")]
    [Range(0, 31)] public int arrowTag = 4;

    /// <summary>
    /// Tag pola w grafie A*: kolce, woda, inne pole zabijające (dziura, przepaść, lawa, bagno, smar, płyta), strzałka albo 0.
    /// Pole zabijające przykryte mostem (stałym, spadającym, cyklicznym) jest zwykłym polem.
    /// Towarzysze (EnemyAI) nie wyznaczają tras przez pola z tagiem deadlyTag (i waterTag, gdy nie mają dętki).
    /// </summary>
    public uint TagFor(Vector3 worldPos, uint currentTag)
    {
        var tlm = TileLogicManager.Instance;
        if (tlm == null) return currentTag;
        var cell = tlm.GetCellDataAt(worldPos);
        if (cell == null) return currentTag;

        if (cell.isSpike) return (uint)spikesTag;
        if (cell.isDeadly && !cell.isObstacleHard && !cell.isObstacleSoft)
        {
            if (tlm.IsTileNeutralized(worldPos) || tlm.IsBridgeAt(worldPos)) return 0u;
            Vector2Int gp = (Vector2Int)tlm.groundTilemap.WorldToCell(worldPos);
            return tlm.IsWaterTile(gp) ? (uint)waterTag : (uint)deadlyTag;
        }
        if (cell.isDeadly) return (uint)deadlyTag;   // przeszkoda (i tak nieprzechodnia)
        if (cell.isArrow) return (uint)arrowTag;
        if (currentTag == deadlyTag || currentTag == spikesTag || currentTag == waterTag || currentTag == arrowTag) return 0u;
        return currentTag;
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Debug.LogWarning("Istnieje więcej niż jeden GraphPenaltySetter w scenie.");
        }
        Instance = this;
    }

    private IEnumerator Start()
    {
        // 👇 Poczekaj jedną klatkę aż TileLogicManager i tilemapy się zainicjalizują
        yield return null;

        // 👇 Teraz dopiero policz kary – będą poprawne już na pierwszym ruchu
        ApplyPenalties();

        Debug.Log("GraphPenaltySetter: kary policzone po starcie gry.");
    }

    /// <summary>
    /// Liczy karę za ruch w danym worldPos:
    /// - jeśli na polu jest przeszkoda (według danych gry) → pełna kara
    /// - jeśli jest most (RuleTile lub BridgeFalling) → 0
    /// - w przeciwnym razie: softMask1–4
    /// </summary>
    private uint CalculatePenaltyForPosition(Vector3 worldPos)
    {
        // Przeszkoda według danych gry (te same dane sprawdza GridMover przed wejściem na pole).
        // Sama fizyka (softMask) nie wystarcza: kafelek bez kolidera, np. zakończenia schodów na lewej i górnej
        // skarpie, był dla A* zwykłym polem – trasa szła przez niego, a jednostka stawała przed przeszkodą (22.12.2026).
        if (TileLogicManager.Instance != null)
        {
            var cell = TileLogicManager.Instance.GetCellDataAt(worldPos);
            if (cell != null && (cell.isObstacleSoft || cell.isObstacleHard))
                return (uint)Mathf.Max(softPenalty1, softPenalty4);
        }

        // 0️⃣ Most (RuleTile albo BridgeFalling) zawsze neutralizuje kary
        if (TileLogicManager.Instance != null &&
            TileLogicManager.Instance.IsBridgeAt(worldPos))
        {
            return 0;
        }

        uint penalty = 0;

        // 1️⃣ SoftMaski 1–3 (tak jak było)
        if (Physics2D.OverlapPoint(worldPos, softMask1))
            penalty = (uint)softPenalty1;
        else if (Physics2D.OverlapPoint(worldPos, softMask2))
            penalty = (uint)softPenalty2;
        else if (Physics2D.OverlapPoint(worldPos, softMask3))
            penalty = (uint)softPenalty3;

        // 2️⃣ Woda – LICZONA IDENTYCZNIE JAK W GridMoverze
        var tlm = TileLogicManager.Instance;
        if (tlm != null)
        {
            Vector3Int tilePos = tlm.groundTilemap.WorldToCell(worldPos);
            Vector2Int gridPos = (Vector2Int)tilePos;

            if (tlm.IsWaterTile(gridPos))
            {
                // duża kara za wodę, ale nie blokada
                penalty += (uint)softPenalty4;
            }
        }

        return penalty;
    }

    private void ApplyPenalties()
    {
        var gridGraph = AstarPath.active.data.gridGraph;
        if (gridGraph == null)
        {
            Debug.LogError("GraphPenaltySetter: Nie znaleziono GridGraph!");
            return;
        }

        if (TileLogicManager.Instance == null)
        {
            Debug.LogError("GraphPenaltySetter: Brak TileLogicManager.Instance!");
            return;
        }

        int deadlyCount = 0;
        int spikesCount = 0;

        foreach (var node in gridGraph.nodes)
        {
            if (node == null) continue;

            Vector3 worldPos = (Vector3)node.position;

            uint penalty = CalculatePenaltyForPosition(worldPos);
            node.Penalty = penalty;

            // 2) Tag z TileLogic (kolce / woda / inne pola zabijające)
            node.Tag = TagFor(worldPos, node.Tag);
            if (node.Tag == spikesTag) spikesCount++;
            else if (node.Tag == deadlyTag || node.Tag == waterTag) deadlyCount++;
        }

        Debug.Log($"✅ Tagi z TileLogic nadane. Deadly nodes = {deadlyCount}, Spikes nodes = {spikesCount}");
    }


    /// <summary>
    /// Stare pełne odświeżenie – jakby co wciąż działa.
    /// </summary>
    public void RefreshPenalties()
    {
        ApplyPenalties();
    }

    /// <summary>
    /// NOWE: przelicz TYLKO jeden node w okolicy worldPos.
    /// Użyjemy tego przy zawalaniu mostu.
    /// </summary>
    public void RefreshPenaltyAtPosition(Vector3 worldPos)
    {
        // przy wyjściu z Play A* i tilemapy bywają już zniszczone (np. GridMover.OnDisable zwalnia pola)
        if (AstarPath.active == null) return;
        if (TileLogicManager.Instance == null || TileLogicManager.Instance.groundTilemap == null) return;

        var gridGraph = AstarPath.active.data.gridGraph;
        if (gridGraph == null)
            return;

        var nodeInfo = gridGraph.GetNearest(worldPos);
        var node = nodeInfo.node;
        if (node == null)
            return;

        // 🔹 Kara za ruch (uwzględnia mosty i wodę)
        uint penalty = CalculatePenaltyForPosition((Vector3)node.position);
        node.Penalty = penalty;

        // 🔹 Tag z TileLogic (kolce / woda / inne pola zabijające; most = zwykłe pole)
        node.Tag = TagFor((Vector3)node.position, node.Tag);
    }
}
