using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// WIDOK MAPY W EDYTORZE. Rysuje etap z danych (MapModel) w scenie: kafelki na prawdziwych tilemapach gry,
/// a obiekty jako nieruchome podobizny zrobione z ich prefabów (same obrazki, bez skryptów) – mapa wygląda
/// jak w grze, ale nic się na niej nie dzieje. Do tego znaczniki edytora: siatka, ramka mapy, ramka pola
/// pod kursorem, zaznaczenie, podgląd prostokąta i półprzezroczysty podgląd stawianego elementu.
/// </summary>
public sealed class MapEditorView
{
    private const int OverlayLayer = 5;          // warstwa „UI” – minimapa jej nie rysuje
    private const string OverlaySorting = "UI";

    public readonly Camera cam;
    private readonly StageCatalog catalog;
    private readonly StageBuilder.SceneIndex index;
    private readonly Dictionary<string, Tilemap> tilemaps = new Dictionary<string, Tilemap>();
    private readonly Dictionary<string, TileBase> tileCache = new Dictionary<string, TileBase>();
    private readonly Dictionary<StageObject, GameObject> previews = new Dictionary<StageObject, GameObject>();
    private readonly Dictionary<string, Sprite> iconCache = new Dictionary<string, Sprite>();
    private readonly Dictionary<string, Color> iconColor = new Dictionary<string, Color>();
    private readonly Dictionary<string, Vector3> iconScale = new Dictionary<string, Vector3>();
    private readonly HashSet<string> missing = new HashSet<string>();

    private MapModel model;
    private Transform root, previewRoot, overlayRoot;
    private GameObject holder;
    private Tilemap scratch;
    private Sprite white;
    private SpriteRenderer grid, ghost, rectFill;
    private Frame border, hover, selection, rectFrame;

    /// <summary>Zasoby z pliku etapu, których nie ma w katalogu (kafelki, prefaby) – do komunikatu.</summary>
    public int MissingCount { get { return missing.Count; } }

    private sealed class Frame
    {
        public GameObject go;
        public readonly SpriteRenderer[] sides = new SpriteRenderer[4];
    }

    public MapEditorView(StageBuilder.SceneIndex index, Camera cam, StageCatalog catalog, Transform host)
    {
        this.index = index;
        this.cam = cam;
        this.catalog = catalog;

        foreach (var tm in index.All<Tilemap>())
        {
            if (tm == null) continue;
            string path = StagePath.InScene(tm.transform);
            if (!tilemaps.ContainsKey(path)) tilemaps[path] = tm;
            // niewidoczne przeszkody są w grze ukryte przed kamerą – w edytorze mają być widoczne
            if (path == MapElements.SoftHidden || path == MapElements.HardHidden) cam.cullingMask |= 1 << tm.gameObject.layer;
        }

        root = new GameObject("MapEditorView").transform;
        root.SetParent(host, false);
        root.position = Vector3.zero;
        previewRoot = Child("Objects", root);
        overlayRoot = Child("Overlay", root);
        holder = new GameObject("Holder");
        holder.SetActive(false);
        holder.transform.SetParent(root, false);

        var scratchGo = new GameObject("Scratch", typeof(Tilemap));
        scratchGo.transform.SetParent(AnyGrid(), false);
        scratch = scratchGo.GetComponent<Tilemap>();

        BuildOverlay();
    }

    private Transform AnyGrid()
    {
        foreach (var tm in tilemaps.Values)
            if (tm != null && tm.layoutGrid != null) return tm.layoutGrid.transform;
        var g = new GameObject("EditorGrid", typeof(Grid));
        g.transform.SetParent(root, false);
        return g.transform;
    }

    private static Transform Child(string name, Transform parent)
    {
        var t = new GameObject(name).transform;
        t.SetParent(parent, false);
        return t;
    }

    // ------------------------------------------------------------------
    //  Etap
    // ------------------------------------------------------------------

    /// <summary>Koniec pracy widoku (scena edytora się zamyka): odpina się od etapu, który żyje dalej.</summary>
    public void Dispose() { Bind(null); }

    /// <summary>Podpina etap i rysuje go od nowa (null = tylko odpina poprzedni).</summary>
    public void Bind(MapModel m)
    {
        if (model != null)
        {
            model.TileChanged -= OnTile;
            model.ObjectAdded -= OnAdded;
            model.ObjectRemoved -= OnRemoved;
            model.ObjectMoved -= OnMoved;
            model.BoundsChanged -= OnBounds;
        }
        model = m;
        if (model != null)
        {
            model.TileChanged += OnTile;
            model.ObjectAdded += OnAdded;
            model.ObjectRemoved += OnRemoved;
            model.ObjectMoved += OnMoved;
            model.BoundsChanged += OnBounds;
        }
        if (model != null && root != null) Rebuild();
    }

    public void Rebuild()
    {
        missing.Clear();
        foreach (var tm in tilemaps.Values) if (tm != null) tm.ClearAllTiles();
        foreach (var p in previews.Values) if (p != null) UnityEngine.Object.Destroy(p);
        previews.Clear();
        if (model == null) return;

        foreach (var layer in model.Data.layers)
        {
            Tilemap tm;
            if (!tilemaps.TryGetValue(layer.path, out tm) || tm == null)
            {
                if (layer.tiles.Count > 0) missing.Add("warstwa " + layer.path);
                continue;
            }
            var pos = new Vector3Int[layer.tiles.Count];
            var tiles = new TileBase[layer.tiles.Count];
            int n = 0;
            foreach (var kv in layer.tiles)
            {
                var tile = TileFor(kv.Value);
                if (tile == null) continue;
                pos[n] = new Vector3Int(kv.Key.x, kv.Key.y, 0);
                tiles[n] = tile;
                n++;
            }
            if (n != pos.Length) { Array.Resize(ref pos, n); Array.Resize(ref tiles, n); }
            if (n > 0) tm.SetTiles(pos, tiles);
        }
        foreach (var o in model.Data.objects) OnAdded(o);
        OnBounds();
    }

    public bool HasLayer(string path) { return tilemaps.ContainsKey(path); }

    private TileBase TileFor(string key)
    {
        if (string.IsNullOrEmpty(key)) return null;
        TileBase t;
        if (tileCache.TryGetValue(key, out t)) return t;
        t = catalog.Find<TileBase>(key);
        tileCache[key] = t;
        if (t == null) missing.Add(key);
        return t;
    }

    private void OnTile(string layer, Vector2Int c)
    {
        Tilemap tm;
        if (!tilemaps.TryGetValue(layer, out tm) || tm == null) return;
        tm.SetTile(new Vector3Int(c.x, c.y, 0), TileFor(model.GetTile(layer, c)));
    }

    private void OnAdded(StageObject o)
    {
        if (previews.ContainsKey(o)) return;
        previews[o] = BuildPreview(o);
    }

    private void OnRemoved(StageObject o)
    {
        GameObject p;
        if (!previews.TryGetValue(o, out p)) return;
        previews.Remove(o);
        if (p != null) UnityEngine.Object.Destroy(p);
    }

    private void OnMoved(StageObject o)
    {
        GameObject p;
        if (previews.TryGetValue(o, out p) && p != null) p.transform.position = o.position;
    }

    private void OnBounds()
    {
        if (model == null) return;
        var o = model.Origin;
        var s = model.Size;
        grid.transform.position = new Vector3(o.x, o.y, 0f);
        grid.size = new Vector2(s.x, s.y);
    }

    // ------------------------------------------------------------------
    //  Podobizny obiektów
    // ------------------------------------------------------------------

    /// <summary>
    /// Podobizna obiektu: prefab jest na chwilę tworzony nieaktywny (jego skrypty się nie budzą), dostaje ustawienia
    /// z pliku etapu, po czym kopiujemy z niego same obrazki. Obiekt bez obrazka dostaje znaczek zastępczy.
    /// </summary>
    private GameObject BuildPreview(StageObject o)
    {
        var p = new GameObject("Obiekt #" + o.id);
        p.transform.SetParent(previewRoot, false);
        p.transform.position = o.position;

        var prefab = catalog.Find<GameObject>(o.prefab);
        int made = 0;
        if (prefab == null) missing.Add(o.prefab);
        else
        {
            GameObject inst = null;
            try
            {
                inst = UnityEngine.Object.Instantiate(prefab, holder.transform);
                inst.transform.position = o.position;
                var ctx = new StageCodec.Context { catalog = catalog, findInScene = FindInScene };
                StageCodec.Apply(inst, o, ctx);
                foreach (var ai in inst.GetComponentsInChildren<EnemyAI>(true)) ai.ApplyTypeSprite();

                foreach (var sr in inst.GetComponentsInChildren<SpriteRenderer>(true))
                {
                    if (sr == null || !sr.enabled || sr.sprite == null || !ActiveWithin(sr.transform, inst.transform)) continue;
                    if (IsUnitBar(sr.transform, inst.transform)) continue;
                    var g = new GameObject(sr.name);
                    g.transform.SetParent(p.transform, false);
                    g.transform.position = sr.transform.position;
                    g.transform.rotation = sr.transform.rotation;
                    g.transform.localScale = sr.transform.lossyScale;
                    var copy = g.AddComponent<SpriteRenderer>();
                    copy.sprite = sr.sprite;
                    copy.color = sr.color;
                    copy.flipX = sr.flipX;
                    copy.flipY = sr.flipY;
                    copy.sharedMaterial = sr.sharedMaterial;
                    copy.sortingLayerID = sr.sortingLayerID;
                    copy.sortingOrder = sr.sortingOrder;
                    copy.maskInteraction = sr.maskInteraction;
                    if (sr.drawMode != SpriteDrawMode.Simple)
                    {
                        copy.drawMode = sr.drawMode;
                        copy.size = sr.size;
                    }
                    made++;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Edytor] Podobizna obiektu „" + o.name + "” nie powstała: " + ex.Message);
            }
            if (inst != null) UnityEngine.Object.Destroy(inst);
        }

        if (made == 0)
        {
            // obiekt niewidoczny w grze albo brak prefabu – w edytorze musi być go widać
            var g = new GameObject("Znaczek");
            g.transform.SetParent(p.transform, false);
            g.transform.localScale = new Vector3(0.25f, 0.25f, 1f);   // kółko o średnicy ok. 0,64 pola
            var sr = g.AddComponent<SpriteRenderer>();
            sr.sprite = HudUi.Circle;
            sr.color = prefab == null ? new Color(0.9f, 0.2f, 0.2f, 0.9f) : new Color(0.55f, 0.35f, 0.75f, 0.9f);
            sr.sortingLayerName = OverlaySorting;
            sr.sortingOrder = 10;
        }
        return p;
    }

    private static bool ActiveWithin(Transform t, Transform top)
    {
        for (var cur = t; cur != null; cur = cur.parent)
        {
            if (!cur.gameObject.activeSelf) return false;
            if (cur == top) break;
        }
        return true;
    }

    private GameObject FindInScene(string path)
    {
        Tilemap tm;
        if (path != null && tilemaps.TryGetValue(path, out tm) && tm != null) return tm.gameObject;
        return index.Find(path);
    }

    /// <summary>Paski życia i odnowienia są w grze schowane, dopóki nie są potrzebne – w edytorze ich nie rysujemy.</summary>
    private static bool IsUnitBar(Transform t, Transform top)
    {
        for (var cur = t; cur != null && cur != top; cur = cur.parent)
        {
            if (cur.name == "HealthBar" || cur.name == "CooldownBar") return true;
            if (cur.GetComponent<HealthBar>() != null || cur.GetComponent<CooldownBar>() != null) return true;
        }
        return false;
    }

    // ------------------------------------------------------------------
    //  Ikony elementów palety
    // ------------------------------------------------------------------

    /// <summary>Obrazek elementu do palety (null, gdy element nie ma obrazka).</summary>
    public Sprite IconOf(MapElement e, out Color color)
    {
        Vector3 scale;
        return IconOf(e, out color, out scale);
    }

    /// <summary>Obrazek elementu, jego kolor i skala, w jakiej rysuje go gra (do podglądu przy kursorze).</summary>
    public Sprite IconOf(MapElement e, out Color color, out Vector3 scale)
    {
        color = Color.white;
        scale = Vector3.one;
        if (e == null) return null;
        Sprite s;
        if (iconCache.TryGetValue(e.key, out s))
        {
            iconColor.TryGetValue(e.key, out color);
            if (!iconScale.TryGetValue(e.key, out scale)) scale = Vector3.one;
            return s;
        }

        try
        {
            if (e.isTile)
            {
                var tile = TileFor(e.key);
                if (tile != null)
                {
                    var cell = new Vector3Int(0, 0, 0);
                    scratch.SetTile(cell, tile);
                    s = scratch.GetSprite(cell);
                    color = scratch.GetColor(cell);
                    scratch.SetTile(cell, null);
                }
            }
            else
            {
                var prefab = catalog.Find<GameObject>(e.key);
                if (prefab != null)
                {
                    var ai = prefab.GetComponent<EnemyAI>();
                    if (ai != null && ai.colorByType) s = Resources.Load<Sprite>("EnemyTypes/" + ai.type);
                    foreach (var sr in prefab.GetComponentsInChildren<SpriteRenderer>(true))
                    {
                        if (sr == null || sr.sprite == null || !sr.enabled || !ActiveWithin(sr.transform, prefab.transform)) continue;
                        if (IsUnitBar(sr.transform, prefab.transform)) continue;
                        if (s == null) s = sr.sprite;
                        color = sr.color;
                        scale = sr.transform.lossyScale;
                        break;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[Edytor] Ikona elementu „" + e.name + "”: " + ex.Message);
        }
        if (color.a < 0.05f) color = Color.white;
        if (Mathf.Abs(scale.x) < 0.001f || Mathf.Abs(scale.y) < 0.001f) scale = Vector3.one;
        iconCache[e.key] = s;
        iconColor[e.key] = color;
        iconScale[e.key] = scale;
        return s;
    }

    // ------------------------------------------------------------------
    //  Znaczniki edytora
    // ------------------------------------------------------------------

    private void BuildOverlay()
    {
        var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Point };
        var px = new Color[16];
        for (int i = 0; i < px.Length; i++) px[i] = Color.white;
        tex.SetPixels(px);
        tex.Apply();
        white = Sprite.Create(tex, new Rect(0, 0, 4, 4), Vector2.zero, 4f, 0, SpriteMeshType.FullRect);

        // siatka: jeden kafelek z cienką kreską po lewej i na dole, powielany na całą mapę
        const int G = 64;
        var gt = new Texture2D(G, G, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var gp = new Color[G * G];
        var line = new Color(0.1f, 0.06f, 0.03f, 0.38f);
        for (int y = 0; y < G; y++)
            for (int x = 0; x < G; x++)
                gp[y * G + x] = x == 0 || y == 0 ? line : new Color(0f, 0f, 0f, 0f);
        gt.SetPixels(gp);
        gt.Apply();
        var cellSprite = Sprite.Create(gt, new Rect(0, 0, G, G), Vector2.zero, G, 0, SpriteMeshType.FullRect);

        grid = NewRenderer("Siatka", cellSprite, Color.white, 100);
        grid.drawMode = SpriteDrawMode.Tiled;
        grid.tileMode = SpriteTileMode.Continuous;

        border = NewFrame("RamkaMapy", HudUi.Ink, 110);
        rectFill = NewRenderer("ProstokatTlo", white, new Color(0.18f, 0.5f, 0.77f, 0.25f), 120);
        rectFrame = NewFrame("ProstokatRamka", HudUi.Blue, 121);
        selection = NewFrame("Zaznaczenie", Color.white, 130);
        hover = NewFrame("Kursor", new Color(1f, 1f, 1f, 0.9f), 131);
        ghost = NewRenderer("Podglad", null, new Color(1f, 1f, 1f, 0.6f), 125);

        rectFill.gameObject.SetActive(false);
        rectFrame.go.SetActive(false);
        selection.go.SetActive(false);
        hover.go.SetActive(false);
        ghost.gameObject.SetActive(false);
    }

    private SpriteRenderer NewRenderer(string name, Sprite sprite, Color color, int order)
    {
        var go = new GameObject(name);
        go.layer = OverlayLayer;
        go.transform.SetParent(overlayRoot, false);
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = sprite;
        sr.color = color;
        sr.sortingLayerName = OverlaySorting;
        sr.sortingOrder = order;
        return sr;
    }

    private Frame NewFrame(string name, Color color, int order)
    {
        var f = new Frame { go = new GameObject(name) };
        f.go.layer = OverlayLayer;
        f.go.transform.SetParent(overlayRoot, false);
        for (int i = 0; i < 4; i++)
        {
            var sr = NewRenderer("Bok" + i, white, color, order);
            sr.transform.SetParent(f.go.transform, false);
            f.sides[i] = sr;
        }
        return f;
    }

    /// <summary>Ile jednostek świata ma jeden piksel ekranu (do ramek o stałej grubości).</summary>
    public float UnitsPerPixel
    {
        get
        {
            float h = Mathf.Max(1f, cam.pixelHeight);
            return cam.orthographicSize * 2f / h;
        }
    }

    private void Place(Frame f, float x, float y, float w, float h, float pixels)
    {
        float t = pixels * UnitsPerPixel;
        Side(f.sides[0], x - t, y - t, w + 2 * t, t);       // dół
        Side(f.sides[1], x - t, y + h, w + 2 * t, t);       // góra
        Side(f.sides[2], x - t, y, t, h);                   // lewo
        Side(f.sides[3], x + w, y, t, h);                   // prawo
    }

    private static void Side(SpriteRenderer s, float x, float y, float w, float h)
    {
        s.transform.position = new Vector3(x, y, 0f);
        s.transform.localScale = new Vector3(w, h, 1f);
    }

    public void ShowGrid(bool on) { if (grid != null) grid.gameObject.SetActive(on); }

    /// <summary>Co klatkę: ramka mapy (grubość stała na ekranie).</summary>
    public void UpdateBorder()
    {
        if (model == null) return;
        Place(border, model.Origin.x, model.Origin.y, model.Size.x, model.Size.y, 3f);
    }

    public void SetHover(bool on, Vector2Int cell, Color color)
    {
        if (hover.go.activeSelf != on) hover.go.SetActive(on);
        if (!on) return;
        foreach (var s in hover.sides) s.color = color;
        Place(hover, cell.x, cell.y, 1f, 1f, 2f);
    }

    public void SetSelection(bool on, Vector2Int cell)
    {
        if (selection.go.activeSelf != on) selection.go.SetActive(on);
        if (on) Place(selection, cell.x, cell.y, 1f, 1f, 3f);
    }

    /// <summary>Podgląd prostokąta między dwoma polami (narzędzie Prostokąt).</summary>
    public void SetRect(bool on, Vector2Int a, Vector2Int b, bool erase)
    {
        if (rectFill.gameObject.activeSelf != on) rectFill.gameObject.SetActive(on);
        if (rectFrame.go.activeSelf != on) rectFrame.go.SetActive(on);
        if (!on) return;
        int x = Mathf.Min(a.x, b.x), y = Mathf.Min(a.y, b.y);
        int w = Mathf.Abs(a.x - b.x) + 1, h = Mathf.Abs(a.y - b.y) + 1;
        rectFill.color = erase ? new Color(0.89f, 0.34f, 0.29f, 0.3f) : new Color(0.18f, 0.5f, 0.77f, 0.25f);
        rectFill.transform.position = new Vector3(x, y, 0f);
        rectFill.transform.localScale = new Vector3(w, h, 1f);
        var c = erase ? HudUi.HpRed : HudUi.Blue;
        foreach (var s in rectFrame.sides) s.color = c;
        Place(rectFrame, x, y, w, h, 2f);
    }

    /// <summary>Półprzezroczysty obrazek elementu na polu pod kursorem.</summary>
    public void SetGhost(bool on, Vector2Int cell, Sprite sprite, Color color, Vector3 scale)
    {
        bool show = on && sprite != null;
        if (ghost.gameObject.activeSelf != show) ghost.gameObject.SetActive(show);
        if (!show) return;
        ghost.sprite = sprite;
        ghost.color = new Color(color.r, color.g, color.b, 0.6f);
        ghost.transform.position = new Vector3(cell.x + 0.5f, cell.y + 0.5f, 0f);
        ghost.transform.localScale = scale;
    }

    public void HideTools()
    {
        SetHover(false, Vector2Int.zero, Color.white);
        SetRect(false, Vector2Int.zero, Vector2Int.zero, false);
        SetGhost(false, Vector2Int.zero, null, Color.white, Vector3.one);
    }
}
