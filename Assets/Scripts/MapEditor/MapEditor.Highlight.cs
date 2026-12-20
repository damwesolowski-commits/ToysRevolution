using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// EDYTOR MAP – przełącznik „Podgląd” na górnym pasku: które pola mapy podświetlić (MapEditorView). Można zaznaczyć
/// kilka rodzajów naraz; lista zostaje otwarta, dopóki nie kliknie się obok.
/// </summary>
public sealed partial class MapEditor
{
    private Hot highlightHot;
    private float highlightX;
    private readonly List<MapHighlight> highlightMemory = new List<MapHighlight>();   // co włączyć klawiszem V

    private void ToggleHighlightMenu()
    {
        if (view == null) return;
        var items = new List<PopupItem>();
        foreach (var o in MapHighlights.All)
        {
            var kind = o.kind;
            items.Add(new PopupItem
            {
                text = o.name, check = view.IsHighlighted(kind) ? 2 : 1, keepOpen = true,
                action = () => { view.SetHighlighted(kind, !view.IsHighlighted(kind)); RefreshHighlightButton(); ToggleHighlightMenu(); },
            });
        }
        items.Add(new PopupItem
        {
            text = "Wyłącz wszystkie", hint = "V",
            action = () => { foreach (var o in MapHighlights.All) view.SetHighlighted(o.kind, false); RefreshHighlightButton(); },
        });
        OpenPopup(highlightX, BarH - 8f, 400f, 42f, items, -1);
    }

    /// <summary>Klawisz V: wyłącza podświetlenie, a ponowne naciśnięcie przywraca ostatni wybór (na początku – wszystkie).</summary>
    private void NextHighlight()
    {
        if (view == null) return;
        if (view.HighlightCount > 0)
        {
            highlightMemory.Clear();
            foreach (var o in MapHighlights.All)
                if (view.IsHighlighted(o.kind)) { highlightMemory.Add(o.kind); view.SetHighlighted(o.kind, false); }
            Toast("Podświetlenie wyłączone.");
        }
        else
        {
            if (highlightMemory.Count == 0) foreach (var o in MapHighlights.All) highlightMemory.Add(o.kind);
            foreach (var k in highlightMemory) view.SetHighlighted(k, true);
            Toast("Podświetlenie włączone.");
        }
        RefreshHighlightButton();
    }

    private void RefreshHighlightButton()
    {
        var h = highlightHot;
        if (h == null || view == null) return;
        int n = view.HighlightCount;
        MapHighlights.Option one = null;
        if (n == 1) foreach (var o in MapHighlights.All) if (view.IsHighlighted(o.kind)) one = o;

        Color fill = n == 0 ? HudUi.Cream : one != null ? new Color(one.color.r, one.color.g, one.color.b, 1f) : HudUi.Ink;
        Color ink = n == 0 ? HudUi.Ink : Color.white;
        h.normal = fill;
        // podświetlenie pod kursorem: jaśniej na kremowym, ciemniej na kolorowym (biały napis zostaje czytelny)
        h.hover = n == 0 ? Lighter(fill) : Color.Lerp(fill, Color.black, 0.25f);
        if (h.bg != null) h.bg.color = hovered == h ? h.hover : h.normal;
        if (h.label != null)
        {
            h.label.text = n == 0 ? "Podgląd" : one != null ? one.shortName : "Podgląd (" + n + ")";
            h.label.color = ink;
        }
        if (h.icon != null) h.icon.color = ink;
        if (n == 0) h.tip = "Podświetl pola na mapie (V)";
        else
        {
            var names = new List<string>();
            foreach (var o in MapHighlights.All) if (view.IsHighlighted(o.kind)) names.Add(o.name.ToLower());
            h.tip = "Podświetlone: " + string.Join(", ", names) + " (V – wyłącz)";
        }
    }
}
