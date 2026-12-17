using UnityEngine;
using System;

public class UnitInventory : MonoBehaviour
{
    [Header("Pickup rules")]
    [Tooltip("Player = true. Enemy = false (nie może podnosić w trakcie gry).")]
    public bool CanPickupItems = true;

    [Header("Slots (runtime)")]
    [SerializeField] private WeaponConfig equippedWeapon; // 1 slot na broń
    [SerializeField] private ItemConfig carriedItem;       // 1 slot na item
    [SerializeField] private int carriedItemCount = 0;     // dla stack (np. Remains)

    // --- Public read-only (UI/AI) ---
    public WeaponConfig EquippedWeapon => equippedWeapon;
    public ItemConfig CarriedItem => carriedItem;
    public int CarriedItemCount => carriedItemCount;
    public bool HasFloatEquipped => HasWeaponAbility<FloatAbility>();
    public bool HasStiltsEquipped => HasWeaponAbility<StiltsAbility>();

    public event Action<WeaponConfig> OnWeaponChanged;

    private void Awake()
    {
        // beczka TNT (wybuch po ataku, atak kamikaze) – działa tylko z bronią TNT
        if (GetComponent<TntCarrier>() == null && GetComponent<GridMover>() != null)
            gameObject.AddComponent<TntCarrier>();

        // Efekty przedmiotów (sen, farba, eliksir szybkości) – dla każdej jednostki
        if (GetComponent<UnitEffects>() == null && GetComponent<GridMover>() != null)
            gameObject.AddComponent<UnitEffects>();

        // Jetpack (paliwo, lot nad polami) – działa tylko z bronią Jetpack
        if (GetComponent<JetpackFlyer>() == null && GetComponent<GridMover>() != null)
            gameObject.AddComponent<JetpackFlyer>();

        // Miejsce na kawałek mapy / tajemny kod (tylko jednostki, które mogą podnosić przedmioty)
        if (CanPickupItems && GetComponent<QuestCarrier>() == null && GetComponent<GridMover>() != null)
            gameObject.AddComponent<QuestCarrier>();
    }

    // ========== WEAPON ==========
    public void EquipWeapon(WeaponConfig newWeapon)
    {
        if (newWeapon == null) return;

        // Zasada: nowa broń nadpisuje starą, stara znika (nie dropimy)
        equippedWeapon = newWeapon;
        // TODO: event do UI jeśli chcesz
        OnWeaponChanged?.Invoke(equippedWeapon);
    }

    /// <summary>
    /// Zabiera broń z ręki (np. gdy kilof zniszczył się po rozbiciu betonu).
    /// Żołnierz zostaje bez broni (używa pięści).
    /// </summary>
    public void ClearWeapon()
    {
        if (equippedWeapon == null) return;

        equippedWeapon = null;
        OnWeaponChanged?.Invoke(null);
    }

    // ========== ITEM ==========
    public bool HasItem() => carriedItem != null && carriedItemCount > 0;

    public bool CanAcceptItem(ItemConfig item)
    {
        if (item == null) return false;

        // Jeśli pusty slot → ok
        if (carriedItem == null || carriedItemCount == 0) return true;

        // Stackowanie: tylko jeśli to ten sam item i jest stackowalny
        if (carriedItem == item && item.stackable) return true;

        return false;
    }

    /// <summary>
    /// Próbuje dodać item do slotu.
    /// Jeśli slot pusty → wkłada.
    /// Jeśli to ten sam stackowalny → zwiększa count.
    /// Jeśli zajęty innym → zwraca false (swap robimy wyżej, w logice pickupa).
    /// </summary>
    public bool TryAddItem(ItemConfig item, int amount = 1)
    {
        if (item == null || amount <= 0) return false;

        if (carriedItem == null || carriedItemCount == 0)
        {
            carriedItem = item;
            carriedItemCount = amount;
            return true;
        }

        if (carriedItem == item && item.stackable)
        {
            carriedItemCount += amount;
            return true;
        }

        return false;
    }

    public void ClearItem()
    {
        carriedItem = null;
        carriedItemCount = 0;
    }

    /// <summary>
    /// Usuwa określoną ilość (dla stacków). Jeśli spadnie do 0 → czyści slot.
    /// </summary>
    public bool TryConsumeItem(int amount = 1)
    {
        if (amount <= 0) return false;
        if (!HasItem()) return false;

        carriedItemCount -= amount;
        if (carriedItemCount <= 0)
        {
            ClearItem();
        }
        return true;
    }

    // ========== PICKUP GATE (ważne dla Enemy) ==========
    public bool TryPickupWeapon(WeaponConfig weapon)
    {
        if (!CanPickupItems) return false;
        if (weapon == null) return false;

        // 🚀 Jetpack na Jetpack: tylko gdy bak nie jest pełny (wtedy tankuje do 100%); przy pełnym baku zostaje na ziemi
        if (HasWeaponAbility<JetpackAbility>() && WeaponHas<JetpackAbility>(weapon))
        {
            var jf = GetComponent<JetpackFlyer>();
            if (jf != null && jf.IsFuelFull) return false;
            if (jf != null) jf.Refuel();
        }

        EquipWeapon(weapon);
        return true;
    }

    public bool TryPickupItem(ItemConfig item, int amount = 1)
    {
        if (!CanPickupItems) return false;
        return TryAddItem(item, amount);
    }
    /// <summary>Zwraca zdolność danego typu z aktualnie trzymanej broni (jeśli ją ma).</summary>
    private static bool WeaponHas<T>(WeaponConfig w) where T : WeaponAbility
    {
        if (w == null || w.abilities == null) return false;
        foreach (var a in w.abilities) if (a is T) return true;
        return false;
    }

    public bool TryGetWeaponAbility<T>(out T ability) where T : WeaponAbility
    {
        ability = null;
        if (equippedWeapon == null || equippedWeapon.abilities == null) return false;

        for (int i = 0; i < equippedWeapon.abilities.Length; i++)
        {
            if (equippedWeapon.abilities[i] is T found)
            {
                ability = found;
                return true;
            }
        }
        return false;
    }

    public bool HasWeaponAbility<T>() where T : WeaponAbility
    {
        if (equippedWeapon == null) return false;
        if (equippedWeapon.abilities == null) return false;

        for (int i = 0; i < equippedWeapon.abilities.Length; i++)
        {
            if (equippedWeapon.abilities[i] is T)
                return true;
        }

        return false;
    }
}
