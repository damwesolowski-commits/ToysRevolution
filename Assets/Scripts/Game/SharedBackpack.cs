using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Wspólny plecak drużyny: 4 miejsca na bronie i 4 na ekwipunek. Trafiają tu przedmioty z pudełek (BoxPickup).
/// Z plecaka gracz przydziela przedmiot dowolnemu żołnierzowi (natychmiast, niezależnie od odległości).
/// Nowa broń zastępuje starą (stara znika), nowy ekwipunek zastępuje stary.
/// Tworzy się sam; żyje tylko w bieżącej scenie (niewykorzystane przedmioty nie przechodzą do kolejnego etapu).
/// </summary>
public class SharedBackpack : MonoBehaviour
{
    public const int Capacity = 4;

    private static SharedBackpack instance;
    public static bool Exists => instance != null;

    public static SharedBackpack Instance
    {
        get
        {
            if (instance == null)
            {
                var go = new GameObject("SharedBackpack");
                instance = go.AddComponent<SharedBackpack>();
            }
            return instance;
        }
    }

    private readonly List<WeaponConfig> weapons = new List<WeaponConfig>();
    private readonly List<ItemConfig> items = new List<ItemConfig>();

    public IReadOnlyList<WeaponConfig> Weapons => weapons;
    public IReadOnlyList<ItemConfig> Items => items;

    public bool HasRoomForWeapon => weapons.Count < Capacity;
    public bool HasRoomForItem => items.Count < Capacity;

    public bool TryAdd(WeaponConfig weapon)
    {
        if (weapon == null || !HasRoomForWeapon) return false;
        weapons.Add(weapon);
        return true;
    }

    public bool TryAdd(ItemConfig item)
    {
        if (item == null || !HasRoomForItem) return false;
        items.Add(item);
        return true;
    }

    /// <summary>Przydziela broń z plecaka żołnierzowi. Zwraca nazwę broni albo null, gdy się nie udało.</summary>
    public string AssignWeapon(int index, GameObject unit)
    {
        if (index < 0 || index >= weapons.Count || !CanReceive(unit, out var inv)) return null;

        var weapon = weapons[index];
        weapons.RemoveAt(index);
        inv.EquipWeapon(weapon);   // stara broń znika
        UnitVoice.WeaponTaken(inv);
        return weapon.displayName;
    }

    /// <summary>Przydziela ekwipunek z plecaka żołnierzowi. Zwraca nazwę albo null, gdy się nie udało.</summary>
    public string AssignItem(int index, GameObject unit)
    {
        if (index < 0 || index >= items.Count || !CanReceive(unit, out var inv)) return null;

        var item = items[index];
        items.RemoveAt(index);

        // GDD: dotychczasowy przybór żołnierza zostaje wyrzucony na ziemię w miejscu, w którym stoi
        // (zajęte pole → najbliższe wolne pole obok)
        ItemConfig old = inv.HasItem() ? inv.CarriedItem : null;
        inv.ClearItem();
        inv.TryAddItem(item, 1);
        UnitVoice.ItemTaken(inv, item);

        // kawałek mapy / kod zajmuje to samo miejsce co przybór – ląduje na ziemi pod żołnierzem (albo obok)
        var qc = unit.GetComponent<QuestCarrier>();
        if (qc != null && qc.Held != null)
        {
            var gmq = unit.GetComponent<GridMover>();
            Vector2Int hereQ = gmq != null ? gmq.GetCurrentTile() : Projectile.TileOf(unit.transform);
            QuestCarrier.PlaceOnMap(qc.Release(), hereQ, unit);
        }
        if (old != null && old != item && ItemDrop.CanDrop(old))
        {
            var gm = unit.GetComponent<GridMover>();
            Vector2Int here = gm != null ? gm.GetCurrentTile() : Projectile.TileOf(unit.transform);
            if (!ItemDrop.SpawnItem(old, here, unit)) items.Add(old);   // nie ma gdzie położyć – wraca do plecaka wspólnego
        }
        return item.displayName;
    }

    private static bool CanReceive(GameObject unit, out UnitInventory inv)
    {
        inv = unit != null ? unit.GetComponent<UnitInventory>() : null;
        if (inv == null || !inv.CanPickupItems) return false;
        var hp = unit.GetComponent<Health>();
        return hp == null || hp.CurrentHP > 0;
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
    }
}
