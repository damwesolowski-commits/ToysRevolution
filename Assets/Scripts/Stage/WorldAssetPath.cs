using System;
using System.Text;

public static class WorldAssetPath
{
    // Kategoria i podfoldery pozostają częścią identyfikatora. Numerowany folder może stać
    // przed kategorią lub w środku, np. Prefabs/0. Common/Objects/Chest i Prefabs/Objects/2. Winter/Winter_Chest.
    public static bool TryGetFamily(string key, out string family, out int folder)
    {
        family = null;
        folder = -1;
        if (string.IsNullOrEmpty(key) || !(key.StartsWith("Prefabs/", StringComparison.Ordinal)
            || key.StartsWith("Tiles/", StringComparison.Ordinal)
            || key.StartsWith("Art/Sprites/", StringComparison.Ordinal)
            || key.StartsWith("Art/Animations/", StringComparison.Ordinal))) return false;

        var parts = key.Split('/');
        for (int i = 1; i < parts.Length - 1; i++)
        {
            var part = parts[i];
            if (part == "0. Common")
            {
                folder = 0;
            }
            else
            {
                int dot = part.IndexOf(". ", StringComparison.Ordinal);
                if (dot < 1 || !int.TryParse(part.Substring(0, dot), out var number)
                    || number < 1 || number > MapElements.WorldCount) continue;
                folder = number;
                var prefix = part.Substring(dot + 2).Replace(" ", "") + "_";
                var names = parts[parts.Length - 1].Split('#');
                for (int n = 0; n < names.Length; n++)
                    if (names[n].StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        names[n] = names[n].Substring(prefix.Length);
                parts[parts.Length - 1] = string.Join("#", names);
            }

            family = (string.Join("/", parts, 0, i) + "/" + string.Join("/", parts, i + 1, parts.Length - i - 1))
                .Normalize(NormalizationForm.FormC);
            return true;
        }

        family = key.Normalize(NormalizationForm.FormC);
        return true;
    }

    // Początki nazw plików, w kolejności krain (tak samo jak foldery „1. Forest”, „2. Winter”…, bez spacji).
    private static readonly string[] WorldPrefixes =
    {
        "Forest_", "Winter_", "Christmas_", "BathroomandKitchen_", "Basement_", "Garden_", "Cloudland_", "Attic_", "KidsRoom_", "Finale_"
    };

    /// <summary>Kraina z początku nazwy („Winter_Spikes” → 1); −1 = nazwa bez krainy.</summary>
    public static int WorldOfName(string name)
    {
        if (!string.IsNullOrEmpty(name))
            for (int i = 0; i < WorldPrefixes.Length; i++)
                if (name.StartsWith(WorldPrefixes[i], StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    public static bool IsScoped(string key)
    {
        return TryGetFamily(key, out _, out var folder) && folder >= 0;
    }
}
