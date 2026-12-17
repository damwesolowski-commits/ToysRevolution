using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// Broń dystansowa rzucająca / wystrzeliwująca pocisk (proca, balony z wodą, dynamit, bazuka).
/// Zasięg i obrażenia z WeaponConfig (range w jednostkach świata, 1 = 1 pole).
/// Pocisk leci prosto na pole, na którym cel stał w chwili strzału; nic go nie blokuje.
/// Zwykły pocisk rani jednostkę, która stoi na tym polu w chwili dolotu (jeśli cel uciekł – pudło).
/// Opcje: spychanie trafionej jednostki / skrzyni (balony) albo wybuch 3x3 po czasie (dynamit).
/// </summary>
[CreateAssetMenu(menuName = "ToysRevolution/Weapons/Abilities/Ranged", fileName = "Ability_Ranged")]
public class RangedAbility : WeaponAbility
{
    public enum ProtoLook { Stone, Balloon, Dynamite, Rocket }

    [Min(0.05f), Tooltip("Szybkość pocisku: ile sekund leci przez jedno pole")]
    public float secondsPerTile = 1f;

    [Header("Spychanie (balony z wodą)")]
    [Tooltip("Trafiona jednostka albo skrzynia zostaje zepchnięta o 1 pole w kierunku lotu pocisku")]
    public bool pushOnHit = false;
    [Min(0), Tooltip("Dodatkowe obrażenia, gdy jednostki nie da się zepchnąć")]
    public int extraDamageWhenBlocked = 10;
    [Min(1f)] public float pushSpeedMultiplier = 3f;

    [Header("Wybuch po czasie (dynamit)")]
    [Min(0f), Tooltip("0 = zwykły pocisk. Więcej = pocisk leży na polu tyle sekund, a potem wybucha (3x3 pola, obrażenia broni)")]
    public float explodeAfterSeconds = 0f;
    [Tooltip("Kafelki przeszkód niszczone wybuchem (można użyć listy kilofa)")]
    public BreakableTilesConfig explosionBreakableTiles;
    [Tooltip("Kafelki dużej skały (2x2) niszczonej w całości")]
    public TileBase[] explosionBigRockTiles;

    [Header("Grafika (puste = prototyp z kodu)")]
    [Tooltip("Docelowy wygląd pocisku (prefab ze sprite'em / animacją). Obracany w kierunku lotu, jeśli rotateToDirection")]
    public GameObject projectilePrefab;
    public bool rotateToDirection = false;
    [Tooltip("Docelowy efekt trafienia / upadku pocisku")]
    public GameObject impactPrefab;
    [Min(0.1f)] public float impactLifetime = 1f;
    [Tooltip("Dynamit: docelowy wygląd pocisku leżącego na polu przed wybuchem")]
    public GameObject fusePrefab;
    [Tooltip("Dynamit: docelowy efekt wybuchu")]
    public GameObject explosionFxPrefab;
    [Min(0.1f)] public float explosionFxLifetime = 1.5f;

    [Header("Reakcja trafionej jednostki")]
    [Min(0f), Tooltip("Na ile sekund trafiona jednostka się zatrzymuje")]
    public float hitStopSeconds = 1f;
    [Tooltip("Docelowa animacja uderzenia na trafionej jednostce. Puste = prototyp z kodu (błysk + gwiazdki)")]
    public GameObject hitReactionPrefab;

    [Header("Prototyp z kodu")]
    [Tooltip("Jak wygląda pocisk rysowany kodem: kamyk, balon, laska dynamitu, rakieta")]
    public ProtoLook prototypeLook = ProtoLook.Stone;
    public Color projectileColor = new Color(0.55f, 0.5f, 0.45f);
    [Tooltip("Wysokość łuku na każde pole odległości (0 = lot prosto, np. rakieta)")]
    public float arcHeightPerTile = 0.12f;
}
