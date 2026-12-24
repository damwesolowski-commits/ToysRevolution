using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Co podświetla edytor map na polach mapy (przełącznik „Podgląd” na górnym pasku; można włączyć kilka naraz).</summary>
public enum MapHighlight
{
    Blocked,   // pola, na które nie może wejść jednostka (przeszkody, skarpy, puste pole)
    Deadly,    // pola zabijające (woda, przepaść, lawa, bagno, smar, płyta) – bez mostu
    ArrowPaths, // droga przez strzałki – linie, nie kolor pól (MapEditorView.ArrowPaths.cs)
}

/// <summary>
/// WIDOK MAPY W EDYTORZE – podświetlenie pól wybranego rodzaju (prośba Damiana z 19.12.2026). Nowy rodzaj to nowa
/// wartość w MapHighlight, wiersz w MapHighlights.All i warunek w MapHighlights.Matches.
/// Rysowane jako jedna półprzezroczysta tekstura o rozmiarze mapy (piksel = pole), odświeżana po każdej zmianie kafelków.
/// </summary>
public sealed partial class MapEditorView
{
    private readonly HashSet<MapHighlight> highlights = new HashSet<MapHighlight>();
    private SpriteRenderer hlRenderer;
    private Texture2D hlTexture;
    private bool hlDirty = true;
    private MapModel hlModel;

    public bool IsHighlighted(MapHighlight kind) { return highlights.Contains(kind); }

    public int HighlightCount { get { return highlights.Count; } }

    public void SetHighlighted(MapHighlight kind, bool on)
    {
        if (on ? highlights.Add(kind) : highlights.Remove(kind)) hlDirty = true;
    }

    private void OnHighlightTile(string layer, Vector2Int cell) { hlDirty = true; }
    private void OnHighlightBounds() { hlDirty = true; }

    /// <summary>Co klatkę: odświeża podświetlenie, gdy zmieniła się mapa albo wybrany rodzaj pól.</summary>
    public void UpdateHighlight()
    {
        UpdateArrowPaths();
        if (hlModel != model)
        {
            if (hlModel != null) { hlModel.TileChanged -= OnHighlightTile; hlModel.BoundsChanged -= OnHighlightBounds; }
            hlModel = model;
            if (hlModel != null) { hlModel.TileChanged += OnHighlightTile; hlModel.BoundsChanged += OnHighlightBounds; }
            hlDirty = true;
        }
        if (model == null || overlayRoot == null) return;
        if (highlights.Count == 0)
        {
            if (hlRenderer != null && hlRenderer.gameObject.activeSelf) hlRenderer.gameObject.SetActive(false);
            return;
        }
        if (!hlDirty && hlRenderer != null && hlRenderer.gameObject.activeSelf) return;
        hlDirty = false;

        int w = Mathf.Max(1, model.Size.x), h = Mathf.Max(1, model.Size.y);
        if (hlTexture == null || hlTexture.width != w || hlTexture.height != h)
        {
            if (hlTexture != null) UnityEngine.Object.Destroy(hlTexture);
            hlTexture = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            if (hlRenderer == null) hlRenderer = NewRenderer("Podswietlenie", null, Color.white, 105);   // nad kafelkami, pod siatką i ramkami
            hlRenderer.sprite = Sprite.Create(hlTexture, new Rect(0, 0, w, h), Vector2.zero, 1f, 0, SpriteMeshType.FullRect);
        }

        // pole spełniające kilka warunków dostaje kolor pierwszego z listy MapHighlights.All
        var on = new List<MapHighlights.Option>();
        foreach (var opt in MapHighlights.All) if (highlights.Contains(opt.kind)) on.Add(opt);
        Color32 off = new Color32(0, 0, 0, 0);
        var px = new Color32[w * h];
        var o = model.Origin;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                Color32 c = off;
                var cell = new Vector2Int(o.x + x, o.y + y);
                foreach (var opt in on)
                    if (MapHighlights.Matches(model, cell, opt.kind)) { c = opt.color; break; }
                px[y * w + x] = c;
            }
        hlTexture.SetPixels32(px);
        hlTexture.Apply();
        hlRenderer.transform.position = new Vector3(o.x, o.y, 0f);
        if (!hlRenderer.gameObject.activeSelf) hlRenderer.gameObject.SetActive(true);
    }
}

/// <summary>Rodzaje podświetlenia: nazwy w przełączniku, kolory i reguła, które pola się świecą.</summary>
public static class MapHighlights
{
    public sealed class Option
    {
        public MapHighlight kind;
        public string name;    // w liście przełącznika
        public string shortName;   // na przycisku, gdy podświetlenie jest włączone
        public Color color;
    }

    public static readonly List<Option> All = new List<Option>
    {
        new Option { kind = MapHighlight.Deadly, name = "Pola zabijające", shortName = "Zabijające", color = new Color(0.95f, 0.12f, 0.1f, 0.5f) },
        new Option { kind = MapHighlight.Blocked, name = "Blokady", shortName = "Blokady", color = new Color(0.62f, 0.12f, 0.95f, 0.55f) },
        new Option { kind = MapHighlight.ArrowPaths, name = "Strzałki", shortName = "Strzałki", color = new Color(0.78f, 0.51f, 0.17f, 0.9f) },
    };

    public static Option Of(MapHighlight kind)
    {
        foreach (var o in All) if (o.kind == kind) return o;
        return All[0];
    }

    // warstwy, które dają polu podłoże (tak jak w StageBuilder.BakeGridData) i które je blokują
    private static readonly string[] GroundLayers =
    {
        MapElements.Ground, MapElements.Deadly, MapElements.Slippery, MapElements.Bridges,
        MapElements.Switches, MapElements.Other, MapElements.BuildFields,
    };
    private static readonly string[] BlockLayers = { MapElements.Hard, MapElements.Soft, MapElements.HardHidden, MapElements.SoftHidden };

    /// <summary>
    /// Czy pole jest danego rodzaju. Liczą się tylko kafelki (tak jak w danych siatki gry): przeszkoda twarda albo
    /// miękka (także niewidoczna blokada i skarpa klifu) albo brak podłoża = żołnierz nie wejdzie; kafelek na warstwie
    /// pól zabijających bez mostu nad nim = pole zabijające. Obiektów (skrzynie, klocki, dziury) to na razie nie obejmuje.
    /// </summary>
    public static bool Matches(MapModel m, Vector2Int c, MapHighlight kind)
    {
        switch (kind)
        {
            case MapHighlight.Blocked:
                return Blocked(m, c);
            case MapHighlight.Deadly:
                return !Blocked(m, c) && m.GetTile(MapElements.Deadly, c) != null && m.GetTile(MapElements.Bridges, c) == null;
        }
        return false;
    }

    /// <summary>Dekoracja z „Przejście: zablokowane” na polu (w grze dostaje tam niewidoczną blokadę miękką).</summary>
    private static bool DecorationBlocks(MapModel m, Vector2Int c)
    {
        foreach (var o in m.Data.objects)
        {
            var k = MapObjects.Of(o);
            if (!k.decoration || k.decorationCells == null) continue;
            var at = MapModel.CellOf(o.position);
            bool covers = false;
            foreach (var off in k.decorationCells)
                if (at + off == c) { covers = true; break; }
            if (!covers) continue;
            foreach (var s in k.settings)
                if (s.field == "blocksUnits")
                {
                    object v = MapObjects.Get(o, s);
                    if (!(v is bool) || (bool)v) return true;
                }
        }
        return false;
    }

    private static bool FortBlocks(MapModel m, Vector2Int c)
    {
        for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
            {
                var offset = new Vector2Int(x, y);
                foreach (var o in m.ObjectsAt(c - offset))
                {
                    var fort = MapObjects.Of(o).fort;
                    if (fort != null && GeneralTitFort.ReadBlocksUnits(o, fort.blocksUnits)
                        && GeneralTitFort.Blocks(offset, GeneralTitFort.ReadFacing(o, fort.direction)))
                        return true;
                }
            }
        return false;
    }

    private static bool Blocked(MapModel m, Vector2Int c)
    {
        foreach (string l in BlockLayers)
            if (m.GetTile(l, c) != null) return true;
        if (FortBlocks(m, c) || DecorationBlocks(m, c)) return true;
        foreach (string l in GroundLayers)
            if (m.GetTile(l, c) != null) return false;
        return true;   // puste pole – nie ma na czym stanąć
    }
}
