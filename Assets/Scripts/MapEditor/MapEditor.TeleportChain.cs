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
            // przyciski (poza czasowym): kolejne przyciski tej samej grupy, aż do ponownego wyboru z palety (21.12.2026)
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

    /// <summary>Przed postawieniem obiektu: false = w tym pociągnięciu część teleportu (albo przycisk czasowy / niespodzianka) już stoi.</summary>
    private bool TeleChainMayPlace(MapElement e)
    {
        if (afterPlace != null) return false;
        return !TeleChainHolds(e) || !telePlacedInStroke;
    }

    // ------------------------------------------------------------------
    //  Po postawieniu przycisku czasowego albo niespodzianki (prośba Damiana z 21.12.2026)
    // ------------------------------------------------------------------

    private StageObject afterPlace;   // postawiony przycisk; po pociągnięciu: niespodzianka → ustawienia, czasowy → klocki

    private void NoteAfterPlace(StageObject o)
    {
        if (o == null) return;
        var k = MapObjects.Of(o);
        if (k.secretComponent != null || (k.family == "time" && k.role == LinkRole.Controller)) afterPlace = o;
    }

    private void UpdateAfterPlace()
    {
        if (afterPlace == null || stroke != Stroke.None) return;
        var o = afterPlace;
        afterPlace = null;
        if (!model.Data.objects.Contains(o)) return;
        var k = MapObjects.Of(o);
        if (k.secretComponent != null)
        {
            Hold(null);
            Select(o);
            Toast("Przycisk niespodzianka postawiony – ustaw zmiany kafelków w panelu.");
        }
        else
        {
            var target = LinkedTargetFor(k);
            if (target == null) { Hold(null); Select(o); return; }
            StartAddLinked(o, target);
        }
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
        if (teleChain.loop)
            return "Każde kliknięcie stawia " + (teleChain.family == "tp2" ? "teleport dwukierunkowy" : "przycisk") +
                   " tej samej grupy" + g + ". Wybierz go z palety jeszcze raz, żeby zacząć następną grupę.";
        var parts = new List<string>();
        foreach (var s in teleChain.steps) parts.Add(PartName(s));
        return "Kliknij, gdzie ma stanąć " + PartName(held) + g + ". Kolejno: " + string.Join(" → ", parts.ToArray()) +
               "; po ostatniej części element zostanie odłożony.";
    }
}
