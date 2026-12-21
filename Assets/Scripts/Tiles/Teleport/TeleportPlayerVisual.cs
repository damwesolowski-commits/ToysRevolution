using UnityEngine;

/// <summary>Render-only copy of the Player while the real unit waits in transit.</summary>
internal sealed class TeleportPlayerVisual
{
    private readonly SpriteRenderer image;
    private readonly Vector3 originalScale;
    private readonly Quaternion originalRotation;
    private readonly Color originalColor;

    public TeleportPlayerVisual(SpriteRenderer body)
    {
        var copy = new GameObject("Player teleport visual") { hideFlags = HideFlags.DontSave };
        image = copy.AddComponent<SpriteRenderer>();
        image.sprite = body.sprite;
        image.sharedMaterial = body.sharedMaterial;
        image.flipX = body.flipX;
        image.flipY = body.flipY;
        image.sortingLayerID = body.sortingLayerID;
        image.sortingOrder = body.sortingOrder;
        originalScale = body.transform.lossyScale;
        originalRotation = body.transform.rotation;
        originalColor = body.color;
        GameHistory.RegisterFx(copy);
    }

    public void Draw(Vector3 center, Vector3 bodyPosition, float progress, bool emerging)
    {
        float t = Mathf.Clamp01(progress);
        float visible = emerging ? 1f - Mathf.Pow(1f - t, 3f) : 1f - t * t;
        float spin = emerging ? 100f * (1f - visible) : -140f * (1f - visible);
        float swell = emerging ? Mathf.Sin(t * Mathf.PI) * 0.12f : 0f;
        float size = Mathf.Lerp(0.06f, 1f, visible) + swell;
        Vector3 lift = Vector3.up * (emerging ? Mathf.Sin(t * Mathf.PI) * 0.10f : 0f);
        Vector3 orbit = Quaternion.Euler(0f, 0f, spin) * Vector3.right
            * (0.10f * Mathf.Sin(t * Mathf.PI));
        var pose = image.transform;
        pose.SetPositionAndRotation(Vector3.Lerp(center, bodyPosition, visible) + lift + orbit,
            originalRotation * Quaternion.Euler(0f, 0f, spin));
        pose.localScale = Vector3.Scale(originalScale, new Vector3(size * (0.85f + 0.15f * visible), size, 1f));

        Color tint = Color.Lerp(new Color(0.66f, 0.83f, 1f, originalColor.a), originalColor, visible);
        tint.a *= Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(visible * 2.3f));
        image.color = tint;
    }

    public void Dispose()
    {
        if (image == null) return;
        image.enabled = false;
        Object.Destroy(image.gameObject);
    }
}
