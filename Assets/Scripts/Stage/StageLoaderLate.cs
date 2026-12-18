using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// WCZYTYWANIE ETAPU Z PLIKU – drugi krok. Budzi się po wszystkich stałych obiektach sceny „Stage”
/// (TileLogicManager, AstarPath, rejestry klocków…): dopasowuje siatkę tras do mapy i włącza obiekty etapu
/// przygotowane przez StageLoader. Gdy etap się nie wczytał – wraca do menu głównego z komunikatem.
/// </summary>
[UndoIgnore]
[DefaultExecutionOrder(10000)]
public sealed class StageLoaderLate : MonoBehaviour
{
    private void Awake()
    {
        var b = StageLoader.Pending;
        StageLoader.Pending = null;
        if (b == null) return;

        StageBuilder.Activate(b);

        var sb = new StringBuilder();
        sb.Append("[Etap] Wczytano „").Append(b.data.name).Append("” z pliku (").Append(StageLoader.LoadedRef)
          .Append("): kafelków ").Append(b.tilesPlaced).Append(", obiektów ").Append(b.objects.Count).Append('.');
        Debug.Log(sb.ToString());

        if (b.warnings.Count > 0)
        {
            var w = new StringBuilder();
            w.Append("[Etap] Uwagi przy wczytywaniu etapu (").Append(b.warnings.Count).Append("):");
            int shown = Mathf.Min(b.warnings.Count, 40);
            for (int i = 0; i < shown; i++) w.Append("\n - ").Append(b.warnings[i]);
            if (b.warnings.Count > shown) w.Append("\n - …i ").Append(b.warnings.Count - shown).Append(" kolejnych.");
            Debug.LogWarning(w.ToString());
        }
    }

    private void Start()
    {
        if (StageLoader.Error == null) return;

        // bez etapu scena jest pusta – wracamy do menu (jeśli jest w Build Settings) i tam pokazujemy powód
        StageSession.LastError = StageLoader.Error;
        StageLoader.Error = null;
        if (Application.CanStreamedLevelBeLoaded(MainMenu.SceneName))
            SceneManager.LoadScene(MainMenu.SceneName);
    }
}
