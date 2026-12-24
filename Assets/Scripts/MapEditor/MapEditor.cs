using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// EDYTOR MAP W GRZE (punkty C11a–C11c). Działa w scenie „Stage”, tej samej, w której gra wczytuje etapy z plików:
/// zamiast uruchamiać etap, wyłącza obiekty gry (logikę, trasy, panel) i zostawia samą mapę, kamerę i światło.
/// Dzięki temu mapa w edytorze jest rysowana dokładnie tymi samymi kafelkami i obrazkami co w grze.
///
/// Podział na pliki:
///  - MapEditor.cs          – start, kamera, skróty, pliki etapów, test,
///  - MapEditor.Tools.cs    – pędzel, gumka, prostokąt, zaznaczanie i przesuwanie obiektów,
///  - MapEditor.Ui.cs       – pasek u góry, prawy panel z paletą, podpowiedzi,
///  - MapEditor.Dialogs.cs  – menu „Plik” i okna (nowa mapa, otwórz, zapisz jako, rozmiar mapy),
///  - MapEditor.Objects.cs  – ustawienia zaznaczonego obiektu, łączenie w grupy, trasy, pola pilnowania, ukryte przedmioty,
///  - MapEditor.Stage.cs    – cele etapu i uwagi, ustawienia etapu (nazwa, początek kamery), zapis do miejsca w kampanii.
/// Dane etapu i „Cofnij” trzyma MapModel, rysowaniem mapy zajmuje się MapEditorView, a o tym, co da się ustawić
/// w którym obiekcie, wie MapObjects.
/// </summary>
[UndoIgnore]
[DefaultExecutionOrder(900)]   // po panelu gry (który w edytorze tylko przywraca kamerze cały ekran)
public sealed partial class MapEditor : MonoBehaviour
{
    public const string LastRefKey = "TR_EditorLastRef";
    public const int MinMapSize = 10;
    public const int MaxMapSize = 100;

    private const float RefHeight = 1080f;
    private const float PanelW = GameHud.PanelWidth;
    private const float ContentW = GameHud.PanelContentWidth;
    private const float MinZoom = 3f;
    private const float EdgeSize = 10f;

    public static MapEditor Instance { get; private set; }

    private StageBuilder.SceneIndex index;
    private Camera cam;
    private StageCatalog catalog;
    private MapModel model;
    private MapEditorView view;
    private bool ready;
    private bool leaving;
    private float zoom = 8f;
    private float edgeSince = -1f;

    // ------------------------------------------------------------------
    //  Start
    // ------------------------------------------------------------------

    /// <summary>
    /// Woła StageLoader w swoim Awake (zanim obudzi się cokolwiek innego w scenie), gdy scena ma być edytorem.
    /// Obiekty gry zostają wyłączone, zanim ich skrypty ruszą; zostaje mapa (kafelki), kamera i światło.
    /// </summary>
    public static void Boot(StageLoader loader)
    {
        var idx = StageBuilder.SceneIndex.Build(loader.gameObject.scene);
        foreach (var root in idx.roots)
        {
            if (root == null || root == loader.transform) continue;

            bool keep = root.GetComponentInChildren<Camera>(true) != null || root.GetComponentInChildren<Grid>(true) != null;
            if (keep)
            {
                // kamera i mapa zostają, ale bez skryptów gry (sterowanie kamerą ma edytor) i bez fizyki kafelków
                foreach (var mb in root.GetComponentsInChildren<MonoBehaviour>(true))
                    if (mb != null && StageCodec.IsUserType(mb.GetType())) mb.enabled = false;
                foreach (var col in root.GetComponentsInChildren<Collider2D>(true)) col.enabled = false;
                continue;
            }
            if (IsGameObject(root)) root.gameObject.SetActive(false);
        }

        var go = new GameObject("MapEditor");
        go.transform.SetParent(loader.transform, false);
        var ed = go.AddComponent<MapEditor>();
        ed.index = idx;
    }

    /// <summary>Obiekt z logiką gry (skrypty gry, siatka tras) albo z własnym interfejsem – w edytorze niepotrzebny.</summary>
    private static bool IsGameObject(Transform root)
    {
        foreach (var mb in root.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (mb == null) continue;
            if (mb is AstarPath || StageCodec.IsUserType(mb.GetType())) return true;
        }
        return root.GetComponentInChildren<Canvas>(true) != null;
    }

    private void Awake() { Instance = this; }

    private void Start()
    {
        try { Init(); }
        catch (Exception ex)
        {
            Debug.LogException(ex);
            Fatal("Edytor map nie uruchomił się – szczegóły są w oknie Console.");
        }
    }

    private void Init()
    {
        Time.timeScale = 1f;
        if (index == null) index = StageBuilder.SceneIndex.Build(gameObject.scene);

        foreach (var c in index.All<Camera>())
        {
            if (cam == null) cam = c;
            if (c.CompareTag("MainCamera")) { cam = c; break; }
        }
        if (cam == null) { Fatal("W scenie „Stage” nie ma kamery – edytor map nie może się uruchomić."); return; }

        catalog = StageCatalog.Instance;
        if (catalog == null)
        {
            Fatal("Brak katalogu zasobów etapów. W Unity wybierz: Toys Revolution → Etap z pliku → Odśwież katalog zasobów.");
            return;
        }
        MapElements.Build(catalog);
        MapObjects.Build(catalog);
        view = new MapEditorView(index, cam, catalog, transform);
        MapTerrains.Recognize(view.SpriteOfTile, MapElements.All);

        // etap: ten sprzed testu, ostatnio otwarty plik albo nowa mapa
        bool fresh = false;
        var m = MapEditorSession.Model;
        if (m == null)
        {
            string last = PlayerPrefs.GetString(LastRefKey, "");
            if (!string.IsNullOrEmpty(last) && StageFiles.Exists(last))
            {
                string error;
                var data = StageFiles.Load(last, out error);
                if (data != null) m = new MapModel(data, last);
                else Debug.LogWarning("[Edytor] " + error);
            }
        }
        if (m == null)
        {
            m = new MapModel(NewStageData("Nowy etap", 0, 40, 40), null);
            fresh = true;
        }

        RestoreSession();
        model = m;
        MapEditorSession.Model = m;
        MapElements.FitToWorld(m.Data);
        MapObjects.SetWorld(m.Data.world);
        view.Bind(m);

        BuildUi();
        if (MapEditorSession.HasView) SetView(MapEditorSession.ViewPosition, MapEditorSession.ViewZoom);
        else FrameStage();
        ready = true;
        alive = true;
        RefreshAll();

        if (view.MissingCount > 0) ToastMissing();
        if (fresh) OpenNewMapDialog();
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (ready) SaveSession();
        if (view != null) view.Dispose();
    }

    private void OnApplicationFocus(bool focus)
    {
        if (!focus && ready) EndStroke(false);
    }

    private void RestoreSession()
    {
        Tool t;
        if (!string.IsNullOrEmpty(MapEditorSession.Tool) && Enum.TryParse(MapEditorSession.Tool, out t)) tool = t;
        held = MapElements.Find(MapEditorSession.ElementKey);
        category = MapEditorSession.Category;
        if (held != null) category = held.category;
        if (string.IsNullOrEmpty(category) || !MapElements.Categories.Contains(category))
            category = MapElements.Categories.Count > 0 ? MapElements.Categories[0] : "";
    }

    private void SaveSession()
    {
        if (cam != null)
        {
            MapEditorSession.HasView = true;
            MapEditorSession.ViewPosition = cam.transform.position;
            MapEditorSession.ViewZoom = zoom;
        }
        MapEditorSession.Tool = tool.ToString();
        MapEditorSession.Category = category;
        MapEditorSession.ElementKey = held != null ? held.Id : null;
    }

    // ------------------------------------------------------------------
    //  Pętla
    // ------------------------------------------------------------------

    private void Update()
    {
        if (fatal) { UpdateFatal(); return; }
        // Start (Init) zawsze poprzedza Update: brak „alive” bez błędu startu = skrypty przeładowane w trakcie Play
        if (!alive) { RecoverAfterReload(); return; }
        if (!ready || leaving) return;

        ApplyCameraRect();
        if (Screen.width != builtWidth || Screen.height != builtHeight) BuildUi();

        Vector2 mouse = Input.mousePosition;

        if (dialogBuilder != null)
        {
            view.HideTools();
            UpdateDialog(mouse);
            EndFrame(mouse, true);
            return;
        }
        if (popupRoot != null)
        {
            view.HideTools();
            UpdatePopup(mouse);
            EndFrame(mouse, true);
            return;
        }

        if (mode != Mode.None && selected == null) { mode = Mode.None; dragPoint = -1; }
        if (!UpdateTyping()) HandleShortcuts();   // gdy w panelu wpisywana jest liczba, klawiatura należy do niej
        if (leaving) return;
        if (dialogBuilder != null || popupRoot != null) { EndFrame(mouse, true); return; }

        UpdatePointer(mouse);
        if (leaving) return;
        UpdateCameraMotion(mouse);
        UpdateMapCursor(mouse);
        EndFrame(mouse, false);
    }

    private void LateUpdate()
    {
        if (!ready || leaving || !alive) return;
        ApplyCameraRect();   // panel gry (jeśli istnieje) co klatkę oddaje kamerze cały ekran – edytor ma ostatnie słowo
        view.UpdateBorder();
        view.UpdateMarks();
        view.UpdateHighlight();
        CheckTileSelection();
        UpdateTeleChain();
        UpdateTimePreview();
        view.SetSelection(selected != null || tileSelected,
                          selected != null ? MapModel.CellOf(selected.position) : tileSelected ? tileCell : Vector2Int.zero);
        SaveSession();
    }

    // ------------------------------------------------------------------
    //  Kamera
    // ------------------------------------------------------------------

    private static float UiScale { get { return Mathf.Max(0.05f, Screen.height / RefHeight); } }

    /// <summary>Szerokość obszaru mapy w pikselach ekranu (ekran bez prawego panelu) – tak samo jak w grze.</summary>
    private static float ViewPixels
    {
        get
        {
            float w = Mathf.Max(1, Screen.width);
            return w * Mathf.Clamp(1f - PanelW * UiScale / w, 0.3f, 1f);
        }
    }

    private void ApplyCameraRect()
    {
        if (cam == null || Screen.width <= 0 || Screen.height <= 0) return;
        float w = ViewPixels / Screen.width;
        var r = cam.rect;
        if (Mathf.Abs(r.width - w) > 0.0005f || Mathf.Abs(r.x) > 0.0005f || Mathf.Abs(r.y) > 0.0005f || Mathf.Abs(r.height - 1f) > 0.0005f)
            cam.rect = new Rect(0f, 0f, w, 1f);
    }

    private float UnitsPerPixel { get { return cam.orthographicSize * 2f / Mathf.Max(1, Screen.height); } }

    /// <summary>Połowa szerokości i wysokości tego, co widać na mapie (w polach).</summary>
    private Vector2 ViewHalf
    {
        get { return new Vector2(cam.orthographicSize * ViewPixels / Mathf.Max(1, Screen.height), cam.orthographicSize); }
    }

    /// <summary>Punkt mapy pod punktem ekranu (liczone samodzielnie – nie zależy od tego, kto ostatni ustawił kamerze obszar).</summary>
    private Vector2 ScreenToWorld(Vector2 screen)
    {
        float upp = UnitsPerPixel;
        Vector3 c = cam.transform.position;
        return new Vector2(c.x + (screen.x - ViewPixels * 0.5f) * upp, c.y + (screen.y - Screen.height * 0.5f) * upp);
    }

    private Vector2Int CellAt(Vector2 screen)
    {
        Vector2 w = ScreenToWorld(screen);
        return new Vector2Int(Mathf.FloorToInt(w.x), Mathf.FloorToInt(w.y));
    }

    /// <summary>Największe oddalenie: cała mapa na ekranie z małym zapasem.</summary>
    private float MaxZoom
    {
        get
        {
            var s = model.Size;
            float aspect = Mathf.Max(0.2f, ViewPixels / Mathf.Max(1, Screen.height));
            return Mathf.Max(8f, Mathf.Max(s.y * 0.5f, s.x * 0.5f / aspect) + 3f);
        }
    }

    private void SetView(Vector2 center, float z)
    {
        zoom = Mathf.Clamp(z, MinZoom, MaxZoom);
        cam.orthographicSize = zoom;
        const float margin = 2f;
        var o = model.Origin;
        var s = model.Size;
        float x = Mathf.Clamp(center.x, o.x - margin, o.x + s.x + margin);
        float y = Mathf.Clamp(center.y, o.y - margin, o.y + s.y + margin);
        cam.transform.position = new Vector3(x, y, cam.transform.position.z);
    }

    private void MoveView(Vector2 delta)
    {
        SetView((Vector2)cam.transform.position + delta, zoom);
    }

    /// <summary>Przybliżenie / oddalenie tak, żeby punkt pod kursorem został pod kursorem.</summary>
    private void ZoomAt(Vector2 screen, float factor)
    {
        Vector2 before = ScreenToWorld(screen);
        zoom = Mathf.Clamp(zoom * factor, MinZoom, MaxZoom);
        cam.orthographicSize = zoom;
        Vector2 after = ScreenToWorld(screen);
        SetView((Vector2)cam.transform.position + (before - after), zoom);
    }

    /// <summary>Widok po otwarciu etapu: tam, gdzie zaczyna kamera gry, a w nowej mapie – środek.</summary>
    private void FrameStage()
    {
        var d = model.Data;
        Vector2 center = new Vector2(d.origin.x + d.size.x * 0.5f, d.origin.y + d.size.y * 0.5f);
        if (d.hasCamera && !d.cameraAuto) SetView(d.cameraPosition, Mathf.Max(8f, d.cameraZoom));
        else
        {
            Vector2 soldier;
            if (FirstSoldier(d, out soldier)) SetView(soldier, 8f);
            else SetView(center, Mathf.Clamp(MaxZoom - 3f, 6f, 13f));
        }
    }

    private void UpdateCameraMotion(Vector2 mouse)
    {
        if (!Application.isFocused) { edgeSince = -1f; return; }
        float dt = Time.unscaledDeltaTime;
        bool ctrl = CtrlHeld || typeId != null;   // przy wpisywaniu liczby litery i cyfry nie ruszają mapy

        // klawisze
        Vector2 dir = Vector2.zero;
        if (!ctrl)
        {
            if (Input.GetKey(KeyCode.LeftArrow) || Input.GetKey(KeyCode.A)) dir.x -= 1f;
            if (Input.GetKey(KeyCode.RightArrow) || Input.GetKey(KeyCode.D)) dir.x += 1f;
            if (Input.GetKey(KeyCode.DownArrow) || Input.GetKey(KeyCode.S)) dir.y -= 1f;
            if (Input.GetKey(KeyCode.UpArrow) || Input.GetKey(KeyCode.W)) dir.y += 1f;
        }
        Vector2 move = dir.sqrMagnitude > 0f ? dir.normalized * (zoom * 1.8f) : Vector2.zero;

        // krawędzie ekranu – jak w grze. Strefa ma szerokość zależną od wielkości okna (w oknie Game w Unity obraz bywa
        // pomniejszony i 10 pikseli gry to wtedy 2–3 piksele ekranu), a kursor może też wyjechać kawałek poza okno –
        // inaczej w Unity trzeba by trafić dokładnie w wąski pasek. Dalej od okna mapa stoi (praca w innych panelach Unity).
        float zone = Mathf.Max(EdgeSize, Screen.height * 0.03f);
        float beyond = Screen.height * 0.10f;
        bool inside = mouse.x >= -beyond && mouse.y >= -beyond && mouse.x <= Screen.width + beyond && mouse.y <= Screen.height + beyond;
        bool allowed = inside && stroke != Stroke.Pan && stroke != Stroke.Minimap && stroke != Stroke.Scroll;
        Vector2 edge = Vector2.zero;
        if (allowed)
        {
            if (mouse.x <= zone) edge.x -= 1f; else if (mouse.x >= Screen.width - zone) edge.x += 1f;
            if (mouse.y <= zone) edge.y -= 1f; else if (mouse.y >= Screen.height - zone) edge.y += 1f;
        }
        if (edge.sqrMagnitude > 0f)
        {
            if (edgeSince < 0f) edgeSince = Time.unscaledTime;
            if (stroke != Stroke.None || Time.unscaledTime - edgeSince >= 0.25f) move += edge * (zoom * 1.5f);
        }
        else edgeSince = -1f;

        if (move.sqrMagnitude > 0f) MoveView(move * dt);

        // przybliżanie klawiszami + / −
        if (!ctrl)
        {
            Vector2 mid = new Vector2(ViewPixels * 0.5f, Screen.height * 0.5f);
            if (Input.GetKey(KeyCode.Equals) || Input.GetKey(KeyCode.KeypadPlus)) ZoomAt(mid, Mathf.Exp(-1.4f * dt));
            if (Input.GetKey(KeyCode.Minus) || Input.GetKey(KeyCode.KeypadMinus)) ZoomAt(mid, Mathf.Exp(1.4f * dt));
        }
    }

    // ------------------------------------------------------------------
    //  Skróty
    // ------------------------------------------------------------------

    private static bool CtrlHeld
    {
        get
        {
            return Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl) ||
                   Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand);
        }
    }

    private void HandleShortcuts()
    {
        if (CtrlHeld)
        {
            bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            if (Input.GetKeyDown(KeyCode.Z)) { if (shift) Redo(); else Undo(); }
            else if (Input.GetKeyDown(KeyCode.Y)) Redo();
            else if (Input.GetKeyDown(KeyCode.S)) Save();
            return;
        }

        if (Input.GetKeyDown(KeyCode.Escape)) { EscapeAction(); return; }
        if (mode != Mode.None && (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))) { ExitMode(); return; }
        if (Input.GetKeyDown(KeyCode.Tab)) { StartTest(); return; }
        if (Input.GetKeyDown(KeyCode.Delete) || Input.GetKeyDown(KeyCode.Backspace)) { DeleteSelected(); return; }
        if (Input.GetKeyDown(KeyCode.B)) SetTool(Tool.Brush);
        else if (Input.GetKeyDown(KeyCode.G)) SetTool(Tool.Eraser);
        else if (Input.GetKeyDown(KeyCode.R)) SetTool(Tool.Rect);
        else if (Input.GetKeyDown(KeyCode.V)) NextHighlight();
    }

    private void Undo()
    {
        EndStroke(false);
        if (!model.CanUndo) { Toast("Nie ma czego cofać."); return; }
        string label = model.UndoLabel;
        model.Undo();
        AfterHistory("Cofnięto", label);
    }

    private void Redo()
    {
        EndStroke(false);
        if (!model.CanRedo) { Toast("Nie ma czego ponawiać."); return; }
        string label = model.RedoLabel;
        model.Redo();
        AfterHistory("Ponowiono", label);
    }

    private void AfterHistory(string what, string label)
    {
        if (selected != null && !model.Data.objects.Contains(selected)) selected = null;
        if (selected == null) mode = Mode.None;
        dragPoint = -1;
        SetView(cam.transform.position, zoom);   // po cofnięciu zmiany rozmiaru widok ma zostać nad mapą
        Toast(string.IsNullOrEmpty(label) ? what + "." : what + ": " + label);
        RefreshAll();
    }

    // ------------------------------------------------------------------
    //  Etapy: nowy, otwarcie, zapis
    // ------------------------------------------------------------------

    private static StageData NewStageData(string name, int world, int width, int height)
    {
        return MapModel.NewStage(name, world, new Vector2Int(width, height), MapElements.Ground, MapElements.FloorKey(world));
    }

    private void SetModel(MapModel m)
    {
        EndStroke(false);
        typeId = null;
        selected = null;
        mode = Mode.None;
        model = m;
        MapEditorSession.Model = m;
        MapElements.FitToWorld(m.Data);
        MapObjects.SetWorld(m.Data.world);
        view.Bind(m);
        FrameStage();
        RefreshAll();
        if (view.MissingCount > 0) ToastMissing();
    }

    private void ToastMissing()
    {
        Toast("W tym etapie są elementy, których nie ma w katalogu zasobów (" + view.MissingCount + ") – nie są pokazane.", true);
    }

    private void CreateNew(string name, int world, int width, int height)
    {
        SetModel(new MapModel(NewStageData(name, world, width, height), null));
        Toast("Nowa mapa " + width + "×" + height + " – " + MapElements.WorldName(world) + ".");
    }

    private bool OpenRef(string stageRef)
    {
        string error;
        var data = StageFiles.Load(stageRef, out error);
        if (data == null) { Toast(error, true); return false; }
        SetModel(new MapModel(data, stageRef));
        RememberLast(stageRef);
        Toast("Otwarto: " + StageTitle(data) + ".");
        return true;
    }

    private static void RememberLast(string stageRef)
    {
        PlayerPrefs.SetString(LastRefKey, stageRef ?? "");
        PlayerPrefs.Save();
    }

    private static string StageTitle(StageData d)
    {
        return string.IsNullOrEmpty(d.name) ? "Etap bez nazwy" : d.name;
    }

    /// <summary>Czy „Zapisz” może po prostu nadpisać plik, z którego etap pochodzi.</summary>
    private static bool CanOverwrite(string stageRef)
    {
        if (string.IsNullOrEmpty(stageRef)) return false;
        if (stageRef.StartsWith(StageFiles.UserPrefix, StringComparison.Ordinal))
            return !stageRef.Substring(StageFiles.UserPrefix.Length).StartsWith("_", StringComparison.Ordinal);   // „_…” to kopie robocze
        // pliki kampanii leżą w folderze gry – zmieniamy je tylko przy pracy w Unity (trafiają do Gita i do builda)
        if (stageRef.StartsWith(StageFiles.CampaignPrefix, StringComparison.Ordinal)) return Application.isEditor;
        return false;   // eksport ze sceny i inne luźne pliki: „Zapisz jako”
    }

    private void Save()
    {
        EndStroke(false);
        if (!CanOverwrite(model.FileRef)) { OpenSaveAsDialog(null); return; }
        SaveTo(model.FileRef);
    }

    private bool SaveTo(string stageRef)
    {
        string path = StageFiles.PathOf(stageRef);
        if (path == null) { Toast("Niepoprawna nazwa pliku etapu.", true); return false; }
        UpdateAutoCamera(model.Data);
        string error;
        if (!StageFiles.SaveToPath(path, model.Data, out error)) { Toast(error, true); return false; }
        model.MarkSaved(stageRef);
        RememberLast(stageRef);
        Toast("Zapisano: " + StageTitle(model.Data) + ".");
        RefreshAll();
        return true;
    }

    private static bool FirstSoldier(StageData d, out Vector2 position)
    {
        foreach (var o in d.objects)
        {
            var e = MapElements.Find(o.prefab);
            if (e != null && e.parent == MapElements.PlayersParent) { position = o.position; return true; }
        }
        position = Vector2.zero;
        return false;
    }

    /// <summary>
    /// Początek kamery w grze: dopóki nikt nie ustawił go ręcznie (etap wyeksportowany ze sceny ma własny),
    /// przy każdym zapisie wypada na pierwszym żołnierzu, a gdy żołnierzy nie ma – na środku mapy.
    /// </summary>
    private static void UpdateAutoCamera(StageData d)
    {
        if (d.hasCamera && !d.cameraAuto) return;
        Vector2 p;
        if (!FirstSoldier(d, out p)) p = new Vector2(d.origin.x + d.size.x * 0.5f, d.origin.y + d.size.y * 0.5f);
        d.hasCamera = true;
        d.cameraAuto = true;
        d.cameraPosition = p;
        d.cameraZoom = 6f;
    }

    // ------------------------------------------------------------------
    //  Test i wyjście
    // ------------------------------------------------------------------

    /// <summary>Test: etap w obecnym stanie trafia do pliku roboczego i uruchamia się jako zwykła gra.</summary>
    private void StartTest()
    {
        EndStroke(false);
        string path = StageFiles.PathOf(MapEditorSession.TestRef);
        UpdateAutoCamera(model.Data);
        string error = "Niepoprawna nazwa pliku roboczego.";
        if (path == null || !StageFiles.SaveToPath(path, model.Data, out error))
        {
            Toast(error, true);
            return;
        }
        SaveSession();
        leaving = true;
        MapEditorSession.StartTest();
    }

    private void ExitToMenu()
    {
        if (!Application.CanStreamedLevelBeLoaded(MainMenu.SceneName))
        {
            Toast("Sceny menu głównego nie ma na liście scen gry (Build Settings).", true);
            return;
        }
        SaveSession();
        leaving = true;
        MapEditorSession.Model = null;   // po powrocie edytor otworzy ostatnio zapisany plik
        MapEditorSession.HasView = false;
        SceneManager.LoadScene(MainMenu.SceneName);
    }

    // ------------------------------------------------------------------
    //  Drobne
    // ------------------------------------------------------------------

    /// <summary>Odmiana: 1 obiekt, 2 obiekty, 5 obiektów.</summary>
    private static string Plural(int n, string one, string few, string many)
    {
        int a = Mathf.Abs(n);
        if (a == 1) return n + " " + one;
        int d = a % 10, h = a % 100;
        return n + " " + (d >= 2 && d <= 4 && (h < 12 || h > 14) ? few : many);
    }

    private static string SizeName(Vector2Int size)
    {
        if (size.x == size.y)
        {
            for (int i = 0; i < PresetSizes.Length; i++)
                if (PresetSizes[i] == size.x) return PresetAdjectives[i] + " " + size.x + "×" + size.y;
        }
        return "własna " + size.x + "×" + size.y;
    }

    private static readonly int[] PresetSizes = { 25, 40, 60, 80 };
    private static readonly string[] PresetNames = { "Mały", "Średni", "Duży", "Olbrzymi" };
    private static readonly string[] PresetAdjectives = { "mała", "średnia", "duża", "olbrzymia" };

    /// <summary>Nazwa pliku z nazwy etapu: bez znaków, których nie wolno używać w nazwach plików.</summary>
    private static string FileNameFor(string stageName)
    {
        var sb = new StringBuilder();
        foreach (char ch in (stageName ?? "").Trim())
        {
            if (ch < 32 || "<>:\"/\\|?*".IndexOf(ch) >= 0) continue;
            sb.Append(ch);
        }
        string s = sb.ToString().Replace("..", ".").Trim().TrimEnd('.');
        while (s.StartsWith("_", StringComparison.Ordinal)) s = s.Substring(1);
        return s.Trim();
    }
}
