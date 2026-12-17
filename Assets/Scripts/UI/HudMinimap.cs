using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;
using UnityEngine.UI;

/// <summary>
/// Minimapa w panelu gry: podgląd całej mapy (osobna kamera rysująca do tekstury), biała ramka pokazująca,
/// co widzi kamera gry, oraz kropki żołnierzy (zielona = zaznaczony, pomarańczowa = pozostali).
/// Kliknięcie lub przeciąganie po minimapie przenosi kamerę gry w to miejsce.
/// Mapa jest wpasowana w kwadrat minimapy dłuższym bokiem (od krawędzi do krawędzi), krótszy bok jest wyśrodkowany.
/// </summary>
public class HudMinimap : MonoBehaviour
{
    private RectTransform area;          // kwadrat z obrazem mapy
    private RawImage image;
    private RectTransform viewFrame;
    private Camera mapCam;
    private RenderTexture texture;

    private Vector2 worldCenter;         // środek kwadratu świata widocznego na minimapie
    private float worldHalf;             // połowa boku tego kwadratu
    private Vector2 mapMin, mapMax;      // prostokąt samej mapy w świecie (lewy dolny i prawy górny róg)
    private float retryTimer;

    private class Dot { public RectTransform rt; public Image fill; }
    private readonly List<Dot> dots = new List<Dot>();

    public static HudMinimap Create(Transform parent, float x, float y, float size)
    {
        // ciemna ramka 4 px
        var border = HudUi.Img("Minimap", parent, null, HudUi.Ink);
        HudUi.Place(border, x, y, size, size);

        var view = HudUi.Node("View", border.transform);
        HudUi.Stretch(view, 4f, 4f, 4f, 4f);
        view.gameObject.AddComponent<RectMask2D>();   // ramka kamery i kropki nie wychodzą poza minimapę

        var mm = border.gameObject.AddComponent<HudMinimap>();
        mm.area = view;
        mm.image = view.gameObject.AddComponent<RawImage>();
        mm.image.color = HudUi.MinimapBg;
        mm.image.raycastTarget = false;

        var frame = HudUi.Frame("CameraFrame", view, Color.white, 3, 4);
        mm.viewFrame = frame.rectTransform;
        mm.viewFrame.anchorMin = mm.viewFrame.anchorMax = Vector2.zero;
        mm.viewFrame.pivot = Vector2.zero;
        frame.gameObject.SetActive(false);
        return mm;
    }

    /// <summary>Czy punkt ekranu leży na minimapie.</summary>
    public bool Contains(Vector2 screenPoint)
    {
        return area != null && RectTransformUtility.RectangleContainsScreenPoint(area, screenPoint, null);
    }

    /// <summary>Przenosi kamerę gry w miejsce wskazane na minimapie.</summary>
    public void MoveCameraTo(Vector2 screenPoint)
    {
        var main = Camera.main;
        if (main == null || mapCam == null || worldHalf <= 0f) return;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(area, screenPoint, null, out var local)) return;

        float size = area.rect.width;
        if (size <= 0f) return;

        // local: (0,0) w środku minimapy
        Vector2 world = worldCenter + local / size * (2f * worldHalf);
        // kliknięcie w pusty pas obok mapy (gdy mapa nie jest kwadratowa) prowadzi do najbliższego brzegu mapy
        world.x = Mathf.Clamp(world.x, mapMin.x, mapMax.x);
        world.y = Mathf.Clamp(world.y, mapMin.y, mapMax.y);
        var p = main.transform.position;
        main.transform.position = new Vector3(world.x, world.y, p.z);   // CameraController sam ograniczy do mapy
    }

    private bool TrySetup()
    {
        var main = Camera.main;
        if (main == null) return false;

        // Obszar mapy liczymy z położonych kafelków. Granice kamery (CameraController) są tylko zapasem
        // dla sceny bez tilemap: bywają większe niż mapa, a wtedy mapa nie wypełniałaby minimapy.
        if (!TryGetMapBounds(main, out Vector2 min, out Vector2 max))
        {
            var cc = main.GetComponent<CameraController>();
            if (cc == null || cc.maxPosition.x <= cc.minPosition.x || cc.maxPosition.y <= cc.minPosition.y) return false;
            min = cc.minPosition;
            max = cc.maxPosition;
        }

        mapMin = min;
        mapMax = max;

        // Minimapa jest kwadratem: dłuższy bok mapy sięga od krawędzi do krawędzi minimapy,
        // krótszy jest wyśrodkowany (puste pasy po obu stronach mają kolor tła minimapy).
        worldCenter = (min + max) * 0.5f;
        worldHalf = Mathf.Max(max.x - min.x, max.y - min.y) * 0.5f;
        if (worldHalf <= 0.01f) return false;

        if (texture == null)
            texture = new RenderTexture(512, 512, 16) { name = "MinimapTexture" };

        var go = new GameObject("MinimapCamera");
        mapCam = go.AddComponent<Camera>();
        mapCam.orthographic = true;
        mapCam.orthographicSize = worldHalf;
        mapCam.transform.position = new Vector3(worldCenter.x, worldCenter.y, main.transform.position.z);
        mapCam.clearFlags = CameraClearFlags.SolidColor;
        mapCam.backgroundColor = HudUi.MinimapBg;
        mapCam.cullingMask = main.cullingMask & ~(1 << 5);   // bez warstwy UI
        mapCam.nearClipPlane = main.nearClipPlane;
        mapCam.farClipPlane = main.farClipPlane;
        mapCam.depth = main.depth - 10f;
        mapCam.targetTexture = texture;
        mapCam.aspect = 1f;   // obraz zawsze kwadratowy, niezależnie od proporcji ekranu

        image.texture = texture;
        image.color = Color.white;
        return true;
    }

    /// <summary>
    /// Prostokąt świata zajęty przez mapę: wszystkie tilemapy widoczne w grze razem. Liczony z faktycznie
    /// położonych kafelków, bo zapisane granice tilemapy (cellBounds) zostają za duże po wymazaniu kafelków.
    /// </summary>
    private static bool TryGetMapBounds(Camera main, out Vector2 min, out Vector2 max)
    {
        min = new Vector2(float.MaxValue, float.MaxValue);
        max = new Vector2(float.MinValue, float.MinValue);
        bool any = false;

        foreach (var map in FindObjectsByType<Tilemap>(FindObjectsSortMode.None))
        {
            // tylko tilemapy, które widać w grze (pomocnicze, np. „Debug”, są na warstwach ukrytych przed kamerą)
            if ((main.cullingMask & (1 << map.gameObject.layer)) == 0) continue;
            var rend = map.GetComponent<TilemapRenderer>();
            if (rend == null || !rend.enabled) continue;

            int x0 = int.MaxValue, y0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue;
            foreach (var cell in map.cellBounds.allPositionsWithin)
            {
                if (!map.HasTile(cell)) continue;
                if (cell.x < x0) x0 = cell.x;
                if (cell.x > x1) x1 = cell.x;
                if (cell.y < y0) y0 = cell.y;
                if (cell.y > y1) y1 = cell.y;
            }
            if (x1 < x0) continue;   // tilemapa bez kafelków

            // CellToWorld daje lewy dolny róg pola, więc prawy górny róg obszaru to pole (x1 + 1, y1 + 1)
            Vector2 a = map.CellToWorld(new Vector3Int(x0, y0, 0));
            Vector2 b = map.CellToWorld(new Vector3Int(x1 + 1, y1 + 1, 0));
            min = Vector2.Min(min, Vector2.Min(a, b));
            max = Vector2.Max(max, Vector2.Max(a, b));
            any = true;
        }

        return any;
    }

    /// <summary>Wołane co klatkę przez GameHud: ramka kamery i kropki żołnierzy.</summary>
    public void Tick(List<GameObject> units)
    {
        if (mapCam == null)
        {
            retryTimer -= Time.unscaledDeltaTime;
            if (retryTimer > 0f) return;
            retryTimer = 0.5f;
            if (!TrySetup()) return;
        }

        float size = area.rect.width;
        var main = Camera.main;
        if (main == null || size <= 0f) return;

        // ramka: co widzi kamera gry
        float halfH = main.orthographicSize;
        float halfW = halfH * main.aspect;
        Vector2 c = main.transform.position;
        Vector2 n0 = ToNormalized(new Vector2(c.x - halfW, c.y - halfH));
        Vector2 n1 = ToNormalized(new Vector2(c.x + halfW, c.y + halfH));
        if (!viewFrame.gameObject.activeSelf) viewFrame.gameObject.SetActive(true);
        viewFrame.anchoredPosition = n0 * size;
        viewFrame.sizeDelta = (n1 - n0) * size;

        // kropki żołnierzy
        int count = units != null ? units.Count : 0;
        while (dots.Count < count) dots.Add(MakeDot());
        for (int i = 0; i < dots.Count; i++)
        {
            bool on = i < count && units[i] != null;
            if (dots[i].rt.gameObject.activeSelf != on) dots[i].rt.gameObject.SetActive(on);
            if (!on) continue;

            Vector2 n = ToNormalized(units[i].transform.position);
            dots[i].rt.anchoredPosition = n * size;

            var sel = units[i].GetComponent<SelectableHighlight>();
            dots[i].fill.color = sel != null && sel.IsSelected ? HudUi.SelectGreen : HudUi.DotOrange;
        }
    }

    /// <summary>Pozycja w świecie → (0..1, 0..1) na minimapie, (0,0) = lewy dolny róg.</summary>
    private Vector2 ToNormalized(Vector2 world)
    {
        return new Vector2(
            (world.x - (worldCenter.x - worldHalf)) / (2f * worldHalf),
            (world.y - (worldCenter.y - worldHalf)) / (2f * worldHalf));
    }

    private Dot MakeDot()
    {
        var outer = HudUi.Img("UnitDot", area, HudUi.Circle, HudUi.Ink);
        outer.rectTransform.anchorMin = outer.rectTransform.anchorMax = Vector2.zero;
        outer.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        outer.rectTransform.sizeDelta = new Vector2(13f, 13f);

        var fill = HudUi.Img("Fill", outer.transform, HudUi.Circle, HudUi.DotOrange);
        HudUi.Stretch(fill.rectTransform, 2f, 2f, 2f, 2f);
        return new Dot { rt = outer.rectTransform, fill = fill };
    }

    private void OnDestroy()
    {
        if (mapCam != null) Destroy(mapCam.gameObject);
        if (texture != null) texture.Release();
    }
}
