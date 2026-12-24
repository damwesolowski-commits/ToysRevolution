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

    [Tooltip("Symbol w plecaku, na portrecie i przy żołnierzu. Puste = obrazek z mapy.")]
    [UndoIgnore] [SerializeField] private Sprite symbol;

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

    /// <summary>
    /// Przedmiot odsłonięty z kopca / spod skały (HiddenItems): jego cel etapu został już policzony na starcie etapu,
    /// więc nie rejestrujemy go drugi raz. Wołane zaraz po Instantiate, przed Start.
    /// </summary>
    public void MarkGoalAlreadyRegistered()
    {
        initialized = true;
        HomePosition = transform.position;
    }

    protected abstract void OnRegisterGoal();
    protected abstract void OnFirstFound();

    /// <summary>Symbol przedmiotu (plecak, portret, kursor); bez symbolu – obrazek z mapy.</summary>
    public Sprite Icon => symbol != null ? symbol : WorldSprite;

    /// <summary>Obrazek przedmiotu leżącego na mapie.</summary>
    public Sprite WorldSprite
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
        if (carrier == null) return false;

        // kawałek mapy / kod zajmuje to samo miejsce co przybór (decyzja Damiana z 17.12.2026):
        // żołnierz z przyborem bierze mapę / kod, a przybór kładzie na swoim polu; przyboru, którego nie da się
        // położyć (np. resztki Kucharza), nie zamienia – wtedy mapa / kod zostaje na ziemi
        ItemConfig oldItem = inv.HasItem() ? inv.CarriedItem : null;
        if (oldItem != null && !ItemDrop.CanDrop(oldItem)) return false;

        if (!foundCounted)
        {
            foundCounted = true;
            OnFirstFound();
        }

        // miejsce na mapę zajęte (GDD, jak przy przyborze): bierze nowy przedmiot, a niesiony kładzie na swoim polu
        // (zajęte → najbliższe wolne pole obok)
        QuestPickupBase old = carrier.Carried != QuestItem.None ? carrier.Release() : null;
        if (oldItem != null) inv.ClearItem();
        if (Kind == QuestItem.MapPiece) UnitVoice.MapPieceTaken(carrier);
        else if (Kind == QuestItem.SecretCode) UnitVoice.SecretCodeTaken(carrier);
        carrier.Take(this);   // ten przedmiot znika z pola – pole jest wolne dla odłożonej rzeczy

        var gm = unit.GetComponent<GridMover>();
        Vector2Int here = gm != null ? gm.GetCurrentTile() : Projectile.TileOf(unit.transform);
        if (old != null) QuestCarrier.PlaceOnMap(old, here, unit);
        if (oldItem != null && !ItemDrop.SpawnItem(oldItem, here, unit)) inv.TryAddItem(oldItem);   // nigdzie wolnego pola

        if (unit.TryGetComponent<GridMoverAnimatorDriver>(out var visuals))
        {
            if (Kind == QuestItem.MapPiece)
                visuals.PlayMapPiecePickup();
            else if (Kind == QuestItem.SecretCode)
                visuals.PlayEnvelopePickup(WorldSprite);
        }

        return true;
    }
}
