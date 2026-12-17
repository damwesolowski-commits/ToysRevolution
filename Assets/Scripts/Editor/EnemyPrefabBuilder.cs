using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Tworzy prefaby 7 typów towarzyszy (EnemyAI) w Prefabs/Units/Enemies. Wzorem jest prefab
/// Enemy_AttackReturn (wygląd, paski życia i akcji, ruch); pozostałe typy powstają jako jego kopie z innym typem.
/// Działa sam, gdy któregoś prefabu brakuje; ręcznie: menu „Toys Revolution → Utwórz prefaby towarzyszy (7 typów)”.
/// (Pierwotnie wzorem był stary prefab Enemy_AttackingAndRetreating z drzewem Behavior Designer – usunięty 17.12.2026.)
/// </summary>
[InitializeOnLoad]
public static class EnemyPrefabBuilder
{
    private const string ParentDir = "Assets/Prefabs/Units";
    private const string DirName = "Enemies";
    private const string Dir = ParentDir + "/" + DirName;
    private const string Template = Dir + "/Enemy_AttackReturn.prefab";

    private static readonly (string name, EnemyType type)[] Prefabs =
    {
        ("Enemy_AttackReturn", EnemyType.AttackReturn),
        ("Enemy_Attack", EnemyType.Attack),
        ("Enemy_Guard", EnemyType.Guard),
        ("Enemy_General", EnemyType.General),
        ("Enemy_Pacifist", EnemyType.Pacifist),
        ("Enemy_Sly", EnemyType.Sly),
        ("Enemy_Thief", EnemyType.Thief),
    };

    static EnemyPrefabBuilder()
    {
        EditorApplication.delayCall += () => Ensure(false);
    }

    [MenuItem("Toys Revolution/Utwórz prefaby towarzyszy (7 typów)")]
    private static void Manual()
    {
        bool exists = false;
        foreach (var p in Prefabs)
            if (p.name != "Enemy_AttackReturn" && File.Exists(Dir + "/" + p.name + ".prefab")) exists = true;
        if (exists && !EditorUtility.DisplayDialog("Prefaby towarzyszy",
                "Utworzyć od nowa prefaby 6 typów jako kopie Enemy_AttackReturn? Zmiany zrobione ręcznie w tych 6 prefabach przepadną " +
                "(Enemy_AttackReturn zostaje bez zmian – zmieniaj wygląd w nim, a potem użyj tej opcji).",
                "Utwórz od nowa", "Anuluj"))
            return;
        Ensure(true);
    }

    private static void Ensure(bool force)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (!File.Exists(Template))
        {
            if (force) Debug.LogWarning("[EnemyAI] Brak szablonu " + Template + " – nie można utworzyć prefabów towarzyszy.");
            return;
        }

        try
        {
            int built = 0;
            foreach (var p in Prefabs)
                if (p.name != "Enemy_AttackReturn" && Build(p.name, p.type, force)) built++;
            if (built > 0)
            {
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                Debug.Log("[EnemyAI] Utworzono prefaby towarzyszy (" + built + ") w " + Dir);
            }
        }
        catch (System.Exception ex)
        {
            Debug.LogError("[EnemyAI] Nie udało się utworzyć prefabów towarzyszy: " + ex);
        }
    }

    private static bool Build(string prefabName, EnemyType type, bool force)
    {
        string path = Dir + "/" + prefabName + ".prefab";
        if (!force && File.Exists(path)) return false;
        if (!AssetDatabase.IsValidFolder(Dir)) AssetDatabase.CreateFolder(ParentDir, DirName);

        GameObject root = PrefabUtility.LoadPrefabContents(Template);
        try
        {
            root.name = prefabName;

            // ścieżka: domyślnie bez punktów (towarzysz stoi w miejscu); punkty dodaje się przyciskiem w Inspectorze
            Transform patrolRoot = root.transform.Find("PatrolPoints");
            if (patrolRoot == null)
            {
                var go = new GameObject("PatrolPoints");
                go.transform.SetParent(root.transform, false);
                patrolRoot = go.transform;
            }
            for (int i = patrolRoot.childCount - 1; i >= 0; i--)
                Object.DestroyImmediate(patrolRoot.GetChild(i).gameObject, true);
            patrolRoot.localPosition = Vector3.zero;

            var ai = root.GetComponent<EnemyAI>();
            if (ai == null) ai = root.AddComponent<EnemyAI>();
            ai.type = type;
            ai.detectionRange = 4;
            ai.patrolRoot = patrolRoot;
            ai.patrolMode = EnemyPatrolMode.Loop;

            // towarzysze nie podnoszą przedmiotów z mapy (opis pola CanPickupItems: „Enemy = false”)
            var inv = root.GetComponent<UnitInventory>();
            if (inv != null) inv.CanPickupItems = false;

            if (type == EnemyType.Guard)
            {
                var area = new GameObject("GuardArea");
                area.transform.SetParent(root.transform, false);
                var a = new GameObject("Corner A");
                a.transform.SetParent(area.transform, false);
                a.transform.localPosition = new Vector3(-2f, -2f, 0f);
                var b2 = new GameObject("Corner B");
                b2.transform.SetParent(area.transform, false);
                b2.transform.localPosition = new Vector3(2f, 2f, 0f);
                ai.guardCornerA = a.transform;
                ai.guardCornerB = b2.transform;
            }

            ai.ApplyTypeSprite();   // ciało w kolorze typu
            EnemyAiSceneHelper.DecorateAll(ai, false);
            PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
        return true;
    }
}
