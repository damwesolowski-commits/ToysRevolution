#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// Tworzy i uzupełnia katalog zasobów etapów (Assets/Resources/StageCatalog.asset): wszystkie prefaby z Assets/Prefabs,
/// wszystkie kafelki, bronie (WeaponConfig) i przybory (ItemConfig). Pozostałe zasoby (np. obrazki) dopisuje eksport sceny,
/// gdy są potrzebne. Menu: Toys Revolution → Etap z pliku → Odśwież katalog zasobów.
/// Po dodaniu nowego prefabu albo kafelka wystarczy odświeżyć katalog (eksport sceny robi to sam).
/// </summary>
public static class StageCatalogBuilder
{
    public const string AssetPath = "Assets/Resources/StageCatalog.asset";

    [MenuItem("Toys Revolution/Etap z pliku/Odśwież katalog zasobów", priority = 120)]
    private static void RefreshMenu()
    {
        int before;
        var cat = Refresh(out before);
        Debug.Log("[Etap] Katalog zasobów etapów: " + cat.entries.Count + " wpisów (nowych: " + Mathf.Max(0, cat.entries.Count - before) + "). Plik: " + AssetPath, cat);
    }

    public static StageCatalog Refresh()
    {
        int before;
        return Refresh(out before);
    }

    public static StageCatalog Refresh(out int countBefore)
    {
        var cat = AssetDatabase.LoadAssetAtPath<StageCatalog>(AssetPath);
        if (cat == null)
        {
            if (!AssetDatabase.IsValidFolder("Assets/Resources")) AssetDatabase.CreateFolder("Assets", "Resources");
            cat = ScriptableObject.CreateInstance<StageCatalog>();
            AssetDatabase.CreateAsset(cat, AssetPath);
        }

        // wpisy po usuniętych zasobach
        cat.entries.RemoveAll(e => e == null || e.asset == null || string.IsNullOrEmpty(e.key));
        cat.Invalidate();
        countBefore = cat.entries.Count;

        foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Prefabs" }))
            EnsureKey(cat, AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid)));

        foreach (string guid in AssetDatabase.FindAssets("t:TileBase", new[] { "Assets" }))
            EnsureKey(cat, AssetDatabase.LoadAssetAtPath<TileBase>(AssetDatabase.GUIDToAssetPath(guid)));

        foreach (string guid in AssetDatabase.FindAssets("t:WeaponConfig", new[] { "Assets" }))
            EnsureKey(cat, AssetDatabase.LoadAssetAtPath<WeaponConfig>(AssetDatabase.GUIDToAssetPath(guid)));

        foreach (string guid in AssetDatabase.FindAssets("t:ItemConfig", new[] { "Assets" }))
            EnsureKey(cat, AssetDatabase.LoadAssetAtPath<ItemConfig>(AssetDatabase.GUIDToAssetPath(guid)));

        UpdateWorldAssets(cat);
        Save(cat);
        return cat;
    }

    internal static bool UpdateWorldAssets(StageCatalog cat)
    {
        var paths = new List<string>();
        var sharedFiles = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
        foreach (var path in AssetDatabase.GetAllAssetPaths())
        {
            if (!WorldAssetPath.IsScoped(path.StartsWith("Assets/") ? path.Substring(7) : path)
                || AssetDatabase.IsValidFolder(path)) continue;
            paths.Add(path);
            var file = Path.ChangeExtension(path.Substring(7), null);
            if (WorldAssetPath.TryGetFamily(file, out var family, out int folder) && folder == 0)
                sharedFiles.Add(family);
        }

        int countBefore = cat.entries.Count;
        foreach (var path in paths)
        {
            if (path.StartsWith("Assets/Prefabs/"))
            {
                if (path.EndsWith(".prefab", System.StringComparison.OrdinalIgnoreCase))
                    EnsureKey(cat, AssetDatabase.LoadAssetAtPath<GameObject>(path));
                continue;
            }
            if (path.StartsWith("Assets/Tiles/"))
            {
                EnsureKey(cat, AssetDatabase.LoadAssetAtPath<TileBase>(path));
                continue;
            }

            var file = Path.ChangeExtension(path.Substring(7), null);
            if (!WorldAssetPath.TryGetFamily(file, out var family, out int folder)
                || (folder != 0 && !sharedFiles.Contains(family))) continue;
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(path))
                if (asset is Sprite || asset is AnimationClip || asset is RuntimeAnimatorController) EnsureKey(cat, asset);
        }

        bool changed = cat.entries.Count != countBefore;
        foreach (var entry in cat.entries)
        {
            if (entry?.asset == null) continue;
            string path = MakeKey(entry.asset, AssetDatabase.GetAssetPath(entry.asset), false);
            string scoped = WorldAssetPath.IsScoped(path) ? path : "";
            if ((entry.worldPath ?? "") == scoped) continue;
            entry.worldPath = scoped;
            changed = true;
        }
        return changed;
    }

    /// <summary>Porządkuje wpisy i zapisuje plik katalogu.</summary>
    public static void Save(StageCatalog cat)
    {
        cat.entries.Sort((a, b) => string.CompareOrdinal(a.key, b.key));
        cat.Invalidate();
        EditorUtility.SetDirty(cat);
        AssetDatabase.SaveAssetIfDirty(cat);
    }

    /// <summary>Klucz zasobu w katalogu; brakujący zasób jest dopisywany. Null, gdy to nie jest zasób z projektu.</summary>
    public static string EnsureKey(StageCatalog cat, Object asset)
    {
        if (cat == null || asset == null) return null;
        string key = cat.KeyOf(asset);
        if (key != null) return key;

        string path = AssetDatabase.GetAssetPath(asset);
        if (string.IsNullOrEmpty(path)) return null;

        key = UniqueKey(cat, MakeKey(asset, path, false), asset, path);
        string guid;
        long localId;
        if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset, out guid, out localId)) { guid = ""; localId = 0; }
        cat.entries.Add(new StageCatalog.Entry { key = key, guid = guid, localId = localId, asset = asset });
        cat.Invalidate();
        EditorUtility.SetDirty(cat);
        return key;
    }

    /// <summary>Klucz = ścieżka w projekcie bez „Assets/” i bez rozszerzenia; zasób wewnątrz pliku (obrazek z arkusza): „…#nazwa”.</summary>
    private static string MakeKey(Object asset, string path, bool keepExtension)
    {
        string key;
        if (!path.StartsWith("Assets/") && !path.StartsWith("Packages/"))
            return "builtin/" + asset.GetType().Name + "/" + asset.name;   // zasób wbudowany w Unity

        key = path.StartsWith("Assets/") ? path.Substring("Assets/".Length) : path;
        if (!keepExtension)
        {
            string ext = Path.GetExtension(key);
            if (!string.IsNullOrEmpty(ext)) key = key.Substring(0, key.Length - ext.Length);
        }
        if (!AssetDatabase.IsMainAsset(asset)) key += "#" + asset.name;
        return key;
    }

    private static string UniqueKey(StageCatalog cat, string key, Object asset, string path)
    {
        if (cat.Find(key) == null) return key;
        // dwa pliki o tej samej nazwie i różnych rozszerzeniach w jednym folderze
        string withExt = MakeKey(asset, path, true);
        if (cat.Find(withExt) == null) return withExt;
        for (int i = 2; i < 1000; i++)
            if (cat.Find(withExt + " (" + i + ")") == null) return withExt + " (" + i + ")";
        return withExt + " (" + asset.GetInstanceID() + ")";
    }
}
#endif
