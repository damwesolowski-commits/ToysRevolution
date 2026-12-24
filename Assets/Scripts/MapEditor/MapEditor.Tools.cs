using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// EDYTOR MAP – narzędzia. Mysz na mapie:
///  - LPM z wybranym elementem stawia go (przeciągnięcie = wiele pól), bez elementu zaznacza obiekt i pozwala go przesunąć,
///  - PPM i przeciągnięcie chwyta i przesuwa mapę; krótki klik PPM usuwa to, co leży na wierzchu pola; Shift + PPM
///    i przeciągnięcie usuwa z wielu pól, a z narzędziem „Prostokąt” czyści prostokąt (Damian, 23.12.2026),
///  - środkowy przycisk też przesuwa widok, kółko przybliża.
/// Narzędzia: pędzel, gumka (LPM też usuwa), prostokąt (przeciągnięcie wypełnia albo czyści prostokąt).
/// Jedno pociągnięcie myszą to jeden krok „Cofnij”.
/// Tereny automatyczne (droga, woda z brzegiem – MapTerrains.cs): po każdej zmianie pola kafelki terenu na nim i dookoła
/// dobierają się same do sąsiadów, w tym samym kroku „Cofnij”. Klif maluje się jak obszar: pędzel podnosi pola o poziom,
/// gumka obniża, a skarpy na brzegu wzniesienia stawia edytor.
/// Gdy trwa tryb zaznaczonego obiektu (łączenie, trasa, pole pilnowania, zmiany kafelków), mysz na mapie
/// obsługuje MapEditor.Objects.cs.
/// </summary>
public sealed partial class MapEditor
{
    private enum Tool { Brush, Eraser, Rect }
    private enum Stroke { None, Paint, Erase, RectPaint, RectErase, Move, Pan, Minimap, Scroll, RoutePoint, GuardRect }

    private Tool tool = Tool.Brush;
    private MapElement held;          // element wybrany z palety (null = nic)
    private StageObject selected;     // obiekt zaznaczony na mapie
    private string category = "";

    private Stroke stroke = Stroke.None;
    private int strokeButton;
    private Vector2Int strokeStart, strokeLast;
    private bool stepOpen;
    private Vector3 moveOrigin;
    private bool moveBegun, pressedOnSelected;
    private Vector2 lastMouse;
    private bool rightPending;        // PPM wciśnięty i jeszcze nie wiadomo, czy to klik (usuwanie), czy przesuwanie mapy
    private Vector2 rightStart;
    private float scrollGrab;
    private bool overMap;
    private string missingLayerWarned;
    private readonly MapTerrainPass terrainPass = new MapTerrainPass();
    private bool stairsWarned;   // komunikat o schodach w złym miejscu – raz na pociągnięcie
    private int cliffMode;       // klif w tym pociągnięciu: 0 = jeszcze nie wiadomo, 1 = podnosi pola, 2 = odwraca skarpy (zaczęte na skarpie)
    private readonly HashSet<Vector2Int> cliffFlipped = new HashSet<Vector2Int>();

    private static readonly Color HoverWhite = new Color(1f, 1f, 1f, 0.95f);
    private static readonly Color HoverRed = new Color(0.95f, 0.3f, 0.25f, 1f);

    // ------------------------------------------------------------------
    //  Mysz
    // ------------------------------------------------------------------

    private static bool PointIn(RectTransform rt, Vector2 screen)
    {
        return rt != null && rt.gameObject.activeInHierarchy && RectTransformUtility.RectangleContainsScreenPoint(rt, screen, null);
    }

    private void UpdatePointer(Vector2 mouse)
    {
        bool inside = Application.isFocused && mouse.x >= 0f && mouse.y >= 0f && mouse.x <= Screen.width && mouse.y <= Screen.height;
        bool overUi = !inside || PointIn(barRt, mouse) || PointIn(panelRt, mouse);
        overMap = !overUi;

        if (stroke != Stroke.None)
        {
            SetHover(null);
            ContinueStroke(mouse);
            return;
        }

        Hot hot = inside ? HotAt(mouse) : null;
        if (typeId != null && (Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1) || Input.GetMouseButtonDown(2)) &&
            (hot == null || hot.tag as string != typeId))
        {
            // klik poza polem z liczbą zatwierdza wpisaną wartość (panel buduje się od nowa – szukamy przycisku jeszcze raz)
            CommitTyping();
            hot = inside ? HotAt(mouse) : null;
        }
        SetHover(hot);

        if (Input.GetMouseButtonDown(0))
        {
            if (hot != null)
            {
                if (hot.enabled && hot.click != null) hot.click();
                return;
            }
            if (inside && minimap != null && minimap.Contains(mouse))
            {
                stroke = Stroke.Minimap;
                strokeButton = 0;
                MinimapJump(mouse);
                return;
            }
            if (inside && PointIn(thumbRt, mouse))
            {
                stroke = Stroke.Scroll;
                strokeButton = 0;
                scrollGrab = CanvasY(mouse) - thumbTop;
                return;
            }
            if (overMap) BeginMapStroke(0, mouse);
            return;
        }
        if (Input.GetMouseButtonDown(1))
        {
            if (hot != null)
            {
                if (hot.enabled && hot.rightClick != null) hot.rightClick();
                return;
            }
            if (!overMap) return;
            if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) { BeginMapStroke(1, mouse); return; }
            stroke = Stroke.Pan;
            strokeButton = 1;
            lastMouse = rightStart = mouse;
            rightPending = true;
            return;
        }
        if (Input.GetMouseButtonDown(2))
        {
            if (overMap) { stroke = Stroke.Pan; strokeButton = 2; lastMouse = mouse; }
            return;
        }

        float wheel = Input.mouseScrollDelta.y;
        if (inside && Mathf.Abs(wheel) > 0.001f)
        {
            if (PointIn(gridViewRt, mouse)) ScrollPalette(-wheel * 70f);
            else if (overMap) ZoomAt(mouse, Mathf.Exp(-Mathf.Clamp(wheel, -3f, 3f) * 0.12f));
        }
    }

    private void MinimapJump(Vector2 mouse)
    {
        Vector2 world;
        if (minimap != null && minimap.WorldAt(mouse, out world)) SetView(world, zoom);
    }

    private void BeginMapStroke(int button, Vector2 mouse)
    {
        var cell = CellAt(mouse);
        strokeButton = button;
        strokeStart = strokeLast = cell;
        if (mode != Mode.None && selected != null)
        {
            BeginModeStroke(button, cell);
            return;
        }
        bool erase = button == 1 || tool == Tool.Eraser;

        if (tool == Tool.Rect && (erase || held != null))
        {
            stroke = erase ? Stroke.RectErase : Stroke.RectPaint;
            return;
        }
        if (erase)
        {
            stroke = Stroke.Erase;
            OpenStep("Gumka");
            EraseTop(cell);
            terrainPass.Fit(model);
            return;
        }
        if (held != null)
        {
            stroke = Stroke.Paint;
            OpenStep(held.name);
            if (held.arrowDraw) BeginArrowDraw(cell);   // MapEditor.ArrowDraw.cs
            else Place(held, cell);
            terrainPass.Fit(model);
            return;
        }

        // nic nie jest wybrane z palety: zaznaczanie i przesuwanie obiektów
        var objs = model.ObjectsAt(cell);
        StageObject hit = objs.Count > 0 ? objs[objs.Count - 1] : model.FortAt(cell);
        if (hit == null)
        {
            // pole bez obiektów: skała, beton, mur, strzałka – zaznaczany kafelek z ustawieniami (MapEditor.TileSelect.cs)
            if (TrySelectTile(cell)) return;
            Select(null);
            return;
        }
        pressedOnSelected = selected != null && objs.Contains(selected);
        if (!pressedOnSelected) Select(hit);
        stroke = Stroke.Move;
        moveOrigin = selected.position;
        moveMouseStart = ScreenToWorld(mouse);
        moveBegun = false;
    }

    private void ContinueStroke(Vector2 mouse)
    {
        var cell = CellAt(mouse);
        switch (stroke)
        {
            case Stroke.Paint:
            case Stroke.Erase:
                if (cell != strokeLast && stroke == Stroke.Paint && held != null && held.arrowDraw)
                {
                    ContinueArrowDraw(strokeLast, cell);
                    strokeLast = cell;
                }
                else if (cell != strokeLast)
                {
                    foreach (var c in Line(strokeLast, cell))
                    {
                        if (stroke == Stroke.Paint) Place(held, c);
                        else EraseTop(c);
                    }
                    terrainPass.Fit(model);
                    strokeLast = cell;
                }
                break;

            case Stroke.RectPaint:
            case Stroke.RectErase:
                strokeLast = cell;
                break;

            case Stroke.Move:
                if (selected != null && FreeDecoration(selected))
                {
                    // dekoracja „Pozycja: dowolna” – przesuwa się płynnie, bez przyciągania do środka pola
                    var w = ScreenToWorld(mouse);
                    var target = moveOrigin + (Vector3)(w - moveMouseStart);
                    if (!model.InBounds(MapModel.CellOf(target))) break;
                    if (!moveBegun)
                    {
                        if ((w - moveMouseStart).sqrMagnitude < 0.0025f) break;
                        OpenStep("Przesunięcie: " + MapElements.NameOf(selected.prefab));
                        moveBegun = true;
                    }
                    target.x = Mathf.Round(target.x * 100f) / 100f;
                    target.y = Mathf.Round(target.y * 100f) / 100f;
                    model.MoveObject(selected, target);
                    strokeLast = cell;
                    RefreshMarks();
                    break;
                }
                if (cell != strokeLast && selected != null && model.InBounds(cell))
                {
                    var d = cell - strokeStart;
                    var target = moveOrigin + new Vector3(d.x, d.y, 0f);
                    if (MapObjects.Of(selected).fort != null && !FortFits(MapModel.CellOf(target))) break;
                    if (!moveBegun)
                    {
                        OpenStep("Przesunięcie: " + MapElements.NameOf(selected.prefab));
                        moveBegun = true;
                    }
                    var from = MapModel.CellOf(selected.position);
                    string carried = MapObjects.Of(selected).mound ? model.HiddenAt(from) : null;
                    model.MoveObject(selected, target);
                    var to = MapModel.CellOf(selected.position);
                    if (carried != null && to != from && model.HiddenAt(to) == null)
                    {
                        // kopiec zabiera ze sobą przedmiot, który jest w nim ukryty
                        model.SetHidden(from, null);
                        model.SetHidden(to, carried);
                    }
                    FixHidden(from);
                    strokeLast = cell;
                    RefreshMarks();
                }
                break;

            case Stroke.RoutePoint:
                if (cell != strokeLast)
                {
                    DragRoutePoint(cell);
                    strokeLast = cell;
                }
                break;

            case Stroke.GuardRect:
                strokeLast = cell;
                break;

            case Stroke.Pan:
                if (rightPending)
                {
                    if (!Input.GetMouseButton(1))
                    {
                        // puszczony bez przeciągnięcia: klik PPM w polu, na którym został wciśnięty
                        EndStroke(true);
                        if (!Application.isFocused) return;
                        BeginMapStroke(1, rightStart);
                        if (stroke != Stroke.None) EndStroke(false);
                        return;
                    }
                    if ((mouse - rightStart).magnitude < Mathf.Max(6f, Screen.height * 0.008f)) break;   // drgnięcie ręki to jeszcze klik
                    rightPending = false;
                }
                MoveView(-(mouse - lastMouse) * UnitsPerPixel);
                lastMouse = mouse;
                break;

            case Stroke.Minimap:
                MinimapJump(mouse);
                break;

            case Stroke.Scroll:
                DragScroll(mouse);
                break;
        }
        if (!Input.GetMouseButton(strokeButton)) EndStroke(false);
    }

    /// <summary>Kończy pociągnięcie myszą. cancel = porzuć prostokąt, którego jeszcze nie wypełniono.</summary>
    private void EndStroke(bool cancel)
    {
        var s = stroke;
        stroke = Stroke.None;
        rightPending = false;
        if (s == Stroke.RectPaint || s == Stroke.RectErase)
        {
            if (!cancel) FillRect(strokeStart, strokeLast, s == Stroke.RectErase);
        }
        else if (s == Stroke.Move)
        {
            // klik bez przesunięcia w pole z kilkoma obiektami: zaznacz następny pod spodem
            if (!moveBegun && !cancel && pressedOnSelected) CycleSelection(strokeStart);
            // przesunięta strzałka zmienna zdejmuje z nowego pola inną strzałkę (kafelek albo drugą zmienną) – Damian, 22.12.2026
            if (moveBegun && !cancel && selected != null) DropOtherArrows(selected);
        }
        else if (s == Stroke.GuardRect)
        {
            if (!cancel) ApplyGuard(strokeStart, strokeLast);
        }
        if (s == Stroke.RoutePoint)
        {
            dragPoint = -1;
            CloseStep();
            RefreshMarks();
        }
        CloseStep();
        if (view != null) view.SetRect(false, Vector2Int.zero, Vector2Int.zero, false);
    }

    private void OpenStep(string label)
    {
        if (stepOpen) return;
        StopTimePreview();   // każda zmiana mapy przerywa podgląd przycisku czasowego
        model.BeginStep(label);
        stepOpen = true;
        terrainPass.Reset();
        stairsWarned = false;
        bridgeWarned = false;
        cliffMode = 0;
        cliffFlipped.Clear();
    }

    private void CloseStep()
    {
        if (!stepOpen) return;
        stepOpen = false;
        terrainPass.Fit(model);
        if (model.EndStep()) RefreshAll();
    }

    /// <summary>Pola od a (bez niego) do b (z nim) po linii prostej – żeby szybki ruch myszą nie zostawiał dziur.</summary>
    private static List<Vector2Int> Line(Vector2Int a, Vector2Int b)
    {
        var list = new List<Vector2Int>();
        int dx = Mathf.Abs(b.x - a.x), dy = Mathf.Abs(b.y - a.y);
        int sx = a.x < b.x ? 1 : -1, sy = a.y < b.y ? 1 : -1;
        int err = dx - dy, x = a.x, y = a.y;
        int guard = dx + dy + 2;
        while ((x != b.x || y != b.y) && guard-- > 0)
        {
            int e2 = err * 2;
            if (e2 > -dy) { err -= dy; x += sx; }
            if (e2 < dx) { err += dx; y += sy; }
            list.Add(new Vector2Int(x, y));
        }
        return list;
    }

    // ------------------------------------------------------------------
    //  Stawianie i usuwanie
    // ------------------------------------------------------------------

    /// <summary>
    /// Stawia element na polu. Kafelek trafia na swoją warstwę i zdejmuje z pola to, z czym się wyklucza
    /// (np. woda zdejmuje podłogę). Obiekt zastępuje obiekt tego samego rodzaju; różne rodzaje mogą stać razem.
    /// Teren automatyczny kładzie swój kafelek, a kształt dobiera potem terrainPass.Fit.
    /// </summary>
    private void Place(MapElement e, Vector2Int c)
    {
        if (e == null || !model.InBounds(c)) return;
        if (e.bridgeMiddle != null) { PlaceBridge(e, c); return; }   // most automatyczny (MapEditor.Bridges.cs)
        if (e.arrowDraw) { PutArrow(c, arrowLastDir); return; }       // np. prostokąt: strzałki w ostatnim kierunku
        ClearOtherArrows(e, c);   // na polu jedna strzałka: zwykła (kafelek) albo zmienna (obiekt) – Damian, 22.12.2026

        if (e.isTile)
        {
            if (!view.HasLayer(e.layer))
            {
                if (missingLayerWarned != e.layer)
                {
                    missingLayerWarned = e.layer;
                    Toast("W scenie „Stage” nie ma warstwy kafelków „" + e.layer + "”.", true);
                }
                return;
            }
            // „Podnieś / Obniż teren”: kliknięte pole zostaje podłożem, skarpy dostają pola dookoła (terrainPass.Fit)
            if (e.sculpt != 0 && e.terrain != null)
            {
                terrainPass.Sculpt(model, e.terrain, c, e.sculpt > 0);
                return;
            }
            // schody: tylko na prostej skarpie wzniesienia (dla której kraina ma grafiki); pole staje się środkiem schodów,
            // a zakończenia po bokach stawia terrainPass.Fit (kolejne pola obok poszerzają schody)
            if (e.stairs && e.terrain != null)
            {
                var t = e.terrain;
                int shape = t.ShapeAt(terrainPass.HeightsOf(model, t), c);
                string ground = model.GetTile(MapElements.Ground, c);
                if (t.StairMiddle(ground) != 0) return;
                if (!t.HasStairsFor(shape))
                {
                    if (!stairsWarned)
                    {
                        stairsWarned = true;
                        Toast(shape == 0 ? "Schody stawia się na skarpie klifu."
                            : MapTerrain.StairsFit(shape) ? "Do tej strony skarpy nie ma grafik schodów."
                            : "Schody pasują tylko do prostej skarpy – nie na rogu wzniesienia.", true);
                    }
                    return;
                }
                string key = t.StairMiddleFor(model, c, shape);
                if (key == null) return;
                model.SetTile(MapElements.Ground, c, key);
                terrainPass.Touch(model, t, c);
                terrainPass.RefitAround(c);   // droga obok traci pasek trawy od strony schodów
                return;
            }
            // klif: pędzel nie kładzie kafelka, tylko podnosi pole o poziom – skarpy dookoła stawia terrainPass.Fit
            // pociągnięcie zaczęte na skarpie odwraca skarpy, po których przejdzie (wzniesienie po drugiej stronie linii) –
            // tak autor poprawia klif, który się nie zamyka
            if (e.terrain != null && e.terrain.height)
            {
                if (cliffMode == 0) cliffMode = e.terrain.OppositeTile(model.GetTile(e.terrain.layer, c)) != null ? 2 : 1;
                if (cliffMode == 2)
                {
                    if (cliffFlipped.Add(c)) terrainPass.Flip(model, e.terrain, c);
                    return;
                }
                terrainPass.Raise(model, e.terrain, c);
                return;
            }
            var was = terrainPass.Before(model, c);
            // pole, które już jest tym terenem (np. droga), zostawiamy – zmieni się tylko wtedy, gdy nie pasuje do sąsiadów
            bool keep = e.terrain != null && !e.terrain.overlay && e.terrain.Contains(model.GetTile(e.layer, c));
            // droga malowana przez schody: schody zostają (ich tło samo dopasuje się do drogi)
            if (e.terrain != null && !e.terrain.overlay && MapTerrains.IsStairMiddle(model.GetTile(e.layer, c))) keep = true;
            if (!keep)
            {
                string key = ForestStoneTile.PlacementKey(model.Data.world, e.key, model.GetTile(e.layer, c), catalog);
                model.SetTile(e.layer, c, key);
            }
            if (e.clears != null)
                foreach (string layer in e.clears)
                {
                    // brzeg leżący już na polu tej wody zostaje (i tak zaraz się dopasuje)
                    if (e.terrain != null && e.terrain.overlay && layer == e.terrain.layer && e.terrain.Contains(model.GetTile(layer, c))) continue;
                    model.SetTile(layer, c, null);
                }
            terrainPass.After(model, c, was, e.terrain, e.terrain == null);
            FixHidden(c);
            return;
        }

        // przedmiot postawiony na kopcu albo skale zostaje w nich ukryty
        if (MapObjects.Of(e.key).pickup && CanHide(c))
        {
            if (afterPlace != null || afterHide != null) return;   // jedno kliknięcie = jeden element z ustawieniami
            HideItem(e, c);
            NoteAfterHide(e, c);
            return;
        }

        if (MapObjects.Of(e.key).fort != null && !FortFits(c))
        {
            Toast("Fort potrzebuje miejsca na całe 3×3 pola.", true);
            return;
        }
        if (!TeleChainMayPlace(e)) return;   // jedna część teleportu na jedno kliknięcie
        var objs = model.ObjectsAt(c);
        string prefabKey = catalog.SharedKey(e.key) ?? e.key;
        // ozdoby nie zastępują się nawzajem: na jednym polu może stać kilka (Damian, 23.12.2026)
        bool decor = e.category == MapElements.CatDecor;
        for (int i = 0; i < objs.Count; i++)
            if ((catalog.SharedKey(objs[i].prefab) ?? objs[i].prefab) == prefabKey &&
                (!decor || (Vector2)objs[i].position == (Vector2)MapModel.CellCenter(c))) return;   // ten sam element już tu stoi
        for (int i = decor ? -1 : objs.Count - 1; i >= 0; i--)
        {
            var o = objs[i];
            var other = MapElements.Find(o.prefab);
            if (other == null || other.group != e.group) continue;
            if (o == selected) selected = null;
            model.RemoveObject(o);
        }
        var placed = model.AddObject(prefabKey, MapElements.FileName(e.key), e.parent, MapModel.CellCenter(c));
        InitPlaced(placed);
        TeleChainPlaced(placed, e);
        NoteAfterPlace(placed, e);
        FixHidden(c);
    }

    private bool FortFits(Vector2Int center)
    {
        return model.InBounds(center - Vector2Int.one) && model.InBounds(center + Vector2Int.one);
    }

    /// <summary>Stawiana strzałka zdejmuje z pola drugą: kafelek strzałki zdejmuje strzałkę zmienną i odwrotnie.</summary>
    private void ClearOtherArrows(MapElement e, Vector2Int c)
    {
        if (!MapElements.OnLayer(e, MapElements.Arrows)) return;
        if (e.isTile)
        {
            var objs = model.ObjectsAt(c);
            for (int i = objs.Count - 1; i >= 0; i--)
            {
                var other = MapElements.Find(objs[i].prefab);
                if (!MapElements.OnLayer(other, MapElements.Arrows)) continue;
                if (objs[i] == selected) selected = null;
                model.RemoveObject(objs[i]);
            }
        }
        else if (!string.IsNullOrEmpty(model.GetTile(MapElements.Arrows, c)))
            model.SetTile(MapElements.Arrows, c, null);
    }

    private Vector2 moveMouseStart;

    /// <summary>Dekoracja z ustawieniem „Pozycja: dowolna”.</summary>
    private static bool FreeDecoration(StageObject o)
    {
        var k = MapObjects.Of(o);
        if (!k.decoration) return false;
        foreach (var s in k.settings)
            if (s.field == "snapToGrid")
            {
                object v = MapObjects.Get(o, s);
                return v is bool && !(bool)v;
            }
        return false;
    }

    private void DropOtherArrows(StageObject o)
    {
        var e = MapElements.Find(o.prefab);
        if (!MapElements.OnLayer(e, MapElements.Arrows)) return;
        var c = MapModel.CellOf(o.position);
        if (!string.IsNullOrEmpty(model.GetTile(MapElements.Arrows, c))) model.SetTile(MapElements.Arrows, c, null);
        var objs = model.ObjectsAt(c);
        for (int i = objs.Count - 1; i >= 0; i--)
        {
            if (objs[i] == o) continue;
            var other = MapElements.Find(objs[i].prefab);
            if (MapElements.OnLayer(other, MapElements.Arrows)) model.RemoveObject(objs[i]);
        }
        RefreshMarks();
    }

    /// <summary>Usuwa z pola to, co leży na wierzchu: najpierw obiekty (od najnowszego), potem kafelki od góry.</summary>
    private bool EraseTop(Vector2Int c)
    {
        // najpierw przedmiot ukryty w kopcu albo skale, dopiero potem one same
        if (model.HiddenAt(c) != null) { model.SetHidden(c, null); return true; }

        var objs = model.ObjectsAt(c);
        if (objs.Count > 0)
        {
            var o = objs[objs.Count - 1];
            if (o == selected) selected = null;
            model.RemoveObject(o);
            return true;
        }
        // wzniesienie (klif): gdy na wierzchu pola jest skarpa albo sama podłoga, gumka obniża pole o poziom
        foreach (var t in MapTerrains.All)
        {
            if (!t.height) continue;
            // schody: gumka na środku zdejmuje to pole schodów (wraca skarpa, zakończenia się przesuwają); zakończeń nie rusza
            string onGround = model.GetTile(MapElements.Ground, c);
            string onCliff = model.GetTile(t.layer, c);
            bool rim = t.Contains(onCliff) || t.StairPart(onCliff) != null || t.StairMiddle(onGround) != 0;   // skarpa także przy dołku
            if (terrainPass.HeightAt(model, t, c) <= 0 && !rim) continue;
            if (t.StairMiddle(onGround) != 0 && (onCliff == null || t.Contains(onCliff)))
            {
                model.SetTile(MapElements.Ground, c, MapElements.FloorKey(model.Data.world));
                terrainPass.Touch(model, t, c);
                terrainPass.RefitAround(c);
                return true;
            }
            string endPart = t.StairPart(onCliff);
            if (endPart != null && endPart.Length >= 2 && endPart[1] != 'B') return false;
            string topLayer = null, topKey = null;
            foreach (string layer in MapElements.EraseOrder)
            {
                topKey = model.GetTile(layer, c);
                if (topKey != null) { topLayer = layer; break; }
            }
            if (topLayer == null || topLayer == MapElements.Ground || (topLayer == t.layer && t.Contains(topKey)))
                return terrainPass.Lower(model, t, c);
        }

        var was = terrainPass.Before(model, c);
        string floor = MapElements.FloorKey(model.Data.world);
        foreach (string layer in MapElements.EraseOrder)
        {
            string key = model.GetTile(layer, c);
            if (key == null) continue;
            // sama podłoga krainy na gołym polu to „dno” – pod nią już nic nie ma, gumka jej nie zdejmuje
            if (layer == MapElements.Ground && key == floor && IsBare(c)) return false;
            // brzeg leżący na swojej wodzie albo przepaści znika razem z nią – to jedna rzecz
            foreach (var t in MapTerrains.All)
                if (t.overlay && t.layer == layer && t.Contains(key) && t.Member(model, c)) model.SetTile(t.baseLayer, c, null);
            model.SetTile(layer, c, null);
            // pole nigdy nie zostaje puste: gdy zniknęło ostatnie podłoże (droga, woda, lód…), wraca podłoga krainy (w lesie trawa)
            if (floor != null && IsBare(c) && model.GetTile(MapElements.Ground, c) == null) model.SetTile(MapElements.Ground, c, floor);
            terrainPass.After(model, c, was, null, false);
            return true;
        }
        foreach (var l in model.Data.layers)   // warstwy spoza listy (np. z nowszej wersji gry); dane samego edytora zostają
            if (!MapTerrains.IsEditorLayer(l.path) && l.tiles.ContainsKey(c)) { model.SetTile(l.path, c, null); return true; }
        return false;
    }

    // Pole bez podłoża: nic nie leży na warstwie pól zabijających (woda, przepaść) ani śliskich (lód) – one zastępują podłogę.
    private bool IsBare(Vector2Int c)
    {
        return model.GetTile(MapElements.Deadly, c) == null && model.GetTile(MapElements.Slippery, c) == null;
    }

    private void FillRect(Vector2Int a, Vector2Int b, bool erase)
    {
        var o = model.Origin;
        var s = model.Size;
        int x0 = Mathf.Max(Mathf.Min(a.x, b.x), o.x), x1 = Mathf.Min(Mathf.Max(a.x, b.x), o.x + s.x - 1);
        int y0 = Mathf.Max(Mathf.Min(a.y, b.y), o.y), y1 = Mathf.Min(Mathf.Max(a.y, b.y), o.y + s.y - 1);
        if (x0 > x1 || y0 > y1) return;
        if (!erase && held == null) return;

        OpenStep(erase ? "Gumka: prostokąt" : "Prostokąt: " + held.name);
        // klif: poziom, który prostokąt podnosi albo obniża, wyznacza pole, od którego zaczęło się przeciąganie
        foreach (var t in MapTerrains.All)
            if (t.height)
            {
                terrainPass.BeginLevel(model, t, a);
                if (!erase && held != null && held.terrain == t && held.sculpt != 0)
                    terrainPass.BeginSculpt(model, t, a, held.sculpt > 0);
                else if (!erase && held != null && held.terrain == t && !held.stairs)
                    cliffMode = t.OppositeTile(model.GetTile(t.layer, a)) != null ? 2 : 1;
            }
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                var c = new Vector2Int(x, y);
                if (erase) EraseTop(c);
                else Place(held, c);
            }
        terrainPass.Fit(model);
        CloseStep();
    }

    // ------------------------------------------------------------------
    //  Wybór narzędzia, elementu i obiektu
    // ------------------------------------------------------------------

    private void SetTool(Tool t)
    {
        EndStroke(false);
        tool = t;
        RefreshAll();
    }

    /// <summary>Wybór elementu z palety (null = odłożenie).</summary>
    private void Hold(MapElement e)
    {
        EndStroke(false);
        CommitTyping();
        held = e;
        autoLink = null;   // „Dodaj klocek” przy przycisku działa tylko dla elementu, który ustawił
        StartTeleChain(e); // teleporty stawiane parami (MapEditor.TeleportChain.cs)
        if (e != null)
        {
            // w trybie zmian przycisku niespodzianki kafelek z palety wybiera się przy zaznaczonym przycisku
            bool keep = mode == Mode.Secret && e.isTile && selected != null;
            if (!keep)
            {
                selected = null;
                mode = Mode.None;
            }
            if (tool == Tool.Eraser) tool = Tool.Brush;
        }
        RefreshAll();
    }

    private void Select(StageObject o)
    {
        if (selected == o && !tileSelected) return;
        CommitTyping();
        tileSelected = false;
        selected = o;
        mode = Mode.None;
        dragPoint = -1;
        RefreshAll();
    }

    private void CycleSelection(Vector2Int cell)
    {
        var objs = model.ObjectsAt(cell);
        if (objs.Count < 2) return;
        int i = objs.IndexOf(selected);
        Select(objs[(i - 1 + objs.Count) % objs.Count]);
    }

    private void DeleteSelected()
    {
        if (selected == null) { DeleteSelectedTile(); return; }
        EndStroke(false);
        CancelTyping();
        var o = selected;
        var cell = MapModel.CellOf(o.position);
        selected = null;
        mode = Mode.None;
        OpenStep("Usunięcie: " + MapElements.NameOf(o.prefab));
        model.RemoveObject(o);
        FixHidden(cell);
        CloseStep();
        RefreshAll();
    }

    /// <summary>Esc: przerwij rozpoczęty prostokąt, potem odłóż element, zakończ tryb (łączenie, trasa…), zdejmij zaznaczenie.</summary>
    private void EscapeAction()
    {
        if (stroke != Stroke.None) { EndStroke(true); return; }
        if (timePreviewButton != null) { StopTimePreview(); return; }
        if (held != null) { Hold(null); return; }
        if (mode != Mode.None) { ExitMode(); return; }
        if (selected != null) Select(null);
        else if (tileSelected) ClearTileSelection();
    }

    // ------------------------------------------------------------------
    //  Kursor na mapie i opis pola
    // ------------------------------------------------------------------

    private void UpdateMapCursor(Vector2 mouse)
    {
        var cell = CellAt(mouse);
        bool mapStroke = stroke == Stroke.Paint || stroke == Stroke.Erase || stroke == Stroke.RectPaint ||
                         stroke == Stroke.RectErase || stroke == Stroke.Move || stroke == Stroke.RoutePoint || stroke == Stroke.GuardRect;
        bool show = (overMap && stroke == Stroke.None) || mapStroke;
        bool rect = stroke == Stroke.RectPaint || stroke == Stroke.RectErase || stroke == Stroke.GuardRect;
        bool modeFree = mode == Mode.None || mode == Mode.Secret;   // w pozostałych trybach mysz niczego nie stawia ani nie usuwa
        bool erasing = stroke == Stroke.Erase || stroke == Stroke.RectErase || (stroke == Stroke.None && tool == Tool.Eraser && modeFree);

        view.SetRect(rect, strokeStart, strokeLast, stroke == Stroke.RectErase);

        if (!show || !model.InBounds(cell))
        {
            view.SetHover(false, cell, HoverWhite);
            view.SetGhost(false, cell, null, Color.white, Vector3.one);
            statusNow = show ? "Poza mapą" : "";
            return;
        }

        view.SetHover(!rect, cell, erasing ? HoverRed : HoverWhite);

        bool ghost = held != null && !erasing && stroke != Stroke.Move && modeFree;
        if (ghost)
        {
            Color color;
            Vector3 scale;
            Sprite sprite = view.IconOf(held, out color, out scale);
            view.SetGhost(true, cell, sprite, color, scale);
        }
        else view.SetGhost(false, cell, null, Color.white, Vector3.one);

        statusNow = Describe(cell);
    }

    /// <summary>„Pole kolumna, rząd · co tu leży” – kolumny liczone od lewej, rzędy od góry, od 1.</summary>
    private string Describe(Vector2Int c)
    {
        int col = c.x - model.Origin.x + 1;
        int row = model.Origin.y + model.Size.y - c.y;
        string what = null;
        var objs = model.ObjectsAt(c);
        if (objs.Count > 0)
        {
            var top = objs[objs.Count - 1];
            what = MapElements.NameOf(top.prefab);
            var kind = MapObjects.Of(top);
            if (kind.family != null) what += " · grupa " + MapObjects.GroupOf(top, kind);
            string cycle = CycleHover(top, kind);
            if (cycle != null) what += " · " + cycle;
            if (objs.Count > 1) what += " i jeszcze " + (objs.Count - 1);
        }
        else
        {
            foreach (string layer in MapElements.EraseOrder)
            {
                string key = model.GetTile(layer, c);
                if (key != null) { what = MapElements.NameOf(key); break; }
            }
        }
        string hidden = model.HiddenAt(c);
        if (hidden != null) what = (what ?? "puste") + " · ukryte: " + MapElements.NameOf(hidden);
        return "Pole " + col + ", " + row + " · " + (what ?? "puste");
    }

    private string HintNow()
    {
        if (stroke == Stroke.RectPaint || stroke == Stroke.RectErase || stroke == Stroke.GuardRect)
            return "Puść przycisk, żeby zatwierdzić prostokąt · Esc przerywa";
        if (mode != Mode.None && selected != null) return ModeHint();
        if (tool == Tool.Eraser) return "LPM usuwa to, co leży na wierzchu pola · przeciągnij PPM, żeby przesunąć mapę";
        if (tool == Tool.Rect)
            return held != null ? "Przeciągnij LPM – prostokąt z elementu · Shift + PPM – czyszczenie · PPM przesuwa mapę · Esc odkłada element"
                                : "Wybierz element z palety · przeciągnij Shift + PPM, żeby wyczyścić prostokąt · PPM przesuwa mapę";
        if (EditsAfterPlace(held)) return "LPM stawia i otwiera ustawienia · Shift + LPM stawia kolejne · przeciągnij PPM, żeby przesunąć mapę · Esc odkłada element";
        if (held != null) return "LPM stawia · klik PPM usuwa · przeciągnij PPM, żeby przesunąć mapę · Esc odkłada element";
        return selected != null ? "Ustawienia zaznaczonego obiektu są w panelu po prawej · przeciągnij, żeby go przesunąć · Esc"
                                : "LPM zaznacza i przesuwa obiekt · klik PPM usuwa · przeciągnij PPM, żeby przesunąć mapę";
    }
}
