using UnityEngine;

/// <summary>
/// Struktura kampanii z GDD („Krainy i etapy”): krainy, liczba etapów, tajne etapy, kolory.
/// Postęp zapisywany w PlayerPrefs (docelowo zastąpi go system zapisu gry).
/// Konwencja nazw scen etapów: Stage_{kraina:00}_{etap}, np. Stage_02_1; tajny etap: Stage_02_Secret.
/// Wyjątek: Trening w lesie, etap 1 = obecna scena testowa „SampleScene”.
/// </summary>
public static class CampaignData
{
    /// <summary>Na czas prac nad grą: wszystkie krainy i etapy odblokowane. Przed wydaniem ustaw na false.</summary>
    public const bool DevUnlockAll = true;

    public class World
    {
        public string name;
        public int stages;
        public bool hasSecretStage;
        public bool hasSuperSecretStage;
        public Color color;
    }

    public static readonly World[] Worlds =
    {
        new World { name = "Trening w lesie",         stages = 2, hasSuperSecretStage = true, color = HudUi.Hex(0x6b7f3a) },
        new World { name = "Zima",                    stages = 3, hasSecretStage = true, color = HudUi.Hex(0xe8f1f8) },
        new World { name = "Święta Bożego Narodzenia",stages = 3, hasSecretStage = true, color = HudUi.Hex(0x8a5a35) },
        new World { name = "Łazienka i kuchnia",      stages = 3, hasSecretStage = true, color = HudUi.Hex(0x9fc9e8) },
        new World { name = "Piwnica",                 stages = 3, hasSecretStage = true, color = HudUi.Hex(0x8a8a8a) },
        new World { name = "Ogródek",                 stages = 3, hasSecretStage = true, color = HudUi.Hex(0x5fae4e) },
        new World { name = "Kraina chmur",            stages = 3, hasSecretStage = true, color = HudUi.Hex(0xbfe3f5) },
        new World { name = "Strych",                  stages = 3, hasSecretStage = true, color = HudUi.Hex(0x9a8470) },
        new World { name = "Pokój dziecięcy",         stages = 3, hasSecretStage = true, color = HudUi.Hex(0xd9534f) },
        new World { name = "Finał",                   stages = 1, color = HudUi.Hex(0xc8832c) },
    };

    public const int SecretStage = -1;
    public const int SuperSecretStage = -2;

    public static string SceneFor(int world, int stage)
    {
        if (world == 0 && stage == 1) return "SampleScene";
        string s = stage == SecretStage ? "Secret" : stage == SuperSecretStage ? "SuperSecret" : stage.ToString();
        return "Stage_" + (world + 1).ToString("00") + "_" + s;
    }

    static string Key(int world, int stage) { return "TR_done_" + world + "_" + stage; }

    public static bool IsStageDone(int world, int stage) { return PlayerPrefs.GetInt(Key(world, stage), 0) == 1; }

    /// <summary>Do wywołania po ukończeniu etapu (stage 1..N, SecretStage, SuperSecretStage).</summary>
    public static void MarkStageDone(int world, int stage)
    {
        PlayerPrefs.SetInt(Key(world, stage), 1);
        PlayerPrefs.Save();
    }

    public static int StagesDone(int world)
    {
        int n = 0;
        for (int i = 1; i <= Worlds[world].stages; i++) if (IsStageDone(world, i)) n++;
        return n;
    }

    /// <summary>Kraina jest dostępna po ukończeniu wszystkich etapów poprzedniej (bez tajnych).</summary>
    public static bool IsWorldUnlocked(int world)
    {
        if (DevUnlockAll || world == 0) return true;
        return StagesDone(world - 1) >= Worlds[world - 1].stages;
    }

    /// <summary>Tajny etap: po znalezieniu wszystkich tajnych kodów w krainie. Supertajny: po zebraniu wszystkich gwiazdek.</summary>
    public static bool IsSecretUnlocked(int world, int stage)
    {
        if (DevUnlockAll) return true;
        return PlayerPrefs.GetInt("TR_unlock_" + world + "_" + stage, 0) == 1;
    }

    public static void UnlockSecret(int world, int stage)
    {
        PlayerPrefs.SetInt("TR_unlock_" + world + "_" + stage, 1);
        PlayerPrefs.Save();
    }
}
