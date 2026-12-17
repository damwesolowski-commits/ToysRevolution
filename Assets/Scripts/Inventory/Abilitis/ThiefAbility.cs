using UnityEngine;

/// <summary>
/// Zestaw złodziejski: zamiast ciosu zabiera przeciwnikowi broń (zestaw znika, złodziej dostaje tę broń,
/// przeciwnik zostaje bez broni). Cel bez broni albo z zestawem złodziejskim dostaje zwykły cios.
/// Kradzież to akcja: pasek ładowania liczy się z czasu zestawu (3 s), nie z ukradzionej broni.
/// Logika: WeaponAttacks.TrySteal.
/// </summary>
[CreateAssetMenu(menuName = "ToysRevolution/Weapons/Abilities/Thief", fileName = "Ability_Thief")]
public class ThiefAbility : WeaponAbility
{
    [Tooltip("Docelowy efekt kradzieży (tworzony na okradanej jednostce). Puste = prototyp z kodu (ikona broni leci do złodzieja)")]
    public GameObject stealFxPrefab;
    [Min(0.1f)] public float stealFxLifetime = 1f;
}
