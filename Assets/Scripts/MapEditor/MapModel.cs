using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// ETAP W EDYTORZE MAP. Trzyma dane etapu (StageData – te same, które trafiają do pliku) i wszystkie zmiany robi
/// tak, żeby dało się je cofnąć: kafelki, obiekty, rozmiar mapy. Nie rysuje niczego – o każdej zmianie daje znać
/// zdarzeniami (TileChanged, ObjectAdded…), a widok edytora (MapEditorView) odświeża mapę.
///
/// Zmiany łączą się w kroki: BeginStep … EndStep (np. jedno pociągnięcie pędzlem = jeden krok „Cofnij”).
/// </summary>
public sealed class MapModel
{
    public const int MaxSteps = 200;

    public StageData Data { get; private set; }

    /// <summary>Adres pliku, z którego etap wczytano albo do którego go zapisano (null = jeszcze niezapisany).</summary>
    public string FileRef;

    /// <summary>Czy są zmiany od ostatniego zapisu.</summary>
    public bool Dirty { get; private set; }

    public event Action<string, Vector2Int> TileChanged;   // warstwa, pole
    public event Action<StageObject> ObjectAdded;
    public event Action<StageObject> ObjectRemoved;
    public event Action<StageObject> ObjectMoved;
    public event Action<StageObject> ObjectChanged;        // ustawienia albo podobiekty (np. punkty trasy)
    public event Action<Vector2Int> HiddenChanged;         // przedmiot ukryty na polu
    public event Action BoundsChanged;

    private readonly Dictionary<string, StageLayer> layers = new Dictionary<string, StageLayer>();
    private readonly Dictionary<Vector2Int, List<StageObject>> byCell = new Dictionary<Vector2Int, List<StageObject>>();

    public MapModel(StageData data, string fileRef)
    {
        Data = data ?? new StageData();
        FileRef = fileRef;
        foreach (var l in Data.layers)
            if (l != null && !layers.ContainsKey(l.path)) layers[l.path] = l;
        foreach (var o in Data.objects) Index(o);
        if (Data.size.x <= 0 || Data.size.y <= 0) FitBoundsToContent();
        int maxId = 0;
        foreach (var o in Data.objects) if (o.id > maxId) maxId = o.id;
        if (Data.nextId <= maxId) Data.nextId = maxId + 1;
    }

    /// <summary>Nowy etap: prostokąt wyłożony jednym kafelkiem podłogi.</summary>
    public static StageData NewStage(string name, int world, Vector2Int size, string floorLayer, string floorKey)
    {
        var d = new StageData { name = name ?? "", world = world, stage = 0, origin = Vector2Int.zero, size = size, nextId = 1 };
        var layer = new StageLayer { path = floorLayer };
        if (!string.IsNullOrEmpty(floorKey))
            for (int y = 0; y < size.y; y++)
                for (int x = 0; x < size.x; x++)
                    layer.tiles[new Vector2Int(x, y)] = floorKey;
        d.layers.Add(layer);
        return d;
    }

    // ------------------------------------------------------------------
    //  Odczyt
    // ------------------------------------------------------------------

    public Vector2Int Origin { get { return Data.origin; } }
    public Vector2Int Size { get { return Data.size; } }

    public bool InBounds(Vector2Int c)
    {
        return Inside(c, Data.origin, Data.size);
    }

    public static bool Inside(Vector2Int c, Vector2Int origin, Vector2Int size)
    {
        return c.x >= origin.x && c.y >= origin.y && c.x < origin.x + size.x && c.y < origin.y + size.y;
    }

    public static Vector2Int CellOf(Vector3 position)
    {
        return new Vector2Int(Mathf.FloorToInt(position.x), Mathf.FloorToInt(position.y));
    }

    public static Vector3 CellCenter(Vector2Int c)
    {
        return new Vector3(c.x + 0.5f, c.y + 0.5f, 0f);
    }

    /// <summary>Klucz kafelka na warstwie albo null.</summary>
    public string GetTile(string layer, Vector2Int c)
    {
        StageLayer l;
        string key;
        return layers.TryGetValue(layer, out l) && l.tiles.TryGetValue(c, out key) ? key : null;
    }

    private static readonly List<StageObject> none = new List<StageObject>();

    /// <summary>Obiekty stojące na polu, od najstarszego do najnowszego (ostatni = na wierzchu). Nie zmieniać tej listy.</summary>
    public List<StageObject> ObjectsAt(Vector2Int c)
    {
        List<StageObject> l;
        return byCell.TryGetValue(c, out l) ? l : none;
    }

    /// <summary>Fort zajmujący pole, również poza jego środkowym kafelkiem.</summary>
    internal StageObject FortAt(Vector2Int cell)
    {
        StageObject found = null;
        for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
                foreach (var o in ObjectsAt(cell + new Vector2Int(x, y)))
                    if (MapObjects.Of(o).fort != null && (found == null || o.id > found.id))
                        found = o;
        return found;
    }

    public StageObject Find(int id)
    {
        foreach (var o in Data.objects) if (o.id == id) return o;
        return null;
    }

    /// <summary>Obiekty, które znalazłyby się poza mapą o podanym położeniu i rozmiarze.</summary>
    public List<StageObject> ObjectsOutside(Vector2Int origin, Vector2Int size)
    {
        var list = new List<StageObject>();
        foreach (var o in Data.objects)
        {
            var cell = CellOf(o.position);
            var extent = MapObjects.Of(o).fort != null ? Vector2Int.one : Vector2Int.zero;
            if (!Inside(cell - extent, origin, size) || !Inside(cell + extent, origin, size)) list.Add(o);
        }
        return list;
    }

    // ------------------------------------------------------------------
    //  Historia zmian
    // ------------------------------------------------------------------

    private abstract class Change
    {
        public abstract void Apply(MapModel m, bool undo);
    }

    private sealed class TileChange : Change
    {
        public string layer; public Vector2Int cell; public string before, after;
        public override void Apply(MapModel m, bool undo) { m.WriteTile(layer, cell, undo ? before : after); }
    }

    private sealed class ObjectListChange : Change
    {
        public StageObject obj; public int index; public bool added;
        public override void Apply(MapModel m, bool undo)
        {
            if (added != undo) m.InsertObject(obj, index);
            else m.TakeObject(obj);
        }
    }

    private sealed class ObjectMove : Change
    {
        public StageObject obj; public Vector3 from, to;
        public override void Apply(MapModel m, bool undo) { m.PlaceObject(obj, undo ? from : to); }
    }

    private sealed class BoundsChange : Change
    {
        public Vector2Int fromOrigin, fromSize, toOrigin, toSize;
        public override void Apply(MapModel m, bool undo)
        {
            m.Data.origin = undo ? fromOrigin : toOrigin;
            m.Data.size = undo ? fromSize : toSize;
            if (m.BoundsChanged != null) m.BoundsChanged();
        }
    }

    private sealed class HiddenSet : Change
    {
        public Vector2Int cell; public string before, after;   // klucz prefabu przedmiotu albo null
        public override void Apply(MapModel m, bool undo) { m.WriteHidden(cell, undo ? before : after); }
    }

    private sealed class PropChange : Change
    {
        public StageObject obj; public string path, component, field;
        public bool hadBefore, hasAfter; public object before, after;
        public override void Apply(MapModel m, bool undo)
        {
            m.WriteProp(obj, path, component, field, undo ? hadBefore : hasAfter, undo ? before : after);
        }
    }

    private sealed class PrefabChange : Change
    {
        public StageObject obj; public string beforeKey, beforeName, afterKey, afterName;
        public override void Apply(MapModel m, bool undo)
        {
            obj.prefab = undo ? beforeKey : afterKey;
            obj.name = undo ? beforeName : afterName;
            if (m.ObjectChanged != null) m.ObjectChanged(obj);
        }
    }

    private sealed class ChildrenChange : Change
    {
        public StageObject obj; public List<StageChild> before, after;
        public override void Apply(MapModel m, bool undo)
        {
            obj.children = new List<StageChild>(undo ? before : after);
            if (m.ObjectChanged != null) m.ObjectChanged(obj);
        }
    }

    private sealed class Step
    {
        public string label;
        public readonly List<Change> changes = new List<Change>();
    }

    private readonly List<Step> undo = new List<Step>();
    private readonly List<Step> redo = new List<Step>();
    private Step open;
    private int depth;

    public bool CanUndo { get { return undo.Count > 0; } }
    public bool CanRedo { get { return redo.Count > 0; } }
    public string UndoLabel { get { return undo.Count > 0 ? undo[undo.Count - 1].label : ""; } }
    public string RedoLabel { get { return redo.Count > 0 ? redo[redo.Count - 1].label : ""; } }

    /// <summary>Początek kroku „Cofnij”. Kroki można zagnieżdżać – liczy się najbardziej zewnętrzny.</summary>
    public void BeginStep(string label)
    {
        if (depth++ == 0) open = new Step { label = label ?? "" };
    }

    /// <summary>Koniec kroku. Krok bez zmian nie trafia do historii. Zwraca true, gdy coś się zmieniło.</summary>
    public bool EndStep()
    {
        if (depth == 0) return false;
        if (--depth > 0) return false;
        var s = open;
        open = null;
        if (s == null || s.changes.Count == 0) return false;
        undo.Add(s);
        if (undo.Count > MaxSteps) undo.RemoveAt(0);
        redo.Clear();
        Dirty = true;
        return true;
    }

    private void Record(Change c)
    {
        if (open != null) { open.changes.Add(c); return; }
        // zmiana poza krokiem – własny, jednoelementowy krok
        var s = new Step { label = "" };
        s.changes.Add(c);
        undo.Add(s);
        if (undo.Count > MaxSteps) undo.RemoveAt(0);
        redo.Clear();
        Dirty = true;
    }

    public bool Undo()
    {
        if (depth > 0 || undo.Count == 0) return false;
        var s = undo[undo.Count - 1];
        undo.RemoveAt(undo.Count - 1);
        for (int i = s.changes.Count - 1; i >= 0; i--) s.changes[i].Apply(this, true);
        redo.Add(s);
        Dirty = true;
        return true;
    }

    public bool Redo()
    {
        if (depth > 0 || redo.Count == 0) return false;
        var s = redo[redo.Count - 1];
        redo.RemoveAt(redo.Count - 1);
        for (int i = 0; i < s.changes.Count; i++) s.changes[i].Apply(this, false);
        undo.Add(s);
        Dirty = true;
        return true;
    }

    /// <summary>Po zapisie do pliku.</summary>
    public void MarkSaved(string fileRef)
    {
        FileRef = fileRef;
        Dirty = false;
    }

    /// <summary>Zmiana, której nie da się cofnąć (np. nazwa etapu) – tylko oznacza etap jako zmieniony.</summary>
    public void Touch() { Dirty = true; }

    // ------------------------------------------------------------------
    //  Zmiany (każdą da się cofnąć)
    // ------------------------------------------------------------------

    /// <summary>Kładzie kafelek (key = null zdejmuje). Zwraca true, gdy pole się zmieniło.</summary>
    public bool SetTile(string layer, Vector2Int c, string key)
    {
        if (string.IsNullOrEmpty(layer)) return false;
        if (key != null && key.Length == 0) key = null;
        string before = GetTile(layer, c);
        if (before == key) return false;
        Record(new TileChange { layer = layer, cell = c, before = before, after = key });
        WriteTile(layer, c, key);
        return true;
    }

    public StageObject AddObject(string prefabKey, string name, string parent, Vector3 position)
    {
        var o = new StageObject
        {
            id = Data.nextId++, prefab = prefabKey ?? "", name = name ?? "", parent = parent ?? "", position = position
        };
        Record(new ObjectListChange { obj = o, index = Data.objects.Count, added = true });
        InsertObject(o, Data.objects.Count);
        return o;
    }

    public bool RemoveObject(StageObject o)
    {
        int index = o != null ? Data.objects.IndexOf(o) : -1;
        if (index < 0) return false;
        Record(new ObjectListChange { obj = o, index = index, added = false });
        TakeObject(o);
        return true;
    }

    public bool MoveObject(StageObject o, Vector3 position)
    {
        if (o == null || !Data.objects.Contains(o)) return false;
        if (o.position == position) return false;
        Record(new ObjectMove { obj = o, from = o.position, to = position });
        PlaceObject(o, position);
        return true;
    }

    /// <summary>
    /// Zmienia położenie i rozmiar mapy. Wszystko, co wypada poza nowy prostokąt (kafelki, obiekty, ukryte przedmioty),
    /// jest usuwane; nowe pola dostają kafelek podłogi. Jeden krok „Cofnij”.
    /// </summary>
    public void Resize(Vector2Int newOrigin, Vector2Int newSize, string floorLayer, string floorKey)
    {
        if (newSize.x < 1 || newSize.y < 1) return;
        if (newOrigin == Data.origin && newSize == Data.size) return;

        BeginStep("Rozmiar mapy");
        var oldOrigin = Data.origin;
        var oldSize = Data.size;

        // 1) kafelki poza nową mapą
        var cut = new List<Vector2Int>();
        foreach (var l in new List<StageLayer>(layers.Values))
        {
            cut.Clear();
            foreach (var kv in l.tiles)
                if (!Inside(kv.Key, newOrigin, newSize)) cut.Add(kv.Key);
            foreach (var c in cut) SetTile(l.path, c, null);
        }

        // 2) obiekty i ukryte przedmioty poza nową mapą
        foreach (var o in ObjectsOutside(newOrigin, newSize)) RemoveObject(o);
        var lost = new List<Vector2Int>();
        foreach (var h in Data.hidden)
            if (!Inside(h.cell, newOrigin, newSize)) lost.Add(h.cell);
        foreach (var c in lost) SetHidden(c, null);

        // 3) nowy prostokąt
        Record(new BoundsChange { fromOrigin = oldOrigin, fromSize = oldSize, toOrigin = newOrigin, toSize = newSize });
        Data.origin = newOrigin;
        Data.size = newSize;
        if (BoundsChanged != null) BoundsChanged();

        // 4) podłoga na nowych polach
        if (!string.IsNullOrEmpty(floorKey) && !string.IsNullOrEmpty(floorLayer))
            for (int y = newOrigin.y; y < newOrigin.y + newSize.y; y++)
                for (int x = newOrigin.x; x < newOrigin.x + newSize.x; x++)
                {
                    var c = new Vector2Int(x, y);
                    if (!Inside(c, oldOrigin, oldSize)) SetTile(floorLayer, c, floorKey);
                }
        EndStep();
    }

    /// <summary>Położenie nowej mapy po zmianie rozmiaru: growX / growY = -1, 0, 1 – strona, po której mapa rośnie albo się kurczy (0 = po równo).</summary>
    public static Vector2Int ResizedOrigin(Vector2Int origin, Vector2Int size, Vector2Int newSize, int growX, int growY)
    {
        int dx = newSize.x - size.x, dy = newSize.y - size.y;
        int ox = growX > 0 ? origin.x : growX < 0 ? origin.x - dx : origin.x - FloorHalf(dx);
        int oy = growY > 0 ? origin.y : growY < 0 ? origin.y - dy : origin.y - FloorHalf(dy);
        return new Vector2Int(ox, oy);
    }

    private static int FloorHalf(int v) { return Mathf.FloorToInt(v / 2f); }

    // ------------------------------------------------------------------
    //  Ustawienia obiektów, podobiekty, ukryte przedmioty
    // ------------------------------------------------------------------

    /// <summary>
    /// Wartość w takiej postaci, w jakiej wróciłaby z pliku etapu (liczby jako double, listy i obiekty jak po odczycie) –
    /// dzięki temu podgląd w edytorze i gra po wczytaniu pliku dostają dokładnie to samo.
    /// </summary>
    public static object Normalize(object value)
    {
        if (value == null || value is bool || value is string || value is double) return value;
        return StageJson.Parse(StageJson.Write(value, false));
    }

    public static string Canon(object value) { return StageJson.Write(Normalize(value), false); }

    /// <summary>Ustawia pole komponentu obiektu (wartość jak w pliku etapu). Zwraca true, gdy coś się zmieniło.</summary>
    public bool SetProp(StageObject o, string path, string component, string field, object value)
    {
        if (o == null || string.IsNullOrEmpty(component) || string.IsNullOrEmpty(field)) return false;
        path = path ?? "";
        value = Normalize(value);
        var p = o.FindProp(component, field, path);
        if (p != null && Canon(p.value) == Canon(value)) return false;
        Record(new PropChange
        {
            obj = o, path = path, component = component, field = field,
            hadBefore = p != null, before = p != null ? p.value : null, hasAfter = true, after = value
        });
        WriteProp(o, path, component, field, true, value);
        return true;
    }

    /// <summary>
    /// Podmienia prefab obiektu (ten sam numer, miejsce i ustawienia), np. strzałka zmienna góra-dół ↔ prawo-lewo.
    /// Ustawienia komponentów, których nowy prefab nie ma, trzeba usunąć osobno (ClearProp).
    /// </summary>
    public bool SetPrefab(StageObject o, string prefabKey, string name)
    {
        if (o == null || string.IsNullOrEmpty(prefabKey) || o.prefab == prefabKey) return false;
        var c = new PrefabChange { obj = o, beforeKey = o.prefab, beforeName = o.name, afterKey = prefabKey, afterName = name ?? o.name };
        Record(c);
        c.Apply(this, false);
        return true;
    }

    /// <summary>Usuwa ustawienie – pole wraca do wartości z prefabu.</summary>
    public bool ClearProp(StageObject o, string path, string component, string field)
    {
        if (o == null) return false;
        path = path ?? "";
        var p = o.FindProp(component, field, path);
        if (p == null) return false;
        Record(new PropChange { obj = o, path = path, component = component, field = field, hadBefore = true, before = p.value });
        WriteProp(o, path, component, field, false, null);
        return true;
    }

    /// <summary>Podmienia listę dodanych podobiektów (np. punkty trasy).</summary>
    public bool SetChildren(StageObject o, List<StageChild> children)
    {
        if (o == null) return false;
        children = children ?? new List<StageChild>();
        if (SameChildren(o.children, children)) return false;
        Record(new ChildrenChange { obj = o, before = new List<StageChild>(o.children), after = new List<StageChild>(children) });
        o.children = new List<StageChild>(children);
        if (ObjectChanged != null) ObjectChanged(o);
        return true;
    }

    private static bool SameChildren(List<StageChild> a, List<StageChild> b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (a[i].parent != b[i].parent || a[i].name != b[i].name || a[i].siblingIndex != b[i].siblingIndex ||
                a[i].localPosition != b[i].localPosition) return false;
        }
        return true;
    }

    /// <summary>Klucz prefabu przedmiotu ukrytego na polu albo null.</summary>
    public string HiddenAt(Vector2Int cell)
    {
        foreach (var h in Data.hidden) if (h.cell == cell) return h.prefab;
        return null;
    }

    /// <summary>Chowa przedmiot na polu (prefabKey = null wyjmuje). Na jednym polu może być schowany jeden przedmiot.</summary>
    public bool SetHidden(Vector2Int cell, string prefabKey)
    {
        if (prefabKey != null && prefabKey.Length == 0) prefabKey = null;
        string before = HiddenAt(cell);
        if (before == prefabKey) return false;
        Record(new HiddenSet { cell = cell, before = before, after = prefabKey });
        WriteHidden(cell, prefabKey);
        return true;
    }

    // ------------------------------------------------------------------
    //  Zapis do danych (bez historii) + powiadomienia
    // ------------------------------------------------------------------

    private void WriteTile(string layer, Vector2Int c, string key)
    {
        StageLayer l;
        if (!layers.TryGetValue(layer, out l))
        {
            if (key == null) return;
            l = new StageLayer { path = layer };
            layers[layer] = l;
            Data.layers.Add(l);
        }
        if (key == null) l.tiles.Remove(c);
        else l.tiles[c] = key;
        if (TileChanged != null) TileChanged(layer, c);
    }

    private void WriteProp(StageObject o, string path, string component, string field, bool has, object value)
    {
        var p = o.FindProp(component, field, path);
        if (!has)
        {
            if (p != null) o.props.Remove(p);
        }
        else if (p != null) p.value = value;
        else o.props.Add(new StageProp { path = path, component = component, field = field, value = value });
        if (ObjectChanged != null) ObjectChanged(o);
    }

    private void WriteHidden(Vector2Int cell, string prefabKey)
    {
        for (int i = Data.hidden.Count - 1; i >= 0; i--)
            if (Data.hidden[i].cell == cell) Data.hidden.RemoveAt(i);
        if (prefabKey != null) Data.hidden.Add(new StageHidden { cell = cell, prefab = prefabKey });
        if (HiddenChanged != null) HiddenChanged(cell);
    }

    private void InsertObject(StageObject o, int index)
    {
        Data.objects.Insert(Mathf.Clamp(index, 0, Data.objects.Count), o);
        Index(o);
        if (ObjectAdded != null) ObjectAdded(o);
    }

    private void TakeObject(StageObject o)
    {
        if (!Data.objects.Remove(o)) return;
        Unindex(o);
        if (ObjectRemoved != null) ObjectRemoved(o);
    }

    private void PlaceObject(StageObject o, Vector3 position)
    {
        Unindex(o);
        o.position = position;
        Index(o);
        if (ObjectMoved != null) ObjectMoved(o);
    }

    private void Index(StageObject o)
    {
        var c = CellOf(o.position);
        List<StageObject> l;
        if (!byCell.TryGetValue(c, out l)) byCell[c] = l = new List<StageObject>();
        l.Add(o);
    }

    private void Unindex(StageObject o)
    {
        var c = CellOf(o.position);
        List<StageObject> l;
        if (!byCell.TryGetValue(c, out l)) return;
        l.Remove(o);
        if (l.Count == 0) byCell.Remove(c);
    }

    private void FitBoundsToContent()
    {
        bool any = false;
        int minX = 0, minY = 0, maxX = 0, maxY = 0;
        foreach (var l in Data.layers)
            foreach (var kv in l.tiles)
            {
                var c = kv.Key;
                if (!any) { minX = maxX = c.x; minY = maxY = c.y; any = true; continue; }
                if (c.x < minX) minX = c.x;
                if (c.x > maxX) maxX = c.x;
                if (c.y < minY) minY = c.y;
                if (c.y > maxY) maxY = c.y;
            }
        if (!any) { Data.origin = Vector2Int.zero; Data.size = new Vector2Int(25, 25); return; }
        Data.origin = new Vector2Int(minX, minY);
        Data.size = new Vector2Int(maxX - minX + 1, maxY - minY + 1);
    }
}
