using UnityEngine;

/// <summary>
/// Jetpack: jednostka przelatuje nad polami śliskimi, zabijającymi, wodą, dziurami i kolcami.
/// Paliwo: maxFuel pól (1 pole = 1 jednostka paliwa, liczone przy wylatywaniu z takiego pola).
/// Wisieć w powietrzu można bez zużycia paliwa. Brak paliwa nad polem = pole działa normalnie (spadek, kolce...).
/// Logika: JetpackFlyer (dodawany automatycznie) i JetpackPathPlanner (trasy nad polami).
/// </summary>
[CreateAssetMenu(menuName = "ToysRevolution/Weapons/Abilities/Jetpack", fileName = "Ability_Jetpack")]
public class JetpackAbility : WeaponAbility
{
    [Min(1)] public int maxFuel = 20;

    [Header("Grafika lotu")]
    [Tooltip("Docelowy efekt lotu (np. płomień + cień), podpinany pod jednostkę w locie. Puste = prototyp z kodu")]
    public GameObject flyingVisualPrefab;
}
