using UnityEngine;

/// <summary>Gwiazdka – cel dodatkowy. Żołnierz gracza zbiera ją wejściem na pole (wrogowie nie).</summary>
public class StarPickup : GridPickupBase
{
    private bool registeredGoal;

    /// <summary>Gwiazdka odsłonięta z kopca / spod skały: policzona już na starcie etapu (HiddenItems).</summary>
    public void MarkGoalAlreadyRegistered() { registeredGoal = true; }

    protected override void Start()
    {
        base.Start();
        if (registeredGoal) return;
        registeredGoal = true;
        StageGoals.Instance.RegisterStar();
    }

    protected override bool OnTryPickup(GameObject unit)
    {
        var inv = unit.GetComponent<UnitInventory>();
        if (inv == null || !inv.CanPickupItems) return false;

        if (unit.TryGetComponent<GridMoverAnimatorDriver>(out var visuals))
            visuals.PlayStarPickup();
        UnitVoice.StarTaken(inv);

        StageGoals.Instance.StarFound();
        ProtoFx.Burst(transform.position, new Color(1f, 0.85f, 0.3f), Color.white, 10, 1.4f, 0.12f, 0.45f, 2004);
        GameHud.Toast("Gwiazdka " + StageGoals.Instance.StarsFound + "/" + StageGoals.Instance.StarsTotal);

        GameHistory.Retire(gameObject);   // znika z gry, ale „Cofnij” może ją przywrócić
        return true;
    }
}
