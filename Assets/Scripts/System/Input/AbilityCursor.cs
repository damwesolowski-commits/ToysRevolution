using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Kursor zdolności i kursory kontekstowe (wg GDD). Gdy zaznaczony jest żołnierz, kursor nad polem pokazuje,
/// co się stanie po kliknięciu:
///  - zdolność broni (kilof, budowa muru, kucharz): kołysząca się ikona broni, pierścień pomarańczowy,
///  - dziura (Budowniczy zakopuje / odkopuje): kołysząca się łopata,
///  - wróg: pierścień czerwony (atak),
///  - skrzynia: strzałka delikatnie poruszająca się w kierunku, w którym zostanie popchnięta
///    (tylko prosto: gdy żołnierz stoi po skosie od skrzyni, strzałki nie ma),
///  - pole, na które nie da się wejść (mur, skała, wysunięty klocek, poza mapą): przekreślone kółko.
///    Lód, kolce, woda, pola zabijające i pola do budowy nie są zakazane.
/// Ikona ma 50% wielkości pola. Tworzy się sam po starcie sceny, nie wymaga zmian w scenie.
/// Obrazki łopaty, strzałki i zakazu są prototypami z kodu; docelowe wystarczy położyć jako sprite'y
/// w Assets/Resources/Cursors/ o nazwach Shovel, PushArrow, Forbidden (strzałka skierowana w prawo).
/// </summary>
public class AbilityCursor : MonoBehaviour
{
    [Tooltip("Wielkość ikony względem pola (0.5 = 50%)")]
    [SerializeField, Range(0.1f, 1f)] private float iconScale = 0.5f;

    /// <summary>True, gdy kursor jest nad polem, na którym można użyć zdolności broni (czyta to TileCursorController).</summary>
    public static bool AbilityAvailable { get; private set; }

    public enum Kind { None, Move, Ability, Attack, Push, Forbidden }

    /// <summary>Co oznacza teraz kursor nad mapą (czyta to TileCursorController, żeby pokolorować pierścień).</summary>
    public static Kind Current { get; private set; }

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

    private void OnDisable() { AbilityAvailable = false; Current = Kind.None; SetSystemCursorHidden(false); }
    private void OnDestroy() { AbilityAvailable = false; Current = Kind.None; SetSystemCursorHidden(false); }

    // wynik sprawdzania pola pod kursorem (poza zdolnościami)
    private Vector2Int pushDir;

    [Tooltip("Wielkość znaku zakazu w punktach ekranu (jak zwykły kursor myszy)")]
    [SerializeField] private float forbiddenCursorPoints = 9f;
    private float ForbiddenCursorPoints => forbiddenCursorPoints;

    private void Update()
    {
        Sprite icon = FindIconUnderMouse(out float pixelsPerUnit);

        bool targeting = TntCarrier.TargetingCarrier != null || RangedShooter.TargetingShooter != null;
        AbilityAvailable = icon != null && (!targeting || targetingInRange);

        if (icon != null)
        {
            Current = AbilityAvailable ? Kind.Ability : Kind.None;
            iconImage.sprite = icon;
            iconRect.sizeDelta = (Vector2)icon.bounds.size * pixelsPerUnit * iconScale;
            iconRect.position = Input.mousePosition;
            // kołysanie tylko tam, gdzie zdolności można użyć; poza tym ikona stoi
            iconRect.localRotation = AbilityAvailable
                ? Quaternion.Euler(0f, 0f, Mathf.Sin(Time.unscaledTime * wiggleSpeed * Mathf.PI * 2f) * wiggleAngle)
                : Quaternion.identity;
            iconImage.enabled = true;
            SetSystemCursorHidden(true);
            return;
        }

        // kursory kontekstowe: atak, skrzynia, pole zakazane
        Current = FindContextUnderMouse(out pixelsPerUnit);
        Sprite ctx = Current == Kind.Push ? CursorSprites.PushArrow
                   : Current == Kind.Forbidden ? CursorSprites.Forbidden
                   : null;
        if (ctx == null)
        {
            iconImage.enabled = false;
            SetSystemCursorHidden(false);
            return;
        }

        iconImage.sprite = ctx;
        if (Current == Kind.Forbidden)
        {
            // zakaz: wielkości zwykłego kursora myszy (stała wielkość na ekranie, niezależnie od przybliżenia)
            float px = ForbiddenCursorPoints * (Screen.dpi >= 144f ? 2f : 1f);
            iconRect.sizeDelta = new Vector2(px, px);
        }
        else
        {
            iconRect.sizeDelta = (Vector2)ctx.bounds.size * pixelsPerUnit * iconScale;
        }
        Vector2 pos = Input.mousePosition;
        if (Current == Kind.Push)
        {
            // strzałka delikatnie „pulsuje” w kierunku pchnięcia
            float ang = Mathf.Atan2(pushDir.y, pushDir.x) * Mathf.Rad2Deg;
            iconRect.localRotation = Quaternion.Euler(0f, 0f, ang);
            float k = Mathf.Sin(Time.unscaledTime * Mathf.PI * 1.6f);
            pos += (Vector2)pushDir * (k * pixelsPerUnit * 0.04f);
        }
        else
        {
            iconRect.localRotation = Quaternion.identity;
        }
        iconRect.position = pos;
        iconImage.enabled = true;
        SetSystemCursorHidden(true);
    }

    /// <summary>
    /// Pole pod kursorem bez zdolności: wróg = atak, skrzynia = pchnięcie, mur/skała/poza mapą = zakaz.
    /// Tylko gdy zaznaczony jest żołnierz i kursor jest nad mapą.
    /// </summary>
    private Kind FindContextUnderMouse(out float pixelsPerUnit)
    {
        pixelsPerUnit = 0f;
        var selection = SelectionManager.Instance;
        var tl = TileLogicManager.Instance;
        var cam = Camera.main;
        if (selection == null || tl == null || tl.groundTilemap == null || cam == null) return Kind.None;
        if (!selection.HasSelectedUnits() || selection.IsDragging()) return Kind.None;
        if (TntCarrier.TargetingCarrier != null || RangedShooter.TargetingShooter != null) return Kind.None;
        if (GameHud.IsPointerOverUi() || GameHud.BlocksWorldInput) return Kind.None;
        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return Kind.None;

        Vector3 world = cam.ScreenToWorldPoint(Input.mousePosition);
        world.z = 0f;
        Vector3Int cell3 = tl.groundTilemap.WorldToCell(world);
        Vector2Int cell = (Vector2Int)cell3;
        pixelsPerUnit = PixelsPerUnit(tl, cam, world);

        // wróg (żywy) na polu → atak
        var occ = GridMover.GetOccupantOrReserver(cell);
        if (occ != null && occ.isActiveAndEnabled && occ.CompareTag("Enemy"))
        {
            var hp = occ.GetComponent<Health>();
            if (hp == null || hp.CurrentHP > 0) return Kind.Attack;
        }

        // skrzynia → pchnięcie w kierunku od najbliższego zaznaczonego żołnierza
        if (occ != null && occ.moverType == GridMover.GridMoverType.Chest)
        {
            GridMover nearest = null;
            float best = float.MaxValue;
            foreach (var sel in selection.GetSelectedUnits())
            {
                if (sel == null) continue;
                var gm = sel.GetComponent<GridMover>();
                if (gm == null) continue;
                float d = (gm.GetCurrentTile() - cell).sqrMagnitude;
                if (d < best) { best = d; nearest = gm; }
            }
            if (nearest != null && best > 0f)
            {
                Vector2Int diff = cell - nearest.GetCurrentTile();
                int ax = Mathf.Abs(diff.x), ay = Mathf.Abs(diff.y);
                if (ax == ay) return Kind.None;          // dokładnie po skosie – bez strzałki
                pushDir = ax > ay ? new Vector2Int(System.Math.Sign(diff.x), 0)
                                  : new Vector2Int(0, System.Math.Sign(diff.y));

                // strzałka tylko wtedy, gdy skrzynię da się teraz pchnąć w tę stronę
                Vector2Int behind = cell + pushDir;
                if (tl.gridData == null || tl.gridData.GetCell(behind) == null) return Kind.None;   // poza mapą
                var boxCell = tl.groundTilemap.WorldToCell(occ.transform.position);
                return tl.TryPushBox(boxCell, pushDir) ? Kind.Push : Kind.None;
            }
            return Kind.None;
        }

        // pole, na które nikt nie wejdzie: poza mapą (brak pola w danych siatki), mur, skała, wysunięty klocek.
        // Dane siatki czytamy bez tworzenia nowych wpisów (GetCellDataAt dopisałby puste pola poza mapą).
        return IsForbiddenCell(cell) ? Kind.Forbidden : Kind.Move;
    }

    /// <summary>
    /// Pole ze znakiem zakazu: poza mapą, mur, skała, wysunięty klocek. Ta sama reguła decyduje,
    /// czy żołnierz odmawia głosem po kliknięciu (ClickToMove2D → UnitVoice).
    /// </summary>
    public static bool IsForbiddenCell(Vector2Int cell)
    {
        var tl = TileLogicManager.Instance;
        if (tl == null) return false;
        var cell3 = (Vector3Int)cell;
        if (tl.gridData == null || tl.gridData.GetCell(cell) == null) return true;
        if (HasTile(tl.obstaclesHardTilemap, cell3) || HasTile(tl.obstaclesHardDebugTilemap, cell3) ||
            HasTile(tl.obstaclesSoftTilemap, cell3) || HasTile(tl.obstaclesSoftDebugTilemap, cell3))
            return true;
        return ColorBlock.IsDeadlyBlockAt(cell);
    }

    private static bool HasTile(UnityEngine.Tilemaps.Tilemap map, Vector3Int cell)
    {
        return map != null && map.GetTile(cell) != null;
    }

    private static float PixelsPerUnit(TileLogicManager tl, Camera cam, Vector3 world)
    {
        Vector2 cell = tl.groundTilemap.layoutGrid.cellSize;
        Vector3 c = tl.groundTilemap.GetCellCenterWorld(tl.groundTilemap.WorldToCell(world));
        float cellPixels = Vector2.Distance(cam.WorldToScreenPoint(c), cam.WorldToScreenPoint(c + new Vector3(cell.x, 0f, 0f)));
        return cellPixels / Mathf.Max(0.0001f, cell.x);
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

            if (builder != null && builder.CanUseAt(world) && builder.IsHoleTarget(world))
            {
                found = CursorSprites.Shovel;   // zakopanie / odkopanie dziury
                break;
            }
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
        pixelsPerUnit = PixelsPerUnit(tl, cam, world);
        return found;
    }

    private void SetSystemCursorHidden(bool hidden)
    {
        if (systemCursorHidden == hidden) return;
        systemCursorHidden = hidden;
        Cursor.visible = !hidden;
    }
}
