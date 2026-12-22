using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// EDYTOR MAP – mosty automatyczne (prośba Damiana z 21.12.2026). Dział „Mosty” w palecie: most zwykły, niebieski,
/// spadający i cykliczny. Pole mostu, które styka się z brzegiem (z lądem obok, w czterech kierunkach), dostaje
/// nieruchomą kładkę (`…_Bridge_WoodenApproach_Side…` – strona = kierunek lądu); pozostałe pola – wybrany rodzaj mostu.
/// Most stawia się na polu zabijającym (woda, przepaść, lawa…). Pojedyncze kafelki i prefaby mostów są w „Inne”.
/// </summary>
public sealed partial class MapEditor
{
    private bool bridgeWarned;   // komunikat „most tylko na wodzie…” – raz na pociągnięcie

    private static readonly Vector2Int[] BridgeSides = { Vector2Int.down, Vector2Int.up, Vector2Int.left, Vector2Int.right };
    private static readonly string[] BridgeSideNames = { "SideDown", "SideUp", "SideLeft", "SideRight" };

    private void PlaceBridge(MapElement auto, Vector2Int c)
    {
        if (!model.InBounds(c)) return;
        if (string.IsNullOrEmpty(model.GetTile(MapElements.Deadly, c)))
        {
            if (!bridgeWarned)
            {
                bridgeWarned = true;
                Toast("Most stawia się na wodzie, przepaści albo lawie.", true);
            }
            return;
        }

        MapElement piece = auto.bridgeMiddle;
        int side = ShoreSide(c);
        if (side >= 0)
        {
            var approach = ApproachTile(BridgeSideNames[side]);
            if (approach != null) piece = approach;
        }

        // na polu zostaje tylko jeden most: zdejmujemy kafelek mostu i obiekty mostów (inne niż ten, który stawiamy)
        if (!piece.isTile || model.GetTile(MapElements.Bridges, c) != piece.key)
        {
            if (!piece.isTile || !string.IsNullOrEmpty(model.GetTile(MapElements.Bridges, c)))
                model.SetTile(MapElements.Bridges, c, null);
            var objs = model.ObjectsAt(c);
            for (int i = objs.Count - 1; i >= 0; i--)
            {
                var other = MapElements.Find(objs[i].prefab);
                if (other == null || other.layer != MapElements.Bridges || objs[i].prefab == piece.key) continue;
                if (objs[i] == selected) selected = null;
                model.RemoveObject(objs[i]);
            }
        }
        Place(piece, c);

        // kładki obok mogły być postawione, zanim było wiadomo, w którą stronę biegnie most (pole przy brzegu z dwóch
        // stron) – teraz sąsiedni most wyznacza oś, więc dobieramy je jeszcze raz (zgłoszenie Damiana z 21.12.2026)
        for (int i = 0; i < 4; i++) RefitApproach(c + BridgeSides[i]);
    }

    private const string ApproachMark = "Bridge_WoodenApproach_";

    /// <summary>Kładka na polu n: obraca ją w stronę lądu w osi sąsiedniego mostu (gdy trzeba).</summary>
    private void RefitApproach(Vector2Int n)
    {
        if (!model.InBounds(n)) return;
        string key = model.GetTile(MapElements.Bridges, n);
        if (string.IsNullOrEmpty(key) || key.IndexOf(ApproachMark, StringComparison.Ordinal) < 0) return;
        int side = ShoreSide(n);
        if (side < 0) return;
        var tile = ApproachTile(BridgeSideNames[side]);
        if (tile != null && tile.key != key) model.SetTile(MapElements.Bridges, n, tile.key);
    }

    /// <summary>
    /// Strona, po której pole styka się z lądem (−1 = nie styka się). Przy kilku – ta naprzeciw sąsiedniego mostu
    /// (kładka leży w osi mostu), inaczej kolejno: dół, góra, lewo, prawo.
    /// </summary>
    private int ShoreSide(Vector2Int c)
    {
        int first = -1;
        for (int i = 0; i < 4; i++)
        {
            if (!IsLand(c + BridgeSides[i])) continue;
            if (first < 0) first = i;
            if (HasBridge(c - BridgeSides[i])) return i;   // most po drugiej stronie – kładka w jego osi
        }
        return first;
    }

    /// <summary>Ląd: pole na mapie z podłożem i bez pola zabijającego (woda, przepaść, lawa…).</summary>
    private bool IsLand(Vector2Int n)
    {
        if (!model.InBounds(n)) return false;
        if (!string.IsNullOrEmpty(model.GetTile(MapElements.Deadly, n))) return false;
        return !string.IsNullOrEmpty(model.GetTile(MapElements.Ground, n)) ||
               !string.IsNullOrEmpty(model.GetTile(MapElements.Slippery, n));
    }

    private bool HasBridge(Vector2Int n)
    {
        if (!model.InBounds(n)) return false;
        if (!string.IsNullOrEmpty(model.GetTile(MapElements.Bridges, n))) return true;
        foreach (var o in model.ObjectsAt(n))
        {
            var e = MapElements.Find(o.prefab);
            if (e != null && e.layer == MapElements.Bridges) return true;
        }
        return false;
    }

    /// <summary>Kafelek kładki z danej strony: najpierw z krainy etapu (np. „Forest_…”), potem jakikolwiek.</summary>
    private MapElement ApproachTile(string side)
    {
        string suffix = "Bridge_WoodenApproach_" + side;
        string world = MapElements.FloorKey(model.Data.world);
        string prefix = null;
        if (!string.IsNullOrEmpty(world))
        {
            string last = world.Substring(world.LastIndexOf('/') + 1);
            int u = last.IndexOf('_');
            if (u > 0) prefix = last.Substring(0, u + 1);
        }
        MapElement any = null;
        foreach (var e in MapElements.All)
        {
            if (!e.isTile || e.bridgeMiddle != null || !e.key.EndsWith(suffix, StringComparison.Ordinal)) continue;
            string last = e.key.Substring(e.key.LastIndexOf('/') + 1);
            if (prefix != null && last.StartsWith(prefix, StringComparison.Ordinal)) return e;
            if (any == null) any = e;
        }
        return any;
    }
}
