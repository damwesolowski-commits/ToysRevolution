using UnityEditor;
using UnityEngine;

/// <summary>
/// Inspector towarzysza (EnemyAI): opis wybranego typu i przyciski do budowania ścieżki oraz pola pilnowania.
/// W oknie Scene, gdy towarzysz jest zaznaczony, punkty ścieżki i narożniki pola pilnowania mają kropki,
/// które można przeciągać myszą (same ustawiają się na środku pola siatki).
/// </summary>
[CustomEditor(typeof(EnemyAI))]
[CanEditMultipleObjects]
public class EnemyAIEditor : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();

        if (targets.Length != 1) return;
        var ai = (EnemyAI)target;

        EditorGUILayout.Space();
        EditorGUILayout.HelpBox(Describe(ai.type), MessageType.Info);

        if (Application.isPlaying) return;
        if (EditorUtility.IsPersistent(ai))
        {
            EditorGUILayout.HelpBox("Ścieżkę i pole pilnowania ustawiasz na towarzyszu wstawionym na mapę.", MessageType.None);
            return;
        }

        // --- ścieżka ---
        Transform root = PatrolRootOf(ai);
        int count = root != null ? root.childCount : 0;
        EditorGUILayout.LabelField("Ścieżka", count == 0 ? "brak punktów – stoi w miejscu" : "punktów: " + count);

        bool addClicked, removeClicked;
        EditorGUILayout.BeginHorizontal();
        addClicked = GUILayout.Button("Dodaj punkt ścieżki");
        EditorGUI.BeginDisabledGroup(count == 0);
        removeClicked = GUILayout.Button("Usuń ostatni punkt");
        EditorGUI.EndDisabledGroup();
        EditorGUILayout.EndHorizontal();

        EditorGUILayout.HelpBox("Towarzysz chodzi ze swojego miejsca przez punkty 1, 2, 3… Punkt przesuwasz w oknie Scene: " +
                                "zaznacz towarzysza, złap kropkę punktu i przeciągnij.", MessageType.None);

        // --- pole pilnowania (strażnik) ---
        bool createArea = false;
        if (ai.type == EnemyType.Guard)
        {
            bool hasArea = CornerOf(ai, ai.guardCornerA, "Corner A") != null && CornerOf(ai, ai.guardCornerB, "Corner B") != null;
            if (!hasArea)
            {
                EditorGUILayout.HelpBox("Strażnik nie ma pola pilnowania.", MessageType.Warning);
                createArea = GUILayout.Button("Utwórz pole pilnowania");
            }
            else
            {
                EditorGUILayout.HelpBox("Pole pilnowania to żółty prostokąt w oknie Scene. Zmieniasz je, przeciągając " +
                                        "żółte kropki w dwóch jego narożnikach.", MessageType.None);
            }
        }

        // zmiany w scenie dopiero po narysowaniu całego Inspectora
        if (addClicked) AddPatrolPoint(ai);
        else if (removeClicked) RemoveLastPoint(ai);
        else if (createArea) CreateGuardArea(ai);
    }

    // ------------------------------------------------------------------
    //  Okno Scene: kropki do przeciągania
    // ------------------------------------------------------------------

    private void OnSceneGUI()
    {
        var ai = target as EnemyAI;
        if (ai == null || Application.isPlaying) return;

        Transform root = PatrolRootOf(ai);
        if (root != null)
        {
            Color c = EnemyTypeBadge.ColorOf(ai.type);
            for (int i = 0; i < root.childCount; i++) DragDot(root.GetChild(i), c, "Przesuń punkt ścieżki");
        }

        if (ai.type == EnemyType.Guard)
        {
            DragDot(CornerOf(ai, ai.guardCornerA, "Corner A"), EnemyAiSceneHelper.CornerColor, "Zmień pole pilnowania");
            DragDot(CornerOf(ai, ai.guardCornerB, "Corner B"), EnemyAiSceneHelper.CornerColor, "Zmień pole pilnowania");
        }
    }

    /// <summary>Kropka, którą można przeciągnąć myszą; obiekt ląduje na środku pola siatki pod kursorem.</summary>
    private static void DragDot(Transform t, Color color, string undoName)
    {
        if (t == null) return;
        Vector3 pos = t.position;
        float size = HandleUtility.GetHandleSize(pos) * 0.09f;

        Color old = Handles.color;
        Handles.color = color;
        EditorGUI.BeginChangeCheck();
        Vector3 moved = Handles.FreeMoveHandle(pos, size, Vector3.zero, Handles.DotHandleCap);
        bool changed = EditorGUI.EndChangeCheck();
        Handles.color = old;
        if (!changed) return;

        moved = SnapToTile(moved);
        if ((moved - pos).sqrMagnitude < 0.0001f) return;
        Undo.RecordObject(t, undoName);
        t.position = moved;
    }

    private static Vector3 SnapToTile(Vector3 p)
    {
        return new Vector3(Mathf.Floor(p.x) + 0.5f, Mathf.Floor(p.y) + 0.5f, 0f);
    }

    // ------------------------------------------------------------------
    //  Pomocnicze
    // ------------------------------------------------------------------

    private static Transform PatrolRootOf(EnemyAI ai)
    {
        Transform root = ai.patrolRoot != null ? ai.patrolRoot : ai.transform.Find("PatrolPoints");
        return root != null && root != ai.transform ? root : null;
    }

    private static Transform CornerOf(EnemyAI ai, Transform assigned, string cornerName)
    {
        Transform t = assigned != null ? assigned : ai.transform.Find("GuardArea/" + cornerName);
        return t != null && t != ai.transform ? t : null;
    }

    private static string Describe(EnemyType t)
    {
        switch (t)
        {
            case EnemyType.AttackReturn:
                return "Atakująco-powracający: żołnierza w zasięgu ściga i atakuje, dopóki ten nie zginie albo nie znajdzie się " +
                       "w miejscu niedostępnym. Potem wraca na swoje miejsce (albo na ścieżkę).";
            case EnemyType.Attack:
                return "Atakujący: ściga i atakuje jak atakująco-powracający, ale po pościgu zostaje tam, gdzie pościg się skończył.";
            case EnemyType.Guard:
                return "Strażnik: ściga tylko żołnierzy stojących w jego polu pilnowania i sam z niego nie wychodzi. " +
                       "Żołnierza w zasięgu swojej broni atakuje zawsze.";
            case EnemyType.General:
                return "Generał: atakuje, potem ucieka, dopóki ładuje się jego pasek akcji, i atakuje znowu.";
            case EnemyType.Pacifist:
                return "Pacyfista: nikogo nie zaczepia. Zaatakowany (albo okradziony) ściga i atakuje tylko tego żołnierza.";
            case EnemyType.Sly:
                return "Cwaniak: zaczepia tylko żołnierzy ze słabszą bronią (mniejsze obrażenia) niż jego. " +
                       "Wobec pozostałych zachowuje się jak pacyfista.";
            case EnemyType.Thief:
                return "Złodziej: gdy nie ma broni, zabiera broń pierwszemu żołnierzowi, z którym ma kontakt – zanim ten go uderzy. " +
                       "Poza tym jak atakująco-powracający.";
            default:
                return "";
        }
    }

    // ------------------------------------------------------------------
    //  Przyciski
    // ------------------------------------------------------------------

    private static void AddPatrolPoint(EnemyAI ai)
    {
        const string undoName = "Dodaj punkt ścieżki";

        Transform root = PatrolRootOf(ai);
        if (root == null)
        {
            var rootGo = new GameObject("PatrolPoints");
            Undo.RegisterCreatedObjectUndo(rootGo, undoName);
            rootGo.transform.SetParent(ai.transform, false);
            root = rootGo.transform;
            Undo.RecordObject(ai, undoName);
            ai.patrolRoot = root;
            EditorUtility.SetDirty(ai);
        }

        // nowy punkt: 2 pola dalej w kierunku ostatniego odcinka ścieżki (pierwszy punkt: 2 pola w prawo od towarzysza)
        int n = root.childCount;
        Vector3 last = n > 0 ? root.GetChild(n - 1).position : ai.transform.position;
        Vector3 prev = n > 1 ? root.GetChild(n - 2).position : ai.transform.position;
        Vector3 dir = last - prev;
        dir.z = 0f;
        if (dir.sqrMagnitude < 0.01f) dir = Vector3.right;
        else dir = Mathf.Abs(dir.x) >= Mathf.Abs(dir.y) ? new Vector3(Mathf.Sign(dir.x), 0f, 0f) : new Vector3(0f, Mathf.Sign(dir.y), 0f);

        var point = new GameObject("Point " + (n + 1));
        Undo.RegisterCreatedObjectUndo(point, undoName);
        point.transform.SetParent(root, false);
        point.transform.position = SnapToTile(last + dir * 2f);

        EnemyAiSceneHelper.DecorateAll(ai, true);
        EditorGUIUtility.PingObject(point);
        SceneView.RepaintAll();
    }

    private static void RemoveLastPoint(EnemyAI ai)
    {
        Transform root = PatrolRootOf(ai);
        if (root == null || root.childCount == 0) return;

        GameObject last = root.GetChild(root.childCount - 1).gameObject;
        if (PrefabUtility.IsPartOfPrefabInstance(last) && !PrefabUtility.IsAddedGameObjectOverride(last))
        {
            Debug.LogWarning("[EnemyAI] Punkt „" + last.name + "” jest częścią prefabu – usuń go po otwarciu prefabu.", last);
            return;
        }
        Undo.DestroyObjectImmediate(last);
        SceneView.RepaintAll();
    }

    private static void CreateGuardArea(EnemyAI ai)
    {
        const string undoName = "Utwórz pole pilnowania";

        Transform area = ai.transform.Find("GuardArea");
        if (area == null)
        {
            var areaGo = new GameObject("GuardArea");
            Undo.RegisterCreatedObjectUndo(areaGo, undoName);
            areaGo.transform.SetParent(ai.transform, false);
            area = areaGo.transform;
        }

        Transform a = area.Find("Corner A");
        if (a == null) a = NewCorner(area, "Corner A", new Vector3(-2f, -2f, 0f), undoName);
        Transform b = area.Find("Corner B");
        if (b == null) b = NewCorner(area, "Corner B", new Vector3(2f, 2f, 0f), undoName);

        Undo.RecordObject(ai, undoName);
        ai.guardCornerA = a;
        ai.guardCornerB = b;
        EditorUtility.SetDirty(ai);

        EnemyAiSceneHelper.DecorateAll(ai, true);
        SceneView.RepaintAll();
    }

    private static Transform NewCorner(Transform area, string cornerName, Vector3 localPos, string undoName)
    {
        var go = new GameObject(cornerName);
        Undo.RegisterCreatedObjectUndo(go, undoName);
        go.transform.SetParent(area, false);
        go.transform.localPosition = localPos;
        return go.transform;
    }
}
