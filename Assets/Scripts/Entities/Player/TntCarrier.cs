using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// Obsługa beczki TNT dla jednostki (gracz i wróg). Dodawany automatycznie przez UnitInventory;
/// nic nie robi, dopóki jednostka nie ma broni ze zdolnością TntAbility.
///
/// Atak: (1) podejście na najbliższe pole, z którego cel jest w linii prostej lub na skosie,
/// (2) podpalenie – 1 s w miejscu, (3) bieg na ślepo w stronę celu 2x szybciej, aż do pola, na które nie można wejść
/// (jednostka, przeszkoda, woda), (4) wybuch i śmierć. Po podpaleniu rozkazów nie da się zmienić.
/// Pola specjalne działają normalnie (dziura/przepaść zabija bez wybuchu, kolce ranią = wybuch, lód i strzałki zmieniają ruch).
/// </summary>
public class TntCarrier : MonoBehaviour, IUndoAware
{
    /// <summary>Jednostka, dla której gracz wybiera teraz pole ataku TNT (kursor z beczką).</summary>
    public static TntCarrier TargetingCarrier { get; private set; }

    private UnitInventory inventory;
    private GridMover gridMover;
    private Health health;
    private PlayerMeleeAttack melee;
    private GridMoverAnimatorDriver animatorDriver;

    private Coroutine routine;
    private bool committed;     // podpalona – nie da się przerwać
    private bool exploded;

    public bool HasTnt => TryGetAbility(out _);
    public bool IsBusy => routine != null || exploded;
    public bool IsCommitted => committed || exploded;
    public bool IsTargeting => TargetingCarrier == this;
    /// <summary>Jednostka właśnie wybucha (jej obrażenia to obrażenia od wybuchu).</summary>
    public bool IsExploding => exploded;

    private void Awake()
    {
        inventory = GetComponent<UnitInventory>();
        gridMover = GetComponent<GridMover>();
        health = GetComponent<Health>();
        melee = GetComponent<PlayerMeleeAttack>();
        animatorDriver = GetComponent<GridMoverAnimatorDriver>();

        if (health != null)
        {
            health.OnDamaged += HandleDamaged;
            health.OnDamagedBy += HandleDamagedBy;
            health.OnDied += HandleDied;
        }
    }

    private void OnDestroy()
    {
        if (health != null)
        {
            health.OnDamaged -= HandleDamaged;
            health.OnDamagedBy -= HandleDamagedBy;
            health.OnDied -= HandleDied;
        }
        if (TargetingCarrier == this) TargetingCarrier = null;
    }

    private void OnDisable()
    {
        if (TargetingCarrier == this) TargetingCarrier = null;
    }

    // ==================================================================
    //  Wybór celu (plecak → kursor z beczką)
    // ==================================================================

    public void BeginTargeting()
    {
        if (!HasTnt || IsBusy) return;
        TargetingCarrier = this;
    }

    public void CancelTargeting()
    {
        if (TargetingCarrier == this) TargetingCarrier = null;
    }

    public Sprite TargetingIcon => inventory != null && inventory.EquippedWeapon != null ? inventory.EquippedWeapon.icon : null;

    // ==================================================================
    //  Atak
    // ==================================================================

    /// <summary>Rozpoczyna atak TNT na wskazane pole. True = atak ruszył.</summary>
    public bool StartAttack(Vector2Int target)
    {
        CancelTargeting();
        if (!TryGetAbility(out var ability) || IsCommitted || gridMover == null || IsDead()) return false;

        Vector2Int me = gridMover.GetCurrentTile();
        if (target == me) return false;

        Vector2Int standTile;
        if (InLine(me, target)) standTile = me;
        else if (!FindNearestLineTile(me, target, out standTile)) return false;

        GameHistory.BeforeOrder(this);   // rozkaz gracza: zapis stanu gry dla „Cofnij” (ataki wrogów są pomijane)
        CancelApproach();
        if (melee != null) melee.StopCombat();

        atkPhase = 1;
        atkIgnite = 0f;
        atkFirst = true;
        routine = StartCoroutine(TrackedAttack(target, standTile, ability));
        return true;
    }

    // --- Cofnij / Ponów: atak TNT pamięta cel i fazę; po cofnięciu biegnie dalej od zapisanej fazy ---
    private bool atkActive;
    private Vector2Int atkTarget, atkStand, atkDir;
    private int atkPhase;        // 1 = podejście, 2 = podpalanie, 3 = bieg
    private float atkIgnite;     // ile trwa już podpalanie
    private bool atkFirst;       // pierwszy krok biegu jeszcze przed nami

    private IEnumerator TrackedAttack(Vector2Int target, Vector2Int standTile, TntAbility ability)
    {
        atkActive = true;
        atkTarget = target;
        atkStand = standTile;
        yield return AttackRoutine(target, standTile, ability);
        atkActive = false;
    }

    public void OnUndoBeforeRestore() { }

    public void OnUndoRestored()
    {
        routine = null;
        if (!atkActive || exploded || !isActiveAndEnabled || IsDead()) return;

        if (!TryGetAbility(out var ability))
        {
            // beczki już nie ma – zdejmujemy blokadę rozkazów
            atkActive = false;
            committed = false;
            if (gridMover != null)
            {
                gridMover.CommandsLocked = false;
                gridMover.externalSpeedMultiplier = 1f;
            }
            return;
        }

        routine = StartCoroutine(TrackedAttack(atkTarget, atkStand, ability));
    }

    /// <summary>Przerywa podchodzenie (nowy rozkaz). Po podpaleniu nic nie robi.</summary>
    public void CancelApproach()
    {
        if (committed || exploded) return;
        atkActive = false;
        if (routine != null)
        {
            StopAllCoroutines();
            routine = null;
        }
    }

    private IEnumerator AttackRoutine(Vector2Int target, Vector2Int standTile, TntAbility ability)
    {
        // 1) PODEJŚCIE (atkPhase: po „Cofnij” atak wznawia się od zapisanej fazy)
        if (atkPhase <= 1 && gridMover.GetCurrentTile() != standTile)
        {
            var tl = TileLogicManager.Instance;
            gridMover.RequestPathTo(tl.groundTilemap.GetCellCenterWorld(new Vector3Int(standTile.x, standTile.y, 0)));

            float t = 0f, idle = 0f;
            while (true)
            {
                yield return null;
                if (IsDead()) { routine = null; yield break; }

                t += Time.deltaTime;
                bool moving = gridMover.IsMoving() || gridMover.IsInForcedMotion;
                idle = moving ? 0f : idle + Time.deltaTime;

                if (!moving && InLine(gridMover.GetCurrentTile(), target) && gridMover.GetCurrentTile() != target)
                    break;   // stoimy w linii z celem (na wybranym polu albo wcześniej) – można podpalać

                if (t > 30f || idle > 1f) { routine = null; yield break; }   // brak drogi
            }
        }

        Vector2Int dir;
        if (atkPhase <= 2)
        {
            // 2) PODPALENIE – od teraz bez odwrotu
            if (atkPhase < 2)
            {
                atkPhase = 2;
                atkIgnite = 0f;
            }
            committed = true;
            gridMover.StopMoving();
            gridMover.ClearQueuedCommands();
            gridMover.CommandsLocked = true;

            // dokończ ewentualny krok, potem stój w miejscu
            while (gridMover.IsMoving() || gridMover.IsInForcedMotion)
            {
                if (exploded || IsDead()) { routine = null; yield break; }
                yield return null;
            }

            Vector2Int me = gridMover.GetCurrentTile();
            dir = new Vector2Int(System.Math.Sign(target.x - me.x), System.Math.Sign(target.y - me.y));
            if (animatorDriver != null) animatorDriver.FaceDirection(dir);

            var srs = GetComponentsInChildren<SpriteRenderer>();
            var colors = new Color[srs.Length];
            for (int i = 0; i < srs.Length; i++) colors[i] = srs[i].color;

            while (atkIgnite < ability.igniteSeconds)
            {
                if (exploded || IsDead()) { RestoreColors(srs, colors); routine = null; yield break; }
                float blink = Mathf.PingPong(atkIgnite * 8f, 1f);
                for (int i = 0; i < srs.Length; i++)
                    if (srs[i] != null) srs[i].color = Color.Lerp(colors[i], new Color(1f, 0.3f, 0.2f, colors[i].a), blink);
                atkIgnite += Time.deltaTime;
                yield return null;
            }
            RestoreColors(srs, colors);

            atkPhase = 3;
            atkDir = dir;
            atkFirst = true;
        }
        else
        {
            dir = atkDir;   // wznowienie w trakcie biegu
        }

        // 3) BIEG NA ŚLEPO
        gridMover.externalSpeedMultiplier = ability.runSpeedMultiplier;
        bool first = atkFirst;
        Vector2Int? stepTarget = null;
        bool blockedMidRun = false;

        for (int steps = 0; steps < 300 && !blockedMidRun; steps++)
        {
            // czekamy, aż jednostka stanie na środku pola (także po ślizgu / strzałkach / teleporcie)
            Vector3 lastPos = transform.position;
            float stuck = 0f;
            while (gridMover.IsMoving() || gridMover.IsInForcedMotion)
            {
                if (exploded || IsDead()) { routine = null; yield break; }
                yield return null;

                // pole, na które biegniemy, zajęła właśnie inna jednostka → wybuch od razu, bez czekania
                if (stepTarget.HasValue && !gridMover.IsInForcedMotion &&
                    GridMover.IsTileOccupiedOrReservedByOther(stepTarget.Value, gridMover) &&
                    !GridMover.IsTileOccupiedOrReservedByOther(gridMover.GetCurrentTile(), gridMover) &&
                    Vector2.Distance(transform.position, tlCenter(gridMover.GetCurrentTile())) < 0.05f)
                {
                    blockedMidRun = true;
                    break;
                }

                // GridMover stoi w miejscu (zablokowany krok) → nie czekamy na objazd, tylko wybuchamy
                if ((transform.position - lastPos).sqrMagnitude < 0.000001f) stuck += Time.deltaTime;
                else { stuck = 0f; lastPos = transform.position; }
                if (stuck > 0.06f && !gridMover.IsInForcedMotion) { blockedMidRun = true; break; }
            }
            if (blockedMidRun) break;
            if (exploded || IsDead()) { routine = null; yield break; }

            // po pierwszym kroku kierunek bierzemy z ruchu (strzałki i lód mogą go zmienić)
            if (!first)
            {
                var last = gridMover.GetLastDirection();
                if (last != Vector2Int.zero) dir = last;
            }
            first = false;
            atkFirst = false;
            atkDir = dir;

            Vector2Int cur = gridMover.GetCurrentTile();
            Vector2Int next = cur + dir;

            if (!CanRunInto(cur, next))
                break;

            stepTarget = next;
            gridMover.ForceRunStep(next);
            yield return new WaitForFixedUpdate();
        }

        // 4) WYBUCH
        routine = null;
        if (!exploded && !IsDead())
            Explode(0f);
    }

    private static Vector3 tlCenter(Vector2Int t)
    {
        var tl = TileLogicManager.Instance;
        return tl.groundTilemap.GetCellCenterWorld(new Vector3Int(t.x, t.y, 0));
    }

    private static void RestoreColors(SpriteRenderer[] srs, Color[] colors)
    {
        for (int i = 0; i < srs.Length; i++)
            if (srs[i] != null) srs[i].color = colors[i];
    }

    /// <summary>Czy w biegu można wejść na pole. Nie: jednostka, przeszkoda, woda (bez mostu), róg muru przy skosie, koniec mapy.</summary>
    private bool CanRunInto(Vector2Int from, Vector2Int to)
    {
        var tl = TileLogicManager.Instance;
        if (tl == null || tl.groundTilemap == null) return false;
        if (tl.gridData != null && tl.gridData.GetCell(to) == null) return false;

        if (GridMover.IsTileOccupiedOrReservedByOther(to, gridMover)) return false;

        Vector3 w = tl.groundTilemap.GetCellCenterWorld(new Vector3Int(to.x, to.y, 0));
        var d = tl.GetCellDataAt(w);
        if (d == null) return false;
        if (d.isObstacleHard || d.isObstacleSoft) return false;

        bool neutralized = tl.IsTileNeutralized(w);
        if (tl.IsWaterTile(to) && !neutralized) return false;

        // pola zabijające / dziury / kolce / strzałki / lód – wchodzimy (działają normalnie)
        if (!d.walkable && !d.isDeadly && !d.isSpike && !d.isArrow && !neutralized) return false;

        // skos: nie przez róg twardej przeszkody
        if (from.x != to.x && from.y != to.y)
        {
            if (IsHard(tl, new Vector2Int(to.x, from.y)) || IsHard(tl, new Vector2Int(from.x, to.y))) return false;
        }
        return true;
    }

    private static bool IsHard(TileLogicManager tl, Vector2Int t)
    {
        var d = tl.GetCellDataAt(tl.groundTilemap.GetCellCenterWorld(new Vector3Int(t.x, t.y, 0)));
        return d != null && d.isObstacleHard;
    }

    private static bool InLine(Vector2Int a, Vector2Int b)
    {
        int dx = Mathf.Abs(a.x - b.x), dy = Mathf.Abs(a.y - b.y);
        return dx == 0 || dy == 0 || dx == dy;
    }

    /// <summary>BFS: najbliższe osiągalne, bezpieczne pole, z którego cel jest w linii prostej lub na skosie.</summary>
    private bool FindNearestLineTile(Vector2Int start, Vector2Int target, out Vector2Int result)
    {
        result = start;
        var tl = TileLogicManager.Instance;
        if (tl == null || tl.groundTilemap == null) return false;

        var visited = new HashSet<Vector2Int> { start };
        var queue = new Queue<Vector2Int>();
        queue.Enqueue(start);

        Vector2Int[] dirs =
        {
            Vector2Int.up, Vector2Int.down, Vector2Int.left, Vector2Int.right,
            new Vector2Int(1, 1), new Vector2Int(1, -1), new Vector2Int(-1, 1), new Vector2Int(-1, -1)
        };

        int expanded = 0;
        while (queue.Count > 0 && expanded < 4000)
        {
            var cur = queue.Dequeue();
            expanded++;

            if (cur != start && cur != target && InLine(cur, target) &&
                !GridMover.IsTileOccupiedOrReservedByOther(cur, gridMover))
            {
                result = cur;
                return true;
            }

            foreach (var d in dirs)
            {
                var n = cur + d;
                if (visited.Contains(n)) continue;
                visited.Add(n);
                if (!IsSafeWalk(tl, cur, n)) continue;
                queue.Enqueue(n);
            }
        }
        return false;
    }

    private static bool IsSafeWalk(TileLogicManager tl, Vector2Int from, Vector2Int to)
    {
        if (tl.gridData != null && tl.gridData.GetCell(to) == null) return false;

        Vector3 w = tl.groundTilemap.GetCellCenterWorld(new Vector3Int(to.x, to.y, 0));
        var d = tl.GetCellDataAt(w);
        if (d == null || d.isObstacleHard || d.isObstacleSoft || d.isSpike) return false;

        bool neutralized = tl.IsTileNeutralized(w);
        if (d.isDeadly && !neutralized) return false;
        if (!d.walkable && !neutralized) return false;

        if (from.x != to.x && from.y != to.y)
        {
            if (IsHard(tl, new Vector2Int(to.x, from.y)) || IsHard(tl, new Vector2Int(from.x, to.y))) return false;
        }
        return true;
    }

    // ==================================================================
    //  Zaatakowanie = wybuch
    // ==================================================================

    private void HandleDamaged()
    {
        // obrażenia niezabijające (atak, kolce) → wybuch.
        // Zabijające obrażenia bez sprawcy (dziura, przepaść, zgniecenie) → śmierć bez wybuchu.
        if (health != null && health.CurrentHP > 0)
            TryExplodeFromHit();
    }

    private void HandleDamagedBy(Transform attacker)
    {
        // ktoś nas zaatakował (cios, inny wybuch) → wybuch, nawet jeśli cios był śmiertelny
        TryExplodeFromHit();
    }

    private void TryExplodeFromHit()
    {
        if (exploded || !TryGetAbility(out var ability)) return;
        Explode(ability.chainDelay);
    }

    private void HandleDied()
    {
        CancelTargeting();
    }

    private void Explode(float delay)
    {
        if (exploded || !TryGetAbility(out var ability)) return;
        exploded = true;
        CancelTargeting();

        if (routine != null) { StopAllCoroutines(); routine = null; }
        if (gridMover != null)
        {
            gridMover.CommandsLocked = true;
            gridMover.externalSpeedMultiplier = 1f;
        }

        int damage = inventory != null && inventory.EquippedWeapon != null ? inventory.EquippedWeapon.damage : 100;
        // pole, na którym jednostka FAKTYCZNIE jest teraz (w trakcie kroku GetCurrentTile to jeszcze pole poprzednie)
        Vector2Int tile = (Vector2Int)TileLogicManager.Instance.groundTilemap.WorldToCell(transform.position);

        TntExplosion.Run(this, tile, damage, ability, delay);
    }

    /// <summary>Wołane przez TntExplosion w chwili wybuchu: jednostka ginie.</summary>
    internal void DieInExplosion()
    {
        // animacja rozczłonkowania (DeathAnimations) ukrywa jednostkę od razu
        var dh = GetComponent<UnitDeathHandler>();
        if (dh != null) dh.SetDeathCause(DeathCause.Explosion);

        if (health != null && health.CurrentHP > 0)
            health.TakeDamage(health.MaxHP);
    }

    // ==================================================================

    private bool IsDead() => health != null && health.CurrentHP <= 0;

    private bool TryGetAbility(out TntAbility ability)
    {
        ability = null;
        if (inventory == null) inventory = GetComponent<UnitInventory>();
        return inventory != null && inventory.TryGetWeaponAbility(out ability);
    }
}

/// <summary>Wybuch TNT: pola 3x3, obrażenia jednostkom, niszczenie skał / murów / betonu, efekt wizualny.</summary>
public static class TntExplosion
{
    private class Runner : MonoBehaviour { }
    private static Runner runner;
    private static Sprite fxSprite;

    public static void Run(TntCarrier source, Vector2Int center, int damage, TntAbility ability, float delay)
    {
        if (runner == null)
        {
            var go = new GameObject("TntExplosionRunner");
            Object.DontDestroyOnLoad(go);
            runner = go.AddComponent<Runner>();
        }
        runner.StartCoroutine(Routine(new ExplosionState
        {
            source = source, attacker = null, center = center, damage = damage,
            breakables = ability != null ? ability.breakableTiles : null,
            bigRocks = ability != null ? ability.bigRockTiles : null,
            fxPrefab = ability != null ? ability.explosionFxPrefab : null,
            fxLifetime = ability != null ? ability.explosionFxLifetime : 1.5f,
            delay = delay
        }));
    }

    /// <summary>Dane wybuchu (także odliczanie do opóźnionego wybuchu – „Cofnij” potrafi je wznowić).</summary>
    private class ExplosionState
    {
        public TntCarrier source;
        public Transform attacker;
        public Vector2Int center;
        public int damage;
        public BreakableTilesConfig breakables;
        public TileBase[] bigRocks;
        public GameObject fxPrefab;
        public float fxLifetime;
        public float delay;          // ile zostało do wybuchu
    }

    /// <summary>Zatrzymuje opóźnione wybuchy i animacje wybuchów (przy cofnięciu gry).</summary>
    public static void StopAll()
    {
        if (runner != null) runner.StopAllCoroutines();
    }

    /// <summary>Wybuch bez jednostki-źródła (np. dynamit): pola 3x3 wokół center. attacker = kto rzucił (może być null).</summary>
    public static void RunAt(Transform attacker, Vector2Int center, int damage, BreakableTilesConfig breakables, TileBase[] bigRocks,
        GameObject fxPrefab, float fxLifetime, float delay)
    {
        if (runner == null)
        {
            var go = new GameObject("TntExplosionRunner");
            Object.DontDestroyOnLoad(go);
            runner = go.AddComponent<Runner>();
        }
        runner.StartCoroutine(Routine(new ExplosionState
        {
            source = null, attacker = attacker, center = center, damage = damage,
            breakables = breakables, bigRocks = bigRocks, fxPrefab = fxPrefab, fxLifetime = fxLifetime, delay = delay
        }));
    }

    private static IEnumerator Routine(ExplosionState s)
    {
        // opóźniony wybuch zgłaszamy do GameHistory – po „Cofnij” odliczanie biegnie dalej
        var handle = GameHistory.BeginEffect(s, o => Routine((ExplosionState)o));
        while (s.delay > 0f)
        {
            s.delay -= Time.deltaTime;
            yield return null;
        }
        GameHistory.EndEffect(handle);

        TntCarrier source = s.source;
        Transform attackerOverride = s.attacker;
        Vector2Int center = s.center;
        int damage = s.damage;
        BreakableTilesConfig breakables = s.breakables;
        TileBase[] bigRocks = s.bigRocks;
        GameObject fxPrefab = s.fxPrefab;
        float fxLifetime = s.fxLifetime;

        var tl = TileLogicManager.Instance;
        if (tl == null || tl.groundTilemap == null) yield break;

        // sprawca obrażeń (potrzebny m.in. zbroi); gdy rzucający już nie istnieje – obiekt pomocniczy
        Transform attacker = source != null ? source.transform : (attackerOverride != null ? attackerOverride : runner.transform);
        Vector3 centerWorld = tl.groundTilemap.GetCellCenterWorld(new Vector3Int(center.x, center.y, 0));
        Debug.Log($"[TNT] Wybuch na polu {center} (świat {centerWorld}), obrażenia {damage}");

        // 1) efekt: docelowy prefab z TntAbility albo prototyp z kodu
        if (fxPrefab != null)
        {
            var fx = Object.Instantiate(fxPrefab, centerWorld, Quaternion.identity);
            GameHistory.RegisterFx(fx);
            Object.Destroy(fx, Mathf.Max(0.1f, fxLifetime));
        }
        else
            SpawnFx(centerWorld);

        // 2) sprawca ginie
        if (source != null) source.DieInExplosion();

        // 3) jednostki w polach 3x3 (także własne). Lista najpierw, bo obrażenia mogą niszczyć obiekty.
        var victims = new List<Health>();
        foreach (var h in Object.FindObjectsByType<Health>(FindObjectsSortMode.None))
        {
            if (h == null || h.CurrentHP <= 0) continue;
            if (source != null && h.gameObject == source.gameObject) continue;

            var gm = h.GetComponentInParent<GridMover>();
            Vector2Int t = gm != null ? gm.GetCurrentTile() : (Vector2Int)tl.groundTilemap.WorldToCell(h.transform.position);
            Vector2Int tw = (Vector2Int)tl.groundTilemap.WorldToCell(h.transform.position);

            bool inTile = (Mathf.Abs(t.x - center.x) <= 1 && Mathf.Abs(t.y - center.y) <= 1) ||
                          (Mathf.Abs(tw.x - center.x) <= 1 && Mathf.Abs(tw.y - center.y) <= 1);
            float dist = Vector2.Distance(h.transform.position, centerWorld);

            if (inTile || dist <= 1.6f)
                victims.Add(h);
            else if (gm != null && IsReservingNear(gm, center))
                victims.Add(h);   // właśnie wchodzi na pole w zasięgu wybuchu
            else if (dist < 4f)
                Debug.Log($"[TNT] {h.name} poza zasięgiem: pole {t} / {tw}, odległość {dist:0.00}");
        }
        foreach (var h in victims)
        {
            if (h == null || h.CurrentHP <= 0) continue;
            Debug.Log($"[TNT] {h.name} dostaje {damage} HP");
            // śmierć w wybuchu: animacja wybuchu i brak resztek (także dla dynamitu)
            var victimDeath = h.GetComponent<UnitDeathHandler>();
            if (victimDeath != null) victimDeath.SetDeathCause(DeathCause.Explosion);
            h.TakeDamage(damage, attacker);
        }   // inne TNT wybuchną łańcuchowo

        // 4) przeszkody
        for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
                DestroyObstacleAt(tl, breakables, bigRocks, new Vector3Int(center.x + dx, center.y + dy, 0));
    }

    private static bool IsReservingNear(GridMover gm, Vector2Int center)
    {
        for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
                if (GridMover.GetOccupantOrReserver(new Vector2Int(center.x + dx, center.y + dy)) == gm)
                    return true;
        return false;
    }

    private static void DestroyObstacleAt(TileLogicManager tl, BreakableTilesConfig breakables, TileBase[] bigRocks, Vector3Int cell)
    {
        Tilemap[] maps =
        {
            tl.obstaclesHardTilemap, tl.obstaclesHardDebugTilemap,
            tl.obstaclesSoftTilemap, tl.obstaclesSoftDebugTilemap
        };

        foreach (var m in maps)
        {
            if (m == null) continue;
            var tile = m.GetTile(cell);
            if (tile == null) continue;

            if (IsBigRock(bigRocks, tile))
            {
                DestroyBigRock(tl, bigRocks, m, cell);
                continue;
            }

            if (breakables != null && breakables.TryGetEntry(tile, out _, out _))
            {
                m.SetTile(cell, null);
                GraphCellUpdater.OnCellChanged(tl, cell);
                HiddenItems.Reveal((Vector2Int)cell);   // przedmiot ukryty pod skałą
            }
        }
    }

    private static bool IsBigRock(TileBase[] bigRocks, TileBase tile)
    {
        if (bigRocks == null) return false;
        foreach (var t in bigRocks)
            if (t != null && t == tile) return true;
        return false;
    }

    /// <summary>Usuwa wszystkie połączone pola dużej skały (maks. 2x2 wokół trafionego pola).</summary>
    private static void DestroyBigRock(TileLogicManager tl, TileBase[] bigRocks, Tilemap map, Vector3Int hit)
    {
        var toRemove = new List<Vector3Int>();
        var queue = new Queue<Vector3Int>();
        queue.Enqueue(hit);
        var seen = new HashSet<Vector3Int> { hit };

        while (queue.Count > 0 && toRemove.Count < 4)
        {
            var c = queue.Dequeue();
            if (!IsBigRock(bigRocks, map.GetTile(c))) continue;
            toRemove.Add(c);

            foreach (var d in new[] { Vector3Int.up, Vector3Int.down, Vector3Int.left, Vector3Int.right })
            {
                var n = c + d;
                if (Mathf.Abs(n.x - hit.x) > 1 || Mathf.Abs(n.y - hit.y) > 1) continue;
                if (seen.Add(n)) queue.Enqueue(n);
            }
        }

        foreach (var c in toRemove)
        {
            map.SetTile(c, null);
            GraphCellUpdater.OnCellChanged(tl, c);
            HiddenItems.Reveal((Vector2Int)c);
        }
    }

    private static void SpawnFx(Vector3 pos)
    {
        if (fxSprite == null)
        {
            const int size = 64;
            var tex = new Texture2D(size, size) { filterMode = FilterMode.Bilinear };
            var c = new Vector2(size / 2f, size / 2f);
            for (int x = 0; x < size; x++)
                for (int y = 0; y < size; y++)
                {
                    float r = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), c) / (size / 2f);
                    float a = Mathf.Clamp01(1f - r);
                    tex.SetPixel(x, y, new Color(1f, Mathf.Lerp(0.2f, 0.9f, a), 0.1f, a));
                }
            tex.Apply();
            fxSprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
        }

        var go = new GameObject("TntExplosionFx");
        GameHistory.RegisterFx(go);
        go.transform.position = pos;
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = fxSprite;
        sr.sortingLayerName = "UI";   // nad podłogą, obiektami i jednostkami (Default jest pod podłogą)
        sr.sortingOrder = 5000;
        runner.StartCoroutine(FxRoutine(go, sr));
    }

    private static IEnumerator FxRoutine(GameObject go, SpriteRenderer sr)
    {
        float t = 0f, dur = 0.45f;
        while (t < dur && go != null)
        {
            float k = t / dur;
            go.transform.localScale = Vector3.one * Mathf.Lerp(1f, 3.4f, k);   // 3x3 pola
            var col = sr.color; col.a = 1f - k; sr.color = col;
            t += Time.deltaTime;
            yield return null;
        }
        if (go != null) Object.Destroy(go);
    }
}
