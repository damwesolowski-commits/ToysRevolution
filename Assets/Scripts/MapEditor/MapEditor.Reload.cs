using System;
using UnityEngine;

/// <summary>
/// EDYTOR MAP – przeładowanie skryptów w trakcie Play (tylko w Unity). Gdy Unity kompiluje zmienione skrypty przy
/// włączonym edytorze, gubi wszystko, czego nie umie zapisać (etap w edycji, widok mapy), i dotąd edytor co klatkę
/// zgłaszał NullReferenceException („zawieszenie”). Teraz tuż przed przeładowaniem etap trafia do pliku
/// „_kopia-przeladowania” (folder etapów gracza), a po przeładowaniu edytor sam otwiera się od nowa z tym etapem,
/// w tym samym miejscu mapy, z tym samym narzędziem i elementem. Historia „Cofnij” zaczyna się od nowa.
/// W gotowej grze skrypty się nie przeładowują, więc tam ten kod nic nie robi.
/// </summary>
public sealed partial class MapEditor
{
    /// <summary>Plik z etapem zapisanym tuż przed przeładowaniem skryptów.</summary>
    public const string ReloadName = "_kopia-przeladowania";

    // Pole bez zapisu: po przeładowaniu skryptów wraca do false – po tym edytor poznaje, że stracił swój stan.
    [NonSerialized] private bool alive;

#if UNITY_EDITOR
    private const string ReloadKey = "TR_MapEditorReload";

    [UnityEditor.InitializeOnLoadMethod]
    private static void HookReload()
    {
        UnityEditor.AssemblyReloadEvents.beforeAssemblyReload -= BeforeReload;
        UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += BeforeReload;
    }

    private static void BeforeReload()
    {
        var ed = Instance;
        if (!Application.isPlaying || ed == null || !ed.alive || ed.model == null || ed.leaving) return;
        try
        {
            string path = StageFiles.PathOf(StageFiles.UserPrefix + ReloadName);
            string error;
            ed.EndStroke(false);
            if (path == null || !StageFiles.SaveToPath(path, ed.model.Data, out error)) return;
            ed.SaveSession();
            var s = new ReloadState
            {
                fileRef = ed.model.FileRef ?? "",
                dirty = ed.model.Dirty,
                hasView = MapEditorSession.HasView,
                viewX = MapEditorSession.ViewPosition.x, viewY = MapEditorSession.ViewPosition.y, viewZ = MapEditorSession.ViewPosition.z,
                zoom = MapEditorSession.ViewZoom,
                tool = MapEditorSession.Tool ?? "", category = MapEditorSession.Category ?? "", element = MapEditorSession.ElementKey ?? "",
            };
            UnityEditor.SessionState.SetString(ReloadKey, JsonUtility.ToJson(s));
        }
        catch (Exception ex) { Debug.LogWarning("[Edytor] Nie udało się zapisać etapu przed przeładowaniem skryptów: " + ex.Message); }
    }

    [Serializable]
    private sealed class ReloadState
    {
        public string fileRef;
        public bool dirty;
        public bool hasView;
        public float viewX, viewY, viewZ, zoom;
        public string tool, category, element;
    }
#endif

    /// <summary>Po przeładowaniu skryptów: otwiera edytor od nowa z etapem zapisanym tuż przed przeładowaniem.</summary>
    private void RecoverAfterReload()
    {
        if (alive) return;
        alive = true;   // tylko jedna próba na ten obiekt (nowy edytor powstanie razem ze sceną)
#if UNITY_EDITOR
        string json = UnityEditor.SessionState.GetString(ReloadKey, "");
        UnityEditor.SessionState.EraseString(ReloadKey);
        ReloadState s = null;
        try { if (!string.IsNullOrEmpty(json)) s = JsonUtility.FromJson<ReloadState>(json); } catch { s = null; }

        MapModel m = null;
        if (s != null)
        {
            string error;
            var data = StageFiles.Load(StageFiles.UserPrefix + ReloadName, out error);
            if (data != null)
            {
                m = new MapModel(data, string.IsNullOrEmpty(s.fileRef) ? null : s.fileRef);
                if (s.dirty) m.Touch();
            }
            else Debug.LogWarning("[Edytor] " + error);
            MapEditorSession.HasView = s.hasView;
            MapEditorSession.ViewPosition = new Vector3(s.viewX, s.viewY, s.viewZ);
            MapEditorSession.ViewZoom = s.zoom;
            MapEditorSession.Tool = s.tool;
            MapEditorSession.Category = s.category;
            MapEditorSession.ElementKey = s.element;
        }
        MapEditorSession.Model = m;   // null = edytor otworzy ostatnio zapisany plik
        Debug.Log("[Edytor] Skrypty przeładowane w trakcie Play – edytor map otwiera się od nowa" +
                  (m != null ? " z etapem sprzed przeładowania (historia „Cofnij” zaczyna się od nowa)." : "."));
        leaving = true;
        MapEditorSession.Open();
#endif
    }
}
