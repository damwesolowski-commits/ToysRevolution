using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public enum BallEnd { None, Crushed, FallInHole, Drown }

public static class BallFx
{
    private const float StoneRadius = 338f / 1024f;
    private const int CircleSides = 48;
    private static readonly int StoneRotation = Shader.PropertyToID("_StoneRotation");
    private static readonly int FxColor = Shader.PropertyToID("_StoneFxColor");
    private static readonly int WaterPlane = Shader.PropertyToID("_StoneWaterPlane");
    private static readonly int WaterTint = Shader.PropertyToID("_StoneWaterTint");
    private static readonly int SplashProgress = Shader.PropertyToID("_SplashProgress");
    private static readonly int SplashColor = Shader.PropertyToID("_SplashColor");
    private static readonly int FoamColor = Shader.PropertyToID("_FoamColor");

    private static readonly float[] FractureAngles = { 0.30f, 2.63f, 4.89f };
    private static readonly Vector2 FractureJunction = new(-0.025f, 0.014f);
    private static readonly float[,] FractureOffsets =
    {
        { 0.016f, -0.019f, 0.014f, -0.009f },
        { -0.011f, 0.021f, -0.015f, 0.009f },
        { 0.018f, -0.010f, 0.014f, -0.009f }
    };
    private static readonly float[] FracturePositions = { 0.20f, 0.43f, 0.64f, 0.82f };

    private static readonly Dictionary<Sprite, Sprite[]> Fragments = new();
    private static Material splashMaterial;

    private struct Shard
    {
        public SpriteRenderer Renderer;
        public Vector2 Center;
        public Vector2 Velocity;
        public float Lift;
        public float Spin;
    }

    public static void Play(RollingBall ball, BallEnd end, Vector3 target, Vector2 direction, bool winterWater = false)
    {
        if (ball == null || end == BallEnd.None) return;
        var source = ball.GetComponentInChildren<SpriteRenderer>();
        if (source == null || source.sprite == null) return;

        var root = new GameObject($"BallDeathVisual_{end}");
        root.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);
        root.transform.localScale = source.transform.lossyScale;
        GameHistory.RegisterFx(root);

        var body = root.AddComponent<SpriteRenderer>();
        body.sprite = source.sprite;
        body.sharedMaterial = source.sharedMaterial;
        body.color = source.color;
        body.sortingLayerID = source.sortingLayerID;
        body.sortingOrder = source.sortingOrder;

        var properties = new MaterialPropertyBlock();
        source.GetPropertyBlock(properties);
        Vector4 stoneRotation = properties.GetVector(StoneRotation);
        var rotation = stoneRotation.sqrMagnitude > 0f
            ? new Quaternion(stoneRotation.x, stoneRotation.y, stoneRotation.z, stoneRotation.w)
            : Quaternion.identity;
        body.SetPropertyBlock(properties);

        ProtoFx.Host.StartCoroutine(Run(root, body, properties, rotation, end, target, direction, winterWater));
    }

    private static IEnumerator Run(GameObject root, SpriteRenderer body, MaterialPropertyBlock properties,
        Quaternion rotation, BallEnd end, Vector3 target, Vector2 direction, bool winterWater)
    {
        Vector3 from = root.transform.position;
        target.z = from.z;
        Vector2 travel = target - from;
        float distance = travel.magnitude;
        if (distance > 0.001f)
        {
            Vector2 heading = travel / distance;
            Vector3 axis = new Vector3(heading.y, -heading.x, 0f);
            float radius = StoneRadius * Mathf.Max(0.01f, root.transform.lossyScale.x);
            float duration = Mathf.Clamp(distance * 0.29f, 0.07f, 0.28f);
            for (float elapsed = 0f; elapsed < duration && root != null;)
            {
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / duration);
                root.transform.position = Vector3.Lerp(from, target, t);
                SetRotation(body, properties, rotation * Quaternion.AngleAxis(distance * t / radius * Mathf.Rad2Deg, axis));
                yield return null;
            }
            rotation *= Quaternion.AngleAxis(distance / radius * Mathf.Rad2Deg, axis);
        }
        if (root == null) yield break;

        if (end == BallEnd.Crushed)
            yield return Break(root, body, properties, direction);
        else if (end == BallEnd.FallInHole)
            yield return Fall(root, body, properties, rotation, direction);
        else if (end == BallEnd.Drown)
            yield return Sink(root, body, properties, rotation, winterWater);

        if (root != null) Object.Destroy(root);
    }

    private static IEnumerator Break(GameObject root, SpriteRenderer body, MaterialPropertyBlock properties, Vector2 direction)
    {
        if (!Fragments.TryGetValue(body.sprite, out Sprite[] fragments))
        {
            fragments = BuildFragments(body.sprite);
            Fragments.Add(body.sprite, fragments);
        }
        var shards = new Shard[fragments.Length];
        Vector2 rebound = -direction.normalized;
        var shardProperties = new MaterialPropertyBlock();
        body.GetPropertyBlock(shardProperties);
        for (int i = 0; i < shards.Length; i++)
        {
            Vector2 center = FragmentPivot(i);
            Vector2 away = center.normalized;
            float variation = i / (float)(shards.Length - 1);
            var piece = ProtoFx.Make("Ball stone fragment", fragments[i], center, Vector3.one,
                body.color, body.sortingOrder + 1, parent: root.transform);
            piece.sharedMaterial = body.sharedMaterial;
            piece.sortingLayerID = body.sortingLayerID;
            piece.SetPropertyBlock(shardProperties);
            shards[i] = new Shard
            {
                Renderer = piece, Center = center,
                Velocity = away * (0.078f + 0.045f * variation) + rebound * 0.047f,
                Lift = 0.010f + variation * 0.015f,
                Spin = (i % 2 == 0 ? 1f : -1f) * (8f + 10f * variation)
            };
        }

        const float crackTime = 0.14f;
        const float duration = 0.88f;
        for (float elapsed = 0f; elapsed <= duration && root != null; elapsed += Time.deltaTime)
        {
            float crack = Smooth(0f, crackTime, elapsed);
            float settle = Smooth(0.055f, 0.46f, elapsed);
            float opacity = 1f - Smooth(0.28f, duration, elapsed);
            body.enabled = elapsed < crackTime;
            if (body.enabled)
            {
                properties.SetColor(FxColor, new Color(0.23f, 0.20f, 0.19f, 1f - crack));
                body.SetPropertyBlock(properties);
            }

            foreach (Shard shard in shards)
            {
                Transform piece = shard.Renderer.transform;
                float lift = Mathf.Sin(settle * Mathf.PI) * shard.Lift;
                piece.localPosition = shard.Center + shard.Center.normalized * (0.014f * crack)
                    + shard.Velocity * settle + Vector2.up * lift;
                piece.localRotation = Quaternion.Euler(0f, 0f, shard.Spin * settle);
                Color tint = body.color;
                tint.a *= opacity;
                shard.Renderer.color = tint;
            }
            yield return null;
        }
    }

    private static IEnumerator Fall(GameObject root, SpriteRenderer body, MaterialPropertyBlock properties,
        Quaternion rotation, Vector2 direction)
    {
        Vector3 axis = new Vector3(direction.y, -direction.x, 0f).normalized;
        yield return PitFallFx.Animate(root.transform, direction, (depth, tint) =>
        {
            properties.SetColor(FxColor, tint);
            SetRotation(body, properties, rotation * Quaternion.AngleAxis(95f * depth, axis));
        });
    }

    private static IEnumerator Sink(GameObject root, SpriteRenderer body, MaterialPropertyBlock properties,
        Quaternion rotation, bool winter)
    {
        Vector3 center = root.transform.position;
        Vector3 scale = root.transform.localScale;
        splashMaterial ??= Resources.Load<Material>("BallWaterSplash");
        var splash = ProtoFx.Make("Ball water splash", ProtoFx.Square, Vector3.zero, new Vector3(1.67f, 1.67f, 1f),
            Color.white, body.sortingOrder + 1, parent: root.transform);
        // Keep the water surface in world space while the body sinks.
        splash.transform.SetParent(root.transform.parent, true);
        GameHistory.RegisterFx(splash.gameObject);
        splash.transform.position = center + new Vector3(0f, -0.064f, 0f);
        splash.sortingLayerID = body.sortingLayerID;
        var splashProperties = new MaterialPropertyBlock();
        splashProperties.SetColor(SplashColor, winter ? new Color(0.37f, 0.68f, 0.90f) : new Color(0.35f, 0.73f, 0.82f));
        splashProperties.SetColor(FoamColor, winter ? new Color(0.79f, 0.92f, 1f) : new Color(0.86f, 0.97f, 0.99f));
        splash.sharedMaterial = splashMaterial != null ? splashMaterial : body.sharedMaterial;
        splash.enabled = splashMaterial != null;
        Color water = winter ? new Color(0.21f, 0.41f, 0.63f) : new Color(0.19f, 0.49f, 0.59f);
        properties.SetColor(WaterTint, water);

        const float duration = 1.08f;
        const float hiddenAt = 0.65f;
        for (float elapsed = 0f; elapsed < duration && root != null; elapsed += Time.deltaTime)
        {
            float t = elapsed / duration;
            body.enabled = t < hiddenAt;
            if (body.enabled)
            {
                float depth = Smooth(0.035f, hiddenAt, t);
                root.transform.position = center + Vector3.down * (0.34f * scale.y * depth);
                root.transform.localScale = scale * Mathf.Lerp(1f, 0.72f, depth);
                SetRotation(body, properties, rotation * Quaternion.AngleAxis(62f * depth, Vector3.right));

                float waterLine = center.y + scale.y * Mathf.Lerp(-0.23f, 0.045f, depth);
                float underwaterOpacity = 0.58f * (1f - Smooth(0.18f, hiddenAt, t));
                properties.SetVector(WaterPlane, new Vector4(waterLine, Smooth(0.015f, 0.17f, t), underwaterOpacity, 0f));
                body.SetPropertyBlock(properties);
            }
            if (splash != null)
            {
                splashProperties.SetFloat(SplashProgress, t);
                splash.SetPropertyBlock(splashProperties);
            }
            yield return null;
        }
        if (splash != null) Object.Destroy(splash.gameObject);
    }

    private static void SetRotation(SpriteRenderer renderer, MaterialPropertyBlock properties, Quaternion rotation)
    {
        properties.SetVector(StoneRotation, new Vector4(rotation.x, rotation.y, rotation.z, rotation.w));
        renderer.SetPropertyBlock(properties);
    }

    private static float Smooth(float start, float end, float value)
    {
        return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(start, end, value));
    }

    // The three pieces meet along the same irregular seams, even while the texture is rotating.
    private static Sprite[] BuildFragments(Sprite source)
    {
        const float edgeRadius = StoneRadius + 0.0025f;
        var seams = new Vector2[FractureAngles.Length][];
        for (int i = 0; i < seams.Length; i++)
        {
            Vector2 outside = Radial(FractureAngles[i], edgeRadius);
            Vector2 axis = (outside - FractureJunction).normalized;
            Vector2 tangent = new(-axis.y, axis.x);
            seams[i] = new Vector2[FracturePositions.Length + 2];
            seams[i][0] = FractureJunction;
            seams[i][seams[i].Length - 1] = outside;
            for (int j = 0; j < FracturePositions.Length; j++)
                seams[i][j + 1] = Vector2.Lerp(FractureJunction, outside, FracturePositions[j])
                    + tangent * FractureOffsets[i, j];
        }

        Rect spriteRect = source.rect;
        var pieces = new Sprite[seams.Length];
        for (int i = 0; i < pieces.Length; i++)
        {
            int next = (i + 1) % seams.Length;
            float from = FractureAngles[i];
            float to = NextAngle(i);
            var polygon = new List<Vector2>(seams[i]);
            int arcSteps = Mathf.CeilToInt(CircleSides * (to - from) / (2f * Mathf.PI));
            for (int step = 1; step < arcSteps; step++)
                polygon.Add(Radial(Mathf.Lerp(from, to, step / (float)arcSteps), edgeRadius));
            for (int j = seams[next].Length - 1; j > 0; j--)
                polygon.Add(seams[next][j]);

            Vector2 pivot = FragmentPivot(i) + Vector2.one * 0.5f;
            var vertices = new Vector2[polygon.Count + 1];
            var indices = new ushort[polygon.Count * 3];
            vertices[0] = Vector2.Scale(pivot, spriteRect.size);
            for (int j = 0; j < polygon.Count; j++)
            {
                vertices[j + 1] = Vector2.Scale(polygon[j] + Vector2.one * 0.5f, spriteRect.size);
                indices[j * 3] = 0;
                indices[j * 3 + 1] = (ushort)((j + 1) % polygon.Count + 1);
                indices[j * 3 + 2] = (ushort)(j + 1);
            }
            Sprite piece = Sprite.Create(source.texture, spriteRect, pivot, source.pixelsPerUnit);
            piece.name = "Ball fragment";
            piece.OverrideGeometry(vertices, indices);
            pieces[i] = piece;
        }
        return pieces;
    }

    private static float NextAngle(int piece)
    {
        return piece + 1 < FractureAngles.Length ? FractureAngles[piece + 1] : FractureAngles[0] + 2f * Mathf.PI;
    }

    private static Vector2 FragmentPivot(int piece)
    {
        return Radial((FractureAngles[piece] + NextAngle(piece)) * 0.5f, 0.16f);
    }

    private static Vector2 Radial(float angle, float radius)
    {
        return new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
    }
}
