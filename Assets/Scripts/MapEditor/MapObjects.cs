using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using UnityEngine;

/// <summary>Rola obiektu w grupie: przycisk / wejście (steruje) albo klocek / strzałka / wyjście (jest sterowany).</summary>
public enum LinkRole { None, Controller, Target }

/// <summary>Jedna pozycja listy wyboru w ustawieniach obiektu (wartości w postaci zapisywanej w pliku etapu).</summary>
public sealed class MapOption
{
    public string name;
    public string icon;      // ikona zamiast napisu (HudUi.Icon), np. strzałka kierunku; name zostaje jako opis
    public object value, value2;
}

/// <summary>Jedno ustawienie obiektu pokazywane w edytorze map: pole skryptu na prefabie i sposób jego zmiany.</summary>
public sealed class MapSetting
{
    public const int Whole = 0, Fraction = 1, Choice = 2;

    public string id, label;
    public int type;
    public string path = "", component, field;
    public string field2;                 // wybór zapisujący dwa pola naraz (broń ALBO przybór)
    public float min, max = 99f, step = 1f;
    public string suffix = "";
    public string note;                   // krótka uwaga pod wierszem w panelu (np. „5 = tyle co jednostka”)
    public object def, def2;              // wartości z prefabu
    public List<MapOption> options;
}

/// <summary>Co edytor map wie o obiektach z jednego prefabu: grupa, ustawienia, trasa, pole pilnowania.</summary>
public sealed class MapObjectKind
{
    public string key = "";

    // grupy (przycisk ↔ klocki, pary teleportów)
    public string family;                 // null = obiekt nie należy do żadnej grupy
    public LinkRole role;
    public string groupComponent;
    public int groupDefault;
    public string controllersName, targetsName;   // „przyciski”, „klocki”…
    public string linkLabel;              // napis przycisku łączenia
    public string linkHint;               // podpowiedź w trybie łączenia
    public string missingText;            // gdy w grupie brakuje drugiej strony

    public readonly List<MapSetting> settings = new List<MapSetting>();

    // trasa
    public bool hasRoute, creature;
    public string routeParent = "";
    public readonly List<string> routeFixed = new List<string>();   // punkty trasy, które są już w prefabie (ścieżki)
    public readonly List<string> zeroPaths = new List<string>();    // podobiekty zerowane przy zapisie trasy (Route, Visual)
    public MapSetting routeMode;

    // inne
    public bool guard;                    // strażnik z polem pilnowania
    public string cornerA = "", cornerB = "";     // narożniki pola pilnowania (ścieżki podobiektów)
    public string timedComponent;         // klocek czasowy: skrypt z listą kroków
    public object timedDefault;
    public string secretComponent;        // przycisk niespodzianka: skrypt z listą zmian kafelków
    public object secretDefault;
    public bool decoration;               // dekoracja (komponent Decoration): „Przejście” i „Pozycja”
    public Vector2Int[] decorationCells;  // pola blokowane przez dekorację, względem jej pola
    public bool mound;                    // kopiec (zasypana dziura) – można w nim schować przedmiot
    public MapSetting ballDirection, ballSpeed;   // kula: kierunek i prędkość – rysowane na kuli na mapie
    public MapSetting[] cycleTimes;              // gejzer / most cykliczny: opóźnienie i dwie fazy – liczby na mapie
    public bool cycleSafeFirst;                  // most cykliczny: pierwsza faza (widoczny) jest bezpieczna – zielona
    public bool pickup;                   // przedmiot do podniesienia – można go schować

    // cele etapu i uwagi
    public bool soldier, generalTit, mapPiece, secretCode, star;
    public GeneralTitFort fort;
    public bool walker;                   // żołnierz, towarzysz albo generał Tit – musi stać na zwykłym polu
    public MapSetting content;            // pudełko / przycisk na przedmiot: wybór, który nie powinien zostać pusty
    public bool box;
}

/// <summary>
/// USTAWIENIA OBIEKTÓW W EDYTORZE MAP. Dla każdego prefabu z katalogu ustala (raz), które pola jego skryptów można
/// zmieniać w edytorze, do jakiej rodziny grup należy (zielone przyciski i klocki, teleporty jednokierunkowe…)
/// i czy ma trasę albo pole pilnowania. Wartości są czytane i zapisywane w tej samej postaci co w pliku etapu
/// (StageProp), więc gra nie potrzebuje do nich żadnego osobnego kodu.
/// Nowe ustawienie = jedna linijka w Describe().
/// </summary>
public static class MapObjects
{
    private static StageCatalog catalog;
    private static int world = -1;
    private static readonly Dictionary<string, MapObjectKind> kinds = new Dictionary<string, MapObjectKind>();
    private static readonly MapObjectKind none = new MapObjectKind();
    private static HashSet<string> breakable;
    private static List<MapOption> weapons, items;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        catalog = null;
        world = -1;
        kinds.Clear();
        breakable = null;
        weapons = null;
        items = null;
    }

    public static void Build(StageCatalog c)
    {
        if (catalog == c) return;
        catalog = c;
        kinds.Clear();
        breakable = null;
        weapons = null;
        items = null;
    }

    public static void SetWorld(int value)
    {
        if (world == value) return;
        world = value;
        kinds.Clear();
    }

    public static MapObjectKind Of(StageObject o) { return o != null ? Of(o.prefab) : none; }

    public static MapObjectKind Of(string prefabKey)
    {
        if (string.IsNullOrEmpty(prefabKey) || catalog == null) return none;
        MapObjectKind k;
        if (kinds.TryGetValue(prefabKey, out k)) return k;
        k = none;
        var prefab = catalog.FindForWorld<GameObject>(prefabKey, world);
        if (prefab != null)
        {
            try { k = Describe(prefabKey, prefab); }
            catch (Exception ex)
            {
                Debug.LogWarning("[Edytor] Ustawienia obiektu „" + prefabKey + "” nie zostały odczytane: " + ex.Message);
                k = new MapObjectKind { key = prefabKey };
            }
        }
        kinds[prefabKey] = k;
        return k;
    }

    // ------------------------------------------------------------------
    //  Opis prefabu
    // ------------------------------------------------------------------

    private static MapObjectKind Describe(string key, GameObject prefab)
    {
        var k = new MapObjectKind { key = key };
        var ctx = new StageCodec.Context { catalog = catalog, selfRoot = prefab.transform };
        var root = prefab.transform;

        var button = prefab.GetComponent<ButtonBase>();
        var block = prefab.GetComponent<ColorBlock>();
        var arrow = prefab.GetComponent<YellowArrowBase>();
        var tele = prefab.GetComponent<TeleportBase>();
        var enemy = prefab.GetComponent<EnemyAI>();
        var creature = prefab.GetComponent<KillerCreature>();
        var inventory = prefab.GetComponent<UnitInventory>();

        if (button != null)
        {
            string fam = ButtonFamily(button);
            if (fam != null) Group(k, button, fam, LinkRole.Controller);
            var brown = button as BrownButton;
            if (brown != null)
            {
                int most = brown.idleSprites != null && brown.idleSprites.Length > 1 ? brown.idleSprites.Length - 1 : 9;
                Add(k, Number(ctx, button, "maxClicks", "Limit kliknięć", false, 1, most, 1, ""));
            }
            if (button is GrayButton) Add(k, Number(ctx, button, "requiredPlayers", "Liczba postaci", false, 2, 6, 1, ""));
            if (button is ItemButton)
            {
                k.content = PickTwo(ctx, button, "requiredWeapon", "requiredItem", "Wymaga", "nic");
                Add(k, k.content);
            }
            if (button is SecretButton_RuleTile)
            {
                FieldInfo f;
                var list = Field(ctx, button, "secretTiles", "", out f);
                if (list != null) { k.secretComponent = list.component; k.secretDefault = list.def; }
            }
        }
        else if (block != null)
        {
            string fam = BlockFamily(block);
            if (fam != null) Group(k, block, fam, LinkRole.Target);
            // różowe i fioletowe klocki mają stan początkowy na stałe (osobne prefaby)
            if (!(block is PinkPurpleBlockBase)) Add(k, Bool(ctx, block, "isExtendedAtStart", "Na początku", "wysunięty", "schowany"));
            if (block is TimedColorBlock)
            {
                FieldInfo f;
                var list = Field(ctx, block, "cycleSteps", "", out f);
                if (list != null) { k.timedComponent = list.component; k.timedDefault = list.def; }
            }
        }
        else if (arrow != null)
        {
            Group(k, arrow, "yellow", LinkRole.Target);
            Add(k, Arrows(Enum(ctx, arrow, "pointingAtStart", "Na początku",
                "Left", "w lewo", "Right", "w prawo", "Up", "w górę", "Down", "w dół")));
        }
        else if (tele != null)
        {
            if (tele is Teleport_OneWay) Group(k, tele, "tp1", LinkRole.Controller);
            else if (tele is Teleport_OneWay_Exit) Group(k, tele, "tp1", LinkRole.Target);
            else if (tele is Teleport_BiDirectional) Group(k, tele, "tp2", LinkRole.Controller);
            else if (tele is Teleport_OneTime) Group(k, tele, "tp3", LinkRole.Controller);
            else if (tele is Teleport_OneTime_Exit) Group(k, tele, "tp3", LinkRole.Target);
            else if (tele is Teleport_MysteryTrigger)
            {
                Group(k, tele, "tpm", LinkRole.Controller);
                Add(k, Bool(ctx, tele, "playMusicOnActivation", "Muzyka", "gra", "nie gra"));
            }
            else if (tele is Teleport_MysteryEntrance)
            {
                Group(k, tele, "tpm", LinkRole.Target);
                Add(k, Number(ctx, tele, "activationDuration", "Otwarte przez", true, 0f, 300f, 1f, " s"));
            }
            else if (tele is Teleport_MysteryExit) Group(k, tele, "tpm", LinkRole.Target);
        }

        if (enemy != null)
        {
            Add(k, Number(ctx, enemy, "detectionRange", "Zasięg", false, 1, 20, 1, ""));
            var health = prefab.GetComponent<Health>();
            if (health != null) Add(k, Number(ctx, health, "<MaxHP>k__BackingField", "Życie", false, 10, 990, 10, ""));
            if (inventory != null) Add(k, PickOne(ctx, inventory, "equippedWeapon", "Broń", "brak"));

            var patrol = enemy.patrolRoot != null ? enemy.patrolRoot : root.Find("PatrolPoints");
            if (patrol != null && patrol != root && patrol.IsChildOf(root))
            {
                k.hasRoute = true;
                k.routeParent = StagePath.Relative(root, patrol);
                k.routeMode = Enum(ctx, enemy, "patrolMode", "Ścieżka", "Loop", "w kółko", "PingPong", "tam i z powrotem");
            }
            var a = enemy.guardCornerA != null ? enemy.guardCornerA : root.Find("GuardArea/Corner A");
            var b = enemy.guardCornerB != null ? enemy.guardCornerB : root.Find("GuardArea/Corner B");
            k.guard = enemy.type == EnemyType.Guard && a != null && b != null && a != root && b != root &&
                      a.IsChildOf(root) && b.IsChildOf(root);
            if (k.guard)
            {
                k.cornerA = StagePath.Relative(root, a);
                k.cornerB = StagePath.Relative(root, b);
            }
        }
        else if (creature != null)
        {
            Add(k, SpeedNote(Number(ctx, creature, "speedLevel", "Prędkość", false, 1, 10, 1, "")));
            var route = creature.routeRoot != null ? creature.routeRoot : root.Find("Route");
            if (route != null && route != root && route.IsChildOf(root))
            {
                k.hasRoute = true;
                k.creature = true;
                k.routeParent = StagePath.Relative(root, route);
                for (int i = 0; i < route.childCount; i++) k.routeFixed.Add(StagePath.Relative(root, route.GetChild(i)));
                k.zeroPaths.Add(k.routeParent);
                // obrazek istoty bywa osobnym podobiektem – ma stać na istocie
                var sr = prefab.GetComponentInChildren<SpriteRenderer>(true);
                if (sr != null && sr.transform != root && !sr.transform.IsChildOf(route))
                    k.zeroPaths.Add(StagePath.Relative(root, sr.transform));
                k.routeMode = Enum(ctx, creature, "routeMode", "Trasa", "Loop", "w kółko", "PingPong", "tam i z powrotem");
            }
        }
        else if (inventory != null && prefab.GetComponent<GeneralTit>() == null)
        {
            Add(k, PickOne(ctx, inventory, "equippedWeapon", "Broń", "brak"));
        }

        var ball = prefab.GetComponent<RollingBall>();
        if (ball != null)
        {
            k.ballDirection = Arrows(Enum(ctx, ball, "startDirection", "Kierunek", "Góra", "w górę", "Dół", "w dół", "Lewo", "w lewo", "Prawo", "w prawo"));
            k.ballSpeed = SpeedNote(Number(ctx, ball, "speedLevel", "Prędkość", false, 1, 10, 1, ""));
            Add(k, k.ballDirection);
            Add(k, k.ballSpeed);
        }

        var fallingBridge = prefab.GetComponent<BridgeFalling>();
        if (fallingBridge != null)
            Add(k, Bool(ctx, fallingBridge, "collapsedAtStart", "Na początku", "zawalony", "cały"));

        var cyclicBridge = prefab.GetComponent<BridgeCyclic>();
        if (cyclicBridge != null)
        {
            var bDelay = Number(ctx, cyclicBridge, "delayTime", "Opóźnienie", true, 0f, 120f, 0.5f, " s");
            var bShown = Number(ctx, cyclicBridge, "visibleTime", "Widoczny", true, 0.1f, 120f, 0.5f, " s");
            var bHidden = Number(ctx, cyclicBridge, "hiddenTime", "Schowany", true, 0.1f, 120f, 0.5f, " s");
            if (bDelay != null) bDelay.note = "Na mapie od góry: opóźnienie (jasna), widoczny (zielona), schowany (czerwona)";
            k.cycleTimes = new[] { bDelay, bShown, bHidden };
            k.cycleSafeFirst = true;
            Add(k, bDelay);
            Add(k, bShown);
            Add(k, bHidden);
        }

        var deathTile = prefab.GetComponent<CyclicDeathTile>();
        if (deathTile != null)
        {
            var delay = Number(ctx, deathTile, "delayTime", "Opóźnienie", true, 0f, 120f, 0.5f, " s");
            var kills = Number(ctx, deathTile, "activeTime", "Zabija", true, 0.1f, 120f, 0.5f, " s");
            var safe = Number(ctx, deathTile, "inactiveTime", "Bezpieczne", true, 0.1f, 120f, 0.5f, " s");
            if (delay != null) delay.note = "Na mapie od góry: opóźnienie (jasna), zabija (czerwona), bezpieczne (zielona)";
            k.cycleTimes = new[] { delay, kills, safe };
            Add(k, delay);
            Add(k, kills);
            Add(k, safe);
        }

        var box = prefab.GetComponent<BoxPickup>();
        if (box != null)
        {
            k.box = true;
            k.content = PickTwo(ctx, box, "weapon", "item", "W środku", "puste");
            Add(k, k.content);
        }

        var hole = prefab.GetComponent<Hole>();
        k.mound = hole != null && !hole.startOpen;
        k.pickup = prefab.GetComponent<GridPickupBase>() != null;

        k.generalTit = prefab.GetComponent<GeneralTit>() != null;
        k.fort = prefab.GetComponent<GeneralTitFort>();
        if (k.fort != null)
        {
            Add(k, Arrows(Enum(ctx, k.fort, nameof(GeneralTitFort.direction), "Wejście do fortu",
                "North", "w górę", "South", "w dół", "East", "w prawo", "West", "w lewo")));
            Add(k, Bool(ctx, k.fort, nameof(GeneralTitFort.blocksUnits), "Przejście", "zablokowane", "wolne"));
            Add(k, Bool(ctx, k.fort, nameof(GeneralTitFort.showLeftDecorations), "Dekoracje z lewej", "widoczne", "ukryte"));
            Add(k, Bool(ctx, k.fort, nameof(GeneralTitFort.showRightDecorations), "Dekoracje z prawej", "widoczne", "ukryte"));
        }
        k.soldier = inventory != null && enemy == null && !k.generalTit;
        k.walker = k.soldier || enemy != null || k.generalTit;
        k.mapPiece = prefab.GetComponent<MapPiecePickup>() != null;
        k.secretCode = prefab.GetComponent<SecretCodePickup>() != null;
        k.star = prefab.GetComponent<StarPickup>() != null;
        // dekoracja: przeszkoda miękka (można wyłączyć) i przyciąganie do siatki (można wyłączyć) – 22.12.2026
        var deco = prefab.GetComponent<Decoration>();
        if (deco != null)
        {
            k.decoration = true;
            k.decorationCells = deco.BlockedOffsets;
            Add(k, Bool(ctx, deco, "blocksUnits", "Przejście", "zablokowane", "wolne"));
            Add(k, Bool(ctx, deco, "snapToGrid", "Pozycja", "do siatki", "dowolna"));
        }

        return k;
    }

    private static string ButtonFamily(ButtonBase b)
    {
        if (b is SecretButton_RuleTile) return null;
        if (b is GreenButton_EnterAndExit || b is GreenButton_EnterAndStay) return "green";
        if (b is RedButton_EnterAndExit || b is RedButton_EnterAndStay) return "red";
        if (b is BlueButton_EnterAndExit || b is BlueButton_EnterAndStay) return "blue";
        if (b is YellowButton_EnterAndExit || b is YellowButton_EnterAndStay) return "yellow";
        if (b is GrayButton) return "gray";
        if (b is BrownButton) return "brown";
        if (b is PinkPurpleButtonBase) return "pink";
        if (b is TimeButton) return "time";
        if (b is ItemButton) return "item";
        return null;
    }

    private static string BlockFamily(ColorBlock c)
    {
        if (c is GreenBlock) return "green";
        if (c is RedBlock) return "red";
        if (c is BlueBlock) return "blue";
        if (c is BrownBlock) return "brown";
        if (c is PinkPurpleBlockBase) return "pink";
        if (c is TimedColorBlock) return "time";
        if (c is ItemBlock) return "item";
        if (c.GetType().Name.Contains("Gray")) return "gray";   // tak rozpoznaje je rejestr szarych klocków w grze
        return null;
    }

    private static void Group(MapObjectKind k, Component c, string family, LinkRole role)
    {
        var f = StageCodec.FindField(c.GetType(), "groupId");
        if (f == null || f.FieldType != typeof(int)) return;
        k.family = family;
        k.role = role;
        k.groupComponent = c.GetType().Name;
        k.groupDefault = (int)f.GetValue(c);

        switch (family)
        {
            case "tp1":
            case "tp3":
                k.controllersName = "wejścia"; k.targetsName = "wyjścia";
                k.linkLabel = role == LinkRole.Controller ? "Połącz z wyjściem" : "Połącz z wejściem";
                k.linkHint = "LPM – teleport z tej samej pary";
                k.missingText = role == LinkRole.Controller ? "Brak wyjścia w tej grupie." : "Brak wejścia w tej grupie.";
                break;
            case "tp2":
                k.controllersName = "teleporty";
                k.linkLabel = "Połącz z drugim teleportem";
                k.linkHint = "LPM – drugi teleport dwukierunkowy";
                k.missingText = "Teleport nie ma pary.";
                break;
            case "tpm":
                k.controllersName = "wyzwalacze"; k.targetsName = "wejścia i wyjścia";
                k.linkLabel = "Połącz części przejścia";
                k.linkHint = "LPM – wyzwalacz, wejście albo wyjście tajnego przejścia";
                k.missingText = role == LinkRole.Controller ? "Brak wejścia i wyjścia w tej grupie." : "Brak wyzwalacza w tej grupie.";
                break;
            default:
                string targets = family == "yellow" ? "strzałki" : family == "blue" ? "mosty" : "klocki";
                string targetsWith = family == "yellow" ? "ze strzałkami" : family == "blue" ? "z mostami" : "z klockami";
                string noTargets = family == "yellow" ? "Brak strzałek w tej grupie." : family == "blue" ? "Brak mostów w tej grupie." : "Brak klocków w tej grupie.";
                k.controllersName = "przyciski"; k.targetsName = targets;
                k.linkLabel = role == LinkRole.Controller ? "Połącz " + targetsWith : "Połącz z przyciskiem";
                k.linkHint = role == LinkRole.Controller ? "LPM – " + targets + " i przyciski tego samego koloru" : "LPM – przycisk tego samego koloru";
                k.missingText = role == LinkRole.Controller ? noTargets : "Brak przycisku w tej grupie.";
                break;
        }
    }

    private static void Add(MapObjectKind k, MapSetting s)
    {
        if (s == null) return;
        s.id = s.component + "." + s.field + "@" + s.path;
        k.settings.Add(s);
    }

    private static MapSetting Field(StageCodec.Context ctx, Component c, string field, string label, out FieldInfo info)
    {
        info = c != null ? StageCodec.FindField(c.GetType(), field) : null;
        if (info == null) return null;   // pole zniknęło ze skryptu – ustawienia po prostu nie będzie
        return new MapSetting
        {
            label = label, component = c.GetType().Name, field = field,
            path = StagePath.Relative(ctx.selfRoot, c.transform),
            def = MapModel.Normalize(StageCodec.Encode(info.GetValue(c), info.FieldType, ctx))
        };
    }

    private static MapSetting Number(StageCodec.Context ctx, Component c, string field, string label, bool fraction,
                                     float min, float max, float step, string suffix)
    {
        FieldInfo f;
        var s = Field(ctx, c, field, label, out f);
        if (s == null) return null;
        s.type = fraction ? MapSetting.Fraction : MapSetting.Whole;
        s.min = min; s.max = max; s.step = step; s.suffix = suffix;
        return s;
    }

    private static MapSetting Bool(StageCodec.Context ctx, Component c, string field, string label, string yes, string no)
    {
        FieldInfo f;
        var s = Field(ctx, c, field, label, out f);
        if (s == null || f.FieldType != typeof(bool)) return null;
        s.type = MapSetting.Choice;
        s.options = new List<MapOption> { new MapOption { name = yes, value = true }, new MapOption { name = no, value = false } };
        return s;
    }

    /// <summary>Wybór z wartości wyliczenia; namesAndLabels = pary „nazwa w kodzie, napis”. Wartości bez napisu pokazują nazwę z kodu.</summary>
    private static MapSetting Enum(StageCodec.Context ctx, Component c, string field, string label, params string[] namesAndLabels)
    {
        FieldInfo f;
        var s = Field(ctx, c, field, label, out f);
        if (s == null || !f.FieldType.IsEnum) return null;
        s.type = MapSetting.Choice;
        s.options = new List<MapOption>();
        foreach (string name in System.Enum.GetNames(f.FieldType))
        {
            string shown = name;
            for (int i = 0; i + 1 < namesAndLabels.Length; i += 2)
                if (namesAndLabels[i] == name) { shown = namesAndLabels[i + 1]; break; }
            s.options.Add(new MapOption { name = shown, value = name });
        }
        return s;
    }

    /// <summary>
    /// Prędkość kuli i istoty zabijającej (1–10): poziom 5 to 0,6 s na pole – tyle, ile idzie jednostka
    /// (GridMover.tilesPerSecond = 1,67 w prefabach żołnierza i towarzyszy). Prośba Damiana z 20.12.2026.
    /// </summary>
    private static MapSetting SpeedNote(MapSetting s)
    {
        if (s != null) s.note = "5 = prędkość jednostki";
        return s;
    }

    /// <summary>Kierunki pokazywane strzałkami zamiast słów (prośba Damiana z 20.12.2026).</summary>
    private static MapSetting Arrows(MapSetting s)
    {
        if (s == null || s.options == null) return s;
        foreach (var o in s.options) o.icon = ArrowIcon(o.name);
        return s;
    }

    /// <summary>Ikona strzałki dla opisu kierunku („w prawo” → arrowR) albo null.</summary>
    public static string ArrowIcon(string name)
    {
        switch (name)
        {
            case "w prawo": return "arrowR";
            case "w lewo": return "arrowL";
            case "w górę": return "arrowU";
            case "w dół": return "arrowD";
        }
        return null;
    }

    /// <summary>Wybór broni (pole z WeaponConfig); pierwsza pozycja = brak.</summary>
    private static MapSetting PickOne(StageCodec.Context ctx, Component c, string field, string label, string noneName)
    {
        FieldInfo f;
        var s = Field(ctx, c, field, label, out f);
        if (s == null) return null;
        s.type = MapSetting.Choice;
        s.options = new List<MapOption> { new MapOption { name = noneName } };
        foreach (var w in Weapons()) s.options.Add(new MapOption { name = w.name, value = w.value });
        return s;
    }

    /// <summary>Wybór „broń albo przybór” zapisywany w dwóch polach (jedno z nich zostaje puste).</summary>
    private static MapSetting PickTwo(StageCodec.Context ctx, Component c, string weaponField, string itemField, string label, string noneName)
    {
        FieldInfo f, f2;
        var s = Field(ctx, c, weaponField, label, out f);
        var s2 = Field(ctx, c, itemField, label, out f2);
        if (s == null || s2 == null) return null;
        s.type = MapSetting.Choice;
        s.field2 = itemField;
        s.def2 = s2.def;
        s.options = new List<MapOption> { new MapOption { name = noneName } };
        foreach (var w in Weapons()) s.options.Add(new MapOption { name = w.name, value = w.value });
        foreach (var it in Items()) s.options.Add(new MapOption { name = it.name, value2 = it.value });
        return s;
    }

    // ------------------------------------------------------------------
    //  Bronie i przybory
    // ------------------------------------------------------------------

    public static object AssetRef(string key) { return MapModel.Normalize(StageJson.Obj("$asset", key)); }

    /// <summary>Klucz zasobu z wartości „{ $asset: klucz }” albo null.</summary>
    public static string AssetKey(object value)
    {
        var d = StageJson.AsObj(value);
        return d != null ? StageJson.GetString(d, "$asset") : null;
    }

    private static List<MapOption> Weapons()
    {
        if (weapons != null) return weapons;
        weapons = new List<MapOption>();
        foreach (var kv in catalog.All<WeaponConfig>())
            weapons.Add(new MapOption { name = ConfigName(kv.Key, kv.Value.displayName), value = AssetRef(kv.Key) });
        weapons.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.CurrentCultureIgnoreCase));
        return weapons;
    }

    private static List<MapOption> Items()
    {
        if (items != null) return items;
        items = new List<MapOption>();
        foreach (var kv in catalog.All<ItemConfig>())
            items.Add(new MapOption { name = ConfigName(kv.Key, kv.Value.displayName), value = AssetRef(kv.Key) });
        items.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.CurrentCultureIgnoreCase));
        return items;
    }

    /// <summary>Polska nazwa broni / przyboru: taka sama jak elementu palety o tej samej nazwie pliku (np. „Pickaxe” → „Kilof”).</summary>
    private static string ConfigName(string key, string displayName)
    {
        string file = MapElements.FileName(key);
        foreach (var e in MapElements.All)
            if (!e.isTile && MapElements.FileName(e.key) == file) return e.name;
        return string.IsNullOrEmpty(displayName) ? file : displayName;
    }

    /// <summary>Ikona broni albo przyboru o podanym kluczu zasobu (do znaczków na mapie).</summary>
    public static Sprite ConfigIcon(string key)
    {
        if (catalog == null || string.IsNullOrEmpty(key)) return null;
        var asset = catalog.Find(key);
        var w = asset as WeaponConfig;
        if (w != null) return w.icon;
        var it = asset as ItemConfig;
        return it != null ? it.icon : null;
    }

    // ------------------------------------------------------------------
    //  Wartości
    // ------------------------------------------------------------------

    public static object Get(StageObject o, MapSetting s)
    {
        var p = o.FindProp(s.component, s.field, s.path);
        return p != null ? p.value : s.def;
    }

    private static object Get2(StageObject o, MapSetting s)
    {
        var p = o.FindProp(s.component, s.field2, s.path);
        return p != null ? p.value : s.def2;
    }

    public static float NumberOf(StageObject o, MapSetting s) { return StageJson.ToFloat(Get(o, s)); }

    /// <summary>Numer wybranej pozycji listy albo -1 (wartość spoza listy, np. z nowszej wersji gry).</summary>
    public static int OptionIndex(StageObject o, MapSetting s)
    {
        if (s.options == null) return -1;
        string a = MapModel.Canon(Get(o, s));
        string b = s.field2 != null ? MapModel.Canon(Get2(o, s)) : null;
        for (int i = 0; i < s.options.Count; i++)
        {
            var opt = s.options[i];
            if (MapModel.Canon(opt.value) != a) continue;
            if (s.field2 != null && MapModel.Canon(opt.value2) != b) continue;
            return i;
        }
        return -1;
    }

    public static string Text(float v, MapSetting s)
    {
        return (s.type == MapSetting.Fraction ? Fraction(v) : Mathf.RoundToInt(v).ToString(CultureInfo.InvariantCulture)) + s.suffix;
    }

    /// <summary>Liczba z przecinkiem, bez zbędnych zer: 2,5 · 3 · 0,25.</summary>
    public static string Fraction(float v)
    {
        return v.ToString("0.##", CultureInfo.InvariantCulture).Replace('.', ',');
    }

    public static string Show(StageObject o, MapSetting s)
    {
        if (s.type != MapSetting.Choice) return Text(NumberOf(o, s), s);
        int i = OptionIndex(o, s);
        return i >= 0 ? s.options[i].name : "inne";
    }

    /// <summary>Zaokrągla do kroku i mieści w zakresie ustawienia.</summary>
    public static float Clamp(float v, MapSetting s)
    {
        if (s.type == MapSetting.Whole) v = Mathf.Round(v);
        else v = Mathf.Round(v * 100f) / 100f;
        return Mathf.Clamp(v, s.min, s.max);
    }

    public static int GroupOf(StageObject o, MapObjectKind k)
    {
        if (o == null || k == null || k.family == null) return 0;
        var p = o.FindProp(k.groupComponent, "groupId", "");
        return p != null ? StageJson.ToInt(p.value, k.groupDefault) : k.groupDefault;
    }

    // ------------------------------------------------------------------
    //  Kafelki, które da się rozbić (skały) – pod nimi można schować przedmiot
    // ------------------------------------------------------------------

    /// <summary>
    /// Czyta listy rozbijalnych kafelków od nowa przy następnym IsBreakable – po zmianie listy (np. dopisanie kafelka
    /// w Unity) edytor nie musi być uruchamiany ponownie.
    /// </summary>
    public static void RefreshBreakable() { breakable = null; }

    public static bool IsBreakable(string tileKey)
    {
        if (tileKey == null || catalog == null) return false;
        if (breakable == null) BuildBreakable();
        return breakable.Contains(tileKey);
    }

    private static void BuildBreakable()
    {
        breakable = new HashSet<string>();
        foreach (var kv in catalog.All<WeaponConfig>())
        {
            var w = kv.Value;
            if (w == null || w.abilities == null) continue;
            foreach (var ab in w.abilities)
            {
                var pick = ab as PickaxeAbility;
                if (pick != null) AddBreakable(pick.breakableTiles);
                var tnt = ab as TntAbility;
                if (tnt != null) AddBreakable(tnt.breakableTiles);
                var ranged = ab as RangedAbility;
                if (ranged != null) AddBreakable(ranged.explosionBreakableTiles);
            }
        }
    }

    private static void AddBreakable(BreakableTilesConfig config)
    {
        if (config == null || config.entries == null) return;
        foreach (var e in config.entries)
        {
            if (e == null) continue;
            string key = e.tile != null ? catalog.KeyOf(e.tile) : null;
            if (key != null) breakable.Add(key);
            if (e.damagedStages == null) continue;
            foreach (var t in e.damagedStages)
            {
                key = t != null ? catalog.KeyOf(t) : null;
                if (key != null) breakable.Add(key);
            }
        }
    }
}
