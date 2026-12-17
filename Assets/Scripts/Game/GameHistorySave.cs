using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BehaviorDesigner.Runtime;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// ZAPIS GRY DO PLIKU. Korzysta z tego samego zapisu stanu planszy co „Cofnij” (Capture / Restore),
/// tylko zamienia go na bajty i z powrotem.
///
/// Jak to działa:
///  - przy starcie sceny każdy obiekt dostaje stały identyfikator (ścieżka nazw w hierarchii),
///  - zapis: stan planszy → bajty; odwołania do obiektów sceny zapisujemy identyfikatorem,
///    a odwołania do zasobów (obrazki, kafelki, konfiguracje) typem i nazwą,
///  - wczytanie: scena etapu ładuje się od nowa, brakujące obiekty (stworzeni żołnierze, resztki) są dokładane,
///    a potem stan z pliku jest nakładany tak samo jak przy „Cofnij”. Gra czeka na pierwszy rozkaz.
///  - czego się nie da zapisać (np. lecący pocisk), to blokuje zapis – patrz CanSave.
/// </summary>
public sealed partial class GameHistory
{
    private const string SaveMagic = "TRSAVE";
    private const int SaveVersion = 3;   // 2: efekty w toku, kamera, zmienne drzew zachowań; 3: zaznaczenie

    private const char PathSep = '\u0001';
    private const char IdxSep = '\u0002';
    private const char RelSep = '\u0003';
    private const string RootPrefix = "\u0004R";
    private const string SpawnPrefix = "\u0004S";

    private const byte T_Null = 0, T_Skip = 1, T_Bool = 2, T_Int = 3, T_Float = 4, T_String = 5, T_Long = 6, T_Double = 7,
        T_Byte = 8, T_Short = 9, T_UInt = 10, T_ULong = 11, T_Char = 12, T_Enum = 13, T_Struct = 14, T_SceneRef = 15,
        T_Asset = 16, T_Array = 17, T_List = 18, T_Dict = 19, T_Set = 20, T_Obj = 21, T_ObjRef = 22, T_Type = 23,
        T_SByte = 24, T_UShort = 25, T_Decimal = 26;

    private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    // identyfikatory obiektów, które były w scenie na starcie
    private readonly Dictionary<GameObject, string> regIds = new Dictionary<GameObject, string>();
    private readonly Dictionary<string, GameObject> regObjs = new Dictionary<string, GameObject>();

    // ------------------------------------------------------------------
    //  API
    // ------------------------------------------------------------------

    /// <summary>Czy w tej chwili można zapisać grę; jeśli nie – powód dla gracza.</summary>
    public static bool CanSave(out string reason)
    {
        reason = null;
        var h = instance;
        if (h == null) { reason = "Zapisać można tylko w trakcie etapu."; return false; }
        if (h.restoring) { reason = "Poczekaj chwilę i spróbuj ponownie."; return false; }
        if (StageDone) { reason = "Etap jest już ukończony."; return false; }
        return true;
    }

    /// <summary>Stan planszy jako bajty (do pliku). Rzuca wyjątek, gdy zapis się nie uda.</summary>
    public static byte[] SaveState()
    {
        var h = instance;
        if (h == null) throw new InvalidOperationException("Brak sceny gry.");
        var snap = h.Capture();
        using (var ms = new MemoryStream())
        {
            using (var w = new BinaryWriter(ms))
            {
                h.WriteSnapshot(w, snap);
                w.Flush();
                return ms.ToArray();
            }
        }
    }

    /// <summary>
    /// Nakłada stan z pliku na świeżo załadowaną scenę etapu. Korutyna: zajmuje dwie klatki.
    /// Po wczytaniu gra stoi do pierwszego rozkazu (jak po „Cofnij”).
    /// </summary>
    public static IEnumerator LoadState(byte[] data, Action<bool> done)
    {
        var h = instance;
        if (h == null || data == null)
        {
            if (done != null) done(false);
            yield break;
        }

        LoadCtx c = null;
        float savedTime = 0f;
        bool ok = false;
        try
        {
            c = new LoadCtx { r = new BinaryReader(new MemoryStream(data)) };
            if (c.r.ReadString() != SaveMagic) throw new InvalidDataException("To nie jest plik zapisu gry.");
            int ver = c.r.ReadInt32();
            if (ver < 1 || ver > SaveVersion) throw new InvalidDataException("Nieobsługiwana wersja zapisu: " + ver);
            c.version = ver;
            string sceneName = c.r.ReadString();
            int regCount = c.r.ReadInt32();
            savedTime = c.r.ReadSingle();
            if (sceneName != h.scene.name)
                Debug.LogWarning("[Zapis] Zapis pochodzi ze sceny „" + sceneName + "”, a wczytywany jest w „" + h.scene.name + "”.");
            if (regCount != h.regIds.Count)
                Debug.LogWarning("[Zapis] Scena zmieniła się od czasu zapisu (obiektów: " + regCount + " → " + h.regIds.Count +
                                 "). Część stanu może się nie odtworzyć.");
            h.restoring = true;
            h.ReadSpawns(c);
            ok = true;
        }
        catch (Exception ex)
        {
            Debug.LogError("[Zapis] Nie udało się odczytać zapisu: " + ex);
        }
        if (!ok)
        {
            h.restoring = false;
            if (done != null) done(false);
            yield break;
        }

        yield return null;   // Start() dołożonych obiektów

        ok = false;
        if (h != null)
        {
            try
            {
                var snap = h.ReadSnapshot(c, savedTime);
                h.restoring = false;
                h.Restore(snap);
                h.ApplyExtras(c);
                h.undo.Clear();
                h.redo.Clear();
                h.lastTiles.Clear();
                h.forceNext = true;
                h.SetPaused(true);
                h.Purge();
                ok = true;
            }
            catch (Exception ex)
            {
                Debug.LogError("[Zapis] Nie udało się wczytać stanu gry: " + ex);
                h.restoring = false;
            }
        }
        if (done != null) done(ok);
    }

    // ------------------------------------------------------------------
    //  Identyfikatory obiektów sceny
    // ------------------------------------------------------------------

    private void RegisterSceneObjects()
    {
        regIds.Clear();
        regObjs.Clear();
        var roots = new List<Transform>();
        foreach (var g in scene.GetRootGameObjects()) roots.Add(g.transform);
        RegisterLevel(roots, "");
    }

    private void RegisterLevel(List<Transform> siblings, string prefix)
    {
        var counts = new Dictionary<string, int>();
        foreach (var t in siblings)
        {
            int k;
            counts.TryGetValue(t.name, out k);
            counts[t.name] = k + 1;
            string id = prefix + t.name + IdxSep + k;
            regIds[t.gameObject] = id;
            regObjs[id] = t.gameObject;

            int n = t.childCount;
            if (n == 0) continue;
            var kids = new List<Transform>(n);
            for (int i = 0; i < n; i++) kids.Add(t.GetChild(i));
            RegisterLevel(kids, id + PathSep);
        }
    }

    private sealed class RefComparer : IEqualityComparer<object>
    {
        public static readonly RefComparer Instance = new RefComparer();
        bool IEqualityComparer<object>.Equals(object a, object b) { return ReferenceEquals(a, b); }
        int IEqualityComparer<object>.GetHashCode(object o) { return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o); }
    }

    private struct BtVar
    {
        public Behavior behavior;
        public string name;
        public object value;
    }

    private sealed class SaveCtx
    {
        public BinaryWriter w;
        public readonly Dictionary<string, int> strings = new Dictionary<string, int>();
        public readonly Dictionary<GameObject, string> spawnIds = new Dictionary<GameObject, string>();
        public readonly Dictionary<GameObject, string> idCache = new Dictionary<GameObject, string>();
        public readonly Dictionary<object, int> objIds = new Dictionary<object, int>(RefComparer.Instance);
    }

    private sealed class LoadCtx
    {
        public BinaryReader r;
        public int version;
        public bool hasCamera;
        public Vector3 cameraPos;
        public float cameraSize;
        public readonly List<BtVar> btVars = new List<BtVar>();
        public bool hasSelection;
        public readonly List<GameObject> selection = new List<GameObject>();
        public readonly List<string> missingIds = new List<string>();
        public readonly List<string> strings = new List<string>();
        public readonly Dictionary<string, GameObject> spawned = new Dictionary<string, GameObject>();
        public readonly HashSet<GameObject> spawnedSet = new HashSet<GameObject>();
        public readonly Dictionary<string, GameObject> idCache = new Dictionary<string, GameObject>();
        public readonly Dictionary<int, object> objs = new Dictionary<int, object>();
        public readonly Dictionary<Type, Dictionary<string, UnityEngine.Object>> assets =
            new Dictionary<Type, Dictionary<string, UnityEngine.Object>>();
        public readonly Dictionary<string, UnityEngine.Object> preferred = new Dictionary<string, UnityEngine.Object>();
    }

    /// <summary>Identyfikator obiektu sceny albo null (obiekt spoza sceny gry – nie da się go zapisać).</summary>
    private string IdOf(GameObject go, SaveCtx c)
    {
        if (go == null) return null;
        string id;
        if (regIds.TryGetValue(go, out id)) return id;
        if (c.spawnIds.TryGetValue(go, out id)) return id;
        if (c.idCache.TryGetValue(go, out id)) return id;
        if (go.scene != scene) return null;

        var t = go.transform;
        var p = t.parent;
        if (p == null)
        {
            // obiekt utworzony w trakcie gry na najwyższym poziomie (np. „StageGoals”) – po nazwie
            int k = 0;
            foreach (var r in scene.GetRootGameObjects())
            {
                if (r == go) break;
                if (r.name == go.name && !regIds.ContainsKey(r) && !c.spawnIds.ContainsKey(r)) k++;
            }
            id = RootPrefix + go.name + IdxSep + k;
        }
        else
        {
            string pid = IdOf(p.gameObject, c);
            if (pid != null)
            {
                int idx = 0;
                for (int i = 0; i < p.childCount; i++)
                {
                    var ch = p.GetChild(i);
                    if (ch == t) break;
                    if (ch.name == t.name) idx++;
                }
                id = pid + RelSep + t.name + IdxSep + idx;
            }
        }
        c.idCache[go] = id;
        return id;
    }

    private GameObject Resolve(string id, LoadCtx c)
    {
        if (id == null) return null;
        GameObject g;
        if (c.idCache.TryGetValue(id, out g)) return g;

        if (regObjs.TryGetValue(id, out g)) { }
        else if (c.spawned.TryGetValue(id, out g)) { }
        else
        {
            int cut = id.LastIndexOf(RelSep);
            if (cut >= 0)
            {
                var parent = Resolve(id.Substring(0, cut), c);
                if (parent != null) g = FindByNameIndex(ChildrenOf(parent.transform), id.Substring(cut + 1), null);
            }
            else if (id.StartsWith(RootPrefix, StringComparison.Ordinal))
            {
                var roots = new List<Transform>();
                foreach (var r in scene.GetRootGameObjects())
                    if (!regIds.ContainsKey(r) && !c.spawnedSet.Contains(r)) roots.Add(r.transform);
                g = FindByNameIndex(roots, id.Substring(RootPrefix.Length), null);
            }
        }
        if (g == null) g = null;   // obiekt zniszczony → prawdziwy null
        c.idCache[id] = g;
        return g;
    }

    private static List<Transform> ChildrenOf(Transform t)
    {
        var list = new List<Transform>(t.childCount);
        for (int i = 0; i < t.childCount; i++) list.Add(t.GetChild(i));
        return list;
    }

    /// <summary>key = nazwa + IdxSep + numer wśród obiektów o tej samej nazwie.</summary>
    private static GameObject FindByNameIndex(List<Transform> among, string key, object unused)
    {
        int cut = key.LastIndexOf(IdxSep);
        if (cut < 0) return null;
        string name = key.Substring(0, cut);
        int want;
        if (!int.TryParse(key.Substring(cut + 1), out want)) return null;
        int k = 0;
        foreach (var t in among)
        {
            if (t == null || t.name != name) continue;
            if (k == want) return t.gameObject;
            k++;
        }
        return null;
    }

    // ------------------------------------------------------------------
    //  Drobne zapisy / odczyty
    // ------------------------------------------------------------------

    private static void WS(SaveCtx c, string s)
    {
        if (s == null) { c.w.Write(-2); return; }
        int id;
        if (c.strings.TryGetValue(s, out id)) { c.w.Write(id); return; }
        c.strings[s] = c.strings.Count;
        c.w.Write(-1);
        c.w.Write(s);
    }

    private static string RS(LoadCtx c)
    {
        int id = c.r.ReadInt32();
        if (id == -2) return null;
        if (id == -1)
        {
            string s = c.r.ReadString();
            c.strings.Add(s);
            return s;
        }
        return c.strings[id];
    }

    private static void WT(SaveCtx c, Type t) { WS(c, t.AssemblyQualifiedName ?? t.FullName); }
    private static Type RT(LoadCtx c) { return ResolveType(RS(c)); }

    private static readonly Dictionary<string, Type> typeCache = new Dictionary<string, Type>();

    private static Type ResolveType(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        Type t;
        if (typeCache.TryGetValue(name, out t)) return t;
        try { t = Type.GetType(name, false); } catch (Exception) { t = null; }
        if (t == null)
        {
            int comma = name.IndexOf(',');
            string shortName = comma > 0 ? name.Substring(0, comma) : name;
            try { t = UserAssembly.GetType(shortName, false); } catch (Exception) { t = null; }
        }
        typeCache[name] = t;
        return t;
    }

    private static void WV3(BinaryWriter w, Vector3 v) { w.Write(v.x); w.Write(v.y); w.Write(v.z); }
    private static Vector3 RV3(BinaryReader r) { float x = r.ReadSingle(), y = r.ReadSingle(), z = r.ReadSingle(); return new Vector3(x, y, z); }

    private static string FieldKey(FieldInfo f) { return f.DeclaringType.Name + "." + f.Name; }

    private static int IndexAmongType(Component comp)
    {
        var arr = comp.gameObject.GetComponents(comp.GetType());
        for (int i = 0; i < arr.Length; i++)
            if (ReferenceEquals(arr[i], comp)) return i;
        return 0;
    }

    private static bool IsAssetObj(UnityEngine.Object o)
    {
        var go = o as GameObject;
        if (go != null) return !go.scene.IsValid();
        var comp = o as Component;
        if (comp != null) return !comp.gameObject.scene.IsValid();
        return true;
    }

    /// <summary>Dodatkowa cecha zasobu, gdy sama nazwa może się powtarzać (obrazki z różnych arkuszy, kafelki).</summary>
    private static string AssetExtra(UnityEngine.Object o)
    {
        var sp = o as Sprite;
        if (sp != null) return sp.texture != null ? sp.texture.name : "";
        var tile = o as Tile;
        if (tile != null && tile.sprite != null)
            return tile.sprite.name + "|" + (tile.sprite.texture != null ? tile.sprite.texture.name : "");
        return "";
    }

    // ------------------------------------------------------------------
    //  ZAPIS
    // ------------------------------------------------------------------

    private void WriteSnapshot(BinaryWriter w, Snapshot s)
    {
        var c = new SaveCtx { w = w };
        w.Write(SaveMagic);
        w.Write(SaveVersion);
        w.Write(scene.name);
        w.Write(regIds.Count);
        w.Write(s.time);

        // 1) obiekty, których nie było w scenie na starcie (stworzeni żołnierze, resztki) – trzeba je dołożyć
        var spawns = new List<EntitySnap>();
        foreach (var e in s.entities)
        {
            var go = e.go;
            if (go == null || regIds.ContainsKey(go) || go.transform.parent != null) continue;
            bool remains = go.GetComponent<RemainsPickup>() != null;
            if (!remains && !go.name.EndsWith("(Clone)", StringComparison.Ordinal)) continue;
            c.spawnIds[go] = SpawnPrefix + spawns.Count;
            spawns.Add(e);
        }
        w.Write(spawns.Count);
        foreach (var e in spawns)
        {
            var go = e.go;
            w.Write(c.spawnIds[go]);
            w.Write(go.GetComponent<RemainsPickup>() != null);
            string n = go.name;
            if (n.EndsWith("(Clone)", StringComparison.Ordinal)) n = n.Substring(0, n.Length - "(Clone)".Length);
            w.Write(n);
            WV3(w, go.transform.position);
        }

        // 2) obiekty gry
        var ents = new List<EntitySnap>();
        var ids = new List<string>();
        foreach (var e in s.entities)
        {
            if (e.go == null) continue;
            string id = IdOf(e.go, c);
            if (id == null) continue;
            ents.Add(e);
            ids.Add(id);
        }
        w.Write(ents.Count);
        for (int i = 0; i < ents.Count; i++) WriteEntity(c, ents[i], ids[i]);

        // 3) rejestry statyczne
        w.Write(s.statics.Count);
        foreach (var st in s.statics)
        {
            WT(c, st.field.DeclaringType);
            WS(c, st.field.Name);
            WriteVal(c, st.value, 0);
        }

        // 4) kafelki
        var maps = new List<TileSnap>();
        if (s.tilemaps != null)
            foreach (var ts in s.tilemaps)
                if (ts != null && ts.map != null && IdOf(ts.map.gameObject, c) != null) maps.Add(ts);
        w.Write(maps.Count);
        foreach (var ts in maps)
        {
            WS(c, IdOf(ts.map.gameObject, c));
            w.Write(ts.bounds.xMin); w.Write(ts.bounds.yMin); w.Write(ts.bounds.zMin);
            w.Write(ts.bounds.size.x); w.Write(ts.bounds.size.y); w.Write(ts.bounds.size.z);

            var tiles = ts.tiles ?? new TileBase[0];
            var palette = new List<TileBase>();
            var index = new Dictionary<TileBase, int>();
            var idx = new int[tiles.Length];
            for (int i = 0; i < tiles.Length; i++)
            {
                var tile = tiles[i];
                if (tile == null) { idx[i] = -1; continue; }
                int k;
                if (!index.TryGetValue(tile, out k))
                {
                    k = palette.Count;
                    index[tile] = k;
                    palette.Add(tile);
                }
                idx[i] = k;
            }
            w.Write(palette.Count);
            foreach (var tile in palette) WriteVal(c, tile, 0);
            w.Write(idx.Length);
            for (int i = 0; i < idx.Length; i++) w.Write(idx[i]);
        }

        // 5) dane siatki
        if (s.cells == null) w.Write(-1);
        else
        {
            w.Write(s.cells.Length);
            foreach (var cs in s.cells)
            {
                w.Write(cs.pos.x); w.Write(cs.pos.y);
                w.Write(cs.arrowDir.x); w.Write(cs.arrowDir.y);
                w.Write(cs.walkable); w.Write(cs.hard); w.Write(cs.soft); w.Write(cs.deadly); w.Write(cs.slippery);
                w.Write(cs.bridge); w.Write(cs.isSwitch); w.Write(cs.special); w.Write(cs.arrow); w.Write(cs.spike);
                w.Write(cs.build); w.Write(cs.hasButton); w.Write(cs.hasTeleport);
                w.Write(cs.cost);
                WriteVal(c, cs.button, 0);
                WriteVal(c, cs.teleport, 0);
            }
        }

        // 6) graf A*
        if (s.nodeWalkable == null) w.Write(-1);
        else
        {
            int n = s.nodeWalkable.Length;
            w.Write(n);
            for (int i = 0; i < n; i++)
            {
                w.Write(s.nodeWalkable[i]);
                w.Write(s.nodePenalty[i]);
                w.Write(s.nodeTag[i]);
            }
        }

        // 7) efekty w toku (lecący pocisk, palący się lont, płomień, opóźniony wybuch) – z postępem
        var effs = new List<EffectRec>();
        if (s.effects != null)
            foreach (var ef in s.effects)
                if (ef != null && ef.state != null && ResumeFor(ef.state.GetType()) != null) effs.Add(ef);
        w.Write(effs.Count);
        foreach (var ef in effs)
        {
            WT(c, ef.state.GetType());
            object sn;
            try { sn = Snap(ef.state, 0); } catch (Exception) { sn = NotCaptured; }
            WriteVal(c, sn is ObjSnap ? sn : NotCaptured, 0);
        }

        // 8) kamera
        var camCtl = FindFirstObjectByType<CameraController>();
        var cam = camCtl != null ? camCtl.GetComponent<Camera>() : null;
        if (cam == null) cam = Camera.main;
        w.Write(cam != null);
        if (cam != null)
        {
            WV3(w, cam.transform.position);
            w.Write(cam.orthographicSize);
        }

        // 9) zmienne drzew zachowań wrogów (cel, punkt patrolu, numer punktu...)
        var trees = new List<Behavior>();
        foreach (var b in FindObjectsByType<Behavior>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (b == null || b.gameObject.scene != scene || IsRetired(b.gameObject)) continue;
            if (IdOf(b.gameObject, c) != null) trees.Add(b);
        }
        w.Write(trees.Count);
        foreach (var b in trees)
        {
            WS(c, IdOf(b.gameObject, c));
            var same = b.gameObject.GetComponents<Behavior>();
            w.Write(Array.IndexOf(same, b));

            List<SharedVariable> vars = null;
            try { vars = b.GetAllVariables(); } catch (Exception) { vars = null; }
            int count = 0;
            if (vars != null)
                foreach (var v in vars)
                    if (v != null && !string.IsNullOrEmpty(v.Name)) count++;
            w.Write(count);
            if (vars == null) continue;
            foreach (var v in vars)
            {
                if (v == null || string.IsNullOrEmpty(v.Name)) continue;
                WS(c, v.Name);
                object val;
                try { val = v.GetValue(); } catch (Exception) { val = NotCaptured; }
                WriteVal(c, val, 0);
            }
        }

        // 10) zaznaczone jednostki
        var selIds = new List<string>();
        if (SelectionManager.Instance != null)
        {
            foreach (var u in SelectionManager.Instance.GetSelectedUnits())
            {
                if (u == null) continue;
                string sid = IdOf(u.gameObject, c);
                if (sid != null) selIds.Add(sid);
            }
        }
        w.Write(selIds.Count);
        foreach (var sid in selIds) WS(c, sid);
    }

    /// <summary>Identyfikator obiektu w postaci czytelnej dla człowieka (do komunikatów w Console).</summary>
    private static string ReadableId(string id)
    {
        if (id == null) return "(brak)";
        return id.Replace(RootPrefix, "[nowy] ").Replace(SpawnPrefix, "[dołożony] ")
                 .Replace(PathSep.ToString(), " / ").Replace(RelSep.ToString(), " > ").Replace(IdxSep.ToString(), "#");
    }

    /// <summary>Funkcja wznawiająca efekt danego typu: statyczna metoda w klasie efektu, która przyjmuje jego stan.</summary>
    private static Func<object, IEnumerator> ResumeFor(Type stateType)
    {
        var owner = stateType.DeclaringType;
        if (owner == null) return null;
        foreach (var m in owner.GetMethods(DeclaredStatic))
        {
            if (!typeof(IEnumerator).IsAssignableFrom(m.ReturnType)) continue;
            var ps = m.GetParameters();
            if (ps.Length != 1 || ps[0].ParameterType != stateType) continue;
            var method = m;
            return o => (IEnumerator)method.Invoke(null, new object[] { o });
        }
        return null;
    }

    private void ReadExtras(LoadCtx c, Snapshot s)
    {
        var r = c.r;

        // 7) efekty w toku
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            var t = RT(c);
            object v = ReadVal(c, null, false);
            var os = v as ObjSnap;
            if (t == null || os == null || os.target == null) continue;
            bool complete = true;
            foreach (var fv in os.values)
                if (ReferenceEquals(fv, NotCaptured)) { complete = false; break; }
            var resume = ResumeFor(t);
            if (!complete || resume == null)
            {
                Debug.LogWarning("[Zapis] Efekt w toku pominięty przy wczytywaniu: " + t.Name);
                continue;
            }
            object state = Materialize(os);
            if (ReferenceEquals(state, NotCaptured) || state == null) continue;
            s.effects.Add(new EffectRec { state = state, resume = resume });
        }

        // 8) kamera
        c.hasCamera = r.ReadBoolean();
        if (c.hasCamera)
        {
            c.cameraPos = RV3(r);
            c.cameraSize = r.ReadSingle();
        }

        // 9) zmienne drzew zachowań
        n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            var go = Resolve(RS(c), c);
            int idx = r.ReadInt32();
            int count = r.ReadInt32();
            Behavior b = null;
            if (go != null)
            {
                var same = go.GetComponents<Behavior>();
                if (idx >= 0 && idx < same.Length) b = same[idx];
            }
            for (int k = 0; k < count; k++)
            {
                string name = RS(c);
                object val = ReadVal(c, null, true);
                if (b == null || name == null || ReferenceEquals(val, NotCaptured)) continue;
                c.btVars.Add(new BtVar { behavior = b, name = name, value = val });
            }
        }

        // 10) zaznaczone jednostki
        if (c.version >= 3)
        {
            c.hasSelection = true;
            n = r.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                var go = Resolve(RS(c), c);
                if (go != null) c.selection.Add(go);
            }
        }
    }

    /// <summary>Po odtworzeniu planszy: kamera i zmienne drzew zachowań wrogów.</summary>
    private void ApplyExtras(LoadCtx c)
    {
        if (c.hasCamera)
        {
            try
            {
                var ctl = FindFirstObjectByType<CameraController>();
                var cam = ctl != null ? ctl.GetComponent<Camera>() : null;
                if (cam == null) cam = Camera.main;
                if (cam != null)
                {
                    cam.transform.position = c.cameraPos;
                    if (c.cameraSize > 0.01f) cam.orthographicSize = c.cameraSize;
                    if (ctl != null)
                    {
                        // docelowe przybliżenie kamery – inaczej wróciłaby płynnie do poprzedniego
                        var f = typeof(CameraController).GetField("targetZoom", AnyInstance);
                        if (f != null && f.FieldType == typeof(float) && c.cameraSize > 0.01f) f.SetValue(ctl, c.cameraSize);
                    }
                }
            }
            catch (Exception ex) { Debug.LogWarning("[Zapis] Nie udało się ustawić kamery: " + ex.Message); }
        }

        if (c.hasSelection && SelectionManager.Instance != null)
        {
            try
            {
                var sm = SelectionManager.Instance;
                sm.SelectOnly(null);   // czyści zaznaczenie
                foreach (var go in c.selection)
                {
                    if (go == null || !go.activeInHierarchy) continue;
                    var hl = go.GetComponent<SelectableHighlight>();
                    if (hl == null || !hl.isActiveAndEnabled || hl.IsSelected) continue;
                    var hp = go.GetComponent<Health>();
                    if (hp != null && hp.CurrentHP <= 0) continue;
                    sm.ToggleSelection(hl);
                }
            }
            catch (Exception ex) { Debug.LogWarning("[Zapis] Nie udało się odtworzyć zaznaczenia: " + ex.Message); }
        }

        foreach (var bv in c.btVars)
        {
            try
            {
                if (bv.behavior == null) continue;
                var v = bv.behavior.GetVariable(bv.name);
                if (v == null) continue;

                // obiekt pomocniczy tworzony przez samo drzewo (np. punkt „dom” wroga): świeży jest właściwy
                var savedGo = bv.value as GameObject;
                if (savedGo != null && !regIds.ContainsKey(savedGo) && !c.spawnedSet.Contains(savedGo))
                {
                    var curGo = v.GetValue() as GameObject;
                    if (curGo != null) continue;
                }
                v.SetValue(bv.value);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[Zapis] Zmienna „" + bv.name + "” drzewa zachowań nie została odtworzona: " + ex.Message);
            }
        }
    }

    private void WriteEntity(SaveCtx c, EntitySnap e, string id)
    {
        var w = c.w;
        WS(c, id);
        w.Write(e.activeSelf);
        WV3(w, e.pos);
        w.Write(e.rot.x); w.Write(e.rot.y); w.Write(e.rot.z); w.Write(e.rot.w);
        WV3(w, e.scale);

        // włączenie komponentów
        int n = 0;
        for (int i = 0; i < e.comps.Length; i++) if (e.comps[i] != null) n++;
        w.Write(n);
        for (int i = 0; i < e.comps.Length; i++)
        {
            var comp = e.comps[i];
            if (comp == null) continue;
            WT(c, comp.GetType());
            w.Write(IndexAmongType(comp));
            w.Write(e.compEnabled[i]);
        }

        // obrazki
        w.Write(e.renderers.Length);
        for (int i = 0; i < e.renderers.Length; i++)
        {
            var rs = e.renderers[i];
            WS(c, rs.r != null ? IdOf(rs.r.gameObject, c) : null);
            w.Write(rs.enabled); w.Write(rs.flipX); w.Write(rs.flipY);
            w.Write(rs.color.r); w.Write(rs.color.g); w.Write(rs.color.b); w.Write(rs.color.a);
            WriteVal(c, rs.sprite, 0);
        }

        // pola skryptów
        n = 0;
        foreach (var bs in e.behaviours) if (bs.b != null) n++;
        w.Write(n);
        foreach (var bs in e.behaviours)
        {
            if (bs.b == null) continue;
            WT(c, bs.b.GetType());
            w.Write(IndexAmongType(bs.b));
            var fields = bs.plan.fields;
            w.Write(fields.Length);
            for (int i = 0; i < fields.Length; i++)
            {
                WS(c, FieldKey(fields[i]));
                WriteVal(c, bs.values[i], 0);
            }
        }
    }

    private void WriteVal(SaveCtx c, object v, int depth)
    {
        var w = c.w;
        if (v == null) { w.Write(T_Null); return; }
        if (ReferenceEquals(v, NotCaptured) || depth > 16) { w.Write(T_Skip); return; }

        var uo = v as UnityEngine.Object;
        if (!ReferenceEquals(uo, null)) { WriteUObj(c, uo); return; }

        var t = v.GetType();
        if (t.IsEnum)
        {
            long ev;
            try { ev = Convert.ToInt64(v); } catch (Exception) { w.Write(T_Skip); return; }
            w.Write(T_Enum); WT(c, t); w.Write(ev);
            return;
        }

        switch (Type.GetTypeCode(t))
        {
            case TypeCode.Boolean: w.Write(T_Bool); w.Write((bool)v); return;
            case TypeCode.Int32: w.Write(T_Int); w.Write((int)v); return;
            case TypeCode.Single: w.Write(T_Float); w.Write((float)v); return;
            case TypeCode.String: w.Write(T_String); w.Write((string)v); return;
            case TypeCode.Int64: w.Write(T_Long); w.Write((long)v); return;
            case TypeCode.Double: w.Write(T_Double); w.Write((double)v); return;
            case TypeCode.Byte: w.Write(T_Byte); w.Write((byte)v); return;
            case TypeCode.Int16: w.Write(T_Short); w.Write((short)v); return;
            case TypeCode.UInt32: w.Write(T_UInt); w.Write((uint)v); return;
            case TypeCode.UInt64: w.Write(T_ULong); w.Write((ulong)v); return;
            case TypeCode.Char: w.Write(T_Char); w.Write((int)(char)v); return;
            case TypeCode.SByte: w.Write(T_SByte); w.Write((sbyte)v); return;
            case TypeCode.UInt16: w.Write(T_UShort); w.Write((ushort)v); return;
            case TypeCode.Decimal: w.Write(T_Decimal); w.Write((decimal)v); return;
            case TypeCode.Object: break;
            default: w.Write(T_Skip); return;
        }

        var ty = v as Type;
        if (ty != null) { w.Write(T_Type); WT(c, ty); return; }

        var asnap = v as ArraySnap;
        if (asnap != null) { WriteArray(c, asnap.copy, depth); return; }
        var arr = v as Array;
        if (arr != null) { WriteArray(c, arr, depth); return; }

        var ls = v as ListSnap;
        if (ls != null)
        {
            w.Write(T_List); WT(c, ls.type); w.Write(ls.items.Length);
            for (int i = 0; i < ls.items.Length; i++) WriteVal(c, ls.items[i], depth + 1);
            return;
        }

        var ds = v as DictSnap;
        if (ds != null)
        {
            w.Write(T_Dict); WT(c, ds.type); w.Write(ds.keys.Length);
            for (int i = 0; i < ds.keys.Length; i++)
            {
                WriteVal(c, ds.keys[i], depth + 1);
                WriteVal(c, ds.values[i], depth + 1);
            }
            return;
        }

        var ss = v as SetSnap;
        if (ss != null)
        {
            w.Write(T_Set); WT(c, ss.type); w.Write(ss.items.Length);
            for (int i = 0; i < ss.items.Length; i++) WriteVal(c, ss.items[i], depth + 1);
            return;
        }

        var os = v as ObjSnap;
        if (os != null)
        {
            if (os.target == null) { w.Write(T_Null); return; }
            int id;
            if (c.objIds.TryGetValue(os.target, out id)) { w.Write(T_ObjRef); w.Write(id); return; }
            id = c.objIds.Count;
            c.objIds[os.target] = id;
            w.Write(T_Obj); w.Write(id); WT(c, os.target.GetType()); w.Write(os.fields.Length);
            for (int i = 0; i < os.fields.Length; i++)
            {
                WS(c, FieldKey(os.fields[i]));
                WriteVal(c, os.values[i], depth + 1);
            }
            return;
        }

        if (t.IsValueType) { WriteStruct(c, v, t, depth); return; }

        // „goła” lista / słownik / obiekt z danymi (np. element tablicy) – ta sama droga co pola skryptów
        if (v is IDictionary || v is IList || IsHashSet(t) || IsPoco(t))
        {
            int already;
            if (c.objIds.TryGetValue(v, out already)) { w.Write(T_ObjRef); w.Write(already); return; }
            object sn;
            try { sn = Snap(v, 0); } catch (Exception) { sn = null; }
            if (sn is ListSnap || sn is DictSnap || sn is SetSnap || sn is ObjSnap) { WriteVal(c, sn, depth + 1); return; }
        }

        w.Write(T_Skip);   // obiekt, którego nie umiemy zapisać – po wczytaniu pole zostaje jak w świeżej scenie
    }

    private void WriteArray(SaveCtx c, Array arr, int depth)
    {
        var w = c.w;
        var et = arr.GetType().GetElementType();
        if (arr.Rank != 1 || et == null) { w.Write(T_Skip); return; }
        w.Write(T_Array); WT(c, et); w.Write(arr.Length);
        for (int i = 0; i < arr.Length; i++) WriteVal(c, arr.GetValue(i), depth + 1);
    }

    private void WriteStruct(SaveCtx c, object v, Type t, int depth)
    {
        var w = c.w;
        if (t.Namespace != null && t.Namespace.StartsWith("Unity.Collections", StringComparison.Ordinal)) { w.Write(T_Skip); return; }
        var fields = t.GetFields(AnyInstance);
        foreach (var f in fields)
        {
            var ft = f.FieldType;
            if (ft.IsPointer || ft == typeof(IntPtr) || ft == typeof(UIntPtr) || typeof(Delegate).IsAssignableFrom(ft))
            {
                w.Write(T_Skip);
                return;
            }
        }
        w.Write(T_Struct); WT(c, t); w.Write(fields.Length);
        foreach (var f in fields)
        {
            WS(c, f.Name);
            object fv;
            try { fv = f.GetValue(v); } catch (Exception) { fv = NotCaptured; }
            WriteVal(c, fv, depth + 1);
        }
    }

    private void WriteUObj(SaveCtx c, UnityEngine.Object uo)
    {
        var w = c.w;
        if (uo == null) { w.Write(T_Null); return; }   // obiekt zniszczony

        var comp = uo as Component;
        var go = comp != null ? comp.gameObject : uo as GameObject;
        if (go != null && go.scene.IsValid())
        {
            string id = IdOf(go, c);
            if (id == null) { w.Write(T_Skip); return; }
            w.Write(T_SceneRef);
            WS(c, id);
            if (comp != null)
            {
                WT(c, comp.GetType());
                w.Write(IndexAmongType(comp));
            }
            else WS(c, null);
            return;
        }

        w.Write(T_Asset);
        WT(c, uo.GetType());
        WS(c, uo.name);
        WS(c, AssetExtra(uo));
    }

    // ------------------------------------------------------------------
    //  ODCZYT
    // ------------------------------------------------------------------

    private void ReadSpawns(LoadCtx c)
    {
        var r = c.r;
        int n = r.ReadInt32();
        GameObject[] prefabs = null;
        for (int i = 0; i < n; i++)
        {
            string id = r.ReadString();
            bool remains = r.ReadBoolean();
            string prefabName = r.ReadString();
            Vector3 pos = RV3(r);

            GameObject go = null;
            try
            {
                if (remains)
                {
                    var tl = TileLogicManager.Instance;
                    if (tl != null && tl.groundTilemap != null)
                    {
                        var cell = tl.groundTilemap.WorldToCell(pos);
                        var rp = RemainsPickup.SpawnAt(new Vector2Int(cell.x, cell.y), null);
                        if (rp != null) go = rp.gameObject;
                    }
                }
                else
                {
                    if (prefabs == null) prefabs = Resources.FindObjectsOfTypeAll<GameObject>();
                    GameObject prefab = null;
                    foreach (var p in prefabs)
                    {
                        if (p == null || p.scene.IsValid() || p.transform.parent != null || p.name != prefabName) continue;
                        prefab = p;
                        break;
                    }
                    if (prefab != null) go = Instantiate(prefab, pos, Quaternion.identity);
                    else Debug.LogWarning("[Zapis] Nie znaleziono prefabu „" + prefabName + "” – obiekt z zapisu pominięty.");
                }
            }
            catch (Exception ex)
            {
                Debug.LogError("[Zapis] Nie udało się odtworzyć obiektu „" + prefabName + "”: " + ex);
            }

            if (go != null)
            {
                c.spawned[id] = go;
                c.spawnedSet.Add(go);
            }
        }
    }

    private Snapshot ReadSnapshot(LoadCtx c, float savedTime)
    {
        var r = c.r;
        var s = new Snapshot { time = savedTime, effects = new List<EffectRec>() };

        // kafelki obecne w świeżej scenie mają pierwszeństwo przy szukaniu zasobu po nazwie
        foreach (var tm in FindObjectsByType<Tilemap>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (tm == null || tm.gameObject.scene != scene) continue;
            foreach (var tile in tm.GetTilesBlock(tm.cellBounds))
            {
                if (tile == null) continue;
                string key = tile.GetType().FullName + "\n" + tile.name + "\n" + AssetExtra(tile);
                if (!c.preferred.ContainsKey(key)) c.preferred[key] = tile;
            }
        }

        // 2) obiekty gry
        int n = r.ReadInt32();
        s.entities = new List<EntitySnap>(n);
        int missing = 0;
        for (int i = 0; i < n; i++)
        {
            var e = ReadEntity(c);
            if (e.go != null) s.entities.Add(e);
            else missing++;
        }
        if (missing > 0)
            Debug.LogWarning("[Zapis] Obiektów z zapisu nieodnalezionych w scenie: " + missing + " → " + string.Join(", ", c.missingIds));

        // 3) rejestry statyczne
        n = r.ReadInt32();
        s.statics = new List<StaticSnap>(n);
        for (int i = 0; i < n; i++)
        {
            var t = RT(c);
            string fn = RS(c);
            FieldInfo f = null;
            object hint = null;
            if (t != null && fn != null)
            {
                f = t.GetField(fn, DeclaredStatic);
                if (f != null)
                {
                    try { hint = f.GetValue(null); } catch (Exception) { hint = null; }
                }
            }
            object val = ReadVal(c, hint, false);
            if (f != null) s.statics.Add(new StaticSnap { field = f, value = val });
        }

        // 4) kafelki
        n = r.ReadInt32();
        s.tilemaps = new List<TileSnap>(n);
        for (int i = 0; i < n; i++)
        {
            var mgo = Resolve(RS(c), c);
            int x = r.ReadInt32(), y = r.ReadInt32(), z = r.ReadInt32();
            int sx = r.ReadInt32(), sy = r.ReadInt32(), sz = r.ReadInt32();
            int pc = r.ReadInt32();
            var palette = new TileBase[pc];
            bool bad = false;
            for (int k = 0; k < pc; k++)
            {
                object tv = ReadVal(c, null, true);
                palette[k] = tv as TileBase;
                if (palette[k] == null) bad = true;
            }
            int tc = r.ReadInt32();
            var tiles = new TileBase[tc];
            for (int k = 0; k < tc; k++)
            {
                int ix = r.ReadInt32();
                tiles[k] = ix >= 0 && ix < pc ? palette[ix] : null;
            }
            var map = mgo != null ? mgo.GetComponent<Tilemap>() : null;
            if (map == null || bad)
            {
                Debug.LogWarning("[Zapis] Mapa kafelków pominięta przy wczytywaniu" + (mgo != null ? ": " + mgo.name : "") +
                                 (bad ? " (nie znaleziono kafelka)" : ""));
                continue;
            }
            s.tilemaps.Add(new TileSnap { map = map, bounds = new BoundsInt(x, y, z, sx, sy, sz), tiles = tiles });
        }

        // 5) dane siatki
        n = r.ReadInt32();
        if (n >= 0)
        {
            var tl = TileLogicManager.Instance;
            var grid = tl != null ? tl.gridData : null;
            var cells = new List<CellSnap>(n);
            for (int i = 0; i < n; i++)
            {
                var cs = new CellSnap();
                int px = r.ReadInt32(), py = r.ReadInt32();
                cs.pos = new Vector2Int(px, py);
                int ax = r.ReadInt32(), ay = r.ReadInt32();
                cs.arrowDir = new Vector2Int(ax, ay);
                cs.walkable = r.ReadBoolean(); cs.hard = r.ReadBoolean(); cs.soft = r.ReadBoolean(); cs.deadly = r.ReadBoolean();
                cs.slippery = r.ReadBoolean(); cs.bridge = r.ReadBoolean(); cs.isSwitch = r.ReadBoolean(); cs.special = r.ReadBoolean();
                cs.arrow = r.ReadBoolean(); cs.spike = r.ReadBoolean(); cs.build = r.ReadBoolean();
                cs.hasButton = r.ReadBoolean(); cs.hasTeleport = r.ReadBoolean();
                cs.cost = r.ReadSingle();

                GridData.CellData cell = null;
                if (grid != null && grid.cells != null) grid.cells.TryGetValue(cs.pos, out cell);

                object bo = ReadVal(c, cell != null ? cell.button : null, true);
                object to = ReadVal(c, cell != null ? cell.teleport : null, true);
                if (grid == null || grid.cells == null) continue;

                if (cell == null) cell = new GridData.CellData();
                cs.cell = cell;
                cs.button = ReferenceEquals(bo, NotCaptured) ? cell.button : bo as ButtonBase;
                cs.teleport = ReferenceEquals(to, NotCaptured) ? cell.teleport : to as TeleportBase;
                cells.Add(cs);
            }
            if (grid != null && grid.cells != null)
            {
                s.grid = grid;
                s.cells = cells.ToArray();
            }
        }

        // 6) graf A*
        n = r.ReadInt32();
        if (n >= 0)
        {
            s.nodeWalkable = new bool[n];
            s.nodePenalty = new uint[n];
            s.nodeTag = new uint[n];
            for (int i = 0; i < n; i++)
            {
                s.nodeWalkable[i] = r.ReadBoolean();
                s.nodePenalty[i] = r.ReadUInt32();
                s.nodeTag[i] = r.ReadUInt32();
            }
        }

        if (c.version >= 2) ReadExtras(c, s);
        return s;
    }

    private EntitySnap ReadEntity(LoadCtx c)
    {
        var r = c.r;
        string entityId = RS(c);
        var go = Resolve(entityId, c);
        if (go == null) c.missingIds.Add(ReadableId(entityId));
        var e = new EntitySnap { go = go, behaviours = new List<BehSnap>(4) };
        e.activeSelf = r.ReadBoolean();
        e.pos = RV3(r);
        float qx = r.ReadSingle(), qy = r.ReadSingle(), qz = r.ReadSingle(), qw = r.ReadSingle();
        e.rot = new Quaternion(qx, qy, qz, qw);
        e.scale = RV3(r);

        int n = r.ReadInt32();
        var comps = new List<Component>(n);
        var enabled = new List<bool>(n);
        for (int i = 0; i < n; i++)
        {
            var t = RT(c);
            int idx = r.ReadInt32();
            bool on = r.ReadBoolean();
            if (go == null || t == null) continue;
            var arr = go.GetComponents(t);
            if (idx < arr.Length && arr[idx] != null)
            {
                comps.Add(arr[idx]);
                enabled.Add(on);
            }
        }
        e.comps = comps.ToArray();
        e.compEnabled = enabled.ToArray();

        n = r.ReadInt32();
        var rends = new List<RendSnap>(n);
        for (int i = 0; i < n; i++)
        {
            var rgo = Resolve(RS(c), c);
            bool on = r.ReadBoolean(), fx = r.ReadBoolean(), fy = r.ReadBoolean();
            float cr = r.ReadSingle(), cg = r.ReadSingle(), cb = r.ReadSingle(), ca = r.ReadSingle();
            var sr = rgo != null ? rgo.GetComponent<SpriteRenderer>() : null;
            object sp = ReadVal(c, sr != null ? sr.sprite : null, true);
            if (sr == null) continue;
            rends.Add(new RendSnap
            {
                r = sr, enabled = on, flipX = fx, flipY = fy, color = new Color(cr, cg, cb, ca),
                sprite = ReferenceEquals(sp, NotCaptured) ? sr.sprite : sp as Sprite
            });
        }
        e.renderers = rends.ToArray();

        n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            var t = RT(c);
            int idx = r.ReadInt32();
            int nf = r.ReadInt32();

            MonoBehaviour b = null;
            if (go != null && t != null)
            {
                var arr = go.GetComponents(t);
                if (idx < arr.Length) b = arr[idx] as MonoBehaviour;
            }
            TypePlan plan = b != null ? PlanFor(b.GetType()) : null;
            object[] values = null;
            Dictionary<string, int> byKey = null;
            if (plan != null)
            {
                values = new object[plan.fields.Length];
                byKey = new Dictionary<string, int>(plan.fields.Length);
                for (int k = 0; k < values.Length; k++)
                {
                    values[k] = NotCaptured;
                    byKey[FieldKey(plan.fields[k])] = k;
                }
            }

            for (int k = 0; k < nf; k++)
            {
                string key = RS(c);
                int fi = -1;
                object hint = null;
                if (byKey != null && key != null && byKey.TryGetValue(key, out fi))
                {
                    try { hint = plan.fields[fi].GetValue(b); } catch (Exception) { hint = null; }
                }
                else fi = -1;
                object val = ReadVal(c, hint, false);
                if (fi >= 0) values[fi] = val;
            }
            if (b != null) e.behaviours.Add(new BehSnap { b = b, plan = plan, values = values });
        }
        return e;
    }

    /// <summary>
    /// Odczyt jednej wartości. hint = bieżąca wartość w świeżej scenie (pomaga trafić w ten sam zasób / obiekt).
    /// raw = potrzebna gotowa wartość (element tablicy, pole struktury), a nie zapis do późniejszego odtworzenia.
    /// Zwraca NotCaptured, gdy wartości nie da się odtworzyć – wtedy pole zostaje bez zmian.
    /// </summary>
    private object ReadVal(LoadCtx c, object hint, bool raw)
    {
        var r = c.r;
        byte tag = r.ReadByte();
        switch (tag)
        {
            case T_Null: return null;
            case T_Skip: return NotCaptured;
            case T_Bool: return r.ReadBoolean();
            case T_Int: return r.ReadInt32();
            case T_Float: return r.ReadSingle();
            case T_String: return r.ReadString();
            case T_Long: return r.ReadInt64();
            case T_Double: return r.ReadDouble();
            case T_Byte: return r.ReadByte();
            case T_Short: return r.ReadInt16();
            case T_UInt: return r.ReadUInt32();
            case T_ULong: return r.ReadUInt64();
            case T_Char: return (char)r.ReadInt32();
            case T_SByte: return r.ReadSByte();
            case T_UShort: return r.ReadUInt16();
            case T_Decimal: return r.ReadDecimal();

            case T_Enum:
            {
                var t = RT(c);
                long ev = r.ReadInt64();
                if (t == null || !t.IsEnum) return NotCaptured;
                return Enum.ToObject(t, ev);
            }

            case T_Type:
            {
                var t = RT(c);
                return t != null ? (object)t : NotCaptured;
            }

            case T_SceneRef:
            {
                string id = RS(c);
                string tn = RS(c);
                int idx = tn != null ? r.ReadInt32() : 0;
                var go = Resolve(id, c);
                if (go == null) return NotCaptured;
                if (tn == null) return go;
                var t = ResolveType(tn);
                if (t == null) return NotCaptured;
                var arr = go.GetComponents(t);
                return idx < arr.Length && arr[idx] != null ? (object)arr[idx] : NotCaptured;
            }

            case T_Asset:
            {
                var t = RT(c);
                string name = RS(c);
                string extra = RS(c);
                if (t == null) return NotCaptured;
                var ho = hint as UnityEngine.Object;
                if (ho != null && ho.GetType() == t && ho.name == name && IsAssetObj(ho) && AssetExtra(ho) == extra) return ho;
                var found = FindAsset(c, t, name, extra);
                return found != null ? (object)found : NotCaptured;
            }

            case T_Struct:
            {
                var t = RT(c);
                int n = r.ReadInt32();
                object boxed = null;
                bool bad = t == null || !t.IsValueType;
                if (!bad)
                {
                    try { boxed = Activator.CreateInstance(t); } catch (Exception) { bad = true; }
                }
                for (int i = 0; i < n; i++)
                {
                    string fn = RS(c);
                    object val = ReadVal(c, null, true);
                    if (bad) continue;
                    if (ReferenceEquals(val, NotCaptured)) { bad = true; continue; }
                    var f = t.GetField(fn, AnyInstance);
                    if (f == null) continue;
                    try { f.SetValue(boxed, val); } catch (Exception) { bad = true; }
                }
                return bad ? NotCaptured : boxed;
            }

            case T_Array:
            {
                var et = RT(c);
                int n = r.ReadInt32();
                Array arr = null;
                bool bad = et == null;
                if (!bad)
                {
                    try { arr = Array.CreateInstance(et, n); } catch (Exception) { bad = true; }
                }
                var existing = hint as Array;
                if (existing != null && existing.Rank != 1) existing = null;
                for (int i = 0; i < n; i++)
                {
                    object h = existing != null && i < existing.Length ? existing.GetValue(i) : null;
                    object val = ReadVal(c, h, true);
                    if (bad) continue;
                    if (ReferenceEquals(val, NotCaptured)) { bad = true; continue; }
                    try { arr.SetValue(val, i); } catch (Exception) { bad = true; }
                }
                if (bad) return NotCaptured;
                return raw ? (object)arr : new ArraySnap { copy = arr };
            }

            case T_List:
            {
                var t = RT(c);
                int n = r.ReadInt32();
                var items = new object[n];
                var existing = hint as IList;
                bool bad = t == null;
                for (int i = 0; i < n; i++)
                {
                    object h = existing != null && i < existing.Count ? existing[i] : null;
                    items[i] = ReadVal(c, h, false);
                    if (ReferenceEquals(items[i], NotCaptured)) bad = true;
                }
                if (bad) return NotCaptured;
                var ls = new ListSnap { type = t, items = items };
                return raw ? Materialize(ls) : ls;
            }

            case T_Dict:
            {
                var t = RT(c);
                int n = r.ReadInt32();
                var keys = new List<object>(n);
                var values = new List<object>(n);
                var existing = hint as IDictionary;
                for (int i = 0; i < n; i++)
                {
                    object key = ReadVal(c, null, true);
                    object h = null;
                    if (existing != null && key != null && !ReferenceEquals(key, NotCaptured))
                    {
                        try { if (existing.Contains(key)) h = existing[key]; } catch (Exception) { h = null; }
                    }
                    object val = ReadVal(c, h, false);
                    // wpis, którego nie da się odtworzyć (np. obiekt spoza sceny), pomijamy – reszta rejestru zostaje
                    if (key == null || ReferenceEquals(key, NotCaptured) || ReferenceEquals(val, NotCaptured)) continue;
                    keys.Add(key);
                    values.Add(val);
                }
                if (t == null) return NotCaptured;
                var ds = new DictSnap { type = t, keys = keys.ToArray(), values = values.ToArray() };
                return raw ? Materialize(ds) : ds;
            }

            case T_Set:
            {
                var t = RT(c);
                int n = r.ReadInt32();
                var items = new List<object>(n);
                for (int i = 0; i < n; i++)
                {
                    object val = ReadVal(c, null, true);
                    if (ReferenceEquals(val, NotCaptured)) continue;
                    items.Add(val);
                }
                if (t == null) return NotCaptured;
                var ss = new SetSnap { type = t, items = items.ToArray() };
                return raw ? Materialize(ss) : ss;
            }

            case T_Obj:
            {
                int id = r.ReadInt32();
                var t = RT(c);
                int n = r.ReadInt32();

                object target = null;
                if (t != null)
                {
                    if (hint != null && hint.GetType() == t && !(hint is UnityEngine.Object)) target = hint;
                    else
                    {
                        try { target = Activator.CreateInstance(t, true); } catch (Exception) { target = null; }
                    }
                }
                var os = new ObjSnap { target = target, fields = new FieldInfo[0], values = new object[0] };
                c.objs[id] = target != null ? (object)os : NotCaptured;

                FieldInfo[] all = target != null ? PocoFieldsOf(t) : null;
                var fl = new List<FieldInfo>(n);
                var vl = new List<object>(n);
                for (int i = 0; i < n; i++)
                {
                    string key = RS(c);
                    FieldInfo f = null;
                    if (all != null)
                    {
                        for (int k = 0; k < all.Length; k++)
                            if (FieldKey(all[k]) == key) { f = all[k]; break; }
                    }
                    object fh = null;
                    if (f != null)
                    {
                        try { fh = f.GetValue(target); } catch (Exception) { fh = null; }
                    }
                    object val = ReadVal(c, fh, false);
                    if (f != null) { fl.Add(f); vl.Add(val); }
                }
                os.fields = fl.ToArray();
                os.values = vl.ToArray();
                if (target == null) return NotCaptured;
                return raw ? Materialize(os) : os;
            }

            case T_ObjRef:
            {
                int id = r.ReadInt32();
                object o;
                if (!c.objs.TryGetValue(id, out o)) return NotCaptured;
                var os = o as ObjSnap;
                if (os != null && raw) return os.target;
                return o;
            }
        }
        throw new InvalidDataException("Uszkodzony zapis gry (znacznik " + tag + ").");
    }

    /// <summary>Gotowa wartość z zapisu kolekcji / obiektu (nowy obiekt, bez ruszania tego ze świeżej sceny).</summary>
    private static object Materialize(object snap)
    {
        try { return Unsnap(snap, null); }
        catch (Exception) { return NotCaptured; }
    }

    private static UnityEngine.Object FindAsset(LoadCtx c, Type t, string name, string extra)
    {
        if (name == null) return null;
        UnityEngine.Object o;
        if (c.preferred.TryGetValue(t.FullName + "\n" + name + "\n" + extra, out o) && o != null) return o;

        Dictionary<string, UnityEngine.Object> map;
        if (!c.assets.TryGetValue(t, out map))
        {
            map = new Dictionary<string, UnityEngine.Object>();
            UnityEngine.Object[] all;
            try { all = Resources.FindObjectsOfTypeAll(t); } catch (Exception) { all = new UnityEngine.Object[0]; }
            foreach (var a in all)
            {
                if (a == null || !IsAssetObj(a)) continue;
                string key = a.name + "\n" + AssetExtra(a);
                if (!map.ContainsKey(key)) map[key] = a;
            }
            c.assets[t] = map;
        }
        return map.TryGetValue(name + "\n" + extra, out o) && o != null ? o : null;
    }
}
