using System;
using UnityEngine;

/// <summary>
/// WCZYTYWANIE ETAPU Z PLIKU – pierwszy krok. Siedzi w scenie „Stage” (obiekt „StageLoader”, razem z StageLoaderLate)
/// i budzi się przed wszystkimi innymi skryptami sceny: czyta plik etapu wskazany przez StageSession,
/// maluje kafelki i przygotowuje obiekty (jeszcze nieaktywne). Resztę kończy StageLoaderLate.
/// Scenę „Stage” tworzy skrypt edytora: Toys Revolution → Etap z pliku → Utwórz scenę etapu.
/// W tej samej scenie działa edytor map: gdy to on ma się uruchomić (MapEditorSession), etap nie jest wczytywany.
/// </summary>
[UndoIgnore]
[DefaultExecutionOrder(-20000)]   // przed wszystkim innym w scenie (AstarPath ma -10000)
public sealed class StageLoader : MonoBehaviour
{
    /// <summary>Etap przygotowany w tej klatce – odbiera go StageLoaderLate.</summary>
    public static StageBuilder.Built Pending;

    /// <summary>Powód, dla którego etap się nie wczytał (null = wszystko w porządku).</summary>
    public static string Error;

    /// <summary>Adres pliku etapu wczytywanego w tej scenie (do komunikatów).</summary>
    public static string LoadedRef;

    private void Awake()
    {
        Pending = null;
        Error = null;

        // edytor map: zamiast etapu uruchamia się edytor (wyłącza obiekty gry, zanim ich skrypty się obudzą)
        if (MapEditorSession.TakeEditorRequest())
        {
            MapEditor.Boot(this);
            return;
        }

        string stageRef = StageSession.TakePending();
        if (stageRef == null)
        {
            // scena uruchomiona wprost, bez wskazania etapu: pierwszy etap kampanii, jeśli jest już w pliku
            string first = StageFiles.CampaignRef(0, 1);
            if (StageFiles.Exists(first)) stageRef = first;
        }
        if (stageRef == null)
        {
            Fail("Nie wskazano etapu do wczytania. W Unity użyj menu „Toys Revolution → Etap z pliku → Graj w wyeksportowany etap”.");
            return;
        }

        LoadedRef = stageRef;
        bool test = MapEditorSession.IsTestStage(stageRef);   // test uruchomiony z edytora map
        string error;
        var data = StageFiles.Load(stageRef, out error);
        if (data == null) { Fail(error); return; }

        var catalog = StageCatalog.Instance;
        if (catalog == null) { Fail("Brak katalogu zasobów etapów (Assets/Resources/StageCatalog.asset)."); return; }

        try
        {
            Pending = StageBuilder.Prepare(data, transform, catalog);
            StageSession.SetCurrent(stageRef, data, gameObject.scene);
            if (test)
            {
                // mapa zostaje w tym samym miejscu ekranu co w edytorze; pasek u góry pozwala do niego wrócić
                MapEditorSession.ApplyTestCamera(Pending);
                StageTestBanner.Ensure();
            }
            if (data.world >= 0 && data.world < CampaignData.Worlds.Length && data.stage != 0)
            {
                CampaignData.CurrentWorld = data.world;
                CampaignData.CurrentStage = data.stage;
            }
        }
        catch (Exception ex)
        {
            Debug.LogException(ex);
            Fail("Nie udało się zbudować etapu z pliku (szczegóły w Console).");
        }
    }

    private static void Fail(string message)
    {
        Error = message ?? "Nie udało się wczytać etapu.";
        Debug.LogError("[Etap] " + Error);
    }
}
