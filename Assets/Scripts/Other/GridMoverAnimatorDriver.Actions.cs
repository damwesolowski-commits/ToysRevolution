using UnityEngine;

public partial class GridMoverAnimatorDriver
{
    [UndoIgnore] private bool itemStrike;
    [UndoIgnore] private string itemStrikeAction;
    internal bool IsPlayingItemUse => itemStrike && strikeFrames != null;
    internal bool BeginItemUse(out float windup)
    {
        windup = 19f / 24f;
        string action = GetComponent<UnitEffects>()?.PendingAnimation;
        if (action == null || body == null || !isActiveAndEnabled) return false;
        bool started = BeginStrike(ActionMotion55.Frames(action, lastNonZeroDir), false, windup, 19);
        itemStrike = started; itemStrikeAction = action;
        return started;
    }
    [UndoIgnore] private int actionFrameIndex = -1;
    internal void PrepareBuilderAction(Vector2Int facing) => PrepareFacingAction(facing);

    internal SpriteRenderer CookCollectRenderer => body;

    internal Vector2Int PrepareCookCollect(Vector2Int facing)
    {
        if (facing == Vector2Int.zero) facing = lastNonZeroDir;
        PrepareFacingAction(facing);
        return facing;
    }

    internal void ShowCookCollectFrame(Vector2Int facing, int frame)
    {
        ShowActionPose(ActionMotion55.CookCollect, facing, 0f);
        actionFrameIndex = frame;
        idleSeconds = 0f;
    }

    internal void EndCookCollect()
    {
        if (actionName != ActionMotion55.CookCollect) return;
        ClearActionPose();
        idleGestures?.Reset();
        idleSeconds = 0f;
    }

    internal void PrepareCookCreate(Vector2Int facing) => PrepareFacingAction(facing);

    internal void ShowCookCreateFrame(Vector2Int facing, int frame)
    {
        ShowActionPose(ActionMotion55.CookCreate, facing, 0f);
        actionFrameIndex = Mathf.Min(frame, CookCreateVisual.CookFrameCount - 1);
        idleSeconds = 0f;
    }

    internal void EndCookCreate()
    {
        if (actionName != ActionMotion55.CookCreate) return;
        ClearActionPose();
        idleGestures?.Reset();
        idleSeconds = 0f;
    }

    private void PrepareFacingAction(Vector2Int facing)
    {
        ClearActionPose();
        ClearWeaponPickup();
        strikeFrames = null;
        idleGestures?.Reset();
        idleSeconds = 0f;
        FaceDirection(facing);
    }
    internal void ShowBuilderWallFrame(Vector2Int facing,int frame)
    {
        ShowActionPose("Builder_Build",facing,0f);
        actionFrameIndex = Mathf.Clamp(frame,0,BuilderWallMotion50.FrameCount-1);
        idleSeconds = 0f;
    }
    internal void EndBuilderWall()
    {
        if (actionName != "Builder_Build") return;
        ClearActionPose();
        idleGestures?.Reset();
        idleSeconds = 0f;
    }
    internal void ShowBuilderTerrainFrame(string action, Vector2Int facing, int frame)
    {
        ShowActionPose(action, facing, 0f);
        actionFrameIndex = frame;
        idleSeconds = 0f;
    }

    internal void EndBuilderTerrain()
    {
        if (!ActionMotion55.IsBuilderTerrainAction(actionName)) return;
        ClearActionPose();
        idleGestures?.Reset();
        idleSeconds = 0f;
    }

    [UndoIgnore] private Sprite[] actionPoses;
    [UndoIgnore] private string actionName;
    [UndoIgnore] private Vector2Int actionFacing;
    [UndoIgnore] private int actionLeaseFrame = -100;
    [UndoIgnore] private float actionProgress;
    [UndoIgnore] private float actionElapsed;
    [UndoIgnore] private float actionDuration;
    [UndoIgnore] private bool actionMayMove;
    [UndoIgnore] private WeaponConfig actionWeapon;

    internal void ShowActionPose(string name, Vector2Int facing, float progress)
    {
        actionFrameIndex = -1;
        if (facing == Vector2Int.zero) facing = lastNonZeroDir;
        if (actionName != name || actionFacing != facing || actionPoses == null)
            actionPoses = ActionMotion55.Frames(name, facing);
        actionName = name; actionFacing = facing; actionProgress = Mathf.Clamp01(progress);
        actionLeaseFrame = Time.frameCount; actionDuration = 0f;
        FaceDirection(facing);
    }
    internal void PlayAction(string name, Vector2Int facing, float duration, bool mayMove)
    {
        ShowActionPose(name, facing, 0f);
        actionDuration = Mathf.Max(.05f,duration); actionElapsed = 0f; actionMayMove = mayMove;
        actionWeapon = inventory != null ? inventory.EquippedWeapon : null;
        idleGestures?.Reset();
    }
    internal void ClearActionPose()
    {
        actionFrameIndex = -1;
        actionPoses = null; actionName = null; actionLeaseFrame = -100; actionDuration = 0f;
    }
    private Sprite ActionPose(bool walking)
    {
        if (actionPoses == null || actionPoses.Length == 0) return null;
        if (actionDuration > 0f)
        {
            if ((!actionMayMove && walking) || (inventory != null && inventory.EquippedWeapon != actionWeapon))
            { ClearActionPose(); return null; }
            if (!GameHistory.IsPaused) actionElapsed += Time.deltaTime;
            actionProgress = Mathf.Clamp01(actionElapsed / actionDuration);
            if (actionElapsed >= actionDuration) { ClearActionPose(); return null; }
        }
        else if (Time.frameCount - actionLeaseFrame > 1 && !GameHistory.IsPaused)
        { ClearActionPose(); return null; }
        int index = actionFrameIndex >= 0 ? actionFrameIndex :
            Mathf.Min(actionPoses.Length - 1,(int)(actionProgress * actionPoses.Length));
        bool wallIdle = actionName == "Builder_Build" &&
            (index < BuilderWallMotion50.IdleLeadFrames || index >= BuilderWallMotion50.FrameCount - BuilderWallMotion50.IdleTailFrames);
        bool terrainIdle = (ActionMotion55.IsBuilderTerrainAction(actionName) ||
            actionName == ActionMotion55.CookCollect || actionName == ActionMotion55.CookCreate) &&
            (index == 0 || index == actionPoses.Length - 1);
        bool mixIdle = actionName == ActionMotion55.CookMix &&
            (index <= 2 || index >= 65);
        if (wallIdle || terrainIdle || mixIdle)
        {
            // Use the actual idle sprite on both bookends, avoiding atlas compression differences.
            var idle = UnitMotion55.WeaponIdleFrames(inventory != null ? inventory.EquippedWeapon : null,actionFacing);
            if (idle.Length != 0) return idle[0];
        }
        return actionPoses[index];
    }
}
