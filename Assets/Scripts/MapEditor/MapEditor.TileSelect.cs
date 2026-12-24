using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// EDYTOR MAP – zaznaczanie kafelków z ustawieniami (prośba Damiana z 20.12.2026). Skały, beton, mury i stałe strzałki
/// to w grze kafelki, a nie obiekty, więc nie mają własnych pól; edytor pokazuje je jednak jak obiekt: klik bez elementu
/// z palety zaznacza kafelek, a panel pozwala zmienić wariant (to podmiana kafelka na inny z tej samej rodziny),
/// ukryć w nim przedmiot (skała, beton) i go usunąć. Dla gry nic się nie zmienia – w pliku etapu leżą zwykłe kafelki.
/// Nowa rodzina wariantów = nowy wpis w TileFamilies.
/// </summary>
public sealed partial class MapEditor
{
    private sealed class TileVariant
    {
        public string file;   // nazwa pliku kafelka (bez folderu), np. „Arrow_Left”
        public string label;  // napis w panelu
        public string icon;   // ikona zamiast napisu (strzałki) albo null
    }

    private sealed class TileFamily
    {
        public string name;   // nazwa wiersza w panelu
        public string title;  // nazwa kafelka w nagłówku panelu (gdy nazwa z palety nie pasuje), np. „Mała skała”
        public TileVariant[] variants;
    }

    private static readonly TileFamily[] TileFamilies =
    {
        new TileFamily { name = "Kierunek", variants = new[]
        {
            new TileVariant { file = "Arrow_Up", label = "w górę", icon = "arrowU" },
            new TileVariant { file = "Arrow_Right", label = "w prawo", icon = "arrowR" },
            new TileVariant { file = "Arrow_Down", label = "w dół", icon = "arrowD" },
            new TileVariant { file = "Arrow_Left", label = "w lewo", icon = "arrowL" },
            new TileVariant { file = "Arrow_Cross", label = "skrzyżowanie" },
        } },
        StoneFamily(ForestStoneTile.ForestVariantFilePrefix, "Mała skała"),
        StoneFamily(ForestStoneTile.WinterVariantFilePrefix, "Mała skała zimowa"),
        new TileFamily { name = "Stan", variants = new[]
        {
            new TileVariant { file = "Concrate", label = "cały" },
            new TileVariant { file = "Concrate_Cracked", label = "pęknięty" },
            new TileVariant { file = "Concrate_Crushed", label = "skruszony" },
        } },
        new TileFamily { name = "Rodzaj", variants = new[]
        {
            new TileVariant { file = "Wall_Tile_Square", label = "kwadratowy" },
            new TileVariant { file = "Wall_Tile_Circle", label = "okrągły" },
        } },
        new TileFamily { name = "Stan", variants = new[]
        {
            new TileVariant { file = "Wall_Built", label = "cały" },
            new TileVariant { file = "Wall_Built_Cracked", label = "pęknięty" },
            new TileVariant { file = "Wall_Built_Crushed", label = "skruszony" },
        } },
        new TileFamily { name = "Rodzaj", variants = new[]
        {
            new TileVariant { file = "Winter_Wall_Tile_Block", label = "kwadratowy" },
            new TileVariant { file = "Winter_Wall_Tile_Diamond", label = "rombowy" },
        } },
    };

    private static TileFamily StoneFamily(string prefix, string title)
    {
        var variants = new TileVariant[ForestStoneTile.PlacementVariantCount];
        for (int i = 0; i < variants.Length; i++)
            variants[i] = new TileVariant { file = prefix + (i + 1).ToString("D2"), label = "wygląd " + (i + 1) };
        return new TileFamily { name = "Wygląd", title = title, variants = variants };
    }

    private bool tileSelected;
    private Vector2Int tileCell;
    private string tileLayer;

    private static TileFamily FamilyOf(string key, out int index)
    {
        index = -1;
        if (key == null) return null;
        string file = MapElements.FileName(key);
        foreach (var f in TileFamilies)
            for (int i = 0; i < f.variants.Length; i++)
                if (f.variants[i].file == file) { index = i; return f; }
        return null;
    }

    /// <summary>Kafelek z ustawieniami na polu (z wierzchu): wariant z rodziny albo coś, w czym da się ukryć przedmiot.</summary>
    private bool FindSettingsTile(Vector2Int cell, out string layer)
    {
        layer = null;
        foreach (string l in MapElements.EraseOrder)
        {
            if (MapTerrains.IsEditorLayer(l)) continue;
            string key = model.GetTile(l, cell);
            if (key == null) continue;
            int i;
            if (FamilyOf(key, out i) != null || MapObjects.IsBreakable(key)) { layer = l; return true; }
        }
        return false;
    }

    /// <summary>Klik bez elementu z palety na polu bez obiektów: zaznacza kafelek z ustawieniami. True = zaznaczono.</summary>
    private bool TrySelectTile(Vector2Int cell)
    {
        string layer;
        if (!FindSettingsTile(cell, out layer)) { ClearTileSelection(); return false; }
        CommitTyping();
        selected = null;
        mode = Mode.None;
        tileSelected = true;
        tileCell = cell;
        tileLayer = layer;
        RefreshAll();
        return true;
    }

    private void ClearTileSelection()
    {
        if (!tileSelected) return;
        tileSelected = false;
        tileLayer = null;
        RefreshAll();
    }

    /// <summary>Co klatkę: kafelek zniknął (cofnięcie, gumka) – zaznaczenie znika razem z nim.</summary>
    private void CheckTileSelection()
    {
        if (!tileSelected) return;
        if (selected != null || held != null || model.GetTile(tileLayer, tileCell) == null) { tileSelected = false; tileLayer = null; RefreshAll(); }
    }

    private float BuildTileSelected()
    {
        MapObjects.RefreshBreakable();   // lista kilofa / TNT mogła się zmienić w trakcie pracy
        string key = model.GetTile(tileLayer, tileCell);
        var e = MapElements.Find(key);
        Color color = Color.white;
        Sprite sprite = e != null ? view.IconOf(e, out color) : null;
        var c = tileCell;
        int index;
        var family = FamilyOf(key, out index);
        PanelCaption("ZAZNACZONY KAFELEK");
        PanelHeader(family != null && family.title != null ? family.title : MapElements.NameOf(key), "pole " + (c.x - model.Origin.x + 1) + ", " + (model.Origin.y + model.Size.y - c.y), sprite, color);

        float y = 88f;
        if (family != null) y = PanelTileVariant(y, family, index);

        var lines = new List<string>();
        if (MapObjects.IsBreakable(key)) lines.Add("Rozbija go kilof albo wybuch.");
        else if (tileLayer == MapElements.Hard || tileLayer == MapElements.Soft) lines.Add("Nie da się go rozbić.");
        if (family != null && family.name == "Kierunek") lines.Add("Jednostka, która wejdzie na pole, jedzie w kierunku strzałki.");
        if (lines.Count > 0) y = PanelInfo(y, string.Join("\n", lines.ToArray())) + 8f;

        if (CanHide(c)) y = PanelHiddenItem(y, c, "Co ma być w środku?");

        PanelButton(14f, y, PanelCw, "Usuń kafelek (Delete)", 3, DeleteSelectedTile);
        return y + 46f;
    }

    /// <summary>
    /// Wiersz z wariantem: przycisk z obecnym (napis albo strzałka); klik przełącza na następny wariant
    /// (jak „Typ” przy strzałce zmiennej – prośba Damiana z 20.12.2026), po ostatnim wraca pierwszy.
    /// </summary>
    private float PanelTileVariant(float y, TileFamily f, int index)
    {
        var t = HudUi.Label("Label", bottomBody, f.name, 16, HudUi.Ink);
        HudUi.Place(t.rectTransform, 14f, y, 108f, 44f);
        const float x = 124f;
        float w = ContentW - 14f - x;
        var cur = index >= 0 ? f.variants[index] : null;
        var next = NextVariant(f, index, 1);
        var prev = NextVariant(f, index, -1);
        var hot = Button("Variant", bottomBody, x, y, w, 44f, null, 16, HudUi.Cream, HudUi.Ink, () => SetTileVariant(next), null, 12,
                         next != null ? "LPM: " + VariantLabel(f, next) + " · PPM: " + VariantLabel(f, prev) : null);
        hot.rightClick = () => SetTileVariant(prev);   // PPM – wariant wcześniej (prośba Damiana z 20.12.2026)
        if (cur != null && cur.icon != null)
        {
            var arrow = HudUi.Img("Arrow", hot.rt, HudUi.Icon(cur.icon, 2.8f), HudUi.Ink);
            HudUi.Place(arrow, 12f, 8f, 28f, 28f);
        }
        else
        {
            var lt = HudUi.Label("Text", hot.rt, "", 16, HudUi.Ink);
            HudUi.Stretch(lt.rectTransform, 12f, 0f, 36f, 0f);
            FitText(lt, cur != null ? cur.label : "inny", w - 50f);
        }
        var chev = HudUi.Img("Next", hot.rt, HudUi.Icon("redo", 2.6f), HudUi.Ink);
        HudUi.Place(chev, w - 14f - 18f, 13f, 18f, 18f);
        return y + 50f;
    }

    /// <summary>Następny (dir = 1) albo poprzedni (dir = −1) wariant z rodziny, który jest w katalogu zasobów; w kółko.</summary>
    private static MapElement NextVariant(TileFamily f, int index, int dir)
    {
        int n = f.variants.Length;
        int from = index < 0 ? (dir > 0 ? -1 : 0) : index;
        for (int step = 1; step <= n; step++)
        {
            var e = FindTileByFile(f.variants[((from + dir * step) % n + n) % n].file);
            if (e != null) return e;
        }
        return null;
    }

    private static string VariantLabel(TileFamily f, MapElement e)
    {
        string file = MapElements.FileName(e.key);
        foreach (var v in f.variants) if (v.file == file) return v.label;
        return e.name;
    }

    private void OpenTileVariants(TileFamily f, float x, float y, float w)
    {
        string key = model.GetTile(tileLayer, tileCell);
        int index;
        FamilyOf(key, out index);
        var items = new List<PopupItem>();
        int selectedRow = -1;
        foreach (var v in f.variants)
        {
            var e = FindTileByFile(v.file);
            if (e == null) continue;   // tego wariantu nie ma w katalogu zasobów
            if (index >= 0 && f.variants[index] == v) selectedRow = items.Count;
            var target = e;
            items.Add(new PopupItem { text = v.icon != null ? "" : v.label, icon = v.icon, action = () => SetTileVariant(target) });
        }
        if (items.Count == 0) return;
        OpenPopup(canvasW - ContentW + x, RefHeight - bottomH + y, w, 38f, items, selectedRow);
    }

    private static MapElement FindTileByFile(string file)
    {
        foreach (var e in MapElements.All)
            if (e.isTile && MapElements.FileName(e.key) == file) return e;
        return null;
    }

    private void SetTileVariant(MapElement e)
    {
        if (!tileSelected || e == null) return;
        EndStroke(false);
        OpenStep("Wariant: " + e.name);
        string old = model.GetTile(tileLayer, tileCell);
        if (old != e.key)
        {
            model.SetTile(tileLayer, tileCell, null);
            if (e.layer != tileLayer) tileLayer = e.layer;   // wariant z innej warstwy (np. mur zbudowany)
            model.SetTile(tileLayer, tileCell, e.key);
            FixHidden(tileCell);
        }
        CloseStep();
        RefreshAll();
    }

    private void DeleteSelectedTile()
    {
        if (!tileSelected) return;
        EndStroke(false);
        CancelTyping();
        var c = tileCell;
        string layer = tileLayer;
        tileSelected = false;
        tileLayer = null;
        OpenStep("Usunięcie: " + MapElements.NameOf(model.GetTile(layer, c)));
        model.SetTile(layer, c, null);
        // pole nigdy nie zostaje puste – jak przy gumce
        string floor = MapElements.FloorKey(model.Data.world);
        if (floor != null && model.GetTile(MapElements.Ground, c) == null && model.GetTile(MapElements.Deadly, c) == null &&
            model.GetTile(MapElements.Slippery, c) == null) model.SetTile(MapElements.Ground, c, floor);
        FixHidden(c);
        CloseStep();
        RefreshAll();
    }
}
