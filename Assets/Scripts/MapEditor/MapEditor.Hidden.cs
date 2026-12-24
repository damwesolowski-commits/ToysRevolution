using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// EDYTOR MAP – „Dodaj przedmiot” przy kopcu (prośba Damiana z 20.12.2026): okienko z ikonami przedmiotów, które da się
/// ukryć w kopcu (bronie, przybory, pudełka, gwiazdka, kawałek mapy, koperty, mleko…). Wybrany przedmiot trafia do
/// listy ukrytych przedmiotów etapu, tak jak przedmiot postawiony z palety na kopcu.
/// </summary>
public sealed partial class MapEditor
{
    /// <summary>Przyciski przy kopcu: dodanie / zmiana przedmiotu w środku i wyjęcie go. Zwraca y następnego wiersza.</summary>
    private float PanelMound(float y, StageObject o, MapObjectKind k)
    {
        if (!k.mound) return y;
        return PanelHiddenItem(y, MapModel.CellOf(o.position), "Co ma być w kopcu?", false);   // opis kopca mówi już, co jest w środku
    }

    /// <summary>„Dodaj przedmiot” albo „Zmień przedmiot” + „Wyjmij” dla pola, w którym da się coś ukryć.</summary>
    private float PanelHiddenItem(float y, Vector2Int cell, string title, bool showName = true)
    {
        string hidden = model.HiddenAt(cell);
        if (hidden == null)
        {
            PanelButton(14f, y, PanelCw, "Dodaj przedmiot", 1, () => OpenItemPicker(cell, title), "Wybierz, co ma być w środku – pojawi się po odkopaniu albo rozbiciu");
            return y + 46f;
        }
        if (showName)
        {
            var info = HudUi.Label("Hidden", bottomBody, "W środku: " + MapElements.NameOf(hidden), 15, HudUi.Ink);
            HudUi.Place(info.rectTransform, 14f, y, PanelCw, 26f);
            y += 30f;
        }
        float half = (PanelCw - 8f) / 2f;
        PanelButton(14f, y, half, "Zmień przedmiot", 1, () => OpenItemPicker(cell, title), "Wybierz inny przedmiot");
        PanelButton(14f + half + 8f, y, half, "Wyjmij", 0, () => SetMoundItem(cell, null), "Kopiec bez przedmiotu");
        return y + 46f;
    }

    private void SetMoundItem(Vector2Int cell, string prefabKey)
    {
        EndStroke(false);
        OpenStep(prefabKey != null ? "Przedmiot w kopcu: " + MapElements.NameOf(prefabKey) : "Wyjęcie przedmiotu z kopca");
        model.SetHidden(cell, catalog.SharedKey(prefabKey) ?? prefabKey);
        CloseStep();
        RefreshAll();
    }

    /// <summary>
    /// Okienko z ikonami przedmiotów (jak paleta), w trzech grupach z nagłówkami: Bronie, Ekwipunek, Inne
    /// (pudełko, mleko, resztki, gwiazdka – prośba Damiana z 20.12.2026). Klik = przedmiot w środku, Esc albo klik obok = bez zmian.
    /// </summary>
    private void OpenItemPicker(Vector2Int cell, string titleText = "Co ma być w kopcu?")
    {
        var groups = new List<KeyValuePair<string, List<MapElement>>>
        {
            new KeyValuePair<string, List<MapElement>>("Bronie", new List<MapElement>()),
            new KeyValuePair<string, List<MapElement>>("Ekwipunek", new List<MapElement>()),
            new KeyValuePair<string, List<MapElement>>("Inne", new List<MapElement>()),
        };
        int total = 0;
        foreach (string cat in MapElements.Categories)
            foreach (var e in MapElements.InCategory(cat))
            {
                if (e.isTile || !MapElements.AppliesToWorld(e, model.Data.world) || !MapObjects.Of(e.key).pickup) continue;
                groups[PickerGroup(e)].Value.Add(e);
                total++;
            }
        if (total == 0) { Toast("W palecie nie ma przedmiotów do ukrycia.", true); return; }

        ClosePopup();
        EndStroke(false);
        string current = model.HiddenAt(cell);

        const int cols = 6;
        const float cw = 92f, ch = 104f, gap = 6f, pad = 14f, titleH = 40f, headH = 30f;
        float h = pad + titleH;
        foreach (var g in groups)
        {
            if (g.Value.Count == 0) continue;
            int rows = (g.Value.Count + cols - 1) / cols;
            h += headH + rows * ch + (rows - 1) * gap + 10f;
        }
        h += pad - 10f;
        float w = pad * 2f + cols * cw + (cols - 1) * gap;
        float scale = Mathf.Min(1f, (RefHeight - 40f) / h);   // bardzo dużo przedmiotów – okienko się zmniejsza
        float x = Mathf.Max(20f, barW - 30f - w * scale);   // przy prawym panelu, nad mapą
        float top = Mathf.Max(20f, (RefHeight - h * scale) / 2f);

        var rootRt = HudUi.Node("Popup", popupLayer);
        HudUi.Stretch(rootRt);
        popupRoot = rootRt.gameObject;
        var shadow = HudUi.RoundBox("Shadow", rootRt, new Color(0f, 0f, 0f, 0.25f), 14);
        HudUi.Place(shadow, x, top + 6f, w * scale, h * scale);
        Image fill;
        var box = HudUi.BorderBox("Box", rootRt, HudUi.Cream, HudUi.Ink, 3, 14, out fill);
        HudUi.Place(box, x, top, w, h);
        box.rectTransform.localScale = new Vector3(scale, scale, 1f);
        box.rectTransform.pivot = new Vector2(0f, 1f);

        var title = HudUi.Label("Title", box.transform, titleText, 20, HudUi.Ink);
        HudUi.Place(title.rectTransform, pad + 4f, pad - 4f, w - 2f * pad, titleH);

        var before = buildList;
        buildList = popupHots;
        float y = pad + titleH;
        foreach (var g in groups)
        {
            if (g.Value.Count == 0) continue;
            var head = HudUi.Label("Group", box.transform, g.Key.ToUpper(), 14, HudUi.LabelBrown);
            HudUi.Place(head.rectTransform, pad + 4f, y, w - 2f * pad, headH);
            y += headH;
            for (int i = 0; i < g.Value.Count; i++)
            {
                var e = g.Value[i];
                float cx = pad + (i % cols) * (cw + gap), cy = y + (i / cols) * (ch + gap);
                PickerCell(box.transform, e, cx, cy, cw, ch, e.key == current, cell);
            }
            int rows = (g.Value.Count + cols - 1) / cols;
            y += rows * ch + (rows - 1) * gap + 10f;
        }
        buildList = before;
    }

    /// <summary>Grupa w okienku: 0 – bronie, 1 – ekwipunek, 2 – inne (pudełko, mleko, resztki, gwiazdka).</summary>
    private static int PickerGroup(MapElement e)
    {
        if (e.category == MapElements.CatWeapons) return 0;
        string file = MapElements.FileName(e.key);
        if (file.StartsWith("Box", System.StringComparison.Ordinal) || file == "Milk" || file == "Remains" ||
            file.StartsWith("Star", System.StringComparison.Ordinal)) return 2;
        return 1;
    }

    private void PickerCell(Transform parent, MapElement e, float cx, float cy, float cw, float ch, bool on, Vector2Int cell)
    {
        var cellBox = HudUi.RoundBox("Item", parent, on ? HudUi.Ink : HudUi.Hex(0xc2a077, 0.25f), 10);
        HudUi.Place(cellBox, cx, cy, cw, ch);
        Color tint = Color.white;
        var sprite = view != null ? view.IconOf(e, out tint) : null;
        if (sprite != null)
        {
            var img = HudUi.Img("Icon", cellBox.transform, sprite, tint);
            img.preserveAspect = true;
            HudUi.PlaceCentered(img, (cw - 54f) / 2f, 8f, 54f, 54f);
        }
        var name = HudUi.Label("Name", cellBox.transform, e.name, 12, on ? HudUi.Cream : HudUi.Ink, TextAnchor.UpperCenter, false);
        HudUi.Place(name.rectTransform, 4f, 64f, cw - 8f, ch - 66f);
        var key = e.key;
        var hot = AddHot(cellBox.rectTransform, () => { ClosePopup(); SetMoundItem(cell, key); }, cellBox,
                         on ? HudUi.Ink : HudUi.Hex(0xc2a077, 0.25f), e.name);
        hot.hover = on ? HudUi.LabelBrown : HudUi.Hex(0xc2a077, 0.7f);
    }
}
