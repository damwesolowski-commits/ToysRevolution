using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Punkty trasy istot zabijających (dzieci obiektu „Route”: Point 1, Point 2, ...) w edytorze:
///  - same środkują się na polu siatki (AutoSnapToGrid),
///  - mają widoczny znacznik (kółko w kolorze istoty), który znika po włączeniu gry (EditorOnlyMarker).
///  - obrazek istoty („Visual”) stoi zawsze na Point 1 – to pole startowe; kliknięcie w obrazek zaznacza Point 1,
///    więc przeciągając istotę, przestawia się start. Przeciągnięcie całego obiektu istoty przesuwa całą trasę.
/// Działa automatycznie przy każdej zmianie w Hierarchy, także dla punktów dodanych przez Cmd+D.
/// Obrazek znacznika: Art/Sprites/Markers/RoutePoint.png (tworzony sam, można podmienić).
/// </summary>
[InitializeOnLoad]
public static class KillerCreatureRouteHelper
{
    private const string SpritePath = "Assets/Art/Sprites/Markers/RoutePoint.png";
    private static bool busy;
    private static readonly List<KillerCreature> cache = new List<KillerCreature>();
    private static bool cacheDirty = true;

    static KillerCreatureRouteHelper()
    {
        EditorApplication.hierarchyChanged += () => { cacheDirty = true; Fix(); };
        EditorApplication.delayCall += Fix;
        EditorApplication.update += Tick;
        Selection.selectionChanged += RedirectSelection;
    }

    private static Transform RouteOf(KillerCreature kc)
    {
        return kc.routeRoot != null ? kc.routeRoot : kc.transform.Find("Route");
    }

    private static Transform FirstPoint(KillerCreature kc)
    {
        var r = RouteOf(kc);
        return r != null && r.childCount > 0 ? r.GetChild(0) : null;
    }

    /// <summary>Co klatkę edytora: obrazek istoty stoi na Point 1.</summary>
    private static void Tick()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (cacheDirty)
        {
            cacheDirty = false;
            cache.Clear();
            cache.AddRange(Object.FindObjectsByType<KillerCreature>(FindObjectsInactive.Include, FindObjectsSortMode.None));
        }

        for (int i = 0; i < cache.Count; i++)
        {
            var kc = cache[i];
            if (kc == null) { cacheDirty = true; continue; }
            var visual = kc.transform.Find("Visual");
            if (visual == null) continue;

            var first = FirstPoint(kc);
            Vector3 target = first != null ? first.position : kc.transform.position;
            target.z = visual.position.z;
            if ((visual.position - target).sqrMagnitude > 0.000001f) visual.position = target;
        }
    }

    /// <summary>Kliknięcie w obrazek istoty („Visual”) zaznacza Point 1 – przeciąga się start trasy.</summary>
    private static void RedirectSelection()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        var current = Selection.objects;
        var result = new List<Object>(current.Length);
        bool changed = false;
        foreach (var o in current)
        {
            var go = o as GameObject;
            var parent = go != null ? go.transform.parent : null;
            var kc = parent != null && go.name == "Visual" ? parent.GetComponent<KillerCreature>() : null;
            if (kc != null)
            {
                var first = FirstPoint(kc);
                var pick = first != null ? first.gameObject : kc.gameObject;
                if (!result.Contains(pick)) result.Add(pick);
                changed = true;
            }
            else if (!result.Contains(o)) result.Add(o);
        }
        if (changed) Selection.objects = result.ToArray();
    }

    public static Color ColorFor(CreatureKind kind)
    {
        switch (kind)
        {
            case CreatureKind.Spider: return new Color(1f, 0.3f, 0.3f, 0.9f);
            case CreatureKind.Roach: return new Color(1f, 0.6f, 0.2f, 0.9f);
            default: return new Color(0.6f, 0.8f, 1f, 0.9f);
        }
    }

    private static void Fix()
    {
        if (busy || EditorApplication.isPlayingOrWillChangePlaymode) return;
        busy = true;
        try
        {
            Sprite sprite = null;
            foreach (var kc in Object.FindObjectsByType<KillerCreature>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (kc == null) continue;
                var root = kc.routeRoot != null ? kc.routeRoot : kc.transform.Find("Route");
                if (root == null) continue;

                var visual = kc.GetComponentInChildren<SpriteRenderer>(true);
                for (int i = 0; i < root.childCount; i++)
                {
                    var p = root.GetChild(i).gameObject;
                    if (p.GetComponent<AutoSnapToGrid>() == null) Undo.AddComponent<AutoSnapToGrid>(p);
                    if (p.GetComponent<EditorOnlyMarker>() == null) Undo.AddComponent<EditorOnlyMarker>(p);

                    var sr = p.GetComponent<SpriteRenderer>();
                    if (sr == null)
                    {
                        if (sprite == null) sprite = GetSprite();
                        sr = Undo.AddComponent<SpriteRenderer>(p);
                        sr.sprite = sprite;
                        sr.color = ColorFor(kc.kind);
                        if (visual != null)
                        {
                            sr.sortingLayerID = visual.sortingLayerID;
                            sr.sortingOrder = visual.sortingOrder + 20;
                        }
                        p.transform.localScale = Vector3.one * 0.7f;
                    }
                }
            }
        }
        catch (System.Exception ex)
        {
            Debug.LogWarning("[KillerCreature] Nie udało się przygotować punktów trasy: " + ex.Message);
        }
        finally
        {
            busy = false;
        }
    }

    /// <summary>Obrazek znacznika punktu trasy (biały pierścień z kropką – kolor nadaje SpriteRenderer).</summary>
    internal static Sprite GetSprite()
    {
        if (!File.Exists(SpritePath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SpritePath));
            const int S = 64;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false);
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    float dx = x + 0.5f - S / 2f, dy = y + 0.5f - S / 2f;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float ring = Mathf.Clamp01(1f - Mathf.Abs(d - 24f) / 4f);      // pierścień
                    float dot = Mathf.Clamp01((8f - d) / 1.5f);                      // kropka w środku
                    float fill = d < 24f ? 0.22f : 0f;                               // lekkie wypełnienie
                    float a = Mathf.Max(ring, Mathf.Max(dot, fill));
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            tex.Apply();
            File.WriteAllBytes(SpritePath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(SpritePath, ImportAssetOptions.ForceUpdate);
            var ti = AssetImporter.GetAtPath(SpritePath) as TextureImporter;
            if (ti != null)
            {
                ti.textureType = TextureImporterType.Sprite;
                ti.spriteImportMode = SpriteImportMode.Single;
                ti.spritePixelsPerUnit = 64;
                ti.alphaIsTransparency = true;
                ti.mipmapEnabled = false;
                ti.textureCompression = TextureImporterCompression.Uncompressed;
                ti.SaveAndReimport();
            }
        }
        return AssetDatabase.LoadAssetAtPath<Sprite>(SpritePath);
    }
}
