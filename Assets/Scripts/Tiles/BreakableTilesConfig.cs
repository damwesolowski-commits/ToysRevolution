using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// Lista kafelków, które można rozbić (np. kilofem), z liczbą machnięć potrzebnych do rozbicia.
/// Kafelek, którego tu nie ma (np. duża skała), NIE da się rozbić.
/// </summary>
[CreateAssetMenu(menuName = "ToysRevolution/Weapons/Breakable Tiles Config", fileName = "BreakableTiles")]
public class BreakableTilesConfig : ScriptableObject
{
    [Serializable]
    public class Entry
    {
        [Tooltip("Tylko etykieta dla Ciebie, np. Skala, Beton")]
        public string label;

        [Tooltip("Kafelek (RuleTile) stojący na mapie w warstwie przeszkód")]
        public TileBase tile;

        [Min(1), Tooltip("Ile machnięć potrzeba, żeby rozbić ten kafelek od początku")]
        public int swings = 1;

        [Tooltip("OPCJONALNIE: wygląd po 1., 2., ... machnięciu (np. 'trochę rozkruszony beton'). " +
                 "Element 0 = wygląd po 1. machnięciu. Zostaw puste, jeśli nie ma osobnych kafelków.")]
        public TileBase[] damagedStages;

        [Tooltip("Czy narzędzie psuje się po rozbiciu tego kafelka (beton -> kilof znika)")]
        public bool destroysTool;

        [Header("Efekty uderzeń (opcjonalne)")]
        [Tooltip("Kolor odłamków. Przezroczysty = domyślny szary.")]
        public Color debrisColor = new Color(0f, 0f, 0f, 0f);

        [Tooltip("OPCJONALNIE: docelowy efekt pojedynczego uderzenia (zamiast prototypu z kodu)")]
        public GameObject hitFxPrefab;

        [Tooltip("OPCJONALNIE: docelowy efekt rozpadu przeszkody po ostatnim uderzeniu")]
        public GameObject breakFxPrefab;

        [Tooltip("Po ilu sekundach usunąć efekt z prefabu (0 = 1 s)")]
        public float fxLifetime = 1f;
    }

    public List<Entry> entries = new List<Entry>();

    /// <summary>
    /// Szuka kafelka na liście (także wśród kafelków "po uszkodzeniu").
    /// swingsDone = ile machnięć już wykonano na tym kafelku (0 dla kafelka nieuszkodzonego).
    /// </summary>
    public bool TryGetEntry(TileBase tile, out Entry entry, out int swingsDone)
    {
        entry = null;
        swingsDone = 0;
        if (tile == null) return false;

        for (int i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            if (e == null) continue;

            if (e.tile == tile)
            {
                entry = e;
                swingsDone = 0;
                return true;
            }

            if (e.damagedStages != null)
            {
                for (int s = 0; s < e.damagedStages.Length; s++)
                {
                    if (e.damagedStages[s] != null && e.damagedStages[s] == tile)
                    {
                        entry = e;
                        swingsDone = s + 1;
                        return true;
                    }
                }
            }
        }
        return false;
    }
}
