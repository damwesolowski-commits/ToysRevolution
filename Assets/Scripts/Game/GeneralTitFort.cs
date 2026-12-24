using System;
using UnityEngine;

/// <summary>Jedna baza 3×3. Kierunek wskazuje wejście i stanowisko odbioru przed stołem.</summary>
public sealed class GeneralTitFort : MonoBehaviour
{
    public enum Facing { North, South, East, West }

    [Serializable]
    public sealed class View
    {
        public Sprite fort, counter, tit, flag;
        public Sprite leftDecorations, rightDecorations;
        public Vector2 titPosition, flagPosition, flagScale, counterPosition;
        public Vector2 leftDecorationsPosition, rightDecorationsPosition;
        public float titScale;
        public RuntimeAnimatorController flagAnimator;
    }

    public Facing direction = Facing.South;
    public bool blocksUnits = true;
    [Tooltip("Lewa strona patrząc od wejścia do środka fortu.")]
    public bool showLeftDecorations = true;
    [Tooltip("Prawa strona patrząc od wejścia do środka fortu.")]
    public bool showRightDecorations = true;
    [SerializeField] private View[] views;
    [SerializeField] private SpriteRenderer fort, counter, tit, flag;
    [SerializeField] private SpriteRenderer leftDecorations, rightDecorations;
    [SerializeField] private Animator titAnimator, flagAnimator;

    public static Facing ReadFacing(StageObject o, Facing fallback = Facing.South)
    {
        string value = o.FindProp(nameof(GeneralTitFort), nameof(direction))?.value as string;
        return Enum.TryParse(value, out Facing facing) && Enum.IsDefined(typeof(Facing), facing) ? facing : fallback;
    }

    public static bool ReadBlocksUnits(StageObject o, bool fallback = true)
    {
        return o.FindProp(nameof(GeneralTitFort), nameof(blocksUnits))?.value is bool blocks ? blocks : fallback;
    }

    public static Vector2Int Entrance(Facing facing) => facing switch
    {
        Facing.North => Vector2Int.up,
        Facing.East => Vector2Int.right,
        Facing.West => Vector2Int.left,
        _ => Vector2Int.down
    };

    public static bool Blocks(Vector2Int offset, Facing facing)
    {
        return Mathf.Abs(offset.x) <= 1 && Mathf.Abs(offset.y) <= 1
            && offset != Entrance(facing);
    }

    public bool CanReceiveFrom(Transform carrier)
    {
        var tilemap = TileLogicManager.Instance?.GameplayTilemap;
        if (tilemap == null) return false;
        var offset = tilemap.WorldToCell(carrier.position) - tilemap.WorldToCell(transform.position);
        return (Vector2Int)offset == Entrance(direction);
    }

    public void ApplyView()
    {
        var view = views[(int)direction];
        fort.sprite = view.fort;
        if (leftDecorations != null)
        {
            leftDecorations.sprite = view.leftDecorations;
            leftDecorations.transform.localPosition = view.leftDecorationsPosition;
            leftDecorations.enabled = showLeftDecorations;
        }
        if (rightDecorations != null)
        {
            rightDecorations.sprite = view.rightDecorations;
            rightDecorations.transform.localPosition = view.rightDecorationsPosition;
            rightDecorations.enabled = showRightDecorations;
        }
        counter.sprite = view.counter;
        counter.transform.localPosition = view.counterPosition;

        tit.sprite = view.tit;
        tit.transform.localPosition = view.titPosition;
        tit.transform.localScale = new Vector3(view.titScale, view.titScale, 1f);

        flag.sprite = view.flag;
        flag.transform.localPosition = view.flagPosition;
        flag.transform.localScale = new Vector3(view.flagScale.x, view.flagScale.y, 1f);
    }

    internal SpriteRenderer TitRenderer => tit;
    internal SpriteRenderer FortRenderer => fort;
    internal Animator TitAnimator => titAnimator;

    private void Awake()
    {
        if (GetComponent<GeneralTitMapDelivery>() == null)
            gameObject.AddComponent<GeneralTitMapDelivery>();
        ApplyView();
        flagAnimator.runtimeAnimatorController = views[(int)direction].flagAnimator;
    }

    private void Start()
    {
        titAnimator.Play(direction.ToString(), 0, 0f);
    }
}
