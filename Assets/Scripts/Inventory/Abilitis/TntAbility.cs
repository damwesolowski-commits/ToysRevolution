using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// Beczka TNT. Obrażenia wybuchu = damage z WeaponConfig (100 HP).
/// - Jednostka zaatakowana (otrzymane obrażenia) wybucha.
/// - Atak: podpalenie (igniteSeconds), bieg na ślepo z runSpeedMultiplier, wybuch przy polu, na które nie da się wejść.
/// - Wybuch: pola 3x3 wokół jednostki – rani wszystkie jednostki (także własne), niszczy kafelki z listy
///   breakableTiles (skała, mur, beton w każdym stanie) i całe duże skały (bigRockTiles). Inne TNT wybuchają łańcuchowo.
/// Logika: TntCarrier (dodawany automatycznie do każdej jednostki z UnitInventory).
/// </summary>
[CreateAssetMenu(menuName = "ToysRevolution/Weapons/Abilities/TNT", fileName = "Ability_TNT")]
public class TntAbility : WeaponAbility
{
    [Min(0f)] public float igniteSeconds = 1f;
    [Min(1f)] public float runSpeedMultiplier = 2f;

    [Tooltip("Opóźnienie wybuchu łańcuchowego (inna beczka trafiona wybuchem)")]
    [Min(0f)] public float chainDelay = 0.15f;

    [Header("Grafika wybuchu")]
    [Tooltip("Docelowy efekt wybuchu (prefab z animacją). Puste = prototyp rysowany kodem")]
    public GameObject explosionFxPrefab;
    [Min(0.1f)] public float explosionFxLifetime = 1.5f;

    [Header("Co niszczy wybuch")]
    [Tooltip("Kafelki przeszkód niszczone wybuchem niezależnie od liczby machnięć (można użyć listy kilofa)")]
    public BreakableTilesConfig breakableTiles;

    [Tooltip("Kafelki dużej skały (2x2). Trafienie dowolnego jej pola niszczy całą skałę")]
    public TileBase[] bigRockTiles;
}
