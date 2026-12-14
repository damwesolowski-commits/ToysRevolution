using UnityEngine;

/// <summary>
/// Zdolność kilofa: pozwala rozbijać kafelki z listy breakableTiles.
/// Czas rozbijania = liczba machnięć kafelka x secondsPerSwing (1 machnięcie = 1 sek.).
/// </summary>
[CreateAssetMenu(menuName = "ToysRevolution/Weapons/Abilities/Pickaxe", fileName = "Ability_Pickaxe")]
public class PickaxeAbility : WeaponAbility
{
    [Tooltip("Lista kafelków, które ten kilof potrafi rozbić")]
    public BreakableTilesConfig breakableTiles;

    [Min(0.1f), Tooltip("Ile sekund trwa jedno machnięcie")]
    public float secondsPerSwing = 1f;
}
