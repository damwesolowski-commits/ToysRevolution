using UnityEngine;

public class WeaponWorldPickup : GridPickupBase
{
    [SerializeField] private WeaponConfig weapon;
    public WeaponConfig Weapon => weapon;
    [SerializeField] private SpriteRenderer sr;
    [SerializeField] private Sprite worldSprite;

    protected override void Start()
    {
        base.Start();

        if (sr == null) sr = GetComponentInChildren<SpriteRenderer>();
        Sprite display = worldSprite != null ? worldSprite : weapon != null ? weapon.icon : null;
        if (sr != null && display != null)
            sr.sprite = display;
    }

    protected override bool OnTryPickup(GameObject unit)
    {
        var inv = unit.GetComponent<UnitInventory>();
        if (inv == null) return false;
        if (!inv.CanPickupItems) return false;
        if (weapon == null) return false;

        if (inv.TryPickupWeapon(weapon))
        {
            if (unit.CompareTag("Player") && unit.TryGetComponent<GridMoverAnimatorDriver>(out var driver))
                driver.PlayWeaponPickup(weapon, sr);
            UnitVoice.WeaponTaken(unit.transform);

            GameHistory.Retire(gameObject);   // znika z gry, ale „Cofnij” może ją przywrócić
            return true;
        }

        return false;
    }
}
