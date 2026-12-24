using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Ścieżki do obiektów: w obrębie jednego obiektu („Route/Point 1”) i w scenie („Grid/Switches”).</summary>
public static class StagePath
{
    /// <summary>Ścieżka od root do t; "" = sam root. Rodzeństwo o tej samej nazwie: „Nazwa[1]”, „Nazwa[2]”…</summary>
    public static string Relative(Transform root, Transform t)
    {
        if (t == null || root == null || t == root) return "";
        var parts = new List<string>();
        for (var cur = t; cur != null && cur != root; cur = cur.parent)
            parts.Add(Segment(cur));
        parts.Reverse();
        return string.Join("/", parts);
    }

    private static string Segment(Transform t)
    {
        var p = t.parent;
        if (p == null) return t.name;
        int k = 0;
        for (int i = 0; i < p.childCount; i++)
        {
            var ch = p.GetChild(i);
            if (ch == t) break;
            if (ch.name == t.name) k++;
        }
        return k == 0 ? t.name : t.name + "[" + k + "]";
    }

    public static Transform Find(Transform root, string path)
    {
        if (root == null) return null;
        if (string.IsNullOrEmpty(path)) return root;
        var cur = root;
        foreach (var seg in path.Split('/'))
        {
            cur = Child(cur, seg);
            if (cur == null) return null;
        }
        return cur;
    }

    private static Transform Child(Transform parent, string seg)
    {
        // najpierw dokładna nazwa, potem „Nazwa[k]”
        for (int i = 0; i < parent.childCount; i++)
            if (parent.GetChild(i).name == seg) return parent.GetChild(i);

        int open = seg.LastIndexOf('[');
        if (open <= 0 || !seg.EndsWith("]", StringComparison.Ordinal)) return null;
        int want;
        if (!int.TryParse(seg.Substring(open + 1, seg.Length - open - 2), out want)) return null;
        string name = seg.Substring(0, open);
        int k = 0;
        for (int i = 0; i < parent.childCount; i++)
        {
            var ch = parent.GetChild(i);
            if (ch.name != name) continue;
            if (k == want) return ch;
            k++;
        }
        return null;
    }

    /// <summary>Pełna ścieżka obiektu w scenie, np. „Grid/Switches”.</summary>
    public static string InScene(Transform t)
    {
        if (t == null) return "";
        var parts = new List<string>();
        for (var cur = t; cur != null; cur = cur.parent) parts.Add(cur.name);
        parts.Reverse();
        return string.Join("/", parts);
    }

    public static GameObject FindInScene(Scene scene, string path)
    {
        if (string.IsNullOrEmpty(path) || !scene.IsValid()) return null;
        int cut = path.IndexOf('/');
        string rootName = cut < 0 ? path : path.Substring(0, cut);
        foreach (var r in scene.GetRootGameObjects())
        {
            if (r.name != rootName) continue;
            if (cut < 0) return r.gameObject;
            var t = Find(r.transform, path.Substring(cut + 1));
            if (t != null) return t.gameObject;
        }
        return null;
    }
}

/// <summary>
/// USTAWIENIA OBIEKTÓW ETAPU. Zamienia pola skryptów (i kilka właściwości obrazka, dźwięku, obiektu, pozycji) na wartości
/// zapisywane w pliku etapu i z powrotem – bez osobnego kodu dla każdego rodzaju obiektu.
///
///  - Capture: porównuje obiekt ze sceny z jego prefabem i zwraca tylko to, co się różni (eksport sceny).
///  - Apply: nakłada zapisane ustawienia na świeżo utworzony obiekt z prefabu (wczytanie etapu).
///
/// Zapisywane są te same pola, które zapisuje Unity: publiczne albo oznaczone [SerializeField].
/// Odwołania: do zasobów – kluczem z katalogu ({"$asset": …}), do własnych podobiektów ({"$self": …}),
/// do innych obiektów etapu – numerem ({"$obj": …}), do stałych obiektów sceny – ścieżką ({"$scene": …}).
/// Nowy skrypt z polami nie wymaga tu żadnych zmian.
/// </summary>
public static class StageCodec
{
    public sealed class Context
    {
        public StageCatalog catalog;
        public int world = -1;

        /// <summary>Obiekt, którego ustawienia czytamy / ustawiamy (odwołania do jego podobiektów to „$self”).</summary>
        public Transform selfRoot;

        /// <summary>Zapis: klucz zasobu. Edytor podaje tu funkcję, która dopisuje brakujący zasób do katalogu.</summary>
        public Func<UnityEngine.Object, string> assetKey;

        /// <summary>Zapis: obiekty etapu (obiekt główny → numer), żeby zapisać odwołanie do innego obiektu.</summary>
        public Dictionary<Transform, int> objectRoots;

        /// <summary>Odczyt: numer → obiekt etapu.</summary>
        public Func<int, GameObject> objectById;

        /// <summary>Odczyt: stały obiekt sceny po ścieżce (np. tilemapa „Grid/Bridges”).</summary>
        public Func<string, GameObject> findInScene;

        /// <summary>Zapis: czy podobiekt został dodany w scenie (nie pochodzi z prefabu). Bez tego – dopasowanie po nazwie.</summary>
        public Func<Transform, bool> isAddedChild;

        /// <summary>Porównywanie: zasoby rozpoznajemy po tożsamości, bez nadawania kluczy.</summary>
        public bool compareMode;

        public string label = "";
        public List<string> warnings = new List<string>();

        public void Warn(string text)
        {
            string full = string.IsNullOrEmpty(label) ? text : label + ": " + text;
            if (warnings.Count < 300 && !warnings.Contains(full)) warnings.Add(full);
        }

        public Context ForRoot(Transform root, bool compare)
        {
            return new Context
            {
                catalog = catalog, selfRoot = root, assetKey = assetKey, objectRoots = objectRoots,
                objectById = objectById, findInScene = findInScene, isAddedChild = isAddedChild, compareMode = compare,
                label = label, warnings = warnings
            };
        }
    }

    /// <summary>Wynik Decode, gdy wartości nie da się odczytać (pole zostaje bez zmian).</summary>
    public static readonly object Failed = new object();

    private static readonly Assembly UserAssembly = typeof(StageCodec).Assembly;
    private static readonly Dictionary<Type, FieldInfo[]> fieldCache = new Dictionary<Type, FieldInfo[]>();

    private const BindingFlags Declared =
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    public static bool IsUserType(Type t) { return t != null && t.Assembly == UserAssembly; }

    // ------------------------------------------------------------------
    //  Które pola
    // ------------------------------------------------------------------

    /// <summary>Pola zapisywane przez Unity (publiczne albo [SerializeField]) w skryptach gry, od klasy bazowej w dół.</summary>
    public static FieldInfo[] SerializedFields(Type t)
    {
        FieldInfo[] r;
        if (fieldCache.TryGetValue(t, out r)) return r;

        var chain = new List<Type>();
        for (var c = t; c != null && c.Assembly == UserAssembly; c = c.BaseType) chain.Add(c);
        chain.Reverse();

        var list = new List<FieldInfo>();
        foreach (var c in chain)
        {
            foreach (var f in c.GetFields(Declared))
            {
                if (f.IsLiteral || f.IsInitOnly || f.IsNotSerialized) continue;
                if (!f.IsPublic && !f.IsDefined(typeof(SerializeField), false)) continue;
                if (!Supported(f.FieldType, 0)) continue;
                list.Add(f);
            }
        }
        r = list.ToArray();
        fieldCache[t] = r;
        return r;
    }

    public static FieldInfo FindField(Type t, string name)
    {
        foreach (var f in SerializedFields(t))
            if (f.Name == name) return f;
        return null;
    }

    private static bool IsNumber(Type t)
    {
        return t == typeof(int) || t == typeof(float) || t == typeof(double) || t == typeof(long) || t == typeof(uint) ||
               t == typeof(short) || t == typeof(ushort) || t == typeof(byte) || t == typeof(sbyte) || t == typeof(ulong);
    }

    private static bool IsUnityStruct(Type t)
    {
        return t == typeof(Vector2) || t == typeof(Vector3) || t == typeof(Vector4) || t == typeof(Vector2Int) ||
               t == typeof(Vector3Int) || t == typeof(Quaternion) || t == typeof(Color) || t == typeof(Color32) ||
               t == typeof(Rect) || t == typeof(LayerMask);
    }

    private static bool IsList(Type t)
    {
        return t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>);
    }

    private static Type ElementType(Type t)
    {
        if (t.IsArray) return t.GetElementType();
        if (IsList(t)) return t.GetGenericArguments()[0];
        return null;
    }

    /// <summary>Zwykła klasa albo struktura z danymi ([Serializable]) z naszych skryptów, np. krok cyklu klocka.</summary>
    private static bool IsDataClass(Type t)
    {
        return t.Assembly == UserAssembly && t.IsSerializable && !t.IsEnum && !t.IsPrimitive && !t.IsAbstract &&
               !t.IsGenericType && !t.IsArray && !typeof(UnityEngine.Object).IsAssignableFrom(t) &&
               !typeof(Delegate).IsAssignableFrom(t);
    }

    private static bool Supported(Type t, int depth)
    {
        if (depth > 6) return false;
        if (t == typeof(bool) || t == typeof(string) || t == typeof(char) || t.IsEnum || IsNumber(t) || IsUnityStruct(t)) return true;
        if (typeof(UnityEngine.Object).IsAssignableFrom(t)) return true;
        var e = ElementType(t);
        if (e != null)
        {
            if (t.IsArray && t.GetArrayRank() != 1) return false;
            return ElementType(e) == null && Supported(e, depth + 1);
        }
        return IsDataClass(t);
    }

    // ------------------------------------------------------------------
    //  Wartość → JSON
    // ------------------------------------------------------------------

    public static object Encode(object v, Type type, Context c, int depth = 0)
    {
        if (typeof(UnityEngine.Object).IsAssignableFrom(type)) return EncodeRef(v as UnityEngine.Object, c);
        if (type == typeof(string)) return (string)v ?? "";

        var elem = ElementType(type);
        if (elem != null)
        {
            var outList = new List<object>();
            var list = v as IList;
            if (list != null)
                for (int i = 0; i < list.Count; i++) outList.Add(Encode(list[i], elem, c, depth + 1));
            return outList;
        }

        if (v == null) return null;
        if (type == typeof(bool)) return (bool)v;
        if (type == typeof(float)) return (float)v;
        if (type == typeof(double)) return (double)v;
        if (type == typeof(int)) return (int)v;
        if (type == typeof(char)) return ((char)v).ToString();
        if (IsNumber(type)) return Convert.ToInt64(v, System.Globalization.CultureInfo.InvariantCulture);
        if (type.IsEnum) return v.ToString();

        if (type == typeof(Vector2)) { var a = (Vector2)v; return StageJson.Arr(a.x, a.y); }
        if (type == typeof(Vector3)) { var a = (Vector3)v; return StageJson.Arr(a.x, a.y, a.z); }
        if (type == typeof(Vector4)) { var a = (Vector4)v; return StageJson.Arr(a.x, a.y, a.z, a.w); }
        if (type == typeof(Quaternion)) { var a = (Quaternion)v; return StageJson.Arr(a.x, a.y, a.z, a.w); }
        if (type == typeof(Vector2Int)) { var a = (Vector2Int)v; return StageJson.Arr(a.x, a.y); }
        if (type == typeof(Vector3Int)) { var a = (Vector3Int)v; return StageJson.Arr(a.x, a.y, a.z); }
        if (type == typeof(Color)) { var a = (Color)v; return StageJson.Arr(a.r, a.g, a.b, a.a); }
        if (type == typeof(Color32)) { var a = (Color32)v; return StageJson.Arr((int)a.r, (int)a.g, (int)a.b, (int)a.a); }
        if (type == typeof(Rect)) { var a = (Rect)v; return StageJson.Arr(a.x, a.y, a.width, a.height); }
        if (type == typeof(LayerMask)) return ((LayerMask)v).value;

        if (IsDataClass(type) && depth <= 6)
        {
            var d = new Dictionary<string, object>();
            foreach (var f in SerializedFields(type))
                d[f.Name] = Encode(f.GetValue(v), f.FieldType, c, depth + 1);
            return d;
        }
        return null;
    }

    private static int IndexAmongType(Component comp)
    {
        var all = comp.GetComponents<Component>();
        int k = 0;
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i] == comp) return k;
            if (all[i] != null && all[i].GetType() == comp.GetType()) k++;
        }
        return 0;
    }

    private static Dictionary<string, object> RefTo(string kind, object target, string path, Component comp)
    {
        var d = StageJson.Obj(kind, target);
        if (!string.IsNullOrEmpty(path)) d["p"] = path;
        if (comp != null)
        {
            d["c"] = comp.GetType().Name;
            int idx = comp is Transform ? 0 : IndexAmongType(comp);
            if (idx != 0) d["i"] = idx;
        }
        return d;
    }

    private static object EncodeRef(UnityEngine.Object o, Context c)
    {
        if (o == null) return null;

        var go = o as GameObject;
        var comp = o as Component;
        Transform t = go != null ? go.transform : comp != null ? comp.transform : null;

        if (t != null)
        {
            // własny podobiekt (działa tak samo dla obiektu w scenie i dla prefabu-wzorca)
            if (c.selfRoot != null && (t == c.selfRoot || t.IsChildOf(c.selfRoot)))
                return RefTo("$self", StagePath.Relative(c.selfRoot, t), null, comp);

            if (t.gameObject.scene.IsValid())
            {
                // inny obiekt etapu
                if (c.objectRoots != null)
                {
                    for (var p = t; p != null; p = p.parent)
                    {
                        int id;
                        if (c.objectRoots.TryGetValue(p, out id))
                            return RefTo("$obj", id, StagePath.Relative(p, t), comp);
                    }
                }
                // stały obiekt sceny
                return RefTo("$scene", StagePath.InScene(t), null, comp);
            }

            // obiekt z prefabu-zasobu (np. pole z prefabem przedmiotu albo jego komponentem)
            var rootGo = t.root.gameObject;
            if (c.compareMode) return RefTo("$asset", "#" + rootGo.GetInstanceID(), StagePath.Relative(t.root, t), comp);
            string rootKey = AssetKey(rootGo, c);
            return rootKey == null ? null : RefTo("$asset", rootKey, StagePath.Relative(t.root, t), comp);
        }

        if (c.compareMode) return StageJson.Obj("$asset", "#" + o.GetInstanceID());
        string key = AssetKey(o, c);
        return key == null ? null : StageJson.Obj("$asset", key);
    }

    private static string AssetKey(UnityEngine.Object o, Context c)
    {
        string key = c.assetKey != null ? c.assetKey(o) : c.catalog != null ? c.catalog.KeyOf(o) : null;
        if (key == null) c.Warn("zasób „" + o.name + "” (" + o.GetType().Name + ") nie jest w katalogu – odwołanie pominięte");
        return key;
    }

    // ------------------------------------------------------------------
    //  JSON → wartość
    // ------------------------------------------------------------------

    public static object Decode(object j, Type type, Context c, int depth = 0)
    {
        if (typeof(UnityEngine.Object).IsAssignableFrom(type)) return DecodeRef(j, type, c);
        if (type == typeof(string)) return j as string ?? "";

        var elem = ElementType(type);
        if (elem != null)
        {
            var src = j as List<object> ?? new List<object>();
            if (type.IsArray)
            {
                var arr = Array.CreateInstance(elem, src.Count);
                for (int i = 0; i < src.Count; i++)
                {
                    var item = Decode(src[i], elem, c, depth + 1);
                    if (!ReferenceEquals(item, Failed)) arr.SetValue(item, i);
                }
                return arr;
            }
            var list = (IList)Activator.CreateInstance(type);
            for (int i = 0; i < src.Count; i++)
            {
                var item = Decode(src[i], elem, c, depth + 1);
                list.Add(ReferenceEquals(item, Failed) ? (elem.IsValueType ? Activator.CreateInstance(elem) : null) : item);
            }
            return list;
        }

        if (j == null) return type.IsValueType ? Failed : null;

        try
        {
            if (type == typeof(bool)) return j is bool b ? b : StageJson.ToDouble(j) != 0;
            if (type == typeof(float)) return StageJson.ToFloat(j);
            if (type == typeof(double)) return StageJson.ToDouble(j);
            if (type == typeof(int)) return StageJson.ToInt(j);
            if (type == typeof(char)) { var s = j as string; return string.IsNullOrEmpty(s) ? Failed : (object)s[0]; }
            if (IsNumber(type))
                return Convert.ChangeType(Math.Round(StageJson.ToDouble(j)), type, System.Globalization.CultureInfo.InvariantCulture);
            if (type.IsEnum)
            {
                if (j is string es) return Enum.Parse(type, es, true);
                return Enum.ToObject(type, StageJson.ToInt(j));
            }

            var l = j as List<object>;
            if (IsUnityStruct(type))
            {
                if (type == typeof(LayerMask)) { LayerMask m = StageJson.ToInt(j); return m; }
                if (l == null) return Failed;
                float F(int i) { return i < l.Count ? StageJson.ToFloat(l[i]) : 0f; }
                int I(int i) { return i < l.Count ? StageJson.ToInt(l[i]) : 0; }
                if (type == typeof(Vector2)) return new Vector2(F(0), F(1));
                if (type == typeof(Vector3)) return new Vector3(F(0), F(1), F(2));
                if (type == typeof(Vector4)) return new Vector4(F(0), F(1), F(2), F(3));
                if (type == typeof(Quaternion)) return new Quaternion(F(0), F(1), F(2), l.Count > 3 ? F(3) : 1f);
                if (type == typeof(Vector2Int)) return new Vector2Int(I(0), I(1));
                if (type == typeof(Vector3Int)) return new Vector3Int(I(0), I(1), I(2));
                if (type == typeof(Color)) return new Color(F(0), F(1), F(2), l.Count > 3 ? F(3) : 1f);
                if (type == typeof(Color32)) return new Color32((byte)I(0), (byte)I(1), (byte)I(2), (byte)(l.Count > 3 ? I(3) : 255));
                if (type == typeof(Rect)) return new Rect(F(0), F(1), F(2), F(3));
                return Failed;
            }

            var d = j as Dictionary<string, object>;
            if (d != null && IsDataClass(type) && depth <= 6)
            {
                object o = Activator.CreateInstance(type);
                foreach (var f in SerializedFields(type))
                {
                    object jv;
                    if (!d.TryGetValue(f.Name, out jv)) continue;
                    var val = Decode(jv, f.FieldType, c, depth + 1);
                    if (!ReferenceEquals(val, Failed)) f.SetValue(o, val);
                }
                return o;
            }
        }
        catch (Exception ex)
        {
            c.Warn("wartość typu " + type.Name + " nieodczytana (" + ex.GetType().Name + ")");
        }
        return Failed;
    }

    private static object DecodeRef(object j, Type type, Context c)
    {
        var d = j as Dictionary<string, object>;
        if (d == null) return null;   // brak odwołania

        string compName = StageJson.GetString(d, "c");
        int compIndex = StageJson.GetInt(d, "i");
        string sub = StageJson.GetString(d, "p", "");
        GameObject target = null;

        object v;
        if (d.TryGetValue("$asset", out v))
        {
            string key = v as string;
            var asset = c.catalog != null ? c.catalog.FindForWorld(key, c.world, type) : null;
            if (asset == null) { c.Warn("brak zasobu „" + key + "” w katalogu"); return null; }
            var assetGo = asset as GameObject;
            if (assetGo == null) return type.IsInstanceOfType(asset) ? asset : MismatchedAsset(asset, type, c);
            var st = StagePath.Find(assetGo.transform, sub);
            target = st != null ? st.gameObject : null;
        }
        else if (d.TryGetValue("$self", out v))
        {
            var st = StagePath.Find(c.selfRoot, v as string);
            target = st != null ? st.gameObject : null;
        }
        else if (d.TryGetValue("$obj", out v))
        {
            var root = c.objectById != null ? c.objectById(StageJson.ToInt(v)) : null;
            var st = root != null ? StagePath.Find(root.transform, sub) : null;
            target = st != null ? st.gameObject : null;
        }
        else if (d.TryGetValue("$scene", out v))
        {
            target = c.findInScene != null ? c.findInScene(v as string) : null;
        }

        if (target == null) { c.Warn("nie znaleziono obiektu, do którego odwołuje się ustawienie"); return null; }
        if (type == typeof(GameObject) || (type == typeof(UnityEngine.Object) && compName == null)) return target;
        if (compName != null)
        {
            var found = FindComponent(target, compName, compIndex);
            if (found != null && type.IsInstanceOfType(found)) return found;
        }
        if (typeof(Component).IsAssignableFrom(type))
        {
            var any = target.GetComponent(type);
            if (any != null) return any;
        }
        c.Warn("obiekt „" + target.name + "” nie ma komponentu " + (compName ?? type.Name));
        return null;
    }

    private static object MismatchedAsset(UnityEngine.Object asset, Type type, Context c)
    {
        c.Warn("zasób „" + asset.name + "” ma inny rodzaj (" + asset.GetType().Name + ") niż pole (" + type.Name + ")");
        return null;
    }

    public static Component FindComponent(GameObject go, string typeName, int index)
    {
        var all = go.GetComponents<Component>();
        int k = 0;
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i] == null || all[i].GetType().Name != typeName) continue;
            if (k == index) return all[i];
            k++;
        }
        return null;
    }

    // ------------------------------------------------------------------
    //  Właściwości wbudowanych komponentów Unity (obrazek, dźwięk)
    // ------------------------------------------------------------------

    private sealed class Builtin<T> where T : Component
    {
        public string name;
        public Type type;
        public Func<T, object> get;
        public Action<T, object> set;
        public Func<T, bool> applies;
    }

    private static readonly Builtin<SpriteRenderer>[] SpriteProps =
    {
        new Builtin<SpriteRenderer> { name = "sprite", type = typeof(Sprite), get = r => r.sprite, set = (r, v) => r.sprite = (Sprite)v },
        new Builtin<SpriteRenderer> { name = "color", type = typeof(Color), get = r => r.color, set = (r, v) => r.color = (Color)v },
        new Builtin<SpriteRenderer> { name = "flipX", type = typeof(bool), get = r => r.flipX, set = (r, v) => r.flipX = (bool)v },
        new Builtin<SpriteRenderer> { name = "flipY", type = typeof(bool), get = r => r.flipY, set = (r, v) => r.flipY = (bool)v },
        new Builtin<SpriteRenderer> { name = "sortingLayerName", type = typeof(string), get = r => r.sortingLayerName, set = (r, v) => r.sortingLayerName = (string)v },
        new Builtin<SpriteRenderer> { name = "sortingOrder", type = typeof(int), get = r => r.sortingOrder, set = (r, v) => r.sortingOrder = (int)v },
        new Builtin<SpriteRenderer> { name = "material", type = typeof(Material), get = r => r.sharedMaterial, set = (r, v) => r.sharedMaterial = (Material)v },
        new Builtin<SpriteRenderer> { name = "size", type = typeof(Vector2), get = r => r.size, set = (r, v) => r.size = (Vector2)v,
                                      applies = r => r.drawMode != SpriteDrawMode.Simple },
    };

    private static readonly Builtin<AudioSource>[] AudioProps =
    {
        new Builtin<AudioSource> { name = "clip", type = typeof(AudioClip), get = a => a.clip, set = (a, v) => a.clip = (AudioClip)v },
        new Builtin<AudioSource> { name = "volume", type = typeof(float), get = a => a.volume, set = (a, v) => a.volume = (float)v },
        new Builtin<AudioSource> { name = "pitch", type = typeof(float), get = a => a.pitch, set = (a, v) => a.pitch = (float)v },
        new Builtin<AudioSource> { name = "loop", type = typeof(bool), get = a => a.loop, set = (a, v) => a.loop = (bool)v },
        new Builtin<AudioSource> { name = "playOnAwake", type = typeof(bool), get = a => a.playOnAwake, set = (a, v) => a.playOnAwake = (bool)v },
        new Builtin<AudioSource> { name = "mute", type = typeof(bool), get = a => a.mute, set = (a, v) => a.mute = (bool)v },
        new Builtin<AudioSource> { name = "spatialBlend", type = typeof(float), get = a => a.spatialBlend, set = (a, v) => a.spatialBlend = (float)v },
        new Builtin<AudioSource> { name = "minDistance", type = typeof(float), get = a => a.minDistance, set = (a, v) => a.minDistance = (float)v },
        new Builtin<AudioSource> { name = "maxDistance", type = typeof(float), get = a => a.maxDistance, set = (a, v) => a.maxDistance = (float)v },
    };

    /// <summary>Zapisuje te właściwości komponentu, którymi różni się od komponentu w prefabie.</summary>
    private static void CaptureBuiltins<T>(CaptureRun run, Builtin<T>[] table, Component comp, Component other,
                                           string path, string typeName, int idx) where T : Component
    {
        var a0 = comp as T;
        var b0 = other as T;
        if (a0 == null || b0 == null) return;
        foreach (var p in table)
        {
            if (p.applies != null && !p.applies(a0)) continue;
            object a = Encode(p.get(a0), p.type, run.compareInst);
            object b = Encode(p.get(b0), p.type, run.comparePref);
            if (Canon(a) == Canon(b)) continue;
            Add(run, path, typeName, idx, p.name, Encode(p.get(a0), p.type, run.inst));
        }
    }

    /// <summary>True, gdy pole należy do tej tabeli (wartość nałożona albo świadomie pominięta).</summary>
    private static bool ApplyBuiltin<T>(Builtin<T>[] table, Component comp, StageProp p, Context c) where T : Component
    {
        var target = comp as T;
        if (target == null) return false;
        foreach (var bp in table)
        {
            if (bp.name != p.field) continue;
            var val = Decode(p.value, bp.type, c);
            if (!ReferenceEquals(val, Failed)) bp.set(target, val);
            return true;
        }
        return false;
    }

    private static bool GetEnabled(Component comp, out bool enabled)
    {
        var b = comp as Behaviour;
        if (b != null) { enabled = b.enabled; return true; }
        var r = comp as Renderer;
        if (r != null) { enabled = r.enabled; return true; }
        enabled = true;
        return false;
    }

    private static bool SetEnabled(Component comp, bool enabled)
    {
        var b = comp as Behaviour;
        if (b != null) { b.enabled = enabled; return true; }
        var r = comp as Renderer;
        if (r != null) { r.enabled = enabled; return true; }
        return false;
    }

    // ------------------------------------------------------------------
    //  PORÓWNANIE Z PREFABEM (eksport)
    // ------------------------------------------------------------------

    private sealed class CaptureRun
    {
        public Context inst, pref, compareInst, comparePref;
        public List<StageProp> props;
        public List<StageChild> children;
    }

    /// <summary>
    /// Zapisuje do props wszystko, czym obiekt ze sceny różni się od swojego prefabu, a do children – dodane podobiekty.
    /// Pozycja obiektu głównego nie jest tu zapisywana (ma własne miejsce w StageObject).
    /// </summary>
    public static void Capture(GameObject instance, GameObject prefab, Context c, List<StageProp> props, List<StageChild> children)
    {
        var run = new CaptureRun
        {
            inst = c.ForRoot(instance.transform, false),
            pref = c.ForRoot(prefab.transform, false),
            compareInst = c.ForRoot(instance.transform, true),
            comparePref = c.ForRoot(prefab.transform, true),
            props = props,
            children = children
        };
        CaptureNode(run, instance.transform, prefab.transform, "", true);
    }

    private static string Canon(object value) { return StageJson.Write(value, false); }

    private static void Add(CaptureRun run, string path, string component, int index, string field, object value)
    {
        run.props.Add(new StageProp { path = path, component = component, index = index, field = field, value = value });
    }

    private static void CaptureNode(CaptureRun run, Transform it, Transform pt, string path, bool isRoot)
    {
        var ig = it.gameObject;
        var pg = pt.gameObject;

        // obiekt
        if (ig.activeSelf != pg.activeSelf) Add(run, path, "GameObject", 0, "active", ig.activeSelf);
        if (ig.layer != pg.layer) Add(run, path, "GameObject", 0, "layer", ig.layer);
        if (ig.tag != pg.tag) Add(run, path, "GameObject", 0, "tag", ig.tag);

        // położenie względem obiektu nadrzędnego (obiekt główny: tylko obrót i skala)
        if (!isRoot && it.localPosition != pt.localPosition)
            Add(run, path, "Transform", 0, "localPosition", StageData.V3(it.localPosition));
        if (Quaternion.Angle(it.localRotation, pt.localRotation) > 0.01f)
        {
            var q = it.localRotation;
            Add(run, path, "Transform", 0, "localRotation", StageJson.Arr(q.x, q.y, q.z, q.w));
        }
        if (it.localScale != pt.localScale)
            Add(run, path, "Transform", 0, "localScale", StageData.V3(it.localScale));

        // komponenty
        var ic = ig.GetComponents<Component>();
        var pc = pg.GetComponents<Component>();
        for (int i = 0; i < ic.Length; i++)
        {
            var comp = ic[i];
            if (comp == null) { run.inst.Warn("obiekt „" + ig.name + "” ma brakujący skrypt (Missing Script)"); continue; }
            if (comp is Transform) continue;

            var ct = comp.GetType();
            int idx = 0;
            for (int k = 0; k < i; k++)
                if (ic[k] != null && ic[k].GetType() == ct) idx++;

            Component other = null;
            int seen = 0;
            for (int k = 0; k < pc.Length; k++)
            {
                if (pc[k] == null || pc[k].GetType() != ct) continue;
                if (seen == idx) { other = pc[k]; break; }
                seen++;
            }
            if (other == null)
            {
                CaptureAddedComponent(run, comp, path, idx);
                continue;
            }

            if (IsUserType(ct))
            {
                foreach (var f in SerializedFields(ct))
                {
                    object a, b;
                    try
                    {
                        a = Encode(f.GetValue(comp), f.FieldType, run.compareInst);
                        b = Encode(f.GetValue(other), f.FieldType, run.comparePref);
                    }
                    catch (Exception ex)
                    {
                        run.inst.Warn("pole " + ct.Name + "." + f.Name + " pominięte (" + ex.GetType().Name + ")");
                        continue;
                    }
                    if (Canon(a) == Canon(b)) continue;
                    Add(run, path, ct.Name, idx, f.Name, Encode(f.GetValue(comp), f.FieldType, run.inst));
                }
            }

            CaptureBuiltins(run, SpriteProps, comp, other, path, ct.Name, idx);
            CaptureBuiltins(run, AudioProps, comp, other, path, ct.Name, idx);

            bool ea, eb;
            if (GetEnabled(comp, out ea) && GetEnabled(other, out eb) && ea != eb)
                Add(run, path, ct.Name, idx, "enabled", ea);
        }

        // podobiekty: te z prefabu porównujemy dalej, dodane w scenie zapisujemy jako nowe
        var nameCount = new Dictionary<string, int>();
        for (int i = 0; i < it.childCount; i++)
        {
            var ch = it.GetChild(i);
            Transform pch = null;
            int k = 0;
            bool added = run.inst.isAddedChild != null && run.inst.isAddedChild(ch);
            if (!added)
            {
                nameCount.TryGetValue(ch.name, out k);
                nameCount[ch.name] = k + 1;
                pch = NthChild(pt, ch.name, k);
            }
            if (pch == null)
            {
                CaptureAdded(run, ch, path, i);
                continue;
            }
            string seg = k == 0 ? ch.name : ch.name + "[" + k + "]";
            CaptureNode(run, ch, pch, path.Length == 0 ? seg : path + "/" + seg, false);
        }
    }

    /// <summary>Znaczniki widoczne tylko w edytorze Unity (kółka punktów tras itp.) – w grze niepotrzebne.</summary>
    private static bool IsEditorHelper(Component comp)
    {
        string n = comp.GetType().Name;
        if (n == "EditorOnlyMarker" || n == "AutoSnapToGrid") return true;
        return comp is SpriteRenderer && FindComponent(comp.gameObject, "EditorOnlyMarker", 0) != null;
    }

    /// <summary>
    /// Komponent dodany do obiektu w scenie (nie ma go w prefabie). Zapisujemy tylko proste kolidery
    /// (pole „$added”); o pozostałych ostrzegamy – lepiej dodać je do prefabu.
    /// </summary>
    private static void CaptureAddedComponent(CaptureRun run, Component comp, string path, int idx)
    {
        if (IsEditorHelper(comp)) return;

        var box = comp as BoxCollider2D;
        if (box != null)
        {
            Add(run, path, "BoxCollider2D", idx, AddedField, StageJson.Obj(
                "size", StageJson.Arr(box.size.x, box.size.y), "offset", StageJson.Arr(box.offset.x, box.offset.y),
                "isTrigger", box.isTrigger, "enabled", box.enabled));
            return;
        }
        var circle = comp as CircleCollider2D;
        if (circle != null)
        {
            Add(run, path, "CircleCollider2D", idx, AddedField, StageJson.Obj(
                "radius", circle.radius, "offset", StageJson.Arr(circle.offset.x, circle.offset.y),
                "isTrigger", circle.isTrigger, "enabled", circle.enabled));
            return;
        }
        run.inst.Warn("komponent " + comp.GetType().Name + " został dodany w scenie (nie ma go w prefabie) – nie jest zapisywany; " +
                      "jeśli jest potrzebny, dodaj go do prefabu");
    }

    private const string AddedField = "$added";

    private static void ApplyAddedComponent(GameObject go, StageProp p, Context c)
    {
        var d = p.value as Dictionary<string, object>;
        if (d == null) return;
        Vector2 offset = Vector2.zero;
        var o = StageJson.AsList(StageJson.Get(d, "offset"));
        if (o != null && o.Count >= 2) offset = new Vector2(StageJson.ToFloat(o[0]), StageJson.ToFloat(o[1]));

        if (p.component == "BoxCollider2D")
        {
            var box = go.AddComponent<BoxCollider2D>();
            var sz = StageJson.AsList(StageJson.Get(d, "size"));
            if (sz != null && sz.Count >= 2) box.size = new Vector2(StageJson.ToFloat(sz[0]), StageJson.ToFloat(sz[1]));
            box.offset = offset;
            box.isTrigger = StageJson.GetBool(d, "isTrigger");
            box.enabled = StageJson.GetBool(d, "enabled", true);
        }
        else if (p.component == "CircleCollider2D")
        {
            var circle = go.AddComponent<CircleCollider2D>();
            circle.radius = StageJson.GetFloat(d, "radius", 0.5f);
            circle.offset = offset;
            circle.isTrigger = StageJson.GetBool(d, "isTrigger");
            circle.enabled = StageJson.GetBool(d, "enabled", true);
        }
        else c.Warn("nie umiem dodać komponentu " + p.component);
    }

    private static Transform NthChild(Transform parent, string name, int n)
    {
        int k = 0;
        for (int i = 0; i < parent.childCount; i++)
        {
            var ch = parent.GetChild(i);
            if (ch.name != name) continue;
            if (k == n) return ch;
            k++;
        }
        return null;
    }

    private static void CaptureAdded(CaptureRun run, Transform ch, string parentRef, int siblingIndex)
    {
        foreach (var comp in ch.GetComponents<Component>())
        {
            if (comp == null || comp is Transform || comp is SpriteRenderer) continue;
            string n = comp.GetType().Name;
            if (n == "EditorOnlyMarker" || n == "AutoSnapToGrid") continue;
            run.inst.Warn("dodany podobiekt „" + ch.name + "” ma komponent " + n + " – zapisuję tylko jego nazwę i pozycję");
        }
        int me = run.children.Count;
        run.children.Add(new StageChild
        {
            parent = parentRef, name = ch.name, localPosition = ch.localPosition, siblingIndex = siblingIndex
        });
        for (int i = 0; i < ch.childCount; i++)
            CaptureAdded(run, ch.GetChild(i), "@" + me, i);
    }

    // ------------------------------------------------------------------
    //  NAKŁADANIE USTAWIEŃ (wczytanie)
    // ------------------------------------------------------------------

    /// <summary>Nakładanie ustawień na jeden obiekt w toku: po BeginApply (podobiekty), przed FinishApply (ustawienia).</summary>
    public sealed class Applying
    {
        internal StageObject data;
        internal Context ctx;
        internal Transform[] targets;

        /// <summary>Opis obiektu do komunikatów.</summary>
        public string Label { get { return ctx != null ? ctx.label : ""; } }
    }

    /// <summary>
    /// Nakłada ustawienia i dodane podobiekty na obiekt świeżo utworzony z prefabu (najlepiej jeszcze nieaktywny –
    /// wtedy skrypty w Awake widzą już właściwe wartości, tak jak w zwykłej scenie).
    /// Przy wielu obiektach naraz: najpierw BeginApply dla wszystkich, potem FinishApply dla wszystkich –
    /// ustawienie jednego obiektu może wskazywać dodany podobiekt innego (np. punkt cudzej trasy).
    /// </summary>
    public static void Apply(GameObject root, StageObject data, Context c)
    {
        FinishApply(BeginApply(root, data, c));
    }

    /// <summary>Krok 1: tworzy dodane podobiekty (np. punkty trasy) w ich kolejności.</summary>
    public static Applying BeginApply(GameObject root, StageObject data, Context c)
    {
        var ctx = c.ForRoot(root.transform, false);

        // cele ustawień szukamy w „czystym” obiekcie z prefabu, zanim dojdą dodane podobiekty
        var targets = new Transform[data.props.Count];
        for (int i = 0; i < targets.Length; i++)
            targets[i] = StagePath.Find(root.transform, data.props[i].path);

        var parents = new Transform[data.children.Count];
        for (int i = 0; i < parents.Length; i++)
        {
            string p = data.children[i].parent ?? "";
            if (!p.StartsWith("@", StringComparison.Ordinal)) parents[i] = StagePath.Find(root.transform, p);
        }

        var created = new Transform[data.children.Count];
        for (int i = 0; i < created.Length; i++)
        {
            var ch = data.children[i];
            Transform parent = parents[i];
            string p = ch.parent ?? "";
            if (p.StartsWith("@", StringComparison.Ordinal))
            {
                int n;
                if (int.TryParse(p.Substring(1), out n) && n >= 0 && n < i) parent = created[n];
            }
            if (parent == null)
            {
                ctx.Warn("podobiekt „" + ch.name + "”: nie znaleziono miejsca „" + p + "” – dodany do obiektu głównego");
                parent = root.transform;
            }
            var go = new GameObject(ch.name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = ch.localPosition;
            created[i] = go.transform;
        }

        // kolejność wśród rodzeństwa (ważna dla tras): od najniższego numeru
        var order = new List<int>();
        for (int i = 0; i < created.Length; i++)
            if (data.children[i].siblingIndex >= 0) order.Add(i);
        order.Sort((a, b) => data.children[a].siblingIndex.CompareTo(data.children[b].siblingIndex));
        foreach (int i in order)
            created[i].SetSiblingIndex(Mathf.Min(data.children[i].siblingIndex, created[i].parent.childCount - 1));

        return new Applying { data = data, ctx = ctx, targets = targets };
    }

    /// <summary>Krok 2: nakłada ustawienia (gdy wszystkie obiekty etapu mają już swoje podobiekty).</summary>
    public static void FinishApply(Applying a)
    {
        if (a == null) return;
        for (int i = 0; i < a.targets.Length; i++)
        {
            try { ApplyProp(a.targets[i], a.data.props[i], a.ctx); }
            catch (Exception ex)
            {
                a.ctx.Warn("ustawienie " + a.data.props[i].component + "." + a.data.props[i].field + " nie zostało nałożone (" +
                           ex.GetType().Name + ": " + ex.Message + ")");
            }
        }
    }

    private static void ApplyProp(Transform t, StageProp p, Context c)
    {
        if (t == null) { c.Warn("nie znaleziono podobiektu „" + p.path + "” dla ustawienia " + p.component + "." + p.field); return; }
        var go = t.gameObject;

        if (p.component == "GameObject")
        {
            if (p.field == "active") go.SetActive(p.value is bool b && b);
            else if (p.field == "layer") go.layer = StageJson.ToInt(p.value);
            else if (p.field == "tag" && p.value is string tag) go.tag = tag;
            return;
        }

        if (p.component == "Transform")
        {
            var l = p.value as List<object>;
            if (l == null) return;
            if (p.field == "localPosition") t.localPosition = StageData.ToV3(p.value);
            else if (p.field == "localScale") t.localScale = StageData.ToV3(p.value);
            else if (p.field == "localRotation" && l.Count >= 4)
                t.localRotation = new Quaternion(StageJson.ToFloat(l[0]), StageJson.ToFloat(l[1]), StageJson.ToFloat(l[2]), StageJson.ToFloat(l[3]));
            return;
        }

        if (p.field == AddedField) { ApplyAddedComponent(go, p, c); return; }

        var comp = FindComponent(go, p.component, p.index);
        if (comp == null) { c.Warn("obiekt „" + go.name + "” nie ma komponentu " + p.component + " (ustawienie „" + p.field + "”)"); return; }

        var type = comp.GetType();
        if (IsUserType(type))
        {
            var f = FindField(type, p.field);
            if (f != null)
            {
                var val = Decode(p.value, f.FieldType, c);
                if (!ReferenceEquals(val, Failed)) f.SetValue(comp, val);
                return;
            }
        }

        if (ApplyBuiltin(SpriteProps, comp, p, c)) return;
        if (ApplyBuiltin(AudioProps, comp, p, c)) return;

        if (p.field == "enabled" && SetEnabled(comp, p.value is bool en && en)) return;

        c.Warn("komponent " + p.component + " nie ma już pola „" + p.field + "” – ustawienie pominięte");
    }
}
