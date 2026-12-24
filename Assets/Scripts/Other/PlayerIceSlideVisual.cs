using UnityEngine;

/// <summary>Poses the currently equipped Player sprite on ice without changing grid movement.</summary>
[UndoIgnore]
[DisallowMultipleComponent]
[RequireComponent(typeof(SpriteRenderer))]
public sealed class PlayerIceSlideVisual : MonoBehaviour
{
    [SerializeField] private Material slideMaterial;

    private static readonly int Pose = Shader.PropertyToID("_IceSlidePose");
    private static readonly int Bounds = Shader.PropertyToID("_IceSlideUv");
    private static readonly int Pivot = Shader.PropertyToID("_IceSlidePivot");

    private const float EnterSeconds = 0.26f;
    private const float ExitSeconds = 0.30f;
    private const float FootOffset = 0.105f;
    private static readonly Vector3 FootOrigin = Vector3.down * (56f / 198f);
    private SpriteRenderer body;
    private Material previousMaterial;
    private MaterialPropertyBlock materialProperties;
    private Sprite boundedSprite;
    private Vector4 bounds;
    private Vector4 pivot;
    private float progress;
    private float balanceTime;
    private Material trailMaterial;
    private TrailRenderer leftTrail;
    private TrailRenderer rightTrail;

    internal float Weight => Mathf.SmoothStep(0f, 1f, progress);

    private void Awake()
    {
        body = GetComponent<SpriteRenderer>();
        materialProperties = new MaterialPropertyBlock();
        trailMaterial = body.sharedMaterial;
    }

    internal void Advance(bool moving, bool flying, Vector2 displacement, float dt)
    {
        var map = TileLogicManager.Instance;
        bool onIce = false;
        if (moving && !flying && map != null && map.groundTilemap != null)
        {
            Vector3Int cell = map.groundTilemap.WorldToCell(transform.position);
            var surface = map.slipperyTilemap;
            onIce = (surface != null && surface.HasTile(surface.WorldToCell(transform.position))) ||
                (map.gridData != null && map.gridData.GetCell((Vector2Int)cell)?.isSlippery == true);
        }

        progress = Mathf.MoveTowards(progress, onIce ? 1f : 0f, dt / (onIce ? EnterSeconds : ExitSeconds));
        if (progress == 0f)
            balanceTime = 0f;
        else
            balanceTime = Mathf.Repeat(balanceTime + dt, 0.76f);

        UpdateFootTrails(onIce, displacement);
    }

    private void UpdateFootTrails(bool onIce, Vector2 displacement)
    {
        if (!onIce)
        {
            if (leftTrail != null) leftTrail.emitting = rightTrail.emitting = false;
            return;
        }
        if (displacement.sqrMagnitude <= 0.000001f) return;

        Vector3 sideways = Vector2.Perpendicular(displacement.normalized) * FootOffset;
        Vector3 feet = transform.position + FootOrigin;
        if (leftTrail == null)
        {
            leftTrail = CreateFootTrail("IceSlideLeftTrail", feet + sideways);
            rightTrail = CreateFootTrail("IceSlideRightTrail", feet - sideways);
        }

        PlaceFootTrail(leftTrail, feet + sideways);
        PlaceFootTrail(rightTrail, feet - sideways);
    }

    private TrailRenderer CreateFootTrail(string name, Vector3 position)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.transform.position = position;
        var trail = go.AddComponent<TrailRenderer>();
        trail.emitting = false;
        trail.sharedMaterial = trailMaterial;
        trail.sortingLayerName = "Shadows";
        trail.sortingOrder = -2;
        trail.time = 0.20f;
        trail.minVertexDistance = 0.018f;
        trail.startWidth = 0.020f;
        trail.endWidth = 0.003f;
        trail.startColor = new Color(0.89f, 0.96f, 1f, 0.83f);
        trail.endColor = new Color(0.89f, 0.96f, 1f, 0f);
        return trail;
    }

    private static void PlaceFootTrail(TrailRenderer trail, Vector3 position)
    {
        trail.transform.position = position;
        if (trail.emitting) return;

        trail.Clear();
        trail.emitting = true;
    }

    internal void Apply(Sprite sprite, Vector2Int facing, bool allowed)
    {
        if (!allowed || progress <= 0f || sprite == null || slideMaterial == null)
        {
            RestoreMaterial();
            return;
        }

        if (body.sharedMaterial != slideMaterial)
        {
            previousMaterial = body.sharedMaterial;
            body.sharedMaterial = slideMaterial;
        }
        if (boundedSprite != sprite)
        {
            boundedSprite = sprite;
            Rect rect = sprite.rect;
            bounds = new Vector4(rect.x / sprite.texture.width, rect.y / sprite.texture.height,
                rect.width / sprite.texture.width, rect.height / sprite.texture.height);
            pivot = new Vector4(sprite.pivot.x / rect.width, sprite.pivot.y / rect.height, 0f, 0f);
        }

        body.GetPropertyBlock(materialProperties);
        materialProperties.SetVector(Bounds, bounds);
        materialProperties.SetVector(Pivot, pivot);
        materialProperties.SetVector(Pose, new Vector4(Weight, Mathf.Sin(balanceTime * (2f * Mathf.PI / 0.76f)),
            facing.x, facing.y));
        body.SetPropertyBlock(materialProperties);
    }

    internal void ResetPose()
    {
        progress = 0f;
        balanceTime = 0f;
        if (leftTrail != null)
        {
            leftTrail.emitting = rightTrail.emitting = false;
            leftTrail.Clear();
            rightTrail.Clear();
        }
        RestoreMaterial();
    }

    private void RestoreMaterial()
    {
        if (body != null && slideMaterial != null && body.sharedMaterial == slideMaterial)
            body.sharedMaterial = previousMaterial;
        previousMaterial = null;
    }

    private void OnDisable() => ResetPose();
}
