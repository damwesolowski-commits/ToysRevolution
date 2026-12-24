using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>The collecting hand and pot are authored; the remains come from the actual scene renderer.</summary>
internal sealed class CookCollectVisual : IDisposable
{
    internal const int FrameCount = 90;
    internal const float Duration = FrameCount / 30f;

    [Serializable]
    private sealed class Track
    {
        public Vector2[] hand;
        public Vector2[] pot;
        public int[] pickup;
        public int[] drop;
    }

    // Shared boundaries partition the original sprite without offsetting or scaling it.
    private static readonly Vector2 Junction = new(.50f, .46f);
    private static readonly Vector2[][] Regions =
    {
        new Vector2[] { new(0,0), new(.50f,0), Junction, new(.415f,1), new(0,1) },
        new Vector2[] { Junction, new(.61f,1), new(.415f,1) },
        new Vector2[] { new(.50f,0), new(1,0), new(1,1), new(.61f,1), Junction },
    };
    private static readonly Vector2[] Centers = { new(.403f,.45f), new(.51f,.54f), new(.61f,.43f) };
    private static readonly Dictionary<SpriteRenderer, CookCollectVisual> Owners = new();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset() => Owners.Clear();

    private readonly SpriteRenderer source;
    private readonly SpriteRenderer cook;
    private readonly Vector3 origin;
    private readonly Track track;
    private readonly bool behindCook;
    private readonly SpriteRenderer[] parts = new SpriteRenderer[3];
    private readonly Sprite[] sprites = new Sprite[3];
    private readonly Vector3[] offsets = new Vector3[3];
    private bool ownsSource;
    private bool originalForceOff;

    internal CookCollectVisual(RemainsPickup pickup, SpriteRenderer cook, Vector3 origin, Vector2Int facing)
    {
        source = pickup.GetComponentInChildren<SpriteRenderer>();
        this.cook = cook;
        this.origin = origin;
        int index = ActionMotion55.FacingIndex(facing);
        // In these views the collecting hand and the saucepan are on the far side.
        behindCook = index == 2 || index == 3 || index == 4 || index == 5;
        var resource = Resources.Load<TextAsset>("ActionMotion55/CookCollectTracks/" + ActionMotion55.Directions[index]);
        if (resource != null)
        {
            var value = JsonUtility.FromJson<Track>(resource.text);
            if (value?.hand?.Length == FrameCount && value.pot?.Length == FrameCount &&
                value.pickup?.Length == parts.Length && value.drop?.Length == parts.Length)
                track = value;
        }
    }

    internal void Show(int frame)
    {
        if (track == null || source == null || source.sprite == null || frame < track.pickup[0])
            return;

        if (!ownsSource)
        {
            if (source.forceRenderingOff || Owners.ContainsKey(source))
                return;
            AttachParts();
        }

        for (int i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            int pickup = track.pickup[i];
            int drop = track.drop[i];
            float alpha = 1f - Mathf.Clamp01((frame - drop - 2) / 4f);
            part.enabled = alpha > 0f;
            if (frame <= pickup)
                continue;

            if (cook != null)
            {
                // Join the Cook's SortingGroup after lift-off. Sorting orders from
                // a different group do not compare to the body renderer's order.
                if (part.transform.parent != cook.transform)
                    part.transform.SetParent(cook.transform, true);
                part.sortingLayerID = cook.sortingLayerID;
                part.sortingOrder = cook.sortingOrder + (behindCook ? -1 : 1);
            }
            Vector3 startPivot = source.transform.position;
            Vector3 center;
            if (frame < drop)
            {
                float u = Smooth(Mathf.Clamp01((frame - pickup) / 7f));
                Vector3 capturedOffset = startPivot + offsets[i] - ToWorld(track.hand[pickup]);
                center = ToWorld(track.hand[frame]) + capturedOffset * (1f - u);
            }
            else
            {
                float u = Mathf.Clamp01((frame - drop) / 5f);
                center = Vector3.Lerp(ToWorld(track.hand[drop]), ToWorld(track.pot[frame]), u);
                center.y += .075f * 4f * u * (1f - u);
            }
            part.transform.position = center - offsets[i];
            Color color = source.color;
            color.a *= alpha;
            part.color = color;
        }
    }

    private Vector3 ToWorld(Vector2 trackOffset) => origin + new Vector3(trackOffset.x, trackOffset.y, 0f);

    private static float Smooth(float x) => x * x * (3f - 2f * x);

    private void AttachParts()
    {
        Sprite original = source.sprite;
        Rect frame = original.rect;
        for (int i = 0; i < parts.Length; i++)
        {
            var vertices = new Vector2[Regions[i].Length];
            for (int j = 0; j < vertices.Length; j++)
                vertices[j] = Vector2.Scale(Regions[i][j], frame.size);
            var triangles = new ushort[(vertices.Length - 2) * 3];
            for (int j = 0; j < vertices.Length - 2; j++)
            {
                triangles[j * 3 + 1] = (ushort)(j + 2);
                triangles[j * 3 + 2] = (ushort)(j + 1);
            }

            Sprite piece = Sprite.Create(original.texture, frame, new Vector2(original.pivot.x/frame.width,original.pivot.y/frame.height), original.pixelsPerUnit,
                0, SpriteMeshType.FullRect);
            piece.name = "Cook remains part " + i;
            piece.OverrideGeometry(vertices, triangles);
            sprites[i] = piece;

            var child = new GameObject(piece.name);
            child.layer = source.gameObject.layer;
            child.transform.SetParent(source.transform, false);
            var part = child.AddComponent<SpriteRenderer>();
            part.sprite = piece;
            part.color = source.color;
            part.sharedMaterial = source.sharedMaterial;
            part.sortingLayerID = source.sortingLayerID;
            part.sortingOrder = source.sortingOrder;
            part.flipX = source.flipX;
            part.flipY = source.flipY;
            part.maskInteraction = source.maskInteraction;
            parts[i] = part;

            Vector2 center = (Vector2.Scale(Centers[i],frame.size) - original.pivot) / original.pixelsPerUnit;
            if (source.flipX) center.x = -center.x;
            if (source.flipY) center.y = -center.y;
            offsets[i] = source.transform.TransformVector(center);
        }
        originalForceOff = source.forceRenderingOff;
        source.forceRenderingOff = true;
        Owners.Add(source,this);
        ownsSource = true;
    }

    public void Dispose()
    {
        if (!ownsSource) return;
        ownsSource = false;
        if (source != null)
        {
            source.forceRenderingOff = originalForceOff;
        }
        Owners.Remove(source);
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i] != null)
            {
                parts[i].enabled = false;
                UnityEngine.Object.Destroy(parts[i].gameObject);
            }
            if (sprites[i] != null) UnityEngine.Object.Destroy(sprites[i]);
        }
    }
}
