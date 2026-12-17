using UnityEngine;

/// <summary>
/// Zdolność Kucharza: zbiera resztki po jednostkach i tworzy z nich nowych żołnierzy.
/// Czas ładowania paska akcji i obrażenia bierze zwykły WeaponConfig (20 HP, 5 s, zasięg 1 pole).
/// </summary>
[CreateAssetMenu(menuName = "ToysRevolution/Weapons/Abilities/Cook", fileName = "Ability_Cook")]
public class CookAbility : WeaponAbility
{
    [Header("Nowy żołnierz")]
    [Tooltip("Prefab żołnierza (np. Assets/Prefabs/Units/Player). Nowa postać zawsze pojawia się bez broni i z pełnym HP.")]
    public GameObject soldierPrefab;

    [Min(1), Tooltip("Ile resztek potrzeba na jednego żołnierza (to także limit resztek w plecaku Kucharza)")]
    public int remainsNeeded = 3;

    [Min(0.1f), Tooltip("Ile sekund trwa tworzenie żołnierza (pole docelowe jest wtedy zablokowane, a Kucharz nie walczy)")]
    public float secondsPerCreate = 2f;

    [Header("Zbieranie resztek")]
    [Min(0.1f), Tooltip("Ile sekund trwa zebranie jednych resztek")]
    public float secondsPerCollect = 1f;

    [Tooltip("Czy po zebraniu resztek pasek akcji zaczyna ładowanie od zera (tak jak po budowie muru)")]
    public bool collectStartsCooldown = true;
}
