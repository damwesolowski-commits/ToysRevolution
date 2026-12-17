using UnityEngine;

/// <summary>
/// Tajemny kod – cel dodatkowy (jeden na etap). Zajmuje to samo miejsce w plecaku co kawałek mapy,
/// więc żołnierz nie może nieść obu naraz. Liczy się dopiero po dostarczeniu generałowi Titowi.
/// </summary>
public class SecretCodePickup : QuestPickupBase
{
    public override QuestItem Kind => QuestItem.SecretCode;

    protected override void OnRegisterGoal() { StageGoals.Instance.RegisterSecretCode(); }

    protected override void OnFirstFound()
    {
        StageGoals.Instance.SecretCodeWasFound();
        GameHud.Toast("Znaleziono tajemny kod");
    }
}
