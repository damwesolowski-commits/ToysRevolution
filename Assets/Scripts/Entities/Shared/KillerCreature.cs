using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

public enum CreatureKind { Spider, Roach, Ghost }
public enum CreatureRouteMode { Loop, PingPong }

/// <summary>
/// ISTOTA ZABIJAJĄCA (wg GDD): pająk, karaluch, duch.
///  - chodzi tylko po wyznaczonej trasie, ze stałą prędkością,
///  - zabija każdą jednostkę (żołnierza i wroga), której dotknie – gdy jednostka wejdzie na nią
///    i gdy ona wejdzie na jednostkę,
///  - nie da się jej zabić, nie naciska przycisków, strzałki na nią nie działają,
///  - pająk i karaluch: przeszkoda na trasie (mur, skała, skrzynia, wysunięty klocek, woda, przepaść)
///    zatrzymuje je, a gdy zniknie – idą dalej; kula, która się na nie wtoczy, zabija je,
///  - pająk zostawia za sobą blednące ślady,
///  - duch przenika przez wszystko (także przez kule).
///
/// TRASA: obiekty podrzędne obiektu „Route” (Point 1, Point 2, ...) to kolejne punkty trasy.
/// Istota startuje z Point 1 (w edytorze jej obrazek stoi na Point 1). Tryb Loop: z ostatniego punktu wraca
/// do pierwszego; PingPong: tam i z powrotem. Bez punktów istota stoi w miejscu.
/// Trasa jest rysowana w oknie Scene (Gizmos). Punkty najlepiej ustawiać w linii prostej lub po skosie.
/// Cały stan ruchu jest w polach (bez korutyn), więc „Cofnij” i zapis gry działają same.
/// </summary>
public class KillerCreature : MonoBehaviour, IUndoAware
{
    [Header("Rodzaj")]
    public CreatureKind kind = CreatureKind.Spider;

    [Header("Ruch")]
    [Tooltip("1 = 1,5 s/pole ... 5 = 0,6 s/pole (jak żołnierz) ... 10 = 0,1 s/pole (jak kula)")]
    [Range(1, 10)] public int speedLevel = 4;
    public CreatureRouteMode routeMode = CreatureRouteMode.PingPong;
    [Tooltip("Obiekt, którego dzieci są punktami trasy. Puste = obiekt podrzędny „Route”.")]
    public Transform routeRoot;

    [Header("Wygląd")]
    [Tooltip("Obraca obrazek w kierunku ruchu (obrazek ma głowę u góry). Wyłączone = tylko odbicie lewo/prawo.")]
    public bool rotateToDirection = true;

    [FormerlySerializedAs("spiderWalkFrames")]
    [FormerlySerializedAs("walkFrames")]
    [SerializeField, UndoIgnore] private Sprite[] motionFrames;

    [Header("Ślady (pająk)")]
    public bool leavesTrail = true;
    [Tooltip("Po ilu sekundach ślad znika")]
    [Min(0.2f)] public float trailLifetime = 5f;
    [Tooltip("OPCJONALNIE: docelowy obrazek śladu (głowa u góry). Puste = prototyp z kropek.")]
    public Sprite trailSprite;
    public Color trailColor = new Color(0.1f, 0.08f, 0.06f, 0.6f);

    // --- stan (zapisywany przez Cofnij / zapis gry) ---
    private List<Vector2Int> route = new List<Vector2Int>();
    private bool routeBuilt;
    private int targetIndex = 1;      // punkt trasy, do którego teraz idzie
    private int routeDir = 1;         // +1 naprzód, -1 z powrotem (PingPong)
    private Vector2Int tile;          // pole, na którym stoi (albo z którego wychodzi)
    private bool stepActive;
    private Vector3 stepFrom, stepTo;
    private Vector2Int stepTile;
    private float stepElapsed;
    private float walkPhase;
    private float hoverPhase;

    private const float StrideLength = 0.8f;
    private const float HoverCycleSeconds = 1f;
    private bool HasMotionAnimation => motionFrames != null && motionFrames.Length > 0;
    private bool RotatesVisual => rotateToDirection && (!IsGhost || HasMotionAnimation);

    [UndoIgnore] private SpriteRenderer sr;
    [UndoIgnore] private Vector2Int visualFacing;
    [UndoIgnore] private float turnFromAngle;
    [UndoIgnore] private float turnToAngle;
    [UndoIgnore] private float visualTurnStart;
    [UndoIgnore] private float visualTurnDuration;
    [UndoIgnore] private SpriteRenderer turnOverlay;
    [UndoIgnore] private GridMover[] units = new GridMover[0];
    [UndoIgnore] private RollingBall[] balls = new RollingBall[0];
    [UndoIgnore] private float nextScan;
    [UndoIgnore] private float nextBlockCheck;
    [UndoIgnore] private bool firstTrailDone;
    [UndoIgnore] private float lastTrailTime = -100f;
    [UndoIgnore] private Vector2Int lastTrailDir = Vector2Int.up;

    public bool IsGhost => kind == CreatureKind.Ghost;

    private float SecondsPerTile
    {
        get
        {
            switch (speedLevel)
            {
                case 1: return 1.5f;
                case 2: return 1.2f;
                case 3: return 1.0f;
                case 4: return 0.8f;
                case 5: return 0.6f;
                case 6: return 0.5f;
                case 7: return 0.4f;
                case 8: return 0.3f;
                case 9: return 0.2f;
                case 10: return 0.1f;
                default: return 0.6f;
            }
        }
    }

    private void Awake()
    {
        sr = GetComponentInChildren<SpriteRenderer>();
    }

    private void Start()
    {
        BuildRoute();
    }

    private Transform FindRouteRoot()
    {
        return routeRoot != null ? routeRoot : transform.Find("Route");
    }

    /// <summary>Zamienia punkty trasy na pola. Robione raz – punkty są dziećmi istoty i ruszają się razem z nią.</summary>
    private void BuildRoute()
    {
        if (routeBuilt) return;
        var tl = TileLogicManager.Instance;
        if (tl == null || tl.groundTilemap == null) return;

        route.Clear();

        var root = FindRouteRoot();
        if (root != null)
        {
            // znaczniki punktów są tylko do edycji (także w buildzie, gdzie EditorOnlyMarker nie działa)
            foreach (var r in root.GetComponentsInChildren<Renderer>(true)) r.enabled = false;

            for (int i = 0; i < root.childCount; i++)
            {
                var p = (Vector2Int)tl.groundTilemap.WorldToCell(root.GetChild(i).position);
                if (route.Count == 0 || p != route[route.Count - 1]) route.Add(p);
            }
        }
        // bez punktów: istota stoi tam, gdzie ją postawiono
        if (route.Count == 0) route.Add((Vector2Int)tl.groundTilemap.WorldToCell(transform.position));
        tile = route[0];
        // pętla nie potrzebuje powtórzonego pola startowego na końcu
        if (routeMode == CreatureRouteMode.Loop && route.Count > 1 && route[route.Count - 1] == route[0])
            route.RemoveAt(route.Count - 1);

        targetIndex = route.Count > 1 ? 1 : 0;
        routeDir = 1;
        transform.position = Center(tl, tile);
        if (sr != null && sr.transform != transform) sr.transform.localPosition = Vector3.zero;   // obrazek na istocie
        routeBuilt = true;

        if (route.Count < 2)
            Debug.LogWarning("[KillerCreature] " + name + ": trasa ma mniej niż 2 pola – istota będzie stać w miejscu. " +
                             "Dodaj punkty (Point 1, Point 2...) jako obiekty podrzędne „Route”.", this);
    }

    private static Vector3 Center(TileLogicManager tl, Vector2Int t)
    {
        return tl.groundTilemap.GetCellCenterWorld(new Vector3Int(t.x, t.y, 0));
    }

    private void Update()
    {
        var tl = TileLogicManager.Instance;
        if (tl == null || tl.groundTilemap == null) return;
        if (!routeBuilt) { BuildRoute(); if (!routeBuilt) return; }
        if (GameHistory.IsRestoring) return;

        if (Time.time >= nextScan || Time.time < nextScan - 1f)
        {
            nextScan = Time.time + 0.5f;
            units = FindObjectsByType<GridMover>(FindObjectsSortMode.None);
            balls = FindObjectsByType<RollingBall>(FindObjectsSortMode.None);
        }

        if (Time.deltaTime > 0f)
        {
            Move(tl);
            if (IsGhost && HasMotionAnimation) AdvanceHoverAnimation(Time.deltaTime);
        }
        UpdateVisualTurn();

        // pająk stoi (np. przed przeszkodą): ślad na jego polu jest odnawiany, żeby nie zbladł
        if (kind == CreatureKind.Spider && leavesTrail && firstTrailDone && !stepActive &&
            Time.time - lastTrailTime > trailLifetime * 0.7f)
            LeaveTrail(Center(tl, tile), lastTrailDir);

        Vector2Int here = (Vector2Int)tl.groundTilemap.WorldToCell(transform.position);
        if (!IsGhost && HitByBall(here)) { Die(); return; }
        KillUnits(here);
    }

    // ---------------- ruch ----------------

    private void Move(TileLogicManager tl)
    {
        if (!stepActive)
        {
            if (route.Count < 2) return;
            if (tile == route[targetIndex]) AdvanceTarget();

            Vector2Int goal = route[targetIndex];
            var next = new Vector2Int(tile.x + System.Math.Sign(goal.x - tile.x), tile.y + System.Math.Sign(goal.y - tile.y));
            if (next == tile) return;

            Face(next - tile);

            if (!IsGhost)
            {
                // przeszkoda na trasie: stoi i czeka, aż zniknie (sprawdza kilka razy na sekundę)
                if (Time.time < nextBlockCheck && Time.time > nextBlockCheck - 1f) return;
                if (IsBlocked(tl, next))
                {
                    nextBlockCheck = Time.time + 0.15f;
                    return;
                }
            }

            // pierwszy krok: ślad także na polu startowym
            if (kind == CreatureKind.Spider && leavesTrail && !firstTrailDone)
            {
                firstTrailDone = true;
                LeaveTrail(Center(tl, tile), next - tile);
            }

            stepFrom = Center(tl, tile);
            stepTo = Center(tl, next);
            stepTile = next;
            stepElapsed = 0f;
            stepActive = true;
        }

        stepElapsed += Time.deltaTime;
        float k = Mathf.Clamp01(stepElapsed / SecondsPerTile);
        Vector3 nextPosition = Vector3.Lerp(stepFrom, stepTo, k);
        if (!IsGhost && HasMotionAnimation)
            AdvanceWalkAnimation(Vector2.Distance(transform.position, nextPosition));
        transform.position = nextPosition;

        if (k >= 1f)
        {
            stepActive = false;
            // ślad zostaje na polu, na które pająk właśnie wszedł (widać go pod pająkiem)
            if (kind == CreatureKind.Spider && leavesTrail) LeaveTrail(stepTo, stepTile - tile);
            tile = stepTile;
            transform.position = stepTo;
        }
    }

    /// <summary>
    /// Pola, przez które istota przejdzie w ciągu najbliższych `seconds` sekund (według swojej trasy).
    /// Używa tego generał (EnemyAI), żeby schodzić jej z drogi.
    /// </summary>
    public void PredictTiles(float seconds, List<Vector2Int> into)
    {
        if (!isActiveAndEnabled) return;
        into.Add(tile);
        if (route.Count < 2) return;

        Vector2Int t = tile;
        float time = 0f;
        float per = Mathf.Max(0.05f, SecondsPerTile);
        if (stepActive)
        {
            into.Add(stepTile);
            t = stepTile;
            time = Mathf.Max(0f, per - stepElapsed);
        }

        int idx = targetIndex, dir = routeDir;
        for (int i = 0; i < 40 && time < seconds; i++)
        {
            if (t == route[idx])
            {
                if (routeMode == CreatureRouteMode.Loop) idx = (idx + 1) % route.Count;
                else
                {
                    if (idx + dir < 0 || idx + dir >= route.Count) dir = -dir;
                    idx = Mathf.Clamp(idx + dir, 0, route.Count - 1);
                }
            }
            Vector2Int goal = route[idx];
            var next = new Vector2Int(t.x + System.Math.Sign(goal.x - t.x), t.y + System.Math.Sign(goal.y - t.y));
            if (next == t) break;
            into.Add(next);
            t = next;
            time += per;
        }
    }

    private void AdvanceTarget()
    {
        if (routeMode == CreatureRouteMode.Loop)
        {
            targetIndex = (targetIndex + 1) % route.Count;
            return;
        }
        if (targetIndex + routeDir < 0 || targetIndex + routeDir >= route.Count) routeDir = -routeDir;
        targetIndex = Mathf.Clamp(targetIndex + routeDir, 0, route.Count - 1);
    }

    /// <summary>Czy pająk / karaluch nie może wejść na to pole.</summary>
    private bool IsBlocked(TileLogicManager tl, Vector2Int t)
    {
        Vector3 world = Center(tl, t);
        var cell = tl.GetCellDataAt(world);
        if (cell == null) return true;                                   // poza mapą
        if (cell.isObstacleHard || cell.isObstacleSoft) return true;     // mur, skała, wysunięty klocek
        if (cell.isDeadly && !cell.isSpike && !tl.IsTileNeutralized(world)) return true;   // woda, przepaść, lawa...
        if (ColorBlock.IsDeadlyBlockAt(t)) return true;

        var occ = GridMover.GetOccupantOrReserver(t);
        if (occ != null && occ.moverType == GridMover.GridMoverType.Chest) return true;    // skrzynia
        return false;
    }

    private void AdvanceWalkAnimation(float distance)
    {
        walkPhase = Mathf.Repeat(walkPhase + distance / StrideLength, 1f);
        ApplyMotionFrame(walkPhase);
    }

    private void AdvanceHoverAnimation(float elapsed)
    {
        hoverPhase = Mathf.Repeat(hoverPhase + elapsed / HoverCycleSeconds, 1f);
        ApplyMotionFrame(hoverPhase);
    }

    private float attackVisualRemaining;
    private void LateUpdate()
    {
        if (attackVisualRemaining <= 0f || sr == null) return;
        if (!GameHistory.IsPaused) attackVisualRemaining -= Time.deltaTime;
        var frames = ActionMotion55.Frames(kind + "_Attack", Vector2Int.up);
        if (frames.Length != 0)
            sr.sprite = frames[Mathf.Clamp((int)((1f - attackVisualRemaining / .65f) * frames.Length), 0, frames.Length - 1)];
    }
    private void ApplyMotionFrame(float phase)
    {
        int frame = Mathf.Min((int)(phase * motionFrames.Length), motionFrames.Length - 1);
        Sprite sprite = motionFrames[frame];
        if (sr != null && sprite != null && sr.sprite != sprite) sr.sprite = sprite;
    }

    private void Face(Vector2Int d)
    {
        if (sr == null || d == Vector2Int.zero || d == visualFacing) return;

        Vector2Int previous = visualFacing;
        visualFacing = d;
        float targetAngle = Vector2.SignedAngle(Vector2.up, d);
        int steps = previous == Vector2Int.zero ? 0 : Mathf.RoundToInt(Vector2.Angle(previous, d) / 45f);
        visualTurnDuration = steps == 0 ? 0f : GridMoverAnimatorDriver.WalkTurnDuration(steps);
        visualTurnStart = Time.time;
        if (turnOverlay != null) turnOverlay.enabled = false;

        if (RotatesVisual)
        {
            turnFromAngle = sr.transform.localEulerAngles.z;
            turnToAngle = targetAngle;
            if (HasMotionAnimation && steps > 0)
            {
                float angle = Mathf.Abs(Mathf.DeltaAngle(turnFromAngle, turnToAngle));
                visualTurnDuration = Mathf.Lerp(0.125f, 0.25f, Mathf.InverseLerp(45f, 180f, angle));
            }
            if (steps == 0) sr.transform.localRotation = Quaternion.Euler(0f, 0f, targetAngle);
        }
        else if (d.x != 0 && sr.flipX != (d.x < 0))
        {
            if (steps != 0)
            {
                if (turnOverlay == null)
                    turnOverlay = ProtoFx.Make("CreatureTurnBlend", sr.sprite, Vector3.zero, Vector3.one,
                        sr.color, sr.sortingOrder + 1, sr.sortingLayerName, sr.transform);
                turnOverlay.gameObject.layer = sr.gameObject.layer;
                turnOverlay.sharedMaterial = sr.sharedMaterial;
                turnOverlay.sprite = sr.sprite;
                turnOverlay.flipX = sr.flipX;
                turnOverlay.flipY = sr.flipY;
                turnOverlay.enabled = sr.enabled && !sr.forceRenderingOff;
            }
            sr.flipX = d.x < 0;
        }
    }

    private void UpdateVisualTurn()
    {
        if (visualTurnDuration <= 0f) return;
        float progress = Mathf.Clamp01((Time.time - visualTurnStart) / visualTurnDuration);
        if (RotatesVisual)
        {
            float blend = HasMotionAnimation ? Mathf.SmoothStep(0f, 1f, progress) : progress;
            sr.transform.localRotation = Quaternion.Euler(0f, 0f, Mathf.LerpAngle(turnFromAngle, turnToAngle, blend));
        }
        else if (turnOverlay != null && turnOverlay.enabled)
        {
            Color tint = sr.color;
            tint.a *= 1f - Mathf.SmoothStep(0f, 1f, progress);
            turnOverlay.color = tint;
            turnOverlay.enabled = progress < 1f && sr.enabled && !sr.forceRenderingOff;
        }
        if (progress >= 1f) visualTurnDuration = 0f;
    }

    private void OnDisable() => OnUndoBeforeRestore();

    public void OnUndoBeforeRestore()
    {
        attackVisualRemaining = 0f;
        visualFacing = Vector2Int.zero;
        visualTurnDuration = 0f;
        if (turnOverlay != null) turnOverlay.enabled = false;
    }

    public void OnUndoRestored()
    {
        if (HasMotionAnimation) ApplyMotionFrame(IsGhost ? hoverPhase : walkPhase);
    }

    // ---------------- zabijanie ----------------

    private void KillUnits(Vector2Int here)
    {
        Vector3 pos = transform.position;
        for (int i = 0; i < units.Length; i++)
        {
            var u = units[i];
            if (u == null || !u.isActiveAndEnabled) continue;
            if (u.moverType == GridMover.GridMoverType.Chest) continue;

            bool touch = u.GetCurrentTile() == here ||
                         ((Vector2)(u.transform.position - pos)).sqrMagnitude < 0.45f * 0.45f;
            if (!touch) continue;

            var hp = u.GetComponent<Health>();
            if (hp != null && hp.CurrentHP > 0)
            {
                attackVisualRemaining = .65f;
                UnitDeathHandler.Kill(hp, DeathCause.Other);
            }
        }
    }

    private bool HitByBall(Vector2Int here)
    {
        for (int i = 0; i < balls.Length; i++)
        {
            var b = balls[i];
            if (b == null || !b.isActiveAndEnabled) continue;
            if (b.OccupiesTile(here)) return true;
            if (((Vector2)(b.transform.position - transform.position)).sqrMagnitude < 0.4f * 0.4f) return true;
        }
        return false;
    }

    /// <summary>Kula wtoczyła się na pająka / karalucha.</summary>
    private void Die()
    {
        ProtoFx.Burst(transform.position, new Color(0.1f, 0.1f, 0.1f), new Color(0.35f, 0.3f, 0.25f), 10, 1.6f, 0.12f, 0.45f);
        GameHistory.Retire(gameObject);   // znika z gry, ale „Cofnij” może ją przywrócić
    }

    // ---------------- ślady pająka ----------------

    private void LeaveTrail(Vector3 at, Vector2Int dir)
    {
        if (dir == Vector2Int.zero) dir = lastTrailDir;
        lastTrailDir = dir;
        lastTrailTime = Time.time;
        string layer = sr != null ? sr.sortingLayerName : "Units";
        int order = sr != null ? sr.sortingOrder - 1 : 0;
        float angle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg - 90f;

        GameObject root;
        var parts = new List<SpriteRenderer>();
        if (trailSprite != null)
        {
            float size = Mathf.Max(trailSprite.bounds.size.x, trailSprite.bounds.size.y);
            var t = ProtoFx.Make("SpiderTrail", trailSprite, at, Vector3.one * (size > 0.001f ? 0.7f / size : 1f), trailColor, order, layer);
            root = t.gameObject;
            parts.Add(t);
        }
        else
        {
            // prototyp: dwa rzędy małych odcisków po bokach toru
            root = ProtoFx.Make("SpiderTrail", null, at, Vector3.one, Color.white, order, layer).gameObject;
            for (int i = 0; i < 3; i++)
            {
                float y = -0.3f + i * 0.3f;
                parts.Add(ProtoFx.Make("Dot", ProtoFx.Dot, new Vector3(-0.2f, y + 0.07f, 0f), Vector3.one * 0.07f, trailColor, order, layer, root.transform));
                parts.Add(ProtoFx.Make("Dot", ProtoFx.Dot, new Vector3(0.2f, y - 0.07f, 0f), Vector3.one * 0.07f, trailColor, order, layer, root.transform));
            }
        }
        root.transform.rotation = Quaternion.Euler(0f, 0f, angle);
        ProtoFx.Host.StartCoroutine(FadeTrail(root, parts.ToArray(), trailColor.a, trailLifetime));
    }

    private static IEnumerator FadeTrail(GameObject root, SpriteRenderer[] parts, float alpha, float life)
    {
        float t = 0f;
        while (t < life && root != null)
        {
            t += Time.deltaTime;
            float a = alpha * (1f - Mathf.Clamp01(t / life));
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i] == null) continue;
                var c = parts[i].color; c.a = a; parts[i].color = c;
            }
            yield return null;
        }
        if (root != null) Destroy(root);
    }

    // ---------------- podgląd trasy w oknie Scene ----------------

    private void OnDrawGizmos()
    {
        var pts = new List<Vector3>();
        if (Application.isPlaying && routeBuilt)
        {
            foreach (var t in route) pts.Add(new Vector3(t.x + 0.5f, t.y + 0.5f, 0f));
        }
        else
        {
            var root = FindRouteRoot();
            if (root != null)
                for (int i = 0; i < root.childCount; i++) pts.Add(Snap(root.GetChild(i).position));
        }
        if (pts.Count < 2) return;

        Gizmos.color = kind == CreatureKind.Ghost ? new Color(0.6f, 0.8f, 1f) : kind == CreatureKind.Spider ? new Color(1f, 0.3f, 0.3f) : new Color(1f, 0.6f, 0.2f);
        for (int i = 0; i < pts.Count - 1; i++) Gizmos.DrawLine(pts[i], pts[i + 1]);
        if (routeMode == CreatureRouteMode.Loop) Gizmos.DrawLine(pts[pts.Count - 1], pts[0]);
        for (int i = 0; i < pts.Count; i++) Gizmos.DrawWireSphere(pts[i], i == 0 ? 0.22f : 0.14f);
        if (pts.Count < 1) return;

#if UNITY_EDITOR
        // numery punktów w kolejności trasy: 1 = start
        var style = new GUIStyle(UnityEditor.EditorStyles.boldLabel) { alignment = TextAnchor.MiddleCenter, fontSize = 13 };
        style.normal.textColor = Gizmos.color;
        for (int i = 0; i < pts.Count; i++)
            UnityEditor.Handles.Label(pts[i] + new Vector3(0f, 0.45f, 0f), (i + 1).ToString(), style);
#endif
    }

    private static Vector3 Snap(Vector3 p)
    {
        return new Vector3(Mathf.Floor(p.x) + 0.5f, Mathf.Floor(p.y) + 0.5f, 0f);
    }
}
