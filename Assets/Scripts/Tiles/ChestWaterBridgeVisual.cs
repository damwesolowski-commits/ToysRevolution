using UnityEngine;

/// <summary>Visual animation for a chest bridge; the tilemap owns its lifetime and passability.</summary>
[UndoIgnore]
[DisallowMultipleComponent]
[RequireComponent(typeof(SpriteRenderer))]
public sealed class ChestWaterBridgeVisual : MonoBehaviour
{
    [SerializeField] private Sprite[] splashFrames;
    [SerializeField] private Sprite[] floatingFrames;

    private const float FrameTime = 0.04f;

    private SpriteRenderer visual;
    private float elapsed;
    private bool entering;

    private void Awake()
    {
        visual = GetComponent<SpriteRenderer>();
        Display(floatingFrames, 0);
    }

    public void PlaySplash()
    {
        if (splashFrames == null || splashFrames.Length == 0) return;
        elapsed = 0f;
        entering = true;
        Display(splashFrames, 0);
    }

    private void Update()
    {
        Advance(Time.deltaTime);
    }

    private void Advance(float delta)
    {
        elapsed += delta;
        if (entering)
        {
            // The last splash frame matches the first floating frame.
            float duration = (splashFrames.Length - 1) * FrameTime;
            if (elapsed < duration)
            {
                Display(splashFrames, Mathf.FloorToInt(elapsed / FrameTime));
                return;
            }

            elapsed -= duration;
            entering = false;
        }

        if (floatingFrames == null || floatingFrames.Length == 0) return;
        elapsed = Mathf.Repeat(elapsed, floatingFrames.Length * FrameTime);
        Display(floatingFrames, Mathf.Min(Mathf.FloorToInt(elapsed / FrameTime), floatingFrames.Length - 1));
    }

    private void Display(Sprite[] frames, int frame)
    {
        if (visual == null || frames == null || frame >= frames.Length) return;
        Sprite sprite = frames[frame];
        if (sprite != null && visual.sprite != sprite) visual.sprite = sprite;
    }
}
