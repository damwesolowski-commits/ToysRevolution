using UnityEngine;

/// <summary>
/// Kawałek mapy – cel etapu. Żołnierz podnosi go wejściem na pole i musi dostarczyć generałowi Titowi.
/// Dostarczenie wszystkich kawałków kończy etap.
/// </summary>
public class MapPiecePickup : QuestPickupBase
{
    public override QuestItem Kind => QuestItem.MapPiece;

    protected override void OnRegisterGoal() { StageGoals.Instance.RegisterMapPiece(); }

    protected override void OnFirstFound()
    {
        StageGoals.Instance.MapPieceFound();
        GameHud.Toast("Znaleziono kawałek mapy");
    }
}
