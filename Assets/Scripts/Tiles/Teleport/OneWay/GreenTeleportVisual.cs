using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(SpriteRenderer))]
public sealed class GreenTeleportVisual : MonoBehaviour
{
    private static readonly int FlowTime = Shader.PropertyToID("_FlowTime");
    private static readonly int Opening = Shader.PropertyToID("_Opening");

    [SerializeField] private bool exitOnly;
    [SerializeField] private bool revealOnDiscovery;

    private bool discovered;

    public void SetDiscovered(bool value) => discovered = value;

    [UndoIgnore] private SpriteRenderer image;
    [UndoIgnore] private MaterialPropertyBlock properties;
    private float elapsed;
    private float holdRemaining;
    private float openness;

    private void Awake()
    {
        image = GetComponent<SpriteRenderer>();
        properties = new MaterialPropertyBlock();
        openness = exitOnly || revealOnDiscovery ? 0f : 1f;
        Draw();
    }

    public void PrepareArrival(float secondsUntilArrival)
    {
        holdRemaining = Mathf.Max(holdRemaining, secondsUntilArrival + 0.35f);
    }

    private void LateUpdate()
    {
        if (!GameHistory.IsPaused)
        {
            float delta = Time.deltaTime;
            elapsed += delta;
            holdRemaining = Mathf.Max(0f, holdRemaining - delta);
            if (exitOnly || revealOnDiscovery)
            {
                float target = (exitOnly ? holdRemaining > 0f : discovered) ? 1f : 0f;
                openness = Mathf.MoveTowards(openness, target, delta / (target > 0f ? 0.24f : 0.30f));
            }
        }
        Draw();
    }

    private void Draw()
    {
        image.enabled = openness > 0f;
        if (!image.enabled) return;

        image.GetPropertyBlock(properties);
        properties.SetFloat(FlowTime, elapsed);
        properties.SetFloat(Opening, Mathf.SmoothStep(0f, 1f, openness));
        image.SetPropertyBlock(properties);
    }
}
