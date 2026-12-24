using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Pathfinding;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

/// <summary>Pole (albo cała klasa) pomijane przez system cofania gry.</summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Class)]
public sealed class UndoIgnoreAttribute : Attribute { }

/// <summary>Pole float z zapamiętaną chwilą (Time.time). Po cofnięciu jest przesuwane o czas, który minął od zapisu.</summary>
[AttributeUsage(AttributeTargets.Field)]
public sealed class UndoTimeAttribute : Attribute { }

/// <summary>
/// Dla skryptów, które po cofnięciu gry muszą coś wznowić albo odświeżyć (korutyny, wygląd).
/// Pola skryptu są zapisywane i odtwarzane automatycznie – tu trafia tylko to, czego same pola nie załatwią.
/// </summary>
public interface IUndoAware
{
    /// <summary>Tuż przed odtworzeniem stanu (pola mają jeszcze bieżące wartości).</summary>
    void OnUndoBeforeRestore();

    /// <summary>Po odtworzeniu całej planszy (pola mają wartości z zapisu, korutyny są zatrzymane).</summary>
    void OnUndoRestored();
}

/// <summary>
/// COFNIJ / PONÓW. Przed każdym rozkazem gracza zapisuje stan całej planszy; „Cofnij” przywraca ostatni zapis
/// i zatrzymuje grę do następnego rozkazu, „Ponów” wraca do stanu, z którego gracz się cofnął.
///
/// Jak to działa:
///  - zapis obejmuje wszystkie obiekty gry ze skryptami (ich pola, pozycję, wygląd, włączenie), kafelki map,
///    dane siatki (GridData) i graf A*,
///  - pola skryptów są zapisywane automatycznie; skrypt, który działa na korutynach, wznawia je w OnUndoRestored
///    (interfejs IUndoAware),
///  - obiekty gry nie są niszczone, tylko odkładane (Retire) – dzięki temu cofnięcie może je przywrócić,
///  - rozkazy wydane w odstępie krótszym niż MergeSeconds liczą się jako jeden krok, historia ma MaxSteps kroków.
/// Tworzy się sam w scenie gry (tam, gdzie jest TileLogicManager).
/// </summary>
public sealed partial class GameHistory : MonoBehaviour
{
    public const int MaxSteps = 20;
    public const float MergeSeconds = 2f;

    /// <summary>Skrypty, których system cofania nie dotyka (interfejs, sterowanie, efekty, obiekty pomocnicze).</summary>
    private static readonly HashSet<string> IgnoredTypes = new HashSet<string>
    {
        "StageFlow", "SaveSystem", "SaveLoadPanel", "MainMenu", "EnemyTypeBadge",
        "GameHistory", "GameHud", "HudMinimap", "GameHudSettings", "CombatFxSettings", "DamageNumbers",
        "CameraController", "MouseGridPosition", "TileCursorController", "AbilityCursor",
        "SelectionManager", "SelectableHighlight", "RingPulseEffect", "UnitBackpackPopup", "ShowHealthBarOnClick",
        "HealthBar", "AnimationVariantRandomizer", "UnitWeaponSpriteSwitcher", "PickupRotator", "Spin",
        "AstarInitializer", "GraphPenaltySetter", "GridMap", "TilePositionViewer", "AutoSnapToGrid", "EditorOnlyMarker",
        "ButtonRegister", "YellowArrowRegister", "TeleportRegister", "DeathVisuals", "ClickToMove2D",
        "Runner", "ParticleRunner", "PulseFx"
    };

    private static readonly Assembly UserAssembly = typeof(GameHistory).Assembly;
    private static GameHistory instance;

    // ------------------------------------------------------------------
    //  API dla reszty gry
    // ------------------------------------------------------------------

    /// <summary>Gra stoi po cofnięciu – ruszy po pierwszym rozkazie.</summary>
    public static bool IsPaused => instance != null && instance.paused;
    public static bool IsRestoring => instance != null && instance.restoring;
    public static bool CanUndo => instance != null && instance.undo.Count > 0 && !StageDone;
    public static bool CanRedo => instance != null && instance.redo.Count > 0 && !StageDone;

    /// <summary>Wywoływane po każdym cofnięciu / ponowieniu (panel gry odświeża portrety).</summary>
    public static event Action Restored;

    private static bool StageDone => StageGoals.Exists && StageGoals.Instance.StageCompleted;

    /// <summary>
    /// Wołane tuż PRZED wykonaniem rozkazu gracza. Zapisuje stan planszy (chyba że poprzedni rozkaz był mniej niż
    /// MergeSeconds temu) i wznawia grę zatrzymaną po cofnięciu. unit = jednostka, której dotyczy rozkaz
    /// (rozkazy jednostek wroga są pomijane).
    /// </summary>
    public static void BeforeOrder(Component unit = null)
    {
        var h = instance;
        if (h == null || h.restoring) return;
        if (unit != null && !unit.CompareTag("Player")) return;
        UnitVoice.PlayerActive();
        if (h.lastOrderFrame == Time.frameCount) return;   // kilka jednostek dostało ten sam rozkaz
        h.lastOrderFrame = Time.frameCount;

        bool merge = !h.forceNext && Time.unscaledTime - h.lastOrderTime < MergeSeconds;
        h.lastOrderTime = Time.unscaledTime;

        if (!merge && !StageDone)
        {
            try
            {
                var s = h.Capture();
                h.undo.Add(s);
                while (h.undo.Count > MaxSteps) h.undo.RemoveAt(0);
                h.redo.Clear();
                h.forceNext = false;
                h.Purge();
            }
            catch (Exception ex)
            {
                Debug.LogError("[Cofanie] Nie udało się zapisać stanu gry: " + ex);
            }
        }

        if (h.paused) h.SetPaused(false);
    }

    /// <summary>Obiekt zniknął z gry: został zniszczony albo odłożony (nieaktywny).</summary>
    public static bool IsGone(GameObject go) { return go == null || !go.activeInHierarchy; }

    public static void Undo() { if (instance != null) instance.DoUndo(); }
    public static void Redo() { if (instance != null) instance.DoRedo(); }

    /// <summary>
    /// Zamiast Destroy dla obiektów gry (jednostki, przedmioty, skrzynie, kule...): obiekt znika z gry,
    /// ale cofnięcie może go przywrócić. Naprawdę usuwany jest dopiero, gdy żaden zapis go nie potrzebuje.
    /// </summary>
    public static void Retire(GameObject go)
    {
        if (go == null) return;
        var h = instance;
        if (h == null || (h.undo.Count == 0 && h.redo.Count == 0 && !h.restoring))
        {
            if (h != null) h.Forget(go);
            Destroy(go);
            return;
        }
        h.RetireInternal(go);
    }

    /// <summary>Zgłasza chwilowy efekt wizualny (cząstki, kawałki, pocisk) – przy cofnięciu jest usuwany.</summary>
    public static void RegisterFx(GameObject go)
    {
        var h = instance;
        if (h == null || go == null) return;
        if (h.fx.Count > 400) h.fx.RemoveAll(x => x == null);
        h.fx.Add(go);
    }

    /// <summary>
    /// Zgłasza trwający efekt, który ma skutki w grze (lecący pocisk, palący się lont, płomień, opóźniony wybuch).
    /// state = obiekt z danymi i postępem efektu, resume = funkcja, która wznawia efekt od zapisanego postępu.
    /// Zwraca uchwyt dla EndEffect.
    /// </summary>
    public static object BeginEffect(object state, Func<object, IEnumerator> resume)
    {
        var h = instance;
        if (h == null || state == null || resume == null) return null;
        var rec = new EffectRec { state = state, resume = resume };
        h.effects.Add(rec);
        return rec;
    }

    public static void EndEffect(object handle)
    {
        var h = instance;
        if (h != null && handle is EffectRec rec) h.effects.Remove(rec);
    }

    // ------------------------------------------------------------------
    //  Tworzenie
    // ------------------------------------------------------------------

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
        Restored = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Boot()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        Ensure();
    }

    private static void OnSceneLoaded(Scene s, LoadSceneMode m) { Ensure(); }

    private static void Ensure()
    {
        if (instance != null) return;
        if (FindFirstObjectByType<TileLogicManager>() == null) return;   // to nie jest scena gry
        var go = new GameObject("GameHistory");
        instance = go.AddComponent<GameHistory>();
    }

    private void Awake()
    {
        instance = this;
        scene = gameObject.scene;
        RegisterSceneObjects();   // identyfikatory obiektów sceny dla zapisu gry do pliku
    }

    private void Start()
    {
        // obiekty tworzone „przy pierwszym użyciu” muszą istnieć przed pierwszym zapisem
        var a = SharedBackpack.Instance;
        var b = StageGoals.Instance;
        if (a == null || b == null) Debug.LogWarning("[Cofanie] Brak plecaka albo celów etapu.");
    }

    private void OnDestroy()
    {
        if (paused) Time.timeScale = 1f;
        if (instance == this) instance = null;
    }

    // ------------------------------------------------------------------
    //  Stan
    // ------------------------------------------------------------------

    private sealed class EffectRec
    {
        public object state;
        public Func<object, IEnumerator> resume;
    }

    private sealed class TypePlan
    {
        public FieldInfo[] fields;
        public bool[] isTime;
        public FieldInfo[] coroutines;
    }

    private sealed class BehSnap
    {
        public MonoBehaviour b;
        public TypePlan plan;
        public object[] values;
    }

    private struct RendSnap
    {
        public SpriteRenderer r;
        public bool enabled, flipX, flipY;
        public Sprite sprite;
        public Color color;
    }

    private sealed class EntitySnap
    {
        public GameObject go;
        public bool activeSelf;
        public Vector3 pos, scale;
        public Quaternion rot;
        public Component[] comps;      // Behaviour albo Renderer na głównym obiekcie
        public bool[] compEnabled;
        public RendSnap[] renderers;
        public List<BehSnap> behaviours;
    }

    private struct StaticSnap
    {
        public FieldInfo field;
        public object value;
    }

    private sealed class TileSnap
    {
        public Tilemap map;
        public BoundsInt bounds;
        public TileBase[] tiles;
    }

    private struct CellSnap
    {
        public GridData.CellData cell;
        public Vector2Int pos, arrowDir;
        public bool walkable, hard, soft, deadly, slippery, bridge, isSwitch, special, arrow, spike, build, hasButton, hasTeleport;
        public float cost;
        public ButtonBase button;
        public TeleportBase teleport;
    }

    private sealed class Snapshot
    {
        public float time;
        public List<EntitySnap> entities;
        public List<StaticSnap> statics;
        public List<TileSnap> tilemaps;
        public GridData grid;
        public CellSnap[] cells;
        public bool[] nodeWalkable;
        public uint[] nodePenalty, nodeTag;
        public List<EffectRec> effects;
    }

    // zapis wartości pól
    private sealed class ArraySnap { public Array copy; }
    private sealed class ListSnap { public Type type; public object[] items; }
    private sealed class DictSnap { public Type type; public object[] keys, values; }
    private sealed class SetSnap { public Type type; public object[] items; }
    private sealed class ObjSnap { public object target; public FieldInfo[] fields; public object[] values; }
    private static readonly object NotCaptured = new object();

    private readonly List<Snapshot> undo = new List<Snapshot>();
    private readonly List<Snapshot> redo = new List<Snapshot>();
    private readonly HashSet<GameObject> retired = new HashSet<GameObject>();
    private readonly List<GameObject> fx = new List<GameObject>();
    private readonly List<EffectRec> effects = new List<EffectRec>();
    private readonly Dictionary<Tilemap, TileSnap> lastTiles = new Dictionary<Tilemap, TileSnap>();

    private Scene scene;
    private bool paused, restoring;
    private bool forceNext = true;      // następny rozkaz na pewno tworzy zapis (start gry, po cofnięciu)
    private float lastOrderTime = -100f;
    private int lastOrderFrame = -1;

    // ------------------------------------------------------------------
    //  Cofnij / Ponów
    // ------------------------------------------------------------------

    private void DoUndo()
    {
        if (restoring || undo.Count == 0 || StageDone) return;
        try
        {
            redo.Add(Capture());                       // stan, do którego wróci „Ponów”
            var s = undo[undo.Count - 1];
            undo.RemoveAt(undo.Count - 1);
            Restore(s);
        }
        catch (Exception ex)
        {
            Debug.LogError("[Cofanie] Błąd podczas cofania: " + ex);
            restoring = false;
        }
        forceNext = true;
        SetPaused(true);
        Purge();
    }

    private void DoRedo()
    {
        if (restoring || redo.Count == 0 || StageDone) return;
        try
        {
            undo.Add(Capture());
            while (undo.Count > MaxSteps) undo.RemoveAt(0);
            var s = redo[redo.Count - 1];
            redo.RemoveAt(redo.Count - 1);
            Restore(s);
        }
        catch (Exception ex)
        {
            Debug.LogError("[Cofanie] Błąd podczas ponawiania: " + ex);
            restoring = false;
        }
        forceNext = true;
        // powrót do chwili, w której gracz zaczął cofać → gra toczy się dalej; wcześniejsze kroki → czeka na rozkaz
        SetPaused(redo.Count > 0);
        Purge();
    }

    private void SetPaused(bool value)
    {
        paused = value;
        Time.timeScale = value ? 0f : 1f;
    }

    // ------------------------------------------------------------------
    //  Odkładanie obiektów (zamiast niszczenia)
    // ------------------------------------------------------------------

    private void RetireInternal(GameObject go)
    {
        retired.Add(go);
        var sel = go.GetComponent<SelectableHighlight>();
        if (sel != null && sel.IsSelected && SelectionManager.Instance != null)
            SelectionManager.Instance.Deselect(sel);
        if (go.activeSelf) go.SetActive(false);
    }

    private void Forget(GameObject go) { retired.Remove(go); }

    /// <summary>Czy obiekt jest odłożony (sam albo razem z obiektem nadrzędnym).</summary>
    private bool IsRetired(GameObject go)
    {
        if (retired.Count == 0) return false;
        for (var t = go.transform; t != null; t = t.parent)
            if (retired.Contains(t.gameObject)) return true;
        return false;
    }

    /// <summary>Usuwa naprawdę te odłożone obiekty, których nie pamięta już żaden zapis.</summary>
    private void Purge()
    {
        if (retired.Count == 0) return;

        var needed = new HashSet<GameObject>();
        foreach (var s in undo) foreach (var e in s.entities) if (e.go != null) needed.Add(e.go);
        foreach (var s in redo) foreach (var e in s.entities) if (e.go != null) needed.Add(e.go);

        var remove = new List<GameObject>();
        foreach (var go in retired)
        {
            if (go == null) { remove.Add(go); continue; }
            if (!needed.Contains(go)) remove.Add(go);
        }
        foreach (var go in remove)
        {
            retired.Remove(go);
            if (go != null) Destroy(go);
        }
    }

    // ------------------------------------------------------------------
    //  ZAPIS
    // ------------------------------------------------------------------

    private static readonly List<Component> tmpComponents = new List<Component>();
    private static readonly List<MonoBehaviour> tmpBehaviours = new List<MonoBehaviour>();
    private static readonly List<SpriteRenderer> tmpRenderers = new List<SpriteRenderer>();

    private Snapshot Capture()
    {
        var s = new Snapshot { time = Time.time };
        CaptureEntities(s);
        CaptureTilemaps(s);
        CaptureGrid(s);
        CaptureGraph(s);

        s.effects = new List<EffectRec>(effects.Count);
        foreach (var e in effects)
            s.effects.Add(new EffectRec { state = CloneState(e.state), resume = e.resume });
        return s;
    }

    private void CaptureEntities(Snapshot s)
    {
        var map = new Dictionary<GameObject, EntitySnap>();
        var staticTypes = new HashSet<Type>();

        var all = FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < all.Length; i++)
        {
            var mb = all[i];
            if (mb == null) continue;
            var t = mb.GetType();
            if (!IsTracked(t)) continue;

            var go = mb.gameObject;
            if (go.scene != scene) continue;

            if (!map.TryGetValue(go, out var e))
            {
                if (IsRetired(go)) continue;   // obiekt odłożony (albo jego podobiekt) – dla gry już nie istnieje
                e = NewEntity(go);
                map[go] = e;
            }

            var plan = PlanFor(t);
            var bs = new BehSnap { b = mb, plan = plan, values = new object[plan.fields.Length] };
            for (int f = 0; f < plan.fields.Length; f++)
                bs.values[f] = SnapField(plan.fields[f], mb);
            e.behaviours.Add(bs);

            for (var c = t; c != null && c.Assembly == UserAssembly; c = c.BaseType)
                staticTypes.Add(c);
        }

        s.entities = new List<EntitySnap>(map.Values);

        s.statics = new List<StaticSnap>();
        foreach (var t in staticTypes)
            foreach (var f in StaticsOf(t))
                s.statics.Add(new StaticSnap { field = f, value = SnapField(f, null) });
    }

    private static EntitySnap NewEntity(GameObject go)
    {
        var tr = go.transform;
        var e = new EntitySnap
        {
            go = go,
            activeSelf = go.activeSelf,
            pos = tr.localPosition,
            rot = tr.localRotation,
            scale = tr.localScale,
            behaviours = new List<BehSnap>(4)
        };

        // włączenie komponentów na głównym obiekcie (skrypty, collidery, animator, obrazek...)
        go.GetComponents(tmpComponents);
        int n = 0;
        for (int i = 0; i < tmpComponents.Count; i++)
            if (tmpComponents[i] is Behaviour || tmpComponents[i] is Renderer) n++;
        e.comps = new Component[n];
        e.compEnabled = new bool[n];
        n = 0;
        for (int i = 0; i < tmpComponents.Count; i++)
        {
            var c = tmpComponents[i];
            if (c is Behaviour bh) { e.comps[n] = c; e.compEnabled[n] = bh.enabled; n++; }
            else if (c is Renderer rd) { e.comps[n] = c; e.compEnabled[n] = rd.enabled; n++; }
        }
        tmpComponents.Clear();

        // obrazki: główny obiekt i podobiekty bez własnych skryptów (paski życia itp. pilnują się same)
        tmpRenderers.Clear();
        CollectRenderers(tr, 0, tmpRenderers);
        e.renderers = new RendSnap[tmpRenderers.Count];
        for (int i = 0; i < tmpRenderers.Count; i++)
        {
            var r = tmpRenderers[i];
            e.renderers[i] = new RendSnap
            {
                r = r, enabled = r.enabled, sprite = r.sprite, color = r.color, flipX = r.flipX, flipY = r.flipY
            };
        }
        tmpRenderers.Clear();
        return e;
    }

    private static void CollectRenderers(Transform t, int depth, List<SpriteRenderer> into)
    {
        if (depth > 0 && HasUserBehaviour(t.gameObject)) return;
        if (t.TryGetComponent<SpriteRenderer>(out var sr)) into.Add(sr);
        if (depth >= 3 || into.Count >= 32) return;
        int n = t.childCount;
        for (int i = 0; i < n; i++)
            CollectRenderers(t.GetChild(i), depth + 1, into);
    }

    private static bool HasUserBehaviour(GameObject go)
    {
        go.GetComponents(tmpBehaviours);
        bool found = false;
        for (int i = 0; i < tmpBehaviours.Count; i++)
        {
            var b = tmpBehaviours[i];
            if (b == null) continue;
            var t = b.GetType();
            if (t.Assembly == UserAssembly && string.IsNullOrEmpty(t.Namespace)) { found = true; break; }
        }
        tmpBehaviours.Clear();
        return found;
    }

    private void CaptureTilemaps(Snapshot s)
    {
        s.tilemaps = new List<TileSnap>();
        var maps = FindObjectsByType<Tilemap>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (var tm in maps)
        {
            if (tm == null || tm.gameObject.scene != scene) continue;

            BoundsInt b = tm.cellBounds;
            TileBase[] tiles = tm.GetTilesBlock(b);

            // mapa bez zmian od poprzedniego zapisu → ten sam zapis (oszczędność pamięci)
            if (lastTiles.TryGetValue(tm, out var last) && last.bounds == b && SameTiles(last.tiles, tiles))
            {
                s.tilemaps.Add(last);
                continue;
            }

            var ts = new TileSnap { map = tm, bounds = b, tiles = tiles };
            lastTiles[tm] = ts;
            s.tilemaps.Add(ts);
        }
    }

    private static bool SameTiles(TileBase[] a, TileBase[] b)
    {
        if (a == null || b == null || a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++)
            if (!ReferenceEquals(a[i], b[i])) return false;
        return true;
    }

    private static void CaptureGrid(Snapshot s)
    {
        var tl = TileLogicManager.Instance;
        if (tl == null || tl.gridData == null || tl.gridData.cells == null) return;

        s.grid = tl.gridData;
        var cells = tl.gridData.cells;
        s.cells = new CellSnap[cells.Count];
        int i = 0;
        foreach (var kv in cells)
        {
            var c = kv.Value;
            if (c == null) continue;
            s.cells[i++] = new CellSnap
            {
                cell = c, pos = kv.Key, arrowDir = c.arrowDirection,
                walkable = c.walkable, hard = c.isObstacleHard, soft = c.isObstacleSoft, deadly = c.isDeadly,
                slippery = c.isSlippery, bridge = c.isBridge, isSwitch = c.isSwitch, special = c.isSpecial,
                arrow = c.isArrow, spike = c.isSpike, build = c.isBuildField,
                hasButton = c.hasButton, hasTeleport = c.hasTeleport,
                cost = c.cost, button = c.button, teleport = c.teleport
            };
        }
        if (i != s.cells.Length) Array.Resize(ref s.cells, i);
    }

    private static void CaptureGraph(Snapshot s)
    {
        var ap = AstarPath.active;
        if (ap == null || ap.data == null) return;
        var gg = ap.data.gridGraph;
        if (gg == null || gg.nodes == null) return;

        var nodes = gg.nodes;
        int n = nodes.Length;
        s.nodeWalkable = new bool[n];
        s.nodePenalty = new uint[n];
        s.nodeTag = new uint[n];
        for (int i = 0; i < n; i++)
        {
            var nd = nodes[i];
            if (nd == null) continue;
            s.nodeWalkable[i] = nd.Walkable;
            s.nodePenalty[i] = nd.Penalty;
            s.nodeTag[i] = nd.Tag;
        }
    }

    // ------------------------------------------------------------------
    //  Które skrypty i które pola
    // ------------------------------------------------------------------

    private static readonly Dictionary<Type, bool> trackedCache = new Dictionary<Type, bool>();
    private static readonly Dictionary<Type, TypePlan> plans = new Dictionary<Type, TypePlan>();
    private static readonly Dictionary<Type, FieldInfo[]> staticsCache = new Dictionary<Type, FieldInfo[]>();
    private static readonly Dictionary<Type, bool> pocoCache = new Dictionary<Type, bool>();
    private static readonly Dictionary<Type, FieldInfo[]> pocoFields = new Dictionary<Type, FieldInfo[]>();
    private static readonly HashSet<FieldInfo> warned = new HashSet<FieldInfo>();

    private const BindingFlags DeclaredInstance =
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
    private const BindingFlags DeclaredStatic =
        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    private static bool IsTracked(Type t)
    {
        if (trackedCache.TryGetValue(t, out var r)) return r;
        r = t.Assembly == UserAssembly && string.IsNullOrEmpty(t.Namespace) && !t.IsGenericType &&
            !IgnoredTypes.Contains(t.Name) && !t.IsDefined(typeof(UndoIgnoreAttribute), true);
        trackedCache[t] = r;
        return r;
    }

    private static bool IsStateField(FieldInfo f)
    {
        if (f.IsLiteral) return false;
        if (f.IsDefined(typeof(UndoIgnoreAttribute), false)) return false;
        var ft = f.FieldType;
        if (ft.IsPointer) return false;
        if (typeof(Delegate).IsAssignableFrom(ft)) return false;
        return true;
    }

    private static bool IsCoroutineField(FieldInfo f)
    {
        return f.FieldType == typeof(Coroutine) || typeof(IEnumerator).IsAssignableFrom(f.FieldType);
    }

    private static TypePlan PlanFor(Type t)
    {
        if (plans.TryGetValue(t, out var p)) return p;

        var fields = new List<FieldInfo>();
        var time = new List<bool>();
        var cor = new List<FieldInfo>();
        for (var c = t; c != null && c.Assembly == UserAssembly; c = c.BaseType)
        {
            foreach (var f in c.GetFields(DeclaredInstance))
            {
                if (!IsStateField(f)) continue;
                if (IsCoroutineField(f)) { cor.Add(f); continue; }
                fields.Add(f);
                time.Add(f.FieldType == typeof(float) && f.IsDefined(typeof(UndoTimeAttribute), false));
            }
        }

        p = new TypePlan { fields = fields.ToArray(), isTime = time.ToArray(), coroutines = cor.ToArray() };
        plans[t] = p;
        return p;
    }

    /// <summary>Pola statyczne klasy: tylko rejestry (listy, słowniki, zbiory) i proste wartości.</summary>
    private static FieldInfo[] StaticsOf(Type t)
    {
        if (staticsCache.TryGetValue(t, out var r)) return r;

        var list = new List<FieldInfo>();
        foreach (var f in t.GetFields(DeclaredStatic))
        {
            if (!IsStateField(f) || IsCoroutineField(f)) continue;
            var ft = f.FieldType;
            if (typeof(UnityEngine.Object).IsAssignableFrom(ft)) continue;   // singletony, obrazki, obiekty pomocnicze
            bool collection = !ft.IsArray &&
                              (typeof(IList).IsAssignableFrom(ft) || typeof(IDictionary).IsAssignableFrom(ft) || IsHashSet(ft));
            bool simple = ft.IsValueType || ft == typeof(string);
            if (collection) list.Add(f);
            else if (simple && !f.IsInitOnly) list.Add(f);
        }
        r = list.ToArray();
        staticsCache[t] = r;
        return r;
    }

    private static bool IsHashSet(Type t)
    {
        return t.IsGenericType && t.GetGenericTypeDefinition() == typeof(HashSet<>);
    }

    /// <summary>Zwykła klasa z danymi z naszych skryptów (np. dane grupy przycisków) – zapisujemy jej pola.</summary>
    private static bool IsPoco(Type t)
    {
        if (pocoCache.TryGetValue(t, out var r)) return r;
        r = t.IsClass && !t.IsArray && t.Assembly == UserAssembly && string.IsNullOrEmpty(t.Namespace) &&
            !t.Name.StartsWith("<") && !typeof(Delegate).IsAssignableFrom(t) &&
            !typeof(UnityEngine.Object).IsAssignableFrom(t) && !typeof(IEnumerator).IsAssignableFrom(t);
        if (r)
        {
            for (var c = t.BaseType; c != null && c != typeof(object); c = c.BaseType)
                if (c.Assembly != UserAssembly) { r = false; break; }
        }
        pocoCache[t] = r;
        return r;
    }

    private static FieldInfo[] PocoFieldsOf(Type t)
    {
        if (pocoFields.TryGetValue(t, out var r)) return r;
        var list = new List<FieldInfo>();
        for (var c = t; c != null && c != typeof(object); c = c.BaseType)
            foreach (var f in c.GetFields(DeclaredInstance))
                if (IsStateField(f) && !IsCoroutineField(f)) list.Add(f);
        r = list.ToArray();
        pocoFields[t] = r;
        return r;
    }

    private static void Warn(FieldInfo f, Exception ex)
    {
        if (!warned.Add(f)) return;
        Debug.LogWarning($"[Cofanie] Pole {f.DeclaringType.Name}.{f.Name} pominięte: {ex.GetType().Name} {ex.Message}");
    }

    // ------------------------------------------------------------------
    //  Zapis / odtworzenie wartości pola
    // ------------------------------------------------------------------

    private static object SnapField(FieldInfo f, object owner)
    {
        try { return Snap(f.GetValue(owner), 0); }
        catch (Exception ex) { Warn(f, ex); return NotCaptured; }
    }

    private static object Snap(object v, int depth)
    {
        if (v == null) return null;
        var t = v.GetType();
        if (t.IsValueType || v is string || v is UnityEngine.Object || v is Type) return v;
        if (v is Array arr) return new ArraySnap { copy = (Array)arr.Clone() };
        if (depth > 4) return v;

        if (v is IDictionary d)
        {
            var ds = new DictSnap { type = t, keys = new object[d.Count], values = new object[d.Count] };
            int i = 0;
            foreach (DictionaryEntry de in d)
            {
                if (i >= ds.keys.Length) break;
                ds.keys[i] = de.Key;
                ds.values[i] = Snap(de.Value, depth + 1);
                i++;
            }
            return ds;
        }

        if (v is IList l)
        {
            var ls = new ListSnap { type = t, items = new object[l.Count] };
            for (int i = 0; i < ls.items.Length; i++) ls.items[i] = Snap(l[i], depth + 1);
            return ls;
        }

        if (IsHashSet(t))
        {
            var items = new List<object>();
            foreach (var it in (IEnumerable)v) items.Add(it);
            return new SetSnap { type = t, items = items.ToArray() };
        }

        if (IsPoco(t))
        {
            var fields = PocoFieldsOf(t);
            var os = new ObjSnap { target = v, fields = fields, values = new object[fields.Length] };
            for (int i = 0; i < fields.Length; i++)
            {
                try { os.values[i] = Snap(fields[i].GetValue(v), depth + 1); }
                catch (Exception ex) { Warn(fields[i], ex); os.values[i] = NotCaptured; }
            }
            return os;
        }

        return v;   // inne obiekty: sama referencja
    }

    private static void RestoreField(FieldInfo f, object owner, object snap, float timeShift)
    {
        if (ReferenceEquals(snap, NotCaptured)) return;
        try
        {
            object cur = f.GetValue(owner);
            object val = Unsnap(snap, cur);
            if (timeShift != 0f && val is float fv) val = fv + timeShift;
            if (f.IsInitOnly) return;   // pole tylko do odczytu: kolekcja została odtworzona „w miejscu”
            f.SetValue(owner, val);
        }
        catch (Exception ex) { Warn(f, ex); }
    }

    /// <summary>existing = bieżąca wartość pola; kolekcje odtwarzamy w tym samym obiekcie (inne skrypty mogą go trzymać).</summary>
    private static object Unsnap(object s, object existing)
    {
        if (s == null) return null;

        if (s is ArraySnap a) return a.copy.Clone();

        if (s is ListSnap ls)
        {
            var list = existing as IList;
            if (list == null || existing.GetType() != ls.type || list.IsFixedSize || list.IsReadOnly)
                list = (IList)Activator.CreateInstance(ls.type);
            else
                list.Clear();
            for (int i = 0; i < ls.items.Length; i++) list.Add(Unsnap(ls.items[i], null));
            return list;
        }

        if (s is DictSnap ds)
        {
            var dict = existing as IDictionary;
            if (dict == null || existing.GetType() != ds.type || dict.IsReadOnly)
                dict = (IDictionary)Activator.CreateInstance(ds.type);
            else
                dict.Clear();
            for (int i = 0; i < ds.keys.Length; i++)
                if (ds.keys[i] != null) dict[ds.keys[i]] = Unsnap(ds.values[i], null);
            return dict;
        }

        if (s is SetSnap ss)
        {
            object set = existing != null && existing.GetType() == ss.type ? existing : Activator.CreateInstance(ss.type);
            ss.type.GetMethod("Clear").Invoke(set, null);
            var add = ss.type.GetMethod("Add");
            var arg = new object[1];
            for (int i = 0; i < ss.items.Length; i++)
            {
                arg[0] = ss.items[i];
                add.Invoke(set, arg);
            }
            return set;
        }

        if (s is ObjSnap os)
        {
            for (int i = 0; i < os.fields.Length; i++) RestoreField(os.fields[i], os.target, os.values[i], 0f);
            return os.target;
        }

        return s;
    }

    private static readonly MethodInfo CloneMethod =
        typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic);

    private static object CloneState(object o) { return o == null ? null : CloneMethod.Invoke(o, null); }

    // ------------------------------------------------------------------
    //  ODTWORZENIE
    // ------------------------------------------------------------------

    private void Restore(Snapshot s)
    {
        restoring = true;
        float timeShift = Time.time - s.time;

        // 0) interfejs: zamknij plecak jednostki, przerwij celowanie
        Step("interfejs", () =>
        {
            UnitBackpackPopup.CloseAny();
            if (RangedShooter.TargetingShooter != null) RangedShooter.TargetingShooter.CancelTargeting();
            if (TntCarrier.TargetingCarrier != null) TntCarrier.TargetingCarrier.CancelTargeting();
        });

        var all = FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None);

        // 1) skrypty przygotowują się do zmiany stanu
        foreach (var mb in all)
        {
            if (mb == null || mb.gameObject.scene != scene) continue;
            if (mb is IUndoAware ua) Safe(ua.OnUndoBeforeRestore, mb);
        }

        // 2) zatrzymaj wszystko, co „w toku”: korutyny skryptów gry, efekty, pociski
        Step("zatrzymanie akcji", () =>
        {
            foreach (var mb in all)
            {
                if (mb == null || mb.gameObject.scene != scene) continue;
                if (IsTracked(mb.GetType())) mb.StopAllCoroutines();
            }
            ProtoFx.StopAll();
            WaterPush.StopAll();
            DeathAnimations.StopAll();
            TntExplosion.StopAll();
            JetpackFlyer.StopParticles();
            DamageNumbers.ClearAll();
            foreach (var g in fx) if (g != null) Destroy(g);
            fx.Clear();
            effects.Clear();
        });

        // 3) obiekty, których w zapisie nie ma (powstały później), odkładamy; pozostałe wracają do gry
        Step("obiekty", () => RestoreLifetime(s, all));

        // 4) pozycja, włączenie komponentów, wygląd
        Step("wygląd", () => RestoreAppearance(s));

        // 5) pola skryptów (na końcu – po włączaniu obiektów, które samo zmienia rejestry)
        Step("pola skryptów", () => RestoreFields(s, timeShift));

        // 6) kafelki, dane siatki, graf A*
        Step("kafelki", () => RestoreTilemaps(s));
        Step("dane siatki", () => RestoreGrid(s));
        Step("graf A*", () => RestoreGraph(s));
        Step("fizyka", () => Physics2D.SyncTransforms());

        // 7) efekty w toku (pociski, lonty, płomienie, opóźnione wybuchy) – od zapisanego postępu
        if (s.effects != null)
        {
            foreach (var e in s.effects)
            {
                try { ProtoFx.Host.StartCoroutine(e.resume(CloneState(e.state))); }
                catch (Exception ex) { Debug.LogError("[Cofanie] Nie udało się wznowić efektu: " + ex); }
            }
        }

        // 8) skrypty wznawiają swoje działania i odświeżają wygląd
        all = FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (var mb in all)
        {
            if (mb == null || mb.gameObject.scene != scene) continue;
            if (mb is IUndoAware ua) Safe(ua.OnUndoRestored, mb);
        }

        // 9) zaznaczenie i panel gry
        Step("zaznaczenie", () =>
        {
            if (SelectionManager.Instance != null) SelectionManager.Instance.PruneAfterHistory();
        });
        restoring = false;
        Step("panel gry", () =>
        {
            if (Restored != null) Restored.Invoke();
        });
    }

    /// <summary>Jeden etap odtwarzania: błąd w nim nie przerywa pozostałych etapów.</summary>
    private static void Step(string name, Action a)
    {
        try { a(); }
        catch (Exception ex) { Debug.LogError("[Cofanie] Błąd w etapie „" + name + "”: " + ex); }
    }

    private void RestoreLifetime(Snapshot s, MonoBehaviour[] all)
    {
        var inSnap = new HashSet<GameObject>();
        foreach (var e in s.entities) if (e.go != null) inSnap.Add(e.go);

        var extra = new HashSet<GameObject>();
        foreach (var mb in all)
        {
            if (mb == null) continue;
            var go = mb.gameObject;
            if (go.scene != scene || inSnap.Contains(go) || extra.Contains(go)) continue;
            if (IsTracked(mb.GetType()) && !IsRetired(go)) extra.Add(go);
        }
        foreach (var go in extra)
        {
            // podobiekt nowego obiektu znika razem z nim – odkładamy tylko obiekt nadrzędny
            bool childOfExtra = false;
            for (var p = go.transform.parent; p != null; p = p.parent)
                if (extra.Contains(p.gameObject)) { childOfExtra = true; break; }
            if (!childOfExtra) RetireInternal(go);
        }

        foreach (var e in s.entities)
        {
            if (e.go == null) continue;
            retired.Remove(e.go);
            if (e.go.activeSelf != e.activeSelf) e.go.SetActive(e.activeSelf);
        }
    }

    private static void RestoreAppearance(Snapshot s)
    {
        foreach (var e in s.entities)
        {
            if (e.go == null) continue;

            var tr = e.go.transform;
            tr.localPosition = e.pos;
            tr.localRotation = e.rot;
            tr.localScale = e.scale;

            for (int i = 0; i < e.comps.Length; i++)
            {
                var c = e.comps[i];
                if (c == null) continue;
                bool on = e.compEnabled[i];
                if (c is Behaviour bh) { if (bh.enabled != on) bh.enabled = on; }
                else if (c is Renderer rd) { if (rd.enabled != on) rd.enabled = on; }
            }

            for (int i = 0; i < e.renderers.Length; i++)
            {
                var rs = e.renderers[i];
                if (rs.r == null) continue;
                rs.r.enabled = rs.enabled;
                rs.r.sprite = rs.sprite;
                rs.r.color = rs.color;
                rs.r.flipX = rs.flipX;
                rs.r.flipY = rs.flipY;
            }
        }
    }

    private static void RestoreFields(Snapshot s, float timeShift)
    {
        foreach (var e in s.entities)
        {
            if (e.go == null) continue;
            foreach (var bs in e.behaviours)
            {
                if (bs.b == null) continue;
                var plan = bs.plan;
                for (int i = 0; i < plan.fields.Length; i++)
                    RestoreField(plan.fields[i], bs.b, bs.values[i], plan.isTime[i] ? timeShift : 0f);
                for (int i = 0; i < plan.coroutines.Length; i++)
                {
                    try { plan.coroutines[i].SetValue(bs.b, null); }
                    catch (Exception ex) { Warn(plan.coroutines[i], ex); }
                }
            }
        }
        foreach (var ss in s.statics) RestoreField(ss.field, null, ss.value, 0f);
    }

    private static void Safe(Action a, UnityEngine.Object ctx)
    {
        try { a(); }
        catch (Exception ex)
        {
            Debug.LogError("[Cofanie] Błąd w skrypcie " + (ctx != null ? ctx.GetType().Name : "?") + ": " + ex, ctx);
        }
    }

    private static void RestoreTilemaps(Snapshot s)
    {
        if (s.tilemaps == null) return;
        foreach (var ts in s.tilemaps)
        {
            var tm = ts.map;
            if (tm == null) continue;

            BoundsInt cur = tm.cellBounds;
            BoundsInt sb = ts.bounds;
            bool curEmpty = cur.size.x <= 0 || cur.size.y <= 0 || cur.size.z <= 0;
            bool snapEmpty = ts.tiles == null || ts.tiles.Length == 0;
            if (curEmpty && snapEmpty) continue;

            BoundsInt u;
            if (curEmpty) u = sb;
            else if (snapEmpty) u = cur;
            else
            {
                int x0 = Mathf.Min(cur.xMin, sb.xMin), y0 = Mathf.Min(cur.yMin, sb.yMin), z0 = Mathf.Min(cur.zMin, sb.zMin);
                int x1 = Mathf.Max(cur.xMax, sb.xMax), y1 = Mathf.Max(cur.yMax, sb.yMax), z1 = Mathf.Max(cur.zMax, sb.zMax);
                u = new BoundsInt(x0, y0, z0, x1 - x0, y1 - y0, z1 - z0);
            }

            TileBase[] now = tm.GetTilesBlock(u);
            int sx = u.size.x, sy = u.size.y, sz = u.size.z;
            if (now == null || now.Length != sx * sy * sz) continue;

            for (int z = 0; z < sz; z++)
                for (int y = 0; y < sy; y++)
                    for (int x = 0; x < sx; x++)
                    {
                        var p = new Vector3Int(u.xMin + x, u.yMin + y, u.zMin + z);

                        TileBase saved = null;
                        if (!snapEmpty &&
                            p.x >= sb.xMin && p.x < sb.xMax && p.y >= sb.yMin && p.y < sb.yMax && p.z >= sb.zMin && p.z < sb.zMax)
                        {
                            saved = ts.tiles[(p.x - sb.xMin) + (p.y - sb.yMin) * sb.size.x +
                                             (p.z - sb.zMin) * sb.size.x * sb.size.y];
                        }

                        if (!ReferenceEquals(now[x + y * sx + z * sx * sy], saved))
                            tm.SetTile(p, saved);
                    }
        }
    }

    private static void RestoreGrid(Snapshot s)
    {
        if (s.grid == null || s.cells == null || s.grid.cells == null) return;

        var cells = s.grid.cells;
        cells.Clear();
        for (int i = 0; i < s.cells.Length; i++)
        {
            var cs = s.cells[i];
            var c = cs.cell;
            if (c == null) continue;

            c.position = cs.pos;
            c.arrowDirection = cs.arrowDir;
            c.walkable = cs.walkable;
            c.isObstacleHard = cs.hard;
            c.isObstacleSoft = cs.soft;
            c.isDeadly = cs.deadly;
            c.isSlippery = cs.slippery;
            c.isBridge = cs.bridge;
            c.isSwitch = cs.isSwitch;
            c.isSpecial = cs.special;
            c.isArrow = cs.arrow;
            c.isSpike = cs.spike;
            c.isBuildField = cs.build;
            c.hasButton = cs.hasButton;
            c.hasTeleport = cs.hasTeleport;
            c.cost = cs.cost;
            c.button = cs.button;
            c.teleport = cs.teleport;
            cells[cs.pos] = c;
        }
    }

    private static void RestoreGraph(Snapshot s)
    {
        if (s.nodeWalkable == null) return;
        var ap = AstarPath.active;
        if (ap == null || ap.data == null) return;
        var gg = ap.data.gridGraph;
        if (gg == null || gg.nodes == null) return;

        var nodes = gg.nodes;
        if (nodes.Length != s.nodeWalkable.Length) return;   // graf przeliczony od nowa – zostaje bieżący

        // przechodniość: tą samą drogą co reszta gry (GraphUpdateObject), żeby A* przeliczył połączenia pól
        bool any = false;
        for (int i = 0; i < nodes.Length; i++)
        {
            var nd = nodes[i];
            if (nd == null || nd.Walkable == s.nodeWalkable[i]) continue;
            var guo = new GraphUpdateObject(new Bounds((Vector3)nd.position, new Vector3(0.4f, 0.4f, 1f)))
            {
                updatePhysics = false,
                modifyWalkability = true,
                setWalkability = s.nodeWalkable[i]
            };
            ap.UpdateGraphs(guo);
            any = true;
        }
        if (any)
        {
            try { ap.FlushGraphUpdates(); }
            catch (ArgumentException) { /* jak w GraphCellUpdater: błąd przy przeładowaniu skryptów w trakcie gry */ }
        }

        // kary i znaczniki pól (aktualizacja przechodniości potrafi je wyzerować)
        for (int i = 0; i < nodes.Length; i++)
        {
            var nd = nodes[i];
            if (nd == null) continue;
            nd.Penalty = s.nodePenalty[i];
            nd.Tag = s.nodeTag[i];
        }
    }
}
