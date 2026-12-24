using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// WIDOK MAPY – „Podgląd → Strzałki” (prośba Damiana z 22.12.2026). Na każdej strzałce linia od jej
/// środka do pola, na które przesunie jednostkę; strzałki jedna za drugą dają ciągłą drogę, a jej koniec ma grot.
/// Strzałka zmienna pokazuje oba kierunki (żółta linia), skrzyżowanie prowadzi dalej w kierunku, z którego się na nie
/// wjechało. Linia kończy się przy krawędzi pola, na które nie da się wejść.
/// </summary>
public sealed partial class MapEditorView
{
    private readonly List<LineMark> arrowLines = new List<LineMark>();
    private int arrowLinesUsed;
    private float arrowPathsAt = -1f;

    // 0 biała – zwykłe strzałki. Każda strzałka zmienna na drodze zmienia parę kolorów (Damian, 22.12.2026):
    // biała → czerwona / niebieska → różowa / fioletowa → czarna / brązowa → zielona / szara → znowu czerwona / niebieska…
    // W parze pierwszy kolor = kierunek z ustawienia „Na początku”, drugi = po przełączeniu.
    // Biała leży zawsze najniżej; dalsze pary leżą nad wcześniejszymi.
    private static readonly Color[] PathColors =
    {
        Color.white,
        new Color(0.9f, 0.1f, 0.08f), new Color(0.15f, 0.45f, 0.95f),     // czerwona, niebieska
        new Color(1f, 0.45f, 0.75f), new Color(0.55f, 0.2f, 0.85f),       // różowa, fioletowa
        new Color(0.05f, 0.05f, 0.05f), new Color(0.55f, 0.32f, 0.12f),   // czarna, brązowa
        new Color(0.2f, 0.8f, 0.25f), new Color(0.6f, 0.6f, 0.6f),        // zielona, szara
    };
    private static readonly int[] PathOrder = { 133, 137, 139, 141, 143, 145, 147, 149, 151 };

    private struct ArrowCell
    {
        public Vector2Int[] dirs;
        public bool cross, switching;
        public Vector2Int startDir;   // strzałka zmienna: kierunek na początku etapu
    }

    private void UpdateArrowPaths()
    {
        bool on = model != null && highlights.Contains(MapHighlight.ArrowPaths);
        if (!on)
        {
            if (arrowLinesUsed > 0) { HideArrowLines(0); arrowLinesUsed = 0; }
            arrowPathsAt = -1f;
            return;
        }
        // stała grubość na ekranie – co klatkę; same drogi liczone od nowa co 0,2 s (strzałki to kafelki i obiekty)
        if (arrowPathsAt >= 0f && Time.unscaledTime - arrowPathsAt < 0.2f)
        {
            for (int i = 0; i < arrowLinesUsed; i++) PlaceLine(arrowLines[i]);
            return;
        }
        arrowPathsAt = Time.unscaledTime;
        BuildArrowPaths();
    }

    private void BuildArrowPaths()
    {
        var cells = new Dictionary<Vector2Int, ArrowCell>();
        var o = model.Origin;
        for (int y = 0; y < model.Size.y; y++)
            for (int x = 0; x < model.Size.x; x++)
            {
                var c = new Vector2Int(o.x + x, o.y + y);
                string key = model.GetTile(MapElements.Arrows, c);
                if (string.IsNullOrEmpty(key)) continue;
                string last = key.Substring(key.LastIndexOf('/') + 1);
                if (last.EndsWith("_Up")) cells[c] = new ArrowCell { dirs = new[] { Vector2Int.up } };
                else if (last.EndsWith("_Down")) cells[c] = new ArrowCell { dirs = new[] { Vector2Int.down } };
                else if (last.EndsWith("_Left")) cells[c] = new ArrowCell { dirs = new[] { Vector2Int.left } };
                else if (last.EndsWith("_Right")) cells[c] = new ArrowCell { dirs = new[] { Vector2Int.right } };
                else if (last.Contains("Cross")) cells[c] = new ArrowCell { dirs = new Vector2Int[0], cross = true };
            }
        foreach (var obj in model.Data.objects)
        {
            var e = MapElements.Find(obj.prefab);
            if (!MapElements.OnLayer(e, MapElements.Arrows)) continue;
            string file = MapElements.FileName(obj.prefab) ?? obj.prefab;
            bool vertical = file.Contains("Up") || file.Contains("Down");
            var dirs = vertical ? new[] { Vector2Int.up, Vector2Int.down } : new[] { Vector2Int.right, Vector2Int.left };
            cells[MapModel.CellOf(obj.position)] = new ArrowCell { dirs = dirs, switching = true, startDir = StartDirOf(obj, dirs[0]) };
        }

        // drogi zaczynają się tylko na strzałkach, na które jednostka może wejść z pola obok (nie ze strzałki) –
        // strzałki otoczone samymi strzałkami albo polami nie do wejścia pokazują się tylko jako dalszy ciąg drogi
        arrowLinesUsed = 0;
        var seen = new HashSet<Vector3Int>();
        var todo = new Queue<Vector3Int>();   // x, y = pole; z = kierunek * 16 + kolor
        foreach (var kv in cells)
        {
            var c = kv.Key;
            // samotna strzałka (bez innej strzałki obok – góra, dół, lewo, prawo) nie dostaje drogi
            if (!cells.ContainsKey(c + Vector2Int.up) && !cells.ContainsKey(c + Vector2Int.down) &&
                !cells.ContainsKey(c + Vector2Int.left) && !cells.ContainsKey(c + Vector2Int.right)) continue;
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    if (dx == 0 && dy == 0) continue;
                    var n = new Vector2Int(c.x + dx, c.y + dy);
                    if (cells.ContainsKey(n) || !Standable(n)) continue;
                    // skrzyżowanie: jedzie dalej w kierunku wejścia (tylko wejście prosto, nie po skosie)
                    if (kv.Value.cross) { if (dx == 0 || dy == 0) Enqueue(seen, todo, c, new Vector2Int(-dx, -dy), 0); }
                    else Leave(seen, todo, c, kv.Value, 0, Vector2Int.zero);
                }
        }
        int guard = 16384;
        while (todo.Count > 0 && guard-- > 0)
        {
            var t = todo.Dequeue();
            var c = new Vector2Int(t.x, t.y);
            var d = Dirs4[t.z / 16];
            int color = t.z % 16;
            var next = c + d;
            Vector2 a = new Vector2(c.x + 0.5f, c.y + 0.5f);
            bool blocked = !model.InBounds(next) || MapHighlights.Matches(model, next, MapHighlight.Blocked);
            Vector2 b = blocked ? a + (Vector2)d * 0.45f : new Vector2(next.x + 0.5f, next.y + 0.5f);
            PutArrowLine(a, b, color);
            ArrowCell nc;
            if (!blocked && cells.TryGetValue(next, out nc))
            {
                // dalej po strzałkach; skrzyżowanie – kierunek wjazdu; strzałka zmienna rozdziela na czerwoną i niebieską
                if (nc.cross) Enqueue(seen, todo, next, d, color);
                else Leave(seen, todo, next, nc, color, d);
            }
            else
            {
                Vector2 back = -(Vector2)d * 0.22f, side = new Vector2(-d.y, d.x) * 0.16f;   // grot na końcu drogi
                PutArrowLine(b, b + back + side, color);
                PutArrowLine(b, b + back - side, color);
            }
        }
        HideArrowLines(arrowLinesUsed);
    }

    private static readonly Vector2Int[] Dirs4 = { Vector2Int.up, Vector2Int.right, Vector2Int.down, Vector2Int.left };

    /// <summary>Wyjazd ze strzałki: zwykła – jej kierunek w tym samym kolorze; zmienna – oba kierunki, czerwony i niebieski.</summary>
    /// <param name="incoming">kierunek wjazdu na strzałkę (zero = wejście z pola obok)</param>
    private static void Leave(HashSet<Vector3Int> seen, Queue<Vector3Int> todo, Vector2Int c, ArrowCell a, int color, Vector2Int incoming)
    {
        if (!a.switching)
        {
            foreach (var d in a.dirs) Enqueue(seen, todo, c, d, color);
            return;
        }
        int level = color == 0 ? 0 : (color - 1) / 2 + 1;   // 0 biała, 1..4 kolejne pary
        int next = level >= 4 ? 1 : level + 1;
        foreach (var d in a.dirs)
        {
            // droga się nie cofa: ze strzałki zmiennej nie rysujemy kierunku, z którego się na nią wjechało
            // (inaczej linia odbijała się tam i z powrotem i zmieniała kolory – zgłoszenie Damiana z 22.12.2026)
            if (incoming != Vector2Int.zero && d == -incoming) continue;
            Enqueue(seen, todo, c, d, (next - 1) * 2 + 1 + (d == a.startDir ? 0 : 1));
        }
    }

    private static void Enqueue(HashSet<Vector3Int> seen, Queue<Vector3Int> todo, Vector2Int c, Vector2Int d, int color)
    {
        int di = System.Array.IndexOf(Dirs4, d);
        if (di < 0) return;
        // każdy odcinek rysujemy raz białą linią i raz kolorową – kolor ma ta droga, która dotarła tu pierwsza
        // (najkrótsza od strzałki zmiennej). Wcześniej pętle przechodziły przez strzałki zmienne wiele razy
        // i nakładały na siebie kolejne pary kolorów (zgłoszenie Damiana z 22.12.2026).
        if (!seen.Add(new Vector3Int(c.x, c.y, di * 2 + (color == 0 ? 0 : 1)))) return;
        todo.Enqueue(new Vector3Int(c.x, c.y, di * 16 + color));
    }

    /// <summary>Kierunek strzałki zmiennej na początku etapu (ustawienie „Na początku”); nieznany – pierwszy z pary.</summary>
    private static Vector2Int StartDirOf(StageObject obj, Vector2Int fallback)
    {
        var k = MapObjects.Of(obj);
        foreach (var st in k.settings)
        {
            if (st.field != "pointingAtStart" || st.options == null) continue;
            int i = MapObjects.OptionIndex(obj, st);
            if (i < 0 || i >= st.options.Count) break;
            switch (st.options[i].icon)
            {
                case "arrowU": return Vector2Int.up;
                case "arrowD": return Vector2Int.down;
                case "arrowL": return Vector2Int.left;
                case "arrowR": return Vector2Int.right;
            }
            break;
        }
        return fallback;
    }

    /// <summary>Pole, na którym jednostka może stanąć: na mapie, nie do wejścia – nie, zabijające bez mostu – nie.</summary>
    private bool Standable(Vector2Int n)
    {
        if (!model.InBounds(n)) return false;
        if (MapHighlights.Matches(model, n, MapHighlight.Blocked)) return false;
        if (MapHighlights.Matches(model, n, MapHighlight.Deadly)) return false;
        return true;
    }

    private void PutArrowLine(Vector2 a, Vector2 b, int colorIndex)
    {
        while (arrowLines.Count <= arrowLinesUsed)
        {
            var l = new LineMark
            {
                outline = NewRenderer("DrogaStrzalekTlo", white, HudUi.Ink, 132),
                inner = NewRenderer("DrogaStrzalek", white, Color.white, 133),
            };
            l.outline.transform.SetParent(marksRoot, false);
            l.inner.transform.SetParent(marksRoot, false);
            arrowLines.Add(l);
        }
        var line = arrowLines[arrowLinesUsed++];
        line.a = a; line.b = b; line.pixels = 4f;
        line.inner.color = PathColors[colorIndex];
        line.inner.sortingOrder = PathOrder[colorIndex];
        line.outline.sortingOrder = PathOrder[colorIndex] - 1;
        if (!line.inner.gameObject.activeSelf) { line.inner.gameObject.SetActive(true); line.outline.gameObject.SetActive(true); }
        PlaceLine(line);
    }

    private void HideArrowLines(int from)
    {
        for (int i = from; i < arrowLines.Count; i++)
        {
            if (!arrowLines[i].inner.gameObject.activeSelf) continue;
            arrowLines[i].inner.gameObject.SetActive(false);
            arrowLines[i].outline.gameObject.SetActive(false);
        }
    }
}
