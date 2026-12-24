using UnityEngine;

/// <summary>
/// Generał Tit – baza. Żołnierz niosący kawałek mapy albo tajemny kod oddaje go, gdy stanie obok generała
/// (domyślnie 1 pole, także po skosie). Postaw prefab GeneralTit na mapie; może stać na polu, na które
/// żołnierze nie wchodzą (wystarczy podejść obok).
/// </summary>
public class GeneralTit : MonoBehaviour
{
    [Min(0), Tooltip("Z ilu pól żołnierz oddaje przedmiot (1 = sąsiednie pole, także po skosie)")]
    public int deliverDistanceTiles = 1;

    private float timer;
    private GeneralTitFort fort;

    private void Awake() => fort = GetComponent<GeneralTitFort>();

    private void Update()
    {
        timer -= Time.deltaTime;
        if (timer > 0f) return;
        timer = 0.15f;

        if (QuestCarrier.All.Count == 0) return;
        Vector2Int me = Projectile.TileOf(transform);

        // kopia, bo dostarczenie może zmieniać listę
        var carriers = QuestCarrier.All.ToArray();
        foreach (var c in carriers)
        {
            if (c == null || c.Carried == QuestItem.None || !c.IsAlive) continue;

            Vector2Int t = Projectile.TileOf(c.transform);
            bool atTable = fort != null
                ? fort.CanReceiveFrom(c.transform)
                : Mathf.Max(Mathf.Abs(t.x - me.x), Mathf.Abs(t.y - me.y)) <= deliverDistanceTiles;
            if (atTable)
                c.DeliverTo(transform);
        }
    }
}
