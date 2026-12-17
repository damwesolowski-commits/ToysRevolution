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

    // ---------- aktualnie grany etap (ustawia menu; przy uruchomieniu sceny wprost: Trening, etap 1) ----------
    public static int CurrentWorld = 0;
    public static int CurrentStage = 1;

    public static string StageTitle(int world, int stage)
    {
        string w = Worlds[world].name;
        if (stage == SecretStage) return w + " – tajny etap";
        if (stage == SuperSecretStage) return w + " – supertajny etap";
        return w + " – etap " + stage;
    }

    /// <summary>Następny etap kampanii po zwykłym etapie (kolejny w krainie albo pierwszy w następnej). False, gdy to koniec.</summary>
    public static bool TryGetNext(int world, int stage, out int nextWorld, out int nextStage)
    {
        nextWorld = world; nextStage = stage;
        if (stage < 1) return false;
        if (stage < Worlds[world].stages) { nextStage = stage + 1; return true; }
        if (world + 1 < Worlds.Length) { nextWorld = world + 1; nextStage = 1; return true; }
        return false;
    }

    /// <summary>
    /// Zapisuje wynik ukończonego etapu: ukończenie, gwiazdki (najlepszy wynik) i dostarczony tajemny kod.
    /// Zwraca true, jeśli właśnie odblokował się tajny etap tej krainy (komplet kodów ze wszystkich etapów).
    /// </summary>
    public static bool RecordStageResult(int world, int stage, int starsFound, bool secretCodeDelivered)
    {
        MarkStageDone(world, stage);
        if (stage < 1) return false;

        string starsKey = "TR_stars_" + world + "_" + stage;
        if (starsFound > PlayerPrefs.GetInt(starsKey, 0)) PlayerPrefs.SetInt(starsKey, starsFound);
        if (secretCodeDelivered) PlayerPrefs.SetInt("TR_code_" + world + "_" + stage, 1);

        bool newlyUnlocked = false;
        var w = Worlds[world];
        if (w.hasSecretStage && PlayerPrefs.GetInt("TR_unlock_" + world + "_" + SecretStage, 0) == 0)
        {
            bool all = true;
            for (int i = 1; i <= w.stages; i++)
                if (PlayerPrefs.GetInt("TR_code_" + world + "_" + i, 0) != 1) { all = false; break; }
            if (all) { UnlockSecret(world, SecretStage); newlyUnlocked = true; }
        }
        PlayerPrefs.Save();
        return newlyUnlocked;
    }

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
