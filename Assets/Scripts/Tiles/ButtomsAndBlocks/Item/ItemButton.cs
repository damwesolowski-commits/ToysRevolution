using UnityEngine;

/// <summary>
/// PRZYCISK Z WYMAGANYM PRZEDMIOTEM (wg GDD).
///  - Wejście na przycisk samo go nie klika: przycisk ugina się pod jednostką, ale wraca, gdy z niego zejdzie.
///  - Kliknięcie następuje, gdy na przycisku stoi żołnierz (nie wróg) z wymaganą bronią albo przyborem.
///    Liczy się też przedmiot przydzielony z plecaka wspólnego żołnierzowi, który już stoi na przycisku.
///  - Kliknięty przycisk zostaje wciśnięty do końca etapu i nie da się go kliknąć ponownie.
///  - Gdy kliknięte są WSZYSTKIE przyciski na przedmiot z tym samym Group ID, przełączają się klocki ItemBlock
///    z tym Group ID (wysunięte się chowają, schowane się wysuwają). Efekt działa tylko raz.
///  - Przedmiot nie jest zużywany.
/// Ikona wymaganego przedmiotu rysuje się sama na przycisku (obiekt podrzędny „RequiredIcon”).
/// </summary>
[RequireComponent(typeof(SpriteRenderer))]
[RequireComponent(typeof(AudioSource))]
public class ItemButton : ButtonBase
{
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
    [Tooltip("Przyciemnienie ikony po kliknięciu (1 = bez zmian).")]
    [Range(0.2f, 1f)] public float iconClickedBrightness = 0.6f;

    [Header("Dźwięk kliknięcia (warunek spełniony)")]
    public AudioClip clickSound;

    private bool isClicked;     // kliknięty na stałe
    private bool effectDone;    // efekt grupy już uruchomiony

    public bool IsClicked => isClicked;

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
        if (requiredWeapon == null && requiredItem == null)
            Debug.LogWarning("[ItemButton] " + name + ": nie ustawiono wymaganego przedmiotu – przycisku nie da się kliknąć.", this);
        RefreshIcon();
    }

    protected override void OnPressed(GameObject unit)
    {
        TryClick(unit);
    }

    protected override void OnReleased(GameObject unit)
    {
        // przycisk niekliknięty wraca (robi to ButtonBase), kliknięty zostaje wciśnięty (suppressRelease)
    }

    private void LateUpdate()
    {
        if (!isClicked)
        {
            // żołnierz stoi już na przycisku i właśnie dostał wymagany przedmiot (np. z plecaka wspólnego)
            var occ = Occupants;
            for (int i = 0; i < occ.Count; i++)
                if (TryClick(occ[i])) break;
        }
        UpdateIconPose();
    }

    /// <summary>Czy ta jednostka może kliknąć przycisk (żołnierz z wymaganym przedmiotem).</summary>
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

    private bool TryClick(GameObject unit)
    {
        if (isClicked || !Satisfies(unit)) return false;

        isClicked = true;
        suppressRelease = true;      // zostaje wciśnięty po zejściu jednostki
        SetPressedVisuals(true);
        PlaySound(clickSound);
        TryFireGroup();
        return true;
    }

    /// <summary>Wszystkie przyciski grupy kliknięte → jednorazowo przełącz klocki grupy.</summary>
    private void TryFireGroup()
    {
        var all = FindObjectsByType<ItemButton>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (var b in all)
        {
            if (b == null || b.groupId != groupId) continue;
            if (!b.isClicked || b.effectDone) return;
        }
        foreach (var b in all)
            if (b != null && b.groupId == groupId) b.effectDone = true;

        int toggled = 0;
        foreach (var block in FindObjectsByType<ItemBlock>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (block == null || block.groupId != groupId) continue;
            block.SetState(!block.IsExtended);
            toggled++;
        }
        if (toggled == 0)
            Debug.LogWarning("[ItemButton] Grupa " + groupId + " kliknięta, ale nie ma klocków ItemBlock z tym Group ID.", this);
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
        bool down = spriteRenderer != null && pressedSprite != null && spriteRenderer.sprite == pressedSprite;
        Vector2 o = down ? iconPressedOffset : iconOffset;
        var t = iconRenderer.transform;
        var want = new Vector3(o.x, o.y, t.localPosition.z);
        if (t.localPosition != want) t.localPosition = want;
        float k = isClicked ? iconClickedBrightness : 1f;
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
