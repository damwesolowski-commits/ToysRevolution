using System.Collections;
using UnityEngine;
using UnityEngine.Tilemaps;

public partial class BuilderBuilder
{
    // Plain state fields participate in GameHistory; coroutine/renderer state is rebuilt after restore.
    private bool wallJobActive;
    private bool wallPlaced;
    private bool wallOwnsCommandLock;
    private bool wallPreviousCommandLock;
    private float wallElapsed;
    private float wallWorkSeconds;
    private Vector2Int wallFacing;
    private Vector3 wallAnchor;
    [UndoIgnore] private GridMoverAnimatorDriver wallDriver;

    public bool IsAnimatingWall => wallJobActive;
    public bool IsRecoveringWall => wallJobActive && wallPlaced;

    private bool WallActorValid()
    {
        var effects = GetComponent<UnitEffects>();
        return isActiveAndEnabled && !IsUnitDead() && gridMover != null && gridMover.enabled &&
            !gridMover.IsMoving() && !gridMover.IsInForcedMotion &&
            (transform.position - wallAnchor).sqrMagnitude < .0001f &&
            (effects == null || !effects.IsAsleep) &&
            inventory != null && inventory.TryGetWeaponAbility<BuilderAbility>(out _);
    }

    private void AcquireWallPresentation()
    {
        if (gridMover != null)
        {
            if (!wallOwnsCommandLock)
            {
                wallPreviousCommandLock = gridMover.CommandsLocked;
                wallOwnsCommandLock = true;
            }
            gridMover.CommandsLocked = true;
        }
        if (wallDriver == null) wallDriver = GetComponent<GridMoverAnimatorDriver>();
    }

    private void ReleaseWallPresentation()
    {
        if (wallDriver == null) wallDriver = GetComponent<GridMoverAnimatorDriver>();
        wallDriver?.EndBuilderWall();
        if (wallOwnsCommandLock && gridMover != null)
        {
            var tnt = GetComponent<TntCarrier>();
            if (tnt == null || !tnt.IsCommitted)
                gridMover.CommandsLocked = wallPreviousCommandLock;
        }
        wallOwnsCommandLock = false;
    }

    private void ResetWallJob()
    {
        ReleaseWallPresentation();
        wallJobActive = false;
        wallPlaced = false;
        finishing = false;
    }

    private void OnDisable()
    {
        GetComponent<GridMoverAnimatorDriver>()?.EndBuilderTerrain();
        StopAllCoroutines();
        routine = null;
        undoActive = false;
        ResetWallJob();
    }

    private IEnumerator BuildWallRoutine(Vector3Int cell, BuilderAbility ability, bool resume)
    {
        var tl = TileLogicManager.Instance;
        if (!resume)
        {
            wallFacing = WeaponAttacks.Dir8(tl.groundTilemap.GetCellCenterWorld(cell) - transform.position);
            if (BuilderWallMotion50.Frames(wallFacing).Length != BuilderWallMotion50.FrameCount)
                yield break;
            wallElapsed = 0f;
            wallWorkSeconds = Mathf.Max(.1f, ability.secondsPerBuild);
            wallPlaced = false;
            wallAnchor = transform.position;
            wallJobActive = true;
        }
        AcquireWallPresentation();
        try
        {
            if (!resume)
            {
                // Let the existing eight-direction turn settle into the exact starting idle.
                wallDriver?.PrepareBuilderAction(wallFacing);
                float settle = 0f;
                while (settle < .2f)
                {
                    if (!WallActorValid() || !StillValid(tl,cell)) yield break;
                    if (!GameHistory.IsPaused) settle += Time.deltaTime;
                    yield return null;
                }
            }
            float end = wallWorkSeconds + BuilderWallMotion50.RecoverySeconds;
            while (wallElapsed < end)
            {
                if (!WallActorValid()) yield break;
                if (!wallPlaced)
                {
                    if (IsHoleAt(cell) || IsBridgeRebuild(cell) || !StillValid(tl,cell,out ability)) yield break;
                    if (wallElapsed >= wallWorkSeconds && !GameHistory.IsPaused)
                    {
                        // Commit exactly at the authored wall event; the standing/recovery segment follows.
                        tl.obstaclesHardTilemap.SetTile(cell,ability.wallTile);
                        wallPlaced = true;
                        finishing = true;
                        var collider = tl.obstaclesHardTilemap.GetComponent<TilemapCollider2D>();
                        if (collider != null) collider.ProcessTilemapChanges();
                        Physics2D.SyncTransforms();
                        GraphCellUpdater.OnCellChanged(tl,cell);
                        if (melee != null) melee.StartActionCooldown();
                    }
                }
                int frame = BuilderWallMotion50.FrameAt(wallElapsed,wallWorkSeconds);
                if (!wallPlaced) frame = Mathf.Min(frame,BuilderWallMotion50.WallFrame-1);
                wallDriver?.ShowBuilderWallFrame(wallFacing,frame);
                if (!GameHistory.IsPaused) wallElapsed += Time.deltaTime;
                yield return null;
            }
            wallDriver?.ShowBuilderWallFrame(wallFacing,BuilderWallMotion50.FrameCount-1);
        }
        finally
        {
            ResetWallJob();
        }
    }
}
