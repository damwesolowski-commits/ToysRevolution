using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Tworzy prefaby istot zabijających: Spider, Roach, Ghost (Prefabs/Units). Działa sam, gdy prefabów brakuje;
/// ręcznie: menu „Toys Revolution → Utwórz prefaby istot zabijających”.
/// Każdy prefab ma obiekt „Route” z punktami Point 1 (start, pole istoty) i Point 2 (2 pola w prawo) –
/// dodawaj i przesuwaj punkty. Starsze prefaby (jeden punkt) dostają brakujący Point 1 automatycznie.
/// </summary>
[InitializeOnLoad]
public static class KillerCreaturePrefabBuilder
{
    private const string Dir = "Assets/Prefabs/Units";
    private const string SpriteDir = "Assets/Art/Sprites/Objects";
    private const string PlayerPrefab = "Assets/Prefabs/Units/Player.prefab";

    static KillerCreaturePrefabBuilder()
    {
        EditorApplication.delayCall += () => Ensure(false);
    }

    [MenuItem("Toys Revolution/Utwórz prefaby istot zabijających")]
    private static void Manual()
    {
        if (File.Exists(Dir + "/Spider.prefab") || File.Exists(Dir + "/Roach.prefab") || File.Exists(Dir + "/Ghost.prefab"))
        {
            if (!EditorUtility.DisplayDialog("Prefaby istot zabijających",
                    "Prefaby Spider, Roach lub Ghost już istnieją. Utworzyć je od nowa (zmiany w prefabach przepadną)?",
                    "Utwórz od nowa", "Anuluj"))
                return;
        }
        Ensure(true);
    }

    private static void Ensure(bool force)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        try
        {
            bool any = false;
            any |= Build("Spider", CreatureKind.Spider, 4, 1f, force);
            any |= Build("Roach", CreatureKind.Roach, 5, 1f, force);
            any |= Build("Ghost", CreatureKind.Ghost, 3, 0.8f, force);
            if (!force)
            {
                any |= Upgrade("Spider");
                any |= Upgrade("Roach");
                any |= Upgrade("Ghost");
            }
            if (any)
            {
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                Debug.Log("[KillerCreature] Utworzono prefaby istot zabijających w " + Dir);
            }
        }
        catch (System.Exception ex)
        {
            Debug.LogError("[KillerCreature] Nie udało się utworzyć prefabów: " + ex);
        }
    }

    /// <summary>Stary prefab (jedyny punkt „Point 1” 2 pola w prawo): dodaje start na polu istoty.</summary>
    private static bool Upgrade(string name)
    {
        string path = Dir + "/" + name + ".prefab";
        var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        var r = asset != null ? asset.transform.Find("Route") : null;
        if (r == null || r.childCount != 1 || r.GetChild(0).localPosition != new Vector3(2f, 0f, 0f)) return false;

        var root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            var route = root.transform.Find("Route");
            route.GetChild(0).name = "Point 2";
            var p1 = new GameObject("Point 1");
            p1.transform.SetParent(route, false);
            p1.transform.localPosition = Vector3.zero;
            p1.transform.SetSiblingIndex(0);
            PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
        return true;
    }

    private static bool Build(string name, CreatureKind kind, int speed, float alpha, bool force)
    {
        string path = Dir + "/" + name + ".prefab";
        if (!force && File.Exists(path)) return false;

        Sprite sprite = null;
        foreach (var o in AssetDatabase.LoadAllAssetsAtPath(SpriteDir + "/" + name + "_Sprite.png"))
        {
            sprite = o as Sprite;
            if (sprite != null) break;
        }
        if (sprite == null)
            Debug.LogWarning("[KillerCreature] Brak obrazka " + SpriteDir + "/" + name + "_Sprite.png – prefab bez obrazka.");

        // warstwa rysowania jak u żołnierza
        int layerId = 0, order = 0;
        var player = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefab);
        var psr = player != null ? player.GetComponentInChildren<SpriteRenderer>(true) : null;
        if (psr != null) { layerId = psr.sortingLayerID; order = psr.sortingOrder; }

        var root = new GameObject(name);
        try
        {
            var visual = new GameObject("Visual");
            visual.transform.SetParent(root.transform, false);
            visual.transform.localScale = Vector3.one * 0.85f;
            var sr = visual.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.sortingLayerID = layerId;
            sr.sortingOrder = order + (kind == CreatureKind.Ghost ? 5 : -1);
            sr.color = new Color(1f, 1f, 1f, alpha);

            var route = new GameObject("Route");
            route.transform.SetParent(root.transform, false);
            var p1 = new GameObject("Point 1");
            p1.transform.SetParent(route.transform, false);
            p1.transform.localPosition = Vector3.zero;
            var p2 = new GameObject("Point 2");
            p2.transform.SetParent(route.transform, false);
            p2.transform.localPosition = new Vector3(2f, 0f, 0f);

            var kc = root.AddComponent<KillerCreature>();
            kc.kind = kind;
            kc.speedLevel = speed;
            kc.routeMode = CreatureRouteMode.PingPong;
            kc.routeRoot = route.transform;
            kc.rotateToDirection = kind != CreatureKind.Ghost;
            kc.leavesTrail = kind == CreatureKind.Spider;

            root.AddComponent<AutoSnapToGrid>();

            Directory.CreateDirectory(Dir);
            PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
        return true;
    }
}
