using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// „Miejsce na mapę” w plecaku żołnierza: niesie jeden kawałek mapy ALBO tajemny kod.
/// Dodawany automatycznie przez UnitInventory. Gdy niosący zginie, przedmiot wraca na mapę:
/// na pole śmierci, a jeśli tam nie da się stać (dziura, woda, lawa...) – na swoje pierwotne miejsce.
/// </summary>
public class QuestCarrier : MonoBehaviour, IUndoAware
{
    public static readonly List<QuestCarrier> All = new List<QuestCarrier>();

    public QuestItem Carried { get; private set; } = QuestItem.None;
    public Sprite CarriedIcon { get; private set; }

    private QuestPickupBase held;
    private Health health;
    [UndoIgnore] private GameObject marker;   // mała ikona nad żołnierzem (odtwarzana ze stanu po cofnięciu)

    private void Awake()
    {
        health = GetComponent<Health>();
        if (health != null) health.OnDied += HandleDied;
    }

    private void OnEnable() { if (!All.Contains(this)) All.Add(this); }
    private void OnDisable() { All.Remove(this); }

    private void OnDestroy()
    {
        if (health != null) health.OnDied -= HandleDied;
        All.Remove(this);
    }

    public bool IsAlive => health == null || health.CurrentHP > 0;

    /// <summary>Żołnierz podnosi przedmiot (wołane przez QuestPickupBase).</summary>
    public void Take(QuestPickupBase pickup)
    {
        if (pickup == null || Carried != QuestItem.None) return;

        held = pickup;
        Carried = pickup.Kind;
        CarriedIcon = pickup.Icon;
        pickup.gameObject.SetActive(false);   // znika z mapy, ale nie jest niszczony

        ShowMarker();
    }

    /// <summary>Niesiony przedmiot – kawałek mapy albo kod (null = nic).</summary>
    public QuestPickupBase Held => held;

    /// <summary>Oddaje niesiony przedmiot (bez kładzenia go na mapę) – do zamiany albo przekazania.</summary>
    public QuestPickupBase Release()
    {
        var p = held;
        Clear();
        return p;
    }

    /// <summary>Odkłada niesiony przedmiot na pole (albo najbliższe wolne). Wołane przez „Odłóż” w plecaku.</summary>
    public bool DropAt(Vector2Int preferred)
    {
        if (held == null) return false;
        var p = Release();
        PlaceOnMap(p, preferred, gameObject);
        return true;
    }

    /// <summary>Przekazuje niesiony przedmiot innemu żołnierzowi (z pustym miejscem na mapę).</summary>
    public bool GiveTo(QuestCarrier other)
    {
        if (held == null || other == null || other == this || other.Carried != QuestItem.None || !other.IsAlive) return false;
        other.Take(Release());
        return true;
    }

    /// <summary>Kładzie kawałek mapy / kod na mapie: na wskazanym polu, najbliższym wolnym, a w ostateczności na jego pierwotnym miejscu.</summary>
    public static void PlaceOnMap(QuestPickupBase p, Vector2Int preferred, GameObject allowUnit)
    {
        if (p == null) return;
        Vector3 pos = ItemDrop.FindFreeTile(preferred, allowUnit, out var tile) ? ItemDrop.Center(tile) : p.HomePosition;
        pos.z = p.transform.position.z;
        p.transform.position = pos;
        p.gameObject.SetActive(true);   // wraca na mapę (rejestruje się na nowym polu)
        ProtoFx.Burst(pos, new Color(1f, 0.95f, 0.7f), Color.white, 8, 1.2f, 0.08f, 0.35f, 2004);
    }

    /// <summary>Oddanie przedmiotu generałowi Titowi.</summary>
    public void DeliverTo(Transform receiver)
    {
        if (Carried == QuestItem.None) return;

        var goals = StageGoals.Instance;
        if (Carried == QuestItem.MapPiece)
        {
            goals.MapPieceDelivered();
            GameHud.Toast(goals.StageCompleted
                ? "Etap ukończony!"
                : "Kawałek mapy dostarczony " + goals.MapPiecesDelivered + "/" + goals.MapPiecesTotal);
        }
        else
        {
            goals.SecretCodeWasDelivered();
            GameHud.Toast("Tajemny kod dostarczony");
        }

        Vector3 at = receiver != null ? receiver.position : transform.position;
        ProtoFx.Burst(at + new Vector3(0f, 0.3f, 0f), new Color(1f, 0.85f, 0.3f), Color.white, 12, 1.5f, 0.12f, 0.5f, 2004);

        if (held != null) GameHistory.Retire(held.gameObject);   // „Cofnij” może przywrócić niesiony przedmiot
        Clear();
    }

    private void HandleDied()
    {
        if (Carried == QuestItem.None || held == null) { Clear(); return; }

        // gdzie przedmiot ląduje: pole śmierci, jeśli da się na nim stać; inaczej wraca na swoje miejsce
        Vector3 drop = held.HomePosition;
        var tl = TileLogicManager.Instance;
        var gm = GetComponent<GridMover>();
        if (tl != null && tl.groundTilemap != null)
        {
            Vector2Int tile = gm != null ? gm.GetEnteringOrCurrentTile() : Projectile.TileOf(transform);
            Vector3 center = tl.groundTilemap.GetCellCenterWorld(new Vector3Int(tile.x, tile.y, 0));
            var d = tl.GetCellDataAt(center);
            bool safe = d != null && d.walkable && !d.isObstacleHard && !d.isObstacleSoft &&
                        (!d.isDeadly || d.isSpike || tl.IsTileNeutralized(center)) && !tl.IsWaterTile(tile);
            if (safe) drop = center;
        }

        held.transform.position = drop;
        held.gameObject.SetActive(true);   // wraca na mapę (rejestruje się na nowym polu)
        GameHud.Toast(Carried == QuestItem.MapPiece ? "Kawałek mapy upuszczony" : "Tajemny kod upuszczony");
        Clear();
    }

    private void Clear()
    {
        held = null;
        Carried = QuestItem.None;
        CarriedIcon = null;
        if (marker != null) Destroy(marker);
        marker = null;
    }

    // --- Cofnij / Ponów: ikona nad żołnierzem ma zgadzać się z odtworzonym stanem ---
    public void OnUndoBeforeRestore() { }

    public void OnUndoRestored()
    {
        if (Carried != QuestItem.None && CarriedIcon != null)
        {
            ShowMarker();
        }
        else if (marker != null)
        {
            Destroy(marker);
            marker = null;
        }
    }

    /// <summary>Prototyp: mała ikona niesionego przedmiotu przy żołnierzu.</summary>
    private void ShowMarker()
    {
        if (marker != null) Destroy(marker);
        if (CarriedIcon == null) return;

        marker = new GameObject("CarriedQuestItem");
        marker.transform.SetParent(transform, false);
        marker.transform.localPosition = new Vector3(0.32f, 0.38f, 0f);

        float size = Mathf.Max(CarriedIcon.bounds.size.x, CarriedIcon.bounds.size.y);
        marker.transform.localScale = Vector3.one * (size > 0.001f ? 0.38f / size : 1f);

        var sr = marker.AddComponent<SpriteRenderer>();
        sr.sprite = CarriedIcon;
        sr.sortingLayerName = "Units";
        var body = GetComponent<SpriteRenderer>();
        sr.sortingOrder = body != null ? body.sortingOrder + 3 : 3;
    }
}
