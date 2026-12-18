using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// Okno „Toys Revolution → Ukryte przedmioty”: chowanie przedmiotów w kopcach (zasypanych dziurach) i pod skałami.
///  1. Wybierz przedmiot (prefab z folderu Prefabs, np. Prefabs/Inventory/Pickaxe albo Prefabs/Objects/Star).
///  2. Włącz „Wstawianie”, kliknij kopiec albo skałę w oknie Scene.
///  Usuwanie: tryb „Usuwanie” w oknie (albo Shift + klik, albo przycisk „Usuń” na liście).
/// Pola z ukrytym przedmiotem mają w oknie Scene ikonę przedmiotu (widoczną zawsze, nie tylko przy otwartym oknie).
/// </summary>
public class HiddenItemsWindow : EditorWindow
{
    private GameObject selectedPrefab;
    private bool placing;
    private int toolMode;   // 0 = chowanie, 1 = usuwanie
    private static readonly string[] ToolModes = { "Chowanie", "Usuwanie" };
    private Vector2 scroll;

    [MenuItem("Toys Revolution/Ukryte przedmioty")]
    private static void Open()
    {
        GetWindow<HiddenItemsWindow>("Ukryte przedmioty");
    }

    private void OnEnable()
    {
        SceneView.duringSceneGui += OnSceneGUI;
    }

    private void OnDisable()
    {
        SceneView.duringSceneGui -= OnSceneGUI;
        placing = false;
    }

    private void OnGUI()
    {
        EditorGUILayout.HelpBox("Przedmiot schowany w kopcu (zasypanej dziurze) pojawia się, gdy Budowniczy go odkopie – kopiec znika, " +
                                "pole staje się zwykłe. Przedmiot pod skałą pojawia się po rozbiciu jej kilofem albo wybuchem.",
                                MessageType.Info);

        selectedPrefab = (GameObject)EditorGUILayout.ObjectField("Przedmiot", selectedPrefab, typeof(GameObject), false);
        if (selectedPrefab != null && !IsPickupPrefab(selectedPrefab))
            EditorGUILayout.HelpBox("To nie jest przedmiot do podniesienia (brak komponentu podnoszenia).", MessageType.Warning);

        EditorGUI.BeginDisabledGroup(Application.isPlaying);
        toolMode = GUILayout.Toolbar(toolMode, ToolModes, GUILayout.Height(24));
        string label = !placing ? "Wstawianie: wyłączone (kliknij, żeby włączyć)"
                     : toolMode == 0 ? "Wstawianie: WŁĄCZONE – klik w Scene chowa przedmiot"
                                     : "Wstawianie: WŁĄCZONE – klik w Scene USUWA ukryty przedmiot";
        placing = GUILayout.Toggle(placing, label, "Button", GUILayout.Height(28));
        EditorGUI.EndDisabledGroup();

        EditorGUILayout.Space();
        var hi = Object.FindAnyObjectByType<HiddenItems>();
        if (hi == null || hi.entries.Count == 0)
        {
            EditorGUILayout.LabelField("W tej scenie nie ma ukrytych przedmiotów.");
            return;
        }

        EditorGUILayout.LabelField("Ukryte przedmioty w scenie: " + hi.entries.Count, EditorStyles.boldLabel);
        scroll = EditorGUILayout.BeginScrollView(scroll);
        int remove = -1;
        for (int i = 0; i < hi.entries.Count; i++)
        {
            var e = hi.entries[i];
            if (e == null) continue;
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("(" + e.cell.x + ", " + e.cell.y + ")  " + KindAt(e.cell), GUILayout.Width(150));
            EditorGUILayout.LabelField(e.prefab != null ? e.prefab.name : "— brak —");
            if (GUILayout.Button("Pokaż", GUILayout.Width(55))) Frame(e.cell);
            if (GUILayout.Button("Usuń", GUILayout.Width(50))) remove = i;
            EditorGUILayout.EndHorizontal();
        }
        EditorGUILayout.EndScrollView();

        if (remove >= 0)
        {
            Undo.RecordObject(hi, "Usuń ukryty przedmiot");
            hi.entries.RemoveAt(remove);
            MarkDirty(hi);
        }
    }

    // ------------------------------------------------------------------
    //  Klikanie w oknie Scene
    // ------------------------------------------------------------------

    private void OnSceneGUI(SceneView view)
    {
        if (!placing || Application.isPlaying) return;
        Event ev = Event.current;

        // przy włączonym wstawianiu klik nie zaznacza obiektów
        HandleUtility.AddDefaultControl(GUIUtility.GetControlID(FocusType.Passive));

        Vector3 world = HandleUtility.GUIPointToWorldRay(ev.mousePosition).origin;
        var cell = new Vector2Int(Mathf.FloorToInt(world.x), Mathf.FloorToInt(world.y));

        // podświetlenie pola pod kursorem
        string kind = KindAt(cell);
        bool removing = toolMode == 1 || ev.shift || (ev.modifiers & EventModifiers.Shift) != 0;
        var hiNow = Object.FindAnyObjectByType<HiddenItems>();
        bool hasItem = hiNow != null && hiNow.Find(cell, true) != null;
        if (removing) Handles.color = hasItem ? new Color(1f, 0.55f, 0.1f, 0.95f) : new Color(0.6f, 0.6f, 0.6f, 0.6f);
        else Handles.color = kind != null ? new Color(0.2f, 1f, 0.3f, 0.9f) : new Color(1f, 0.3f, 0.3f, 0.9f);
        var c = new Vector3(cell.x + 0.5f, cell.y + 0.5f, 0f);
        Handles.DrawWireCube(c, new Vector3(1f, 1f, 0f));
        if (ev.type == EventType.MouseMove || ev.type == EventType.KeyDown || ev.type == EventType.KeyUp) view.Repaint();

        if (ev.type != EventType.MouseDown || ev.button != 0 || ev.alt) return;
        ev.Use();

        if (removing)
        {
            if (hasItem) RemoveAt(cell);
            else view.ShowNotification(new GUIContent("Na tym polu nie ma ukrytego przedmiotu"), 1.2f);
            return;
        }
        if (kind == null)
        {
            view.ShowNotification(new GUIContent("Tu nie ma kopca ani skały"), 1.2f);
            return;
        }
        if (selectedPrefab == null)
        {
            view.ShowNotification(new GUIContent("Najpierw wybierz przedmiot w oknie"), 1.2f);
            return;
        }
        SetAt(cell, selectedPrefab);
    }

    private static void SetAt(Vector2Int cell, GameObject prefab)
    {
        var hi = Object.FindAnyObjectByType<HiddenItems>();
        if (hi == null)
        {
            var go = new GameObject("HiddenItems");
            Undo.RegisterCreatedObjectUndo(go, "Ukryte przedmioty");
            hi = Undo.AddComponent<HiddenItems>(go);
        }
        Undo.RecordObject(hi, "Schowaj przedmiot");
        var e = hi.Find(cell, true);
        if (e == null)
        {
            e = new HiddenItems.Entry { cell = cell };
            hi.entries.Add(e);
        }
        e.prefab = prefab;
        MarkDirty(hi);
    }

    private static void RemoveAt(Vector2Int cell)
    {
        var hi = Object.FindAnyObjectByType<HiddenItems>();
        if (hi == null) return;
        Undo.RecordObject(hi, "Usuń ukryty przedmiot");
        hi.entries.RemoveAll(e => e == null || e.cell == cell);
        MarkDirty(hi);
    }

    private static void MarkDirty(HiddenItems hi)
    {
        EditorUtility.SetDirty(hi);
        EditorSceneManager.MarkSceneDirty(hi.gameObject.scene);
        SceneView.RepaintAll();
    }

    private static void Frame(Vector2Int cell)
    {
        var view = SceneView.lastActiveSceneView;
        if (view == null) return;
        view.LookAt(new Vector3(cell.x + 0.5f, cell.y + 0.5f, 0f));
    }

    // ------------------------------------------------------------------
    //  Co jest na polu
    // ------------------------------------------------------------------

    /// <summary>„kopiec”, „skała” (każdy kafelek, który rozbija kilof) albo null.</summary>
    internal static string KindAt(Vector2Int cell)
    {
        foreach (var hole in Object.FindObjectsByType<Hole>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            Vector3 p = hole.transform.position;
            if (Mathf.FloorToInt(p.x) == cell.x && Mathf.FloorToInt(p.y) == cell.y)
                return hole.startOpen ? null : "kopiec";
        }

        var config = Breakables();
        if (config == null) return null;
        foreach (var map in Object.FindObjectsByType<Tilemap>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            var tile = map.GetTile(new Vector3Int(cell.x, cell.y, 0));
            if (tile != null && config.TryGetEntry(tile, out var entry, out _))
                return string.IsNullOrEmpty(entry.label) ? "skała" : entry.label.ToLower();
        }
        return null;
    }

    private static BreakableTilesConfig breakables;

    private static BreakableTilesConfig Breakables()
    {
        if (breakables != null) return breakables;
        foreach (var guid in AssetDatabase.FindAssets("t:BreakableTilesConfig"))
        {
            breakables = AssetDatabase.LoadAssetAtPath<BreakableTilesConfig>(AssetDatabase.GUIDToAssetPath(guid));
            if (breakables != null) break;
        }
        return breakables;
    }

    private static bool IsPickupPrefab(GameObject go)
    {
        return go.GetComponentInChildren<GridPickupBase>(true) != null;
    }
}

/// <summary>Ikony ukrytych przedmiotów w oknie Scene (zawsze, gdy w scenie jest obiekt HiddenItems).</summary>
[InitializeOnLoad]
public static class HiddenItemsSceneDrawer
{
    static HiddenItemsSceneDrawer()
    {
        SceneView.duringSceneGui += Draw;
    }

    private static void Draw(SceneView view)
    {
        if (Application.isPlaying || Event.current.type != EventType.Repaint) return;
        var hi = Object.FindAnyObjectByType<HiddenItems>();
        if (hi == null || hi.entries.Count == 0) return;

        Handles.BeginGUI();
        foreach (var e in hi.entries)
        {
            if (e == null) continue;
            Vector3 center = new Vector3(e.cell.x + 0.5f, e.cell.y + 0.5f, 0f);
            Vector2 a = HandleUtility.WorldToGUIPoint(center + new Vector3(-0.32f, 0.32f, 0f));
            Vector2 b = HandleUtility.WorldToGUIPoint(center + new Vector3(0.32f, -0.32f, 0f));
            var rect = Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
            if (rect.width < 4f) continue;

            // jasne kółko pod ikoną, żeby było widać ją na skale
            Color old = GUI.color;
            GUI.color = new Color(1f, 0.95f, 0.6f, 0.75f);
            GUI.DrawTexture(rect, EditorGUIUtility.whiteTexture, ScaleMode.StretchToFill, true, 0f, GUI.color, 0f, rect.width * 0.5f);
            GUI.color = old;

            Sprite icon = IconOf(e.prefab);
            if (icon != null)
            {
                Texture2D tex = icon.texture;
                Rect tr = icon.textureRect;
                var uv = new Rect(tr.x / tex.width, tr.y / tex.height, tr.width / tex.width, tr.height / tex.height);
                var inner = new Rect(rect.x + rect.width * 0.12f, rect.y + rect.height * 0.12f, rect.width * 0.76f, rect.height * 0.76f);
                GUI.DrawTextureWithTexCoords(inner, tex, uv, true);
            }
            else
            {
                GUI.Label(rect, "?", EditorStyles.boldLabel);
            }
        }
        Handles.EndGUI();
    }

    private static Sprite IconOf(GameObject prefab)
    {
        if (prefab == null) return null;
        var sr = prefab.GetComponentInChildren<SpriteRenderer>(true);
        return sr != null ? sr.sprite : null;
    }
}
