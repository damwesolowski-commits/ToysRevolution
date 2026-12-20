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
