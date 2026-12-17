using UnityEngine;

/// <summary>
/// Karabin na wodę: cios spycha trafioną jednostkę o 1 pole (od atakującego, także po skosie).
/// Zepchnięcie działa jak wejście na pole (lód, kolce, strzałki, przyciski, dziury, teleporty...).
/// Gdy pole za nią jest niemożliwe do wejścia (przeszkoda, ozdoba, woda, klocek, drzwi, skrzynia, inna jednostka),
/// zostaje w miejscu i traci dodatkowe extraDamageWhenBlocked HP.
/// </summary>
[CreateAssetMenu(menuName = "ToysRevolution/Weapons/Abilities/Push (Water rifle)", fileName = "Ability_WaterRifle")]
public class PushAbility : WeaponAbility
{
    [Min(0)] public int extraDamageWhenBlocked = 10;
    [Min(1f), Tooltip("Ile razy szybciej niż chód przesuwa się zepchnięta jednostka")]
    public float pushSpeedMultiplier = 3f;

    [Header("Grafika (puste = prototyp z kodu)")]
    [Tooltip("Docelowy efekt strumienia wody (tworzony u atakującego, skierowany na cel)")]
    public GameObject sprayPrefab;
    [Min(0.1f)] public float sprayLifetime = 0.6f;
}
