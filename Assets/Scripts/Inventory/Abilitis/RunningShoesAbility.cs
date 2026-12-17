using UnityEngine;

/// <summary>
/// Buty do biegania: szybszy chód (domyślnie 0,3 s/pole, czyli 2x szybciej niż zwykłe 0,6 s/pole).
/// Ślizg na lodzie bez zmian. Obrażenia (15 HP), czas ładowania (3 s) i zasięg bierze zwykły WeaponConfig.
/// </summary>
[CreateAssetMenu(menuName = "ToysRevolution/Weapons/Abilities/Running Shoes", fileName = "Ability_RunningShoes")]
public class RunningShoesAbility : WeaponAbility
{
    [Min(0.05f), Tooltip("Czas przejścia jednego pola (sek.). Ślizg na lodzie się nie zmienia")]
    public float secondsPerTile = 0.3f;
}
