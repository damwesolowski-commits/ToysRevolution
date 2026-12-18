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
    }

    public List<Entry> entries = new List<Entry>();

    [NonSerialized] private Dictionary<string, UnityEngine.Object> byKey;
    [NonSerialized] private Dictionary<UnityEngine.Object, string> byAsset;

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
    }

    private void Build()
    {
        byKey = new Dictionary<string, UnityEngine.Object>(entries.Count);
        byAsset = new Dictionary<UnityEngine.Object, string>(entries.Count);
        foreach (var e in entries)
        {
            if (e == null || string.IsNullOrEmpty(e.key) || e.asset == null) continue;
            if (!byKey.ContainsKey(e.key)) byKey[e.key] = e.asset;
            if (!byAsset.ContainsKey(e.asset)) byAsset[e.asset] = e.key;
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
