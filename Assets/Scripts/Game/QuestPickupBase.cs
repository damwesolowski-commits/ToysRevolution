using UnityEngine;

/// <summary>Co żołnierz niesie w „miejscu na mapę” swojego plecaka (jedna rzecz naraz).</summary>
public enum QuestItem { None, MapPiece, SecretCode }

/// <summary>
/// Wspólna baza kawałka mapy i tajemnego kodu: przedmiot podnosi żołnierz gracza (wrogowie nie),
/// niesie go w osobnym miejscu plecaka (QuestCarrier) i dostarcza generałowi Titowi.
/// Obiekt nie jest niszczony przy podniesieniu – jest ukrywany, a gdy niosący zginie, wraca na mapę.
/// </summary>
public abstract class QuestPickupBase : GridPickupBase
{
    public abstract QuestItem Kind { get; }

    /// <summary>Miejsce, w którym przedmiot leżał na początku etapu.</summary>
    public Vector3 HomePosition { get; private set; }

    private bool initialized;
    private bool foundCounted;

    protected override void Start()
    {
        base.Start();
        if (initialized) return;
        initialized = true;
        HomePosition = transform.position;
        OnRegisterGoal();
    }

    protected abstract void OnRegisterGoal();
    protected abstract void OnFirstFound();

    public Sprite Icon
    {
        get
        {
            var sr = GetComponentInChildren<SpriteRenderer>(true);
            return sr != null ? sr.sprite : null;
        }
    }

    protected override bool OnTryPickup(GameObject unit)
    {
        var inv = unit.GetComponent<UnitInventory>();
        if (inv == null || !inv.CanPickupItems) return false;          // tylko żołnierze gracza

        var hp = unit.GetComponent<Health>();
        if (hp != null && hp.CurrentHP <= 0) return false;

        var carrier = unit.GetComponent<QuestCarrier>();
        if (carrier == null || carrier.Carried != QuestItem.None) return false;   // miejsce na mapę zajęte

        if (!foundCounted)
        {
            foundCounted = true;
            OnFirstFound();
        }

        carrier.Take(this);
        return true;
    }
}
