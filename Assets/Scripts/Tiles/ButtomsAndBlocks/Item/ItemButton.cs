using UnityEngine;

/// <summary>
/// PRZYCISK Z WYMAGANYM PRZEDMIOTEM.
///  - Przycisk jest wciśnięty, dopóki ktoś na nim stoi:
///      czerwony (pressedWrongSprite) – stoi jednostka bez wymaganego przedmiotu,
///      zielony (pressedSprite) – stoi żołnierz (nie wróg) z wymaganą bronią albo przyborem.
///    Po zejściu przycisk wraca. Liczy się też przedmiot przydzielony z plecaka wspólnego żołnierzowi,
///    który już stoi na przycisku.
///  - Gdy WSZYSTKIE przyciski na przedmiot z tym samym Group ID są zielone W TEJ SAMEJ CHWILI, klocki ItemBlock
///    z tym Group ID przełączają się (wysunięte chowają się, schowane wysuwają). Efekt działa tylko raz:
///    potem przyciski grupy zostają zielone na stałe.
///    (Zmiana względem GDD z 17.12.2026: w GDD kliknięty przycisk zostawał wciśnięty od razu.)
///  - Przedmiot nie jest zużywany.
/// Ikona wymaganego przedmiotu rysuje się sama na przycisku (obiekt podrzędny „RequiredIcon”).
/// </summary>
[RequireComponent(typeof(SpriteRenderer))]
[RequireComponent(typeof(AudioSource))]
public class ItemButton : ButtonBase
{
    [Header("Wygląd wciśnięcia ze złym przedmiotem")]
    [Tooltip("Przycisk wciśnięty przez jednostkę bez wymaganego przedmiotu (czerwony). " +
             "„Pressed Sprite” wyżej = wciśnięty właściwym przedmiotem (zielony).")]
    public Sprite pressedWrongSprite;

    [Header("Wymagany przedmiot (ustaw JEDNO z dwóch)")]
    [Tooltip("Broń, którą musi mieć żołnierz (np. Pickaxe, Dynamite).")]
    public WeaponConfig requiredWeapon;
    [Tooltip("Przybór, który musi mieć żołnierz (np. Chocolate).")]
    public ItemConfig requiredItem;

    [Header("Ikona na przycisku")]
    [Tooltip("Obraz ikony; prefab ma go jako obiekt podrzędny „RequiredIcon”.")]
    public SpriteRenderer iconRenderer;
    [Tooltip("Rozmiar ikony w polach (1 = całe pole).")]
    [Range(0.2f, 1f)] public float iconSize = 0.55f;
    [Tooltip("Przesunięcie ikony, gdy przycisk nie jest wciśnięty.")]
    public Vector2 iconOffset = new Vector2(0f, 0.05f);
    [Tooltip("Przesunięcie ikony, gdy przycisk jest wciśnięty.")]
    public Vector2 iconPressedOffset = new Vector2(0f, -0.02f);
    [Tooltip("Przyciemnienie ikony po uruchomieniu efektu grupy (1 = bez zmian).")]
    [Range(0.2f, 1f)] public float iconClickedBrightness = 0.6f;

    [Header("Dźwięk właściwego wciśnięcia (zielony)")]
    public AudioClip clickSound;

    [UndoIgnore] private GreenButtonMotion motion;

    private bool isClicked;     // teraz wciśnięty właściwym przedmiotem (zielony)
    private bool effectDone;    // efekt grupy uruchomiony – przycisk zostaje zielony na stałe

    /// <summary>Wciśnięty właściwym przedmiotem (teraz albo na stałe po uruchomieniu efektu).</summary>
    public bool IsClicked => isClicked || effectDone;

    /// <summary>Ikona wymaganego przedmiotu.</summary>
    public Sprite RequiredIcon
    {
        get
        {
            if (requiredWeapon != null) return requiredWeapon.icon;
            if (requiredItem != null) return requiredItem.icon;
            return null;
        }
    }

    protected override void Awake()
    {
        base.Awake();
        motion = GetComponent<GreenButtonMotion>();
        suppressRelease = true;   // wygląd i puszczanie przycisku prowadzi ten skrypt, nie ButtonBase
        if (requiredWeapon == null && requiredItem == null)
            Debug.LogWarning("[ItemButton] " + name + ": nie ustawiono wymaganego przedmiotu – przycisku nie da się wcisnąć właściwie.", this);
        RefreshIcon();
    }

    protected override void OnPressed(GameObject unit)
    {
        UpdateState();   // od razu, bez czekania na koniec klatki
    }

    protected override void OnReleased(GameObject unit) { }

    private void LateUpdate()
    {
        UpdateState();
        if (motion == null || !motion.isActiveAndEnabled) UpdateIconPose();
    }

    /// <summary>Wylicza stan przycisku z jednostek, które na nim stoją, i ustawia wygląd.</summary>
    private void UpdateState()
    {
        suppressRelease = true;
        if (spriteRenderer == null) return;

        if (effectDone)
        {
            SetSprite(pressedSprite);
            return;
        }

        bool occupied = IsOccupied();
        bool right = IsSatisfiedNow();

        if (right && !isClicked)
        {
            isClicked = true;
            SetSprite(pressedSprite);
            PlaySound(clickSound);
            TryFireGroup();
            return;
        }
        if (!right && isClicked) isClicked = false;

        Sprite want = right ? pressedSprite
                    : occupied ? (pressedWrongSprite != null ? pressedWrongSprite : pressedSprite)
                    : idleSprite;
        if (want != null && spriteRenderer.sprite != want)
        {
            if (want == idleSprite) PlaySound(releaseSound);
            spriteRenderer.sprite = want;
        }
    }

    private void SetSprite(Sprite s)
    {
        if (s != null && spriteRenderer != null && spriteRenderer.sprite != s) spriteRenderer.sprite = s;
    }

    private bool IsOccupied()
    {
        var occ = Occupants;
        for (int i = 0; i < occ.Count; i++)
            if (occ[i] != null && occ[i].activeInHierarchy) return true;
        return false;
    }

    /// <summary>Czy teraz stoi na nim żołnierz z wymaganym przedmiotem.</summary>
    public bool IsSatisfiedNow()
    {
        var occ = Occupants;
        for (int i = 0; i < occ.Count; i++)
            if (Satisfies(occ[i])) return true;
        return false;
    }

    /// <summary>Czy ta jednostka wciska przycisk właściwie (żołnierz z wymaganym przedmiotem).</summary>
    public bool Satisfies(GameObject unit)
    {
        if (unit == null || !unit.activeInHierarchy) return false;
        if (unit.CompareTag("Enemy")) return false;

        var inv = unit.GetComponent<UnitInventory>();
        if (inv == null) return false;

        var hp = unit.GetComponent<Health>();
        if (hp != null && hp.CurrentHP <= 0) return false;

        if (requiredWeapon != null)
            return SameConfig(inv.EquippedWeapon, requiredWeapon);
        if (requiredItem != null)
            return inv.HasItem() && SameConfig(inv.CarriedItem, requiredItem);
        return false;
    }

    private static bool SameConfig(ScriptableObject have, ScriptableObject need)
    {
        if (have == null || need == null) return false;
        if (have == need) return true;
        // ta sama broń z innej kopii zasobu: porównujemy identyfikator
        string a = have is WeaponConfig wa ? wa.id : have is ItemConfig ia ? ia.id : null;
        string b = need is WeaponConfig wb ? wb.id : need is ItemConfig ib ? ib.id : null;
        return !string.IsNullOrEmpty(a) && a == b;
    }

    /// <summary>Wszystkie przyciski grupy wciśnięte właściwie W TEJ CHWILI → jednorazowo przełącz klocki grupy.</summary>
    private void TryFireGroup()
    {
        var all = FindObjectsByType<ItemButton>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (var b in all)
        {
            if (b == null || b.groupId != groupId) continue;
            if (b.effectDone) return;                       // grupa już uruchomiona
            if (b != this && !b.IsSatisfiedNow()) return;   // ktoś z grupy nie stoi właściwie
        }
        foreach (var b in all)
        {
            if (b == null || b.groupId != groupId) continue;
            b.effectDone = true;
            b.isClicked = true;
            b.SetSprite(b.pressedSprite);
        }

        int toggled = 0;
        foreach (var block in FindObjectsByType<ItemBlock>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (block == null || block.groupId != groupId) continue;
            block.SetState(!block.IsExtended);
            toggled++;
        }
        if (toggled == 0)
            Debug.LogWarning("[ItemButton] Grupa " + groupId + " wciśnięta, ale nie ma klocków ItemBlock z tym Group ID.", this);
    }

    // ---------------- ikona ----------------

    /// <summary>Ustawia obrazek i rozmiar ikony wymaganego przedmiotu.</summary>
    public void RefreshIcon()
    {
        if (iconRenderer == null) return;
        var s = RequiredIcon;
        iconRenderer.sprite = s;
        if (s != null)
        {
            Vector3 size = s.bounds.size;
            float m = Mathf.Max(size.x, size.y);
            if (m > 0.0001f) iconRenderer.transform.localScale = Vector3.one * (iconSize / m);
        }
        UpdateIconPose();
    }

    private void UpdateIconPose()
    {
        if (iconRenderer == null) return;
        bool down = spriteRenderer != null && spriteRenderer.sprite != null &&
                    (spriteRenderer.sprite == pressedSprite || spriteRenderer.sprite == pressedWrongSprite);
        SetIconDepth(down ? 1f : 0f);
    }

    internal void RestoreIconDepth() => UpdateIconPose();

    internal void SetIconDepth(float depth)
    {
        if (iconRenderer == null) return;
        Vector2 o = Vector2.Lerp(iconOffset, iconPressedOffset, depth);
        var t = iconRenderer.transform;
        var want = new Vector3(o.x, o.y, t.localPosition.z);
        if (t.localPosition != want) t.localPosition = want;
        float k = effectDone ? iconClickedBrightness : 1f;
        var c = new Color(k, k, k, 1f);
        if (iconRenderer.color != c) iconRenderer.color = c;
    }

#if UNITY_EDITOR
    private void OnValidate()
    {
        if (requiredWeapon != null && requiredItem != null)
            Debug.LogWarning("[ItemButton] " + name + ": ustawiono i broń, i przybór – liczy się tylko broń.", this);
        if (spriteRenderer == null) spriteRenderer = GetComponent<SpriteRenderer>();
        if (Application.isPlaying) return;
        if (spriteRenderer != null && idleSprite != null) spriteRenderer.sprite = idleSprite;
        RefreshIcon();
    }
#endif
}
