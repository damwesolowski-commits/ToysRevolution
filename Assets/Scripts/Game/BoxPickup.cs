using UnityEngine;

/// <summary>
/// Pudełko: w środku jest jedna broń ALBO jeden ekwipunek. Gdy żołnierz wejdzie na pole, zawartość trafia
/// do wspólnego plecaka (nie do tego żołnierza). Przy pełnym plecaku pudełko zostaje na ziemi.
/// Na jasnej tarczy na wieku pudełka (Box_Sprite) rysowany jest symbol zawartości z delikatnym cieniem.
/// </summary>
public class BoxPickup : GridPickupBase
{
    [Header("Zawartość (jedno z dwóch)")]
    public WeaponConfig weapon;
    public ItemConfig item;

    [Header("Ikona zawartości na pudełku")]
    [Range(0.1f, 1f)] public float iconSize = 0.40f;
    public Vector2 iconOffset = new Vector2(0f, 0.103f);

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
        var body = GetComponent<SpriteRenderer>();
        if (body != null) CreateIcon(body.sortingLayerID, body.sortingOrder + 1);
    }

    /// <summary>Rysuje symbol zawartości na wieku (używa tego też podobizna pudełka w edytorze map).</summary>
    public void CreateIcon(int sortingLayerID, int sortingOrder)
    {
        var icon = ContentIcon;
        if (icon == null) return;

        // rozmiar z całego obrazka (nie z przyciętej siatki), żeby wszystkie symbole były w tej samej skali
        float size = Mathf.Max(icon.rect.width, icon.rect.height) / icon.pixelsPerUnit;
        float scale = size > 0.001f ? iconSize / size : 1f;
        AddIconLayer("BoxContentShadow", icon, iconOffset + new Vector2(-0.008f, -0.014f), scale,
            new Color(0.16f, 0.09f, 0.02f, 0.30f), sortingLayerID, sortingOrder);
        AddIconLayer("BoxContentIcon", icon, iconOffset, scale, Color.white, sortingLayerID, sortingOrder + 1);
    }

    private void AddIconLayer(string layerName, Sprite icon, Vector2 offset, float scale, Color color, int sortingLayerID, int sortingOrder)
    {
        var go = new GameObject(layerName);
        go.transform.SetParent(transform, false);
        go.transform.localPosition = new Vector3(offset.x, offset.y, 0f);
        go.transform.localScale = Vector3.one * scale;
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = icon;
        sr.color = color;
        sr.sortingLayerID = sortingLayerID;
        sr.sortingOrder = sortingOrder;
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

        var direction = WeaponAttacks.Dir8(transform.position - unit.transform.position);
        ActionMotion55.Play(unit, "Player_BoxTake", direction, 1.25f, moving: true);
        ActionMotion55.Effect("Box_Open", transform.position, direction, 1.25f, .8f);
        GameHud.Toast("Do plecaka: " + ContentName);
        UnitVoice.BoxTaken(inv);
        ProtoFx.Burst(transform.position, new Color(0.97f, 0.93f, 0.85f), new Color(0.78f, 0.51f, 0.17f), 8, 1.2f, 0.11f, 0.4f, 2004);
        GameHistory.Retire(gameObject);   // znika z gry, ale „Cofnij” może je przywrócić
        return true;
    }
}
