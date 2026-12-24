using UnityEngine;

/// <summary>
/// EDYTOR MAP – „Strzałki (rysowanie)” (prośba Damiana z 22.12.2026). Przeciągnięcie LPM rysuje linię strzałek:
/// każde pole dostaje strzałkę w stronę, w którą kursor poszedł dalej, a pole na zakręcie – nowy kierunek; ostatnie
/// pole ma kierunek ostatniego ruchu. Ruch po skosie dostaje pole pośrednie (zwykły zakręt). Pojedyncze kliknięcie
/// stawia strzałkę w ostatnio użytym kierunku (na początku „w prawo”). Bez skrzyżowania i strzałek zmiennych.
/// </summary>
public sealed partial class MapEditor
{
    private static readonly string[] ArrowFiles = { "Arrow_Up", "Arrow_Right", "Arrow_Down", "Arrow_Left" };
    private static readonly Vector2Int[] ArrowDirs = { Vector2Int.up, Vector2Int.right, Vector2Int.down, Vector2Int.left };
    private int arrowLastDir = 1;   // „w prawo”

    private static MapElement ArrowTile(int dir)
    {
        foreach (var e in MapElements.All)
        {
            if (!e.isTile || e.arrowDraw || e.key == null) continue;
            int slash = e.key.LastIndexOf('/');
            if (e.key.Substring(slash + 1) == ArrowFiles[dir]) return e;
        }
        return null;
    }

    private void PutArrow(Vector2Int c, int dir)
    {
        var e = ArrowTile(dir);
        if (e != null) Place(e, c);
    }

    /// <summary>Początek pociągnięcia (albo pojedyncze kliknięcie): strzałka w ostatnio użytym kierunku.</summary>
    private void BeginArrowDraw(Vector2Int c)
    {
        PutArrow(c, arrowLastDir);
    }

    /// <summary>Kursor przeszedł z pola a na pole b: kolejne kroki w czterech kierunkach, każdy ustawia strzałkę na obu polach.</summary>
    private void ContinueArrowDraw(Vector2Int a, Vector2Int b)
    {
        var p = a;
        int guard = Mathf.Abs(b.x - a.x) + Mathf.Abs(b.y - a.y) + 2;
        while (p != b && guard-- > 0)
        {
            int dx = b.x - p.x, dy = b.y - p.y;
            // dłuższa oś najpierw – linia rysowana schodkami bez skosów
            Vector2Int step = Mathf.Abs(dx) >= Mathf.Abs(dy) ? new Vector2Int(dx > 0 ? 1 : -1, 0) : new Vector2Int(0, dy > 0 ? 1 : -1);
            int dir = System.Array.IndexOf(ArrowDirs, step);
            if (model.InBounds(p)) PutArrow(p, dir);
            p += step;
            if (model.InBounds(p)) PutArrow(p, dir);
            arrowLastDir = dir;
        }
    }
}
