using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Minimapa edytora map: podgląd całego etapu (osobna kamera rysująca do tekstury) i biała ramka pokazująca,
/// co widać na ekranie. Kliknięcie albo przeciąganie przenosi widok edytora w to miejsce.
/// </summary>
[UndoIgnore]
public sealed class MapEditorMinimap : MonoBehaviour
{
    private RectTransform area;
    private RawImage image;
    private RectTransform frame;
    private Camera main, mapCam;
    private RenderTexture texture;
    private Vector2 center;      // środek obszaru świata widocznego na minimapie
    private Vector2 half;        // połowa jego szerokości i wysokości
    private Vector2Int fitOrigin, fitSize;
    private bool fitted;

    public static MapEditorMinimap Create(Transform parent, float x, float y, float w, float h, Camera mainCamera)
    {
        var border = HudUi.Img("Minimap", parent, null, HudUi.Ink);
        HudUi.Place(border, x, y, w, h);
        var view = HudUi.Node("View", border.transform);
        HudUi.Stretch(view, 4f, 4f, 4f, 4f);
        view.gameObject.AddComponent<RectMask2D>();

        var mm = border.gameObject.AddComponent<MapEditorMinimap>();
        mm.area = view;
        mm.main = mainCamera;
        mm.image = view.gameObject.AddComponent<RawImage>();
        mm.image.color = HudUi.MinimapBg;
        mm.image.raycastTarget = false;

        var f = HudUi.Frame("ViewFrame", view, Color.white, 3, 4);
        mm.frame = f.rectTransform;
        mm.frame.anchorMin = mm.frame.anchorMax = Vector2.zero;
        mm.frame.pivot = Vector2.zero;
        f.gameObject.SetActive(false);
        return mm;
    }

    private void OnDestroy()
    {
        if (mapCam != null) Destroy(mapCam.gameObject);
        if (texture != null) { texture.Release(); Destroy(texture); }
    }

    public bool Contains(Vector2 screenPoint)
    {
        return area != null && RectTransformUtility.RectangleContainsScreenPoint(area, screenPoint, null);
    }

    /// <summary>Punkt świata wskazany na minimapie.</summary>
    public bool WorldAt(Vector2 screenPoint, out Vector2 world)
    {
        world = center;
        if (!fitted) return false;
        Vector2 local;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(area, screenPoint, null, out local)) return false;
        var r = area.rect;
        if (r.width <= 0f || r.height <= 0f) return false;
        world = center + new Vector2(local.x / r.width * 2f * half.x, local.y / r.height * 2f * half.y);
        return true;
    }

    /// <summary>Co klatkę: dopasowanie do rozmiaru mapy i ramka widoku (środek i połowa rozmiaru tego, co widać w edytorze).</summary>
    public void Tick(Vector2Int origin, Vector2Int size, Vector2 viewCenter, Vector2 viewHalf)
    {
        if (main == null || area == null) return;
        var r = area.rect;
        if (r.width <= 1f || r.height <= 1f) return;

        if (!fitted || origin != fitOrigin || size != fitSize)
        {
            fitOrigin = origin;
            fitSize = size;
            Fit(r.width / r.height);
        }
        if (!fitted) return;

        float sx = r.width / (2f * half.x), sy = r.height / (2f * half.y);
        frame.gameObject.SetActive(true);
        frame.anchoredPosition = new Vector2((viewCenter.x - viewHalf.x - (center.x - half.x)) * sx, (viewCenter.y - viewHalf.y - (center.y - half.y)) * sy);
        frame.sizeDelta = new Vector2(2f * viewHalf.x * sx, 2f * viewHalf.y * sy);
    }

    private void Fit(float aspect)
    {
        const float Margin = 1f;
        float w = Mathf.Max(1, fitSize.x) + 2f * Margin, h = Mathf.Max(1, fitSize.y) + 2f * Margin;
        center = new Vector2(fitOrigin.x + fitSize.x * 0.5f, fitOrigin.y + fitSize.y * 0.5f);
        // cała mapa ma się zmieścić: dopasowanie do węższego wymiaru
        float halfH = Mathf.Max(h * 0.5f, w * 0.5f / aspect);
        half = new Vector2(halfH * aspect, halfH);

        if (texture == null)
        {
            int th = 352;
            texture = new RenderTexture(Mathf.RoundToInt(th * aspect), th, 16) { name = "EditorMinimap" };
        }
        if (mapCam == null)
        {
            var go = new GameObject("EditorMinimapCamera");
            go.transform.SetParent(main.transform.parent, false);
            mapCam = go.AddComponent<Camera>();
            mapCam.orthographic = true;
            mapCam.clearFlags = CameraClearFlags.SolidColor;
            mapCam.backgroundColor = HudUi.MinimapBg;
            mapCam.cullingMask = main.cullingMask & ~(1 << 5);   // bez znaczników edytora
            mapCam.nearClipPlane = main.nearClipPlane;
            mapCam.farClipPlane = main.farClipPlane;
            mapCam.depth = main.depth - 10f;
            mapCam.targetTexture = texture;
            image.texture = texture;
            image.color = Color.white;
        }
        mapCam.aspect = aspect;
        mapCam.orthographicSize = half.y;
        mapCam.transform.position = new Vector3(center.x, center.y, main.transform.position.z);
        fitted = true;
    }
}
