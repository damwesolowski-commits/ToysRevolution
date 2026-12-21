using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(SpriteRenderer))]
public sealed class BlueTeleportVortex : MonoBehaviour
{
    private static readonly int FlowTime = Shader.PropertyToID("_FlowTime");

    [SerializeField, Min(0.1f)] private float secondsPerTurn = 4f;

    private SpriteRenderer vortex;
    private MaterialPropertyBlock properties;
    private float elapsed;

    private void Awake()
    {
        vortex = GetComponent<SpriteRenderer>();
        properties = new MaterialPropertyBlock();
    }

    private void Start()
    {
        var ground = TileLogicManager.Instance?.groundTilemap;
        if (ground == null || transform.parent == null) return;

        // Both visual layers share the origin used for this teleport's grid cell.
        Transform portal = transform.parent;
        Vector3 center = ground.GetCellCenterWorld(ground.WorldToCell(portal.position));
        portal.position = new Vector3(center.x, center.y, portal.position.z);
        transform.localPosition = Vector3.zero;
    }

    private void Update()
    {
        if (GameHistory.IsPaused) return;

        elapsed += Time.deltaTime;
        transform.Rotate(0f, 0f, -360f * Time.deltaTime / secondsPerTurn, Space.Self);
        vortex.GetPropertyBlock(properties);
        properties.SetFloat(FlowTime, elapsed);
        vortex.SetPropertyBlock(properties);
    }
}
