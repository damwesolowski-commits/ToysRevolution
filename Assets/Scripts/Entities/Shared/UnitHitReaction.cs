using UnityEngine;

/// <summary>Wyświetla klatki odchylenia samej głowy, bez ruchu obiektu jednostki.</summary>
[UndoIgnore]
[RequireComponent(typeof(SpriteRenderer))]
public sealed class UnitHitReaction : MonoBehaviour, IUndoAware
{
    private SpriteRenderer body;
    private SpriteRenderer picture;
    private Sprite[] frames;
    private int firstFrame;
    private int frameCount;
    private bool mirrored;
    private float started;
    private bool ownsVisibility;
    private const float Duration = .25f;

    public bool IsPlaying => frames != null;

    public static UnitHitReaction Create(SpriteRenderer original)
    {
        var visual = new GameObject("UnitHitReaction");
        visual.layer = original.gameObject.layer;
        visual.transform.SetParent(original.transform, false);
        var reaction = visual.AddComponent<UnitHitReaction>();
        reaction.body = original;
        reaction.picture = visual.GetComponent<SpriteRenderer>();
        reaction.picture.enabled = false;
        return reaction;
    }

    public void Play(Sprite[] sprites, int start, int count, bool mirror)
    {
        if (sprites == null || sprites.Length == 0 || !body.enabled || (!ownsVisibility && body.forceRenderingOff))
        {
            Stop();
            return;
        }

        frames = sprites;
        firstFrame = start;
        frameCount = count;
        mirrored = mirror;
        started = Time.time;
        Refresh(true);
    }

    public void Refresh(bool show)
    {
        if (frames == null) return;
        float elapsed = Time.time - started;
        if (elapsed >= Duration || body == null || !body.enabled || body.sprite == null)
        {
            Stop();
            return;
        }

        if (!show)
        {
            RestoreVisibility();
            return;
        }
        if (!ownsVisibility && body.forceRenderingOff) return;
        ownsVisibility = true;
        body.forceRenderingOff = true;
        int index = Mathf.Min((int)(elapsed / Duration * frameCount), frameCount - 1);

        gameObject.layer = body.gameObject.layer;
        picture.sharedMaterial = body.sharedMaterial;
        picture.sprite = frames[firstFrame + index];
        picture.color = body.color;
        picture.flipX = body.flipX ^ mirrored;
        picture.flipY = body.flipY;
        picture.sortingLayerID = body.sortingLayerID;
        picture.sortingOrder = body.sortingOrder;
        picture.spriteSortPoint = body.spriteSortPoint;
        picture.maskInteraction = body.maskInteraction;
        picture.renderingLayerMask = body.renderingLayerMask;
        picture.enabled = true;
    }

    public void Stop()
    {
        frames = null;
        RestoreVisibility();
    }

    private void RestoreVisibility()
    {
        if (ownsVisibility && body != null) body.forceRenderingOff = false;
        ownsVisibility = false;
        if (picture != null) picture.enabled = false;
    }

    public void OnUndoBeforeRestore() => Stop();
    public void OnUndoRestored() { }
    private void OnDisable() => Stop();
}
