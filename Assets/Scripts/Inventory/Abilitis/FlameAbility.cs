using UnityEngine;

/// <summary>
/// Miotacz ognia: ogień leci od strzelca przez lengthTiles pól w linii (prosto lub na skos) i rani WSZYSTKIE jednostki
/// na tych polach (także własne). Cel musi stać w linii, najwyżej lengthTiles pól od strzelca.
/// Mury i skały zatrzymują ogień (blockedByObstacles). Obrażenia i czas ładowania z WeaponConfig.
/// </summary>
[CreateAssetMenu(menuName = "ToysRevolution/Weapons/Abilities/Flame", fileName = "Ability_Flamethrower")]
public class FlameAbility : WeaponAbility
{
    [Min(1)] public int lengthTiles = 2;
    [Min(0.05f), Tooltip("Ile sekund ogień leci przez jedno pole")]
    public float secondsPerTile = 0.4f;
    [Tooltip("Czy przeszkody (mury, skały) zatrzymują ogień")]
    public bool blockedByObstacles = true;

    [Header("Reakcja trafionej jednostki")]
    [Min(0f)] public float hitStopSeconds = 1f;
    public GameObject hitReactionPrefab;

    [Header("Grafika (puste = prototyp z kodu)")]
    [Tooltip("Docelowy efekt płomienia: tworzony u strzelca, obrócony w kierunku ognia")]
    public GameObject flamePrefab;
    [Min(0.1f)] public float flameLifetime = 1.2f;
}
