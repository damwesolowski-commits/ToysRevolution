using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Pasek „TEST ETAPU” w grze, gdy etap uruchomiono przyciskiem Test w edytorze map.
/// Tab albo kliknięcie w pasek wraca do edytora – w to samo miejsce mapy, z całą historią zmian.
/// Tworzy się przy pierwszym teście i żyje między scenami (jak panel gry); poza testem jest niewidoczny.
/// </summary>
[UndoIgnore]
public sealed class StageTestBanner : MonoBehaviour
{
    private static StageTestBanner instance;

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
        var text = HudUi.Label("Text", box.transform, "TEST ETAPU  ·  Tab albo klik – wróć do edytora", 15, HudUi.Cream, TextAnchor.MiddleCenter);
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
        if (!show) return;
        if (SaveLoadPanel.IsOpen || SaveSystem.Busy) return;

        bool over = RectTransformUtility.RectangleContainsScreenPoint(pill, Input.mousePosition, null);
        fill.color = over ? Color.Lerp(HudUi.Blue, Color.white, 0.25f) : HudUi.Blue;
        if (Input.GetKeyDown(KeyCode.Tab) || (over && Input.GetMouseButtonDown(0)))
            MapEditorSession.ReturnToEditor();
    }
}
