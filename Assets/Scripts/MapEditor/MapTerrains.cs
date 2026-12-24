using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Jeden TEREN AUTOMATYCZNY edytora map: zestaw kafelków, z którego edytor sam wybiera pasujący do sąsiednich pól.
/// Są dwa rodzaje:
///  - zwykły (droga): kafelki zestawu leżą na warstwie podłoża i same są terenem – brzeg (trawa) jest narysowany
///    na polu drogi, od strony pól, które drogą nie są,
///  - brzeg (woda, przepaść): terenem jest kafelek bazowy (np. „Water” na warstwie zabójczych pól), a zestaw to
///    przezroczyste nakładki brzegu kładzione na tym samym polu, na warstwie podłoża.
///
///  - klif (wzniesienie): autor maluje pola, które mają być wyżej, a edytor stawia skarpy na brzegowych polach
///    wzniesienia – kafelek ze skarpą od strony niższych pól. Środek wzniesienia to zwykła podłoga (nie ma kafelka
///    „bez brzegu”), więc wysokości pól nie są nigdzie zapisane: edytor wylicza je z samych skarp (ComputeHeights).
///    Pociągnięcie zaczęte na wzniesieniu buduje kolejne piętro, gumka obniża o jedno (MapTerrainPass.Raise / Lower).
///
/// Kształt kafelka to 8 bitów: cztery boki (lewo, góra, prawo, dół) i cztery narożniki. Narożnik liczy się tylko wtedy,
/// gdy żaden z dwóch boków przy nim nie ma brzegu (bok zakrywa swoje rogi) – stąd pełny zestaw ma 47 kształtów.
/// </summary>
public sealed class MapTerrain
{
    public const int Left = 1, Up = 2, Right = 4, Down = 8;
    public const int CornerLU = 16, CornerRU = 32, CornerLD = 64, CornerRD = 128;

    public string id;          // „auto:Forest_Road” – pod tym kluczem element terenu jest w palecie
    public string name;        // nazwa w palecie, np. „Droga”
    public bool overlay;       // true = brzeg nakładany na pole z kafelkiem bazowym
    public bool height;        // true = klif: skarpy na brzegu wzniesienia, kształt zależy od wysokości sąsiednich pól
    public MapHeights heights; // klif: wysokości pól policzone ostatnio (ComputeHeights) – z nich liczy się Needed
    public string layer;       // warstwa kafelków zestawu
    public string baseLayer;   // brzeg: warstwa kafelka bazowego
    public string baseKey;     // brzeg: klucz kafelka bazowego
    public int order;          // kolejność w palecie (jak w tabeli zasad)

    /// <summary>Kafelki zestawu (klucze katalogu).</summary>
    public readonly List<string> keys = new List<string>();

    private readonly HashSet<string> set = new HashSet<string>();
    private readonly string[] exact = new string[256];    // kształt → kafelek, który ma dokładnie ten kształt
    private readonly string[] chosen = new string[256];   // kształt → kafelek używany (dokładny albo najbliższy)
    private readonly bool[] chosenDone = new bool[256];
    private readonly Dictionary<string, int> shapeOf = new Dictionary<string, int>();   // kafelek → jego kształt

    /// <summary>Klif: kafelki schodów tej krainy – część nazwy po „_Stairs_” (np. „1A1”, „2B3”) → klucz kafelka.</summary>
    public readonly Dictionary<string, string> stairs = new Dictionary<string, string>();
    private readonly Dictionary<string, string> stairPart = new Dictionary<string, string>();   // klucz kafelka → część

    public void AddStairs(string part, string key)
    {
        stairs[part] = key;
        stairPart[key] = part;
    }

    /// <summary>Część schodów, którą jest kafelek („1B3”…), albo null.</summary>
    public string StairPart(string key)
    {
        string part;
        return key != null && stairPart.TryGetValue(key, out part) ? part : null;
    }

    /// <summary>
    /// Środek schodów (kafelek „B”, po którym się chodzi): rodzaj schodów 1 = na dolnej skarpie, 2 = na prawej,
    /// 3 = na lewej, 4 = na górnej; 0 = to nie środek. Rodzaj to pierwsza cyfra części nazwy („3B3”).
    /// </summary>
    public int StairMiddle(string key)
    {
        string part = StairPart(key);
        if (part == null || part.Length < 2 || part[1] != 'B') return 0;
        int type = part[0] - '0';
        return type >= 1 && type <= 4 ? type : 0;
    }

    /// <summary>Rodzaj schodów dla skarpy o podanym kształcie (1–4) albo 0, gdy to nie prosta skarpa.</summary>
    public static int StairType(int shape)
    {
        return shape == Down ? 1 : shape == Right ? 2 : shape == Left ? 3 : shape == Up ? 4 : 0;
    }

    private bool IsStairEnd(string key)
    {
        string part = StairPart(key);
        return part != null && part.Length >= 2 && (part[1] == 'A' || part[1] == 'C');
    }

    private string Stair(string part)
    {
        string key;
        return stairs.TryGetValue(part, out key) ? key : null;
    }

    /// <summary>Klif: czy na polu o takim kształcie skarpy mogą stać schody (prosta skarpa z jednej strony).</summary>
    public static bool StairsFit(int shape) { return StairType(shape) != 0; }

    /// <summary>Czy kraina ma grafiki schodów dla skarpy o tym kształcie.</summary>
    public bool HasStairsFor(int shape) { return StairsFit(shape) && StairMiddleTile(shape, false) != null; }

    /// <summary>Klif: kształt skarpy, jaki powinno mieć pole przy podanych wysokościach (0 = pole bez skarpy).</summary>
    public int ShapeAt(MapHeights map, Vector2Int c)
    {
        heights = map;
        return NeededByHeight(c);
    }

    /// <summary>Kafelek środka schodów dla skarpy o podanym kształcie; road = wariant z drogą.</summary>
    public string StairMiddleTile(int shape, bool road)
    {
        int type = StairType(shape);
        if (type == 0) return null;
        string t = type.ToString();
        string cross = t + (type == 1 ? "B1" : "B2"), lower = t + (type == 1 ? "B2" : "B1");
        return (road ? Stair(cross) : null) ?? Stair(t + "B3") ?? Stair(lower) ?? Stair(cross);
    }

    /// <summary>
    /// Środek schodów dopasowany do drogi, która do nich dochodzi. Schody na prawej i lewej skarpie przechodzi się
    /// w poziomie, więc liczą się pola z lewej i z prawej; na dolnej i górnej – pola nad i pod. Bez drogi: zwykły
    /// środek. Z drogą: kafelek z drogą w tle – cały w drodze, z trawą po jednej stronie albo po obu (droga szeroka
    /// na jedno pole), zależnie od tego, gdzie trawę mają kafelki drogi obok. Części (X = rodzaj schodów 1–4):
    /// XB4 cała droga; XB5 trawa u góry (schody pionowe 2, 3) albo z lewej (poziome 1, 4); XB6 – u dołu / z prawej;
    /// trawa po obu stronach: 1B1, 2B2, 3B2, 4B2; droga tylko po niższej stronie schodów: 1B2, 2B1, 3B1, 4B1.
    /// </summary>
    public string StairMiddleFor(MapModel m, Vector2Int c, int shape)
    {
        int type = StairType(shape);
        if (type == 0) return null;
        bool vertical = type == 2 || type == 3;   // skarpa pionowa (prawa, lewa) – schody przechodzi się w poziomie
        int a, b;   // kształty kafelków drogi po obu stronach schodów (-1 = nie ma drogi): z lewej i z prawej / nad i pod
        a = RoadShapeAt(m, vertical ? new Vector2Int(c.x - 1, c.y) : new Vector2Int(c.x, c.y + 1));
        b = RoadShapeAt(m, vertical ? new Vector2Int(c.x + 1, c.y) : new Vector2Int(c.x, c.y - 1));
        if (a < 0 && b < 0) return StairMiddleTile(shape, false);
        int high = type == 1 || type == 2 ? a : b;   // pole po stronie wzniesienia
        int first = vertical ? Up : Left, second = vertical ? Down : Right;
        bool g1 = (a >= 0 && (a & first) != 0) || (b >= 0 && (b & first) != 0);
        bool g2 = (a >= 0 && (a & second) != 0) || (b >= 0 && (b & second) != 0);
        string t = type.ToString(), part;
        if (high < 0 && g1 && g2) part = t + (type == 1 ? "B2" : "B1");   // wąska droga tylko po niższej stronie schodów
        else if (g1 && g2) part = t + (type == 1 ? "B1" : "B2");
        else if (g1) part = t + "B5";
        else if (g2) part = t + "B6";
        else part = t + "B4";
        return Stair(part) ?? StairMiddleTile(shape, true);
    }

    private static int RoadShapeAt(MapModel m, Vector2Int c)
    {
        if (!m.InBounds(c)) return -1;
        string key = m.GetTile(MapElements.Ground, c);
        if (key == null) return -1;
        foreach (var t in MapTerrains.All)
        {
            int shape;
            if (!t.overlay && !t.height && t.TryShape(key, out shape)) return shape;
            if (!t.overlay && !t.height && t.Contains(key)) return 0;
        }
        return -1;
    }

    // Zakończenie schodów na polu c (o kształcie shape), gdy obok – wzdłuż skarpy – leży środek schodów. Null = to nie zakończenie.
    private string StairEnd(MapModel m, Vector2Int c, int shape)
    {
        if ((shape & Down) != 0 && (shape & Up) == 0)
        {
            // schody na dolnej skarpie: lewe zakończenie ma środek po prawej, prawe – po lewej; na rogu wzniesienia wariant „2”
            if (IsMiddleAt(m, new Vector2Int(c.x + 1, c.y), 1, Down) && (shape & Right) == 0)
                return shape == Down ? Stair("1A1") : shape == (Left | Down) ? Stair("1A2") : null;
            if (IsMiddleAt(m, new Vector2Int(c.x - 1, c.y), 1, Down) && (shape & Left) == 0)
                return shape == Down ? Stair("1C1") : shape == (Right | Down) ? Stair("1C2") : null;
        }
        if (shape == Right || shape == Left)
        {
            // schody na prawej (2) i lewej (3) skarpie: dolne zakończenie ma środek nad sobą, górne – pod sobą
            int type = StairType(shape);
            if (IsMiddleAt(m, new Vector2Int(c.x, c.y + 1), type, shape)) return Stair(type + "A1");
            if (IsMiddleAt(m, new Vector2Int(c.x, c.y - 1), type, shape)) return Stair(type + "C1");
        }
        if (shape == Up)
        {
            // schody na górnej skarpie: lewe zakończenie ma środek po prawej, prawe – po lewej
            if (IsMiddleAt(m, new Vector2Int(c.x + 1, c.y), 4, Up)) return Stair("4A1");
            if (IsMiddleAt(m, new Vector2Int(c.x - 1, c.y), 4, Up)) return Stair("4C1");
        }
        return null;
    }

    private bool IsMiddleAt(MapModel m, Vector2Int c, int type, int shape)
    {
        return m.InBounds(c) && StairMiddle(m.GetTile(MapElements.Ground, c)) == type && NeededByHeight(c) == shape;
    }

    public void Add(string key)
    {
        if (set.Add(key)) keys.Add(key);
    }

    public bool Contains(string key) { return key != null && set.Contains(key); }

    /// <summary>Ile różnych kształtów rozpoznano w zestawie.</summary>
    public int ShapeCount
    {
        get
        {
            int n = 0;
            for (int i = 0; i < 256; i++) if (exact[i] != null) n++;
            return n;
        }
    }

    /// <summary>Zapamiętuje kształt kafelka (pierwszy kafelek o danym kształcie wygrywa).</summary>
    public void SetShape(string key, int shape)
    {
        shape = Normalize(shape);
        if (exact[shape] == null) exact[shape] = key;
        shapeOf[key] = shape;
        Array.Clear(chosenDone, 0, chosenDone.Length);
    }

    public void ClearShapes()
    {
        Array.Clear(exact, 0, exact.Length);
        Array.Clear(chosenDone, 0, chosenDone.Length);
        shapeOf.Clear();
    }

    /// <summary>Kafelek o dokładnie takim kształcie (null = nie ma).</summary>
    public string Exact(int shape) { return exact[Normalize(shape)]; }

    /// <summary>
    /// Klif: ta sama linia skarpy z wzniesieniem po drugiej stronie – bok lewy ↔ prawy, górny ↔ dolny, róg zewnętrzny ↔
    /// wewnętrzny o tej samej nazwie (ExLeftUp ↔ InLeftUp). 0 = kształt nie ma odpowiednika.
    /// </summary>
    public static int Opposite(int shape)
    {
        switch (shape)
        {
            case Left: return Right;
            case Right: return Left;
            case Up: return Down;
            case Down: return Up;
            case Left | Up: return CornerRD;
            case CornerRD: return Left | Up;
            case Right | Up: return CornerLD;
            case CornerLD: return Right | Up;
            case Left | Down: return CornerRU;
            case CornerRU: return Left | Down;
            case Right | Down: return CornerLU;
            case CornerLU: return Right | Down;
        }
        return 0;
    }

    /// <summary>Klif: kafelek skarpy odwróconej na drugą stronę (null = to nie skarpa albo brak odpowiednika).</summary>
    public string OppositeTile(string key)
    {
        int shape;
        if (!height || !Contains(key) || !TryShape(key, out shape)) return null;
        int o = Opposite(shape);
        return o != 0 ? Exact(o) : null;
    }

    /// <summary>Czy zestaw ma kafelek o tym kształcie (brzeg: „bez brzegu” nie potrzebuje kafelka).</summary>
    public bool Has(int shape)
    {
        shape = Normalize(shape);
        return exact[shape] != null || (overlay && shape == 0);
    }

    // ------------------------------------------------------------------
    //  Kształty
    // ------------------------------------------------------------------

    /// <summary>Usuwa narożniki zakryte przez boki.</summary>
    public static int Normalize(int shape)
    {
        shape &= 255;
        if ((shape & (Left | Up)) != 0) shape &= ~CornerLU;
        if ((shape & (Right | Up)) != 0) shape &= ~CornerRU;
        if ((shape & (Left | Down)) != 0) shape &= ~CornerLD;
        if ((shape & (Right | Down)) != 0) shape &= ~CornerRD;
        return shape;
    }

    /// <summary>Kształt „rozwinięty”: bok dostaje też oba swoje rogi – tak porównuje się, co widać na kafelku.</summary>
    private static int Expand(int shape)
    {
        if ((shape & Left) != 0) shape |= CornerLU | CornerLD;
        if ((shape & Right) != 0) shape |= CornerRU | CornerRD;
        if ((shape & Up) != 0) shape |= CornerLU | CornerRU;
        if ((shape & Down) != 0) shape |= CornerLD | CornerRD;
        return shape;
    }

    private static int Bits(int v)
    {
        int n = 0;
        for (; v != 0; v &= v - 1) n++;
        return n;
    }

    /// <summary>Wszystkie 47 kształtów pełnego zestawu, od najprostszych.</summary>
    public static List<int> AllShapes()
    {
        var list = new List<int>();
        for (int s = 0; s < 256; s++) if (Normalize(s) == s) list.Add(s);
        list.Sort((a, b) =>
        {
            int c = Bits(a & 15).CompareTo(Bits(b & 15));
            if (c == 0) c = Bits(a >> 4).CompareTo(Bits(b >> 4));
            return c != 0 ? c : a.CompareTo(b);
        });
        return list;
    }

    /// <summary>
    /// Kafelek dla kształtu: dokładny, a gdy takiego w zestawie nie ma – najbliższy. Najbliższy to taki, który nie rysuje
    /// brzegu tam, gdzie go być nie powinno, i pokrywa jak najwięcej potrzebnego brzegu (boki ważą więcej niż rogi).
    /// </summary>
    public string TileFor(int shape)
    {
        shape = Normalize(shape);
        if (chosenDone[shape]) return chosen[shape];
        string best = exact[shape];
        if (best == null && !(overlay && shape == 0))
        {
            int want = Expand(shape), bestScore = int.MinValue;
            for (int s = 0; s < 256; s++)
            {
                if (exact[s] == null) continue;
                int have = Expand(s);
                int extra = have & ~want;
                int score = 4 * Bits(s & shape & 15) + Bits(have & want & 0xF0) - 20 * Bits(extra & 15) - 10 * Bits(extra & 0xF0);
                if (score > bestScore) { bestScore = score; best = exact[s]; }
            }
            // brzeg: lepiej nie położyć nic niż nakładkę z brzegiem po złej stronie
            if (overlay && bestScore <= 0) best = null;
        }
        chosen[shape] = best;
        chosenDone[shape] = true;
        return best;
    }

    private static readonly string[] SideNames = { "z lewej", "z góry", "z prawej", "z dołu" };
    private static readonly string[] CornerNames = { "lewy górny", "prawy górny", "lewy dolny", "prawy dolny" };
    private static readonly string[] OpenNames = { "w lewo", "w górę", "w prawo", "w dół" };

    /// <summary>Opis kształtu po polsku, np. „brzeg z lewej i z góry, narożnik prawy dolny”.</summary>
    public static string Describe(int shape)
    {
        shape = Normalize(shape);
        int sides = shape & 15, n = Bits(sides);
        if (n == 4) return "pojedyncze pole (brzeg dookoła)";
        if (n == 3)
            for (int i = 0; i < 4; i++)
                if ((sides & (1 << i)) == 0) return "ślepy koniec (wyjście " + OpenNames[i] + ")";
        if (sides == (Left | Right)) return "pas szeroki na jedno pole, pionowy";
        if (sides == (Up | Down)) return "pas szeroki na jedno pole, poziomy";

        var parts = new List<string>();
        for (int i = 0; i < 4; i++) if ((sides & (1 << i)) != 0) parts.Add(SideNames[i]);
        string text = parts.Count > 0 ? "brzeg " + Join(parts) : "";
        parts.Clear();
        for (int i = 0; i < 4; i++) if ((shape & (16 << i)) != 0) parts.Add(CornerNames[i]);
        if (parts.Count > 0)
            text += (text.Length > 0 ? ", " : "") + (parts.Count == 1 ? "narożnik " : "narożniki: ") + Join(parts);
        return text.Length > 0 ? text : "bez brzegu";
    }

    private static string Join(List<string> parts)
    {
        string s = "";
        for (int i = 0; i < parts.Count; i++)
            s += (i == 0 ? "" : i == parts.Count - 1 ? " i " : ", ") + parts[i];
        return s;
    }

    // ------------------------------------------------------------------
    //  Mapa
    // ------------------------------------------------------------------

    /// <summary>Czy pole należy do tego terenu. Poza mapą teren „ciągnie się dalej” – przy krawędzi mapy brzegu nie ma.</summary>
    public bool Member(MapModel m, Vector2Int c)
    {
        if (height) return m.InBounds(c) && IsBlocker(m, c);
        if (!m.InBounds(c)) return true;
        if (overlay) return m.GetTile(baseLayer, c) == baseKey;
        return Contains(m.GetTile(layer, c));
    }

    /// <summary>Klif: czy pole jest częścią skarpy – kafelek klifu albo schody (schody są przejściem w skarpie, ale brzeg wzniesienia zamykają).</summary>
    public bool IsBlocker(MapModel m, Vector2Int c)
    {
        string key = m.GetTile(layer, c);
        if (key != null && (set.Contains(key) || MapTerrains.IsStairs(key))) return true;
        return MapTerrains.IsStairs(m.GetTile(MapElements.Ground, c));
    }

    /// <summary>
    /// Klif: wysokości wszystkich pól mapy. Edytor zapisuje je w etapie na własnej warstwie MapTerrains.HeightLayer
    /// (klucz kafelka = numer poziomu; gra tę warstwę pomija) – z niej są czytane. Etap, który tej warstwy nie ma
    /// (zbudowany ręcznie albo w scenie Unity), dostaje wysokości odczytane ze skarp (DecodeHeights).
    /// Wynik zapamiętuje w polu heights.
    /// </summary>
    public MapHeights ComputeHeights(MapModel m)
    {
        StageLayer stored = MapTerrains.HeightsLayerOf(m);
        if (stored == null) return DecodeHeights(m);
        var o = m.Origin;
        var size = m.Size;
        int w = size.x + 2, hgt = size.y + 2;
        var map = new MapHeights { origin = new Vector2Int(o.x - 1, o.y - 1), width = w, heightCells = hgt, h = new int[w * hgt] };
        foreach (var kv in stored.tiles)
        {
            int level;
            if (m.InBounds(kv.Key) && int.TryParse(kv.Value, out level) && level != 0) map.Set(kv.Key, level);
        }
        heights = map;
        return map;
    }

    /// <summary>
    /// Klif: wysokości wszystkich pól mapy odczytane ze skarp (dla etapów bez zapisanych wysokości). Każda skarpa mówi, po której stronie jest niżej
    /// (kształt jej kafelka), więc idąc od krawędzi mapy (poziom 0) z pola na pole w 4 strony wiadomo, czy następne
    /// pole jest wyżej (wchodzimy na skarpę od jej niskiej strony), niżej (schodzimy ze skarpy na jej niską stronę),
    /// czy na tym samym poziomie. Kolejność według pewności: najpierw rozlewa się zwykła podłoga, potem kroki przez
    /// niską stronę skarpy (pewne), na końcu kroki „na tym samym poziomie” z udziałem skarpy – te mogą się mylić przy
    /// kafelku zastępczym, który nie pokazuje wszystkich swoich niskich stron (np. wzniesienie wąskie na jedno pole).
    /// Schody (w miejscu skarpy albo na podłożu) łączą dwa poziomy: wysokości nie przenoszą, a same dostają wyższy
    /// z sąsiednich poziomów, tak jak skarpa, którą zastąpiły. Wynik zapamiętuje w polu heights.
    /// </summary>
    public MapHeights DecodeHeights(MapModel m)
    {
        var o = m.Origin;
        var size = m.Size;
        int w = size.x + 2, hgt = size.y + 2;          // z ramką jednego pola dookoła mapy (ramka = poziom 0)
        var map = new MapHeights { origin = new Vector2Int(o.x - 1, o.y - 1), width = w, heightCells = hgt, h = new int[w * hgt] };
        var val = map.h;
        var shape = new int[w * hgt];    // kształt skarpy na polu; -1 = schody; 0 = podłoga
        bool any = false;
        for (int i = 0; i < val.Length; i++) val[i] = -1;
        for (int y = 1; y < hgt - 1; y++)
            for (int x = 1; x < w - 1; x++)
            {
                var c = new Vector2Int(o.x + x - 1, o.y + y - 1);
                string key = m.GetTile(layer, c);
                int sh;
                if (key != null && shapeOf.TryGetValue(key, out sh)) { shape[y * w + x] = sh; any = true; }
                else if (MapTerrains.IsStairs(key) || MapTerrains.IsStairs(m.GetTile(MapElements.Ground, c))) shape[y * w + x] = -1;
            }
        if (!any)
        {
            Array.Clear(val, 0, val.Length);   // mapa bez skarp: wszędzie poziom 0
            heights = map;
            return map;
        }

        // trzy kolejki według pewności kroku; w kolejce: numer pola i proponowana wysokość
        var ground = new Stack<long>();
        var sure = new Queue<long>();
        var guess = new Queue<long>();
        for (int x = 0; x < w; x++) { ground.Push(x); ground.Push((hgt - 1) * w + x); }
        for (int y = 1; y < hgt - 1; y++) { ground.Push(y * w); ground.Push(y * w + w - 1); }

        while (ground.Count > 0 || sure.Count > 0 || guess.Count > 0)
        {
            long item = ground.Count > 0 ? ground.Pop() : sure.Count > 0 ? sure.Dequeue() : guess.Dequeue();
            int a = (int)(item & 0xFFFFFFF), ha = (int)(item >> 32);
            if (val[a] >= 0) continue;
            val[a] = ha;
            if (shape[a] < 0) continue;      // schody nie przenoszą wysokości
            int x = a % w, y = a / w;
            if (x > 0) Step(a, a - 1, Left, Right, val, shape, ground, sure, guess);
            if (x < w - 1) Step(a, a + 1, Right, Left, val, shape, ground, sure, guess);
            if (y < hgt - 1) Step(a, a + w, Up, Down, val, shape, ground, sure, guess);
            if (y > 0) Step(a, a - w, Down, Up, val, shape, ground, sure, guess);
        }

        for (int i = 0; i < val.Length; i++)
        {
            if (shape[i] >= 0) { if (val[i] < 0) val[i] = 0; continue; }
            int x = i % w, y = i / w, best = 0;
            if (x > 0 && shape[i - 1] >= 0) best = Mathf.Max(best, val[i - 1]);
            if (x < w - 1 && shape[i + 1] >= 0) best = Mathf.Max(best, val[i + 1]);
            if (y > 0 && shape[i - w] >= 0) best = Mathf.Max(best, val[i - w]);
            if (y < hgt - 1 && shape[i + w] >= 0) best = Mathf.Max(best, val[i + w]);
            val[i] = best;
        }
        heights = map;
        return map;
    }

    // krok z pola a na sąsiednie pole b; toB = bit boku pola a od strony b, toA = bit boku pola b od strony a
    private static void Step(int a, int b, int toB, int toA, int[] val, int[] shape, Stack<long> ground, Queue<long> sure, Queue<long> guess)
    {
        if (val[b] >= 0) return;
        int h = val[a];
        bool down = shape[a] > 0 && (shape[a] & toB) != 0;         // schodzimy ze skarpy na jej niską stronę
        bool up = !down && shape[b] > 0 && (shape[b] & toA) != 0;  // wchodzimy na skarpę od jej niskiej strony
        if (down) h--; else if (up) h++;
        if (h < 0) h = 0;
        long item = ((long)h << 32) | (uint)b;
        if (down || up) sure.Enqueue(item);
        else if (shape[a] == 0 && shape[b] == 0) ground.Push(item);
        else guess.Enqueue(item);
    }

    /// <summary>
    /// Klif: ustawia pole według podanych wysokości – skarpa na polu wzniesienia, które ma niższego sąsiada, a na
    /// pozostałych polach skarpa znika. Przy środku schodów (kafelek „B” na podłożu) zamiast skarpy stawia ich
    /// zakończenia, a na samym środku skarpy nie ma. Innych kafelków (np. skały) nie rusza.
    /// </summary>
    public bool ApplyHeight(MapModel m, Vector2Int c, MapHeights map)
    {
        if (!m.InBounds(c) || !MapTerrains.AppliesToWorld(this, m.Data.world)) return false;
        heights = map;
        bool changed = false;
        string current = m.GetTile(layer, c);
        string ground = m.GetTile(MapElements.Ground, c);
        int shape = NeededByHeight(c);   // także na polu na poziomie 0 i niżej – brzeg dołka
        bool mine = current == null || Contains(current) || IsStairEnd(current);   // kafelek, którym zarządza edytor
        // skarpa odwrócona ręcznie (klif, który się nie zamyka): zostaje taka, jaką ustawił autor, dopóki pole jest wzniesieniem
        if (shape != 0 && Contains(current) && MapTerrains.IsFlipped(m, c)) return false;

        // środek schodów: zostaje, dopóki pod nim jest prosta skarpa, dla której są grafiki; inaczej wraca zwykła podłoga
        int middle = StairMiddle(ground);
        if (middle != 0)
        {
            if (HasStairsFor(shape))
            {
                string fit = StairMiddleFor(m, c, shape);
                if (fit != null && m.SetTile(MapElements.Ground, c, fit)) changed = true;
                if (mine && current != null && m.SetTile(layer, c, null)) changed = true;
                return changed;
            }
            string floor = MapElements.FloorKey(m.Data.world);
            if (floor != null && m.SetTile(MapElements.Ground, c, floor)) changed = true;
        }
        else if (MapTerrains.IsStairs(ground))
        {
            // pojedynczy kafelek schodów położony ręcznie na podłożu: skarpy na nim nie stawiamy
            return mine && Contains(current) && m.SetTile(layer, c, null);
        }

        if (!mine) return changed;
        string want = shape != 0 ? (StairEnd(m, c, shape) ?? TileFor(shape)) : null;
        if (m.SetTile(layer, c, want)) changed = true;
        return changed;
    }

    private int NeededByHeight(Vector2Int c)
    {
        var hm = heights;
        if (hm == null) return 0;
        int k = hm.At(c);
        // poza mapą wzniesienie „ciągnie się dalej” – przy krawędzi mapy skarpy nie ma
        bool l = hm.Lower(c.x - 1, c.y, k);
        bool u = hm.Lower(c.x, c.y + 1, k);
        bool r = hm.Lower(c.x + 1, c.y, k);
        bool d = hm.Lower(c.x, c.y - 1, k);
        int shape = (l ? Left : 0) | (u ? Up : 0) | (r ? Right : 0) | (d ? Down : 0);
        if (!l && !u && hm.Lower(c.x - 1, c.y + 1, k)) shape |= CornerLU;
        if (!r && !u && hm.Lower(c.x + 1, c.y + 1, k)) shape |= CornerRU;
        if (!l && !d && hm.Lower(c.x - 1, c.y - 1, k)) shape |= CornerLD;
        if (!r && !d && hm.Lower(c.x + 1, c.y - 1, k)) shape |= CornerRD;
        return shape;
    }

    /// <summary>
    /// Czy sąsiednie pole łączy się z tym terenem bez brzegu: pole terenu, a dla drogi także środek schodów
    /// (droga dochodzi do schodów bez paska trawy – brzegi drogi rysuje sam kafelek schodów).
    /// </summary>
    private bool Joins(MapModel m, Vector2Int c)
    {
        if (Member(m, c)) return true;
        return !overlay && !height && m.InBounds(c) && MapTerrains.IsStairMiddle(m.GetTile(layer, c));
    }

    /// <summary>Kształt kafelka z tego zestawu (false, gdy kafelek do zestawu nie należy albo nie został rozpoznany).</summary>
    public bool TryShape(string key, out int shape)
    {
        shape = 0;
        return key != null && shapeOf.TryGetValue(key, out shape);
    }

    /// <summary>Kształt, jakiego potrzebuje pole terenu: brzeg od strony pól, które terenem nie są.</summary>
    public int Needed(MapModel m, Vector2Int c)
    {
        if (height) return NeededByHeight(c);   // klif: z wysokości policzonych wcześniej (ComputeHeights)
        bool l = !Joins(m, new Vector2Int(c.x - 1, c.y));
        bool u = !Joins(m, new Vector2Int(c.x, c.y + 1));
        bool r = !Joins(m, new Vector2Int(c.x + 1, c.y));
        bool d = !Joins(m, new Vector2Int(c.x, c.y - 1));
        int shape = (l ? Left : 0) | (u ? Up : 0) | (r ? Right : 0) | (d ? Down : 0);
        if (!l && !u && !Joins(m, new Vector2Int(c.x - 1, c.y + 1))) shape |= CornerLU;
        if (!r && !u && !Joins(m, new Vector2Int(c.x + 1, c.y + 1))) shape |= CornerRU;
        if (!l && !d && !Joins(m, new Vector2Int(c.x - 1, c.y - 1))) shape |= CornerLD;
        if (!r && !d && !Joins(m, new Vector2Int(c.x + 1, c.y - 1))) shape |= CornerRD;
        return shape;
    }

    /// <summary>Dobiera kafelek na polu terenu do sąsiadów. Zwraca true, gdy pole się zmieniło.</summary>
    public bool Fit(MapModel m, Vector2Int c)
    {
        if (!m.InBounds(c) || !MapTerrains.AppliesToWorld(this, m.Data.world) || !Member(m, c)) return false;
        string current = m.GetTile(layer, c);
        if (height)
        {
            // dopasowujemy tylko skarpy, które już stoją; schody w ich miejscu zostają, jak je autor postawił
            if (!Contains(current) || heights == null) return false;
            string fit = TileFor(NeededByHeight(c));
            return fit != null && m.SetTile(layer, c, fit);
        }
        int shape = Needed(m, c);
        if (overlay)
        {
            // na polu wody leży coś, co brzegiem nie jest (np. podłoga ze starej mapy) – tego nie ruszamy
            if (current != null && !MapTerrains.IsOverlayTile(current)) return false;
            return m.SetTile(layer, c, TileFor(shape));
        }
        string key = TileFor(shape);
        return key != null && m.SetTile(layer, c, key);
    }

    /// <summary>Brzeg: zdejmuje nakładkę z pola, które przestało być wodą.</summary>
    public bool ClearOrphan(MapModel m, Vector2Int c)
    {
        if (!overlay || !m.InBounds(c) || Member(m, c)) return false;
        return Contains(m.GetTile(layer, c)) && m.SetTile(layer, c, null);
    }

    /// <summary>
    /// Pola terenu, dla których zestaw nie ma kafelka o potrzebnym kształcie (edytor kładzie tam najbliższy).
    /// Zwraca ich liczbę, pierwsze takie pole i jego kształt.
    /// </summary>
    public int CountMissing(MapModel m, out Vector2Int first, out int firstShape)
    {
        first = Vector2Int.zero;
        firstShape = 0;
        int n = 0;
        if (!MapTerrains.AppliesToWorld(this, m.Data.world)) return 0;
        if (height) ComputeHeights(m);
        string path = overlay ? baseLayer : layer;
        foreach (var l in m.Data.layers)
        {
            if (l.path != path) continue;
            foreach (var kv in l.tiles)
            {
                if (overlay ? kv.Value != baseKey : !Contains(kv.Value)) continue;
                if (!m.InBounds(kv.Key)) continue;
                if (height && MapTerrains.IsFlipped(m, kv.Key)) continue;   // skarpa ustawiona ręcznie – autor wie, co robi
                int shape = Needed(m, kv.Key);
                if (Has(shape)) continue;
                // pierwsze = najwyżej, potem najbardziej z lewej (kolejność w słowniku jest przypadkowa)
                if (n == 0 || kv.Key.y > first.y || (kv.Key.y == first.y && kv.Key.x < first.x))
                {
                    first = kv.Key;
                    firstShape = shape;
                }
                n++;
            }
        }
        return n;
    }
}

/// <summary>Wysokości pól mapy wyliczone ze skarp (MapTerrain.ComputeHeights). Poza mapą wysokość 0.</summary>
public sealed class MapHeights
{
    public Vector2Int origin;    // lewy dolny róg tablicy (mapa z ramką jednego pola)
    public int width, heightCells;
    public int[] h;

    public int At(Vector2Int c)
    {
        int x = c.x - origin.x, y = c.y - origin.y;
        return x < 0 || y < 0 || x >= width || y >= heightCells ? 0 : h[y * width + x];
    }

    /// <summary>Czy pole (x, y) leży na mapie i jest niżej niż poziom k. Pola poza mapą nie liczą się jako niższe.</summary>
    public bool Lower(int x, int y, int k)
    {
        int ix = x - origin.x, iy = y - origin.y;
        if (ix < 1 || iy < 1 || ix >= width - 1 || iy >= heightCells - 1) return false;
        return h[iy * width + ix] < k;
    }

    public void Set(Vector2Int c, int value)
    {
        int x = c.x - origin.x, y = c.y - origin.y;
        if (x >= 0 && y >= 0 && x < width && y < heightCells) h[y * width + x] = value;
    }

    public MapHeights Clone()
    {
        return new MapHeights { origin = origin, width = width, heightCells = heightCells, h = (int[])h.Clone() };
    }

    public bool SameArea(MapHeights other)
    {
        return other != null && other.origin == origin && other.width == width && other.heightCells == heightCells;
    }
}

/// <summary>
/// TERENY AUTOMATYCZNE: lista zestawów znalezionych w katalogu kafelków i rozpoznawanie kształtów.
///
/// Zestaw poznaje się po nazwie kafelka (tabela Rules): „Forest_Road…” to droga lasu, „Forest_ChasmWater_…” to brzegi
/// wody. Który kafelek ma jaki kształt, edytor sprawdza na jego OBRAZKU (gdzie przy krawędziach i w rogach jest coś innego
/// niż w środku), a nie po nazwie – dlatego dorysowany kafelek wystarczy dodać do folderu kafelków i odświeżyć katalog.
/// Wyjątek to klif: jego kafelki są w całości zamalowane (trawa po obu stronach skarpy), więc kształt bierze się z nazwy:
/// „SideLeft” = skarpa od lewej, „ExLeftUp” = róg zewnętrzny (niżej z lewej i z góry), „InLeftUp” = róg wewnętrzny
/// (niżej tylko po przekątnej, naprzeciw nazwy: prawy dolny).
/// Nowy rodzaj terenu (np. lód, błoto) = nowy wiersz w tabeli Rules.
/// </summary>
public static class MapTerrains
{
    public const string IdPrefix = "auto:";
    private const string ForestChasmId = IdPrefix + "Forest_Chasm";
    private const string WinterChasmId = IdPrefix + "Winter_Chasm";
    private const string ForestWaterId = IdPrefix + "Forest_ChasmWater";
    private const string WinterWaterId = IdPrefix + "Winter_ChasmWater";
    private const string WinterIceShoreName = "Winter_Ice_Shore";
    private const string WinterIceShoreId = IdPrefix + WinterIceShoreName;
    private const string ForestRoadId = IdPrefix + "Forest_Road";
    private const string WinterRoadId = IdPrefix + "Winter_Road";
    private const string ForestCliffId = IdPrefix + "Forest_Cliff";
    private const string WinterCliffId = IdPrefix + "Winter_Cliff";

    /// <summary>Warstwy z danymi samego edytora (gra ich nie rysuje i o nich nie ostrzega) mają ścieżkę zaczynającą się tak.</summary>
    public const string EditorLayerPrefix = "Editor/";

    /// <summary>Warstwa z wysokościami pól wzniesień (klif): klucz kafelka to numer poziomu, pola na poziomie 0 są puste.</summary>
    public const string HeightLayer = "Editor/Heights";

    /// <summary>
    /// Warstwa z polami, na których autor ręcznie odwrócił skarpę klifu (kliknięciem): edytor jej tam nie przestawia,
    /// dopóki wysokość pola się nie zmieni. Klucz kafelka „1”.
    /// </summary>
    public const string FlipLayer = "Editor/CliffFlip";

    public static bool IsFlipped(MapModel m, Vector2Int c) { return m.GetTile(FlipLayer, c) != null; }

    public static bool IsEditorLayer(string path)
    {
        return path != null && path.StartsWith(EditorLayerPrefix, StringComparison.Ordinal);
    }

    /// <summary>Warstwa wysokości etapu albo null, gdy etap jej nie ma.</summary>
    public static StageLayer HeightsLayerOf(MapModel m)
    {
        foreach (var l in m.Data.layers)
            if (l != null && l.path == HeightLayer) return l;
        return null;
    }

    private sealed class Rule
    {
        public string marker;     // po tym w nazwie kafelka poznaje się zestaw; przed nim stoi nazwa krainy
        public string name;
        public bool overlay;
        public string baseName;   // brzeg: nazwa kafelka bazowego
        public bool height;       // klif: skarpy na brzegu malowanego wzniesienia, kształty z nazw kafelków
    }

    private static readonly Rule[] Rules =
    {
        new Rule { marker = "_Road", name = "Droga" },
        new Rule { marker = "_ChasmWater_", name = "Woda", overlay = true, baseName = "Water" },
        new Rule { marker = "_Chasm_", name = "Przepaść", overlay = true, baseName = "Chasm" },
        new Rule { marker = "_Cliff_", name = "Klif", height = true },
        new Rule { marker = "_Ice_Shore_", name = "Lód", overlay = true, baseName = "Slippery_Tile_Ice" },
    };

    /// <summary>Czy kafelek to środek schodów któregoś klifu (kafelek „B”, po którym się chodzi).</summary>
    public static bool IsStairMiddle(string key)
    {
        if (key == null) return false;
        foreach (var t in all)
            if (t.height && t.StairMiddle(key) != 0) return true;
        return false;
    }

    /// <summary>Czy kafelek to część schodów (schody w miejscu skarpy zamykają brzeg wzniesienia).</summary>
    public static bool IsStairs(string key)
    {
        return key != null && MapElements.FileName(key).IndexOf("_Stairs", StringComparison.Ordinal) > 0;
    }

    /// <summary>Kształt kafelka klifu z jego nazwy (część po „_Cliff_”); -1, gdy nazwa nic nie mówi.</summary>
    public static int ShapeFromName(string part)
    {
        if (string.IsNullOrEmpty(part)) return -1;
        bool l = part.IndexOf("Left", StringComparison.Ordinal) >= 0, r = part.IndexOf("Right", StringComparison.Ordinal) >= 0;
        bool u = part.IndexOf("Up", StringComparison.Ordinal) >= 0, d = part.IndexOf("Down", StringComparison.Ordinal) >= 0;
        if (part.StartsWith("Side", StringComparison.Ordinal))
        {
            if ((l ? 1 : 0) + (r ? 1 : 0) + (u ? 1 : 0) + (d ? 1 : 0) != 1) return -1;
            return l ? MapTerrain.Left : r ? MapTerrain.Right : u ? MapTerrain.Up : MapTerrain.Down;
        }
        if (l == r || u == d) return -1;
        if (part.StartsWith("Ex", StringComparison.Ordinal))
            return (l ? MapTerrain.Left : MapTerrain.Right) | (u ? MapTerrain.Up : MapTerrain.Down);
        if (part.StartsWith("In", StringComparison.Ordinal))
            return l ? (u ? MapTerrain.CornerRD : MapTerrain.CornerRU) : (u ? MapTerrain.CornerLD : MapTerrain.CornerLU);
        return -1;
    }

    /// <summary>
    /// Zestaw, do którego należy kafelek albo obrazek o tej nazwie (bez folderu i rozszerzenia), np. „Forest_Road_12” →
    /// „Forest_Road”. Null, gdy nazwa nie należy do żadnego zestawu. Tej samej zasady używa Editor/TerrainTileBuilder.
    /// </summary>
    public static string SetOf(string fileName)
    {
        if (string.IsNullOrEmpty(fileName)) return null;
        string last = fileName.Normalize(System.Text.NormalizationForm.FormC);
        foreach (var rule in Rules)
        {
            int at = last.IndexOf(rule.marker, StringComparison.Ordinal);
            if (at <= 0) continue;
            int end = at + rule.marker.Length;
            if (!rule.marker.EndsWith("_", StringComparison.Ordinal) && end < last.Length && last[end] != '_') continue;
            return last.Substring(0, at) + rule.marker.TrimEnd('_');
        }
        return null;
    }

    private static readonly List<MapTerrain> all = new List<MapTerrain>();
    private static readonly Dictionary<string, MapTerrain> overlayTiles = new Dictionary<string, MapTerrain>();
    private static bool recognized;

    public static IList<MapTerrain> All { get { return all; } }

    public static void Clear()
    {
        all.Clear();
        overlayTiles.Clear();
        recognized = false;
    }

    /// <summary>Czy kafelek jest nakładką brzegu któregoś terenu.</summary>
    public static bool IsOverlayTile(string key) { return key != null && overlayTiles.ContainsKey(key); }

    /// <summary>Czy to klif krainy Zima (śnieżne ikony „Podnieś teren” i „Obniż teren”).</summary>
    public static bool IsWinterCliff(MapTerrain terrain) { return terrain != null && terrain.id == WinterCliffId; }

    /// <summary>Podłoże automatyczne używa wariantów drogi, przepaści i klifu właściwych dla krainy.</summary>
    public static bool AppliesToWorld(MapTerrain terrain, int world)
    {
        int own = WorldAssetPath.WorldOfName(terrain.id.Substring(IdPrefix.Length));
        if (own >= 0) return own == Mathf.Max(0, world);   // zestaw krainy tylko w niej (Damian, 23.12.2026)
        return true;
    }

    /// <summary>
    /// Szuka zestawów wśród kafelków palety i zwraca elementy palety dla znalezionych terenów
    /// (wołane przez MapElements.Build, zanim paleta zostanie posortowana).
    /// </summary>
    public static List<MapElement> Build(IList<MapElement> tiles, string category)
    {
        Clear();
        var made = new List<MapElement>();
        var byId = new Dictionary<string, MapTerrain>();
        var perRule = new int[Rules.Length];

        foreach (var e in tiles)
        {
            if (e == null || !e.isTile || e.category == MapElements.CatTest) continue;
            string last = MapElements.FileName(e.key).Normalize(System.Text.NormalizationForm.FormC);
            for (int r = 0; r < Rules.Length; r++)
            {
                var rule = Rules[r];
                int at = last.IndexOf(rule.marker, StringComparison.Ordinal);
                if (at <= 0) continue;
                // „_Road” musi być całym słowem: „Forest_Road” albo „Forest_Road_12”, ale nie „Forest_Roadside”
                int end = at + rule.marker.Length;
                if (!rule.marker.EndsWith("_", StringComparison.Ordinal) && end < last.Length && last[end] != '_') continue;

                string biome = last.Substring(0, at);
                string id = IdPrefix + biome + rule.marker.TrimEnd('_');
                MapTerrain t;
                if (!byId.TryGetValue(id, out t))
                {
                    t = new MapTerrain { id = id, name = rule.name, overlay = rule.overlay, height = rule.height, layer = e.layer, order = r };
                    if (rule.overlay)
                    {
                        MapElement b = null;   // najpierw kafelek krainy (np. „Winter_Water”), potem wspólny
                        foreach (var x in tiles)
                            if (x != null && x.isTile && MapElements.FileName(x.key) == biome + "_" + rule.baseName) { b = x; break; }
                        if (b == null)
                            foreach (var x in tiles)
                                if (x != null && x.isTile && MapElements.FileName(x.key) == rule.baseName) { b = x; break; }
                        if (b == null) break;   // nie ma kafelka bazowego (np. wody) – brzegi zostają tylko do ręcznego kładzenia
                        t.baseKey = b.key;
                        t.baseLayer = b.layer;
                    }
                    byId[id] = t;
                    all.Add(t);
                    perRule[r]++;
                    // Zima ma te same nazwy co Las – paleta pokazuje tylko teren krainy etapu (Damian, 22.12.2026)
                    if (WorldAssetPath.WorldOfName(biome + "_") < 0 && perRule[r] > 1) t.name = rule.name + " – " + biome;
                }
                t.Add(e.key);
                if (t.overlay) overlayTiles[e.key] = t;
                break;
            }
        }

        // schody krainy: kafelki „<kraina>_Stairs_<część>” trafiają do klifu tej samej krainy
        foreach (var t in all)
        {
            if (!t.height) continue;
            string prefix = t.id.Substring(IdPrefix.Length);
            prefix = prefix.Substring(0, prefix.Length - "_Cliff".Length) + "_Stairs_";
            foreach (var e in tiles)
            {
                if (e == null || !e.isTile) continue;
                string last = MapElements.FileName(e.key);
                if (last.StartsWith(prefix, StringComparison.Ordinal)) t.AddStairs(last.Substring(prefix.Length), e.key);
            }
        }

        all.Sort((a, b) => a.order != b.order ? a.order.CompareTo(b.order) : string.CompareOrdinal(a.id, b.id));
        int order = 10;
        foreach (var t in all)
        {
            MapElement src = MapElements.Find(t.overlay ? t.baseKey : t.keys[0]);
            var e = new MapElement
            {
                key = t.overlay ? t.baseKey : t.keys[0],
                name = t.name,
                category = category,
                isTile = true,
                layer = t.overlay ? t.baseLayer : t.layer,
                clears = src != null ? src.clears : null,
                order = order++,
                terrain = t,
            };
            made.Add(e);

            // schody na klifie: osobny element palety, gdy kraina ma kafelki środka schodów
            string middle = t.height ? (t.StairMiddleTile(MapTerrain.Down, false) ?? t.StairMiddleTile(MapTerrain.Right, false)) : null;
            if (middle != null)
                made.Add(new MapElement
                {
                    key = middle, name = "Schody", category = category, isTile = true, layer = MapElements.Ground,
                    order = order++, terrain = t, stairs = true, customId = t.id + "_Stairs",
                });
            // „Podnieś teren” i „Obniż teren” – druga, równoległa metoda budowania klifu
            if (t.height)
            {
                // ikony z nazw kafelków (kształty klifu są rozpoznawane dopiero po zbudowaniu palety)
                string first = t.keys.Count > 0 ? t.keys[0] : null;
                string upIcon = t.keys.Find(k => k.EndsWith("_ExLeftUp", StringComparison.Ordinal)) ?? first;
                string downIcon = t.keys.Find(k => k.EndsWith("_InLeftUp", StringComparison.Ordinal)) ?? first;
                if (upIcon != null)
                    made.Add(new MapElement
                    {
                        key = upIcon, name = "Podnieś teren", category = category, isTile = true, layer = t.layer,
                        order = order++, terrain = t, sculpt = 1, customId = t.id + "_Up",
                    });
                if (downIcon != null)
                    made.Add(new MapElement
                    {
                        key = downIcon, name = "Obniż teren", category = category, isTile = true, layer = t.layer,
                        order = order++, terrain = t, sculpt = -1, customId = t.id + "_Down",
                    });
            }
        }
        return made;
    }

    /// <summary>
    /// Po zmianie rozmiaru mapy: dopasowuje pola terenów leżące przy starej albo nowej krawędzi (tam, gdzie sąsiad
    /// znalazł się na mapie albo z niej wypadł). oldOrigin, oldSize = mapa sprzed zmiany.
    /// </summary>
    public static bool FitAfterResize(MapModel m, Vector2Int oldOrigin, Vector2Int oldSize)
    {
        if (all.Count == 0) return false;
        bool changed = false;
        var o = m.Origin;
        var s = m.Size;
        // klif: inna mapa = inne wysokości (brzeg wzniesienia mógł zostać ucięty) – dopasowujemy wszystkie skarpy
        foreach (var t in all)
        {
            if (!t.height) continue;
            bool stored = HeightsLayerOf(m) != null;
            var map = t.ComputeHeights(m);
            for (int y = o.y; y < o.y + s.y; y++)
                for (int x = o.x; x < o.x + s.x; x++)
                {
                    var c = new Vector2Int(x, y);
                    // etap z zapisanymi wysokościami: skarpy stawiamy od nowa (także wzdłuż nowej krawędzi mapy)
                    if (stored ? t.ApplyHeight(m, c, map) : t.Fit(m, c)) changed = true;
                }
        }
        for (int y = o.y; y < o.y + s.y; y++)
            for (int x = o.x; x < o.x + s.x; x++)
            {
                bool touched = false;
                for (int dy = -1; dy <= 1 && !touched; dy++)
                    for (int dx = -1; dx <= 1 && !touched; dx++)
                    {
                        var n = new Vector2Int(x + dx, y + dy);
                        touched = MapModel.Inside(n, oldOrigin, oldSize) != m.InBounds(n);
                    }
                if (!touched) continue;
                var c = new Vector2Int(x, y);
                foreach (var t in all)
                    if (!t.height && t.Fit(m, c)) changed = true;
            }
        return changed;
    }

    // ------------------------------------------------------------------
    //  Rozpoznawanie kształtów na obrazkach
    // ------------------------------------------------------------------

    private const int N = 64;        // obrazek kafelka zmniejszony do 64 × 64
    private const int Edge = 5;      // szerokość paska przy krawędzi, w którym szukamy brzegu
    private const float Differs = 0.25f;

    /// <summary>
    /// Sprawdza obrazki kafelków wszystkich zestawów (raz na uruchomienie). spriteOf podaje obrazek kafelka o danym kluczu.
    /// Po rozpoznaniu element drogi w palecie dostaje kafelek „bez brzegu” jako swój obrazek.
    /// </summary>
    public static void Recognize(Func<string, Sprite> spriteOf, IList<MapElement> elements)
    {
        if (recognized || spriteOf == null) return;
        recognized = true;
        if (all.Count == 0) return;
        bool flip = false;
        try { flip = ReadsUpsideDown(); }
        catch (Exception ex) { Debug.LogWarning("[Edytor] Sprawdzenie odczytu obrazków: " + ex.Message); }
        var forestTerrainShapes = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var t in all)
        {
            t.ClearShapes();
            int unknown = 0;
            foreach (string key in t.keys)
            {
                int shape = -1;
                // Brzegi lodu używają tej samej numeracji kształtów co brzegi wody.
                string template = null;
                if (t.id == WinterIceShoreId)
                    template = "ChasmWater_" + MapElements.FileName(key).Substring(WinterIceShoreName.Length + 1);
                else if (t.id == WinterChasmId || t.id == WinterWaterId || t.id == WinterRoadId)
                    template = MapElements.FileName(key).Substring("Winter_".Length);
                if (template != null && forestTerrainShapes.TryGetValue(template, out shape))
                {
                    t.SetShape(key, shape);
                    continue;
                }
                if (t.height)
                {
                    string last = MapElements.FileName(key);
                    int at = last.IndexOf("_Cliff_", StringComparison.Ordinal);
                    shape = at >= 0 ? ShapeFromName(last.Substring(at + 7)) : -1;
                    if (shape < 0) unknown++; else t.SetShape(key, shape);
                    continue;
                }
                try
                {
                    var s = spriteOf(key);
                    var px = ReadSprite(s, N, flip);
                    if (px != null) shape = ShapeOf(px, N);
                }
                catch (Exception ex) { Debug.LogWarning("[Edytor] Obrazek kafelka „" + key + "”: " + ex.Message); }
                if (shape < 0) { unknown++; continue; }
                t.SetShape(key, shape);
                if (t.id == ForestChasmId || t.id == ForestWaterId || t.id == ForestRoadId)
                    forestTerrainShapes[MapElements.FileName(key).Substring("Forest_".Length)] = shape;
            }
            if (!t.overlay && t.Exact(0) != null && elements != null)
                foreach (var e in elements)
                    if (e != null && e.terrain == t) e.key = t.Exact(0);

            int full = t.overlay ? 46 : 47;
            Debug.Log("[Edytor] Teren „" + t.name + "” (" + t.id.Substring(IdPrefix.Length) + "): kafelków " + t.keys.Count + ", rozpoznanych kształtów " + t.ShapeCount +
                      (t.height ? " (z nazw kafelków)" : " z " + full) + (unknown > 0 ? ", nierozpoznanych: " + unknown : "") + ".");
        }
    }

    /// <summary>
    /// Kształt kafelka z jego obrazka (px: n × n pikseli, rzędy od dołu, jak w Texture2D). Brzeg jest tam, gdzie obrazek
    /// różni się od swojego środka: w pasku przy krawędzi (bok) albo w samym rogu (narożnik).
    /// </summary>
    public static int ShapeOf(Color32[] px, int n)
    {
        if (px == null || px.Length < n * n || n < 16) return -1;
        int lo = n * 3 / 8, hi = n * 5 / 8, e = Mathf.Max(2, n * Edge / 64);

        float cr = 0f, cg = 0f, cb = 0f, ca = 0f;
        int count = 0;
        for (int y = lo; y < hi; y++)
            for (int x = lo; x < hi; x++)
            {
                var p = px[y * n + x];
                float a = p.a / 255f;
                cr += p.r / 255f * a; cg += p.g / 255f * a; cb += p.b / 255f * a; ca += a;
                count++;
            }
        cr /= count; cg /= count; cb /= count; ca /= count;

        Func<int, int, int, int, float> part = (x0, y0, x1, y1) =>
        {
            int total = 0, other = 0;
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                {
                    var p = px[y * n + x];
                    float a = p.a / 255f;
                    float d = Mathf.Abs(p.r / 255f * a - cr) + Mathf.Abs(p.g / 255f * a - cg) + Mathf.Abs(p.b / 255f * a - cb) + Mathf.Abs(a - ca);
                    if (d > Differs) other++;
                    total++;
                }
            return total > 0 ? (float)other / total : 0f;
        };

        int shape = 0;
        if (part(0, lo, e, hi) > 0.5f) shape |= MapTerrain.Left;
        if (part(n - e, lo, n, hi) > 0.5f) shape |= MapTerrain.Right;
        if (part(lo, n - e, hi, n) > 0.5f) shape |= MapTerrain.Up;      // rzędy liczone od dołu: góra obrazka to koniec tablicy
        if (part(lo, 0, hi, e) > 0.5f) shape |= MapTerrain.Down;
        if (part(0, n - e, e, n) > 0.5f) shape |= MapTerrain.CornerLU;
        if (part(n - e, n - e, n, n) > 0.5f) shape |= MapTerrain.CornerRU;
        if (part(0, 0, e, e) > 0.5f) shape |= MapTerrain.CornerLD;
        if (part(n - e, 0, n, e) > 0.5f) shape |= MapTerrain.CornerRD;
        return MapTerrain.Normalize(shape);
    }

    /// <summary>
    /// Obrazek kafelka zmniejszony do n × n pikseli (rzędy od dołu).
    /// Uwaga: Unity przycina sprite do jego nieprzezroczystej części – textureRect to tylko ten przycięty prostokąt,
    /// a textureRectOffset mówi, gdzie leży on w całym polu kafelka (rect). Dlatego przycięty kawałek wstawiamy
    /// na właściwe miejsce w pustym (przezroczystym) polu; inaczej mały narożnik brzegu rozciągnąłby się na cały kafelek.
    /// </summary>
    private static Color32[] ReadSprite(Sprite s, int n, bool flip)
    {
        if (s == null || s.texture == null) return null;
        Rect full = s.rect, part = s.textureRect;
        Vector2 offset = s.textureRectOffset;
        if (full.width < 1f || full.height < 1f || part.width < 1f || part.height < 1f) return null;

        int x0 = Mathf.Clamp(Mathf.RoundToInt(offset.x / full.width * n), 0, n - 1);
        int y0 = Mathf.Clamp(Mathf.RoundToInt(offset.y / full.height * n), 0, n - 1);
        int w = Mathf.Clamp(Mathf.RoundToInt(part.width / full.width * n), 1, n - x0);
        int h = Mathf.Clamp(Mathf.RoundToInt(part.height / full.height * n), 1, n - y0);
        var small = ReadSmall(s.texture, part, w, h, flip);
        if (small == null) return null;
        if (w == n && h == n) return small;
        return PlaceInTile(small, w, h, x0, y0, n);
    }

    /// <summary>Wstawia kawałek w × h (rzędy od dołu) w puste pole n × n, lewym dolnym rogiem w (x0, y0).</summary>
    public static Color32[] PlaceInTile(Color32[] part, int w, int h, int x0, int y0, int n)
    {
        var px = new Color32[n * n];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int tx = x0 + x, ty = y0 + y;
                if (tx >= 0 && tx < n && ty >= 0 && ty < n) px[ty * n + tx] = part[y * w + x];
            }
        return px;
    }

    /// <summary>
    /// Zmniejszona kopia wycinka tekstury, w × h pikseli (działa też dla tekstur, których pikseli nie da się czytać wprost).
    /// Rzędy od dołu; flip = odwróć rzędy (gdy karta graficzna oddaje obraz do góry nogami – patrz ReadsUpsideDown).
    /// </summary>
    private static Color32[] ReadSmall(Texture tex, Rect r, int w, int h, bool flip)
    {
        var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
        var before = RenderTexture.active;
        Texture2D small = null;
        try
        {
            Graphics.Blit(tex, rt, new Vector2(r.width / tex.width, r.height / tex.height), new Vector2(r.x / tex.width, r.y / tex.height));
            RenderTexture.active = rt;
            small = new Texture2D(w, h, TextureFormat.RGBA32, false);
            small.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            var px = small.GetPixels32();
            if (flip)
                for (int y = 0; y < h / 2; y++)
                    for (int x = 0; x < w; x++)
                    {
                        var p = px[y * w + x];
                        px[y * w + x] = px[(h - 1 - y) * w + x];
                        px[(h - 1 - y) * w + x] = p;
                    }
            return px;
        }
        finally
        {
            RenderTexture.active = before;
            RenderTexture.ReleaseTemporary(rt);
            if (small != null) UnityEngine.Object.Destroy(small);
        }
    }

    /// <summary>
    /// Próba na własnym obrazku (góra biała, dół czarny): czy kopia z ReadSmall wraca do góry nogami.
    /// Zależy to od karty graficznej i systemu, a pomyłka zamieniłaby w kształtach górę z dołem.
    /// </summary>
    private static bool ReadsUpsideDown()
    {
        var probe = new Texture2D(4, 4, TextureFormat.RGBA32, false);
        try
        {
            var px = new Color32[16];
            for (int i = 0; i < 16; i++) px[i] = i >= 8 ? new Color32(255, 255, 255, 255) : new Color32(0, 0, 0, 255);
            probe.SetPixels32(px);
            probe.filterMode = FilterMode.Point;
            probe.Apply(false);
            var back = ReadSmall(probe, new Rect(0, 0, 4, 4), 8, 8, false);
            return back != null && back[0].r > 128 && back[63].r < 128;   // biały znalazł się na dole
        }
        finally { UnityEngine.Object.Destroy(probe); }
    }
}

/// <summary>
/// Dobieranie kafelków w czasie jednego pociągnięcia myszą. Edytor przed zmianą pola woła Before, po zmianie After,
/// a potem Fit – ten poprawia kafelki terenów na zmienionych polach i dookoła nich (w tym samym kroku „Cofnij”).
///
/// Zasady:
///  - pole pomalowane terenem automatycznym dopasowuje się zawsze,
///  - gdy pole zaczęło albo przestało być terenem (także przez gumkę albo inny kafelek), dopasowują się jego sąsiedzi,
///  - kafelek postawiony ręcznie (pojedynczy z palety) zostaje taki, jaki był – do końca tego pociągnięcia.
///
/// Klif działa osobno: edytor woła Raise (pędzel) albo Lower (gumka) – zmieniają one wysokość pola w pamięci,
/// a Fit stawia i zdejmuje skarpy tam, gdzie wysokości się zmieniły.
/// </summary>
public sealed class MapTerrainPass
{
    private readonly HashSet<Vector2Int> manual = new HashSet<Vector2Int>();
    private readonly List<HashSet<Vector2Int>> refit = new List<HashSet<Vector2Int>>();
    private readonly List<HashSet<Vector2Int>> orphans = new List<HashSet<Vector2Int>>();
    private readonly List<MapHeights> target = new List<MapHeights>();            // klif: wysokości pól w tym pociągnięciu
    private readonly List<MapHeights> start = new List<MapHeights>();             // klif: wysokości sprzed tego pociągnięcia
    private readonly List<bool> didRaise = new List<bool>();                      // klif: od ostatniego Fit coś podniesiono
    private readonly List<int> raiseTo = new List<int>();                         // klif: poziom, do którego podnosi to pociągnięcie (-1 = jeszcze nie wiadomo)
    private readonly List<int> lowerFrom = new List<int>();                       // klif: poziom, który obniża to pociągnięcie
    private readonly List<int> sculptTo = new List<int>();                        // klif: poziom, do którego „Podnieś / Obniż teren” wyrównuje pola
    private const int Unset = int.MinValue;                                       // poziom jeszcze nieustalony (poziomy bywają ujemne)
    private readonly List<HashSet<Vector2Int>> raised = new List<HashSet<Vector2Int>>();   // klif: pola o zmienionej wysokości, jeszcze bez skarp
    private bool pending;

    /// <summary>Początek pociągnięcia.</summary>
    public void Reset()
    {
        manual.Clear();
        foreach (var s in refit) s.Clear();
        foreach (var s in orphans) s.Clear();
        for (int i = 0; i < target.Count; i++) { target[i] = null; start[i] = null; didRaise[i] = false; raiseTo[i] = Unset; lowerFrom[i] = Unset; sculptTo[i] = Unset; raised[i].Clear(); }
        pending = false;
    }

    private void Ensure()
    {
        while (refit.Count < MapTerrains.All.Count)
        {
            refit.Add(new HashSet<Vector2Int>());
            orphans.Add(new HashSet<Vector2Int>());
            target.Add(null);
            start.Add(null);
            didRaise.Add(false);
            raiseTo.Add(Unset);
            lowerFrom.Add(Unset);
            sculptTo.Add(Unset);
            raised.Add(new HashSet<Vector2Int>());
        }
    }

    /// <summary>Stan pola przed zmianą: do których terenów należy.</summary>
    public bool[] Before(MapModel m, Vector2Int c)
    {
        var terrains = MapTerrains.All;
        if (terrains.Count == 0) return null;
        var was = new bool[terrains.Count];
        for (int i = 0; i < was.Length; i++) was[i] = !terrains[i].height && terrains[i].Member(m, c);
        return was;
    }

    /// <summary>Pole zostało zmienione. auto = teren, którym je pomalowano (null, gdy to nie teren automatyczny);
    /// manualTile = postawiono na nim pojedynczy kafelek z palety.</summary>
    public void After(MapModel m, Vector2Int c, bool[] was, MapTerrain auto, bool manualTile)
    {
        var terrains = MapTerrains.All;
        if (was == null || terrains.Count == 0) return;
        Ensure();
        if (manualTile) manual.Add(c);
        else if (auto != null) manual.Remove(c);

        for (int i = 0; i < terrains.Count && i < was.Length; i++)
        {
            var t = terrains[i];
            if (t.height) continue;   // klif: tylko przez Raise / Lower
            bool now = t.Member(m, c);
            if (t == auto) { refit[i].Add(c); pending = true; }
            if (now == was[i]) continue;
            pending = true;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    refit[i].Add(new Vector2Int(c.x + dx, c.y + dy));
            if (!now && t.overlay) orphans[i].Add(c);
        }
        // zmiana podłoża (np. drogi) obok schodów: klif sprawdza swoje pola dookoła – środek schodów dobiera tło do drogi
        TouchHeights(m, c);
    }

    private int IndexOf(MapTerrain t)
    {
        Ensure();
        return MapTerrains.All.IndexOf(t);
    }

    private MapHeights Target(MapModel m, int i)
    {
        if (target[i] == null)
        {
            start[i] = MapTerrains.All[i].ComputeHeights(m);
            target[i] = start[i].Clone();
        }
        return target[i];
    }

    /// <summary>Klif: wysokości pól w tym pociągnięciu (do testów i podglądu).</summary>
    public MapHeights HeightsOf(MapModel m, MapTerrain t)
    {
        int i = IndexOf(t);
        return i < 0 ? null : Target(m, i);
    }

    /// <summary>Klif: wysokość pola w tym pociągnięciu (na początku wyliczona ze skarp na mapie).</summary>
    public int HeightAt(MapModel m, MapTerrain t, Vector2Int c)
    {
        int i = IndexOf(t);
        return i < 0 ? 0 : Target(m, i).At(c);
    }

    /// <summary>
    /// Klif: ustala poziomy pociągnięcia według pola, na którym się zaczęło – pędzel podnosi pola tego samego poziomu
    /// o jeden (zaczęte na trawie buduje wzniesienie, zaczęte na wzniesieniu – piętro), gumka obniża pola tego poziomu.
    /// </summary>
    public void BeginLevel(MapModel m, MapTerrain t, Vector2Int start)
    {
        int i = IndexOf(t);
        if (i < 0 || raiseTo[i] != Unset) return;
        int k = Target(m, i).At(start);
        raiseTo[i] = k + 1;
        if (k > 0) lowerFrom[i] = k;
    }

    /// <summary>Klif: podnosi pole o poziom. Zwraca false, gdy pole nie jest na poziomie, od którego zaczęło się pociągnięcie,
    /// albo leży na samym brzegu swojego wzniesienia (piętro musi zostawić pod sobą skarpę niższego poziomu).</summary>
    public bool Raise(MapModel m, MapTerrain t, Vector2Int c)
    {
        int i = IndexOf(t);
        if (i < 0 || !m.InBounds(c)) return false;
        var map = Target(m, i);
        BeginLevel(m, t, c);
        int level = raiseTo[i];
        if (map.At(c) != level - 1) return false;
        if (level > 1)
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    if (map.Lower(c.x + dx, c.y + dy, level - 1)) return false;
        map.Set(c, level);
        raised[i].Add(c);
        didRaise[i] = true;
        pending = true;
        return true;
    }

    /// <summary>
    /// Klif: gdy pociągnięcie odcięło kawałek terenu, ten kawałek też idzie w górę – dzięki temu wzniesienie można
    /// narysować samą linią dookoła. Liczy się to tak: pola nie wyższe niż poziom startu tworzyły przed pociągnięciem
    /// spójne obszary (chodząc w 4 strony); jeśli linia rozcięła taki obszar na części, zostaje największa z nich,
    /// a pozostałe są wypełniane. Krawędź mapy też zamyka obwód: linia od krawędzi do krawędzi odcina mniejszą część
    /// mapy, i to ona staje się wzniesieniem. Gdy obszar dotykał krawędzi mapy, zostaje największa z części, które
    /// nadal jej dotykają (pętla w środku mapy wypełnia się więc zawsze, nawet bardzo duża).
    /// Dołków zrobionych wcześniej gumką to nie rusza – nie są częścią rozciętego obszaru.
    /// </summary>
    private void FillEnclosed(int i)
    {
        var now = target[i];
        var before = start[i];
        int level = raiseTo[i];
        if (now == null || before == null || level < 1 || !now.SameArea(before)) return;

        int[] sizeNow, sizeBefore;
        bool[] edgeNow, edgeBefore;
        int[] labelNow = Regions(now, level - 1, out sizeNow, out edgeNow);
        if (sizeNow.Length < 2) return;
        int[] labelBefore = Regions(before, level - 1, out sizeBefore, out edgeBefore);

        // dla każdego obszaru sprzed pociągnięcia: która z jego dzisiejszych części zostaje
        var parent = new int[sizeNow.Length];
        for (int k = 0; k < parent.Length; k++) parent[k] = -1;
        for (int k = 0; k < labelNow.Length; k++)
            if (labelNow[k] >= 0 && parent[labelNow[k]] < 0) parent[labelNow[k]] = labelBefore[k];
        var keep = new int[sizeBefore.Length];
        var parts = new int[sizeBefore.Length];
        for (int k = 0; k < keep.Length; k++) keep[k] = -1;
        for (int n = 0; n < parent.Length; n++)
        {
            int b = parent[n];
            if (b < 0) continue;
            parts[b]++;
            if (edgeBefore[b] && !edgeNow[n]) continue;          // obszar sięgał krawędzi mapy: zostać może tylko część, która nadal jej dotyka
            if (keep[b] < 0 || sizeNow[n] > sizeNow[keep[b]]) keep[b] = n;
        }

        int w = now.width;
        for (int k = 0; k < now.h.Length; k++)
        {
            int n = labelNow[k];
            if (n < 0 || now.h[k] != level - 1) continue;
            int b = parent[n];
            if (b < 0 || parts[b] < 2 || keep[b] == n) continue;
            // piętro nie może stanąć tuż przy polu niższym o dwa poziomy
            int x = k % w, y = k / w;
            bool ok = true;
            for (int dy = -1; dy <= 1 && ok; dy++)
                for (int dx = -1; dx <= 1 && ok; dx++)
                    ok = !now.Lower(now.origin.x + x + dx, now.origin.y + y + dy, level - 1);
            if (!ok) continue;
            now.h[k] = level;
            raised[i].Add(new Vector2Int(now.origin.x + x, now.origin.y + y));
        }
    }

    // spójne obszary pól mapy nie wyższych niż max (chodząc w 4 strony): numer obszaru każdego pola (-1 = poza),
    // wielkość każdego obszaru i to, czy dotyka krawędzi mapy
    private static int[] Regions(MapHeights map, int max, out int[] sizes, out bool[] edge)
    {
        int w = map.width, hgt = map.heightCells;
        var label = new int[map.h.Length];
        for (int k = 0; k < label.Length; k++) label[k] = -1;
        var sizeList = new List<int>();
        var edgeList = new List<bool>();
        var stack = new Stack<int>();
        for (int y0 = 1; y0 < hgt - 1; y0++)
            for (int x0 = 1; x0 < w - 1; x0++)
            {
                int s = y0 * w + x0;
                if (label[s] >= 0 || map.h[s] > max) continue;
                int id = sizeList.Count, count = 0;
                bool touches = false;
                label[s] = id;
                stack.Push(s);
                while (stack.Count > 0)
                {
                    int a = stack.Pop();
                    count++;
                    int x = a % w, y = a / w;
                    if (x == 1 || y == 1 || x == w - 2 || y == hgt - 2) touches = true;
                    if (x > 1) Visit(a - 1, id, map, max, label, stack);
                    if (x < w - 2) Visit(a + 1, id, map, max, label, stack);
                    if (y > 1) Visit(a - w, id, map, max, label, stack);
                    if (y < hgt - 2) Visit(a + w, id, map, max, label, stack);
                }
                sizeList.Add(count);
                edgeList.Add(touches);
            }
        sizes = sizeList.ToArray();
        edge = edgeList.ToArray();
        return label;
    }

    private static void Visit(int b, int id, MapHeights map, int max, int[] label, Stack<int> stack)
    {
        if (label[b] >= 0 || map.h[b] > max) return;
        label[b] = id;
        stack.Push(b);
    }

    /// <summary>Klif: obniża pole o poziom. Zwraca false, gdy pole jest na innym poziomie niż pierwsze obniżone w tym
    /// pociągnięciu albo styka się z wyższym piętrem (najpierw trzeba obniżyć piętro).</summary>
    public bool Lower(MapModel m, MapTerrain t, Vector2Int c)
    {
        int i = IndexOf(t);
        if (i < 0 || !m.InBounds(c)) return false;
        var map = Target(m, i);
        int k = map.At(c);
        if (k <= 0 && !HasLowerNeighbour(map, c, k)) return false;   // na płaskim terenie gumka nie kopie; brzeg dołka – tak
        if (raiseTo[i] == Unset) raiseTo[i] = k + 1;
        if (lowerFrom[i] == Unset) lowerFrom[i] = k;
        if (k != lowerFrom[i]) return false;
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
                if (map.At(new Vector2Int(c.x + dx, c.y + dy)) > k) return false;
        map.Set(c, k - 1);
        raised[i].Add(c);
        pending = true;
        return true;
    }

    /// <summary>
    /// Klif: odwraca skarpę na polu c na drugą stronę (ta sama linia, wzniesienie po przeciwnej stronie) i zapamiętuje to,
    /// żeby edytor jej nie przestawiał. Gdy po odwróceniu skarpa jest taka, jaką i tak wyliczyłby edytor, znacznik znika.
    /// </summary>
    public bool Flip(MapModel m, MapTerrain t, Vector2Int c)
    {
        int i = IndexOf(t);
        if (i < 0 || !m.InBounds(c)) return false;
        string other = t.OppositeTile(m.GetTile(t.layer, c));
        if (other == null) return false;
        var map = Target(m, i);
        m.SetTile(t.layer, c, other);
        int shape = t.ShapeAt(map, c);
        bool natural = shape != 0 && t.TileFor(shape) == other;
        m.SetTile(MapTerrains.FlipLayer, c, natural ? null : "1");
        return true;
    }

    private static bool HasLowerNeighbour(MapHeights map, Vector2Int c, int k)
    {
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
                if ((dx != 0 || dy != 0) && map.Lower(c.x + dx, c.y + dy, k)) return true;
        return false;
    }

    /// <summary>
    /// „Podnieś / Obniż teren”: poziom pociągnięcia ustala pole, od którego się zaczęło. Nowy poziom (o jeden wyżej albo
    /// niżej) powstaje tylko wtedy, gdy ani to pole, ani żadne z 8 pól dookoła nie ma skarpy. Przy skarpie kliknięcie
    /// poszerza to, co już jest (prośba Damiana z 19.12.2026 – wcześniej klik na brzegu wzniesienia robił drugi stopień):
    /// podnoszenie wyrównuje do najwyższego pola w tym kwadracie 3×3, obniżanie – do najniższego.
    /// </summary>
    public void BeginSculpt(MapModel m, MapTerrain t, Vector2Int start, bool up)
    {
        int i = IndexOf(t);
        if (i < 0 || sculptTo[i] != Unset) return;
        var map = Target(m, i);
        bool cliffNear = false;
        int hi = int.MinValue, lo = int.MaxValue;
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                var p = new Vector2Int(start.x + dx, start.y + dy);
                if (!m.InBounds(p)) continue;
                int h = map.At(p);
                hi = Math.Max(hi, h);
                lo = Math.Min(lo, h);
                if (HasLowerNeighbour(map, p, h)) cliffNear = true;
            }
        int k = map.At(start);
        sculptTo[i] = !cliffNear ? k + (up ? 1 : -1) : up ? hi : lo;
    }

    /// <summary>
    /// „Podnieś teren” / „Obniż teren” (pomysł Damiana z 19.12.2026): kliknięte pole zostaje zwykłym podłożem, a skarpy
    /// dostają pola, które się z nim stykają. Podniesienie: pole i 8 pól dookoła idą na poziom L, więc skarpy stają na
    /// tych ośmiu (wzniesienie widać od połowy sąsiednich pól). Obniżenie: samo pole schodzi na poziom L, a skarpy
    /// stają na sąsiadach, które zostały wyżej (dołek). Teren dookoła dopasowuje się tak, żeby sąsiednie pola różniły
    /// się najwyżej o poziom: przy podnoszeniu dalsze pola dostają niższe stopnie, przy obniżaniu – odwrotnie.
    /// Przeciągnięcie wyrównuje kolejne pola do tego samego poziomu (z pierwszego pola) – nie rośnie w nieskończoność.
    /// </summary>
    public bool Sculpt(MapModel m, MapTerrain t, Vector2Int c, bool up)
    {
        int i = IndexOf(t);
        if (i < 0 || !m.InBounds(c)) return false;
        var map = Target(m, i);
        BeginSculpt(m, t, c, up);
        int level = sculptTo[i];
        if (up ? map.At(c) > level : map.At(c) < level) return false;   // pole już wyżej (niżej) niż ten poziom
        bool changed = false;
        int limit = Math.Max(m.Size.x, m.Size.y) + 2;
        for (int r = 0; r <= limit; r++)
        {
            // podnoszenie: pierścień r musi mieć co najmniej level − max(0, r − 1); obniżanie: najwyżej level + r
            int need = up ? level - Math.Max(0, r - 1) : level + r;
            bool any = false;
            for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
                    var p = new Vector2Int(c.x + dx, c.y + dy);
                    if (!m.InBounds(p)) continue;
                    int h = map.At(p);
                    if (up ? h >= need : h <= need) continue;
                    map.Set(p, need);
                    raised[i].Add(p);
                    any = true;
                }
            if (any) changed = true;
            else if (r >= 1) break;   // dalej teren już pasuje (sąsiednie pola różnią się najwyżej o poziom)
        }
        if (changed) pending = true;
        return changed;
    }

    /// <summary>Klif: pole zmieniło się inaczej niż wysokością (np. doszły albo zniknęły schody) – skarpy na nim i obok trzeba ustawić od nowa.</summary>
    public void Touch(MapModel m, MapTerrain t, Vector2Int c)
    {
        int i = IndexOf(t);
        if (i < 0) return;
        Target(m, i);
        raised[i].Add(c);
        pending = true;
    }

    private void TouchHeights(MapModel m, Vector2Int c)
    {
        var terrains = MapTerrains.All;
        for (int i = 0; i < terrains.Count; i++)
        {
            if (!terrains[i].height || terrains[i].stairs.Count == 0) continue;
            bool near = false;
            for (int dy = -1; dy <= 1 && !near; dy++)
                for (int dx = -1; dx <= 1 && !near; dx++)
                    near = terrains[i].StairMiddle(m.GetTile(MapElements.Ground, new Vector2Int(c.x + dx, c.y + dy))) != 0;
            if (near) Touch(m, terrains[i], c);
        }
    }

    /// <summary>Schody doszły albo zniknęły na polu c: tereny obok (droga) dopasowują się od nowa.</summary>
    public void RefitAround(Vector2Int c)
    {
        Ensure();
        var terrains = MapTerrains.All;
        for (int i = 0; i < terrains.Count; i++)
        {
            if (terrains[i].height) continue;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    refit[i].Add(new Vector2Int(c.x + dx, c.y + dy));
        }
        pending = true;
    }

    /// <summary>Dopasowuje zebrane pola. Zwraca true, gdy coś się zmieniło.</summary>
    public bool Fit(MapModel m)
    {
        if (!pending) return false;
        pending = false;
        var terrains = MapTerrains.All;
        bool changed = false;
        for (int i = 0; i < terrains.Count && i < refit.Count; i++)
        {
            var t = terrains[i];
            if (t.height)
            {
                refit[i].Clear();
                orphans[i].Clear();
                if (raised[i].Count == 0 || target[i] == null) continue;
                if (didRaise[i]) { didRaise[i] = false; FillEnclosed(i); }
                // zmiana wysokości pola kasuje jego ręcznie odwróconą skarpę – edytor ustawi ją od nowa
                foreach (var c in raised[i])
                    if (start[i] != null && start[i].At(c) != target[i].At(c)) m.SetTile(MapTerrains.FlipLayer, c, null);
                // skarpy na polach o zmienionej wysokości i dookoła nich
                var cells = new HashSet<Vector2Int>();
                foreach (var c in raised[i])
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                            cells.Add(new Vector2Int(c.x + dx, c.y + dy));
                foreach (var c in cells)
                    if (t.ApplyHeight(m, c, target[i])) changed = true;
                // wysokości zapisujemy w etapie; przy pierwszej zmianie w etapie bez tej warstwy – wszystkie naraz
                if (MapTerrains.HeightsLayerOf(m) == null)
                {
                    var map = target[i];
                    for (int k = 0; k < map.h.Length; k++)
                        if (map.h[k] != 0)
                            m.SetTile(MapTerrains.HeightLayer, new Vector2Int(map.origin.x + k % map.width, map.origin.y + k / map.width), map.h[k].ToString());
                }
                foreach (var c in raised[i])
                {
                    int level = target[i].At(c);
                    if (m.SetTile(MapTerrains.HeightLayer, c, level != 0 ? level.ToString() : null)) changed = true;
                }
                raised[i].Clear();
                continue;
            }
            foreach (var c in orphans[i])
                if (!manual.Contains(c) && t.ClearOrphan(m, c)) changed = true;
            foreach (var c in refit[i])
                if (!manual.Contains(c) && t.Fit(m, c)) changed = true;
            orphans[i].Clear();
            refit[i].Clear();
        }
        return changed;
    }
}
