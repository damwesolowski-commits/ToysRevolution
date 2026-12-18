using UnityEngine;

[CreateAssetMenu(menuName = "ToysRevolution/Inventory/Item Config", fileName = "Item_")]
public class ItemConfig : ScriptableObject
{
    [Header("Info")]
    public string id;
    public string displayName;
    public Sprite icon;

    [Header("Behavior")]
    public ItemType itemType = ItemType.Generic;

    [Tooltip("Np. Remains - może się stackować w tym samym slocie.")]
    public bool stackable = false;

    // Opcjonalne parametry (na później)
    public int intValue = 0;       // np. heal amount / key color id / itp.

    [Tooltip("Czas działania w sekundach (Czekolada: sen wroga, Eliksir szybkości: przyspieszenie).")]
    public float durationSeconds = 20f;
    public string stringValue = ""; // np. nazwa koloru klucza

    [Header("Na mapie")]
    [Tooltip("Prefab przedmiotu leżącego na mapie (z ItemWorldPickup). Potrzebny, żeby żołnierz mógł odłożyć ten przybór " +
             "z plecaka na pole obok siebie. Puste = przyboru nie da się odłożyć.")]
    public GameObject worldPrefab;
}

public enum ItemType
{
    Generic,
    Key,
    Float,
    Remains,
    Heal,
    Tool,
    Chocolate,      // usypia wroga na durationSeconds
    GreenPaint,     // wróg zmienia kolor i przechodzi na stronę żołnierzy
    Solvent,        // wróg się rozpuszcza i ginie
    SpeedElixir     // użytkownik porusza się i atakuje 2x szybciej przez durationSeconds
}
