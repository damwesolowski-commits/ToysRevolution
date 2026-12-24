using System;
using UnityEngine;

/// <summary>Warianty wyglądu dla jednego podłoża. Oba stany zawsze należą do tej samej pary.</summary>
[CreateAssetMenu(menuName = "Toys Revolution/Hole Appearance Set")]
public sealed class HoleAppearanceSet : ScriptableObject
{
    [Serializable]
    public struct Variant
    {
        public Sprite open;
        public Sprite buried;

        public bool IsComplete => open != null && buried != null;
    }

    public string terrain = "Forest";
    public Variant[] variants = Array.Empty<Variant>();

    public bool TryGetVariant(int index, out Variant variant)
    {
        variant = default;
        if (variants == null || index < 0 || index >= variants.Length) return false;
        variant = variants[index];
        return variant.IsComplete;
    }

    /// <summary>
    /// Wariant dziury w etapie: wybrany w edytorze map (saved) albo – gdy autor nic nie wybrał (−1) – wylosowany z numeru
    /// obiektu, więc edytor i gra pokazują ten sam, a po wczytaniu się nie zmienia (Damian, 23.12.2026).
    /// </summary>
    public int PickVariant(int saved, int objectId)
    {
        if (TryGetVariant(saved, out _)) return saved;
        int count = CompleteCount;
        if (count == 0) return -1;
        int choice = saved;
        if (choice < 0)
            unchecked
            {
                uint hash = (uint)objectId * 0x9E3779B1u;
                hash ^= hash >> 16;
                hash *= 0x7FEB352Du;
                hash ^= hash >> 15;
                choice = (int)(hash % (uint)count);
            }
        choice %= count;
        for (int i = 0; i < variants.Length; i++)
            if (variants[i].IsComplete && choice-- == 0) return i;
        return -1;
    }

    public int CompleteCount
    {
        get
        {
            int count = 0;
            if (variants != null)
                foreach (var variant in variants)
                    if (variant.IsComplete) count++;
            return count;
        }
    }

    public int ChooseVariant()
    {
        if (variants == null) return -1;
        int count = 0;
        foreach (var variant in variants)
            if (variant.IsComplete) count++;
        if (count == 0) return -1;

        int choice = UnityEngine.Random.Range(0, count);
        for (int i = 0; i < variants.Length; i++)
            if (variants[i].IsComplete && choice-- == 0) return i;
        return -1;
    }
}
