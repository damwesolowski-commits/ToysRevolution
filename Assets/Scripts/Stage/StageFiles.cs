using System;
using System.IO;
using UnityEngine;

/// <summary>
/// PLIKI ETAPÓW: gdzie leżą i jak je czytać / zapisywać. Etap wskazujemy krótkim „adresem”:
///   campaign:W01_E1  – etap kampanii (folder gry: StreamingAssets/Stages/Campaign; w projekcie
///                      Assets/StreamingAssets/Stages/Campaign – trafia do Gita i do builda),
///   user:Nazwa       – etap gracza (folder użytkownika, obok zapisów gry: …/Stages),
///   file:ścieżka     – dowolny plik (testy w edytorze Unity; ścieżka względna liczy się od folderu projektu).
/// Nazwy plików kampanii: W{kraina:00}_E{etap}, tajny etap W02_Secret, supertajny W01_SuperSecret.
/// </summary>
public static class StageFiles
{
    public const string Extension = ".json";
    public const string CampaignPrefix = "campaign:";
    public const string UserPrefix = "user:";
    public const string FilePrefix = "file:";

    public static string CampaignFolder { get { return Path.Combine(Application.streamingAssetsPath, "Stages", "Campaign"); } }
    public static string UserFolder { get { return Path.Combine(Application.persistentDataPath, "Stages"); } }

    /// <summary>Folder projektu (w edytorze Unity) albo folder z grą (w buildzie).</summary>
    public static string ProjectFolder
    {
        get
        {
            var parent = Directory.GetParent(Application.dataPath);
            return parent != null ? parent.FullName : Application.dataPath;
        }
    }

    public static string CampaignName(int world, int stage)
    {
        string s = stage == CampaignData.SecretStage ? "Secret"
                 : stage == CampaignData.SuperSecretStage ? "SuperSecret"
                 : "E" + stage;
        return "W" + (world + 1).ToString("00") + "_" + s;
    }

    public static string CampaignRef(int world, int stage) { return CampaignPrefix + CampaignName(world, stage); }

    public static string CampaignPath(int world, int stage)
    {
        return Path.Combine(CampaignFolder, CampaignName(world, stage) + Extension);
    }

    private static bool SafeName(string name)
    {
        return !string.IsNullOrEmpty(name) && name.IndexOfAny(new[] { '/', '\\', ':' }) < 0 && !name.Contains("..");
    }

    /// <summary>Ścieżka pliku dla adresu etapu albo null, gdy adres jest niepoprawny.</summary>
    public static string PathOf(string stageRef)
    {
        if (string.IsNullOrEmpty(stageRef)) return null;
        if (stageRef.StartsWith(CampaignPrefix, StringComparison.Ordinal))
        {
            string n = stageRef.Substring(CampaignPrefix.Length);
            return SafeName(n) ? Path.Combine(CampaignFolder, n + Extension) : null;
        }
        if (stageRef.StartsWith(UserPrefix, StringComparison.Ordinal))
        {
            string n = stageRef.Substring(UserPrefix.Length);
            return SafeName(n) ? Path.Combine(UserFolder, n + Extension) : null;
        }
        if (stageRef.StartsWith(FilePrefix, StringComparison.Ordinal))
        {
            string p = stageRef.Substring(FilePrefix.Length);
            if (p.Length == 0) return null;
            return Path.IsPathRooted(p) ? p : Path.Combine(ProjectFolder, p);
        }
        return null;
    }

    public static bool Exists(string stageRef)
    {
        string p = PathOf(stageRef);
        try { return p != null && File.Exists(p); }
        catch (Exception) { return false; }
    }

    /// <summary>Wczytuje etap. Null i opis błędu po polsku, gdy się nie uda.</summary>
    public static StageData Load(string stageRef, out string error)
    {
        error = null;
        string p = PathOf(stageRef);
        if (p == null) { error = "Niepoprawny adres etapu: " + stageRef; return null; }
        try
        {
            if (!File.Exists(p)) { error = "Nie ma pliku etapu: " + p; return null; }
            return StageData.FromJson(File.ReadAllText(p));
        }
        catch (FormatException ex) { error = ex.Message + " (" + p + ")"; }
        catch (Exception ex) { error = "Nie udało się odczytać pliku etapu " + p + ": " + ex.Message; }
        return null;
    }

    /// <summary>Zapisuje etap do pliku (tworzy foldery). False i opis błędu, gdy się nie uda.</summary>
    public static bool SaveToPath(string path, StageData data, out string error)
    {
        error = null;
        try
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, data.ToJson() + "\n");
            return true;
        }
        catch (Exception ex)
        {
            error = "Nie udało się zapisać pliku etapu " + path + ": " + ex.Message;
            return false;
        }
    }
}
