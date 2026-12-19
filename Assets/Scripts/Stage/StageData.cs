using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// ETAP JAKO DANE. Wszystko, co składa się na jeden etap: kafelki, obiekty (z ustawieniami), ukryte przedmioty
/// i początek kamery. Zapisywane do pliku JSON (ToJson / FromJson) i wczytywane przez scenę „Stage” (StageLoader).
/// Te same dane będzie zmieniał edytor map w grze.
///
/// Jak czytać plik:
///  - "layers": warstwy kafelków. "tiles" to lista użytych kafelków (numer 1 = pierwszy wpis, 0 = puste pole),
///    "rows" to rzędy: y, x pierwszego pola i numery kafelków kolejnych pól w prawo.
///  - "objects": obiekty etapu. Każdy ma stały numer "id" (po nim rozpoznaje go zapis gry), prefab, pozycję
///    i listę "set" – ustawień różnych od prefabu (c = komponent, f = pole, v = wartość, p = podobiekt).
///    "children" to dodane podobiekty, np. punkty trasy.
///  - "hidden": przedmioty ukryte w kopcach i skałach.
/// </summary>
public sealed class StageData
{
    public const string FormatName = "ToysRevolutionStage";
    public const int CurrentVersion = 1;

    public int version = CurrentVersion;
    public string name = "";

    /// <summary>Miejsce w kampanii (jak w CampaignData): kraina od 0 i numer etapu; -1 / 0 = etap spoza kampanii.</summary>
    public int world = -1;
    public int stage = 0;

    /// <summary>Obszar mapy w polach: lewy dolny róg i rozmiar.</summary>
    public Vector2Int origin;
    public Vector2Int size;

    public bool hasCamera;
    public Vector2 cameraPosition;
    public float cameraZoom;
    /// <summary>Początek kamery wyliczany przez edytor map przy każdym zapisie (środek na pierwszym żołnierzu), a nie ustawiony ręcznie.</summary>
    public bool cameraAuto;

    /// <summary>Numer dla następnego nowego obiektu (numery nie są używane ponownie).</summary>
    public int nextId = 1;

    public List<StageLayer> layers = new List<StageLayer>();
    public List<StageObject> objects = new List<StageObject>();
    public List<StageHidden> hidden = new List<StageHidden>();

    public StageLayer FindLayer(string path)
    {
        for (int i = 0; i < layers.Count; i++)
            if (layers[i].path == path) return layers[i];
        return null;
    }

    public int TileCount
    {
        get
        {
            int n = 0;
            foreach (var l in layers) n += l.tiles.Count;
            return n;
        }
    }

    // ------------------------------------------------------------------
    //  Zapis do JSON
    // ------------------------------------------------------------------

    private const int RowGap = 5;   // dłuższa przerwa w rzędzie zaczyna nowy odcinek (żeby nie zapisywać długich ciągów zer)

    public string ToJson()
    {
        var root = StageJson.Obj(
            "format", FormatName,
            "version", version,
            "name", name ?? "",
            "world", world,
            "stage", stage,
            "origin", V2I(origin),
            "size", V2I(size));
        if (hasCamera)
        {
            var cam = StageJson.Obj("position", StageJson.Arr(cameraPosition.x, cameraPosition.y), "zoom", cameraZoom);
            if (cameraAuto) cam["auto"] = true;
            root["camera"] = cam;
        }
        root["nextId"] = nextId;

        var jl = new List<object>();
        foreach (var layer in layers) jl.Add(LayerToJson(layer));
        root["layers"] = jl;

        var jo = new List<object>();
        foreach (var o in objects) jo.Add(ObjectToJson(o));
        root["objects"] = jo;

        var jh = new List<object>();
        foreach (var h in hidden) jh.Add(StageJson.Obj("cell", V2I(h.cell), "prefab", h.prefab));
        root["hidden"] = jh;

        return StageJson.Write(root, true);
    }

    private static object LayerToJson(StageLayer layer)
    {
        var palette = new List<object>();
        var index = new Dictionary<string, int>();
        var rows = new SortedDictionary<int, List<KeyValuePair<int, int>>>();
        foreach (var kv in layer.tiles)
        {
            if (string.IsNullOrEmpty(kv.Value)) continue;
            int id;
            if (!index.TryGetValue(kv.Value, out id))
            {
                palette.Add(kv.Value);
                id = palette.Count;
                index[kv.Value] = id;
            }
            List<KeyValuePair<int, int>> row;
            if (!rows.TryGetValue(kv.Key.y, out row)) rows[kv.Key.y] = row = new List<KeyValuePair<int, int>>();
            row.Add(new KeyValuePair<int, int>(kv.Key.x, id));
        }

        var jr = new List<object>();
        foreach (var kv in rows)
        {
            var row = kv.Value;
            row.Sort((a, b) => a.Key.CompareTo(b.Key));
            int i = 0;
            while (i < row.Count)
            {
                int x0 = row[i].Key;
                var t = new List<object>();
                int x = x0;
                while (i < row.Count && row[i].Key - x <= RowGap)
                {
                    while (x < row[i].Key) { t.Add(0); x++; }
                    t.Add(row[i].Value);
                    x++;
                    i++;
                }
                jr.Add(StageJson.Obj("y", kv.Key, "x", x0, "t", t));
            }
        }
        return StageJson.Obj("path", layer.path, "tiles", palette, "rows", jr);
    }

    private static object ObjectToJson(StageObject o)
    {
        var d = StageJson.Obj("id", o.id, "prefab", o.prefab, "name", o.name ?? "");
        if (!string.IsNullOrEmpty(o.parent)) d["parent"] = o.parent;
        d["pos"] = V3(o.position);
        if (o.props.Count > 0)
        {
            var l = new List<object>();
            foreach (var p in o.props)
            {
                var jp = new Dictionary<string, object>();
                if (!string.IsNullOrEmpty(p.path)) jp["p"] = p.path;
                jp["c"] = p.component;
                if (p.index != 0) jp["i"] = p.index;
                jp["f"] = p.field;
                jp["v"] = p.value;
                l.Add(jp);
            }
            d["set"] = l;
        }
        if (o.children.Count > 0)
        {
            var l = new List<object>();
            foreach (var c in o.children)
            {
                var jc = new Dictionary<string, object>();
                if (!string.IsNullOrEmpty(c.parent)) jc["in"] = c.parent;
                jc["name"] = c.name;
                jc["pos"] = V3(c.localPosition);
                jc["order"] = c.siblingIndex;
                l.Add(jc);
            }
            d["children"] = l;
        }
        return d;
    }

    // ------------------------------------------------------------------
    //  Odczyt z JSON
    // ------------------------------------------------------------------

    /// <summary>Rzuca FormatException z opisem po polsku, gdy plik nie jest poprawnym etapem.</summary>
    public static StageData FromJson(string json)
    {
        var root = StageJson.AsObj(StageJson.Parse(json));
        if (root == null || StageJson.GetString(root, "format") != FormatName)
            throw new FormatException("To nie jest plik etapu Toys Revolution.");

        var s = new StageData();
        s.version = StageJson.GetInt(root, "version", 1);
        if (s.version > CurrentVersion)
            throw new FormatException("Etap zapisano w nowszej wersji gry (format " + s.version + ").");
        s.name = StageJson.GetString(root, "name", "");
        s.world = StageJson.GetInt(root, "world", -1);
        s.stage = StageJson.GetInt(root, "stage", 0);
        s.origin = ToV2I(StageJson.Get(root, "origin"));
        s.size = ToV2I(StageJson.Get(root, "size"));

        var cam = StageJson.AsObj(StageJson.Get(root, "camera"));
        if (cam != null)
        {
            s.hasCamera = true;
            var p = StageJson.AsList(StageJson.Get(cam, "position"));
            if (p != null && p.Count >= 2) s.cameraPosition = new Vector2(StageJson.ToFloat(p[0]), StageJson.ToFloat(p[1]));
            s.cameraZoom = StageJson.GetFloat(cam, "zoom", 5f);
            s.cameraAuto = StageJson.GetBool(cam, "auto");
        }

        var jl = StageJson.AsList(StageJson.Get(root, "layers"));
        if (jl != null)
            foreach (var item in jl)
            {
                var layer = LayerFromJson(StageJson.AsObj(item));
                if (layer != null) s.layers.Add(layer);
            }

        int maxId = 0;
        var jo = StageJson.AsList(StageJson.Get(root, "objects"));
        if (jo != null)
            foreach (var item in jo)
            {
                var o = ObjectFromJson(StageJson.AsObj(item));
                if (o == null) continue;
                s.objects.Add(o);
                if (o.id > maxId) maxId = o.id;
            }

        var jh = StageJson.AsList(StageJson.Get(root, "hidden"));
        if (jh != null)
            foreach (var item in jh)
            {
                var d = StageJson.AsObj(item);
                if (d == null) continue;
                s.hidden.Add(new StageHidden { cell = ToV2I(StageJson.Get(d, "cell")), prefab = StageJson.GetString(d, "prefab", "") });
            }

        s.nextId = Mathf.Max(StageJson.GetInt(root, "nextId", 1), maxId + 1);
        return s;
    }

    private static StageLayer LayerFromJson(Dictionary<string, object> d)
    {
        if (d == null) return null;
        var layer = new StageLayer { path = StageJson.GetString(d, "path", "") };
        var palette = StageJson.AsList(StageJson.Get(d, "tiles"));
        var rows = StageJson.AsList(StageJson.Get(d, "rows"));
        if (palette == null || rows == null) return layer;
        foreach (var item in rows)
        {
            var row = StageJson.AsObj(item);
            if (row == null) continue;
            int y = StageJson.GetInt(row, "y");
            int x = StageJson.GetInt(row, "x");
            var t = StageJson.AsList(StageJson.Get(row, "t"));
            if (t == null) continue;
            for (int i = 0; i < t.Count; i++)
            {
                int id = StageJson.ToInt(t[i]);
                if (id <= 0 || id > palette.Count) continue;
                if (palette[id - 1] is string key) layer.tiles[new Vector2Int(x + i, y)] = key;
            }
        }
        return layer;
    }

    private static StageObject ObjectFromJson(Dictionary<string, object> d)
    {
        if (d == null) return null;
        var o = new StageObject
        {
            id = StageJson.GetInt(d, "id"),
            prefab = StageJson.GetString(d, "prefab", ""),
            name = StageJson.GetString(d, "name", ""),
            parent = StageJson.GetString(d, "parent", ""),
            position = ToV3(StageJson.Get(d, "pos"))
        };
        var set = StageJson.AsList(StageJson.Get(d, "set"));
        if (set != null)
            foreach (var item in set)
            {
                var jp = StageJson.AsObj(item);
                if (jp == null) continue;
                o.props.Add(new StageProp
                {
                    path = StageJson.GetString(jp, "p", ""),
                    component = StageJson.GetString(jp, "c", ""),
                    index = StageJson.GetInt(jp, "i"),
                    field = StageJson.GetString(jp, "f", ""),
                    value = StageJson.Get(jp, "v")
                });
            }
        var kids = StageJson.AsList(StageJson.Get(d, "children"));
        if (kids != null)
            foreach (var item in kids)
            {
                var jc = StageJson.AsObj(item);
                if (jc == null) continue;
                o.children.Add(new StageChild
                {
                    parent = StageJson.GetString(jc, "in", ""),
                    name = StageJson.GetString(jc, "name", "Point"),
                    localPosition = ToV3(StageJson.Get(jc, "pos")),
                    siblingIndex = StageJson.GetInt(jc, "order", -1)
                });
            }
        return o;
    }

    // ------------------------------------------------------------------
    //  Drobne zamiany
    // ------------------------------------------------------------------

    public static List<object> V2I(Vector2Int v) { return StageJson.Arr(v.x, v.y); }
    public static List<object> V3(Vector3 v) { return StageJson.Arr(v.x, v.y, v.z); }

    public static Vector2Int ToV2I(object v)
    {
        var l = StageJson.AsList(v);
        if (l == null || l.Count < 2) return Vector2Int.zero;
        return new Vector2Int(StageJson.ToInt(l[0]), StageJson.ToInt(l[1]));
    }

    public static Vector3 ToV3(object v)
    {
        var l = StageJson.AsList(v);
        if (l == null || l.Count < 2) return Vector3.zero;
        return new Vector3(StageJson.ToFloat(l[0]), StageJson.ToFloat(l[1]), l.Count > 2 ? StageJson.ToFloat(l[2]) : 0f);
    }
}

/// <summary>Jedna warstwa kafelków (Tilemap w scenie, np. „Grid/Ground”): pole → klucz kafelka z katalogu.</summary>
public sealed class StageLayer
{
    public string path = "";
    public Dictionary<Vector2Int, string> tiles = new Dictionary<Vector2Int, string>();
}

/// <summary>Jeden obiekt etapu: prefab z katalogu, pozycja i ustawienia różne od prefabu.</summary>
public sealed class StageObject
{
    public int id;
    public string prefab = "";
    public string name = "";
    /// <summary>Obiekt nadrzędny w scenie (np. „Grid/Switches”); puste = najwyższy poziom.</summary>
    public string parent = "";
    public Vector3 position;
    public List<StageProp> props = new List<StageProp>();
    public List<StageChild> children = new List<StageChild>();

    public StageProp FindProp(string component, string field, string path = "")
    {
        for (int i = 0; i < props.Count; i++)
        {
            var p = props[i];
            if (p.component == component && p.field == field && (p.path ?? "") == (path ?? "")) return p;
        }
        return null;
    }
}

/// <summary>Jedno ustawienie obiektu: pole komponentu (na obiekcie głównym albo podobiekcie „path”) i jego wartość.</summary>
public sealed class StageProp
{
    public string path = "";
    public string component = "";
    public int index;
    public string field = "";
    public object value;
}

/// <summary>Podobiekt dodany do obiektu z prefabu (np. punkt trasy): gdzie, nazwa, pozycja i kolejność wśród rodzeństwa.</summary>
public sealed class StageChild
{
    public string parent = "";
    public string name = "";
    public Vector3 localPosition;
    public int siblingIndex = -1;
}

/// <summary>Przedmiot ukryty w kopcu albo skale: pole i prefab przedmiotu z katalogu.</summary>
public sealed class StageHidden
{
    public Vector2Int cell;
    public string prefab = "";
}
