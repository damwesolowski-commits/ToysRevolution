using UnityEngine;

/// <summary>Blender-rendered visual motion; ColorBlock remains the source of gameplay state.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(PinkPurpleBlockExtended), typeof(SpriteRenderer))]
public sealed class PinkBlockMotion : MonoBehaviour, IUndoAware
{
    [SerializeField] private Sprite[] frames;
    [SerializeField, Min(.01f)] private float duration = .3f;

    // Snapshot the current position so undo/redo can resume an interrupted transition.
    private float position;
    private bool initialized;
    [UndoIgnore] private PinkPurpleBlockExtended block;
    [UndoIgnore] private SpriteRenderer image;

    private void Awake() => Bind();

    private void Bind()
    {
        if (block == null) block = GetComponent<PinkPurpleBlockExtended>();
        if (image == null) image = GetComponent<SpriteRenderer>();
    }

    private void Start()
    {
        Bind();
        position = block.IsExtended ? 0f : 1f;
        initialized = true;
        Draw();
    }

    private void LateUpdate()
    {
        Bind();
        if (!initialized)
        {
            position = block.IsExtended ? 0f : 1f;
            initialized = true;
        }
        if (!GameHistory.IsPaused)
            position = Mathf.MoveTowards(position, block.IsExtended ? 0f : 1f,
                Time.deltaTime / Mathf.Max(.01f, duration));
        Draw();
    }

    private void Draw()
    {
        if (image == null || block == null) return;
        if (position <= 0f) image.sprite = block.extendedSprite;
        else if (position >= 1f) image.sprite = block.hiddenSprite;
        else if (frames != null && frames.Length >= 2)
            image.sprite = frames[Mathf.Clamp(Mathf.RoundToInt(position * (frames.Length - 1)), 0, frames.Length - 1)];
        else image.sprite = block.IsExtended ? block.extendedSprite : block.hiddenSprite;
    }

    public void OnUndoBeforeRestore() { }

    public void OnUndoRestored()
    {
        Bind();
        if (!initialized)
        {
            position = block.IsExtended ? 0f : 1f;
            initialized = true;
        }
        Draw();
    }
}
