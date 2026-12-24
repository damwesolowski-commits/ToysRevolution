using System;
using System.Collections.Generic;
using Pathfinding;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

/// <summary>
/// BUDOWANIE ETAPU W SCENIE z danych (StageData): kafelki, dane siatki, granice kamery, ukryte przedmioty,
/// obiekty z prefabów z ich ustawieniami, siatka tras A*.
///
/// Dwa kroki, żeby wszystko działało tak samo jak w zwykłej scenie:
///  1. Prepare – zanim obudzi się cokolwiek w scenie: maluje kafelki, liczy dane siatki i tworzy obiekty
///     NIEAKTYWNE (pod schowanym obiektem), z nałożonymi ustawieniami. Skrypty obiektów jeszcze nie ruszyły.
///  2. Activate – gdy stałe obiekty sceny (TileLogicManager, AstarPath, rejestry…) mają już za sobą Awake:
///     dopasowuje siatkę tras do mapy, włącza wszystkie obiekty etapu naraz (dopiero wtedy ich skrypty robią
///     Awake – z gotowymi ustawieniami i gotową mapą) i wstawia je na ich miejsca w hierarchii.
/// Woła to StageLoader (scena „Stage”); później także test etapu z edytora map.
/// </summary>
public static class StageBuilder
{
    // zapasy wokół mapy – tak samo jak w Editor/MapAreaFitter
    public const int GraphMargin = 1;
    public const float CameraMargin = 2f;

    /// <summary>Stałe obiekty sceny (te zapisane w pliku sceny), także w chwili, gdy scena dopiero się ładuje.</summary>
    public sealed class SceneIndex
    {
        public Scene scene;
        public readonly List<Transform> roots = new List<Transform>();

        public static SceneIndex Build(Scene scene)
        {
            var idx = new SceneIndex { scene = scene };
            var all = UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var t in all)
                if (t != null && t.parent == null && t.gameObject.scene == scene) idx.roots.Add(t);
            idx.roots.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            return idx;
        }

        public GameObject Find(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            int cut = path.IndexOf('/');
            string rootName = cut < 0 ? path : path.Substring(0, cut);
            foreach (var r in roots)
            {
                if (r == null || r.name != rootName) continue;
                if (cut < 0) return r.gameObject;
                var t = StagePath.Find(r, path.Substring(cut + 1));
                if (t != null) return t.gameObject;
            }
            return null;
        }

        public List<T> All<T>() where T : Component
        {
            var list = new List<T>();
            foreach (var r in roots)
                if (r != null) list.AddRange(r.GetComponentsInChildren<T>(true));
            return list;
        }
    }

    public sealed class Built
    {
        public StageData data;
        public SceneIndex index;
        public GameObject holder;
        public readonly List<GameObject> objects = new List<GameObject>();
        public readonly List<string> parents = new List<string>();
        public readonly Dictionary<int, GameObject> byId = new Dictionary<int, GameObject>();
        public readonly List<string> warnings = new List<string>();
        public bool hasBounds;
        public Vector2Int min, max;
        public int tilesPlaced, tilesMissing, objectsMissing;
        public bool activated;

        public void Warn(string text)
        {
            if (warnings.Count < 300 && !warnings.Contains(text)) warnings.Add(text);
        }
    }

    // ------------------------------------------------------------------
    //  Krok 1: przygotowanie
    // ------------------------------------------------------------------

    /// <summary>
    /// host = obiekt sceny, pod którym na chwilę powstają nieaktywne obiekty etapu (np. obiekt z StageLoader).
    /// </summary>
    public static Built Prepare(StageData data, Transform host, StageCatalog catalog)
    {
        var b = new Built { data = data, index = SceneIndex.Build(host.gameObject.scene) };

        PaintTiles(b, catalog);
        BlockDecorations(b, catalog);
        BlockForts(b, catalog);
        BakeGrid(b);
        SetupCamera(b);
        SetupHiddenItems(b, catalog);
        CreateObjects(b, host, catalog);
        return b;
    }

    private static void PaintTiles(Built b, StageCatalog catalog)
    {
        foreach (var tm in b.index.All<Tilemap>()) tm.ClearAllTiles();

        b.min = new Vector2Int(int.MaxValue, int.MaxValue);
        b.max = new Vector2Int(int.MinValue, int.MinValue);
        var cache = new Dictionary<string, TileBase>();

        foreach (var layer in b.data.layers)
        {
            var go = b.index.Find(layer.path);
            var tm = go != null ? go.GetComponent<Tilemap>() : null;
            if (tm == null)
            {
                // warstwy „Editor/…” to dane edytora map (np. wysokości wzniesień) – gra ich nie rysuje
                if (layer.tiles.Count > 0 && !MapTerrains.IsEditorLayer(layer.path)) b.Warn("W scenie nie ma warstwy kafelków „" + layer.path + "” (" + layer.tiles.Count + " kafelków pominiętych).");
                continue;
            }

            var pos = new Vector3Int[layer.tiles.Count];
            var tiles = new TileBase[layer.tiles.Count];
            int n = 0;
            foreach (var kv in layer.tiles)
            {
                TileBase tile;
                if (!cache.TryGetValue(kv.Value, out tile))
                {
                    tile = catalog.FindForWorld<TileBase>(kv.Value, b.data.world);
                    cache[kv.Value] = tile;
                    if (tile == null) b.Warn("Brak kafelka „" + kv.Value + "” w katalogu zasobów.");
                }
                if (tile == null) { b.tilesMissing++; continue; }

                pos[n] = new Vector3Int(kv.Key.x, kv.Key.y, 0);
                tiles[n] = tile;
                n++;

                if (kv.Key.x < b.min.x) b.min.x = kv.Key.x;
                if (kv.Key.y < b.min.y) b.min.y = kv.Key.y;
                if (kv.Key.x > b.max.x) b.max.x = kv.Key.x;
                if (kv.Key.y > b.max.y) b.max.y = kv.Key.y;
            }
            if (n != pos.Length)
            {
                Array.Resize(ref pos, n);
                Array.Resize(ref tiles, n);
            }
            if (n > 0) tm.SetTiles(pos, tiles);
            tm.CompressBounds();
            b.tilesPlaced += n;
        }
        b.hasBounds = b.tilesPlaced > 0;
    }

    /// <summary>
    /// Dane siatki z kafelków – to samo, co robi w edytorze „Tools → Bake Grid Data”, tylko w trakcie gry.
    /// Rodzaj pola wynika z nazwy warstwy (ground, obstacles hard / soft, deadly, slippery, bridges, switches,
    /// other, build, arrows; decor jest pomijany).
    /// </summary>
    public static GridData BakeGridData(List<Tilemap> maps)
    {
        var grid = ScriptableObject.CreateInstance<GridData>();
        grid.name = "GridData (z pliku etapu)";
        grid.cells = new Dictionary<Vector2Int, GridData.CellData>();
        var walkable = new HashSet<Vector2Int>();
        var blocked = new HashSet<Vector2Int>();

        var sorted = new List<Tilemap>(maps);
        sorted.Sort((a, b) => string.CompareOrdinal(StagePath.InScene(a.transform), StagePath.InScene(b.transform)));

        bool any = false;
        int minX = 0, minY = 0, maxX = 0, maxY = 0;
        foreach (var tm in sorted)
        {
            if (tm == null) continue;
            string name = tm.name.ToLower();
            if (name.Contains("decor")) continue;

            bool isGround = name.Contains("ground");
            bool isHard = name.Contains("obstacles hard") || name.Contains("obstacleshard");
            bool isSoft = name.Contains("obstacles soft");
            bool isDeadly = name.Contains("deadly");
            bool isSlippery = name.Contains("slippery");
            bool isBridge = name.Contains("bridges");
            bool isSwitch = name.Contains("switches");
            bool isOther = name.Contains("other");
            bool isBuild = name.Contains("build");
            bool isArrows = name.Contains("arrows");
            bool givesGround = isGround || isDeadly || isSlippery || isBridge || isSwitch || isOther || isBuild;
            // warstwy przeszkód (także pomocnicze „…Debug”) odbierają przechodniość
            bool blocks = isHard || isSoft || name.Contains("obstacleshard") || name.Contains("obstaclessoft");

            var bounds = tm.cellBounds;
            foreach (var p in bounds.allPositionsWithin)
            {
                if (!tm.HasTile(p)) continue;
                var cellPos = new Vector2Int(p.x, p.y);
                GridData.CellData cell;
                if (!grid.cells.TryGetValue(cellPos, out cell))
                {
                    cell = new GridData.CellData { position = cellPos, cost = 1f };
                    grid.cells[cellPos] = cell;
                }

                if (isHard) { cell.isObstacleHard = true; cell.cost = 9999f; }
                if (isSoft) { cell.isObstacleSoft = true; if (cell.cost < 5f) cell.cost = 5f; }
                if (isDeadly) cell.isDeadly = true;
                if (isSlippery) cell.isSlippery = true;
                if (isBridge) cell.isBridge = true;
                if (isSwitch) cell.isSwitch = true;
                if (isOther) cell.isSpecial = true;
                if (isBuild) cell.isBuildField = true;
                if (isArrows) cell.isArrow = true;
                if (givesGround) walkable.Add(cellPos);
                if (blocks) blocked.Add(cellPos);

                if (!any) { minX = maxX = p.x; minY = maxY = p.y; any = true; }
                else
                {
                    if (p.x < minX) minX = p.x;
                    if (p.x > maxX) maxX = p.x;
                    if (p.y < minY) minY = p.y;
                    if (p.y > maxY) maxY = p.y;
                }
            }
        }

        foreach (var kv in grid.cells)
            kv.Value.walkable = walkable.Contains(kv.Key) && !blocked.Contains(kv.Key);

        grid.size = any ? new Vector2Int(maxX - minX + 1, maxY - minY + 1) : Vector2Int.zero;
        return grid;
    }

    /// <summary>
    /// Dekoracje z „blocksUnits” (komponent Decoration, domyślnie tak) są przeszkodą miękką: na ich polu kładziemy
    /// niewidoczną blokadę miękką, zanim powstaną dane siatki – gra traktuje to pole jak pole z przeszkodą (22.12.2026).
    /// </summary>
    private static void BlockDecorations(Built b, StageCatalog catalog)
    {
        const string blockKey = "Art/Sprites/Objects/ObstacleSoft_Editor";
        const string layerPath = "Grid/Obstacles soft/ObstaclesSoftDebug";
        TileBase block = null;
        Tilemap tm = null;
        foreach (var o in b.data.objects)
        {
            var prefab = catalog.FindForWorld<GameObject>(o.prefab, b.data.world);
            var deco = prefab != null ? prefab.GetComponent<Decoration>() : null;
            if (deco == null) continue;
            bool blocks = deco.blocksUnits;
            var p = o.FindProp("Decoration", "blocksUnits", "");
            if (p != null && p.value is bool) blocks = (bool)p.value;
            if (!blocks) continue;
            if (tm == null)
            {
                var go = b.index.Find(layerPath);
                tm = go != null ? go.GetComponent<Tilemap>() : null;
                block = catalog.Find<TileBase>(blockKey);
                if (tm == null || block == null)
                {
                    b.Warn("Dekoracje nie blokują przejścia: brak warstwy „" + layerPath + "” albo kafelka „" + blockKey + "”.");
                    return;
                }
            }
            var c = new Vector3Int(Mathf.FloorToInt(o.position.x), Mathf.FloorToInt(o.position.y), 0);
            foreach (var off in deco.BlockedOffsets)   // także większe dekoracje: kilka pól (Decoration.blockedCells)
            {
                var p2 = c + new Vector3Int(off.x, off.y, 0);
                if (tm.GetTile(p2) == null) tm.SetTile(p2, block);
            }
        }
    }

    private static void BlockForts(Built b, StageCatalog catalog)
    {
        Tilemap obstacles = null;
        TileBase block = null;
        foreach (var o in b.data.objects)
        {
            var prefab = catalog.FindForWorld<GameObject>(o.prefab, b.data.world);
            if (prefab == null || !prefab.TryGetComponent<GeneralTitFort>(out var fort)
                || !GeneralTitFort.ReadBlocksUnits(o, fort.blocksUnits)) continue;

            if (obstacles == null)
            {
                obstacles = b.index.Find(MapElements.HardHidden)?.GetComponent<Tilemap>();
                block = catalog.Find<TileBase>("Art/Sprites/Objects/ObstacleHard_Editor");
                if (obstacles == null || block == null)
                {
                    b.Warn("Brak warstwy lub kafelka niewidocznej blokady twardej dla fortu Generała Tita.");
                    return;
                }
            }

            var center = obstacles.WorldToCell(o.position);
            var direction = GeneralTitFort.ReadFacing(o, fort.direction);
            for (int y = -1; y <= 1; y++)
                for (int x = -1; x <= 1; x++)
                {
                    if (!GeneralTitFort.Blocks(new Vector2Int(x, y), direction)) continue;
                    var cell = center + new Vector3Int(x, y, 0);
                    if (!obstacles.HasTile(cell)) obstacles.SetTile(cell, block);
                }
        }
    }

    private static void BakeGrid(Built b)
    {
        var grid = BakeGridData(b.index.All<Tilemap>());

        foreach (var tlm in b.index.All<TileLogicManager>())
        {
            // przed Awake: TileLogicManager sam zrobi sobie roboczą kopię; po Awake (test z edytora map): podmieniamy komórki
            if (TileLogicManager.Instance == tlm && tlm.gridData != null && tlm.gridData.cells != null)
            {
                tlm.gridData.cells.Clear();
                foreach (var kv in grid.cells) tlm.gridData.cells[kv.Key] = kv.Value;
                tlm.gridData.size = grid.size;
            }
            else tlm.gridData = grid;
        }
        // GridMap: podmieniamy tylko, gdy scena w ogóle ma tam przypisane dane (inaczej zostaje jak w scenie)
        foreach (var gm in b.index.All<GridMap>())
            if (gm.gridData != null) gm.gridData = grid;
    }

    private static void SetupCamera(Built b)
    {
        foreach (var cam in b.index.All<CameraController>())
        {
            if (b.hasBounds)
            {
                cam.minPosition = new Vector2(b.min.x - CameraMargin, b.min.y - CameraMargin);
                cam.maxPosition = new Vector2(b.max.x + 1 + CameraMargin, b.max.y + 1 + CameraMargin);
            }
            if (b.data.hasCamera)
            {
                var p = cam.transform.position;
                cam.transform.position = new Vector3(b.data.cameraPosition.x, b.data.cameraPosition.y, p.z);
                if (b.data.cameraZoom > 0.01f) cam.startZoom = b.data.cameraZoom;
            }
        }
    }

    private static void SetupHiddenItems(Built b, StageCatalog catalog)
    {
        var all = b.index.All<HiddenItems>();
        HiddenItems hidden = all.Count > 0 ? all[0] : null;
        if (hidden == null)
        {
            if (b.data.hidden.Count == 0) return;
            b.Warn("W scenie etapu nie ma obiektu „HiddenItems” – ukryte przedmioty (" + b.data.hidden.Count + ") pominięte.");
            return;
        }

        hidden.entries.Clear();
        foreach (var h in b.data.hidden)
        {
            var prefab = catalog.FindForWorld<GameObject>(h.prefab, b.data.world);
            if (prefab == null)
            {
                b.Warn("Ukryty przedmiot na polu (" + h.cell.x + ", " + h.cell.y + "): brak prefabu „" + h.prefab + "” w katalogu zasobów.");
                continue;
            }
            hidden.entries.Add(new HiddenItems.Entry { cell = h.cell, prefab = prefab });
        }
    }

    private static void CreateObjects(Built b, Transform host, StageCatalog catalog)
    {
        b.holder = new GameObject("StageContent (wczytywanie)");
        b.holder.SetActive(false);
        b.holder.transform.SetParent(host, false);
        b.holder.transform.position = Vector3.zero;
        b.holder.transform.rotation = Quaternion.identity;

        // 1) wszystkie obiekty z prefabów (nieaktywne – ich skrypty jeszcze nie działają)
        var made = new List<KeyValuePair<StageObject, GameObject>>();
        foreach (var o in b.data.objects)
        {
            var prefab = catalog.FindForWorld<GameObject>(o.prefab, b.data.world);
            if (prefab == null)
            {
                b.objectsMissing++;
                b.Warn("Obiekt nr " + o.id + " („" + o.name + "”): brak prefabu „" + o.prefab + "” w katalogu zasobów.");
                continue;
            }
            var go = UnityEngine.Object.Instantiate(prefab, b.holder.transform);
            go.name = (string.IsNullOrEmpty(o.name) ? prefab.name : o.name) + " #" + o.id;
            go.transform.position = go.TryGetComponent<Decoration>(out _) ? DepthSorting.DecorPosition(o.position, o.id) : o.position;
            b.objects.Add(go);
            b.parents.Add(o.parent ?? "");
            b.byId[o.id] = go;
            made.Add(new KeyValuePair<StageObject, GameObject>(o, go));
        }

        // 2) ustawienia (po utworzeniu wszystkich – ustawienie może wskazywać inny obiekt etapu)
        var ctx = new StageCodec.Context
        {
            catalog = catalog,
            world = b.data.world,
            objectById = id => { GameObject g; return b.byId.TryGetValue(id, out g) ? g : null; },
            findInScene = b.index.Find,
            warnings = b.warnings
        };
        //    najpierw dodane podobiekty wszystkich obiektów (np. punkty tras), dopiero potem ustawienia
        var begun = new List<StageCodec.Applying>();
        foreach (var kv in made)
        {
            ctx.label = "Obiekt nr " + kv.Key.id + " („" + kv.Key.name + "”)";
            try { begun.Add(StageCodec.BeginApply(kv.Value, kv.Key, ctx)); }
            catch (Exception ex)
            {
                b.Warn(ctx.label + ": podobiekty i ustawienia nie zostały nałożone (" + ex.GetType().Name + ": " + ex.Message + ")");
            }
        }
        foreach (var a in begun)
        {
            try { StageCodec.FinishApply(a); }
            catch (Exception ex)
            {
                b.Warn(a.Label + ": ustawienia nie zostały nałożone (" + ex.GetType().Name + ": " + ex.Message + ")");
            }
        }

        var slippery = b.index.Find(MapElements.Slippery)?.GetComponent<Tilemap>();
        var buildFields = b.index.Find(MapElements.BuildFields)?.GetComponent<Tilemap>();
        var animationVariants = new Dictionary<RuntimeAnimatorController, RuntimeAnimatorController>();
        foreach (var go in b.objects)
        {
            WorldAssetVisuals.Apply(go, catalog, b.data.world, animationVariants);
        }
        foreach (var pair in b.byId)
            if (pair.Value != null && pair.Value.TryGetComponent<Hole>(out var hole))
                hole.ConfigureAppearance(HoleSurfaceAppearance.Resolve(catalog, b.data.world, pair.Value.transform.position, slippery, buildFields), pair.Key);
    }

    // ------------------------------------------------------------------
    //  Krok 2: włączenie
    // ------------------------------------------------------------------

    public static void Activate(Built b)
    {
        if (b == null || b.activated) return;
        b.activated = true;

        // przeszkody z kafelków muszą być widoczne dla fizyki, zanim siatka tras przeliczy się od nowa
        foreach (var col in b.index.All<TilemapCollider2D>())
        {
            try { col.ProcessTilemapChanges(); }
            catch (Exception ex) { Debug.LogException(ex); }
        }
        Physics2D.SyncTransforms();
        FitGraph(b);

        // Wszystkie obiekty etapu budzą się naraz – tak jak przy ładowaniu zwykłej sceny: każdy skrypt w Awake
        // widzi już pozostałe obiekty etapu (np. przez FindObjectsOfType), a kolejność Awake jest taka jak zawsze.
        if (b.holder != null)
        {
            try { b.holder.SetActive(true); }
            catch (Exception ex) { Debug.LogException(ex); }
        }

        // potem każdy trafia na swoje miejsce w hierarchii sceny (pozycja na mapie się nie zmienia)
        var parentCache = new Dictionary<string, Transform>();
        for (int i = 0; i < b.objects.Count; i++)
        {
            var go = b.objects[i];
            if (go == null) continue;

            Transform parent = null;
            string p = b.parents[i];
            if (!string.IsNullOrEmpty(p) && !parentCache.TryGetValue(p, out parent))
            {
                var pg = b.index.Find(p);
                parent = pg != null ? pg.transform : null;
                parentCache[p] = parent;
                if (parent == null) b.Warn("W scenie nie ma obiektu „" + p + "” – obiekty z tego miejsca trafiły na najwyższy poziom.");
            }

            try { go.transform.SetParent(parent, true); }
            catch (Exception ex) { Debug.LogException(ex, go); }
        }

        // pusty obiekt pomocniczy usuwamy od razu (żeby zapis gry go nie zapamiętał)
        if (b.holder != null)
        {
            if (b.holder.transform.childCount == 0) UnityEngine.Object.DestroyImmediate(b.holder);
            else b.holder.name = "StageContent";
        }
    }

    /// <summary>Siatka tras A* obejmuje całą mapę (z zapasem) i jest przeliczana od nowa.</summary>
    private static void FitGraph(Built b)
    {
        if (!b.hasBounds) return;
        var astar = AstarPath.active;
        if (astar == null || astar.data == null) { b.Warn("Brak AstarPath w scenie – siatka tras nie została dopasowana do mapy."); return; }
        GridGraph gg = astar.data.gridGraph;
        if (gg == null) { b.Warn("AstarPath nie ma siatki (GridGraph) – trasy nie zostały dopasowane do mapy."); return; }
        if (!gg.is2D || Mathf.Abs(gg.nodeSize - 1f) > 0.001f)
        {
            b.Warn("Siatka tras nie jest 2D z polem 1×1 – nie zmieniam jej rozmiaru.");
            return;
        }

        int width = b.max.x - b.min.x + 1 + GraphMargin * 2;
        int depth = b.max.y - b.min.y + 1 + GraphMargin * 2;
        gg.center = new Vector3((b.min.x + b.max.x + 1) / 2f, (b.min.y + b.max.y + 1) / 2f, gg.center.z);
        gg.SetDimensions(width, depth, 1f);
        try { astar.Scan(); }
        catch (Exception ex) { Debug.LogException(ex); }
    }
}
