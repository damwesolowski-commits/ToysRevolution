using System;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Przekazanie mapy przy stole. Zaliczenie następuje dopiero po odłożeniu mapy.</summary>
[RequireComponent(typeof(GeneralTitFort))]
public sealed class GeneralTitMapDelivery : MonoBehaviour, IUndoAware
{
    private const float FramesPerSecond = 12f;
    private const float DepositTime = 33f / FramesPerSecond;
    private const float FinishTime = 55f / FramesPerSecond;

    private QuestCarrier carrier;
    private QuestPickupBase item;
    private float elapsed = -1f;
    private bool committed;
    private bool mapOnTable;
    private bool ownedCommandLock;
    private Vector3 titOrigin;

    [UndoIgnore] private GeneralTitFort fort;
    [UndoIgnore] private GridMover mover;
    [UndoIgnore] private GridMoverAnimatorDriver playerAnimation;
    [UndoIgnore] private Sprite[] titFrames;
    [UndoIgnore] private Sprite[] playerFrames;
    [UndoIgnore] private SpriteRenderer paper;
    [UndoIgnore] private SpriteRenderer northCounter;
    [UndoIgnore] private bool presentationActive;

    public bool IsBusy => carrier != null;
    public bool IsHolding(QuestCarrier candidate) => carrier == candidate && !committed;

    private void Awake() => fort = GetComponent<GeneralTitFort>();

    public bool TryBegin(QuestCarrier candidate)
    {
        if (IsBusy) return true;
        if (candidate == null || !candidate.CompareTag("Player") || candidate.Held == null) return false;
        var candidateMover = candidate.GetComponent<GridMover>();
        var driver = candidate.GetComponent<GridMoverAnimatorDriver>();
        if (candidateMover == null || driver == null) return false;
        if (candidateMover.CommandsLocked || candidateMover.IsInForcedMotion) return true;

        string direction = DirectionName;
        var giving = LoadFrames("Player_Gives_" + direction);
        var receiving = LoadFrames("Tit_Receives_" + direction);
        if (giving.Length != 4 || receiving.Length != 4) return false;

        carrier = candidate;
        item = candidate.Held;
        mover = candidateMover;
        playerAnimation = driver;
        playerFrames = giving;
        titFrames = receiving;
        elapsed = -1f;
        committed = false;
        ownedCommandLock = false;
        candidate.SetMapDelivery(this);
        UnitVoice.MapPieceDelivered(candidate);
        mover.StopMoving();
        return true;
    }

    private string DirectionName => fort.direction switch
    {
        GeneralTitFort.Facing.North => "N",
        GeneralTitFort.Facing.East => "E",
        GeneralTitFort.Facing.West => "W",
        _ => "S"
    };

    private static Sprite[] LoadFrames(string name)
    {
        var frames = Resources.LoadAll<Sprite>("GeneralTitHandover/" + name);
        Array.Sort(frames, (a, b) => string.CompareOrdinal(a.name, b.name));
        return frames;
    }

    private void Update()
    {
        if (carrier == null) return;
        if (!carrier.IsAlive || (!committed && carrier.Held != item))
        {
            Cancel();
            return;
        }
        if (GameHistory.IsPaused || GameHistory.IsRestoring) return;

        if (elapsed < 0f)
        {
            if (mover.IsMoving() || playerAnimation.IsPlayingPickup) return;
            if (mover.IsInForcedMotion || !fort.CanReceiveFrom(carrier.transform))
            {
                Cancel();
                return;
            }
            elapsed = 0f;
            ownedCommandLock = !mover.CommandsLocked;
            mover.CommandsLocked = true;
            carrier.GetComponent<PlayerMeleeAttack>()?.StopCombat();
            titOrigin = fort.TitRenderer.transform.localPosition;
            StartPresentation();
        }

        if (!committed && !playerAnimation.IsPlayingMapHandover)
        {
            Cancel();
            return;
        }
        elapsed += Time.deltaTime;
        if (!committed && elapsed >= DepositTime)
        {
            committed = true;
            mapOnTable = true;
            DrawPresentation();
            playerAnimation.EndMapHandover();
            carrier.CompleteMapDelivery(transform);
        }
        if (elapsed >= FinishTime) Finish();
    }

    private void LateUpdate()
    {
        if (presentationActive && carrier != null) DrawPresentation();
        else if (mapOnTable) DrawTableMap();
    }

    private void StartPresentation()
    {
        fort.TitAnimator.enabled = false;
        presentationActive = true;
        if (!committed)
            playerAnimation.PlayMapHandover(playerFrames, -GeneralTitFort.Entrance(fort.direction), Mathf.Max(0f, elapsed), PlayerApproachOffset);
        EnsurePaper();
        if (fort.direction == GeneralTitFort.Facing.North && northCounter == null)
        {
            northCounter = MakeOverlay("HandoverCounter", Resources.Load<Sprite>("GeneralTitHandover/Counter_N"));
            northCounter.transform.localPosition = ArtPoint(new Vector2(628, 564.5f));
        }
    }

    private SpriteRenderer MakeOverlay(string name, Sprite sprite)
    {
        var renderer = ProtoFx.Make(name, sprite, Vector3.zero, Vector3.one, Color.white, 20, "Units", transform);
        renderer.gameObject.layer = gameObject.layer;
        GameHistory.RegisterFx(renderer.gameObject);
        return renderer;
    }

    private void EnsurePaper()
    {
        if (paper == null) paper = MakeOverlay("DeliveredMapPiece", Resources.Load<Sprite>("GeneralTitHandover/MapPiece"));
    }

    private Vector3 ArtPoint(Vector2 pixel)
    {
        var sprite = fort.FortRenderer.sprite;
        return fort.FortRenderer.transform.localPosition +
            new Vector3((pixel.x - sprite.pivot.x) / sprite.pixelsPerUnit,
                (sprite.rect.height - pixel.y - sprite.pivot.y) / sprite.pixelsPerUnit, 0f);
    }

    private static float Ease(float t) => Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t));

    private Vector2 TablePoint => fort.direction switch
    {
        GeneralTitFort.Facing.North => new Vector2(733, 524),
        GeneralTitFort.Facing.East => new Vector2(628, 691),
        GeneralTitFort.Facing.West => new Vector2(594, 709),
        _ => new Vector2(752, 652)
    };

    private Vector2 PlayerApproachOffset => fort.direction switch
    {
        GeneralTitFort.Facing.North => new Vector2(0f, -.09136f),
        GeneralTitFort.Facing.East => new Vector2(-.3948f, .2505f),
        GeneralTitFort.Facing.West => new Vector2(.41088f, .22293f),
        _ => new Vector2(-.0085f, .50752f)
    };

    private Vector2 TitPoint => fort.direction switch
    {
        GeneralTitFort.Facing.North => new Vector2(626, 886),
        GeneralTitFort.Facing.East => new Vector2(435, 730),
        GeneralTitFort.Facing.West => new Vector2(814, 742),
        _ => new Vector2(622, 653)
    };

    private Vector2 CarryPoint => fort.direction switch
    {
        GeneralTitFort.Facing.North => new Vector2(626, 434),
        GeneralTitFort.Facing.East => new Vector2(751, 721),
        GeneralTitFort.Facing.West => new Vector2(509, 726),
        _ => new Vector2(623, 710)
    };

    private Vector2 ExchangePoint => fort.direction switch
    {
        GeneralTitFort.Facing.North => new Vector2(627, 514),
        GeneralTitFort.Facing.East => new Vector2(653, 709),
        GeneralTitFort.Facing.West => new Vector2(613, 722),
        _ => new Vector2(624, 641)
    };

    private Vector2 ReceivePoint => fort.direction switch
    {
        GeneralTitFort.Facing.North => new Vector2(627, 572),
        GeneralTitFort.Facing.East => new Vector2(574, 707),
        GeneralTitFort.Facing.West => new Vector2(687, 718),
        _ => new Vector2(622, 605)
    };

    private void DrawPresentation()
    {
        float frame = elapsed * FramesPerSecond;
        int pose = frame < 7 ? 0 : frame < 16 ? 1 : frame < 25 ? 2 : frame < 35 ? 3 : 0;
        fort.TitRenderer.sprite = titFrames[pose];
        float lean = 16 * Ease((frame - 7) / 6) - 14 * Ease((frame - 15) / 6)
            + 13 * Ease((frame - 24) / 5) - 15 * Ease((frame - 33) / 5);
        float factor = fort.direction == GeneralTitFort.Facing.South ? 1f : 2.1f;
        var towardTable = (Vector3)(Vector2)GeneralTitFort.Entrance(fort.direction);
        Vector3 standing = Vector3.Lerp(titOrigin, ArtPoint(TitPoint), Ease(frame / 6f));
        fort.TitRenderer.transform.localPosition = standing + towardTable * (lean * factor / 362.66666f);

        EnsurePaper();
        Vector3 start = transform.TransformPoint(ArtPoint(CarryPoint));
        Vector3 middle = transform.TransformPoint(ArtPoint(ExchangePoint));
        Vector3 held = transform.TransformPoint(ArtPoint(ReceivePoint));
        Vector3 table = transform.TransformPoint(ArtPoint(TablePoint));
        paper.transform.position = frame < 6 ? start :
            frame < 16 ? Vector3.Lerp(start, middle, Ease((frame - 6) / 8)) :
            frame < 25 ? Vector3.Lerp(middle, held, Ease((frame - 16) / 5)) :
            Vector3.Lerp(held, table, Ease((frame - 25) / 8));
        SetPaperAppearance(Ease((frame - 26) / 7));
        if (northCounter != null)
        {
            var group = carrier.GetComponent<SortingGroup>();
            northCounter.sortingOrder = Mathf.Max(0, group != null ? group.sortingOrder + 1 : 0);
        }
    }

    private void SetPaperAppearance(float landed)
    {
        float angle = fort.direction switch
        {
            GeneralTitFort.Facing.North => 180f,
            GeneralTitFort.Facing.East => 90f,
            GeneralTitFort.Facing.West => -90f,
            _ => 0f
        };
        paper.transform.localRotation = Quaternion.Euler(0f, 0f, angle + 8f * (1f - landed));
        float scale = Mathf.Lerp(115f, 109f, landed) / 362.66666f;
        paper.transform.localScale = new Vector3(scale, scale * Mathf.Lerp(.88f, 1f, landed), 1f);
        paper.sortingOrder = Mathf.Max(fort.TitRenderer.sortingOrder + 10, 20);
    }

    private void DrawTableMap()
    {
        EnsurePaper();
        paper.transform.localPosition = ArtPoint(TablePoint);
        SetPaperAppearance(1f);
    }

    private void ReleasePresentation()
    {
        if (playerAnimation != null) playerAnimation.EndMapHandover();
        if (fort != null && presentationActive)
        {
            fort.TitRenderer.transform.localPosition = titOrigin;
            fort.TitAnimator.enabled = true;
            fort.TitAnimator.Play(fort.direction.ToString(), 0, 0f);
        }
        presentationActive = false;
        if (northCounter != null) Destroy(northCounter.gameObject);
        northCounter = null;
    }

    private void Finish()
    {
        ReleasePresentation();
        if (mover != null && ownedCommandLock) mover.CommandsLocked = false;
        if (carrier != null) carrier.SetMapDelivery(null);
        carrier = null;
        item = null;
        mover = null;
        playerAnimation = null;
        ownedCommandLock = false;
        DrawTableMap();
    }

    public void Cancel()
    {
        ReleasePresentation();
        if (mover != null && ownedCommandLock) mover.CommandsLocked = false;
        if (carrier != null) carrier.SetMapDelivery(null);
        carrier = null;
        item = null;
        mover = null;
        playerAnimation = null;
        ownedCommandLock = false;
        if (!mapOnTable && paper != null) Destroy(paper.gameObject);
    }

    private void OnDisable()
    {
        Cancel();
        if (paper != null) Destroy(paper.gameObject);
        paper = null;
    }

    public void OnUndoBeforeRestore()
    {
        ReleasePresentation();
        if (mover != null && ownedCommandLock) mover.CommandsLocked = false;
        if (paper != null) Destroy(paper.gameObject);
        paper = null;
    }

    public void OnUndoRestored()
    {
        if (carrier == null)
        {
            if (mapOnTable) DrawTableMap();
            return;
        }
        mover = carrier.GetComponent<GridMover>();
        playerAnimation = carrier.GetComponent<GridMoverAnimatorDriver>();
        titFrames = LoadFrames("Tit_Receives_" + DirectionName);
        playerFrames = LoadFrames("Player_Gives_" + DirectionName);
        carrier.SetMapDelivery(this);
        if (elapsed >= 0f)
        {
            mover.CommandsLocked = true;
            StartPresentation();
        }
    }
}
