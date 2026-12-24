using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// EDYTOR MAP – stawianie teleportów parami (prośba Damiana z 20.12.2026). W palecie są tylko: Dwukierunkowy,
/// Jednokierunkowy (wejście), Jednorazowy (wejście) i Tajne przejście (wejście); wyjścia i wyzwalacz edytor podaje sam:
///  - dwukierunkowy: każde kliknięcie stawia teleport tej samej grupy, dopóki teleport nie zostanie wybrany z palety
///    jeszcze raz (wtedy następna grupa);
///  - jednokierunkowy i jednorazowy: wejście → wyjście tej samej grupy, potem element jest odkładany;
///  - tajne przejście: wejście → wyjście → wyzwalacz tej samej grupy, potem element jest odkładany.
/// Jedno kliknięcie (albo przeciągnięcie, prostokąt) stawia jedną część.
/// </summary>
public sealed partial class MapEditor
{
    private sealed class TeleChain
    {
        public string family;
        public List<MapElement> steps = new List<MapElement>();
        public int index;
        public int group;      // 0 = jeszcze nie ustalona (ustala ją pierwszy postawiony teleport)
        public bool loop;      // dwukierunkowy: ta sama część w kółko
    }

    private TeleChain teleChain;
    private bool teleChainAdvancing;   // Hold wywołany przez sam łańcuch (następna część) – nie zaczyna nowego
    private bool telePlacedInStroke;   // w tym pociągnięciu stanęła już część teleportu
    private bool teleChainPending;     // po pociągnięciu: weź następną część albo odłóż element

    /// <summary>Wybór elementu z palety: teleport zaczyna nowy łańcuch (nowa grupa), cokolwiek innego go kończy.</summary>
    private void StartTeleChain(MapElement e)
    {
        if (teleChainAdvancing) return;
        teleChain = null;
        teleChainPending = false;
        if (e == null || e.isTile) return;
        var k = MapObjects.Of(e.key);
        if (k.family == null) return;
        if (!k.family.StartsWith("tp", System.StringComparison.Ordinal))
        {
            // przyciski (poza czasowym) stawiane serią, z Shiftem: ta sama grupa, aż do ponownego wyboru z palety (21.12.2026)
            if (k.role != LinkRole.Controller || k.family == "time") return;
            teleChain = new TeleChain { family = k.family, loop = true };
            teleChain.steps.Add(e);
            return;
        }
        var c = new TeleChain { family = k.family };
        switch (k.family)
        {
            case "tp2":
                c.steps.Add(e);
                c.loop = true;
                break;
            case "tp1":
            case "tp3":
                if (k.role != LinkRole.Controller) return;
                c.steps.Add(e);
                AddStep(c, k.family, k.groupComponent + "_Exit");
                break;
            case "tpm":
                if (k.groupComponent != "Teleport_MysteryEntrance") return;
                c.steps.Add(e);
                AddStep(c, k.family, "Teleport_MysteryExit");
                AddStep(c, k.family, "Teleport_MysteryTrigger");
                break;
            default:
                return;
        }
        teleChain = c;
    }

    private static void AddStep(TeleChain c, string family, string component)
    {
        var parts = new List<KeyValuePair<string, MapElement>>();
        AddPart(parts, "", family, component);
        if (parts.Count > 0) c.steps.Add(parts[0].Value);
    }

    private bool TeleChainHolds(MapElement e)
    {
        return teleChain != null && e != null && teleChain.index < teleChain.steps.Count && teleChain.steps[teleChain.index] == e;
    }

    /// <summary>Przed postawieniem obiektu: false = w tym pociągnięciu część teleportu (albo element, którego ustawienia zaraz się otworzą) już stoi.</summary>
    private bool TeleChainMayPlace(MapElement e)
    {
        if (afterPlace != null || afterHide != null) return false;
        return !TeleChainHolds(e) || !telePlacedInStroke;
    }

    // ------------------------------------------------------------------
    //  Po postawieniu: element odłożony, a na panelu ustawienia tego, co stanęło (prośba Damiana z 23.12.2026).
    //  Shift + LPM i prostokąt większy niż jedno pole zostawiają element w ręku (seria).
    // ------------------------------------------------------------------

    private StageObject afterPlace;    // postawiony obiekt – po pociągnięciu zostanie zaznaczony
    private Vector2Int? afterHide;     // pole, w którym schowany został przedmiot – po pociągnięciu zaznacza się kopiec albo skała

    /// <summary>
    /// Elementy, które po postawieniu od razu się edytuje: przyciski, jednostki (z fortem), bronie, przedmioty bez gwiazdki,
    /// kula, duch, karaluch, pająk i pola rozbrojenia.
    /// </summary>
    private static bool EditsAfterPlace(MapElement e)
    {
        if (e == null || e.isTile) return false;
        if (e.category == MapElements.CatButtons || e.category == MapElements.CatUnits || e.category == MapElements.CatWeapons) return true;
        if (e.category == MapElements.CatItems) return !MapObjects.Of(e.key).star;
        if (e.category != MapElements.CatHazards) return false;
        string file = MapElements.FileName(e.key);
        return e.group == "ball" || e.group == "unit" || file == DisarmSingle || file == DisarmReusable;
    }

    private bool PlacesSeries
    {
        get
        {
            return Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) || (tool == Tool.Rect && strokeStart != strokeLast);
        }
    }

    private void NoteAfterPlace(StageObject o, MapElement e)
    {
        if (o != null && EditsAfterPlace(e) && !PlacesSeries) afterPlace = o;
    }

    private void NoteAfterHide(MapElement e, Vector2Int cell)
    {
        if (EditsAfterPlace(e) && !PlacesSeries) afterHide = cell;
    }

    private void UpdateAfterPlace()
    {
        if (stroke != Stroke.None || (afterPlace == null && afterHide == null)) return;
        var o = afterPlace;
        var hidden = afterHide;
        afterPlace = null;
        afterHide = null;
        Hold(null);
        if (o != null)
        {
            if (!model.Data.objects.Contains(o)) return;
            Select(o);
            if (MapObjects.Of(o).secretComponent != null) Toast("Przycisk niespodzianka postawiony – ustaw zmiany kafelków w panelu.");
            return;
        }
        foreach (var other in model.ObjectsAt(hidden.Value))
            if (MapObjects.Of(other).mound) { Select(other); return; }
        TrySelectTile(hidden.Value);
    }

    /// <summary>Po postawieniu obiektu: numer grupy łańcucha i przejście do następnej części (po pociągnięciu).</summary>
    private void TeleChainPlaced(StageObject o, MapElement e)
    {
        if (!TeleChainHolds(e) || o == null) return;
        var k = MapObjects.Of(o);
        if (teleChain.group == 0)
        {
            // pierwsza część: wejście teleportu dostało już wolny numer, ale wejście tajnego przejścia (rola „klocek”)
            // dostaje 0 – wtedy wolny numer nadaje łańcuch
            int g = MapObjects.GroupOf(o, k);
            if (g == 0) g = FreshGroup(teleChain.family, o);
            teleChain.group = g;
        }
        model.SetProp(o, "", k.groupComponent, "groupId", (double)teleChain.group);
        telePlacedInStroke = true;
        if (!teleChain.loop) teleChainPending = true;
    }

    /// <summary>Co klatkę, poza pociągnięciem: następna część teleportu albo odłożenie elementu.</summary>
    private void UpdateTeleChain()
    {
        if (stroke != Stroke.None) return;
        UpdateAfterPlace();
        telePlacedInStroke = false;
        if (!teleChainPending || teleChain == null) return;
        teleChainPending = false;
        teleChain.index++;
        teleChainAdvancing = true;
        try
        {
            if (teleChain.index < teleChain.steps.Count)
            {
                var next = teleChain.steps[teleChain.index];
                Hold(next);
                Toast("Teraz kliknij, gdzie ma stanąć: " + PartName(next) + " (grupa " + teleChain.group + ").");
            }
            else
            {
                teleChain = null;
                Hold(null);
                Toast("Teleport gotowy – części są połączone.");
            }
        }
        finally { teleChainAdvancing = false; }
    }

    private static string PartName(MapElement e)
    {
        var k = MapObjects.Of(e.key);
        if (k.groupComponent == "Teleport_MysteryTrigger") return "wyzwalacz";
        if (k.groupComponent != null && k.groupComponent.EndsWith("Exit", System.StringComparison.Ordinal)) return "wyjście";
        return "wejście";
    }

    /// <summary>Opis w panelu przy trzymanym teleporcie z łańcucha.</summary>
    private string TeleChainInfo()
    {
        if (teleChain == null || held == null || !TeleChainHolds(held)) return null;
        string g = teleChain.group > 0 ? " (grupa " + teleChain.group + ")" : "";
        if (teleChain.loop && teleChain.family == "tp2")
            return "Każde kliknięcie stawia teleport dwukierunkowy tej samej grupy" + g + ". Wybierz go z palety jeszcze raz, żeby zacząć następną grupę.";
        if (teleChain.loop)
            return "Po postawieniu przycisku otworzą się jego ustawienia. Shift + LPM stawia kolejne przyciski tej samej grupy" + g + ".";
        var parts = new List<string>();
        foreach (var s in teleChain.steps) parts.Add(PartName(s));
        return "Kliknij, gdzie ma stanąć " + PartName(held) + g + ". Kolejno: " + string.Join(" → ", parts.ToArray()) +
               "; po ostatniej części element zostanie odłożony.";
    }
}
