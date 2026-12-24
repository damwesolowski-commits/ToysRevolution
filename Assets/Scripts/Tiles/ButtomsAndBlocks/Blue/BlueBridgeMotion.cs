using UnityEngine;

/// <summary>
/// Ruch mostu niebieskiego (prośba Damiana z 22.12.2026): na wodzie zanurza się i wynurza jak most cykliczny – pod wodą
/// zostaje widoczny, trochę mniejszy i ciemniejszy – a nad przepaścią rozchyla się na boki. To tylko obraz: o tym, czy
/// po moście da się przejść, decyduje ColorBlock (od razu po wciśnięciu przycisku). Klatka 0 = most wysunięty, ostatnia = schowany.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(BlueBlock), typeof(SpriteRenderer))]
public sealed class BlueBridgeMotion : MonoBehaviour, IUndoAware
{
    [SerializeField, UndoIgnore] private Sprite[] submersionFrames;
    [SerializeField, UndoIgnore] private Sprite[] emergenceFrames;
    [SerializeField, UndoIgnore] private Sprite[] chasmFrames;
    [SerializeField, Min(.01f)] private float submersionSeconds = .36f;
    [SerializeField, Min(.01f)] private float emergenceSeconds = .38f;

    // 0 = wysunięty, 1 = schowany; w polu, żeby „Cofnij” i zapis gry mogły wznowić przerwany ruch
    private float position;
    private bool initialized;
    [UndoIgnore] private BlueBlock block;
    [UndoIgnore] private SpriteRenderer image;

    private void Start()
    {
        Prepare();
        Draw();
    }

    private void Prepare()
    {
        if (block == null) block = GetComponent<BlueBlock>();
        if (image == null) image = GetComponent<SpriteRenderer>();
        if (initialized) return;
        position = block.IsExtended ? 0f : 1f;
        initialized = true;
    }

    private void LateUpdate()
    {
        Prepare();
        if (!GameHistory.IsPaused)
        {
            float target = block.IsExtended ? 0f : 1f;
            float seconds = block.IsExtended ? emergenceSeconds : submersionSeconds;
            position = Mathf.MoveTowards(position, target, Time.deltaTime / Mathf.Max(.01f, seconds));
        }
        Draw();
    }

    private void Draw()
    {
        if (position <= 0f)
        {
            Show(block.extendedSprite);
            return;
        }

        var map = TileLogicManager.Instance;
        bool chasm = chasmFrames != null && chasmFrames.Length > 0 && map != null && map.IsChasmAt(transform.position);
        Sprite[] frames = chasm ? chasmFrames : block.IsExtended ? emergenceFrames : submersionFrames;
        if (frames == null || frames.Length == 0) Show(block.IsExtended ? block.extendedSprite : block.hiddenSprite);
        else Show(frames[Mathf.Clamp(Mathf.RoundToInt(position * (frames.Length - 1)), 0, frames.Length - 1)]);
    }

    private void Show(Sprite sprite)
    {
        if (image.sprite != sprite) image.sprite = sprite;
    }

    public void OnUndoBeforeRestore() { }

    public void OnUndoRestored()
    {
        Prepare();
        Draw();
    }
}
