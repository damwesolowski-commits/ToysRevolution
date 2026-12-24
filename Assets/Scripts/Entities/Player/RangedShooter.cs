using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Atak wskazany ręcznie z plecaka (KAŻDA broń poza beczką TNT): klik w broń → widać zasięg (podświetlone pola) →
/// LPM na pole w zasięgu = atak na to pole. PPM / Esc / odznaczenie = anuluj.
///  - broń rzucająca pocisk (proca, balony, dynamit, bazuka): zasięg broni, pocisk leci na wskazane pole,
///  - miotacz ognia: pola w linii prostej i na skos (tyle, ile sięga ogień),
///  - broń do walki wręcz: 1 pole (także po skosie) – cios w jednostkę na polu albo akcja specjalna broni
///    (kilof → skała, budowniczy → mur, kucharz → resztki).
/// Jednostka zatrzymuje się, czeka na naładowanie broni i atakuje. Sam atak wykonuje WeaponAttacks.
/// Ten sam tryb wskazywania pola służy też do odkładania przyboru z plecaka („Odłóż”) na pole obok jednostki.
/// Dodawany automatycznie przez ClickToMove2D.
/// </summary>
public class RangedShooter : MonoBehaviour, IUndoAware
{
    public static RangedShooter TargetingShooter { get; private set; }

    private UnitInventory inventory;
    private GridMover gridMover;
    private PlayerMeleeAttack melee;
    private Health health;
    private Coroutine shotRoutine;
    [UndoIgnore] private GridMoverAnimatorDriver weaponWindupDriver;

    // podgląd zasięgu
    [UndoIgnore] private readonly List<GameObject> rangeTiles = new();
    private Vector2Int rangeCenter;
    [UndoIgnore] private GameObject hoverTile;
    private static Sprite square;
    private static Sprite outline;

    /// <summary>Czy jednostka ma broń dystansową (pocisk albo ogień).</summary>
    public bool HasRanged => TryGetWeapon(out _) &&
                             (inventory.HasWeaponAbility<RangedAbility>() || inventory.HasWeaponAbility<FlameAbility>());

    /// <summary>Czy jest broń, którą można wskazać atak z plecaka (każda poza TNT).</summary>
    public bool HasTargetableWeapon => TryGetWeapon(out _);
    public bool IsTargeting => TargetingShooter == this;
    public Sprite TargetingIcon => dropping != DropKind.None ? DropIcon
        : targetingItem != null ? targetingItem.icon
        : (inventory != null && inventory.EquippedWeapon != null ? inventory.EquippedWeapon.icon : null);

    // przedmiot (czekolada, farba, rozpuszczalnik) wybrany w plecaku – celowanie w wroga zamiast ataku bronią
    [UndoIgnore] private ItemConfig targetingItem;

    // odkładanie przyboru z plecaka na pole obok (albo prosto do żołnierza, który tam stoi)
    [UndoIgnore] private DropKind dropping;

    private void Awake()
    {
        inventory = GetComponent<UnitInventory>();
        gridMover = GetComponent<GridMover>();
        melee = GetComponent<PlayerMeleeAttack>();
        health = GetComponent<Health>();
    }

    private void OnDisable()
    {
        CancelTargeting();
        CancelShot();
    }

    private void OnDestroy()
    {
        if (TargetingShooter == this) TargetingShooter = null;
        ClearRange();
    }

    // ==================================================================
    //  Celowanie
    // ==================================================================

    /// <summary>Wybór przedmiotu z plecaka: kursor z ikoną przedmiotu na polach z wrogiem, LPM = użyj (jednostka dojdzie do celu).</summary>
    public void BeginItemTargeting(ItemConfig item)
    {
        if (item == null || !UnitEffects.NeedsTarget(item) || melee == null) return;
        var tnt = GetComponent<TntCarrier>();
        if (tnt != null && (tnt.HasTnt || tnt.IsCommitted)) return;
        if (TargetingShooter != null && TargetingShooter != this) TargetingShooter.CancelTargeting();
        dropping = DropKind.None;
        targetingItem = item;
        TargetingShooter = this;
        ClearRange();
    }

    // ==================================================================
    //  Odkładanie przyboru albo kawałka mapy / kodu (GDD, „Plecak jednostki”)
    // ==================================================================

    public enum DropKind { None, Item, Quest }

    /// <summary>Czy przybór z plecaka da się odłożyć.</summary>
    public bool CanDropItem
    {
        get
        {
            if (inventory == null) inventory = GetComponent<UnitInventory>();
            return inventory != null && inventory.HasItem() && ItemDrop.CanDrop(inventory.CarriedItem);
        }
    }

    /// <summary>Czy żołnierz niesie kawałek mapy albo tajemny kod (da się go odłożyć).</summary>
    public bool CanDropQuest
    {
        get
        {
            var qc = GetComponent<QuestCarrier>();
            return qc != null && qc.Held != null;
        }
    }

    private Sprite DropIcon
    {
        get
        {
            if (dropping == DropKind.Item) return inventory != null && inventory.HasItem() ? inventory.CarriedItem.icon : null;
            var qc = GetComponent<QuestCarrier>();
            return qc != null ? qc.CarriedIcon : null;
        }
    }

    /// <summary>
    /// „Odłóż” w plecaku: kursor z ikoną przedmiotu, podświetlone pola obok jednostki. LPM na pole: pole obok (albo pod
    /// jednostką) → odkłada od razu; pole dalej → jednostka podchodzi i odkłada (GDD). Stoi tam żołnierz z wolnym
    /// miejscem → dostaje przedmiot do ręki.
    /// </summary>
    public void BeginDropTargeting(DropKind kind)
    {
        if (kind == DropKind.Item ? !CanDropItem : kind == DropKind.Quest ? !CanDropQuest : true) return;
        if (TargetingShooter != null && TargetingShooter != this) TargetingShooter.CancelTargeting();
        targetingItem = null;
        dropping = kind;
        TargetingShooter = this;
        BuildRange();
    }

    /// <summary>Czy to pole można wskazać do odłożenia (dowolna odległość – jednostka podejdzie).</summary>
    private bool CanDropTarget(Vector2Int tile)
    {
        if (dropping == DropKind.Item ? !CanDropItem : !CanDropQuest) return false;
        return FindReceiver(tile, dropping) != null || ItemDrop.IsFree(tile, gameObject);
    }

    /// <summary>Żołnierz stojący na polu, który może wziąć przedmiot do ręki (wolne miejsce na przybór / na mapę).</summary>
    private GameObject FindReceiver(Vector2Int tile, DropKind kind)
    {
        var occ = GridMover.GetOccupantOrReserver(tile);
        if (occ == null || occ.gameObject == gameObject || !occ.CompareTag("Player")) return null;
        if (occ.moverType != GridMover.GridMoverType.Player) return null;
        var hp = occ.GetComponent<Health>();
        if (hp != null && hp.CurrentHP <= 0) return null;
        var inv = occ.GetComponent<UnitInventory>();
        if (inv == null || !inv.CanPickupItems) return null;

        // przybór, kawałek mapy i kod zajmują to samo miejsce w plecaku (decyzja Damiana z 17.12.2026)
        var qc = occ.GetComponent<QuestCarrier>();
        if (qc == null || qc.Carried != QuestItem.None || inv.HasItem()) return null;
        return occ.gameObject;
    }

    private static bool IsNextTo(Vector2Int a, Vector2Int b)
    {
        return Mathf.Abs(a.x - b.x) <= 1 && Mathf.Abs(a.y - b.y) <= 1;
    }

    private bool TryDropAt(Vector2Int tile)
    {
        if (gridMover == null || !CanDropTarget(tile)) return false;

        GameHistory.BeforeOrder(this);   // rozkaz gracza: zapis stanu gry dla „Cofnij”

        DropKind kind = dropping;
        CancelTargeting();
        CancelShot();
        if (melee != null) melee.StopCombat();

        if (IsNextTo(gridMover.GetCurrentTile(), tile) && !gridMover.IsMoving())
        {
            DoDrop(kind, tile);
            return true;
        }
        // pole dalej: jednostka podchodzi i odkłada (rozkaz jak każdy inny – nowy rozkaz go przerywa)
        shotRoutine = StartCoroutine(TrackedDrop(kind, tile));
        return true;
    }

    // --- Cofnij / Ponów: pamiętamy, gdzie jednostka niesie przedmiot do odłożenia ---
    private bool undoDrop;
    private Vector2Int undoDropTile;
    private DropKind undoDropKind;

    private IEnumerator TrackedDrop(DropKind kind, Vector2Int tile)
    {
        undoDrop = true;
        undoDropTile = tile;
        undoDropKind = kind;
        yield return DropRoutine(kind, tile);
        undoDrop = false;
        shotRoutine = null;
    }

    private IEnumerator DropRoutine(DropKind kind, Vector2Int tile)
    {
        float repathIn = 0f;
        while (true)
        {
            if (health != null && health.CurrentHP <= 0) yield break;
            if (kind == DropKind.Item ? !CanDropItem : !CanDropQuest) yield break;   // nie ma już czego odłożyć

            if (GameHistory.IsPaused) { yield return null; continue; }

            Vector2Int here = gridMover.GetCurrentTile();
            if (IsNextTo(here, tile))
            {
                gridMover.StopMoving();
                gridMover.ClearQueuedCommands();
                if (!gridMover.IsMoving()) break;   // dokończył krok – odkłada z tego pola
            }
            else
            {
                repathIn -= Time.deltaTime;
                if (repathIn <= 0f && !gridMover.IsMoving())
                {
                    gridMover.RequestPathTo(ItemDrop.Center(tile));
                    repathIn = 0.5f;
                }
            }
            yield return null;
        }

        if (!IsNextTo(gridMover.GetCurrentTile(), tile)) yield break;
        DoDrop(kind, tile);
    }

    /// <summary>Samo odłożenie / przekazanie (jednostka stoi obok pola albo na nim).</summary>
    private void DoDrop(DropKind kind, Vector2Int tile)
    {
        var receiver = FindReceiver(tile, kind);
        Vector3 pos = ItemDrop.Center(tile);

        if (kind == DropKind.Item)
        {
            ItemConfig item = inventory.CarriedItem;
            if (item == null) return;
            if (receiver != null)
            {
                inventory.TryConsumeItem(1);
                receiver.GetComponent<UnitInventory>().TryPickupItem(item);
                GameHud.Toast(item.displayName + " → " + receiver.name);
                ProtoFx.Burst(pos, new Color(1f, 0.95f, 0.7f), Color.white, 8, 1.2f, 0.08f, 0.35f, 2004);
            }
            else
            {
                inventory.TryConsumeItem(1);
                if (!ItemDrop.SpawnItem(item, tile, gameObject)) inventory.TryAddItem(item);   // nigdzie wolnego pola – zostaje w plecaku
            }
        }
        else
        {
            var qc = GetComponent<QuestCarrier>();
            if (qc == null || qc.Held == null) return;
            if (receiver != null && qc.GiveTo(receiver.GetComponent<QuestCarrier>()))
            {
                GameHud.Toast("Przekazano " + receiver.name);
                ProtoFx.Burst(pos, new Color(1f, 0.95f, 0.7f), Color.white, 8, 1.2f, 0.08f, 0.35f, 2004);
            }
            else qc.DropAt(tile);
        }

        var driver = GetComponent<GridMoverAnimatorDriver>();
        if (driver != null)
        {
            var d = tile - gridMover.GetCurrentTile();
            if (d != Vector2Int.zero) driver.FaceDirection(new Vector2Int(System.Math.Sign(d.x), System.Math.Sign(d.y)));
        }
    }

    public void BeginTargeting()
    {
        if (!HasTargetableWeapon) return;
        targetingItem = null;
        dropping = DropKind.None;
        if (TargetingShooter != null && TargetingShooter != this) TargetingShooter.CancelTargeting();
        TargetingShooter = this;
        BuildRange();
    }

    public void CancelTargeting()
    {
        targetingItem = null;
        dropping = DropKind.None;
        if (TargetingShooter == this) TargetingShooter = null;
        ClearRange();
    }

    /// <summary>Czy pole jest w zasięgu broni (od pola jednostki).</summary>
    public bool IsInRange(Vector2Int tile)
    {
        return gridMover != null && InRangeFrom(gridMover.GetCurrentTile(), tile);
    }

    private bool InRangeFrom(Vector2Int me, Vector2Int tile)
    {
        if (dropping != DropKind.None) return CanDropTarget(tile);
        if (targetingItem != null)
            return UnitEffects.CanTarget(targetingItem, Projectile.FindVictimAt(gameObject, tile));

        if (tile == me || !TryGetWeapon(out var weapon)) return false;

        // miotacz ognia: tylko pola w linii prostej / na skos
        if (inventory.TryGetWeaponAbility(out FlameAbility flame))
            return WeaponAttacks.IsInLine(me, tile, flame.lengthTiles);

        // pocisk: zasięg broni; walka wręcz: 1 pole (z przekątnymi)
        float range = inventory.HasWeaponAbility<RangedAbility>() ? weapon.range : 1.5f;
        return Vector2.Distance(me, tile) <= range + 0.01f;
    }

    /// <summary>Promień (w polach), w którym szukamy pól zasięgu do podświetlenia.</summary>
    private int RangeRadius()
    {
        if (dropping != DropKind.None) return 1;
        if (!TryGetWeapon(out var weapon)) return 0;
        if (inventory.TryGetWeaponAbility(out FlameAbility flame)) return flame.lengthTiles;
        return inventory.HasWeaponAbility<RangedAbility>() ? Mathf.CeilToInt(weapon.range) : 1;
    }

    /// <summary>LPM w trybie celowania. True = atak zlecony (celowanie się kończy); poza zasięgiem – false.</summary>
    public bool TryShootAt(Vector2Int tile)
    {
        if (dropping != DropKind.None) return TryDropAt(tile);
        if (targetingItem != null) return TryUseItemAt(tile);

        if (!IsInRange(tile)) return false;

        GameHistory.BeforeOrder(this);   // rozkaz gracza: zapis stanu gry dla „Cofnij”

        // ⭐ Akcja specjalna broni, jeśli na tym polu jest możliwa (kilof → skała, budowniczy → mur, kucharz → resztki),
        //    a na polu nie stoi jednostka do zaatakowania
        if (Projectile.FindVictimAt(gameObject, tile) == null && TrySpecialAction(tile))
        {
            CancelTargeting();
            CancelShot();
            return true;
        }

        CancelTargeting();
        CancelShot();

        if (melee != null) melee.StopCombat();
        if (gridMover != null) { gridMover.StopMoving(); gridMover.ClearQueuedCommands(); }

        var victim = Projectile.FindVictimAt(gameObject, tile);
        if (victim != null && victim.CompareTag("Enemy")) UnitVoice.AttackOrdered(this);

        shotRoutine = StartCoroutine(TrackedShot(tile));
        return true;
    }

    /// <summary>LPM w trybie przedmiotu: jednostka idzie do wskazanego wroga i używa na nim przedmiotu.</summary>
    private bool TryUseItemAt(Vector2Int tile)
    {
        var item = targetingItem;
        var victim = Projectile.FindVictimAt(gameObject, tile);
        var fx = GetComponent<UnitEffects>();
        if (fx == null || melee == null || !UnitEffects.CanTarget(item, victim)) return false;

        GameHistory.BeforeOrder(this);   // rozkaz gracza: zapis stanu gry dla „Cofnij”

        CancelTargeting();
        CancelShot();
        melee.StartCombat(victim.transform);          // goni cel; atak = użycie przedmiotu (patrz UnitEffects)
        fx.SetPendingItem(item, victim.transform);
        return true;
    }

    // --- Cofnij / Ponów: pamiętamy pole, w które strzelamy; po cofnięciu strzał jest szykowany od nowa ---
    private bool undoShot;
    private Vector2Int undoShotTile;

    private IEnumerator TrackedShot(Vector2Int tile)
    {
        undoShot = true;
        undoShotTile = tile;
        yield return ShootRoutine(tile);
        undoShot = false;
    }

    public void OnUndoBeforeRestore() => CancelWeaponWindup();

    public void OnUndoRestored()
    {
        shotRoutine = null;
        if (undoShot && isActiveAndEnabled)
            shotRoutine = StartCoroutine(TrackedShot(undoShotTile));
        else if (undoDrop && isActiveAndEnabled)
            shotRoutine = StartCoroutine(TrackedDrop(undoDropKind, undoDropTile));
    }

    private bool TrySpecialAction(Vector2Int tile)
    {
        var tl = TileLogicManager.Instance;
        if (tl == null || tl.groundTilemap == null) return false;
        Vector3 w = tl.groundTilemap.GetCellCenterWorld(new Vector3Int(tile.x, tile.y, 0));

        var pickaxe = GetComponent<PickaxeBreaker>();
        if (pickaxe != null && pickaxe.CanUseAt(w) && pickaxe.TryStartBreaking(w)) return true;

        var builder = GetComponent<BuilderBuilder>();
        if (builder != null && builder.CanUseAt(w) && builder.TryStartBuilding(w)) return true;

        var cook = GetComponent<CookSummoner>();
        if (cook != null && cook.CanUseAt(w) && cook.TryUse(w)) return true;

        return false;
    }

    /// <summary>Nowy rozkaz gracza anuluje czekający atak.</summary>
    public void CancelShot()
    {
        CancelWeaponWindup();
        if (shotRoutine != null) { StopAllCoroutines(); shotRoutine = null; }
        undoShot = false;
        undoDrop = false;
    }

    private void CancelWeaponWindup()
    {
        if (weaponWindupDriver != null) weaponWindupDriver.CancelPickaxeSwing();
        weaponWindupDriver = null;
    }

    private IEnumerator ShootRoutine(Vector2Int tile)
    {
        // dokończ krok i poczekaj na naładowanie broni
        while (gridMover != null && gridMover.IsMoving()) yield return null;
        // (gdy gra stoi po cofnięciu, strzał czeka na pierwszy rozkaz)
        while (GameHistory.IsPaused || (melee != null && !melee.IsActionReady()))
        {
            if (health != null && health.CurrentHP <= 0) { shotRoutine = null; yield break; }
            yield return null;
        }
        if (health != null && health.CurrentHP <= 0) { shotRoutine = null; yield break; }
        if (!TryGetWeapon(out var weapon)) { shotRoutine = null; yield break; }

        var driver = GetComponent<GridMoverAnimatorDriver>();
        if (driver != null && gridMover != null)
        {
            var d = tile - gridMover.GetCurrentTile();
            driver.FaceDirection(new Vector2Int(System.Math.Sign(d.x), System.Math.Sign(d.y)));
        }

        float windup = 0f;
        bool animatedSwing = driver != null && driver.BeginWeaponSwing(weapon, out windup);
        if (animatedSwing)
        {
            weaponWindupDriver = driver;
            float impactAt = Time.time + windup;
            do
            {
                yield return null;
                if ((health != null && health.CurrentHP <= 0) || inventory.EquippedWeapon != weapon ||
                    !IsInRange(tile) || gridMover.IsMoving())
                {
                    CancelWeaponWindup();
                    shotRoutine = null;
                    yield break;
                }
            } while (Time.time < impactAt || GameHistory.IsPaused);

            weaponWindupDriver = null;
            driver.ShowWeaponImpact();
        }

        // czas ładowania broni, którą atakujemy (po kradzieży broń jest już inna)
        float cooldown = weapon.cooldownSeconds;
        var result = WeaponAttacks.AttackTile(gameObject, inventory, tile, weapon.damage, animatedSwing);

        if (melee != null && result != AttackResult.None)
        {
            if (result == AttackResult.Stole) melee.StartActionCooldown(cooldown);
            else melee.StartActionCooldown();
        }
        shotRoutine = null;
    }

    // ==================================================================
    //  Podgląd zasięgu (prototyp: delikatne pola + obramowanie krawędzi)
    // ==================================================================

    private void Update()
    {
        if (!IsTargeting) return;
        if (gridMover != null && gridMover.GetCurrentTile() != rangeCenter) BuildRange();

        // obramowanie pola pod kursorem
        var tl = TileLogicManager.Instance;
        var cam = Camera.main;
        if (tl == null || tl.groundTilemap == null || cam == null) return;

        Vector3 w = cam.ScreenToWorldPoint(Input.mousePosition);
        w.z = 0f;
        var cell = (Vector2Int)tl.groundTilemap.WorldToCell(w);
        bool inRange = IsInRange(cell);

        if (hoverTile == null) hoverTile = MakeTile(new Color(1f, 1f, 1f, 0.6f), 12, true);
        hoverTile.SetActive(inRange);
        if (inRange) hoverTile.transform.position = tl.groundTilemap.GetCellCenterWorld(new Vector3Int(cell.x, cell.y, 0));
    }

    private void BuildRange()
    {
        ClearRange();
        if (targetingItem != null)
        {
            if (gridMover != null) rangeCenter = gridMover.GetCurrentTile();
            return;   // przedmiot: bez podświetlania zasięgu, wrogowie są podświetlani pod kursorem
        }
        var tl = TileLogicManager.Instance;
        if (tl == null || tl.groundTilemap == null || gridMover == null) return;
        if (dropping == DropKind.None && !TryGetWeapon(out _)) return;

        rangeCenter = gridMover.GetCurrentTile();
        int r = RangeRadius();
        for (int x = -r; x <= r; x++)
            for (int y = -r; y <= r; y++)
            {
                var t = new Vector2Int(rangeCenter.x + x, rangeCenter.y + y);
                if (!InRangeFrom(rangeCenter, t)) continue;
                if (tl.gridData != null && tl.gridData.GetCell(t) == null) continue;

                // delikatnie: bardzo lekkie wypełnienie, wyraźniejsza tylko krawędź zasięgu
                var go = MakeTile(new Color(1f, 0.9f, 0.5f, 0.07f), 10, false);
                go.transform.position = tl.groundTilemap.GetCellCenterWorld(new Vector3Int(t.x, t.y, 0));
                rangeTiles.Add(go);

                if (IsEdge(t))
                {
                    var edge = MakeTile(new Color(1f, 0.9f, 0.5f, 0.45f), 11, true);
                    edge.transform.position = go.transform.position;
                    rangeTiles.Add(edge);
                }
            }
    }

    private void ClearRange()
    {
        foreach (var g in rangeTiles) if (g != null) Destroy(g);
        rangeTiles.Clear();
        if (hoverTile != null) { Destroy(hoverTile); hoverTile = null; }
    }

    /// <summary>Pole na krawędzi zasięgu (któryś sąsiad jest już poza zasięgiem; pole samej jednostki się nie liczy).</summary>
    private bool IsEdge(Vector2Int t)
    {
        foreach (var d in new[] { Vector2Int.up, Vector2Int.down, Vector2Int.left, Vector2Int.right })
        {
            var n = t + d;
            if (n == rangeCenter) continue;
            if (!InRangeFrom(rangeCenter, n)) return true;
        }
        return false;
    }

    private static GameObject MakeTile(Color c, int order, bool outlineOnly)
    {
        if (square == null)
        {
            var tex = new Texture2D(1, 1);
            tex.SetPixel(0, 0, Color.white);
            tex.Apply();
            square = Sprite.Create(tex, new Rect(0, 0, 1, 1), new Vector2(0.5f, 0.5f), 1);
        }
        if (outline == null)
        {
            const int s = 32;
            var tex = new Texture2D(s, s);
            for (int x = 0; x < s; x++)
                for (int y = 0; y < s; y++)
                {
                    bool border = x < 2 || y < 2 || x >= s - 2 || y >= s - 2;
                    tex.SetPixel(x, y, border ? Color.white : Color.clear);
                }
            tex.filterMode = FilterMode.Point;
            tex.Apply();
            outline = Sprite.Create(tex, new Rect(0, 0, s, s), new Vector2(0.5f, 0.5f), s);
        }

        var go = new GameObject("RangeTile");
        go.transform.localScale = Vector3.one * 0.96f;
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = outlineOnly ? outline : square;
        sr.color = c;
        sr.sortingLayerName = "Shadows";   // nad podłogą i obiektami, pod jednostkami
        sr.sortingOrder = order;
        return go;
    }

    /// <summary>Broń do wskazania z plecaka: każda poza TNT (TNT ma własne celowanie).</summary>
    private bool TryGetWeapon(out WeaponConfig weapon)
    {
        weapon = null;
        if (inventory == null) inventory = GetComponent<UnitInventory>();
        if (inventory == null || inventory.EquippedWeapon == null) return false;
        if (inventory.HasWeaponAbility<TntAbility>()) return false;
        weapon = inventory.EquippedWeapon;
        return true;
    }
}
