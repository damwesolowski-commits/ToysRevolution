using UnityEngine;
using System.Collections;

public enum BallDirection
{
    Góra,
    Dół,
    Lewo,
    Prawo
}

public class RollingBall : MonoBehaviour, IUndoAware
{
    [Header("Prędkość kuli (5 = prędkość jednostki)")]
    [Range(1, 10)]
    public int speedLevel = 5;   // 1 = 1.5s/pole ... 10 = 0.1s/pole
    private float moveDelay;     // czas przejścia o jedno pole (sekundy)

    [Header("Kierunek początkowy")]
    public BallDirection startDirection = BallDirection.Prawo;

    private Vector2Int direction;
    [HideInInspector] public Vector2Int currentTile;

    private TileLogicManager tileLogic;
    private GridMover[] allPlayers;
    private ButtonBase lastButtonTouched = null;

    private void Start()
    {
        tileLogic = TileLogicManager.Instance;
        allPlayers = FindObjectsOfType<GridMover>();

        SetSpeedByLevel();
        ApplyRoll();

        // Kierunek startowy
        switch (startDirection)
        {
            case BallDirection.Góra: direction = Vector2Int.up; break;
            case BallDirection.Dół: direction = Vector2Int.down; break;
            case BallDirection.Lewo: direction = Vector2Int.left; break;
            case BallDirection.Prawo: direction = Vector2Int.right; break;
        }

        var tilemap = tileLogic.GameplayTilemap;
        currentTile = (Vector2Int)tilemap.WorldToCell(transform.position);
        transform.position = tilemap.GetCellCenterWorld((Vector3Int)currentTile);
        StartCoroutine(MoveRoutine());
    }

    private void SetSpeedByLevel()
    {
        switch (speedLevel)
        {
            case 1: moveDelay = 1.5f; break;
            case 2: moveDelay = 1.2f; break;
            case 3: moveDelay = 1.0f; break;
            case 4: moveDelay = 0.8f; break;
            case 5: moveDelay = 0.6f; break;
            case 6: moveDelay = 0.5f; break;
            case 7: moveDelay = 0.4f; break;
            case 8: moveDelay = 0.3f; break;
            case 9: moveDelay = 0.2f; break;
            case 10: moveDelay = 0.1f; break;
            default: moveDelay = 0.6f; break;
        }
    }

    private IEnumerator MoveRoutine()
    {
        while (true)
        {
            if (gameObject == null) yield break; // 🧩 zabezpieczenie po zniszczeniu kuli

            // ⏪ krok przerwany przez „Cofnij” toczy się dalej od zapisanego miejsca
            float moveRadius;
            if (stepActive) goto MoveStep;

            Vector3Int currentCell = tileLogic.GameplayTilemap.WorldToCell(transform.position);
            currentTile = (Vector2Int)currentCell;

            Vector2Int nextTile = currentTile + direction;
            // 🔥 Jeśli na docelowym kafelku stoi skrzynia — zniszcz kulę
            if (GridMover.IsCellOccupied(nextTile))
            {
                GridMover occupier = GetOccupier(nextTile);
                if (occupier != null && occupier.moverType == GridMover.GridMoverType.Chest)
                {
                    DestroyBall("Kula wjechała na skrzynię", BallEnd.Crushed,
                        ImpactPoint(tileLogic.GameplayTilemap.GetCellCenterWorld((Vector3Int)nextTile)));
                    yield break;
                }
            }

            // 🧱 Wysunięty śmiercionośny klocek na polu docelowym niszczy kulę
            if (ColorBlock.IsDeadlyBlockAt(nextTile))
            {
                // kula dotacza się do krawędzi klocka i się o niego rozbija
                DestroyBall("Kula wjechała na wysunięty śmiercionośny klocek", BallEnd.Crushed,
                    ImpactPoint(tileLogic.GameplayTilemap.GetCellCenterWorld((Vector3Int)nextTile)));
                yield break;
            }

            // 🧩 Zabezpieczenie przed próbą wejścia w ten sam kafel
            if (nextTile == currentTile)
            {
                Debug.Log("⚠️ Kula próbowała ruszyć na ten sam kafel – pominięto cykl.");
                yield return null;
                continue;
            }

            Vector3 nextWorld = tileLogic.GameplayTilemap.GetCellCenterWorld((Vector3Int)nextTile);
            var cell = tileLogic.GetCellDataAt(nextWorld);

            if (cell == null)
            {
                DestroyBall("Poza mapą");
                yield break;
            }

            float radius = GetComponent<CircleCollider2D>()?.radius ?? 0.25f;
            Collider2D[] hits = Physics2D.OverlapCircleAll(transform.position, radius);

            // 🔸 Filtr — usuń z listy wszystkie przyciski, żeby kula nie „uderzała” w nie kolizyjnie
            hits = System.Array.FindAll(hits, h => h.GetComponent<ButtonBase>() == null);

            foreach (var hit in hits)
            {
                // 💥 Kula vs kula
                RollingBall otherBall = hit.GetComponent<RollingBall>();
                if (otherBall != null && hit.gameObject != gameObject)
                {
                    GameHistory.Retire(hit.gameObject);
                    DestroyBall("Zderzenie z inną kulą");
                    yield break;
                }

                // 💀 Kula vs jednostka – tylko gdy jednostka naprawdę stoi na polu kuli albo na nie wchodzi
                //    (sam dotyk kształtów nie wystarcza: postać idąca po skosie obok kuli zahaczała o nią rogiem)
                Health hp = hit.GetComponent<Health>();
                if (hp != null && IsUnitOnTile(hp, currentTile)) UnitDeathHandler.Kill(hp, DeathCause.Crushed);
            }

            // 🔹 Wciskanie przycisków – reaguj tylko na zmianę
            ButtonBase closestButton = null;
            float minDistance = float.MaxValue;

            foreach (var button in FindObjectsOfType<ButtonBase>())
            {
                float distance = Vector2.Distance(transform.position, button.transform.position);
                if (distance < minDistance && distance <= radius)
                {
                    minDistance = distance;
                    closestButton = button;
                }
            }

            if (closestButton != null && closestButton != lastButtonTouched)
            {
                if (lastButtonTouched != null)
                    lastButtonTouched.HandleUnitStepOff(gameObject);

                closestButton.HandleUnitStepOn(gameObject);
                lastButtonTouched = closestButton;
            }
            else if (closestButton == null && lastButtonTouched != null)
            {
                lastButtonTouched.HandleUnitStepOff(gameObject);
                lastButtonTouched = null;
            }

            // 🔸 Reakcje na kafelek
            bool deadlyButNotProtected = (cell.isDeadly || tileLogic.IsChasmAt(nextWorld)) &&
                !tileLogic.IsTileNeutralized(nextWorld) && !tileLogic.IsBridgeAt(nextWorld);

            // 🕳️💧 Dziura, przepaść, woda i inne pola zabijające: kula wtacza się na pole i wpada
            if (!cell.isObstacleHard && !cell.isObstacleSoft && !cell.isSpike && deadlyButNotProtected)
            {
                var cause = tileLogic.GetDeadlyDeathCause(nextWorld);
                DestroyBall("Kula wpadła na pole zabijające", cause == DeathCause.Drown ? BallEnd.Drown : BallEnd.FallInHole, nextWorld);
                yield break;
            }

            // 🩸 Kolce kuli nie niszczą – przejeżdża po nich jak po zwykłym polu (Damian, 22.12.2026)
            if (cell.isObstacleHard || cell.isObstacleSoft)
            {
                DestroyBall("Zderzenie z przeszkodą (Hard/Soft)", BallEnd.Crushed, ImpactPoint(nextWorld));
                yield break;
            }

            if (cell.isBridge)
            {
                BridgeFalling bridge = FindBridgeAt(nextWorld);
                if (bridge != null)
                    bridge.TriggerCollapse(); // kula może przejechać przed zawaleniem
            }

            if (cell.isArrow && cell.arrowDirection != Vector2Int.zero)
                direction = cell.arrowDirection;

            // 🔸 Ruch (lerp) + obrót. Krok trzymamy w polach, żeby „Cofnij” mogło go wznowić.
            stepFrom = transform.position;
            stepTo = nextWorld;
            stepTile = nextTile;
            stepElapsed = 0f;
            stepActive = true;

        MoveStep:
            moveRadius = GetComponent<CircleCollider2D>()?.radius ?? 0.25f;

            while (stepElapsed < moveDelay)
            {
                float previousElapsed = stepElapsed;
                stepElapsed += Time.deltaTime;
                float t = Mathf.Clamp01(stepElapsed / moveDelay);
                Vector3 position = Vector3.Lerp(stepFrom, stepTo, t);
                float distance = Vector2.Distance(transform.position, position);
                transform.position = position;
                UpdateRoll(stepTo - stepFrom, distance, Mathf.Min(stepElapsed, moveDelay) - previousElapsed);
                tileLogic.AdvanceBallTrail(this, stepFrom, stepTo, previousElapsed / moveDelay, t);

                Collider2D[] midHits = Physics2D.OverlapCircleAll(transform.position, moveRadius);
                if (stepElapsed < Time.deltaTime * 2f) { yield return null; continue; }

                foreach (var hit in midHits)
                {
                    RollingBall otherBall = hit.GetComponent<RollingBall>();
                    if (otherBall != null && hit.gameObject != gameObject)
                    {
                        GameHistory.Retire(hit.gameObject);
                        DestroyBall("💥 Zderzenie z inną kulą w ruchu");
                        yield break;
                    }
                }

                yield return null;
            }

            // 🔹 Dodatkowa detekcja logiczna (dla graczy bez fizyki)
            stepActive = false;
            Vector2Int ballTile = stepTile;
            foreach (var player in allPlayers)
            {
                if (player == null) continue;
                Vector2Int playerTile = player.GetCurrentTile();
                if (playerTile == ballTile)
                {
                    var hp = player.GetComponent<Health>();
                    if (hp != null)
                    {
                        UnitDeathHandler.Kill(hp, DeathCause.Crushed);
                       // Debug.Log("💥 Kula zabiła gracza logicznie (Tile match).");
                    }
                }
            }

            transform.position = stepTo;

            // 🔸 Kolizja po ruchu
            Collider2D postHit = Physics2D.OverlapPoint(transform.position);
            if (postHit != null)
            {
                Health hp2 = postHit.GetComponent<Health>();
                if (hp2 != null && IsUnitOnTile(hp2, ballTile))
                {
                    UnitDeathHandler.Kill(hp2, DeathCause.Crushed);
                   // Debug.Log("⚠️ Kula zabiła jednostkę po wejściu na to samo pole (strzałka).");
                }
            }

            // 🔹 Bezpiecznik – kula nie powinna zostać zniszczona i „zawisnąć”
            if (gameObject == null) yield break;
        }
    }

    // Visual heading follows the current segment. The gameplay direction can already
    // contain the next arrow's direction while the ball is still approaching its center.
    private const float RollTurnDuration = 0.1f;
    private static readonly int StoneRotation = Shader.PropertyToID("_StoneRotation");

    private Quaternion inverseOrientation = Quaternion.identity;
    private float visualHeading;
    private float turnStartHeading;
    private float targetHeading;
    private float turnElapsed;
    private bool hasVisualHeading;

    [UndoIgnore] private SpriteRenderer ballRenderer;
    [UndoIgnore] private MaterialPropertyBlock ballProperties;

    private void UpdateRoll(Vector2 segment, float distance, float elapsed)
    {
        if (distance <= 0f) return;

        float heading = Mathf.Atan2(segment.y, segment.x) * Mathf.Rad2Deg;
        if (!hasVisualHeading)
        {
            visualHeading = turnStartHeading = targetHeading = heading;
            turnElapsed = RollTurnDuration;
            hasVisualHeading = true;
        }
        else if (heading != targetHeading)
        {
            turnStartHeading = visualHeading;
            targetHeading = heading;
            turnElapsed = 0f;
        }

        float middle = Mathf.Clamp01((turnElapsed + elapsed * 0.5f) / RollTurnDuration);
        float radians = Mathf.LerpAngle(turnStartHeading, targetHeading, Mathf.SmoothStep(0f, 1f, middle)) * Mathf.Deg2Rad;
        Vector3 axis = new Vector3(Mathf.Sin(radians), -Mathf.Cos(radians), 0f);
        float radius = ballRenderer != null ? ballRenderer.bounds.size.x * (338f / 1024f) : 338f / 1024f;
        float degrees = distance / Mathf.Max(0.001f, radius) * Mathf.Rad2Deg;
        inverseOrientation = Quaternion.Normalize(inverseOrientation * Quaternion.AngleAxis(degrees, axis));

        turnElapsed = Mathf.Min(RollTurnDuration, turnElapsed + elapsed);
        visualHeading = Mathf.LerpAngle(turnStartHeading, targetHeading,
            Mathf.SmoothStep(0f, 1f, turnElapsed / RollTurnDuration));
        ApplyRoll();
    }

    private void ApplyRoll()
    {
        if (ballRenderer == null) ballRenderer = GetComponentInChildren<SpriteRenderer>();
        if (ballRenderer == null) return;

        ballProperties ??= new MaterialPropertyBlock();
        ballRenderer.GetPropertyBlock(ballProperties);
        ballProperties.SetVector(StoneRotation,
            new Vector4(inverseOrientation.x, inverseOrientation.y, inverseOrientation.z, inverseOrientation.w));
        ballRenderer.SetPropertyBlock(ballProperties);
    }

    /// <summary>Czy jednostka stoi na tym polu albo właśnie na nie wchodzi (według pól siatki, nie kształtów).</summary>
    private static bool IsUnitOnTile(Health unit, Vector2Int tile)
    {
        var gm = unit.GetComponent<GridMover>();
        if (gm != null) return gm.GetCurrentTile() == tile || gm.GetEnteringOrCurrentTile() == tile;
        Vector3 p = unit.transform.position;
        return new Vector2Int(Mathf.FloorToInt(p.x), Mathf.FloorToInt(p.y)) == tile;
    }

    private BridgeFalling FindBridgeAt(Vector3 worldPos)
    {
        foreach (var bridge in FindObjectsOfType<BridgeFalling>())
        {
            Vector3Int bridgeCell = tileLogic.groundTilemap.WorldToCell(bridge.transform.position);
            Vector3Int targetCell = tileLogic.groundTilemap.WorldToCell(worldPos);
            if (bridgeCell == targetCell)
                return bridge;
        }
        return null;
    }

    /// <summary>
    /// Pola, przez które kula przetoczy się w ciągu najbliższych `seconds` sekund (prosto, ze skrętami na strzałkach,
    /// do pierwszej przeszkody). Używa tego generał (EnemyAI), żeby schodzić kuli z drogi.
    /// </summary>
    public void PredictTiles(float seconds, System.Collections.Generic.List<Vector2Int> into)
    {
        if (!isActiveAndEnabled || tileLogic == null || tileLogic.gridData == null) return;
        Vector2Int t = (Vector2Int)tileLogic.GameplayTilemap.WorldToCell(transform.position);
        into.Add(t);
        float time = 0f;
        if (stepActive)
        {
            into.Add(stepTile);
            t = stepTile;
            time = Mathf.Max(0f, moveDelay - stepElapsed);
        }
        Vector2Int dir = direction;
        float per = Mathf.Max(0.05f, moveDelay);
        for (int i = 0; i < 40 && time < seconds; i++)
        {
            Vector2Int next = t + dir;
            if (tileLogic.gridData.GetCell(next) == null) break;
            var cell = tileLogic.GetCellDataAt(tileLogic.GameplayTilemap.GetCellCenterWorld((Vector3Int)next));
            if (cell == null || cell.isObstacleHard || cell.isObstacleSoft) break;
            into.Add(next);
            t = next;
            time += per;
            if (cell.isArrow && cell.arrowDirection != Vector2Int.zero) dir = cell.arrowDirection;
        }
    }

    /// <summary>Czy kula stoi na tym polu albo właśnie na nie wjeżdża.</summary>
    public bool OccupiesTile(Vector2Int tile)
    {
        if (!isActiveAndEnabled || tileLogic == null) return false;
        if ((Vector2Int)tileLogic.GameplayTilemap.WorldToCell(transform.position) == tile) return true;
        return stepActive && stepTile == tile;
    }

    /// <summary>Wysunął się pod kulą śmiercionośny klocek.</summary>
    public void DestroyByBlock() { DestroyBall("Wysunął się śmiercionośny klocek", BallEnd.Crushed, transform.position); }

    private Vector3 ImpactPoint(Vector3 obstacle)
    {
        return Vector3.Lerp(transform.position, obstacle, 0.22f);
    }

    private void DestroyBall(string reason, BallEnd end = BallEnd.None, Vector3 at = default)
    {
        // animacja końca kuli (kopia wizualna); sama kula znika z gry od razu
        if (end != BallEnd.None)
        {
            bool winterWater = end == BallEnd.Drown && tileLogic != null && tileLogic.IsWinterWaterAt(at);
            BallFx.Play(this, end, at, direction, winterWater);
        }

       // Debug.Log($"💥 Kula zniszczona: {reason}");
        // kula znika z gry, ale nie jest niszczona – „Cofnij” może ją przywrócić
        GameHistory.Retire(gameObject);
    }

    // --- Cofnij / Ponów ---
    private bool stepActive;          // kula jest w połowie kroku
    private Vector3 stepFrom, stepTo;
    private Vector2Int stepTile;
    private float stepElapsed;

    private void OnDisable()
    {
        if (tileLogic != null) tileLogic.ClearBallTrailProgress(this);
    }

    public void OnUndoBeforeRestore()
    {
        if (tileLogic != null) tileLogic.ClearBallTrailProgress(this);
    }

    public void OnUndoRestored()
    {
        // pozycja, kierunek i krok w toku są już odtworzone – kula toczy się dalej
        if (!isActiveAndEnabled || tileLogic == null) return;
        if (stepActive)
        {
            float progress = Mathf.Clamp01(stepElapsed / moveDelay);
            tileLogic.AdvanceBallTrail(this, stepFrom, stepTo, progress, progress);
        }
        ApplyRoll();
        StartCoroutine(MoveRoutine());
    }
    private GridMover GetOccupier(Vector2Int tile)
    {
        // dostęp do prywatnego słownika OccupiedBy w GridMover
        var field = typeof(GridMover).GetField("OccupiedBy",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);

        var dict = field.GetValue(null) as System.Collections.IDictionary;

        if (dict.Contains(tile))
            return dict[tile] as GridMover;

        return null;
    }
}
