#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// Kafelki dla nowych obrazków terenu automatycznego (droga, brzegi wody – zestawy z MapTerrains.cs) i schodów.
/// Menu: Toys Revolution → Teren automatyczny → Utwórz kafelki z nowych obrazków. To samo robi się samo przy
/// „Edytor map (uruchom)”.
///
/// Jak dodać kafelek do zestawu: obrazek PNG wrzucić do Assets/Art/Sprites/Ground z nazwą zaczynającą się jak reszta
/// zestawu (np. „Forest_Road_41.png”, „Forest_ChasmWater_MojBrzeg.png”) i użyć tej opcji. Dla każdego takiego obrazka,
/// którego nie używa jeszcze żaden kafelek, powstaje kafelek w folderze krainy (Assets/Tiles/Ground/…) o tej samej nazwie: kopia innego
/// kafelka z tego zestawu z podmienionym obrazkiem. Obrazek dostaje te same ustawienia importu co obrazek tamtego
/// kafelka (wielkość pola, filtrowanie, kompresja). Kształt kafelka edytor map rozpoznaje potem sam, po obrazku.
/// Istniejących kafelków i obrazków ta opcja nie zmienia.
/// </summary>
public static class TerrainTileBuilder
{
    private const string SpriteFolder = "Assets/Art/Sprites/Ground";
    private const string TileFolder = "Assets/Tiles/Ground";

    [MenuItem("Toys Revolution/Teren automatyczny/Utwórz kafelki z nowych obrazków", priority = 60)]
    private static void CreateMenu()
    {
        int made = CreateMissing(true);
        StageCatalogBuilder.Refresh();
        EditorUtility.DisplayDialog("Teren automatyczny",
            made > 0 ? "Utworzone kafelki: " + made + ". Lista jest w Console. Są już w palecie edytora map."
                     : "Nie ma nowych obrazków – każdy obrazek zestawów terenu ma już swój kafelek.", "OK");
    }

    /// <summary>Tworzy brakujące kafelki. Zwraca ich liczbę. verbose = pisz do Console także wtedy, gdy nic nie było do zrobienia.</summary>
    public static int CreateMissing(bool verbose)
    {
        int made = 0;
        try
        {
            if (!AssetDatabase.IsValidFolder(SpriteFolder) || !AssetDatabase.IsValidFolder(TileFolder)) return 0;

            // obrazki już używane przez kafelki oraz wzorzec (pierwszy kafelek) każdego zestawu
            var used = new HashSet<string>();
            var template = new Dictionary<string, string>();
            var tileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var tilePaths = new List<string>();
            foreach (string guid in AssetDatabase.FindAssets("t:TileBase", new[] { "Assets" }))
                tilePaths.Add(AssetDatabase.GUIDToAssetPath(guid));
            tilePaths.Sort(StringComparer.Ordinal);
            foreach (string path in tilePaths)
            {
                var tile = AssetDatabase.LoadAssetAtPath<TileBase>(path);
                if (tile == null) continue;
                Sprite sprite = SpriteOf(tile);
                if (sprite != null) used.Add(AssetDatabase.GetAssetPath(sprite));
                if (!path.StartsWith(TileFolder + "/", StringComparison.Ordinal)) continue;
                string name = Path.GetFileNameWithoutExtension(path);
                tileNames.Add(name);
                string set = SetOf(name);
                if (set != null && sprite != null && !template.ContainsKey(set)) template[set] = path;
            }

            var pngs = new List<string>();
            foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { SpriteFolder }))
                pngs.Add(AssetDatabase.GUIDToAssetPath(guid));
            pngs.Sort(StringComparer.Ordinal);

            var log = new List<string>();
            foreach (string png in pngs)
            {
                string name = Path.GetFileNameWithoutExtension(png);
                string set = SetOf(name);
                if (set == null || used.Contains(png) || tileNames.Contains(name)) continue;
                string from;
                if (!template.TryGetValue(set, out from)) continue;   // zestaw bez żadnego kafelka – nie ma z czego skopiować

                var source = AssetDatabase.LoadAssetAtPath<TileBase>(from);
                Sprite sourceSprite = SpriteOf(source);
                CopyImport(AssetDatabase.GetAssetPath(sourceSprite), png);
                var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(png);
                if (sprite == null) { Debug.LogWarning("[Edytor] Obrazek „" + png + "” nie dał się wczytać jako pojedynczy sprite – pomijam."); continue; }

                string tilePath = Path.GetDirectoryName(from).Replace('\\', '/') + "/" + name + ".asset";   // obok wzorca, czyli w folderze krainy
                if (!AssetDatabase.CopyAsset(from, tilePath)) { Debug.LogWarning("[Edytor] Nie udało się utworzyć kafelka „" + tilePath + "”."); continue; }
                var made1 = AssetDatabase.LoadAssetAtPath<TileBase>(tilePath);
                if (made1 == null || !SetSprite(made1, sprite))
                {
                    Debug.LogWarning("[Edytor] Kafelek „" + tilePath + "”: nie udało się podmienić obrazka.");
                    continue;
                }
                made1.name = name;
                EditorUtility.SetDirty(made1);
                tileNames.Add(name);
                used.Add(png);
                log.Add(name);
                made++;
            }

            if (made > 0)
            {
                AssetDatabase.SaveAssets();
                Debug.Log("[Edytor] Teren automatyczny – nowe kafelki (" + made + "): " + string.Join(", ", log.ToArray()) + ".");
            }
            else if (verbose) Debug.Log("[Edytor] Teren automatyczny – brak nowych obrazków do zamiany na kafelki.");
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[Edytor] Tworzenie kafelków terenu przerwane: " + ex.Message);
        }
        return made;
    }

    // Zestaw obrazka: tereny automatyczne (MapTerrains) oraz schody („Forest_Stairs_2B4” → „Forest_Stairs”;
    // wzorcem jest wtedy inny kafelek schodów tej krainy, a która to część, mówi sama nazwa).
    private static string SetOf(string name)
    {
        string set = MapTerrains.SetOf(name);
        if (set != null) return set;
        int at = name.IndexOf("_Stairs", StringComparison.Ordinal);
        if (at <= 0) return null;
        int end = at + "_Stairs".Length;
        return end == name.Length || name[end] == '_' ? name.Substring(0, end) : null;
    }

    // Obrazek kafelka: zwykły Tile ma pole m_Sprite, RuleTile (używany tu jako zwykły kafelek) – m_DefaultSprite.
    private static SerializedProperty SpriteProperty(SerializedObject so)
    {
        var p = so.FindProperty("m_DefaultSprite");
        return p != null && p.propertyType == SerializedPropertyType.ObjectReference ? p : so.FindProperty("m_Sprite");
    }

    private static Sprite SpriteOf(TileBase tile)
    {
        if (tile == null) return null;
        var p = SpriteProperty(new SerializedObject(tile));
        return p != null && p.propertyType == SerializedPropertyType.ObjectReference ? p.objectReferenceValue as Sprite : null;
    }

    private static bool SetSprite(TileBase tile, Sprite sprite)
    {
        var so = new SerializedObject(tile);
        var p = SpriteProperty(so);
        if (p == null || p.propertyType != SerializedPropertyType.ObjectReference) return false;
        p.objectReferenceValue = sprite;
        so.ApplyModifiedPropertiesWithoutUndo();
        return true;
    }

    /// <summary>Nowy obrazek dostaje ustawienia importu obrazka wzorcowego (pojedynczy sprite).</summary>
    private static void CopyImport(string fromPath, string toPath)
    {
        var from = AssetImporter.GetAtPath(fromPath) as TextureImporter;
        var to = AssetImporter.GetAtPath(toPath) as TextureImporter;
        if (from == null || to == null) return;

        var settings = new TextureImporterSettings();
        from.ReadTextureSettings(settings);
        to.SetTextureSettings(settings);
        to.textureType = TextureImporterType.Sprite;
        to.spriteImportMode = SpriteImportMode.Single;
        to.spritePixelsPerUnit = from.spritePixelsPerUnit;
        to.SetPlatformTextureSettings(from.GetDefaultPlatformTextureSettings());
        foreach (string platform in new[] { "Standalone", "Android", "iPhone", "WebGL" })
        {
            var ps = from.GetPlatformTextureSettings(platform);
            if (ps != null && ps.overridden) to.SetPlatformTextureSettings(ps);
        }
        to.SaveAndReimport();
    }
}
#endif
