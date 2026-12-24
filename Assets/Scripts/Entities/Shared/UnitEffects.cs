using System.Reflection;
using UnityEngine;

/// <summary>
/// Efekty przedmiotów (przybór) na jednostce. Każda jednostka z GridMover dostaje ten komponent automatycznie
/// (UnitInventory.Awake), dzięki czemu „Cofnij” może przywrócić stan efektów.
///  - Czekolada (Chocolate): wróg zasypia na durationSeconds (EnemyAI wyłączone, nad głową „Zzz”),
///  - Pomarańczowa farba (GreenPaint): wróg zmienia kolor i staje się pełnoprawnym żołnierzem gracza,
///  - Rozpuszczalnik (Solvent): wróg się rozpuszcza i ginie (bez szczątków),
///  - Eliksir szybkości (SpeedElixir): użytkownik porusza się i atakuje 2x szybciej przez durationSeconds.
/// Prototypowe efekty (kolory, bąbelki, „Zzz”) rysuje kod; docelowe grafiki wystarczy dodać w tym miejscu.
/// </summary>
public class UnitEffects : MonoBehaviour, IUndoAware
{
    private const float DefaultSeconds = 20f;

    // --- stan (wszystko w polach, żeby „Cofnij” mogło go przywrócić) ---
    private float sleepRemaining;
    private float speedRemaining;
    private bool converted;
    private int convertedLayer;
    private string originalTag;
    private int originalLayer;
    private Color baseColor = Color.white;
    private bool baseColorKnown;

    // przedmiot do użycia na celu, gdy jednostka do niego dojdzie (rozkaz z plecaka)
    private ItemConfig pendingItem;
    private Transform pendingTarget;

    [UndoIgnore] private SpriteRenderer body;
    [UndoIgnore] private GUIStyle style;

    private float sleepVisualTime;
    private float wakeVisualRemaining;
    public bool IsAsleep => sleepRemaining > 0f || wakeVisualRemaining > 0f;
    public bool IsConverted => converted;
    public float SpeedFactor => speedRemaining > 0f ? 2f : 1f;
    public bool HasPendingItem => pendingItem != null;
    internal string PendingAnimation => pendingItem == null ? null : pendingItem.itemType switch
    {
        ItemType.Chocolate => "Item_Chocolate", ItemType.GreenPaint => "Item_Paint",
        ItemType.Solvent => "Item_Solvent", _ => null
    };

    // ==================================================================
    //  Rozpoznawanie przedmiotów
    // ==================================================================

    /// <summary>Przedmiot używany na wrogu (wymaga wskazania celu).</summary>
    public static bool NeedsTarget(ItemConfig item)
    {
        return item != null && (item.itemType == ItemType.Chocolate ||
                                item.itemType == ItemType.GreenPaint ||
                                item.itemType == ItemType.Solvent);
    }

    /// <summary>Przedmiot używany na samym sobie.</summary>
    public static bool IsSelfUse(ItemConfig item)
    {
        return item != null && item.itemType == ItemType.SpeedElixir;
    }

    public static bool IsUsable(ItemConfig item) => NeedsTarget(item) || IsSelfUse(item);

    /// <summary>Czy ten przedmiot można użyć na tej jednostce (tylko żywi wrogowie).</summary>
    public static bool CanTarget(ItemConfig item, Health victim)
    {
        if (!NeedsTarget(item) || victim == null || victim.CurrentHP <= 0) return false;
        if (!victim.CompareTag("Enemy")) return false;
        return victim.GetComponent<UnitEffects>() != null;
    }

    // ==================================================================
    //  Życie komponentu
    // ==================================================================

    private void Awake()
    {
        originalTag = gameObject.tag;
        originalLayer = gameObject.layer;
    }

    private Health hooked;

    private void OnEnable()
    {
        hooked = GetComponent<Health>();
        if (hooked != null) hooked.OnDamaged += OnDamagedWhileAsleep;
    }

    private void OnDisable()
    {
        if (hooked != null) hooked.OnDamaged -= OnDamagedWhileAsleep;
        hooked = null;
    }

    /// <summary>Atak budzi uśpioną jednostkę (czekolada).</summary>
    private void OnDamagedWhileAsleep()
    {
        if (sleepRemaining <= 0f) return;
        sleepRemaining = 0f;
        WakeUp();
    }

    private void Update()
    {
        if (GameHistory.IsPaused) return;

        if (wakeVisualRemaining > 0f)
        {
            wakeVisualRemaining = Mathf.Max(0f, wakeVisualRemaining - Time.deltaTime);
            ActionMotion55.Pose(gameObject, "Player_Wake", Vector2Int.zero, 1f - wakeVisualRemaining / 2f);
            if (wakeVisualRemaining <= 0f)
            {
                ActionMotion55.Clear(gameObject);
                var h = GetComponent<Health>();
                if (!converted && (h == null || h.CurrentHP > 0)) SetAi(true);
            }
        }
        if (sleepRemaining > 0f)
        {
            sleepVisualTime += Time.deltaTime;
            ActionMotion55.Pose(gameObject, "Player_Sleep", Vector2Int.zero, sleepVisualTime / 2f);
            sleepRemaining -= Time.deltaTime;
            if (sleepRemaining <= 0f)
            {
                sleepRemaining = 0f;
                WakeUp();
            }
        }

        if (speedRemaining > 0f)
        {
            speedRemaining -= Time.deltaTime;
            if (speedRemaining <= 0f)
            {
                speedRemaining = 0f;
                RefreshTint();
            }
        }
    }

    public void OnUndoBeforeRestore() { }

    public void OnUndoRestored()
    {
        if (pendingTarget != null && !pendingTarget.gameObject.activeInHierarchy) pendingTarget = null;
        if (pendingTarget == null) pendingItem = null;

        // stan „wróg / nawrócony” dotyczy tylko jednostek, które na początku były wrogami
        if (originalTag != "Player") ApplyConvertedState(converted);
        RefreshTint();
    }

    // ==================================================================
    //  Przedmiot czekający na użycie (jednostka idzie do celu)
    // ==================================================================

    public void SetPendingItem(ItemConfig item, Transform target)
    {
        pendingItem = item;
        pendingTarget = target;
    }

    public void ClearPendingItem()
    {
        pendingItem = null;
        pendingTarget = null;
    }

    /// <summary>Nowy cel walki (inny niż ten, na którym miał zadziałać przedmiot) anuluje użycie przedmiotu.</summary>
    public void ClearPendingItemUnless(Transform target)
    {
        if (pendingTarget != target) ClearPendingItem();
    }

    /// <summary>
    /// Wołane z ataku (WeaponAttacks) w chwili, gdy jednostka dotarła do celu. True = przedmiot został użyty
    /// (zamiast zwykłego ciosu).
    /// </summary>
    public bool TryUsePendingItem(Health victim)
    {
        if (pendingItem == null || victim == null || victim.transform != pendingTarget) return false;

        var item = pendingItem;
        var inv = GetComponent<UnitInventory>();
        var target = victim.GetComponent<UnitEffects>();
        var melee = GetComponent<PlayerMeleeAttack>();
        ClearPendingItem();

        // cel przestał być wrogiem albo ktoś już zabrał nam przedmiot: nic się nie dzieje (i nie bijemy)
        bool stillHas = inv != null && inv.HasItem() && inv.CarriedItem == item;
        if (!stillHas || !CanTarget(item, victim))
        {
            if (melee != null) melee.StopCombat();
            return true;
        }

        string itemAction = item.itemType == ItemType.Chocolate ? "Item_Chocolate" :
            item.itemType == ItemType.GreenPaint ? "Item_Paint" : "Item_Solvent";
        var actionDriver = GetComponent<GridMoverAnimatorDriver>();
        if (actionDriver == null || !actionDriver.IsPlayingItemUse)
            ActionMotion55.Play(gameObject, itemAction, WeaponAttacks.Dir8(victim.transform.position - transform.position), 1.2f);
        switch (item.itemType)
        {
            case ItemType.Chocolate:
                target.Hibernate(item.durationSeconds > 0f ? item.durationSeconds : DefaultSeconds);
                break;
            case ItemType.GreenPaint:
                target.ConvertToPlayer(gameObject);
                break;
            case ItemType.Solvent:
                target.Dissolve();
                break;
        }

        inv.TryConsumeItem(1);          // przedmioty są jednorazowe
        if (melee != null) melee.StopCombat();
        return true;
    }

    // ==================================================================
    //  Eliksir szybkości (na sobie)
    // ==================================================================

    public bool UseSpeedElixir()
    {
        var inv = GetComponent<UnitInventory>();
        if (inv == null || !inv.HasItem() || inv.CarriedItem.itemType != ItemType.SpeedElixir) return false;
        var health = GetComponent<Health>();
        if (health != null && health.CurrentHP <= 0) return false;

        GameHistory.BeforeOrder(this);   // rozkaz gracza: zapis stanu dla „Cofnij”

        var item = inv.CarriedItem;
        ActionMotion55.Play(gameObject, "Item_Elixir", Vector2Int.zero, 1.5f, moving: true);
        speedRemaining = item.durationSeconds > 0f ? item.durationSeconds : DefaultSeconds;
        inv.TryConsumeItem(1);
        RefreshTint();
        ProtoFx.Burst(transform.position, new Color(1f, 0.9f, 0.3f), Color.white, 12, 1.6f, 0.1f, 0.5f, 2004);
        return true;
    }

    // ==================================================================
    //  Czekolada: sen
    // ==================================================================

    public void Hibernate(float seconds)
    {
        var health = GetComponent<Health>();
        if (health != null && health.CurrentHP <= 0) return;

        sleepVisualTime = 0f; wakeVisualRemaining = 0f;
        sleepRemaining = seconds;
        StopActivity();
        SetAi(false);
        RefreshTint();
        ProtoFx.Burst(transform.position, new Color(0.45f, 0.28f, 0.15f), new Color(0.85f, 0.65f, 0.45f), 10, 1.2f, 0.1f, 0.5f, 2004);
    }

    private void WakeUp()
    {
        var health = GetComponent<Health>();
        if (health != null && health.CurrentHP <= 0) return;
        wakeVisualRemaining = 2f;
        SetAi(false);
        RefreshTint();
    }

    // ==================================================================
    //  Rozpuszczalnik: śmierć
    // ==================================================================

    public void Dissolve()
    {
        var health = GetComponent<Health>();
        if (health == null || health.CurrentHP <= 0) return;
        sleepRemaining = 0f;
        UnitDeathHandler.Kill(health, DeathCause.Dissolve);
    }

    // ==================================================================
    //  Pomarańczowa farba: przejście na stronę żołnierzy
    // ==================================================================

    /// <param name="template">Żołnierz, który użył farby – z niego kopiujemy ustawienia sterowania.</param>
    public void ConvertToPlayer(GameObject template)
    {
        var health = GetComponent<Health>();
        if (converted || template == null || (health != null && health.CurrentHP <= 0)) return;

        sleepRemaining = 0f;
        converted = true;
        convertedLayer = template.layer;

        AddPlayerComponents(template);
        ApplyConvertedState(true);
        StopActivity();
        RefreshTint();
        ProtoFx.Burst(transform.position, new Color(1f, 0.50f, 0.10f), new Color(1f, 0.79f, 0.38f), 16, 1.6f, 0.11f, 0.6f, 2004);
    }

    /// <summary>Dodaje wrogowi komponenty żołnierza (zaznaczanie, rozkazy, walka). Ustawienia kopiujemy od żołnierza z farbą.</summary>
    private void AddPlayerComponents(GameObject template)
    {
        var inv = GetComponent<UnitInventory>();
        if (inv != null) inv.CanPickupItems = true;
        if (inv != null && GetComponent<QuestCarrier>() == null && GetComponent<GridMover>() != null)
            gameObject.AddComponent<QuestCarrier>();

        // zaznaczanie (kółko wokół jednostki)
        var sel = GetComponent<SelectableHighlight>();
        if (sel == null) sel = gameObject.AddComponent<SelectableHighlight>();
        var selT = template.GetComponent<SelectableHighlight>();
        if (selT != null)
        {
            sel.selectionRingPrefab = selT.selectionRingPrefab;
            sel.tileSize = selT.tileSize;
        }

        // walka gracza
        var melee = GetComponent<PlayerMeleeAttack>();
        if (melee == null) melee = gameObject.AddComponent<PlayerMeleeAttack>();
        var melT = template.GetComponent<PlayerMeleeAttack>();
        if (melT != null)
        {
            melee.damage = melT.damage;
            melee.cooldown = melT.cooldown;
            melee.attackRange = melT.attackRange;
            melee.reChaseDistance = melT.reChaseDistance;
            melee.enemyLayers = melT.enemyLayers;
            melee.hitReactionDelay = melT.hitReactionDelay;
        }
        melee.gridMover = GetComponent<GridMover>();
        var bar = GetComponentInChildren<CooldownBar>(true);
        var barField = typeof(PlayerMeleeAttack).GetField("cooldownBar", BindingFlags.NonPublic | BindingFlags.Instance);
        if (barField != null && bar != null) barField.SetValue(melee, bar);

        // rozkazy gracza (PPM, plecak, kilof itd. – ClickToMove2D dodaje resztę sam)
        if (GetComponent<ClickToMove2D>() == null) gameObject.AddComponent<ClickToMove2D>();
    }

    /// <summary>
    /// Ustawia (idempotentnie) stan „żołnierz / wróg”: tag, warstwa, które komponenty działają.
    /// Wołane przy zmianie oraz po „Cofnij” / „Ponów”.
    /// </summary>
    private void ApplyConvertedState(bool on)
    {
        var healthBarClick = GetComponent<ShowHealthBarOnClick>();
        if (healthBarClick != null) healthBarClick.enabled = !on;

        var sel = GetComponent<SelectableHighlight>();
        var melee = GetComponent<PlayerMeleeAttack>();
        var click = GetComponent<ClickToMove2D>();
        var popup = GetComponent<UnitBackpackPopup>();

        if (on)
        {
            gameObject.tag = "Player";
            gameObject.layer = convertedLayer;
            SetAi(false);
            if (sel != null) sel.enabled = true;
            if (melee != null) melee.enabled = true;
            if (click != null) click.enabled = true;
            if (popup != null) popup.enabled = true;
        }
        else
        {
            if (sel != null && sel.IsSelected) sel.SetSelected(false);
            if (click != null) click.enabled = false;
            if (melee != null) melee.enabled = false;
            if (popup != null) popup.enabled = false;
            if (sel != null) sel.enabled = false;

            if (!string.IsNullOrEmpty(originalTag)) gameObject.tag = originalTag;
            gameObject.layer = originalLayer;

            var health = GetComponent<Health>();
            SetAi(!IsAsleep && (health == null || health.CurrentHP > 0));
        }
    }

    // ==================================================================
    //  Pomocnicze
    // ==================================================================

    private void StopActivity()
    {
        var mover = GetComponent<GridMover>();
        if (mover != null)
        {
            mover.StopMoving();
            mover.ClearQueuedCommands();
        }
        var melee = GetComponent<PlayerMeleeAttack>();
        if (melee != null && melee.isActiveAndEnabled) melee.StopCombat();
    }

    /// <summary>Włącza / wyłącza zachowanie wroga (skrypt EnemyAI).</summary>
    private void SetAi(bool on)
    {
        foreach (var b in GetComponents<Behaviour>())
            if (b is EnemyAI) b.enabled = on;
    }

    /// <summary>Barwa postaci: pomarańczowa po farbie, niebieskawa podczas snu, żółtawa po eliksirze.</summary>
    private void RefreshTint()
    {
        if (body == null) body = DeathAnimations.FindBodyRenderer(gameObject);
        if (body == null) return;
        if (!baseColorKnown) { baseColor = body.color; baseColorKnown = true; }

        Color t = Color.white;
        if (converted) t *= new Color(1f, 0.69f, 0.40f);
        if (sleepRemaining > 0f) t *= new Color(0.65f, 0.75f, 1f);
        if (speedRemaining > 0f) t *= new Color(1f, 0.9f, 0.45f);

        body.color = new Color(baseColor.r * t.r, baseColor.g * t.g, baseColor.b * t.b, baseColor.a);
    }

    // „Zzz” nad śpiącą jednostką (prototyp rysowany przez OnGUI)
    private void OnGUI()
    {
        if (sleepRemaining <= 0f || Event.current.type != EventType.Repaint) return;
        var cam = Camera.main;
        if (cam == null) return;
        var health = GetComponent<Health>();
        if (health != null && health.CurrentHP <= 0) return;

        Vector3 sp = cam.WorldToScreenPoint(transform.position + Vector3.up * 0.9f);
        if (sp.z < 0f || sp.x > cam.pixelRect.xMax) return;

        float tilePixels = Mathf.Abs(cam.WorldToScreenPoint(transform.position + Vector3.right).x -
                                     cam.WorldToScreenPoint(transform.position).x);
        if (style == null)
            style = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
        style.fontSize = Mathf.RoundToInt(Mathf.Clamp(tilePixels * 0.4f, 14f, 48f));

        float bob = Mathf.Sin(Time.unscaledTime * 3f) * tilePixels * 0.06f;
        var r = new Rect(sp.x - 60f, Screen.height - sp.y - 20f - bob, 120f, 40f);
        Color old = GUI.color;
        GUI.color = Color.black;
        GUI.Label(new Rect(r.x + 1.5f, r.y + 1.5f, r.width, r.height), "Zzz", style);
        GUI.color = new Color(0.8f, 0.9f, 1f);
        GUI.Label(r, "Zzz", style);
        GUI.color = old;
    }
}
