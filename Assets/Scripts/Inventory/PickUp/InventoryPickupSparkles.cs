using UnityEngine;

/// <summary>Trzy krótkie błyski wokół przedmiotu leżącego na mapie.</summary>
[UndoIgnore]
[DisallowMultipleComponent]
[RequireComponent(typeof(SpriteRenderer))]
public sealed class InventoryPickupSparkles : MonoBehaviour
{
    [SerializeField] private Sprite sparkle;
    [SerializeField, Range(0f, 1f)] private float distanceFromTileCenter = 0.45f;

    private const float CycleSeconds = 2.7f;
    private const float FlashSeconds = .46f;
    private const float StaggerSeconds = .23f;
    private static readonly Vector2[] Positions =
    {
        new Vector2(-.41f, .45f),
        new Vector2(.49f, .12f),
        new Vector2(-.27f, -.41f)
    };

    private SpriteRenderer itemRenderer;
    private SpriteRenderer[] stars;
    private float cycleOffset;

    private void Awake()
    {
        itemRenderer = GetComponent<SpriteRenderer>();
        if (sparkle == null) return;

        Vector3 position = transform.position;
        cycleOffset = Mathf.Repeat(position.x * .37f + position.y * .61f, CycleSeconds);
        stars = new SpriteRenderer[Positions.Length];
        for (int i = 0; i < stars.Length; i++)
        {
            var star = ProtoFx.Make("Błysk ekwipunku " + (i + 1), sparkle, Vector3.zero,
                Vector3.one, Color.white, itemRenderer.sortingOrder + 1, itemRenderer.sortingLayerName, transform);
            star.gameObject.layer = gameObject.layer;
            star.sharedMaterial = itemRenderer.sharedMaterial;
            star.enabled = false;
            stars[i] = star;
        }
    }

    private void OnDisable()
    {
        if (stars == null) return;
        foreach (var star in stars)
            if (star != null) star.enabled = false;
    }

    private void LateUpdate()
    {
        if (stars == null) return;
        var sprite = itemRenderer.sprite;
        if (!itemRenderer.enabled || itemRenderer.forceRenderingOff || sprite == null || itemRenderer.color.a <= 0f)
        {
            OnDisable();
            return;
        }

        Bounds bounds = sprite.bounds;
        float phase = Mathf.Repeat(Time.time + cycleOffset, CycleSeconds);
        float size = Mathf.Min(bounds.size.x, bounds.size.y) * .20f;
        for (int i = 0; i < stars.Length; i++)
        {
            float progress = (phase - i * StaggerSeconds) / FlashSeconds;
            var star = stars[i];
            star.enabled = progress > 0f && progress < 1f;
            if (!star.enabled) continue;

            float pulse = Mathf.Sin(progress * Mathf.PI);
            star.color = new Color(1f, .96f, .82f, pulse * itemRenderer.color.a);
            Vector2 offset = Vector2.Scale(Positions[i], bounds.size);
            star.transform.localPosition = (bounds.center + (Vector3)offset) * distanceFromTileCenter;
            star.transform.localScale = Vector3.one * (size / sparkle.bounds.size.x *
                Mathf.Lerp(.33f, 1f, pulse) * (i == 2 ? .77f : 1f));
        }
    }
}
