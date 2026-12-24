using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Kolejność rysowania jednostek i dekoracji według wysokości na mapie (prośba Damiana z 22.12.2026):
/// jednostka niżej na ekranie (bliżej gracza) jest rysowana przed dekoracją, jednostka wyżej – za nią.
/// Tworzy się sam w scenie gry (nie w edytorze map). Co 0,5 s wyszukuje jednostki (GridMover, istoty zabijające)
/// i dekoracje (komponent Decoration):
/// - jednostka z obrazkiem na warstwie „Units” dostaje SortingGroup na warstwie „Units” (jej części – pasek życia,
///   cień, nakładki – rysują się razem z nią, w swojej dotychczasowej kolejności);
/// - obrazki dekoracji z warstwy „Decorations” przechodzą na warstwę „Units”; cienie dekoracji („Shadows”) zostają.
/// Kolejność = -wysokość pozycji (co 1/8 pola); jednostka w tym samym rzędzie co dekoracja jest rysowana przed nią.
/// Dekoracje między sobą: stojąca niżej zasłania stojącą wyżej. Edytor map stosuje te same zasady (MapEditorView.ApplyDepth).
/// Wyłączenie dla jednej dekoracji: Decoration.sortWithUnits = false (zostaje nad jednostkami, jak dawniej).
/// </summary>
[UndoIgnore]
public class DepthSorting : MonoBehaviour
{
    private const string UnitsLayer = "Units";
    private const string DecorLayer = "Decorations";
    private const float RescanEvery = 0.5f;

    private class Unit { public Transform t; public SortingGroup group; }
    private class Decor { public Transform t; public List<SpriteRenderer> renderers = new List<SpriteRenderer>(); public List<int> rank = new List<int>(); }

    private readonly Dictionary<int, Unit> units = new Dictionary<int, Unit>();
    private readonly Dictionary<int, Decor> decors = new Dictionary<int, Decor>();
    private float nextScan;
    private int unitsLayerId;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Boot()
    {
        UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnSceneLoaded;
        UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoaded;
        Create();
    }

    private static void OnSceneLoaded(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode)
    {
        Create();
    }

    private static void Create()
    {
        if (FindFirstObjectByType<DepthSorting>() != null) return;
        if (FindFirstObjectByType<TileLogicManager>() == null) return;   // to nie jest scena gry
        new GameObject("DepthSorting").AddComponent<DepthSorting>();      // ginie razem ze sceną
    }

    /// <summary>Kolejność dla wysokości y (wyżej na mapie = wcześniej, czyli pod spodem).</summary>
    public static int Depth(float y)
    {
        return -Mathf.RoundToInt(y * 8f) * 4;   // efekty (ProtoFx) mają ok. 2000 – kolejność musi zostać poniżej
    }

    private void Awake()
    {
        unitsLayerId = SortingLayer.NameToID(UnitsLayer);
    }

    private void LateUpdate()
    {
        if (MapEditor.Instance != null) return;   // edytor map: podobizny, bez sortowania

        if (Time.unscaledTime >= nextScan)
        {
            nextScan = Time.unscaledTime + RescanEvery;
            Scan();
        }

        foreach (var u in units.Values)
        {
            if (u.t == null || u.group == null) continue;
            int order = Depth(u.t.position.y) + 2;
            if (u.group.sortingOrder != order) u.group.sortingOrder = order;
        }
    }

    private void Scan()
    {
        foreach (var m in FindObjectsByType<GridMover>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)) AddUnit(m.gameObject);
        foreach (var k in FindObjectsByType<KillerCreature>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)) AddUnit(k.gameObject);

        foreach (var d in FindObjectsByType<Decoration>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (!d.sortWithUnits) continue;
            Decor e;
            if (!decors.TryGetValue(d.GetInstanceID(), out e)) e = AddDecor(d);
            if (e == null) continue;
            int baseOrder = DecorDepth(d.transform.position.y, d.sortOffset);   // dekoracje się nie ruszają, ale przesunięte – przeliczy
            for (int i = 0; i < e.renderers.Count; i++)
                if (e.renderers[i] != null) e.renderers[i].sortingOrder = baseOrder + e.rank[i];
        }
    }

    /// <summary>
    /// Kolejność dekoracji: według jej pozycji (środek pola, na którym stoi) + Decoration.sortOffset. Nie według dołu
    /// obrazka – obrazki mają pod spodem różne puste marginesy i resztki cieni (do 0,6 pola). Warunek: obrazek stoi
    /// widocznym dołem ok. 0,15–0,5 pola pod pozycją (punkt zaczepienia obrazka), jak wszystkie obecne dekoracje.
    /// </summary>
    public static int DecorDepth(float y, float sortOffset)
    {
        return Depth(y + sortOffset);
    }

    /// <summary>
    /// Ozdoby na tej samej wysokości (np. dwie na jednym polu): później postawiona (wyższy numer obiektu w etapie) jest na
    /// wierzchu. Przy równej kolejności rysowania decyduje odległość od kamery, stąd maleńkie przesunięcie w głąb.
    /// </summary>
    public static Vector3 DecorPosition(Vector3 position, int objectId)
    {
        position.z = -0.0001f * Mathf.Clamp(objectId, 0, 50000);
        return position;
    }

    private void AddUnit(GameObject go)
    {
        int id = go.GetInstanceID();
        if (units.ContainsKey(id)) return;

        var group = go.GetComponent<SortingGroup>();
        if (group == null)
        {
            var body = go.GetComponent<SpriteRenderer>();
            if (body == null || body.sortingLayerID != unitsLayerId) { units[id] = new Unit { t = go.transform }; return; }   // np. skrzynia
            group = go.AddComponent<SortingGroup>();
            group.sortingLayerID = unitsLayerId;
        }
        units[id] = new Unit { t = go.transform, group = group };
    }

    private Decor AddDecor(Decoration d)
    {
        var e = new Decor { t = d.transform };
        int decorId = SortingLayer.NameToID(DecorLayer);
        var list = new List<SpriteRenderer>();
        foreach (var sr in d.GetComponentsInChildren<SpriteRenderer>(true))
            if (sr.sortingLayerID == decorId) list.Add(sr);
        list.Sort((a, b) => a.sortingOrder.CompareTo(b.sortingOrder));

        // kolejność obrazków dekoracji między sobą zostaje (0 albo 1 – miejsce 2 ma jednostka w tym samym rzędzie)
        int prevOrder = int.MinValue, rank = -1;
        foreach (var sr in list)
        {
            if (sr.sortingOrder != prevOrder) { rank = Mathf.Min(rank + 1, 1); prevOrder = sr.sortingOrder; }
            sr.sortingLayerID = unitsLayerId;
            e.renderers.Add(sr);
            e.rank.Add(rank);
        }
        decors[d.GetInstanceID()] = e;
        return e;
    }
}
