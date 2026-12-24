using UnityEngine;

/// <summary>
/// Przedmiot (przybór) leżący na mapie, tak jak broń (<see cref="WeaponWorldPickup"/>): jednostka gracza, która wejdzie na pole,
/// bierze go do swojego miejsca na przybór (jedno miejsce; zajęte = przedmiot zostaje na ziemi).
/// Ten sam przedmiot można też włożyć do pudełka (<see cref="BoxPickup"/>, pole „item”) – wtedy trafia do wspólnego plecaka.
/// Na mapie widać obrazek z prefabu; symbol z ItemConfig.icon (pudełko, plecak, panel) jest osobny i zastępuje go
/// tylko wtedy, gdy prefab nie ma obrazka.
/// </summary>
public class ItemWorldPickup : GridPickupBase
{
    [SerializeField] private ItemConfig item;
    [SerializeField] private SpriteRenderer sr;

    protected override void Start()
    {
        base.Start();

        if (sr == null) sr = GetComponentInChildren<SpriteRenderer>();
        if (sr != null && sr.sprite == null && item != null && item.icon != null)
            sr.sprite = item.icon;
    }

    protected override bool OnTryPickup(GameObject unit)
    {
        var inv = unit.GetComponent<UnitInventory>();
        if (inv == null || !inv.CanPickupItems) return false;
        if (item == null) return false;

        var gmHere = unit.GetComponent<GridMover>();
        Vector2Int here = gmHere != null ? gmHere.GetCurrentTile() : Projectile.TileOf(unit.transform);

        // kawałek mapy / kod zajmuje to samo miejsce co przybór (decyzja Damiana z 17.12.2026):
        // żołnierz bierze przybór, a niesioną mapę / kod kładzie na swoim polu (zajęte → najbliższe wolne)
        var qc = unit.GetComponent<QuestCarrier>();
        if (qc != null && qc.Held != null)
        {
            if (inv.HasItem() || !inv.TryPickupItem(item)) return false;
            FinishPickup(unit);
            QuestCarrier.PlaceOnMap(qc.Release(), here, unit);
            return true;
        }

        if (inv.TryPickupItem(item))
        {
            FinishPickup(unit);   // znika z gry, ale „Cofnij” może go przywrócić
            return true;
        }

        // GDD: miejsce na przybór zajęte → żołnierz bierze nowy przybór, a stary kładzie na swoim polu
        // (zajęte → najbliższe wolne pole obok). Przyboru, którego nie da się położyć (np. resztki), nie zamieniamy.
        ItemConfig old = inv.CarriedItem;
        if (!inv.HasItem() || old == item || !ItemDrop.CanDrop(old)) return false;

        inv.ClearItem();
        if (!inv.TryPickupItem(item))
        {
            inv.TryAddItem(old);   // na wszelki wypadek: nic się nie zmienia
            return false;
        }
        FinishPickup(unit);   // pole jest już wolne dla starego przyboru

        ItemDrop.SpawnItem(old, here, unit);
        return true;
    }

    private void FinishPickup(GameObject unit)
    {
        UnitVoice.ItemTaken(unit.transform, item);
        if (unit.TryGetComponent<GridMoverAnimatorDriver>(out var visuals))
        {
            if (item.itemType == ItemType.Chocolate) visuals.PlayChocolatePickup();
            else if (item.itemType == ItemType.Solvent) visuals.PlaySolventPickup();
            else if (item.itemType == ItemType.GreenPaint) visuals.PlayOrangePaintPickup();
            else if (item.itemType == ItemType.SpeedElixir) visuals.PlaySpeedElixirPickup();
        }

        GameHistory.Retire(gameObject);   // znika z gry, ale „Cofnij” może go przywrócić
    }
}
