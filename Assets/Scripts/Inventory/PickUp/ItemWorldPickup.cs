using UnityEngine;

/// <summary>
/// Przedmiot (przybór) leżący na mapie, tak jak broń (<see cref="WeaponWorldPickup"/>): jednostka gracza, która wejdzie na pole,
/// bierze go do swojego miejsca na przybór (jedno miejsce; zajęte = przedmiot zostaje na ziemi).
/// Ten sam przedmiot można też włożyć do pudełka (<see cref="BoxPickup"/>, pole „item”) – wtedy trafia do wspólnego plecaka.
/// Ikona pochodzi z ItemConfig, więc podmiana grafiki = zmiana ikony w assecie przedmiotu.
/// </summary>
public class ItemWorldPickup : GridPickupBase
{
    [SerializeField] private ItemConfig item;
    [SerializeField] private SpriteRenderer sr;

    protected override void Start()
    {
        base.Start();

        if (sr == null) sr = GetComponentInChildren<SpriteRenderer>();
        if (sr != null && item != null && item.icon != null)
            sr.sprite = item.icon;
    }

    protected override bool OnTryPickup(GameObject unit)
    {
        var inv = unit.GetComponent<UnitInventory>();
        if (inv == null || !inv.CanPickupItems) return false;
        if (item == null) return false;

        if (inv.TryPickupItem(item))
        {
            GameHistory.Retire(gameObject);   // znika z gry, ale „Cofnij” może go przywrócić
            return true;
        }
        return false;
    }
}
