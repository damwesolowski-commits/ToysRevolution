using Pathfinding;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// Dopasowuje obszar mapy do wszystkich kafelków w otwartej scenie:
///  1. siatka tras A* (GridGraph) obejmuje każdy kafelek (plus margines) i jest przeliczana,
///  2. granice kamery (CameraController: minPosition / maxPosition) obejmują całą mapę,
///  3. dane siatki są wypiekane od nowa (to samo co „Tools → Bake Grid Data”).
/// Menu: „Toys Revolution → Dopasuj obszar mapy do kafelków”. Po użyciu zapisz scenę (Cmd+S).
/// Przy każdym wejściu w Play sprawdza, czy mapa mieści się w siatce tras i w granicach kamery;
/// jeśli nie – dopasowuje je sama (wtedy po zakończeniu gry warto zapisać scenę).
/// </summary>
[InitializeOnLoad]
public static class MapAreaFitter
{
    private const int GraphMargin = 1;     // pola zapasu siatki tras wokół mapy
    private const float CameraMargin = 2f; // pola zapasu kamery wokół mapy

    static MapAreaFitter()
    {
        EditorApplication.playModeStateChanged += s =>
        {
            if (s == PlayModeStateChange.ExitingEditMode) FitIfNeeded();
        };
    }

    [MenuItem("Toys Revolution/Dopasuj obszar mapy do kafelków")]
    public static void Fit()
    {
        if (!TryGetMapBounds(out Vector2Int min, out Vector2Int max))
        {
            Debug.LogWarning("[Mapa] W otwartej scenie nie ma żadnych kafelków.");
            return;
        }

        string report = "[Mapa] Kafelki zajmują x od " + min.x + " do " + max.x + ", y od " + min.y + " do " + max.y +
                        " (" + (max.x - min.x + 1) + "×" + (max.y - min.y + 1) + " pól).";

        // 1) siatka tras A*
        var astar = Object.FindAnyObjectByType<AstarPath>();
        GridGraph gg = astar != null && astar.data != null ? astar.data.gridGraph : null;
        if (gg == null)
        {
            Debug.LogWarning("[Mapa] Nie znaleziono AstarPath z siatką (GridGraph) w scenie – siatka tras bez zmian.");
        }
        else if (!gg.is2D || Mathf.Abs(gg.nodeSize - 1f) > 0.001f)
        {
            Debug.LogWarning("[Mapa] Siatka tras nie jest 2D z polem 1×1 – nie zmieniam jej automatycznie, ustaw ją ręcznie w AstarPath.");
        }
        else
        {
            Undo.RecordObject(astar, "Dopasuj obszar mapy");
            int width = max.x - min.x + 1 + GraphMargin * 2;
            int depth = max.y - min.y + 1 + GraphMargin * 2;
            gg.center = new Vector3((min.x + max.x + 1) / 2f, (min.y + max.y + 1) / 2f, gg.center.z);
            gg.SetDimensions(width, depth, 1f);
            astar.data.SetData(astar.data.SerializeGraphs());
            EditorUtility.SetDirty(astar);
            try { astar.Scan(); }
            catch (System.Exception ex) { Debug.LogWarning("[Mapa] Podgląd siatki nie przeliczył się w edytorze (w grze przeliczy się sam): " + ex.Message); }
            report += "\nSiatka tras A*: " + width + "×" + depth + " pól, środek (" + gg.center.x + ", " + gg.center.y + ").";
        }

        // 2) granice kamery
        var cam = Object.FindAnyObjectByType<CameraController>();
        if (cam != null)
        {
            Undo.RecordObject(cam, "Dopasuj obszar mapy");
            cam.minPosition = new Vector2(min.x - CameraMargin, min.y - CameraMargin);
            cam.maxPosition = new Vector2(max.x + 1 + CameraMargin, max.y + 1 + CameraMargin);
            EditorUtility.SetDirty(cam);
            report += "\nGranice kamery: od (" + cam.minPosition.x + ", " + cam.minPosition.y + ") do (" +
                      cam.maxPosition.x + ", " + cam.maxPosition.y + ").";
        }

        // 3) dane siatki
        GridBakeEditor.BakeGridData();
        report += "\nDane siatki (GridData) wypieczone od nowa.";

        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        Debug.Log(report + "\nZapisz scenę (Cmd+S).");
    }

    /// <summary>
    /// Czy GridData sceny nie pasuje do jej kafelków: pole z kafelkiem, którego nie ma w danych, albo kafelek na
    /// warstwie śliskiej / zabijającej bez tej cechy w danych.
    /// </summary>
    private static bool GridDataStale(out string why)
    {
        why = null;
        var tlm = Object.FindAnyObjectByType<TileLogicManager>();
        var grid = tlm != null ? tlm.gridData : null;
        if (grid == null || grid.cells == null) return false;
        int missing = 0, slippery = 0, deadly = 0;
        foreach (var t in Object.FindObjectsByType<UnityEngine.Tilemaps.Tilemap>(FindObjectsSortMode.None))
        {
            string name = t.gameObject.name.ToLowerInvariant();
            if (name.Contains("decor")) continue;   // wypiekanie pomija warstwy ozdób
            bool slip = name.Contains("slippery"), dead = name.Contains("deadly");
            foreach (var pos in t.cellBounds.allPositionsWithin)
            {
                if (t.GetTile(pos) == null) continue;
                GridData.CellData c;
                if (!grid.cells.TryGetValue((Vector2Int)pos, out c) || c == null) { missing++; continue; }
                if (slip && !c.isSlippery) slippery++;
                if (dead && !c.isDeadly && !c.isBridge) deadly++;
            }
        }
        if (missing == 0 && slippery == 0 && deadly == 0) return false;
        why = "pól bez danych: " + missing + ", lodu bez śliskości: " + slippery + ", pól zabijających bez tej cechy: " + deadly;
        return true;
    }

    /// <summary>Prostokąt (w polach) obejmujący wszystkie kafelki wszystkich Tilemap w otwartej scenie.</summary>
    private static bool TryGetMapBounds(out Vector2Int min, out Vector2Int max)
    {
        min = new Vector2Int(int.MaxValue, int.MaxValue);
        max = new Vector2Int(int.MinValue, int.MinValue);
        bool any = false;
        foreach (var tm in Object.FindObjectsByType<Tilemap>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (tm.GetUsedTilesCount() == 0) continue;
            var b = tm.cellBounds;
            foreach (var p in b.allPositionsWithin)
            {
                if (!tm.HasTile(p)) continue;
                any = true;
                if (p.x < min.x) min.x = p.x;
                if (p.y < min.y) min.y = p.y;
                if (p.x > max.x) max.x = p.x;
                if (p.y > max.y) max.y = p.y;
            }
        }
        return any;
    }

    private static void FitIfNeeded()
    {
        try
        {
            if (!TryGetMapBounds(out Vector2Int min, out Vector2Int max)) return;
            bool need = false;

            var astar = Object.FindAnyObjectByType<AstarPath>();
            GridGraph gg = astar != null && astar.data != null ? astar.data.gridGraph : null;
            if (gg != null && gg.is2D && Mathf.Abs(gg.nodeSize - 1f) < 0.001f)
            {
                float gMinX = gg.center.x - gg.width / 2f, gMaxX = gg.center.x + gg.width / 2f;
                float gMinY = gg.center.y - gg.depth / 2f, gMaxY = gg.center.y + gg.depth / 2f;
                if (min.x < gMinX || max.x + 1 > gMaxX || min.y < gMinY || max.y + 1 > gMaxY) need = true;
            }

            var cam = Object.FindAnyObjectByType<CameraController>();
            if (cam != null && (cam.minPosition.x > min.x || cam.minPosition.y > min.y ||
                                cam.maxPosition.x < max.x + 1 || cam.maxPosition.y < max.y + 1)) need = true;

            if (need)
            {
                Debug.Log("[Mapa] Mapa wystaje poza siatkę tras albo granice kamery – dopasowuję automatycznie.");
                Fit();
            }
            else if (GridDataStale(out string why))
            {
                // 21.12.2026: GridData.asset jest jeden dla wszystkich scen – wypieczony w innej scenie (np. mapa 40×40)
                // nie pasował do SampleScene i lód przestał działać. Przed Play sprawdzamy, czy dane pasują do kafelków.
                Debug.Log("[Mapa] Dane siatki (GridData) nie pasują do kafelków tej sceny (" + why + ") – wypiekam je od nowa.");
                GridBakeEditor.BakeGridData();
            }
        }
        catch (System.Exception ex)
        {
            Debug.LogWarning("[Mapa] Automatyczne dopasowanie nie powiodło się: " + ex.Message +
                             " Użyj menu „Toys Revolution → Dopasuj obszar mapy do kafelków”.");
        }
    }
}
