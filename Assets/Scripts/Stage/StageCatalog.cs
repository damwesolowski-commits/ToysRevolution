using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// KATALOG ZASOBÓW ETAPÓW: lista wszystkiego, co może pojawić się w pliku etapu (prefaby, kafelki, bronie, przybory,
/// obrazki), każdy zasób pod stałym kluczem – np. „Prefabs/Objects/Chest”. Plik etapu zapisuje klucze,
/// a gra przy wczytywaniu zamienia je z powrotem na zasoby.
///
/// Jeden plik: Assets/Resources/StageCatalog.asset. Tworzy go i uzupełnia skrypt edytora
/// (menu „Toys Revolution → Etap z pliku → Odśwież katalog zasobów”; robi to też każdy eksport sceny).
/// Klucz nadany raz już się nie zmienia, nawet gdy zasób zostanie przeniesiony albo przemianowany.
/// </summary>
public sealed class StageCatalog : ScriptableObject
{
    public const string ResourceName = "StageCatalog";

    [Serializable]
    public sealed class Entry
    {
        public string key;
        public string guid;      // tylko dla edytora: rozpoznanie zasobu po przeniesieniu
        public long localId;     // jw. (obrazek wewnątrz arkusza)
        public UnityEngine.Object asset;
        public bool hideFromPalette;
        public string worldPath; // aktualna ścieżka zasobu, niezależna od klucza w zapisanych mapach
    }

    public List<Entry> entries = new List<Entry>();

    [NonSerialized] private Dictionary<string, UnityEngine.Object> byKey;
    [NonSerialized] private Dictionary<UnityEngine.Object, string> byAsset;

    [NonSerialized] private Dictionary<UnityEngine.Object, (string family, int folder)> worldFamilies;
    [NonSerialized] private Dictionary<string, Dictionary<(int, Type), UnityEngine.Object>> worldAssets;
    private static StageCatalog instance;

    /// <summary>Katalog z Resources (null i błąd w Console, gdy pliku nie ma).</summary>
    public static StageCatalog Instance
    {
        get
        {
            if (instance == null)
            {
                instance = Resources.Load<StageCatalog>(ResourceName);
                if (instance == null)
                    Debug.LogError("[Etap] Brak katalogu zasobów (Assets/Resources/StageCatalog.asset). " +
                                   "W Unity wybierz: Toys Revolution → Etap z pliku → Odśwież katalog zasobów.");
            }
            return instance;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() { instance = null; }

    /// <summary>Po zmianie listy wpisów (edytor) – słowniki zbudują się od nowa.</summary>
    public void Invalidate()
    {
        byKey = null;
        byAsset = null;
        worldFamilies = null;
        worldAssets = null;
    }

    private void Build()
    {
        byKey = new Dictionary<string, UnityEngine.Object>(entries.Count);
        byAsset = new Dictionary<UnityEngine.Object, string>(entries.Count);
        worldFamilies = new Dictionary<UnityEngine.Object, (string family, int folder)>();
        worldAssets = new Dictionary<string, Dictionary<(int, Type), UnityEngine.Object>>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in entries)
        {
            if (e == null || string.IsNullOrEmpty(e.key) || e.asset == null) continue;
            if (!byKey.ContainsKey(e.key)) byKey[e.key] = e.asset;
            if (!byAsset.ContainsKey(e.asset)) byAsset[e.asset] = e.key;
            if (WorldAssetPath.TryGetFamily(e.worldPath, out var family, out var folder) && folder >= 0)
            {
                worldFamilies[e.asset] = (family, folder);
                if (!worldAssets.TryGetValue(family, out var variants))
                    worldAssets[family] = variants = new Dictionary<(int, Type), UnityEngine.Object>();
                variants.TryAdd((folder, AssetType(e.asset)), e.asset);
            }
        }
    }

    public UnityEngine.Object Find(string key)
    {
        if (string.IsNullOrEmpty(key)) return null;
        if (byKey == null) Build();
        UnityEngine.Object o;
        return byKey.TryGetValue(key, out o) ? o : null;
    }

    public T Find<T>(string key) where T : UnityEngine.Object
    {
        return Find(key) as T;
    }

    private static Type AssetType(UnityEngine.Object asset)
    {
        return asset is RuntimeAnimatorController ? typeof(RuntimeAnimatorController)
            : asset is UnityEngine.Tilemaps.TileBase ? typeof(UnityEngine.Tilemaps.TileBase) : asset.GetType();
    }

    private UnityEngine.Object FindVariant(string key, UnityEngine.Object original, int folder, Type type)
    {
        if (worldAssets == null) Build();
        if (!TryGetWorldFamily(key, original, out var family, out var own)) return null;
        if (own == folder && original != null) return original;   // zasób tej krainy zostaje sobą
        return worldAssets.TryGetValue(family, out var variants) && variants.TryGetValue((folder, type), out var asset)
            ? asset : null;
    }

    /// <summary>
    /// Rodzina zasobu (ścieżka bez folderu i nazwy krainy) i numer jego folderu według miejsca, w którym plik leży teraz:
    /// 0 = „0. Common”, 1–10 = kraina, −1 = plik poza tymi folderami.
    /// </summary>
    public bool TryGetWorldFamily(string key, out string family, out int folder)
    {
        return TryGetWorldFamily(key, Find(key), out family, out folder);
    }

    private bool TryGetWorldFamily(string key, UnityEngine.Object asset, out string family, out int folder)
    {
        if (worldFamilies == null) Build();
        if (asset != null && worldFamilies.TryGetValue(asset, out var place))
        {
            family = place.family;
            folder = place.folder;
            return true;
        }
        bool known = WorldAssetPath.TryGetFamily(key, out family, out folder);
        if (asset != null) folder = -1;   // stary klucz z folderem krainy, a plik leży już gdzie indziej
        return known;
    }

    /// <summary>Odczyt klucza z etapu. Gdy brak wariantów folderowych, działa dotychczasowy wpis.</summary>
    public UnityEngine.Object FindForWorld(string key, int world, Type expectedType = null)
    {
        var original = Find(key);
        if (world < 0 || string.IsNullOrEmpty(key)) return original;
        var type = original != null ? AssetType(original) : expectedType;
        if (type == null) return original;
        return FindVariant(key, original, world + 1, type) ?? FindVariant(key, original, 0, type) ?? original;
    }

    public T FindForWorld<T>(string key, int world) where T : UnityEngine.Object
    {
        return FindForWorld(key, world, typeof(T)) as T;
    }

    public T Resolve<T>(T asset, int world) where T : UnityEngine.Object
    {
        return asset == null ? null : FindForWorld(KeyOf(asset), world) as T ?? asset;
    }

    /// <summary>Jeśli istnieje wersja wspólna, jej stały klucz identyfikuje ten element w nowych zapisach map.</summary>
    public string SharedKey(string key)
    {
        var original = Find(key);
        if (original == null) return null;
        return KeyOf(FindVariant(key, original, 0, AssetType(original)));
    }

    /// <summary>Klucz zasobu albo null, gdy zasobu nie ma w katalogu.</summary>
    public string KeyOf(UnityEngine.Object asset)
    {
        if (asset == null) return null;
        if (byAsset == null) Build();
        string k;
        return byAsset.TryGetValue(asset, out k) ? k : null;
    }

    /// <summary>Wszystkie zasoby danego rodzaju (np. prefaby do palety edytora map), posortowane po kluczu.</summary>
    public List<KeyValuePair<string, T>> All<T>() where T : UnityEngine.Object
    {
        var list = new List<KeyValuePair<string, T>>();
        foreach (var e in entries)
        {
            if (e == null || string.IsNullOrEmpty(e.key)) continue;
            if (e.asset is T t) list.Add(new KeyValuePair<string, T>(e.key, t));
        }
        list.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
        return list;
    }
}
