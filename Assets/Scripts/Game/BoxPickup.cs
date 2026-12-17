using UnityEngine;

/// <summary>
/// Pudełko: w środku jest jedna broń ALBO jeden ekwipunek. Gdy żołnierz wejdzie na pole, zawartość trafia
/// do wspólnego plecaka (nie do tego żołnierza). Przy pełnym plecaku pudełko zostaje na ziemi.
/// Na pudełku rysowana jest mała ikona zawartości.
/// </summary>
public class BoxPickup : GridPickupBase
{
    [Header("Zawartość (jedno z dwóch)")]
    public WeaponConfig weapon;
    public ItemConfig item;

    [Header("Ikona zawartości na pudełku")]
    [Range(0.1f, 1f)] public float iconSize = 0.42f;
    public Vector2 iconOffset = new Vector2(0f, 0.02f);

    private float fullToastTime = -10f;

    protected override void Start()
    {
        base.Start();
        ShowContentIcon();
    }

    private Sprite ContentIcon => weapon != null ? weapon.icon : (item != null ? item.icon : null);
    private string ContentName => weapon != null ? weapon.displayName : (item != null ? item.displayName : "");

    private void ShowContentIcon()
    {
        var icon = ContentIcon;
        if (icon == null) return;

        var go = new GameObject("BoxContentIcon");
        go.transform.SetParent(transform, false);
        go.transform.localPosition = new Vector3(iconOffset.x, iconOffset.y, 0f);

        float size = Mathf.Max(icon.bounds.size.x, icon.bounds.size.y);
        go.transform.localScale = Vector3.one * (size > 0.001f ? iconSize / size : 1f);

        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = icon;
        var body = GetComponent<SpriteRenderer>();
        if (body != null)
        {
            sr.sortingLayerID = body.sortingLayerID;
            sr.sortingOrder = body.sortingOrder + 1;
        }
    }

    protected override bool OnTryPickup(GameObject unit)
    {
        var inv = unit.GetComponent<UnitInventory>();
        if (inv == null || !inv.CanPickupItems) return false;   // tylko żołnierze gracza
        if (weapon == null && item == null) return false;

        bool added = weapon != null ? SharedBackpack.Instance.TryAdd(weapon) : SharedBackpack.Instance.TryAdd(item);
        if (!added)
        {
            // pełny plecak – pudełko zostaje (komunikat nie częściej niż co 2 s)
            if (Time.time - fullToastTime > 2f)
            {
                fullToastTime = Time.time;
                GameHud.Toast("Wspólny plecak jest pełny");
            }
            return false;
        }

        GameHud.Toast("Do plecaka: " + ContentName);
        ProtoFx.Burst(transform.position, new Color(0.97f, 0.93f, 0.85f), new Color(0.78f, 0.51f, 0.17f), 8, 1.2f, 0.11f, 0.4f, 2004);
        GameHistory.Retire(gameObject);   // znika z gry, ale „Cofnij” może je przywrócić
        return true;
    }
}
