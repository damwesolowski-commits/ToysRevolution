using UnityEngine;

/// <summary>
/// OPCJONALNE docelowe grafiki walki. Dodaj ten komponent do dowolnego obiektu na scenie (np. do menedżera gry)
/// i wpisz prefaby – zastąpią prototypy rysowane kodem (CombatFx, DamageNumbers). Puste pole = prototyp.
/// </summary>
public class CombatFxSettings : MonoBehaviour
{
    public static CombatFxSettings Instance { get; private set; }

    [Header("Zamach atakującego (walka wręcz)")]
    [Tooltip("Tworzony przy atakującym, obrócony w stronę celu (oś X prefabu = kierunek ciosu)")]
    public GameObject swingPrefab;
    [Min(0.05f)] public float swingLifetime = 0.5f;

    [Header("Trafienie (na jednostce, która straciła HP)")]
    public GameObject hitPrefab;
    [Min(0.05f)] public float hitLifetime = 0.5f;

    [Header("Liczba straconych HP")]
    [Tooltip("Prefab z tekstem. Liczba trafia do komponentu TextMesh (jeśli jest) oraz do metody SetDamageAmount(int) " +
             "na dowolnym skrypcie prefabu (np. dla TextMeshPro)")]
    public GameObject damageNumberPrefab;
    [Min(0.1f)] public float damageNumberLifetime = 1f;

    [Header("Prototyp liczby (gdy brak prefabu)")]
    public Color damageNumberColor = new Color(1f, 0.3f, 0.25f);
    [Range(0.1f, 1f), Tooltip("Wielkość cyfr względem pola")]
    public float damageNumberSize = 0.32f;

    private void Awake() { Instance = this; }
    private void OnDestroy() { if (Instance == this) Instance = null; }
}
