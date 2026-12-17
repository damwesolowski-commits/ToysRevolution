using UnityEngine;

/// <summary>
/// OPCJONALNE grafiki śmierci dla danego typu jednostki (dodaj do prefabu jednostki, np. Player, Enemy).
/// Wszystko, co zostawisz puste, zastępuje prototyp rysowany kodem (DeathAnimations).
///
/// Jak podmienić prototyp na prawdziwą grafikę:
/// 1) Gotowa animacja (np. animowany sprite / Animator / particle) → zrób prefab i wpisz go w pole danej przyczyny.
///    Prefab pojawi się w miejscu śmierci, a jednostka zostanie od razu ukryta. Prefab sam się usuwa po „Prefab Lifetime”.
/// 2) Rozpad na części narysowane przez grafika → wpisz części w „Dismember Parts” (sprite + przesunięcie od środka postaci).
///    Kod dalej je rozrzuca, ale używa Twoich rysunków zamiast wycinać kawałki z obrazka postaci.
/// </summary>
public class DeathVisuals : MonoBehaviour
{
    [System.Serializable]
    public class Part
    {
        public Sprite sprite;
        [Tooltip("Położenie części względem środka postaci (w jednostkach świata, 1 = jedno pole)")]
        public Vector2 offset;
    }

    [Header("Gotowe animacje (prefaby) – puste = prototyp z kodu")]
    public GameObject combatDeathPrefab;
    public GameObject explosionDeathPrefab;
    public GameObject crushedDeathPrefab;
    public GameObject fallInHoleDeathPrefab;
    public GameObject lavaDeathPrefab;
    public GameObject swampDeathPrefab;
    public GameObject greaseDeathPrefab;
    public GameObject inductionHobDeathPrefab;
    public GameObject drownDeathPrefab;

    [Min(0.1f), Tooltip("Po ilu sekundach usunąć prefab animacji")]
    public float prefabLifetime = 2f;

    [Header("Części do rozpadu (walka / wybuch / zgniecenie) – puste = kawałki wycinane z obrazka")]
    public Part[] dismemberParts;

    public GameObject GetPrefab(DeathCause cause)
    {
        switch (cause)
        {
            case DeathCause.Combat: return combatDeathPrefab;
            case DeathCause.Explosion: return explosionDeathPrefab;
            case DeathCause.Crushed: return crushedDeathPrefab;
            case DeathCause.FallInHole: return fallInHoleDeathPrefab;
            case DeathCause.Lava: return lavaDeathPrefab;
            case DeathCause.Swamp: return swampDeathPrefab;
            case DeathCause.Grease: return greaseDeathPrefab;
            case DeathCause.InductionHob: return inductionHobDeathPrefab;
            case DeathCause.Drown: return drownDeathPrefab;
            default: return null;
        }
    }
}
