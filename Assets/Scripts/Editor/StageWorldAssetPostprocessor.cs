#if UNITY_EDITOR
using System;
using UnityEditor;

internal sealed class StageWorldAssetPostprocessor : AssetPostprocessor
{
    private static bool scheduled;

    private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom, bool didDomainReload)
    {
        if (scheduled || !(didDomainReload || Array.Exists(imported, Relevant) || Array.Exists(deleted, Relevant)
            || Array.Exists(moved, Relevant) || Array.Exists(movedFrom, Relevant))) return;
        scheduled = true;
        EditorApplication.delayCall += Refresh;
    }

    private static bool Relevant(string path)
    {
        return path.StartsWith("Assets/Prefabs/", StringComparison.Ordinal)
            || path.StartsWith("Assets/Tiles/", StringComparison.Ordinal)
            || path.StartsWith("Assets/Art/Sprites/", StringComparison.Ordinal)
            || path.StartsWith("Assets/Art/Animations/", StringComparison.Ordinal);
    }

    private static void Refresh()
    {
        scheduled = false;
        var catalog = AssetDatabase.LoadAssetAtPath<StageCatalog>(StageCatalogBuilder.AssetPath);
        if (catalog != null && StageCatalogBuilder.UpdateWorldAssets(catalog)) StageCatalogBuilder.Save(catalog);
    }
}
#endif
