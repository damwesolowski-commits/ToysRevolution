using UnityEngine;

[RequireComponent(typeof(SpriteRenderer))]
public sealed class PickupMarkerPulse : MonoBehaviour
{
    private SpriteRenderer marker;

    private void Awake() => marker = GetComponent<SpriteRenderer>();

    private void Update()
    {
        // One gentle two-second cycle. The weapon and the pickup anchor stay fixed.
        float pulse = .5f - .5f * Mathf.Cos(Time.time * Mathf.PI);
        Color tint = marker.color;
        tint.a = Mathf.Lerp(.42f, .88f, pulse);
        marker.color = tint;
    }
}
