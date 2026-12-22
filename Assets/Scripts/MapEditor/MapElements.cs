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
    public int section;       // część kategorii w palecie (między częściami kreska), np. w „Podłożu”: 0 = teren automatyczny, 1 = reszta
    public int order;
    public MapTerrain terrain; // teren automatyczny: kafelek z zestawu dobiera się sam do sąsiednich pól (MapTerrains.cs)

    /// <summary>Pod tym kluczem element jest w palecie (teren automatyczny ma własny, inny niż klucz kafelka).</summary>
    public string Id { get { return customId ?? (terrain != null ? terrain.id : key); } }
    public string customId;    // własny klucz elementu w palecie (np. schody na klifie)
    public bool stairs;        // schody na klifie: klik na skarpie stawia środek schodów, zakończenia dobierają się same
    public int sculpt;         // klif: 1 = „Podnieś teren”, -1 = „Obniż teren” (kliknięte pole zostaje podłożem, skarpy dostają sąsiedzi)
    public MapElement bridgeMiddle;   // most automatyczny: środek mostu (kafelek albo prefab); przy brzegu staje kładka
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
    public const string CatAuto = "Teren automatyczny";   // od 20.12.2026 część „Podłoża” (section 0), nie osobna kategoria
    public const string CatOther = "Inne";                // pola zabijające, drogi, brzegi wody i przepaści, skarpy i schody (pojedyncze kafelki)

    // części kategorii „Inne” (między częściami kreska)
    private const int OtherDeadly = 0, OtherRoads = 1, OtherWaterShores = 2, OtherChasmShores = 3, OtherCliffs = 4, OtherStairs = 5,
                      OtherBridges = 6;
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
        CatGround, CatObstacles, CatHazards, CatButtons, CatBlocks, CatBridges, CatArrows,
        CatTeleports, CatUnits, CatWeapons, CatItems, CatDecor, CatOther
        // „Próbne” (CatTest) – bez miejsca w palecie (prośba Damiana z 20.12.2026); kafelki próbne edytor dalej zna
    };

    // ---------- nazwy ----------
    private static readonly Dictionary<string, string> NamesTiles = new Dictionary<string, string>
    {
        { "Forest_Ground", "Ziemia leśna" }, { "Grass_2", "Trawa" }, { "ConstructionField", "Pole do budowy" },
        { "Slippery_Tile_Ice", "Lód" }, { "Water", "Woda" }, { "Lava", "Lawa" }, { "Chasm", "Przepaść" },
        { "Swamp", "Bagno" }, { "Grease", "Smar" }, { "InductionHob", "Płyta indukcyjna" }, { "Spikes", "Kolce" },
        { "Stone", "Skała" }, { "Wall_Tile_Square", "Mur kwadratowy" }, { "Wall_Tile_Circle", "Mur okrągły" },
        { "Wall_Built", "Mur zbudowany" }, { "Concrate", "Beton" }, { "Concrate_Cracked", "Beton pęknięty" },
        { "Concrate_Crushed", "Beton skruszony" }, { "Bridge_Standard_Tile", "Most zwykły" },
        { "Arrow_Up", "Strzałka w górę" }, { "Arrow_Down", "Strzałka w dół" }, { "Arrow_Left", "Strzałka w lewo" },
        { "Arrow_Right", "Strzałka w prawo" }, { "Arrow_Cross", "Skrzyżowanie strzałek" },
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
        { "bridge_sprites_stone_intact", "Most niebieski" }, { "Bridge_Falling", "Most spadający" }, { "Bridge_Cyclic", "Most cykliczny" },
        // strzałki
        { "Arrow_SwitchRight_0", "Strzałka zmienna: prawo i lewo" }, { "Arrow_SwitchUp_0", "Strzałka zmienna: góra i dół" },
        // teleporty
        { "Teleport_OneWay", "Jednokierunkowy: wejście" }, { "Teleport_OneWay_Exit", "Jednokierunkowy: wyjście" },
        { "Teleport_BiDirectional", "Dwukierunkowy" }, { "Teleport_OneTime", "Jednorazowy: wejście" },
        { "Teleport_OneTime_Exit", "Jednorazowy: wyjście" }, { "MysteryEntrance", "Tajne przejście: wejście" },
        { "MysteryExit", "Tajne przejście: wyjście" }, { "MysteryTrigger", "Tajne przejście: wyzwalacz" },
        // jednostki
        { "Player", "Żołnierz" }, { "GeneralTit", "Generał Tit" },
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
        { "Milk", "Mleko" }, { "Remains", "Resztki" }, { "Chest", "Skrzynia" },
        { "Forest_Tree_Forked", "Drzewo rozwidlone" },
        { "Forest_Tree_Leaning", "Drzewo pochylone" },
        { "Forest_Tree_Spruce", "Świerk" },
        // pułapki
        { "Ball", "Kula" }, { "Hole_Open", "Dziura (Forest)" }, { "Hole_Buried", "Kopiec (Forest)" },
        { "Forest_Hole_Open", "Dziura (Forest)" }, { "Forest_Hole_Buried", "Kopiec (Forest)" }, { "Geyser_sprites_inactive_0", "Gejzer" },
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

    /// <summary>Kafelek podłogi krainy (na razie wszystkie krainy mają podłogę lasu – inne zestawy dojdą z grafikami).</summary>
    public static string FloorKey(int world)
    {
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
            all.Add(e);
            byKey[e.key] = e;
        }

        // tereny automatyczne: zestawy kafelków, które edytor sam dobiera do sąsiednich pól – na początku „Podłoża”
        foreach (var e in MapTerrains.Build(all, CatGround))
        {
            e.section = 0;
            e.order = AutoOrder(e);
            all.Add(e);
            byKey[e.Id] = e;
        }

        // mosty automatyczne (21.12.2026): każdy rodzaj mostu; pole przy brzegu dostaje kładkę (MapEditor.Bridges.cs)
        string[] middles = { "Tiles/Bridge/Bridge_Standard_Tile", "bridge_sprites_stone_intact", "Bridge_Falling", "Bridge_Cyclic" };
        for (int i = 0; i < middles.Length; i++)
        {
            MapElement mid = null;
            foreach (var e in all)
                if (e.key == middles[i] || Last(e.key) == middles[i]) { mid = e; break; }
            if (mid == null) continue;
            var auto = new MapElement
            {
                key = mid.key, name = mid.name, category = CatBridges, isTile = mid.isTile, layer = mid.layer,
                clears = mid.clears, group = mid.group, parent = mid.parent, order = 10 + i,
                customId = "AutoBridge/" + mid.key, bridgeMiddle = mid,
            };
            all.Add(auto);
            byKey[auto.Id] = auto;
        }

        all.Sort((a, b) =>
        {
            int c = a.order.CompareTo(b.order);
            return c != 0 ? c : NaturalCompare(a.name, b.name);
        });
        foreach (string c in CategoryOrder)
            foreach (var e in all)
                if (e.category == c) { categories.Add(c); break; }
    }

    // Kolejność terenu automatycznego na początku „Podłoża” (prośba Damiana z 20.12.2026):
    // Podnieś teren, Obniż teren, Klif, Schody, Droga, Woda, Przepaść; nowe tereny – za nimi.
    private static int AutoOrder(MapElement e)
    {
        if (e.sculpt > 0) return 1;
        if (e.sculpt < 0) return 2;
        if (e.terrain != null && e.terrain.height && !e.stairs) return 3;
        if (e.stairs) return 4;
        if (e.terrain != null && !e.terrain.overlay) return 5;
        if (e.terrain != null && e.terrain.baseKey != null && e.terrain.baseKey.EndsWith("Water", StringComparison.Ordinal)) return 6;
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
        e.name = NamesTiles.TryGetValue(last, out custom) ? custom : PrettyTile(last);

        bool test = last.StartsWith("AA", StringComparison.Ordinal) || last.StartsWith("Pr", StringComparison.Ordinal) && last.EndsWith("ba", StringComparison.Ordinal)
                    || last == "proba";

        if (k.StartsWith("Tiles/Arrows/", StringComparison.Ordinal)) { e.layer = Arrows; e.category = CatArrows; e.order = 10; }
        else if (k.StartsWith("Tiles/Bridge/", StringComparison.Ordinal)) { e.layer = Bridges; e.category = CatOther; e.section = OtherBridges; e.order = 60; }
        else if (k.StartsWith("Tiles/Slippery/", StringComparison.Ordinal))
        {
            e.layer = Slippery; e.category = CatGround; e.section = 1; e.order = 30; e.clears = new[] { Ground, Deadly, BuildFields };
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
            bool soft = last.StartsWith("Stone", StringComparison.Ordinal);
            e.layer = soft ? Soft : Hard;
            e.clears = new[] { soft ? Hard : Soft };
            e.category = CatObstacles;
            // kolejność: skały, beton (od całego do skruszonego), mur zbudowany, pozostałe mury (prośba Damiana z 20.12.2026)
            e.order = soft ? 10 : last.StartsWith("Concrate", StringComparison.Ordinal) ? 20 : last == "Wall_Built" ? 21 : 22;
        }
        else if (last == "Water" || last == "Lava" || last == "Chasm" || last == "Swamp" || last == "Grease" || last == "InductionHob")
        {
            e.layer = Deadly; e.category = CatOther; e.section = OtherDeadly; e.order = 10; e.clears = new[] { Ground, Slippery, BuildFields };
        }
        else if (last == "ConstructionField")
        {
            e.layer = BuildFields; e.category = CatGround; e.section = 1; e.order = 40; e.clears = new[] { Deadly, Slippery };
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
            e.layer = Ground; e.category = CatGround; e.section = 1; e.order = last == "Forest_Ground" ? 10 : 20;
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
        if (k.StartsWith("Prefabs/FX/", StringComparison.Ordinal) || k.StartsWith("Prefabs/Markers/", StringComparison.Ordinal) ||
            k.StartsWith("Prefabs/UI/", StringComparison.Ordinal))
            return null;

        string last = Last(k);
        var e = new MapElement { key = key, order = 50 };
        string custom;
        e.name = NamesPrefabs.TryGetValue(last, out custom) ? custom : Pretty(last);

        if (prefab.GetComponent<ButtonBase>() != null) { Set(e, CatButtons, "button", Switches, ButtonOrder(last)); }
        else if (prefab.GetComponent<ColorBlock>() != null)
        {
            bool bridge = last.StartsWith("bridge", StringComparison.OrdinalIgnoreCase);
            Set(e, CatBlocks, "block", bridge ? Bridges : Switches, bridge ? 70 : 10);
            if (bridge) { e.category = CatOther; e.section = OtherBridges; }   // pojedynczy most – „Inne”; w „Mostach” automat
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
        }
        else if (prefab.GetComponent<EnemyAI>() != null)
        {
            Set(e, CatUnits, "unit", "Entities/Enemies", 20);
            // wariant towarzysza z bronią w ręku, np. „Enemy_Guard_Pickaxe” → „Strażnik (kilof)”
            int cut = last.LastIndexOf('_');
            string baseName, weaponName;
            if (custom == null && cut > 0 && NamesPrefabs.TryGetValue(last.Substring(0, cut), out baseName) &&
                NamesPrefabs.TryGetValue(last.Substring(cut + 1), out weaponName))
            {
                e.name = baseName + " (" + weaponName.ToLowerInvariant() + ")";
                e.order = 25;
                e.category = null;   // schowany z palety (Damian, 21.12.2026) – broń ustawia się w panelu; etapy z nim się otwierają
            }
        }
        else if (prefab.GetComponent<KillerCreature>() != null) { Set(e, CatObstacles, "unit", "Entities/Enemies", 70); }   // duch, karaluch, pająk – w „Przeszkodach” (Damian, 21.12.2026)
        else if (prefab.GetComponent<GeneralTit>() != null) { Set(e, CatUnits, "unit", "Entities/Interactive", 15); }
        else if (prefab.GetComponent<UnitInventory>() != null) { Set(e, CatUnits, "unit", PlayersParent, 10); }
        else if (prefab.GetComponent<WeaponWorldPickup>() != null) { Set(e, CatWeapons, "pickup", "Entities/Interactive", 10); }
        else if (prefab.GetComponent<GridPickupBase>() != null) { Set(e, CatItems, "pickup", "Entities/Interactive", ItemOrder(prefab)); }
        else if (prefab.GetComponent<RollingBall>() != null) { Set(e, CatHazards, "ball", "Balls", 60); }
        else if (prefab.GetComponent<CyclicDeathTile>() != null) { Set(e, CatHazards, "hazard", "Geysers", 50); }
        else if (prefab.GetComponent<Hole>() != null) { Set(e, CatHazards, "hazard", Other, 40); }
        else if (prefab.GetComponent<DisarmField>() != null) { Set(e, CatHazards, "hazard", Other, 70); }
        else if (k.StartsWith("Prefabs/Decorations/", StringComparison.Ordinal))
        {
            Set(e, CatDecor, "decor", Decor, 10);
            if (custom == null) e.name = DecorName(prefab, last);
        }
        else if (last.StartsWith("Chest", StringComparison.Ordinal)) { Set(e, CatObstacles, "chest", "Entities/Interactive", 60); }
        else { Set(e, CatItems, "other:" + key, "Entities/Interactive", 90); }
        // „Przedmioty”: gwiazdka i koperty (także fioletowa – tajemny kod) na końcu, pod kreską (prośba Damiana z 20.12.2026)
        if (e.category == CatItems)
        {
            if (prefab.GetComponent<StarPickup>() != null) { e.section = 1; e.order = 1; }
            else if (last == "SecretCode" || last.StartsWith("SecretEnvelope", StringComparison.Ordinal)) { e.section = 1; e.order = 2; }
        }
        return e;
    }

    private static readonly Dictionary<string, string> DecorWords = new Dictionary<string, string>
    {
        { "Tree", "Drzewo" }, { "Stone", "Kamień" }, { "Bags", "Worki" }, { "Wagon", "Wóz" }, { "Trunk", "Pień" },
        { "Wood", "Drewno" }, { "Fence", "Płot" }, { "Plant", "Roślina" }, { "Bush", "Krzak" }, { "Flower", "Kwiat" },
    };

    /// <summary>Nazwa ozdoby z nazwy jej obrazka (prefaby ozdób nazywają się na razie wszystkie „Forest_Tree_…”).</summary>
    private static string DecorName(GameObject prefab, string fallback)
    {
        var sr = prefab.GetComponentInChildren<SpriteRenderer>(true);
        string n = sr != null && sr.sprite != null ? sr.sprite.name : fallback;
        n = n.Replace("Forest_", "");
        int cut = n.IndexOf('_');
        string word = cut < 0 ? n : n.Substring(0, cut);
        string rest = cut < 0 ? "" : n.Substring(cut + 1).Replace('_', ' ');
        string pl;
        if (!DecorWords.TryGetValue(word, out pl)) pl = word;
        return (pl + " " + rest).Trim();
    }

    private static void Set(MapElement e, string category, string group, string parent, int order)
    {
        e.category = category; e.group = group; e.parent = parent; e.order = order;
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
