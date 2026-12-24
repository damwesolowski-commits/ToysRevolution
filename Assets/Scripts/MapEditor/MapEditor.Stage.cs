using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// EDYTOR MAP – sprawy całego etapu (punkt C11c):
///  - cele etapu (ile kawałków mapy, gwiazdek, czy jest tajemny kod, generał Tit, żołnierze) i lista uwag:
///    czego brakuje, co nie jest połączone, co stoi tam, gdzie stać nie może. Uwagi niczego nie blokują –
///    etap zawsze można zapisać i przetestować (decyzja Damiana); przycisk na pasku pokazuje ich liczbę;
///    na liście są też miejsca, gdzie teren automatyczny (droga, brzeg wody) nie ma kafelka o pasującym kształcie,
///  - ustawienia etapu: nazwa i miejsce, w którym gra zaczyna etap (kamera),
///  - zapis do miejsca w kampanii: kraina i etap (zwykły, tajny, supertajny). Pliki kampanii leżą w folderze gry,
///    więc ten zapis działa tylko przy uruchomieniu z Unity.
/// </summary>
public sealed partial class MapEditor
{
    private sealed class Note
    {
        public string text;
        public bool hasCell;
        public Vector2Int cell;
        public StageObject obj;
    }

    private sealed class GroupNote
    {
        public string family;
        public int group, controllers, targets;
        public StageObject firstController, firstTarget;
    }

    private readonly List<Note> notes = new List<Note>();
    private int goalSoldiers, goalTits, goalMapPieces, goalStars, goalCodes;
    private Hot notesHot;
    private int dlgSlotWorld, dlgSlotStage = 1;

    // ------------------------------------------------------------------
    //  Cele etapu i uwagi
    // ------------------------------------------------------------------

    private void AddNote(string text, StageObject o)
    {
        notes.Add(new Note { text = text, obj = o, hasCell = o != null, cell = o != null ? MapModel.CellOf(o.position) : Vector2Int.zero });
    }

    /// <summary>Liczy cele etapu i układa listę uwag (po każdej zmianie etapu).</summary>
    private void BuildNotes()
    {
        notes.Clear();
        goalSoldiers = goalTits = goalMapPieces = goalStars = goalCodes = 0;
        var general = new List<Note>();
        var groups = new Dictionary<string, GroupNote>();
        var groupOrder = new List<GroupNote>();

        foreach (var o in model.Data.objects)
        {
            var k = MapObjects.Of(o);
            var cell = MapModel.CellOf(o.position);
            string name = MapElements.NameOf(o.prefab);

            if (k.soldier) goalSoldiers++;
            if (k.generalTit) goalTits++;
            if (k.mapPiece) goalMapPieces++;
            if (k.star) goalStars++;
            if (k.secretCode) goalCodes++;

            if (!model.InBounds(cell)) AddNote(name + " stoi poza mapą.", o);
            else if (k.walker)
            {
                string bad = BadGround(cell);
                if (bad != null) AddNote(name + " " + bad + ".", o);
            }

            if (k.family != null)
            {
                int g = MapObjects.GroupOf(o, k);
                string key = k.family + "#" + g;
                GroupNote gn;
                if (!groups.TryGetValue(key, out gn))
                {
                    groups[key] = gn = new GroupNote { family = k.family, group = g };
                    groupOrder.Add(gn);
                }
                if (k.role == LinkRole.Controller) { gn.controllers++; if (gn.firstController == null) gn.firstController = o; }
                else { gn.targets++; if (gn.firstTarget == null) gn.firstTarget = o; }
            }

            Vector2Int min, max;
            if (k.guard && GuardCells(o, out min, out max) && (cell.x < min.x || cell.x > max.x || cell.y < min.y || cell.y > max.y))
                AddNote("Strażnik stoi poza swoim polem pilnowania.", o);
            if (k.timedComponent != null && ReadCycle(o, k).Count == 0) AddNote("Klocek czasowy nie ma kroków cyklu.", o);
            if (k.secretComponent != null && ReadSecret(o, k).Count == 0) AddNote("Niespodzianka nie zmienia żadnego kafelka.", o);
            if (k.content != null && MapObjects.OptionIndex(o, k.content) == 0)
                AddNote(k.box ? "Pudełko jest puste." : "Przycisk na przedmiot nie ma wymaganego przedmiotu.", o);
        }

        foreach (var h in model.Data.hidden)
        {
            var k = MapObjects.Of(h.prefab);
            if (k.mapPiece) goalMapPieces++;
            if (k.star) goalStars++;
            if (k.secretCode) goalCodes++;
        }

        // grupy bez drugiej strony: jedna uwaga na grupę, „Pokaż” prowadzi do pierwszego obiektu
        foreach (var gn in groupOrder)
        {
            var first = gn.firstController ?? gn.firstTarget;
            var k = MapObjects.Of(first);
            if (k.targetsName == null)
            {
                if (gn.controllers < 2) AddNote(MapElements.NameOf(first.prefab) + ", grupa " + gn.group + ": teleport nie ma pary.", first);
            }
            else if (gn.targets == 0)
            {
                AddNote(MapElements.NameOf(first.prefab) + ", grupa " + gn.group + ": " + LowerFirst(k.missingText), first);
            }
            else if (gn.controllers == 0)
            {
                var tk = MapObjects.Of(gn.firstTarget);
                string count = gn.targets > 1 ? " (" + gn.targets + " szt.)" : "";
                string what = gn.group == 0 ? ": bez grupy – " + LowerFirst(tk.missingText) : ", grupa " + gn.group + ": " + LowerFirst(tk.missingText);
                AddNote(MapElements.NameOf(gn.firstTarget.prefab) + count + what, gn.firstTarget);
            }
        }

        // braki dotyczące całego etapu – na początku listy
        if (goalSoldiers == 0) general.Add(new Note { text = "Na mapie nie ma żadnego żołnierza." });
        if (goalTits == 0) general.Add(new Note { text = "Nie ma generała Tita – nie będzie komu oddać kawałków mapy." });
        if (goalMapPieces == 0) general.Add(new Note { text = "Nie ma kawałka mapy – etapu nie da się ukończyć." });
        if (goalTits > 1) general.Add(new Note { text = "Na mapie jest więcej niż jeden generał Tit." });
        if (goalCodes > 1) general.Add(new Note { text = "Na mapie jest więcej niż jeden tajemny kod." });
        notes.InsertRange(0, general);

        // tereny automatyczne: miejsca, dla których w zestawie nie ma kafelka o pasującym kształcie
        // (edytor położył tam najbliższy – grafikę trzeba dorysować)
        foreach (var t in MapTerrains.All)
        {
            if (t.ShapeCount == 0) continue;
            Vector2Int first;
            int shape;
            int n = t.CountMissing(model, out first, out shape);
            if (n == 0) continue;
            notes.Add(new Note
            {
                text = t.height
                    ? t.name + ": w " + Plural(n, "miejscu", "miejscach", "miejscach") + " wzniesienie jest węższe niż 2 pola albo skarpa nie ma pasującego kafelka."
                    : t.name + ": w " + Plural(n, "miejscu", "miejscach", "miejscach") + " brakuje pasującego kafelka (np. " + MapTerrain.Describe(shape) + ").",
                hasCell = true,
                cell = first
            });
        }
    }

    private static string LowerFirst(string s)
    {
        return string.IsNullOrEmpty(s) ? "" : char.ToLowerInvariant(s[0]) + s.Substring(1);
    }

    /// <summary>Dlaczego jednostka nie powinna stać na tym polu (null = pole w porządku).</summary>
    private string BadGround(Vector2Int c)
    {
        if (model.GetTile(MapElements.Hard, c) != null || model.GetTile(MapElements.Soft, c) != null ||
            model.GetTile(MapElements.HardHidden, c) != null || model.GetTile(MapElements.SoftHidden, c) != null)
            return "stoi na przeszkodzie";

        bool bridge = model.GetTile(MapElements.Bridges, c) != null;
        if (!bridge)
        {
            var objs = model.ObjectsAt(c);
            for (int i = 0; i < objs.Count && !bridge; i++)
            {
                var e = MapElements.Find(objs[i].prefab);
                bridge = e != null && e.parent == MapElements.Bridges;
            }
        }
        if (model.GetTile(MapElements.Deadly, c) != null) return bridge ? null : "stoi na polu, które zabija";
        if (bridge || model.GetTile(MapElements.Ground, c) != null || model.GetTile(MapElements.Slippery, c) != null ||
            model.GetTile(MapElements.BuildFields, c) != null) return null;
        return "stoi na pustym polu";
    }

    /// <summary>Przycisk na pasku: żółty z liczbą uwag albo zwykły „Cele etapu”.</summary>
    private void RefreshNotes()
    {
        BuildNotes();
        if (notesHot == null) return;
        bool warn = notes.Count > 0;
        notesHot.normal = warn ? HudUi.HpYellow : HudUi.Cream;
        notesHot.hover = warn ? Lighter(HudUi.HpYellow) : Color.white;
        if (notesHot.label != null) notesHot.label.text = warn ? Plural(notes.Count, "uwaga", "uwagi", "uwag") : "Cele etapu";
        notesHot.tip = warn ? "Cele etapu i lista uwag – czego brakuje albo co nie jest połączone" : "Cele etapu – nie mam uwag do tego etapu";
        Paint(notesHot);
    }

    private void OpenNotesDialog()
    {
        dlgPage = 0;
        ShowDialog(BuildNotesDialog);
    }

    private void GoalBox(Transform parent, float x, float y, float w, string caption, string value, bool bad)
    {
        Image fill;
        var box = HudUi.BorderBox("Goal", parent, bad ? HudUi.Hex(0xf6b6ae) : HudUi.Cream, HudUi.Ink, 3, 12, out fill);
        HudUi.Place(box, x, y, w, 64f);
        var c = HudUi.Label("Caption", box.transform, caption, 13, HudUi.LabelBrown, TextAnchor.MiddleCenter);
        HudUi.Place(c.rectTransform, 4f, 6f, w - 8f, 18f);
        var v = HudUi.Label("Value", box.transform, value, 22, HudUi.Ink, TextAnchor.MiddleCenter);
        HudUi.Place(v.rectTransform, 4f, 26f, w - 8f, 30f);
    }

    private void BuildNotesDialog()
    {
        const int perPage = 7;
        int pages = Mathf.Max(1, (notes.Count + perPage - 1) / perPage);
        dlgPage = Mathf.Clamp(dlgPage, 0, pages - 1);
        int first = dlgPage * perPage, last = Mathf.Min(notes.Count, first + perPage);

        const float W = 900f;
        float inner = W - 66f;
        float H = 88f + 76f + 44f + Mathf.Max(1, last - first) * 50f + 40f + 86f;
        var c = DialogBox("Etap: cele i uwagi", W, H);
        dialogEnter = CloseDialog;

        float bw = Mathf.Floor((inner - 4f * 8f) / 5f);
        float y = 84f;
        GoalBox(c, 28f, y, bw, "Żołnierze", goalSoldiers.ToString(), goalSoldiers == 0);
        GoalBox(c, 28f + (bw + 8f), y, bw, "Generał Tit", goalTits == 1 ? "jest" : goalTits == 0 ? "brak" : goalTits.ToString(), goalTits != 1);
        GoalBox(c, 28f + 2f * (bw + 8f), y, bw, "Kawałki mapy", goalMapPieces.ToString(), goalMapPieces == 0);
        GoalBox(c, 28f + 3f * (bw + 8f), y, bw, "Gwiazdki", goalStars.ToString(), false);
        GoalBox(c, 28f + 4f * (bw + 8f), y, bw, "Tajemny kod", goalCodes == 0 ? "nie ma" : goalCodes == 1 ? "jest" : goalCodes.ToString(), goalCodes > 1);

        y += 76f;
        var head = HudUi.Label("Head", c, notes.Count == 0 ? "Uwagi" : "Uwagi (" + notes.Count + ")", 20, HudUi.Ink);
        HudUi.Place(head.rectTransform, 28f, y, 300f, 36f);
        y += 44f;

        if (notes.Count == 0)
            Paragraph(c, "Nie mam uwag do tego etapu. Żeby go ukończyć, gracz musi dostarczyć generałowi Titowi wszystkie kawałki mapy.",
                      28f, y + 4f, inner, 44f, 16, HudUi.Ink);

        for (int i = first; i < last; i++)
        {
            var note = notes[i];
            Image fill;
            var row = HudUi.BorderBox("Row", c, HudUi.Cream, HudUi.InkA(0.35f), 2, 10, out fill);
            HudUi.Place(row, 28f, y, inner, 44f);
            float tw = inner - 24f - (note.hasCell ? 122f : 0f);
            var t = HudUi.Label("Text", row.transform, "", 16, HudUi.Ink);
            HudUi.Place(t.rectTransform, 14f, 0f, tw, 44f);
            FitText(t, note.text, tw);
            if (note.hasCell)
                Button("Show", c, 28f + inner - 116f, y + 4f, 110f, 36f, "Pokaż", 15, HudUi.Panel, HudUi.Ink, () => ShowNote(note), null, 10,
                       "Przenosi widok do tego miejsca i zaznacza obiekt");
            y += 50f;
        }

        float by = H - 10f - 24f - 52f;
        Paragraph(c, "Uwagi niczego nie blokują – etap zawsze można zapisać i przetestować.", 28f, by - 36f, inner, 24f, 14, HudUi.LabelBrown);
        if (pages > 1)
        {
            DialogButton(c, 28f, by, 60f, "<", 0, () => { dlgPage--; dialogDirty = true; });
            var pt = HudUi.Label("Page", c, (dlgPage + 1) + " / " + pages, 17, HudUi.Ink, TextAnchor.MiddleCenter);
            HudUi.Place(pt.rectTransform, 92f, by, 80f, 52f);
            DialogButton(c, 176f, by, 60f, ">", 0, () => { dlgPage++; dialogDirty = true; });
        }
        DialogButton(c, W - 10f - 28f - 190f, by, 190f, "Zamknij", 1, CloseDialog);
    }

    private void ShowNote(Note note)
    {
        CloseDialog();
        if (held != null) Hold(null);
        if (mode != Mode.None) ExitMode();
        SetView(MapModel.CellCenter(note.cell), Mathf.Min(zoom, 9f));
        if (note.obj != null && model.Data.objects.Contains(note.obj)) Select(note.obj);
    }

    // ------------------------------------------------------------------
    //  Ustawienia etapu: nazwa i początek kamery
    // ------------------------------------------------------------------

    private void OpenStageDialog()
    {
        ShowDialog(BuildStageDialog);
    }

    private void BuildStageDialog()
    {
        var d = model.Data;
        const float W = 790f, H = 480f;
        var c = DialogBox("Ustawienia etapu", W, H);
        const float lx = 28f, fx = 230f, fw = W - 10f - 28f - fx;
        dialogEnter = CloseDialog;

        float y = 88f;
        RowLabel(c, "Nazwa etapu", lx, y);
        TextField(c, "stage-name", fx, y, fw, 44f, d.name ?? "", false, 40, v => { model.Data.name = v; model.Touch(); });
        y += 62f;

        // Kraina (22.12.2026, prośba Damiana): zmienia paletę – kafelki i ozdoby tej krainy; mapa zostaje bez zmian.
        RowLabel(c, "Kraina", lx, y);
        int worlds = MapElements.WorldCount;
        int cur = Mathf.Clamp(d.world, 0, worlds - 1);
        const float ww = 300f;
        Button("WorldPrev", c, fx, y, 44f, 44f, null, 16, HudUi.Cream, HudUi.Ink, () => SetWorld((cur + worlds - 1) % worlds), "left");
        Image worldFill;
        var worldBox = HudUi.BorderBox("World", c, Color.white, HudUi.Ink, 3, 12, out worldFill);
        HudUi.Place(worldBox, fx + 50f, y, ww - 100f, 44f);
        var worldText = HudUi.Label("Text", worldBox.transform, (cur + 1) + ". " + MapElements.WorldName(cur), 20, HudUi.Ink, TextAnchor.MiddleCenter);
        HudUi.Stretch(worldText.rectTransform);
        Button("WorldNext", c, fx + ww - 44f, y, 44f, 44f, null, 16, HudUi.Cream, HudUi.Ink, () => SetWorld((cur + 1) % worlds), "right");
        var size = HudUi.Label("Size", c, "Rozmiar: " + SizeName(model.Size), 18, HudUi.LabelBrown);
        HudUi.Place(size.rectTransform, fx + ww + 16f, y, fw - ww - 16f, 44f);
        y += 50f;
        Paragraph(c, "Kraina decyduje, co jest w palecie (podłoże, drogi, woda, ozdoby). To, co już leży na mapie, zostaje.",
                  fx, y, fw, 40f, 15, HudUi.LabelBrown);
        y += 44f;

        bool manual = d.hasCamera && !d.cameraAuto;
        RowLabel(c, "Początek kamery", lx, y);
        float cw = Mathf.Floor((fw - 8f) / 2f);
        Chip(c, fx, y, cw, 44f, "Pierwszy żołnierz", !manual, () =>
        {
            model.Data.cameraAuto = true;
            UpdateAutoCamera(model.Data);
            model.Touch();
            dialogDirty = true;
        });
        Chip(c, fx + cw + 8f, y, cw, 44f, "Tam, gdzie teraz patrzę", manual, SetCameraHere);
        y += 56f;

        string info;
        if (manual)
        {
            var cell = MapModel.CellOf(d.cameraPosition);
            info = "Gra zacznie etap nad polem " + (cell.x - model.Origin.x + 1) + ", " + (model.Origin.y + model.Size.y - cell.y) +
                   ". Żeby wybrać inne miejsce, ustaw widok edytora tam, gdzie ma zacząć gracz, i kliknij „Tam, gdzie teraz patrzę” jeszcze raz.";
        }
        else info = "Gra zacznie etap nad pierwszym żołnierzem, a gdy żołnierzy nie ma – nad środkiem mapy. Miejsce jest wyliczane przy każdym zapisie.";
        Paragraph(c, info, fx, y, fw, 70f, 15, HudUi.LabelBrown);

        DialogButton(c, W - 10f - 28f - 190f, H - 10f - 26f - 52f, 190f, "Gotowe", 1, CloseDialog);
    }

    /// <summary>Zmiana krainy etapu odświeża zasoby i paletę.</summary>
    private void SetWorld(int world)
    {
        if (model.Data.world == world) return;
        model.Data.world = world;
        MapElements.FitToWorld(model.Data);
        RefreshWorldAssets();
        model.Touch();
        dialogDirty = true;
        Toast("Kraina: " + MapElements.WorldName(world) + " – paleta pokazuje elementy tej krainy.");
    }

    private void RefreshWorldAssets()
    {
        MapObjects.SetWorld(model.Data.world);
        view?.Rebuild();
    }

    /// <summary>Początek kamery w grze = obecny widok edytora (przybliżenie w zakresie, na jaki pozwala gra).</summary>
    private void SetCameraHere()
    {
        float min = 3f, max = 8f;
        foreach (var cc in index.All<CameraController>())
        {
            min = cc.minZoom;
            max = cc.maxZoom;
            break;
        }
        var d = model.Data;
        d.hasCamera = true;
        d.cameraAuto = false;
        d.cameraPosition = cam.transform.position;
        d.cameraZoom = Mathf.Clamp(zoom, min, Mathf.Max(min, max));
        model.Touch();
        dialogDirty = true;
    }

    // ------------------------------------------------------------------
    //  Zapis do miejsca w kampanii
    // ------------------------------------------------------------------

    private static bool SlotExists(int world, int stage)
    {
        var w = CampaignData.Worlds[world];
        if (stage == CampaignData.SecretStage) return w.hasSecretStage;
        if (stage == CampaignData.SuperSecretStage) return w.hasSuperSecretStage;
        return stage >= 1 && stage <= w.stages;
    }

    private void OpenCampaignDialog()
    {
        int worlds = CampaignData.Worlds.Length;
        dlgSlotWorld = Mathf.Clamp(model.Data.world, 0, worlds - 1);
        dlgSlotStage = 0;

        // etap otwarty z kampanii: jego własne miejsce; inaczej pierwsze wolne miejsce krainy
        string current = model.FileRef ?? "";
        for (int w = 0; w < worlds && dlgSlotStage == 0; w++)
            foreach (int s in SlotsOf(w))
                if (StageFiles.CampaignRef(w, s) == current) { dlgSlotWorld = w; dlgSlotStage = s; break; }
        if (dlgSlotStage == 0)
        {
            foreach (int s in SlotsOf(dlgSlotWorld))
                if (!StageFiles.Exists(StageFiles.CampaignRef(dlgSlotWorld, s))) { dlgSlotStage = s; break; }
            if (dlgSlotStage == 0) dlgSlotStage = 1;
        }
        dlgOverwrite = false;
        dlgStatus = null;
        ShowDialog(BuildCampaignDialog);
    }

    private static List<int> SlotsOf(int world)
    {
        var list = new List<int>();
        var w = CampaignData.Worlds[world];
        for (int s = 1; s <= w.stages; s++) list.Add(s);
        if (w.hasSecretStage) list.Add(CampaignData.SecretStage);
        if (w.hasSuperSecretStage) list.Add(CampaignData.SuperSecretStage);
        return list;
    }

    private static string SlotName(int stage)
    {
        return stage == CampaignData.SecretStage ? "Tajny" : stage == CampaignData.SuperSecretStage ? "Supertajny" : "Etap " + stage;
    }

    private void SetSlot(int world, int stage)
    {
        int worlds = CampaignData.Worlds.Length;
        dlgSlotWorld = (world + worlds) % worlds;
        dlgSlotStage = SlotExists(dlgSlotWorld, stage) ? stage : 1;
        dlgOverwrite = false;
        dlgStatus = null;
        dialogDirty = true;
    }

    private void BuildCampaignDialog()
    {
        const float W = 790f, H = 440f;
        var c = DialogBox("Zapisz w kampanii", W, H);
        const float lx = 28f, fx = 230f, fw = W - 10f - 28f - fx;

        float y = 88f;
        RowLabel(c, "Kraina", lx, y);
        Button("Prev", c, fx, y, 44f, 44f, null, 16, HudUi.Cream, HudUi.Ink, () => SetSlot(dlgSlotWorld - 1, dlgSlotStage), "left");
        Image worldFill;
        var worldBox = HudUi.BorderBox("World", c, Color.white, HudUi.Ink, 3, 12, out worldFill);
        HudUi.Place(worldBox, fx + 50f, y, fw - 100f, 44f);
        var worldText = HudUi.Label("Text", worldBox.transform, "", 19, HudUi.Ink, TextAnchor.MiddleCenter);
        HudUi.Stretch(worldText.rectTransform, 6f, 0f, 6f, 0f);
        FitText(worldText, (dlgSlotWorld + 1) + ". " + CampaignData.Worlds[dlgSlotWorld].name, fw - 116f);
        Button("Next", c, fx + fw - 44f, y, 44f, 44f, null, 16, HudUi.Cream, HudUi.Ink, () => SetSlot(dlgSlotWorld + 1, dlgSlotStage), "right");
        y += 62f;

        RowLabel(c, "Miejsce", lx, y);
        var slots = SlotsOf(dlgSlotWorld);
        float cw = Mathf.Floor((fw - (slots.Count - 1) * 6f) / Mathf.Max(1, slots.Count));
        for (int i = 0; i < slots.Count; i++)
        {
            int s = slots[i];
            Chip(c, fx + i * (cw + 6f), y, cw, 44f, SlotName(s), s == dlgSlotStage, () => SetSlot(dlgSlotWorld, s), 14);
        }
        y += 62f;

        string target = StageFiles.CampaignRef(dlgSlotWorld, dlgSlotStage);
        string path = StageFiles.PathOf(target);
        bool exists = StageFiles.Exists(target);
        bool own = target == model.FileRef;
        string title = CampaignData.StageTitle(dlgSlotWorld, dlgSlotStage);
        string status;
        bool red = false;
        if (!Application.isEditor)
        {
            status = "Zapis do kampanii działa tylko wtedy, gdy gra jest uruchomiona z Unity – pliki etapów kampanii są częścią projektu gry.";
            red = true;
        }
        else if (own) status = "„" + title + "” to miejsce, z którego ten etap został otwarty. Zapis je zaktualizuje.";
        else if (exists)
        {
            string name;
            Vector2Int size;
            ReadHeader(path, out name, out size);
            status = "W miejscu „" + title + "” jest już etap" + (string.IsNullOrEmpty(name) ? "" : " „" + name + "”") + ". Zapis go zastąpi.";
            red = true;
        }
        else status = "Miejsce „" + title + "” jest wolne. Po zapisie etap uruchomi się z menu kampanii.";
        if (dlgStatus != null && dlgStatusError) { status = dlgStatus; red = true; }
        Paragraph(c, status, lx, y, W - 66f, 76f, 15, red ? HudUi.HpRed : HudUi.LabelBrown);

        float by = H - 10f - 26f - 52f;
        DialogButton(c, lx, by, 200f, Application.isEditor ? "Anuluj" : "Zamknij", 0, CloseDialog);
        if (Application.isEditor)
        {
            bool replace = exists && !own;
            DialogButton(c, W - 10f - 28f - 240f, by, 240f, replace ? "Zastąp etap" : "Zapisz", replace ? 3 : 1, SaveToCampaign);
            dialogEnter = SaveToCampaign;
        }
    }

    private void SaveToCampaign()
    {
        if (!Application.isEditor || !SlotExists(dlgSlotWorld, dlgSlotStage)) return;
        string target = StageFiles.CampaignRef(dlgSlotWorld, dlgSlotStage);
        var d = model.Data;
        int oldWorld = d.world, oldStage = d.stage;
        d.world = dlgSlotWorld;
        d.stage = dlgSlotStage;
        dlgStatus = null;
        if (!SaveTo(target))
        {
            d.world = oldWorld;
            d.stage = oldStage;
            dlgStatus = "Nie udało się zapisać pliku etapu – szczegóły są w oknie Console.";
            dlgStatusError = true;
            dialogDirty = true;
            return;
        }
        if (oldWorld != d.world) RefreshWorldAssets();
        CloseDialog();
        Toast("Zapisano w kampanii: " + CampaignData.StageTitle(dlgSlotWorld, dlgSlotStage) + ".");
    }
}
