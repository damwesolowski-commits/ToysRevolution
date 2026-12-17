using UnityEditor;
using UnityEngine;

/// <summary>
/// Znaczniki do edycji towarzyszy (EnemyAI) w oknie Scene:
///  - punkty ścieżki (dzieci obiektu „PatrolPoints”) i narożniki pola pilnowania strażnika („GuardArea/Corner A”, „Corner B”)
///    same środkują się na polu siatki (AutoSnapToGrid) i mają widoczne kółko, które znika po włączeniu gry (EditorOnlyMarker).
/// Działa automatycznie przy każdej zmianie w Hierarchy, także dla punktów dodanych przez Cmd+D.
/// </summary>
[InitializeOnLoad]
public static class EnemyAiSceneHelper
{
    public static readonly Color CornerColor = new Color(1f, 0.85f, 0.1f, 0.95f);
    private static bool busy;

    static EnemyAiSceneHelper()
    {
        EditorApplication.hierarchyChanged += Fix;
        EditorApplication.delayCall += Fix;
    }

    private static void Fix()
    {
        if (busy || EditorApplication.isPlayingOrWillChangePlaymode) return;
        busy = true;
        try
        {
            foreach (var ai in Object.FindObjectsByType<EnemyAI>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (ai == null) continue;
                DecorateAll(ai, true);
            }
        }
        catch (System.Exception ex)
        {
            Debug.LogWarning("[EnemyAI] Nie udało się przygotować znaczników: " + ex.Message);
        }
        finally
        {
            busy = false;
        }
    }

    /// <summary>Dodaje brakujące znaczniki punktom ścieżki i narożnikom pola tego towarzysza.</summary>
    public static void DecorateAll(EnemyAI ai, bool undo)
    {
        var body = ai.GetComponent<SpriteRenderer>();
        Color c = EnemyTypeBadge.ColorOf(ai.type);
        c.a = 0.95f;

        Transform root = ai.patrolRoot != null ? ai.patrolRoot : ai.transform.Find("PatrolPoints");
        if (root != null && root != ai.transform)
            for (int i = 0; i < root.childCount; i++) Decorate(root.GetChild(i).gameObject, c, body, undo);

        Transform a = ai.guardCornerA != null ? ai.guardCornerA : ai.transform.Find("GuardArea/Corner A");
        Transform b = ai.guardCornerB != null ? ai.guardCornerB : ai.transform.Find("GuardArea/Corner B");
        if (a != null && a != ai.transform) Decorate(a.gameObject, CornerColor, body, undo);
        if (b != null && b != ai.transform) Decorate(b.gameObject, CornerColor, body, undo);
    }

    private static void Decorate(GameObject p, Color color, SpriteRenderer reference, bool undo)
    {
        if (p.GetComponent<AutoSnapToGrid>() == null)
        {
            if (undo) Undo.AddComponent<AutoSnapToGrid>(p); else p.AddComponent<AutoSnapToGrid>();
        }
        if (p.GetComponent<EditorOnlyMarker>() == null)
        {
            if (undo) Undo.AddComponent<EditorOnlyMarker>(p); else p.AddComponent<EditorOnlyMarker>();
        }
        if (p.GetComponent<SpriteRenderer>() == null)
        {
            SpriteRenderer sr = undo ? Undo.AddComponent<SpriteRenderer>(p) : p.AddComponent<SpriteRenderer>();
            sr.sprite = KillerCreatureRouteHelper.GetSprite();
            sr.color = color;
            if (reference != null)
            {
                sr.sortingLayerID = reference.sortingLayerID;
                sr.sortingOrder = reference.sortingOrder + 20;
            }
            p.transform.localScale = Vector3.one * 0.7f;
        }
    }
}
