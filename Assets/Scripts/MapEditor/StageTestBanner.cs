using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Pasek „TEST ETAPU” w grze, gdy etap uruchomiono przyciskiem Test w edytorze map.
/// Tab albo kliknięcie w pasek wraca do edytora – w to samo miejsce mapy, z całą historią zmian.
/// Jedyne ułatwienie w teście (decyzja Damiana): T + klik w pole przenosi tam zaznaczonego żołnierza.
/// Tworzy się przy pierwszym teście i żyje między scenami (jak panel gry); poza testem jest niewidoczny.
/// </summary>
[UndoIgnore]
public sealed class StageTestBanner : MonoBehaviour
{
    public const KeyCode MoveKey = KeyCode.T;

    private static StageTestBanner instance;

    /// <summary>W teście trzymany jest klawisz przenoszenia – kliknięcie w mapę nie zaznacza i nie wydaje rozkazu.</summary>
    public static bool Moving { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() { Moving = false; }

    private Canvas canvas;
    private RectTransform pill;
    private Image fill;

    public static void Ensure()
    {
        if (instance != null) return;
        var go = new GameObject("StageTestBanner");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<StageTestBanner>();
    }

    private void Awake()
    {
        canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 520;   // nad panelem gry i ekranem pauzy, pod oknem zapisu / wczytywania
        canvas.pixelPerfect = true;
        var scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 1f;

        var box = HudUi.BorderBox("Pill", transform, HudUi.Blue, HudUi.Ink, 2, 18, out fill);
        pill = box.rectTransform;
        pill.anchorMin = pill.anchorMax = new Vector2(0f, 1f);   // lewy górny róg mapy
        pill.pivot = new Vector2(0f, 1f);
        pill.anchoredPosition = new Vector2(14f, -14f);
        var text = HudUi.Label("Text", box.transform, "TEST ETAPU  ·  Tab albo klik – wróć do edytora  ·  T + klik w pole – przenieś zaznaczonego żołnierza",
                               15, HudUi.Cream, TextAnchor.MiddleCenter);
        HudUi.Stretch(text.rectTransform);
        pill.sizeDelta = new Vector2(Mathf.Max(220f, text.preferredWidth + 36f), 34f);
        canvas.enabled = false;
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    private void Update()
    {
        bool show = MapEditorSession.Testing && TileLogicManager.Instance != null;
        if (canvas.enabled != show) canvas.enabled = show;
        Moving = false;
        if (!show) return;
        if (SaveLoadPanel.IsOpen || SaveSystem.Busy) return;

        bool over = RectTransformUtility.RectangleContainsScreenPoint(pill, Input.mousePosition, null);
        fill.color = over ? Color.Lerp(HudUi.Blue, Color.white, 0.25f) : HudUi.Blue;
        if (Input.GetKeyDown(KeyCode.Tab) || (over && Input.GetMouseButtonDown(0)))
        {
            MapEditorSession.ReturnToEditor();
            return;
        }

        Moving = Input.GetKey(MoveKey) && !StageFlow.Active;
        if (Moving && !over && Input.GetMouseButtonDown(0) && !GameHud.IsPointerOverUi()) MoveSelectedSoldier();
    }

    /// <summary>Przenosi pierwszego zaznaczonego żołnierza na pole pod kursorem (tak jak teleport: pole działa od razu).</summary>
    private static void MoveSelectedSoldier()
    {
        var tl = TileLogicManager.Instance;
        var cam = Camera.main;
        var selection = SelectionManager.Instance;
        if (tl == null || tl.groundTilemap == null || cam == null || selection == null) return;

        GridMover mover = null;
        foreach (var unit in selection.GetSelectedUnits())
        {
            if (unit == null || !unit.gameObject.activeInHierarchy) continue;
            mover = unit.GetComponent<GridMover>();
            if (mover != null) break;
        }
        if (mover == null) { GameHud.Toast("Zaznacz żołnierza, którego chcesz przenieść."); return; }

        Vector3 world = cam.ScreenToWorldPoint(Input.mousePosition);
        Vector3Int cell = tl.groundTilemap.WorldToCell(new Vector3(world.x, world.y, 0f));
        var tile = new Vector2Int(cell.x, cell.y);
        Vector3 center = tl.groundTilemap.GetCellCenterWorld(cell);

        if (tl.gridData == null || tl.gridData.GetCell(tile) == null) { GameHud.Toast("To pole jest poza mapą."); return; }
        var data = tl.GetCellDataAt(center);
        if (data != null && (data.isObstacleHard || data.isObstacleSoft)) { GameHud.Toast("Na tym polu stoi przeszkoda."); return; }
        if (GridMover.IsTileOccupiedOrReservedByOther(tile, mover)) { GameHud.Toast("To pole jest zajęte."); return; }

        GameHistory.BeforeOrder(mover);   // przeniesienie da się cofnąć jak zwykły rozkaz
        mover.TeleportTo(center);
    }
}
