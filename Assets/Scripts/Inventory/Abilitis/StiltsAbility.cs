using UnityEngine;

/// <summary>
/// Zdolność Szczudeł: chodzenie po kolcach bez utraty HP oraz przeskakiwanie przez 1 pole
/// (kolce, otwarte dziury, przepaść / lawa / bagno, woda), jeśli za nim jest bezpieczne pole.
/// Obrażenia (15 HP), czas ładowania (3 s) i zasięg bierze zwykły WeaponConfig.
/// Skoki planuje StiltsPathPlanner, a wykonuje GridMover.
/// </summary>
[CreateAssetMenu(menuName = "ToysRevolution/Weapons/Abilities/Stilts", fileName = "Ability_Stilts")]
public class StiltsAbility : WeaponAbility
{
    [Min(1f), Tooltip("Ile razy szybciej niż chód (kafelki/s) leci jednostka podczas skoku. 2 = skok przez 1 pole (2 pola dystansu) trwa tyle co jeden krok")]
    public float jumpSpeedMultiplier = 2f;
}
