using UnityEngine;

[DefaultExecutionOrder(10)]
[DisallowMultipleComponent]
[RequireComponent(typeof(SpriteRenderer))]
public sealed class GreenButtonMotion : MonoBehaviour, IUndoAware
{
    private static readonly int IdleTexture = Shader.PropertyToID("_IdleTex");
    private static readonly int PressedTexture = Shader.PropertyToID("_PressedTex");
    private static readonly int UseTransition = Shader.PropertyToID("_UseTransition");
    private static readonly int Depth = Shader.PropertyToID("_Depth");

    [SerializeField] private Material transitionMaterial;
    [SerializeField, Min(0.01f)] private float pressSeconds = 0.14f;
    [SerializeField, Min(0.01f)] private float releaseSeconds = 0.22f;

    [SerializeField] private bool renderDepthWhenSettled;
    [SerializeField] private Transform movingLabel;
    [SerializeField] private Vector3 labelPressedOffset;

    [UndoIgnore] private Vector3 labelRestPosition;
    [UndoIgnore] private ButtonBase button;
    [UndoIgnore] private SpriteRenderer image;
    [UndoIgnore] private Material originalMaterial;
    [UndoIgnore] private MaterialPropertyBlock properties;
    [UndoIgnore] private ItemButton itemButton;
    [UndoIgnore] private Sprite lastItemPressedSprite;
    private float position;

    private void Awake()
    {
        button = GetComponent<ButtonBase>();
        itemButton = button as ItemButton;
        image = GetComponent<SpriteRenderer>();
        originalMaterial = image.sharedMaterial;
        properties = new MaterialPropertyBlock();
        if (movingLabel != null) labelRestPosition = movingLabel.localPosition;
    }

    private void Start()
    {
        position = IsPressed ? 1f : 0f;
        Draw();
    }

    private bool IsPressed => button != null && image.sprite != null &&
        (image.sprite == button.pressedSprite || (itemButton != null && image.sprite == itemButton.pressedWrongSprite));

    private void LateUpdate()
    {
        if (!GameHistory.IsPaused)
        {
            bool pressed = IsPressed;
            float duration = pressed ? pressSeconds : releaseSeconds;
            position = Mathf.MoveTowards(position, pressed ? 1f : 0f, Time.deltaTime / Mathf.Max(0.01f, duration));
        }
        Draw();
    }

    private void Draw()
    {
        if (image == null || button == null) return;

        float depth = Mathf.SmoothStep(0f, 1f, position);
        if (movingLabel != null) movingLabel.localPosition = labelRestPosition + labelPressedOffset * depth;

        bool pressed = IsPressed;
        if (itemButton != null)
        {
            if (pressed) lastItemPressedSprite = image.sprite;
            itemButton.SetIconDepth(depth);
        }
        Sprite pressedArtwork = itemButton != null && lastItemPressedSprite != null ? lastItemPressedSprite : button.pressedSprite;
        bool settled = pressed ? position >= 1f : position <= 0f;
        if ((settled && !renderDepthWhenSettled) || transitionMaterial == null || button.idleSprite == null || pressedArtwork == null)
        {
            RestoreStaticMaterial();
            return;
        }

        // The SpriteRenderer's sprite remains the logical state used by ButtonBase.
        if (image.sharedMaterial != transitionMaterial) image.sharedMaterial = transitionMaterial;
        image.GetPropertyBlock(properties);
        properties.SetFloat(UseTransition, 1f);
        properties.SetTexture(IdleTexture, button.idleSprite.texture);
        properties.SetTexture(PressedTexture, pressedArtwork.texture);
        properties.SetFloat(Depth, depth);
        image.SetPropertyBlock(properties);
    }

    private void RestoreStaticMaterial()
    {
        if (image == null || properties == null) return;
        if (image.sharedMaterial != originalMaterial) image.sharedMaterial = originalMaterial;
        if (originalMaterial != transitionMaterial) return;
        image.GetPropertyBlock(properties);
        if (properties.GetFloat(UseTransition) == 0f) return;
        properties.SetFloat(UseTransition, 0f);
        image.SetPropertyBlock(properties);
    }

    private void OnDisable()
    {
        RestoreStaticMaterial();
        if (itemButton != null) itemButton.RestoreIconDepth();
        if (movingLabel != null) movingLabel.localPosition = labelRestPosition;
    }

    public void OnUndoBeforeRestore() { }
    public void OnUndoRestored() => Draw();
}
