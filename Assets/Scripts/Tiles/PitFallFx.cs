using System;
using System.Collections;
using UnityEngine;

/// <summary>Shared depth and fading for objects falling below the floor.</summary>
internal static class PitFallFx
{
    public static void PlayChest(GameObject chest, Vector2 direction)
    {
        var source = chest.GetComponentInChildren<SpriteRenderer>();
        if (source == null || source.sprite == null) return;

        var visual = ProtoFx.Make("ChestPitFallVisual", source.sprite, source.transform.position,
            source.transform.lossyScale, source.color, source.sortingOrder);
        visual.sharedMaterial = source.sharedMaterial;
        visual.sortingLayerID = source.sortingLayerID;
        visual.flipX = source.flipX;
        visual.flipY = source.flipY;
        visual.transform.rotation = source.transform.rotation;
        ProtoFx.Host.StartCoroutine(FallChest(visual, direction));
    }

    private static IEnumerator FallChest(SpriteRenderer visual, Vector2 direction)
    {
        Transform body = visual.transform;
        Quaternion initialRotation = body.rotation;
        Color initialColor = visual.color;
        float spin = direction.x < 0f || direction.x == 0f && direction.y > 0f ? 28f : -28f;

        yield return Animate(body, direction, (depth, shade) =>
        {
            body.rotation = initialRotation * Quaternion.AngleAxis(spin * depth, Vector3.forward);
            visual.color = initialColor * shade;
        });

        if (visual != null) UnityEngine.Object.Destroy(visual.gameObject);
    }

    public static IEnumerator Animate(Transform body, Vector2 direction, Action<float, Color> updateAppearance)
    {
        Vector3 center = body.position;
        Vector3 scale = body.localScale;
        Vector3 drift = (Vector3)(direction.normalized * 0.045f) + Vector3.down * 0.055f;
        const float duration = 0.60f;
        for (float elapsed = 0f; elapsed < duration && body != null; elapsed += Time.deltaTime)
        {
            float t = elapsed / duration;
            float depth = Mathf.Pow(t, 1.32f);
            body.position = center + drift * depth;
            body.localScale = scale * Mathf.Lerp(1f, 0.09f, depth);

            float darkening = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.03f, 0.88f, t));
            float opacity = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.42f, 1f, t));
            float shade = Mathf.Lerp(1f, 0.25f, darkening);
            updateAppearance(depth, new Color(shade, shade, shade, opacity));
            yield return null;
        }
    }
}
