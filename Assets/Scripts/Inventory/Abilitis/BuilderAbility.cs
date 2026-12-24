using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// Zdolność Budowniczego: stawianie muru na polach do budowy.
/// Czas budowy = secondsPerBuild; potem rusza zwykły pasek ładowania broni (cooldownSeconds z WeaponConfig).
/// </summary>
[CreateAssetMenu(menuName = "ToysRevolution/Weapons/Abilities/Builder", fileName = "Ability_Builder")]
public class BuilderAbility : WeaponAbility
{
    [Tooltip("Kafelek muru, który stawia Budowniczy (trafia na warstwę 'Obstacles hard')")]
    public TileBase wallTile;

    [Min(0.1f), Tooltip("Czas do pojawienia się muru (domyślnie 7 s); potem kończy się animacja wstawania i odkładania narzędzi.")]
    public float secondsPerBuild = 7f;

    [Min(0.1f), Tooltip("Ile sekund trwa zasypanie albo odkopanie jednej dziury")]
    public float secondsPerDig = 2f;
}
