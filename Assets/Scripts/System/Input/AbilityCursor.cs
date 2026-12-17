using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Kursor zdolności: gdy kursor myszy jest nad polem, na którym zaznaczony żołnierz może użyć zdolności
/// swojej broni (rozbić przeszkodę kilofem, zbudować mur), zamiast zwykłego kursora widać ikonę tej broni.
/// Ikona ma 50% wielkości pola. Tworzy się sam po starcie sceny, nie wymaga zmian w scenie.
/// </summary>
public class AbilityCursor : MonoBehaviour
{
    [Tooltip("Wielkość ikony względem pola (0.5 = 50%)")]
    [SerializeField, Range(0.1f, 1f)] private float iconScale = 0.5f;

    /// <summary>True, gdy kursor jest nad polem, na którym można użyć zdolności broni (czyta to TileCursorController).</summary>
    public static bool AbilityAvailable { get; private set; }

    [Header("Kołysanie ikony")]
    [Tooltip("Maksymalny kąt wychylenia w prawo i w lewo (stopnie)")]
    [SerializeField] private float wiggleAngle = 15f;
    [Tooltip("Ile pełnych kołysań na sekundę")]
    [SerializeField] private float wiggleSpeed = 1.5f;

    // true, gdy w trybie celowania kursor jest nad polem w zasięgu / z poprawnym celem
    private bool targetingInRange;

    private RectTransform iconRect;
    private Image iconImage;
    private bool systemCursorHidden;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Create()
    {
        if (FindFirstObjectByType<AbilityCursor>() != null) return;

        var go = new GameObject("AbilityCursor");
        DontDestroyOnLoad(go);
        go.AddComponent<AbilityCursor>();
    }

    private void Awake()
    {
        var canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32000; // nad całym interfejsem

        var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
        iconGo.transform.SetParent(transform, false);

        iconRect = iconGo.GetComponent<RectTransform>();
        iconRect.anchorMin = Vector2.zero;
        iconRect.anchorMax = Vector2.zero;
        iconRect.pivot = new Vector2(0.5f, 0.5f);

        iconImage = iconGo.GetComponent<Image>();
        iconImage.raycastTarget = false;
        iconImage.preserveAspect = true;
        iconImage.enabled = false;
    }

    private void OnDisable() { AbilityAvailable = false; SetSystemCursorHidden(false); }
    private void OnDestroy() { AbilityAvailable = false; SetSystemCursorHidden(false); }

    private void Update()
    {
        Sprite icon = FindIconUnderMouse(out float pixelsPerUnit);

        bool targeting = TntCarrier.TargetingCarrier != null || RangedShooter.TargetingShooter != null;
        AbilityAvailable = icon != null && (!targeting || targetingInRange);

        if (icon == null)
        {
            iconImage.enabled = false;
            SetSystemCursorHidden(false);
            return;
        }

        iconImage.sprite = icon;
        iconRect.sizeDelta = (Vector2)icon.bounds.size * pixelsPerUnit * iconScale;
        iconRect.position = Input.mousePosition;
        // kołysanie tylko tam, gdzie zdolności można użyć; poza tym ikona stoi
        iconRect.localRotation = AbilityAvailable
            ? Quaternion.Euler(0f, 0f, Mathf.Sin(Time.unscaledTime * wiggleSpeed * Mathf.PI * 2f) * wiggleAngle)
            : Quaternion.identity;
        iconImage.enabled = true;
        SetSystemCursorHidden(true);
    }

    /// <summary>Ikona broni pierwszego zaznaczonego żołnierza, który może użyć zdolności na polu pod kursorem.</summary>
    private Sprite FindIconUnderMouse(out float pixelsPerUnit)
    {
        pixelsPerUnit = 0f;

        var selection = SelectionManager.Instance;
        var tl = TileLogicManager.Instance;
        var cam = Camera.main;
        if (selection == null || tl == null || tl.groundTilemap == null || cam == null)
            return null;

        Vector3 world = cam.ScreenToWorldPoint(Input.mousePosition);
        world.z = 0f;

        Sprite found = null;

        // 🧨 celowanie beczką TNT: kursor = beczka na każdym polu
        if (TntCarrier.TargetingCarrier != null)
        {
            found = TntCarrier.TargetingCarrier.TargetingIcon;
            targetingInRange = true;
        }
        // 🎯 celowanie bronią dystansową: kursor = ikona broni na polach w zasięgu
        else if (RangedShooter.TargetingShooter != null)
        {
            var rs = RangedShooter.TargetingShooter;
            var mouseCell = (Vector2Int)tl.groundTilemap.WorldToCell(world);
            // w trybie celowania ikona jest widoczna i kołysze się zawsze; pierścień zmienia kolor tylko na właściwym polu
            found = rs.TargetingIcon;
            targetingInRange = rs.IsInRange(mouseCell);
        }

        // nie podczas przeciągania ramki zaznaczenia i nie nad interfejsem
        if (found == null && selection.IsDragging()) return null;
        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return null;
        if (GameHud.IsPointerOverUi()) return null;

        if (found == null)
        foreach (var sel in selection.GetSelectedUnits())
        {
            if (sel == null) continue;

            var inv = sel.GetComponent<UnitInventory>();
            var icon = inv != null && inv.EquippedWeapon != null ? inv.EquippedWeapon.icon : null;
            if (icon == null) continue;

            var pickaxe = sel.GetComponent<PickaxeBreaker>();
            var builder = sel.GetComponent<BuilderBuilder>();
            var cook = sel.GetComponent<CookSummoner>();

            if ((pickaxe != null && pickaxe.CanUseAt(world)) ||
                (builder != null && builder.CanUseAt(world)) ||
                (cook != null && cook.CanUseAt(world)))
            {
                found = icon;
                break;
            }
        }

        if (found == null) return null;

        // ile pikseli ekranu ma jedna jednostka świata (ikona ma być proporcjonalna do pola, także przy zoomie)
        Vector2 cell = tl.groundTilemap.layoutGrid.cellSize;
        Vector3 c = tl.groundTilemap.GetCellCenterWorld(tl.groundTilemap.WorldToCell(world));
        float cellPixels = Vector2.Distance(cam.WorldToScreenPoint(c), cam.WorldToScreenPoint(c + new Vector3(cell.x, 0f, 0f)));
        pixelsPerUnit = cellPixels / Mathf.Max(0.0001f, cell.x);

        return found;
    }

    private void SetSystemCursorHidden(bool hidden)
    {
        if (systemCursorHidden == hidden) return;
        systemCursorHidden = hidden;
        Cursor.visible = !hidden;
    }
}
