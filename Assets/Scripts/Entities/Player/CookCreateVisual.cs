using System;
using UnityEngine;

/// <summary>The pour and forming soldier share one render layer, independent of the Cook.</summary>
internal sealed class CookCreateVisual : IDisposable
{
    internal const int FrameCount = 149;
    internal const int CookFrameCount = 113;
    internal const int FirstFormationFrame = 50;
    internal const int FormationFrameCount = FrameCount - FirstFormationFrame;
    internal const float Duration = FrameCount / 30f;

    // The puddle remains at its authored position until it's absorbed. Correct the
    // remaining walking distance progressively, so the last footfall hits the map cell.
    private const int WalkStart = 102;
    private const int Arrived = 134;
    private const int CrossfadeEnds = 144;

    [Serializable]
    private sealed class Layout
    {
        public Vector2 authoredTarget;
    }

    private readonly Vector3 origin;
    private readonly Vector3 target;
    private readonly Vector3 correction;
    private readonly Sprite[] formation;
    private readonly Sprite idle;
    private readonly SpriteRenderer renderLayer;
    private readonly SpriteRenderer nativeIdle;
    private readonly SpriteRenderer nativeShadow;

    internal CookCreateVisual(SpriteRenderer cook, Vector3 origin, Vector3 target, Vector2Int facing)
    {
        this.origin = origin;
        this.target = target;
        string direction = ActionMotion55.Directions[ActionMotion55.FacingIndex(facing)];
        var data = Resources.Load<TextAsset>("ActionMotion55/CookCreateLayout/" + direction);
        if (data == null) return;

        Layout layout = JsonUtility.FromJson<Layout>(data.text);
        if (layout == null) return;
        correction = target - (origin + (Vector3)layout.authoredTarget);
        formation = ActionMotion55.Frames(ActionMotion55.CookCreateFormation, facing);
        idle = UnitMotion55.Frame(null, null, facing, false, 0f, out var shadow);
        if (formation.Length != FormationFrameCount || idle == null) return;

        renderLayer = MakeRenderer("Kucharz - formowanie żołnierza", cook, facing);
        nativeIdle = MakeRenderer("Kucharz - gotowy żołnierz", cook, facing);
        nativeIdle.sprite = idle;
        nativeIdle.transform.position = target;
        if (shadow != null)
        {
            nativeShadow = MakeRenderer("Kucharz - cień żołnierza", cook, facing);
            nativeShadow.sprite = shadow;
            nativeShadow.sortingLayerName = "Shadows";
            nativeShadow.sortingOrder = -1;
            nativeShadow.transform.position = target + Vector3.down * (56f / 198f);
        }
    }

    internal bool IsReady => renderLayer != null && nativeIdle != null;

    private static SpriteRenderer MakeRenderer(string name, SpriteRenderer cook, Vector2Int facing)
    {
        var obj = new GameObject(name);
        var sr = obj.AddComponent<SpriteRenderer>();
        if (cook != null)
        {
            obj.layer = cook.gameObject.layer;
            obj.transform.SetParent(cook.transform, false);
            sr.sharedMaterial = cook.sharedMaterial;
            sr.sortingLayerID = cook.sortingLayerID;
            sr.sortingOrder = cook.sortingOrder + (facing.y > 0 ? -1 : 1);
        }
        sr.enabled = false;
        return sr;
    }

    internal void Show(int frame)
    {
        if (!IsReady || frame < FirstFormationFrame) return;
        float weight = Ease(Mathf.InverseLerp(WalkStart, Arrived, frame));
        float crossfade = Ease(Mathf.InverseLerp(Arrived, CrossfadeEnds, frame));
        renderLayer.transform.position = origin + correction * weight;
        renderLayer.sprite = formation[Mathf.Clamp(frame - FirstFormationFrame, 0, formation.Length - 1)];
        renderLayer.color = new Color(1f, 1f, 1f, 1f - crossfade);
        renderLayer.enabled = crossfade < 1f;
        nativeIdle.transform.position = target;
        nativeIdle.color = new Color(1f, 1f, 1f, crossfade);
        nativeIdle.enabled = crossfade > 0f;
        if (nativeShadow != null)
        {
            nativeShadow.enabled = crossfade > 0f;
            nativeShadow.color = new Color(.065f, .045f, .025f, .94f * crossfade);
        }
    }

    private static float Ease(float t) => t * t * (3f - 2f * t);

    public void Dispose()
    {
        Remove(renderLayer);
        Remove(nativeIdle);
        Remove(nativeShadow);
    }

    private static void Remove(SpriteRenderer renderer)
    {
        if (renderer == null) return;
        renderer.enabled = false;
        UnityEngine.Object.Destroy(renderer.gameObject);
    }
}
