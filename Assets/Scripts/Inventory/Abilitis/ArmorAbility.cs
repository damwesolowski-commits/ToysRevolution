using UnityEngine;

/// <summary>
/// Zbroja: zmniejsza obrażenia zadane przez inne jednostki (ciosy, wybuchy, pociski) o 50% (zaokrąglenie w górę)
/// i spowalnia chód do 1,2 s/pole. Ślizg na lodzie bez zmian. Pola (kolce, lawa itp.) ranią normalnie.
/// Obrażenia (10 HP), czas ładowania (5 s) i zasięg bierze zwykły WeaponConfig.
/// </summary>
[CreateAssetMenu(menuName = "ToysRevolution/Weapons/Abilities/Armor", fileName = "Ability_Armor")]
public class ArmorAbility : WeaponAbility
{
    [Range(0f, 1f), Tooltip("Jaka część obrażeń od innych jednostek przechodzi przez zbroję (0.5 = połowa)")]
    public float damageTakenMultiplier = 0.5f;

    [Min(0.1f), Tooltip("Czas przejścia jednego pola (sek.). Ślizg na lodzie się nie zmienia")]
    public float secondsPerTile = 1.2f;
}
