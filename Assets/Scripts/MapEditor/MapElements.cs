using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>Jeden element palety edytora map: kafelek (kładziony na swojej warstwie) albo obiekt z prefabu.</summary>
public sealed class MapElement
{
    public string key;        // klucz zasobu w katalogu etapów (StageCatalog)
    public string name;       // nazwa pokazywana w edytorze
    public string category;
    public bool isTile;
    public string layer;      // kafelek: ścieżka warstwy (tilemapy) w scenie
    public string[] clears;   // kafelek: warstwy czyszczone na tym polu przy kładzeniu (np. woda zdejmuje podłogę)
    public string group;      // obiekt: rodzaj – dwa obiekty tego samego rodzaju nie stoją na jednym polu
    public string parent;     // obiekt: miejsce w hierarchii sceny
    public bool compact;      // w palecie sama ikona (zestawy kafelków bez osobnych nazw)
    public string paletteName;   // krótsza nazwa pod ikoną w palecie (null = name), np. w „Klockach”: „Zielony” zamiast „Klocek zielony”
    public int section;       // część kategorii w palecie (między częściami kreska), np. w „Strzałkach”: 0 = rysowanie, 1 = pojedyncze
    public int order;
    public MapTerrain terrain; // teren automatyczny: kafelek z zestawu dobiera się sam do sąsiednich pól (MapTerrains.cs)

    /// <summary>Pod tym kluczem element jest w palecie (teren automatyczny ma własny, inny niż klucz kafelka).</summary>
    public string Id { get { return customId ?? (terrain != null ? terrain.id : key); } }
    public string customId;    // własny klucz elementu w palecie (np. schody na klifie)
    public bool stairs;        // schody na klifie: klik na skarpie stawia środek schodów, zakończenia dobierają się same
    public int sculpt;         // klif: 1 = „Podnieś teren”, -1 = „Obniż teren” (kliknięte pole zostaje podłożem, skarpy dostają sąsiedzi)
    public MapElement bridgeMiddle;   // most automatyczny: środek mostu (kafelek albo prefab); przy brzegu staje kładka
    public bool arrowDraw;     // „Strzałki (rysowanie)”: kierunek strzałek z ruchu myszy (MapEditor.ArrowDraw.cs)
}

/// <summary>
/// PALETA EDYTORA MAP: lista elementów zbudowana z katalogu zasobów etapów. Tu są zasady:
///  - na którą warstwę trafia który kafelek i co przy tym znika z pola,
///  - do której kategorii należy element i jak się nazywa po polsku,
///  - które zestawy kafelków tworzą teren automatyczny (droga, woda z brzegiem) – szczegóły w MapTerrains.cs.
/// Nowy prefab albo kafelek pojawia się w palecie sam (po „Odśwież katalog zasobów”); żeby dostał polską nazwę,
/// wystarczy dopisać go do tabel Names* niżej.
/// </summary>
public static class MapElements
{
    // ---------- warstwy kafelków w scenie ----------
    public const string Ground = "Grid/Ground";
    public const string Deadly = "Grid/Deadly";
    public const string Slippery = "Grid/Slippery";
    public const string BuildFields = "Grid/BuildFields";
    public const string Soft = "Grid/Obstacles soft";
    public const string Hard = "Grid/Obstacles hard";
    public const string SoftHidden = "Grid/Obstacles soft/ObstaclesSoftDebug";
    public const string HardHidden = "Grid/Obstacles hard/ObstaclesHardDebug";
    public const string Bridges = "Grid/Bridges";
    public const string Arrows = "Grid/Arrows";
    public const string Other = "Grid/Other";
    public const string Decor = "Grid/Decor";
    public const string Switches = "Grid/Switches";

    /// <summary>Miejsce żołnierzy gracza w hierarchii sceny (po nim edytor rozpoznaje żołnierza).</summary>
    public const string PlayersParent = "Entities/Players";

    /// <summary>Kolejność zdejmowania kafelków gumką: od tego, co leży na wierzchu.</summary>
    public static readonly string[] EraseOrder =
    {
        Arrows, Other, Bridges, SoftHidden, HardHidden, Soft, Hard, Decor, Switches, BuildFields, Slippery, Ground, Deadly
    };

    // ---------- kategorie (kolejność na liście w palecie) ----------
    public const string CatGround = "Podłoże";
    public const string CatAuto = "Teren automatyczny";   // od 20.12.2026 na początku „Podłoża”, nie osobna kategoria
    public const string CatOther = "Inne";                // pola zabijające, drogi, brzegi wody i przepaści, skarpy i schody (pojedyncze kafelki)

    // części kategorii „Inne” (między częściami kreska)
    private const int OtherDeadly = 0, OtherRoads = 1, OtherWaterShores = 2, OtherChasmShores = 3, OtherCliffs = 4, OtherStairs = 5,
                      OtherBridges = 6, OtherIceShores = 7;
    public const string CatRoads = "Drogi";
    public const string CatShores = "Brzegi wody i przepaści";
    public const string CatCliffs = "Skarpy i schody";
    public const string CatObstacles = "Przeszkody";
    public const string CatHazards = "Pułapki";
    public const string CatButtons = "Przyciski";
    public const string CatBlocks = "Klocki";
    public const string CatBridges = "Mosty";   // mosty automatyczne (kładka przy brzegu) – prośba Damiana z 21.12.2026
    public const string CatArrows = "Strzałki";
    public const string CatTeleports = "Teleporty";
    public const string CatUnits = "Jednostki";
    public const string CatWeapons = "Bronie";
    public const string CatItems = "Przedmioty";
    public const string CatDecor = "Ozdoby";
    public const string CatTest = "Próbne";

    private static readonly string[] CategoryOrder =
    {
        CatGround, CatDecor, CatObstacles, CatHazards, CatButtons, CatBlocks, CatBridges, CatArrows,
        CatTeleports, CatUnits, CatWeapons, CatItems, CatOther
        // „Próbne” (CatTest) – bez miejsca w palecie (prośba Damiana z 20.12.2026); kafelki próbne edytor dalej zna
    };

    // ---------- nazwy ----------
    private static readonly Dictionary<string, string> NamesTiles = new Dictionary<string, string>
    {
        { "Forest_Ground", "Ziemia leśna" }, { "Winter_Ground", "Śnieg" }, { "Grass_2", "Trawa" }, { "ConstructionField", "Pole do budowy" }, { "Winter_ConstructionField", "Pole do budowy" },
        { "Slippery_Tile_Ice", "Lód" }, { "Water", "Woda" }, { "Winter_Water", "Zimna woda" }, { "Lava", "Lawa" }, { "Chasm", "Przepaść" },
        { "Swamp", "Bagno" }, { "Grease", "Smar" }, { "InductionHob", "Płyta indukcyjna" }, { "Spikes", "Kolce" }, { "Winter_Spikes", "Kolce" },
        { "Stone", "Skała" }, { "Winter_Stone_Small", "Mała skała zimowa" }, { "Wall_Tile_Square", "Mur kwadratowy" }, { "Wall_Tile_Circle", "Mur okrągły" },
        { "Wall_Built", "Mur zbudowany" }, { "Wall_Built_Cracked", "Mur pęknięty" }, { "Wall_Built_Crushed", "Mur skruszony" }, { "Concrate", "Beton" }, { "Concrate_Cracked", "Beton pęknięty" },
        { "Concrate_Crushed", "Beton skruszony" }, { "Bridge_Standard_Tile", "Most" }, { "Winter_Bridge_Standard_Tile", "Most" },
        { "Arrow_Up", "Strzałka w górę" }, { "Arrow_Down", "Strzałka w dół" }, { "Arrow_Left", "Strzałka w lewo" },
        { "Arrow_Right", "Strzałka w prawo" }, { "Arrow_Cross", "Skrzyżowanie strzałek" },
        { "Winter_Wall_Tile_Block", "Zimowy mur kwadratowy" }, { "Winter_Wall_Tile_Diamond", "Zimowy mur rombowy" },
        { "ObstacleSoft_Editor", "Blokada niewidoczna (miękka)" }, { "ObstacleHard_Editor", "Blokada niewidoczna twarda" },
    };

    private static readonly Dictionary<string, string> NamesPrefabs = new Dictionary<string, string>
    {
        // przyciski
        { "GreenButton_EnterAndExit", "Zielony: wejdź i wyjdź" }, { "GreenButton_EnterAndStay", "Zielony: wejdź i zostań" },
        { "RedButton_EnterAndExit 1", "Czerwony: wejdź i wyjdź" }, { "RedButton_EnterAndStay", "Czerwony: wejdź i zostań" },
        { "BlueButton_EnterAndExit_Sprite", "Niebieski: wejdź i wyjdź" }, { "BlueButton_EnterAndStay_Sprite", "Niebieski: wejdź i zostań" },
        { "YellowButton_EnterAndExit_Sprite", "Żółty: wejdź i wyjdź" }, { "YellowButton_EnterAndStayButton_Sprite", "Żółty: wejdź i zostań" },
        { "GrayButton", "Szary: dla kilku" }, { "EndingButton", "Brązowy: z licznikiem" },
        { "PinkPurpleButton_Sprite", "Różowy: podwójna zmiana" }, { "PurplePinkButton_Pressed_Sprite", "Fioletowy: podwójna zmiana" },
        { "TimeButton", "Czasowy" }, { "SecretButton_Brown", "Niespodzianka" }, { "ItemButton", "Na przedmiot" },
        // klocki i mosty
        { "GreenBlock_Up", "Klocek zielony" }, { "RedBlock_Up 1", "Klocek czerwony" }, { "GrayBlock", "Klocek szary" },
        { "BrownBlock", "Klocek brązowy" }, { "PinkBlock", "Klocek różowy" }, { "PurpleBlock_Hidden", "Klocek fioletowy" },
        { "TimeBlock", "Klocek czasowy" }, { "ItemBlock", "Klocek na przedmiot" },
        { "bridge_sprites_stone_intact", "Most na przycisk" }, { "Bridge_Blue", "Most na przycisk" }, { "Winter_Bridge_Blue", "Most na przycisk" }, { "Bridge_Falling", "Most spadający" }, { "Winter_Bridge_Falling", "Most spadający" }, { "Bridge_Cyclic", "Most cykliczny" }, { "Winter_Bridge_Cyclic", "Most cykliczny" },
        // strzałki
        { "Arrow_SwitchRight_0", "Strzałka zmienna: prawo i lewo" }, { "Arrow_SwitchUp_0", "Strzałka zmienna: góra i dół" },
        // teleporty
        { "Teleport_OneWay", "Jednokierunkowy: wejście" }, { "Teleport_OneWay_Exit", "Jednokierunkowy: wyjście" },
        { "Teleport_BiDirectional", "Dwukierunkowy" }, { "Teleport_OneTime", "Jednorazowy: wejście" },
        { "Teleport_OneTime_Exit", "Jednorazowy: wyjście" }, { "MysteryEntrance", "Tajne przejście: wejście" },
        { "MysteryExit", "Tajne przejście: wyjście" }, { "MysteryTrigger", "Tajne przejście: wyzwalacz" },
        // jednostki
        { "Player", "Żołnierz" }, { "GeneralTit", "Generał Tit" }, { "Forest_GeneralTitFort", "Fort Generała Tita 3×3" },
        { "Enemy_AttackReturn", "Atakująco-powracający" }, { "Enemy_Attack", "Atakujący" }, { "Enemy_Guard", "Strażnik" },
        { "Enemy_General", "Generał" }, { "Enemy_Pacifist", "Pacyfista" }, { "Enemy_Sly", "Cwaniak" }, { "Enemy_Thief", "Złodziej" },
        { "Spider", "Pająk" }, { "Roach", "Karaluch" }, { "Ghost", "Duch" },
        // bronie
        { "Armor", "Tarcza" }, { "Bazooka", "Bazuka" }, { "Builder", "Budowniczy" }, { "Camouflage", "Kamuflaż" },
        { "Cook", "Kucharz" }, { "Dynamite", "Dynamit" }, { "Flamethrower", "Miotacz ognia" }, { "Jetpack", "Jetpack" },
        { "Lightsaber", "Miecz świetlny" }, { "Pickaxe", "Kilof" }, { "RunningShoes", "Buty do biegania" },
        { "Slingshot", "Proca" }, { "SpikedFlail", "Kiścień" }, { "Stilts", "Szczudła" }, { "TNT", "Beczka TNT" },
        { "ThievesSet", "Zestaw złodziejski" }, { "Tube", "Dętka" }, { "WaterBalloons", "Balony z wodą" },
        { "WaterRifle", "Karabin na wodę" },
        // przedmioty
        { "Chocolate", "Czekolada" }, { "GreenPaint", "Pomarańczowa farba" }, { "OrangePaint", "Pomarańczowa farba" }, { "Solvent", "Rozpuszczalnik" },
        { "SpeedElixir", "Eliksir szybkości" }, { "Box", "Pudełko" }, { "MapPiece", "Kawałek mapy" }, { "Star", "Gwiazdka" },
        { "SecretCode", "Koperta fioletowa" },
        { "SecretEnvelope_Black", "Koperta czarna" },
        { "SecretEnvelope_Green", "Koperta zielona" },
        { "SecretEnvelope_Pink", "Koperta różowa" },
        { "SecretEnvelope_Red", "Koperta czerwona" },
        { "SecretEnvelope_Yellow", "Koperta żółta" },
        { "Milk", "Mleko" }, { "Remains", "Resztki" }, { "Chest", "Skrzynia" }, { "Winter_Chest", "Zimowa skrzynia" },
        { "Forest_Tree_Forked", "Drzewo rozwidlone" },
        { "Forest_Tree_Leaning", "Drzewo pochylone" },
        { "Forest_Tree_Spruce", "Drzewo duże" },
        { "Winter_Tree_7", "Krzak" },
        // pułapki
        { "Ball", "Kula" }, { "Winter_Ball", "Kula" }, { "Hole_Open", "Dziura (Forest)" }, { "Hole_Buried", "Kopiec (Forest)" },
        { "Forest_Hole_Open", "Dziura (Forest)" }, { "Forest_Hole_Buried", "Kopiec (Forest)" },
        { "Winter_Hole_Open", "Zimowa dziura" }, { "Winter_Hole_Buried", "Zimowa dziura zasypana" },
        { "Geyser_sprites_inactive_0", "Gejzer" }, { "Geyser", "Gejzer" }, { "Winter_Geyser", "Gejzer" },
        { "Disarm_Single", "Rozbrojenie jednorazowe" }, { "Disarm_Reusable", "Rozbrojenie wielorazowe" },
    };

    private static readonly string[] WorldShort =
    {
        "Las", "Zima", "Święta", "Łazienka i kuchnia", "Piwnica", "Ogródek", "Kraina chmur", "Strych", "Pokój dziecięcy", "Finał"
    };

    // ---------- zbudowana paleta ----------
    private static readonly List<MapElement> all = new List<MapElement>();
    private static readonly Dictionary<string, MapElement> byKey = new Dictionary<string, MapElement>();
    private static readonly List<string> categories = new List<string>();
    private static StageCatalog builtFor;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        // przy każdym starcie gry paleta buduje się od nowa (katalog mógł dostać nowe prefaby albo kafelki)
        builtFor = null;
        all.Clear();
        byKey.Clear();
        categories.Clear();
        MapTerrains.Clear();
    }

    public static IList<MapElement> All { get { return all; } }
    public static IList<string> Categories { get { return categories; } }

    public static MapElement Find(string key)
    {
        MapElement e;
        return key != null && byKey.TryGetValue(key, out e) ? e : null;
    }

    /// <summary>Nazwa elementu o podanym kluczu zasobu (dla nieznanego – nazwa pliku).</summary>
    public static string NameOf(string key)
    {
        var e = Find(key);
        if (e != null) return e.name;
        return string.IsNullOrEmpty(key) ? "" : Last(Norm(key));
    }

    /// <summary>Nazwa pliku zasobu z klucza katalogu (np. „GrayButton”) – nowe obiekty nazywają się jak ich prefab.</summary>
    public static string FileName(string key) { return string.IsNullOrEmpty(key) ? "" : Last(key); }

    /// <summary>
    /// Zasada folderów krain (Damian, 23.12.2026): elementy zapisane w wersji innej krainy zamieniają się na wersję krainy
    /// etapu, a gdy jej nie ma – na wspólną z „0. Common”. Element bez żadnej z nich zostaje taki, jaki był.
    /// Wołane przy otwieraniu etapu i przy zmianie jego krainy (miejsce, grupa i ustawienia obiektów zostają).
    /// </summary>
    public static void FitToWorld(StageData d)
    {
        if (d == null || builtFor == null || d.world < 0) return;
        var fit = new Dictionary<string, string>();
        var changed = new List<KeyValuePair<Vector2Int, string>>();
        foreach (var layer in d.layers)
        {
            changed.Clear();
            foreach (var kv in layer.tiles)
            {
                string key = FitKey(kv.Value, d.world, fit);
                if (key != kv.Value) changed.Add(new KeyValuePair<Vector2Int, string>(kv.Key, key));
            }
            foreach (var kv in changed) layer.tiles[kv.Key] = kv.Value;
        }
        // obiekt, który ma wersję wspólną, zapisuje się pod jej kluczem – wygląd krainy dobiera się przy wczytywaniu
        foreach (var o in d.objects)
            if (o.prefab != null && builtFor.SharedKey(o.prefab) == null) o.prefab = FitKey(o.prefab, d.world, fit);
    }

    private static string FitKey(string key, int world, Dictionary<string, string> done)
    {
        if (string.IsNullOrEmpty(key)) return key;
        if (done.TryGetValue(key, out var found)) return found;
        var asset = builtFor.Find(key);
        var fitting = asset != null ? builtFor.FindForWorld(key, world) : null;
        return done[key] = fitting == null || fitting == asset ? key : builtFor.KeyOf(fitting) ?? key;
    }

    /// <summary>
    /// Czy paleta krainy pokazuje element: z folderu krainy – tylko w niej; wspólny („0. Common” albo luzem w kategorii) –
    /// wszędzie, gdzie kraina nie ma własnej wersji.
    /// </summary>
    public static bool AppliesToWorld(MapElement element, int world)
    {
        if (world < 0 || world >= WorldCount) world = 0;
        if (element.terrain != null) return MapTerrains.AppliesToWorld(element.terrain, world);
        if (builtFor == null) return true;

        builtFor.TryGetWorldFamily(element.key, out _, out int folder);
        if (folder < 0) folder = WorldAssetPath.WorldOfName(Norm(FileName(element.key))) + 1;   // plik luzem, np. „Winter_Ball”
        if (folder > 0) return world == folder - 1;

        var asset = builtFor.Find(element.key);
        var variant = builtFor.FindForWorld(element.key, world);
        return variant == null || variant == asset;
    }

    /// <summary>Nazwa elementu bez krainy, według obecnego pliku („Winter_Spikes” i „Forest_Spikes” → „Spikes”).</summary>
    private static string BaseName(string key)
    {
        if (builtFor != null && builtFor.TryGetWorldFamily(key, out string family, out int folder) && folder >= 0) return Last(Norm(family));
        return Last(Norm(key));
    }

    private static string NameFrom(Dictionary<string, string> names, string last, string baseName)
    {
        string name;
        return names.TryGetValue(last, out name) || names.TryGetValue(baseName, out name) || names.TryGetValue("Forest_" + baseName, out name)
            ? name : null;
    }

    public static List<MapElement> InCategory(string category)
    {
        var list = new List<MapElement>();
        foreach (var e in all) if (e.category == category) list.Add(e);
        // części kategorii po kolei (kolejność w części – jak w całej palecie: order, potem nazwa)
        var sorted = new List<MapElement>(list.Count);
        var sections = new SortedSet<int>();
        foreach (var e in list) sections.Add(e.section);
        foreach (int s in sections)
            foreach (var e in list) if (e.section == s) sorted.Add(e);
        return sorted;
    }

    /// <summary>Nazwa warstwy kafelków po polsku (do opisu wybranego elementu).</summary>
    public static string LayerName(string layer)
    {
        switch (layer)
        {
            case Ground: return "podłoże";
            case Deadly: return "woda i zabójcze pola";
            case Slippery: return "śliskie pola";
            case BuildFields: return "pola do budowy";
            case Soft: return "przeszkody miękkie";
            case Hard: return "przeszkody twarde";
            case SoftHidden: return "blokady niewidoczne";
            case HardHidden: return "blokady niewidoczne twarde";
            case Bridges: return "mosty";
            case Arrows: return "strzałki";
            case Other: return "pułapki";
            case Decor: return "ozdoby";
            case Switches: return "przełączniki";
            default: return string.IsNullOrEmpty(layer) ? "" : Last(layer);
        }
    }

    public static string WorldName(int world)
    {
        return world >= 0 && world < WorldShort.Length ? WorldShort[world] : "Las";
    }

    public static int WorldCount { get { return WorldShort.Length; } }

    /// <summary>Kafelek podłogi krainy. Las jest domyślny dla krain bez własnego podłoża.</summary>
    public static string FloorKey(int world)
    {
        // podłoga krainy, potem wspólna, na końcu leśna (żeby mapa krainy bez własnej ziemi nie była pusta)
        for (int step = 0; step < 3 && builtFor != null; step++)
        {
            int wanted = step == 0 ? Mathf.Max(0, world) + 1 : step == 1 ? 0 : 1;
            foreach (var e in all)
                if (e.isTile && e.layer == Ground && e.customId == null && builtFor.TryGetWorldFamily(e.key, out string family, out int folder) &&
                    folder == wanted && Last(family) == "Ground") return e.key;
        }
        foreach (var e in all)
            if (e.isTile && e.layer == Ground && Last(Norm(e.key)) == "Forest_Ground") return e.key;
        foreach (var e in all)
            if (e.isTile && e.category == CatGround && e.layer == Ground && e.terrain == null && !e.stairs) return e.key;
        return null;
    }

    /// <summary>Buduje paletę z katalogu (raz na katalog).</summary>
    public static void Build(StageCatalog catalog)
    {
        if (catalog == null || (builtFor == catalog && all.Count > 0)) return;
        builtFor = catalog;
        all.Clear();
        byKey.Clear();
        categories.Clear();

        foreach (var entry in catalog.entries)
        {
            if (entry == null || entry.asset == null || string.IsNullOrEmpty(entry.key) || byKey.ContainsKey(entry.key)) continue;
            MapElement e = null;
            try
            {
                if (entry.asset is TileBase) e = Tile(entry.key);
                else if (entry.asset is GameObject go) e = Prefab(entry.key, go);
            }
            catch (Exception ex) { Debug.LogWarning("[Edytor] Element „" + entry.key + "” pominięty: " + ex.Message); }
            if (e == null) continue;
            if (entry.hideFromPalette) e.category = null;
            all.Add(e);
            byKey[e.key] = e;
            if (e.category == CatDecor && entry.asset is GameObject dp) DecorDuplicate(e, dp);
        }
        decorSeen.Clear();

        // tereny automatyczne: zestawy kafelków, które edytor sam dobiera do sąsiednich pól – na początku „Podłoża”
        foreach (var e in MapTerrains.Build(all, CatGround))
        {
            e.section = 0;
            e.order = AutoOrder(e);
            all.Add(e);
            byKey[e.Id] = e;
        }

        // mosty automatyczne (21.12.2026): każdy rodzaj mostu; pole przy brzegu dostaje kładkę (MapEditor.Bridges.cs)
        // kolejność w palecie (Damian, 22.12.2026): most, na przycisk, cykliczny, spadający
        // po jednym na każdą wersję: krainy i wspólną (nazwa pliku bez krainy)
        string[] bridgeKinds = { "Bridge_Standard_Tile", "Bridge_Blue", "Bridge_Cyclic", "Bridge_Falling" };
        foreach (var mid in all.ToArray())
        {
            if (mid.customId != null || !OnLayer(mid, Bridges)) continue;
            int i = Array.IndexOf(bridgeKinds, BaseName(mid.key));
            if (i < 0) continue;
            var auto = new MapElement
            {
                key = mid.key, name = mid.name, category = CatBridges, isTile = mid.isTile, layer = mid.layer,
                clears = mid.clears, group = mid.group, parent = mid.parent, order = 10 + i,
                customId = "AutoBridge/" + mid.key, bridgeMiddle = mid,
            };
            all.Add(auto);
            byKey[auto.Id] = auto;
        }

        // „Strzałki (rysowanie)” (21.12.2026): kierunek każdej strzałki wynika z ruchu myszy; na początku „Strzałek”, za kreską pojedyncze
        foreach (var e in all)
            if (e.category == CatArrows) e.section = 1;
        MapElement right = null;
        foreach (var e in all)
            if (e.isTile && Last(e.key) == "Arrow_Right") { right = e; break; }
        if (right != null)
        {
            var draw = new MapElement
            {
                key = right.key, name = "Strzałki (rysowanie)", category = CatArrows, section = 0, isTile = true,
                layer = right.layer, clears = right.clears, order = 0, customId = "ArrowDraw", arrowDraw = true,
            };
            all.Add(draw);
            byKey[draw.Id] = draw;
        }

        all.Sort((a, b) =>
        {
            int c = a.order.CompareTo(b.order);
            return c != 0 ? c : NaturalCompare(a.name, b.name);   // pełna nazwa, nie paletteName
        });
        foreach (string c in CategoryOrder)
            foreach (var e in all)
                if (e.category == c) { categories.Add(c); break; }
    }

    // Kolejność terenu automatycznego na początku „Podłoża” (prośba Damiana z 20.12.2026):
    // Podnieś teren, Obniż teren, Klif, Schody, Droga, (ziemia), Przepaść, nowe tereny, Woda.
    private static int AutoOrder(MapElement e)
    {
        if (e.sculpt > 0) return 1;
        if (e.sculpt < 0) return 2;
        if (e.terrain != null && e.terrain.height && !e.stairs) return 3;
        if (e.stairs) return 4;
        if (e.terrain != null && !e.terrain.overlay) return 5;
        if (e.terrain != null && e.terrain.baseKey != null && e.terrain.baseKey.EndsWith("Water", StringComparison.Ordinal)) return 10;   // za przepaścią i lodem; na jej miejscu ziemia (Damian, 23.12.2026)
        if (e.terrain != null && e.terrain.baseKey != null && e.terrain.baseKey.EndsWith("Chasm", StringComparison.Ordinal)) return 7;
        return 8;
    }

    // ------------------------------------------------------------------
    //  Zasady: kafelki
    // ------------------------------------------------------------------

    private static MapElement Tile(string key)
    {
        string k = Norm(key);
        string last = Last(k);
        var e = new MapElement { key = key, isTile = true, order = 50 };
        string custom;
        string plain = BaseName(key);   // bez krainy
        custom = NameFrom(NamesTiles, last, plain);
        e.name = custom ?? PrettyTile(last);

        bool test = last.StartsWith("AA", StringComparison.Ordinal) || last.StartsWith("Pr", StringComparison.Ordinal) && last.EndsWith("ba", StringComparison.Ordinal)
                    || last == "proba";

        if (k.StartsWith("Tiles/Arrows/", StringComparison.Ordinal)) 
        {
            e.layer = Arrows; e.category = CatArrows;
            // kolejność w palecie (Damian, 23.12.2026): Dół, Góra, Skrzyżowanie, Lewo, Prawo
            int place = Array.IndexOf(new[] { "Arrow_Down", "Arrow_Up", "Arrow_Cross", "Arrow_Left", "Arrow_Right" }, last);
            e.order = 10 + (place >= 0 ? place : 5);
            // pod ikoną sam kierunek (Damian, 22.12.2026); w opisach zostaje „Strzałka w dół”
            e.paletteName = last == "Arrow_Up" ? "Góra" : last == "Arrow_Down" ? "Dół" : last == "Arrow_Left" ? "Lewo" : last == "Arrow_Right" ? "Prawo" : null;
        }
        else if (last == "Winter_Chest_Submerged_Bridge") { e.layer = Bridges; }
        else if (k.StartsWith("Tiles/Bridge/", StringComparison.Ordinal)) { e.layer = Bridges; e.category = CatOther; e.section = OtherBridges; e.order = 60; }
        else if (k.StartsWith("Tiles/Slippery/", StringComparison.Ordinal))
        {
            e.layer = Slippery; e.category = CatOther; e.section = OtherDeadly; e.order = 20;   // sam lód, bez brzegu – „Inne” (Damian, 22.12.2026)
            e.clears = new[] { Ground, Deadly, BuildFields };
        }
        else if (k.StartsWith("Tiles/Props/", StringComparison.Ordinal)) { e.layer = Other; e.category = CatHazards; e.order = 20; }
        else if (last.EndsWith("_Editor", StringComparison.Ordinal) || last.StartsWith("ChatGPT", StringComparison.Ordinal))
        {
            bool hard = last.Contains("Hard");
            e.layer = hard ? HardHidden : SoftHidden;
            e.clears = new[] { hard ? SoftHidden : HardHidden };
            e.category = CatObstacles; e.order = 80;
            if (custom == null) e.name = "Blokada niewidoczna (stara)";
            // stara blokada (kafelek „ChatGPT Image…”) – bez miejsca w palecie (prośba Damiana z 20.12.2026); etapy z nią dalej się otwierają
            if (last.StartsWith("ChatGPT", StringComparison.Ordinal)) e.category = null;
        }
        else if (k.StartsWith("Tiles/Objects/", StringComparison.Ordinal))
        {
            bool soft = last.StartsWith("Stone", StringComparison.Ordinal) || plain.StartsWith("Stone", StringComparison.Ordinal) || key == ForestStoneTile.WinterStoneKey;
            e.layer = soft ? Soft : Hard;
            e.clears = new[] { soft ? Hard : Soft };
            e.category = CatObstacles;
            // kolejność: skały, beton (od całego do skruszonego), mur zbudowany, pozostałe mury (prośba Damiana z 20.12.2026)
            e.order = soft ? 10 : last.StartsWith("Concrate", StringComparison.Ordinal) ? 20 : last == "Wall_Built" ? 21 : last == "Wall_Built_Cracked" ? 22 : last == "Wall_Built_Crushed" ? 23 : 24;
        }
        else if (last == "Water" || last == "Winter_Water" || plain == "Water" || last == "Lava" || last == "Chasm" || last == "Swamp" || last == "Grease" || last == "InductionHob")
        {
            e.layer = Deadly; e.category = CatOther; e.section = OtherDeadly; e.order = 10; e.clears = new[] { Ground, Slippery, BuildFields };
        }
        else if (plain == "ConstructionField" || last == "ConstructionField" || last == "Winter_ConstructionField")
        {
            e.layer = BuildFields; e.category = CatGround; e.order = 40; e.clears = new[] { Deadly, Slippery };
        }
        else if (last == "Grass_2")
        {
            // „Trawa” – usunięta z palety (prośba Damiana z 20.12.2026); etapy, w których leży, dalej się otwierają
            e.layer = Ground; e.clears = new[] { Deadly, Slippery, BuildFields };
            e.category = null;
        }
        else if (k.StartsWith("Resources/", StringComparison.Ordinal))
        {
            // zasoby pomocnicze gry (np. Forest_Stone_Small – leśny wygląd małej skały z „Przeszkód”): bez miejsca w palecie,
            // ale znane edytorowi, żeby etapy, w których leżą, otwierały się i dawały się edytować
            e.layer = last.Contains("Stone") ? Soft : Ground;
            e.clears = last.Contains("Stone") ? new[] { Hard } : new[] { Deadly, Slippery, BuildFields };
            e.category = null;
        }
        else if (last.Contains("_Cliff_") || last == "AAA SKarpa")
        {
            e.layer = Soft; e.category = CatOther; e.section = OtherCliffs; e.order = 10; e.compact = true; e.clears = new[] { Hard };
        }
        else if (last.Contains("_Stairs"))
        {
            // boki schodów (A, C) blokują jak skarpa, środek (B) jest podłogą
            // nazwy: Forest_Stairs_1A1 – druga litera po „Stairs_” mówi, która to część
            string part = last.Substring(last.IndexOf("_Stairs", StringComparison.Ordinal) + 7).TrimStart('_');
            bool side = part.Length >= 2 && (part[1] == 'A' || part[1] == 'C');
            if (side) { e.layer = Soft; e.clears = new[] { Hard }; }
            else { e.layer = Ground; e.clears = new[] { Deadly, Slippery, BuildFields }; }
            e.category = CatOther; e.section = OtherStairs; e.order = 20; e.compact = true;
        }
        else if (last.Contains("_Ice_Shore_"))
        {
            // Śnieg zachodzi na lód. Ręcznie położona nakładka zachowuje śliskie podłoże.
            e.layer = Ground; e.category = CatOther; e.section = OtherIceShores; e.order = 10; e.compact = true;
        }
        else if (last.Contains("_ChasmWater_") || last.Contains("_Chasm_"))
        {
            // brzeg: rysuje się nad wodą albo przepaścią, więc ich nie zdejmuje
            bool water = last.Contains("_ChasmWater_");
            e.layer = Ground; e.category = CatOther; e.section = water ? OtherWaterShores : OtherChasmShores; e.order = 10; e.compact = true;
            e.clears = new[] { Slippery, BuildFields };
        }
        else if (last.Contains("_Road"))
        {
            e.layer = Ground; e.category = CatOther; e.section = OtherRoads; e.order = 10; e.compact = true; e.clears = new[] { Deadly, Slippery, BuildFields };
        }
        else
        {
            e.layer = Ground; e.category = CatGround; e.order = last == "Forest_Ground" || plain == "Ground" ? 6 : 20;   // ziemia krainy zaraz za drogą (Damian, 23.12.2026)
            e.clears = new[] { Deadly, Slippery, BuildFields };
        }

        if (test)   // kafelki próbne (także „AAA SKarpa”) – bez miejsca w palecie
        {
            e.category = CatTest;
            e.section = 0;
            e.compact = false;
        }
        return e;
    }

    // ------------------------------------------------------------------
    //  Zasady: obiekty z prefabów
    // ------------------------------------------------------------------

    private static MapElement Prefab(string key, GameObject prefab)
    {
        string k = Norm(key);
        if (!k.StartsWith("Prefabs/", StringComparison.Ordinal)) return null;
        WorldAssetPath.TryGetFamily(k, out var family, out _);
        if (family.StartsWith("Prefabs/FX/", StringComparison.Ordinal) || family.StartsWith("Prefabs/Markers/", StringComparison.Ordinal) ||
            family.StartsWith("Prefabs/UI/", StringComparison.Ordinal))
            return null;

        string last = Last(k);
        var e = new MapElement { key = key, order = 50 };
        string custom;
        string plain = BaseName(key);   // bez krainy
        custom = NameFrom(NamesPrefabs, last, plain);
        e.name = custom ?? Pretty(last);

        if (prefab.GetComponent<ButtonBase>() != null) { Set(e, CatButtons, "button", Switches, ButtonOrder(last)); }
        else if (prefab.GetComponent<ColorBlock>() != null)
        {
            bool bridge = last.IndexOf("bridge", StringComparison.OrdinalIgnoreCase) >= 0;   // także „Winter_Bridge_Blue”
            Set(e, CatBlocks, "block", bridge ? Bridges : Switches, bridge ? 70 : 10);
            if (bridge) { e.category = CatOther; e.section = OtherBridges; }   // pojedynczy most – „Inne”; w „Mostach” automat
            else BlockPlace(e, last);
        }
        else if (prefab.GetComponent<BridgeFalling>() != null || prefab.GetComponent<BridgeCyclic>() != null)
        {
            Set(e, CatBlocks, "block", Bridges, 80);
            e.category = CatOther; e.section = OtherBridges;
        }
        else if (prefab.GetComponent<YellowArrowBase>() != null) { Set(e, CatArrows, "arrow", Arrows, 30); }
        else if (prefab.GetComponent<TeleportBase>() != null)
        {
            // wejście i wyjście mogą leżeć na jednym polu (np. tajne przejście), dwa wejścia – nie
            bool exit = last.EndsWith("_Exit", StringComparison.Ordinal) || last.EndsWith("Exit", StringComparison.Ordinal);
            bool trigger = last.EndsWith("Trigger", StringComparison.Ordinal);
            Set(e, CatTeleports, trigger ? "teleport-trigger" : exit ? "teleport-exit" : "teleport", Other,
                last.StartsWith("Mystery", StringComparison.Ordinal) ? 40 : 10);
            // w palecie tylko części, od których zaczyna się stawianie (wyjście i wyzwalacz edytor podaje sam –
            // MapEditor.TeleportChain.cs); schowane elementy edytor dalej zna (otwieranie etapów, „Dodaj wyjście”)
            if (exit || trigger) e.category = null;
            else e.paletteName = e.name.Replace(": wejście", "");   // Damian, 22.12.2026; w opisach zostaje „wejście”, bo na mapie jest też wyjście
        }
        else if (prefab.GetComponent<EnemyAI>() != null)
        {
            // kolejność wrogów w palecie (Damian, 22.12.2026)
            string[] enemies = { "Enemy_Attack", "Enemy_AttackReturn", "Enemy_Guard", "Enemy_General", "Enemy_Sly", "Enemy_Pacifist", "Enemy_Thief" };
            int place = Array.IndexOf(enemies, last);
            Set(e, CatUnits, "unit", "Entities/Enemies", 20 + (place >= 0 ? place : enemies.Length));
            e.section = 1;   // wrogowie pod kreską, nad nią żołnierz i generał Tit (Damian, 22.12.2026)
            // wariant towarzysza z bronią w ręku, np. „Enemy_Guard_Pickaxe” → „Strażnik (kilof)”
            int cut = last.LastIndexOf('_');
            string baseName, weaponName;
            if (custom == null && cut > 0 && NamesPrefabs.TryGetValue(last.Substring(0, cut), out baseName) &&
                NamesPrefabs.TryGetValue(last.Substring(cut + 1), out weaponName))
            {
                e.name = baseName + " (" + weaponName.ToLowerInvariant() + ")";
                e.order = 30;
                e.category = null;   // schowany z palety (Damian, 21.12.2026) – broń ustawia się w panelu; etapy z nim się otwierają
            }
        }
        else if (prefab.GetComponent<KillerCreature>() != null) { Set(e, CatHazards, "unit", "Entities/Enemies", 65); }   // duch, karaluch, pająk – w „Pułapkach”, za kulą (Damian, 22.12.2026)
        else if (prefab.GetComponent<GeneralTitFort>() != null) { Set(e, CatUnits, "fort", "Entities/Interactive", 14); }
        else if (prefab.GetComponent<GeneralTit>() != null)
        {
            // sam generał, bez fortu – schowany z palety (Damian, 23.12.2026: zastąpił go fort); etapy z nim się otwierają
            Set(e, CatUnits, "unit", "Entities/Interactive", 15);
            e.category = null;
        }
        else if (prefab.GetComponent<UnitInventory>() != null) { Set(e, CatUnits, "unit", PlayersParent, 10); }
        else if (prefab.GetComponent<WeaponWorldPickup>() != null)
        {
            // kilof, budowniczy, kucharz, potem reszta alfabetycznie; pod kreską bronie dystansowe – zasięg dalszy niż pole obok (Damian, 22.12.2026)
            Set(e, CatWeapons, "pickup", "Entities/Interactive", last == "Pickaxe" ? 10 : last == "Builder" ? 11 : last == "Cook" ? 12 : 20);
            var weapon = prefab.GetComponent<WeaponWorldPickup>().Weapon;
            if (weapon != null && weapon.range >= 2f) e.section = 1;
        }
        else if (prefab.GetComponent<GridPickupBase>() != null) { Set(e, CatItems, "pickup", "Entities/Interactive", ItemOrder(prefab)); }
        else if (prefab.GetComponent<RollingBall>() != null) { Set(e, CatHazards, "ball", "Balls", 60); }
        else if (prefab.GetComponent<CyclicDeathTile>() != null) { Set(e, CatHazards, "hazard", "Geysers", 50); }
        else if (prefab.GetComponent<Hole>() != null) { Set(e, CatHazards, "hazard", Other, 40); }
        else if (prefab.GetComponent<DisarmField>() != null) { Set(e, CatHazards, "hazard", Other, 70); }
        else if (family.StartsWith("Prefabs/Decorations/", StringComparison.Ordinal))
        {
            Set(e, CatDecor, "decor", Decor, 10);
            if (custom == null) e.name = DecorName(prefab, last);
            DecorPlace(e, prefab);
            if (IsShadowDecor(prefab)) e.category = null;   // cień – schowany z palety; etapy z nim się otwierają
        }
        else if (last.StartsWith("Chest", StringComparison.Ordinal) || plain == "Chest" || last == "Winter_Chest") { Set(e, CatObstacles, "chest", "Entities/Interactive", 60); }
        else { Set(e, CatItems, "other:" + key, "Entities/Interactive", 90); }
        // „Przedmioty”: gwiazdka i koperty (także fioletowa – tajemny kod) na końcu, pod kreską (prośba Damiana z 20.12.2026)
        if (e.category == CatItems)
        {
            if (prefab.GetComponent<StarPickup>() != null) { e.section = 1; e.order = 1; }
            else if (last == "SecretCode" || last.StartsWith("SecretEnvelope", StringComparison.Ordinal)) { e.section = 1; e.order = 2; }
        }
        return e;
    }

    // jeden prefab ozdoby bywa w katalogu pod dwoma kluczami (stary klucz zostaje po zmianie nazwy pliku, żeby stare
    // etapy się otwierały) – w palecie zostaje jeden, z kluczem pasującym do obecnej nazwy prefabu (22.12.2026)
    private static readonly Dictionary<GameObject, MapElement> decorSeen = new Dictionary<GameObject, MapElement>();

    private static void DecorDuplicate(MapElement e, GameObject prefab)
    {
        MapElement had;
        if (!decorSeen.TryGetValue(prefab, out had)) { decorSeen[prefab] = e; return; }
        bool eCurrent = Last(e.key) == prefab.name, hadCurrent = Last(had.key) == prefab.name;
        if (eCurrent && !hadCurrent) { had.category = null; decorSeen[prefab] = e; }
        else e.category = null;
    }

    /// <summary>Obrazki ozdób, które są samym cieniem – nie do stawiania w edytorze (Damian, 22.12.2026).</summary>
    private static bool IsShadowDecor(GameObject prefab)
    {
        if (prefab.name == "Forest_Tree_4") return true;   // „Drzewo 6”: ma tylko cień, obrazek drzewa się zgubił
        var sr = prefab.GetComponent<SpriteRenderer>();
        return sr != null && sr.sprite != null && sr.sprite.name.IndexOf("Shadow", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static readonly Dictionary<string, string> DecorWords = new Dictionary<string, string>
    {
        { "Tree", "Drzewo" }, { "Stone", "Kamień" }, { "Bags", "Worki" }, { "Wagon", "Wóz" }, { "Trunk", "Pień" },
        { "Wood", "Drewno" }, { "Fence", "Płot" }, { "Plant", "Roślina" }, { "Bush", "Krzak" }, { "Flower", "Kwiat" },
    };

    // kolejność i nazwy ozdób w palecie, takie same w każdej krainie (Damian, 22.12.2026): obrazek bez nazwy krainy → nazwa;
    // ozdoba spoza listy trafia na koniec, z nazwą z DecorWords
    private static readonly string[,] DecorList =
    {
        { "Tree_1", "Drzewo 1" }, { "Tree_2", "Drzewo 2" }, { "Tree_3", "Drzewo 3" }, { "Tree_7", "Krzak" }, { "Trunk_1", "Pień" },
        { "Fence_1", "Płot 1" }, { "Fence_2", "Płot 2" }, { "Bags_1", "Worki" }, { "Wagon_1", "Wóz" }, { "Plant_1", "Roślina" },
        { "Stone_2", "Kamień" }, { "Wood_1", "Drewno" },
    };

    private static void DecorPlace(MapElement e, GameObject prefab)
    {
        e.order = 10 + DecorList.GetLength(0);
        foreach (var sr in prefab.GetComponentsInChildren<SpriteRenderer>(true))
        {
            if (sr.sprite == null || sr.sprite.name.IndexOf("Shadow", StringComparison.OrdinalIgnoreCase) >= 0) continue;
            int cut = sr.sprite.name.IndexOf('_');
            string image = cut < 0 ? sr.sprite.name : sr.sprite.name.Substring(cut + 1);   // „Winter_Tree_1” → „Tree_1”
            for (int i = 0; i < DecorList.GetLength(0); i++)
                if (image == DecorList[i, 0]) { e.name = DecorList[i, 1]; e.order = 10 + i; return; }
        }
    }

    /// <summary>Nazwa ozdoby z nazwy jej obrazka (prefaby ozdób nazywają się na razie wszystkie „Forest_Tree_…”).</summary>
    private static string DecorName(GameObject prefab, string fallback)
    {
        var sr = prefab.GetComponentInChildren<SpriteRenderer>(true);
        string n = sr != null && sr.sprite != null ? sr.sprite.name : fallback;
        n = n.Replace("Forest_", "").Replace("Winter_", "");
        int cut = n.IndexOf('_');
        string word = cut < 0 ? n : n.Substring(0, cut);
        string rest = cut < 0 ? "" : n.Substring(cut + 1).Replace('_', ' ');
        string pl;
        if (!DecorWords.TryGetValue(word, out pl)) pl = word;
        return (pl + " " + rest).Trim();
    }

    /// <summary>
    /// Czy element należy do warstwy mapy: kafelek – po warstwie tilemapy, obiekt – po miejscu w hierarchii sceny
    /// (np. strzałka zmienna stoi pod „Grid/Arrows”, most spadający pod „Grid/Bridges”).
    /// </summary>
    public static bool OnLayer(MapElement e, string layer)
    {
        return e != null && (e.isTile ? e.layer == layer : e.parent == layer);
    }

    private static void Set(MapElement e, string category, string group, string parent, int order)
    {
        e.category = category; e.group = group; e.parent = parent; e.order = order;
    }

    // kolejność i krótkie nazwy klocków w palecie (Damian, 22.12.2026); w opisach i uwagach zostaje pełna nazwa
    // („Klocek zielony”), żeby nie mylić klocka z przyciskiem tego samego koloru
    private static readonly string[,] BlockList =
    {
        { "Green", "Zielony" }, { "Red", "Czerwony" }, { "Gray", "Szary: dla kilku" }, { "Brown", "Brązowy" },
        { "Pink", "Różowy: podwójna zmiana" }, { "Purple", "Fioletowy: podwójna zmiana" }, { "Time", "Czasowy" }, { "Item", "Na przedmiot" },
    };

    private static void BlockPlace(MapElement e, string file)
    {
        e.order = 10 + BlockList.GetLength(0);
        for (int i = 0; i < BlockList.GetLength(0); i++)
            if (file.StartsWith(BlockList[i, 0], StringComparison.Ordinal)) { e.paletteName = BlockList[i, 1]; e.order = 10 + i; return; }
    }

    private static int ButtonOrder(string name)
    {
        string[] colors = { "Green", "Red", "Blue", "Yellow", "Gray", "Ending", "Pink", "Purple", "Time", "Secret", "Item" };
        for (int i = 0; i < colors.Length; i++)
            if (name.StartsWith(colors[i], StringComparison.Ordinal)) return 10 + i;
        return 40;
    }

    private static int ItemOrder(GameObject prefab)
    {
        if (prefab.GetComponent<QuestPickupBase>() != null) return 10;   // kawałek mapy, tajemny kod
        if (prefab.GetComponent<StarPickup>() != null) return 12;
        if (prefab.GetComponent<BoxPickup>() != null) return 20;
        if (prefab.GetComponent<ItemWorldPickup>() != null) return 30;
        return 40;
    }

    // ------------------------------------------------------------------
    //  Drobne
    // ------------------------------------------------------------------

    /// <summary>Nazwy plików na Macu mają litery z ogonkami zapisane w dwóch znakach – do porównań sklejamy je w jeden.</summary>
    private static string Norm(string s) { return s.Normalize(NormalizationForm.FormC); }

    private static string Last(string key)
    {
        int i = key.LastIndexOf('/');
        string s = i >= 0 ? key.Substring(i + 1) : key;
        int hash = s.IndexOf('#');
        return hash >= 0 ? s.Substring(0, hash) : s;
    }

    private static string Pretty(string name)
    {
        return name.Replace("Forest_", "").Replace("_Sprite", "").Replace('_', ' ').Trim();
    }

    private static readonly Dictionary<string, string> TileWords = new Dictionary<string, string>
    {
        { "Cliff", "Skarpa" }, { "Stairs", "Schody" }, { "Road", "Droga" }, { "ChasmWater", "Brzeg wody" }, { "Chasm", "Brzeg przepaści" },
        { "Ex", "zewn." }, { "In", "wewn." }, { "Side", "bok" }, { "Left", "lewo" }, { "Right", "prawo" }, { "Up", "góra" }, { "Down", "dół" },
        { "Horizontal", "poziomo" }, { "Vertical", "pionowo" },
    };

    /// <summary>
    /// Nazwa kafelka z zestawu bez własnej nazwy (pokazywana w podpowiedzi): „Forest_Cliff_ExLeftDown” → „Skarpa zewn. lewo dół”,
    /// „Forest_Road_12” → „Droga 12”. Nieznane słowa zostają bez zmian.
    /// </summary>
    private static string PrettyTile(string name)
    {
        var sb = new StringBuilder();
        foreach (string part in name.Replace("Forest_", "").Split('_'))
        {
            if (part.Length == 0) continue;
            string whole;
            if (TileWords.TryGetValue(part, out whole)) { AppendWord(sb, whole); continue; }

            // zlepek słów pisanych wielką literą, np. „ExLeftDown”
            var words = new List<string>();
            int start = 0;
            for (int i = 1; i <= part.Length; i++)
                if (i == part.Length || char.IsUpper(part[i])) { words.Add(part.Substring(start, i - start)); start = i; }
            var translated = new List<string>();
            foreach (string w in words)
            {
                string pl;
                if (!TileWords.TryGetValue(w, out pl)) { translated = null; break; }
                translated.Add(pl);
            }
            if (translated != null && translated.Count > 1) foreach (string w in translated) AppendWord(sb, w);
            else AppendWord(sb, part);
        }
        return sb.ToString();
    }

    private static void AppendWord(StringBuilder sb, string word)
    {
        if (sb.Length > 0) sb.Append(' ');
        sb.Append(word);
    }

    /// <summary>Porównanie nazw z liczbami po ludzku: „Drzewo 2” przed „Drzewo 10”.</summary>
    private static int NaturalCompare(string a, string b)
    {
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
            {
                long x = 0, y = 0;
                while (i < a.Length && char.IsDigit(a[i])) x = x * 10 + (a[i++] - '0');
                while (j < b.Length && char.IsDigit(b[j])) y = y * 10 + (b[j++] - '0');
                if (x != y) return x < y ? -1 : 1;
                continue;
            }
            int c = char.ToLowerInvariant(a[i]).CompareTo(char.ToLowerInvariant(b[j]));
            if (c != 0) return c;
            i++; j++;
        }
        return (a.Length - i).CompareTo(b.Length - j);
    }
}
