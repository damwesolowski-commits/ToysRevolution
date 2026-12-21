using UnityEngine;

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

    [UndoIgnore] private ButtonBase button;
    [UndoIgnore] private SpriteRenderer image;
    [UndoIgnore] private Material originalMaterial;
    [UndoIgnore] private MaterialPropertyBlock properties;
    private float position;

    private void Awake()
    {
        button = GetComponent<ButtonBase>();
        image = GetComponent<SpriteRenderer>();
        originalMaterial = image.sharedMaterial;
        properties = new MaterialPropertyBlock();
    }

    private void Start()
    {
        position = IsPressed ? 1f : 0f;
        Draw();
    }

    private bool IsPressed => button != null && button.pressedSprite != null && image.sprite == button.pressedSprite;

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

        bool pressed = IsPressed;
        bool settled = pressed ? position >= 1f : position <= 0f;
        if (settled || transitionMaterial == null || button.idleSprite == null || button.pressedSprite == null)
        {
            RestoreStaticMaterial();
            return;
        }

        // The SpriteRenderer's sprite remains the logical state used by ButtonBase.
        if (image.sharedMaterial != transitionMaterial) image.sharedMaterial = transitionMaterial;
        image.GetPropertyBlock(properties);
        properties.SetFloat(UseTransition, 1f);
        properties.SetTexture(IdleTexture, button.idleSprite.texture);
        properties.SetTexture(PressedTexture, button.pressedSprite.texture);
        properties.SetFloat(Depth, Mathf.SmoothStep(0f, 1f, position));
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

    private void OnDisable() => RestoreStaticMaterial();

    public void OnUndoBeforeRestore() { }
    public void OnUndoRestored() => Draw();
}
