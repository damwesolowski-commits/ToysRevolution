using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Dlaczego jednostka zginęła – od tego zależy animacja śmierci.</summary>
public enum DeathCause
{
    Other,       // przyczyna bez własnej animacji → używana jest DOMYŚLNA animacja (jak w walce)
    Combat,      // cios innej jednostki
    FallInHole,  // wpadnięcie do otwartej dziury: jednostka kręci się, maleje i znika w dziurze
    Lava,         // lawa: zabawka czerwienieje, topi się i zapada, iskry
    Swamp,        // bagno: powoli tonie, zielone bąble
    Grease,       // smar: ślizga się, kręci i zapada w ciemną maź
    InductionHob, // płyta indukcyjna: podskok „gorąco!”, czernieje, dymek
    Drown,        // woda: tonie, niebieskie bąbelki
    Crushed,     // przejechana przez kulę, zgnieciona przez strzałkę / wysuwany klocek (animacja jak w walce)
    Explosion,   // wybuch (TNT, dynamit...)
    Dissolve     // rozpuszczalnik: zabawka się rozpuszcza (bez szczątków)
}

/// <summary>
/// Animacje śmierci. Kolejność wyboru (od najważniejszej):
///   1) prefab z DeathVisuals na jednostce dla danej przyczyny (docelowa, prawdziwa animacja),
///   2) części z DeathVisuals.dismemberParts (rysunki głowy, rąk, nóg) – rozrzucane przez kod,
///   3) PROTOTYP z kodu (poniżej) – do testów, póki nie ma grafik.
/// Żeby podmienić animację, NIE trzeba zmieniać tego pliku – wystarczy uzupełnić DeathVisuals na prefabie jednostki.
///
/// PROTOTYP:
/// Rozczłonkowanie zabawki: obrazek jednostki dzielimy na 6 kawałków (głowa, tułów, 2 ręce, 2 nogi),
/// które odlatują, kręcą się, odbijają od ziemi i znikają. Bez krwi – tylko kawałki zabawki i kilka śrubek.
/// </summary>
public static class DeathAnimations
{
    private class Runner : MonoBehaviour { }
    private static Runner runner;
    private static Sprite dotSprite;
    public const float ToyHeadFadeSeconds = 0.45f;

    // części: x0, y0, x1, y1 (ułamki obrazka, (0,0) = lewy dół)
    private static readonly Rect[] Parts =
    {
        Rect.MinMaxRect(0.25f, 0.64f, 0.75f, 1.00f),  // głowa
        Rect.MinMaxRect(0.30f, 0.34f, 0.70f, 0.66f),  // tułów
        Rect.MinMaxRect(0.00f, 0.34f, 0.32f, 0.66f),  // lewa ręka
        Rect.MinMaxRect(0.68f, 0.34f, 1.00f, 0.66f),  // prawa ręka
        Rect.MinMaxRect(0.22f, 0.00f, 0.50f, 0.36f),  // lewa noga
        Rect.MinMaxRect(0.50f, 0.00f, 0.78f, 0.36f),  // prawa noga
    };

    /// <param name="confineTo">Środek pola, na którym mają wylądować wszystkie kawałki (null = bez ograniczenia).</param>
    public static string Play(GameObject unit, DeathCause cause, Vector3? confineTo, float duration, bool leavesRemains)
    {
        if (unit == null) return null;

        // 🔹 Domyślna animacja śmierci: wszystko, co nie ma własnej, wygląda jak śmierć w walce
        if (cause == DeathCause.Other) cause = DeathCause.Combat;

        var body = FindBodyRenderer(unit);
        if (body == null || body.sprite == null) return null;

        EnsureRunner();

        // 1) Docelowa animacja z prefabu (jeśli grafik ją przygotował)
        var visuals = unit.GetComponent<DeathVisuals>();
        var prefab = visuals != null ? visuals.GetPrefab(cause) : null;
        if (prefab != null)
        {
            // śmierć „w polu” (dziura, lawa, woda...) – animacja na środku pola; walka/wybuch – w miejscu postaci
            bool inTile = cause != DeathCause.Combat && cause != DeathCause.Explosion && cause != DeathCause.Crushed;
            Vector3 at = inTile && confineTo.HasValue ? confineTo.Value : body.transform.position;
            var fx = Object.Instantiate(prefab, at, Quaternion.identity);
            GameHistory.RegisterFx(fx);
            var s = fx.transform.localScale;
            if (body.flipX) s.x = -Mathf.Abs(s.x);
            fx.transform.localScale = s;
            Object.Destroy(fx, visuals.prefabLifetime);
            HideUnit(unit);
            return null;
        }

        if (cause == DeathCause.FallInHole)
        {
            PlayFall(unit, body, confineTo);
            return null;
        }

        if (TryGetSinkStyle(cause, out var style))
        {
            PlaySink(unit, body, confineTo, style);
            return null;
        }

        // Osobne elementy z modeli zabawek. Ostatnia klatka jest też sprite'em szczątków.
        if ((cause == DeathCause.Combat || cause == DeathCause.Crushed) &&
            (visuals == null || visuals.dismemberParts == null || visuals.dismemberParts.Length == 0) &&
            unit.TryGetComponent<GridMoverAnimatorDriver>(out _))
        {
            var enemy = unit.GetComponent<EnemyAI>();
            string skin = enemy != null && !unit.CompareTag("Player") ? enemy.type.ToString() : "Gracz";
            var frames = UnitMotion55.DeathFrames(skin);
            if (frames.Length > 0)
            {
                PlayToyBreakup(unit, body, frames, confineTo ?? body.transform.position, duration, leavesRemains);
                return skin;
            }
        }

        bool explosion = cause == DeathCause.Explosion;
        float power = explosion ? 3.2f : 0.8f;    // jak daleko lecą kawałki
        float upPower = explosion ? 5.5f : 3.0f;  // jak wysoko
        // walka wręcz: wszystkie kawałki zostają na polu, na którym powstaną resztki
        Vector3? confine = explosion ? null : confineTo;

        var sprite = body.sprite;
        var tr = sprite.textureRect;
        float ppu = sprite.pixelsPerUnit;
        Vector2 pivotPx = sprite.pivot;           // względem textureRect (w pikselach)
        Vector3 scale = body.transform.lossyScale;
        float sx = (body.flipX ? -1f : 1f) * scale.x;
        float sy = (body.flipY ? -1f : 1f) * scale.y;

        Vector3 origin = body.transform.position;

        // 2) Części narysowane przez grafika
        if (visuals != null && visuals.dismemberParts != null && visuals.dismemberParts.Length > 0)
        {
            foreach (var part in visuals.dismemberParts)
            {
                if (part == null || part.sprite == null) continue;
                Vector3 off = new Vector3(body.flipX ? -part.offset.x : part.offset.x, part.offset.y, 0f);
                SpawnPiece(body, part.sprite, origin + off, origin, null, power, upPower, explosion, confine);
            }
            SpawnBolts(body, origin, explosion, power, upPower, confine);
            HideUnit(unit);
            return null;
        }

        // 3) Prototyp: kawałki wycinane z obrazka postaci
        for (int i = 0; i < Parts.Length; i++)
        {
            var p = Parts[i];
            var rect = new Rect(tr.x + p.x * tr.width, tr.y + p.y * tr.height, p.width * tr.width, p.height * tr.height);
            if (rect.width < 1f || rect.height < 1f) continue;

            var piece = Sprite.Create(sprite.texture, rect, new Vector2(0.5f, 0.5f), ppu);

            // środek kawałka w świecie
            Vector2 localPx = new Vector2(rect.center.x - tr.x, rect.center.y - tr.y) - pivotPx;
            Vector3 start = origin + new Vector3(localPx.x / ppu * sx, localPx.y / ppu * sy, 0f);

            SpawnPiece(body, piece, start, origin, piece, power, upPower, explosion, confine);
        }

        SpawnBolts(body, origin, explosion, power, upPower, confine);
        HideUnit(unit);
        return null;
    }

    private static void PlayToyBreakup(GameObject unit, SpriteRenderer body, Sprite[] frames,
        Vector3 landing, float duration, bool leavesRemains)
    {
        var effect = new GameObject("ToyBreakup");
        effect.layer = unit.layer;
        GameHistory.RegisterFx(effect);
        var origin = body.transform.position;
        effect.transform.position = origin;
        var sr = effect.AddComponent<SpriteRenderer>();
        sr.sharedMaterial = body.sharedMaterial;
        sr.sortingLayerID = body.sortingLayerID;
        sr.sortingOrder = body.sortingOrder;
        sr.color = body.color;
        sr.sprite = body.sprite;
        sr.flipX = body.flipX;
        HideUnit(unit);
        runner.StartCoroutine(ToyBreakupRoutine(sr, frames, origin, landing, duration, leavesRemains));
    }

    private static IEnumerator ToyBreakupRoutine(SpriteRenderer sr, Sprite[] frames, Vector3 origin,
        Vector3 landing, float duration, bool leavesRemains)
    {
        // Krótkie „ściśnięcie” aktualnej sylwetki, zanim części odskoczą.
        float holdEnd = Mathf.Max(0.02f, duration);
        float total = holdEnd + ToyHeadFadeSeconds;
        float anticipation = Mathf.Min(0.08f, holdEnd * 0.12f);
        float fallEnd = Mathf.Min(holdEnd, anticipation + 0.76f);
        float started = Time.time;
        Color tint = sr.color;
        while (sr != null)
        {
            float elapsed = Time.time - started;
            if (elapsed >= total) break;
            if (elapsed < anticipation)
            {
                float squash = Mathf.SmoothStep(0f, 1f, elapsed / anticipation);
                sr.transform.localScale = new Vector3(1f + .14f * squash, 1f - .20f * squash, 1f);
            }
            else
            {
                float fall = Mathf.InverseLerp(anticipation, fallEnd, elapsed);
                int frame = Mathf.Min(Mathf.FloorToInt(fall * UnitMotion55.ToyFallFrameCount), UnitMotion55.ToyFallFrameCount - 1);
                if (elapsed > holdEnd)
                {
                    float fade = Mathf.InverseLerp(holdEnd, total, elapsed);
                    int fadeFrame = Mathf.Min(Mathf.FloorToInt(fade * (UnitMotion55.ToyHeadFadeFrameCount + 1)),
                        UnitMotion55.ToyHeadFadeFrameCount);
                    frame += fadeFrame;
                }
                sr.sprite = frames[frame];
                sr.flipX = false;
                sr.transform.localScale = Vector3.one;
                sr.transform.position = Vector3.Lerp(origin, landing, Mathf.SmoothStep(0f, 1f, fall));
            }

            if (!leavesRemains)
            {
                var color = tint;
                color.a *= 1f - Mathf.InverseLerp(total - 0.12f, total, elapsed);
                sr.color = color;
            }
            yield return null;
        }

        if (sr != null)
        {
            sr.enabled = false;
            Object.Destroy(sr.gameObject);
        }
    }

    /// <summary>Jeden kawałek rozpadu: leci od środka postaci na zewnątrz. destroyAfter = sprite utworzony w kodzie (do usunięcia).</summary>
    private static void SpawnPiece(SpriteRenderer body, Sprite sprite, Vector3 start, Vector3 origin, Sprite destroyAfter,
        float power, float upPower, bool explosion, Vector3? confine)
    {
        var scale = body.transform.lossyScale;
        var go = new GameObject("DeathPiece");
        GameHistory.RegisterFx(go);
        go.transform.position = start;
        go.transform.localScale = new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), 1f);
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = sprite;
        sr.flipX = body.flipX;
        sr.color = body.color;
        sr.sortingLayerID = body.sortingLayerID;
        sr.sortingOrder = body.sortingOrder + 1;

        Vector2 outDir = ((Vector2)(start - origin)).normalized;
        if (outDir.sqrMagnitude < 0.01f) outDir = Random.insideUnitCircle.normalized;
        outDir = (outDir + Random.insideUnitCircle * 0.5f).normalized;

        runner.StartCoroutine(Fly(go, sr, destroyAfter,
            outDir * power * Random.Range(0.6f, 1.1f),
            upPower * Random.Range(0.7f, 1.2f),
            Random.Range(-720f, 720f) * (explosion ? 1.5f : 1f), confine));
    }

    /// <summary>Kilka śrubek dla efektu „zabawki” (prototyp – można wyłączyć, gdy będą grafiki).</summary>
    private static void SpawnBolts(SpriteRenderer body, Vector3 origin, bool explosion, float power, float upPower, Vector3? confine)
    {
        int bolts = explosion ? 6 : 3;
        for (int i = 0; i < bolts; i++)
        {
            var go = new GameObject("DeathBolt");
            GameHistory.RegisterFx(go);
            go.transform.position = origin;
            go.transform.localScale = Vector3.one * 0.12f;
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = GetDot();
            sr.color = new Color(0.75f, 0.75f, 0.8f);
            sr.sortingLayerID = body.sortingLayerID;
            sr.sortingOrder = body.sortingOrder + 2;
            runner.StartCoroutine(Fly(go, sr, null,
                Random.insideUnitCircle.normalized * power * Random.Range(0.4f, 1.2f),
                upPower * Random.Range(0.5f, 1.3f),
                Random.Range(-900f, 900f), confine));
        }
    }

    /// <summary>Ukryj jednostkę (obiekt zostaje do UnitDeathHandler, który za chwilę zostawi resztki).</summary>
    private static void HideUnit(GameObject unit)
    {
        foreach (var r in unit.GetComponentsInChildren<SpriteRenderer>()) r.enabled = false;
        foreach (var c in unit.GetComponentsInChildren<Canvas>()) c.enabled = false;
    }

    // ======================================================================
    //  Zapadanie się w pole (lawa, bagno, smar, płyta indukcyjna, woda) – PROTOTYP
    // ======================================================================

    private struct SinkStyle
    {
        public Color tint;          // kolor, w który zabarwia się zabawka
        public Color particle;      // kolor bąbli / iskier / dymu
        public float duration;      // czas zapadania
        public float hop;           // wysokość podskoku na początku (płyta: „gorąco!”)
        public float spin;          // obroty (smar)
        public float wobble;        // kołysanie na boki (bagno, woda)
        public int particles;       // ile bąbli / iskier
        public float particleSize;
    }

    private static bool TryGetSinkStyle(DeathCause cause, out SinkStyle s)
    {
        s = default;
        switch (cause)
        {
            case DeathCause.Lava:
                s = new SinkStyle { tint = new Color(1f, 0.35f, 0.1f), particle = new Color(1f, 0.6f, 0.1f),
                    duration = 1.1f, hop = 0.12f, wobble = 0.03f, particles = 10, particleSize = 0.09f };
                return true;
            case DeathCause.Swamp:
                s = new SinkStyle { tint = new Color(0.45f, 0.55f, 0.25f), particle = new Color(0.5f, 0.65f, 0.3f),
                    duration = 1.6f, wobble = 0.06f, particles = 7, particleSize = 0.12f };
                return true;
            case DeathCause.Grease:
                s = new SinkStyle { tint = new Color(0.35f, 0.3f, 0.2f), particle = new Color(0.3f, 0.25f, 0.15f),
                    duration = 1.2f, spin = 720f, particles = 5, particleSize = 0.1f };
                return true;
            case DeathCause.InductionHob:
                s = new SinkStyle { tint = new Color(0.2f, 0.2f, 0.2f), particle = new Color(0.7f, 0.7f, 0.7f, 0.8f),
                    duration = 1.0f, hop = 0.45f, particles = 8, particleSize = 0.14f };
                return true;
            case DeathCause.Dissolve:
                s = new SinkStyle { tint = new Color(0.65f, 1f, 0.35f), particle = new Color(0.75f, 1f, 0.4f, 0.9f),
                    duration = 1.3f, wobble = 0.04f, particles = 12, particleSize = 0.11f };
                return true;
            case DeathCause.Drown:
                s = new SinkStyle { tint = new Color(0.5f, 0.7f, 1f), particle = new Color(0.75f, 0.9f, 1f, 0.9f),
                    duration = 1.4f, wobble = 0.05f, particles = 8, particleSize = 0.1f };
                return true;
        }
        return false;
    }

    private static void PlaySink(GameObject unit, SpriteRenderer body, Vector3? tileCenter, SinkStyle style)
    {
        var go = new GameObject("DeathSink");
        GameHistory.RegisterFx(go);
        go.transform.position = body.transform.position;
        go.transform.localScale = body.transform.lossyScale;
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = body.sprite;
        sr.flipX = body.flipX;
        sr.color = body.color;
        sr.sortingLayerName = "Units";
        sr.sortingOrder = 1000;

        HideUnit(unit);
        runner.StartCoroutine(SinkRoutine(go, sr, tileCenter ?? go.transform.position, style));
    }

    private static IEnumerator SinkRoutine(GameObject go, SpriteRenderer sr, Vector3 center, SinkStyle st)
    {
        Vector3 baseScale = go.transform.localScale;
        Color baseColor = sr.color;
        float height = sr.bounds.size.y;
        Vector3 start = go.transform.position;

        // 1) przesunięcie na środek pola (+ ewentualny podskok)
        float hopTime = st.hop > 0f ? 0.3f : 0.15f;
        float t = 0f;
        while (t < hopTime && go != null)
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / hopTime);
            go.transform.position = Vector3.Lerp(start, center, k) + new Vector3(0f, Mathf.Sin(k * Mathf.PI) * st.hop, 0f);
            if (st.hop > 0f) sr.color = Color.Lerp(baseColor, new Color(1f, 0.4f, 0.3f, baseColor.a), k); // „gorąco!”
            yield return null;
        }

        // 2) zapadanie: zabarwienie, „wsiąkanie” od dołu (zgniatanie w pionie), cząsteczki
        float nextParticle = 0f, interval = st.duration / Mathf.Max(1, st.particles);
        t = 0f;
        while (t < st.duration && go != null)
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / st.duration);
            float e = Mathf.SmoothStep(0f, 1f, k);

            float squash = Mathf.Lerp(1f, 0.05f, e);
            go.transform.localScale = new Vector3(baseScale.x * Mathf.Lerp(1f, 1.15f, e), baseScale.y * squash, baseScale.z);
            float sideways = st.wobble > 0f ? Mathf.Sin(t * 14f) * st.wobble * (1f - e) : 0f;
            // dół postaci zostaje na powierzchni, góra „wchodzi” w pole
            go.transform.position = center + new Vector3(sideways, -height * 0.5f * (1f - squash), 0f);
            if (st.spin != 0f) go.transform.rotation = Quaternion.Euler(0f, 0f, st.spin * e);

            var c = Color.Lerp(baseColor, new Color(st.tint.r, st.tint.g, st.tint.b, baseColor.a), Mathf.Clamp01(e * 1.5f));
            c.a = baseColor.a * (1f - Mathf.Clamp01((k - 0.75f) / 0.25f));
            sr.color = c;

            if (t >= nextParticle)
            {
                nextParticle += interval;
                SpawnRisingParticle(center, st, sr.sortingOrder + 1);
            }
            yield return null;
        }

        if (go != null) Object.Destroy(go);
    }

    /// <summary>Bąbel / iskra / dymek unoszący się z pola.</summary>
    private static void SpawnRisingParticle(Vector3 center, SinkStyle st, int order)
    {
        var p = new GameObject("DeathParticle");
        GameHistory.RegisterFx(p);
        p.transform.position = center + new Vector3(Random.Range(-0.3f, 0.3f), Random.Range(-0.2f, 0.1f), 0f);
        p.transform.localScale = Vector3.one * st.particleSize * Random.Range(0.7f, 1.3f);
        var sr = p.AddComponent<SpriteRenderer>();
        sr.sprite = GetDot();
        sr.color = st.particle;
        sr.sortingLayerName = "Units";
        sr.sortingOrder = order;
        runner.StartCoroutine(RiseRoutine(p, sr));
    }

    private static IEnumerator RiseRoutine(GameObject p, SpriteRenderer sr)
    {
        float t = 0f, life = Random.Range(0.5f, 0.9f);
        Vector3 start = p.transform.position, scale = p.transform.localScale;
        Color c0 = sr.color;
        float drift = Random.Range(-0.15f, 0.15f);
        while (t < life && p != null)
        {
            t += Time.deltaTime;
            float k = t / life;
            p.transform.position = start + new Vector3(drift * k, 0.45f * k, 0f);
            p.transform.localScale = scale * Mathf.Lerp(1f, 1.4f, k);
            var c = c0; c.a = c0.a * (1f - k); sr.color = c;
            yield return null;
        }
        if (p != null) Object.Destroy(p);
    }

    /// <summary>Wpadanie do dziury: kopia obrazka jednostki zsuwa się do środka pola, kręci się, maleje i ciemnieje.</summary>
    private static void PlayFall(GameObject unit, SpriteRenderer body, Vector3? holeCenter)
    {
        var go = new GameObject("DeathFall");
        GameHistory.RegisterFx(go);
        go.transform.position = body.transform.position;
        go.transform.localScale = body.transform.lossyScale;
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = body.sprite;
        sr.flipX = body.flipX;
        sr.color = body.color;
        // warstwa jednostek, ale wysoko w kolejności – nad dziurą i nad innymi jednostkami
        sr.sortingLayerName = "Units";
        sr.sortingOrder = 1000;

        Debug.Log($"[DeathAnim] {unit.name} wpada do dziury: obrazek '{body.sprite.name}', start {go.transform.position}, środek {holeCenter}, skala {go.transform.localScale}");

        HideUnit(unit);

        runner.StartCoroutine(FallRoutine(go, sr, holeCenter ?? go.transform.position));
    }

    private static IEnumerator FallRoutine(GameObject go, SpriteRenderer sr, Vector3 center)
    {
        const float hop = 0.25f, fall = 1.0f;
        Vector3 start = go.transform.position;
        Vector3 baseScale = go.transform.localScale;
        Color baseColor = sr.color;

        // 1) mały podskok „ojej!” nad dziurą
        float t = 0f;
        while (t < hop && go != null)
        {
            t += Time.deltaTime;
            float k = t / hop;
            go.transform.position = Vector3.Lerp(start, center, k) + new Vector3(0f, Mathf.Sin(k * Mathf.PI) * 0.15f, 0f);
            yield return null;
        }

        // 2) spadanie: kręcenie, malenie, ciemnienie
        t = 0f;
        float spinDir = Random.value < 0.5f ? -1f : 1f;
        while (t < fall && go != null)
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / fall);
            float e = k * k;   // przyspiesza jak przy spadaniu
            go.transform.position = center + new Vector3(0f, -0.15f * e, 0f);
            go.transform.localScale = baseScale * Mathf.Lerp(1f, 0.05f, e);
            go.transform.rotation = Quaternion.Euler(0f, 0f, spinDir * 540f * e);
            var c = Color.Lerp(baseColor, new Color(0.15f, 0.15f, 0.2f, baseColor.a), e);
            c.a = baseColor.a * (1f - Mathf.Clamp01((k - 0.7f) / 0.3f));
            sr.color = c;
            yield return null;
        }

        if (go != null) Object.Destroy(go);
    }

    /// <summary>Lot kawałka: ruch po ziemi + „wysokość” (łuk), jedno odbicie, potem znikanie.</summary>
    private static IEnumerator Fly(GameObject go, SpriteRenderer sr, Sprite created, Vector2 groundVel, float upVel, float spin,
        Vector3? confine = null)
    {
        const float half = 0.4f;   // pół pola minus margines
        const float gravity = 18f;
        const float lifetime = 1.1f, fade = 0.4f;

        Vector3 ground = go.transform.position;
        float h = 0f, vh = upVel, t = 0f;
        int bounces = 0;
        Color baseColor = sr.color;

        while (t < lifetime + fade && go != null)
        {
            float dt = Time.deltaTime;
            t += dt;

            if (bounces < 2 || h > 0f)
            {
                ground += (Vector3)(groundVel * dt);
                if (confine.HasValue)
                {
                    // trzymaj się pola: przyciągaj do niego i nie wychodź poza jego krawędź
                    var c0 = confine.Value;
                    ground = Vector3.MoveTowards(ground, new Vector3(
                        Mathf.Clamp(ground.x, c0.x - half, c0.x + half),
                        Mathf.Clamp(ground.y, c0.y - half, c0.y + half), ground.z), 4f * dt);
                    if (Mathf.Abs(ground.x - c0.x) >= half) groundVel.x = -groundVel.x * 0.5f;
                    if (Mathf.Abs(ground.y - c0.y) >= half) groundVel.y = -groundVel.y * 0.5f;
                }
                vh -= gravity * dt;
                h += vh * dt;
                if (h < 0f)
                {
                    h = 0f;
                    vh = -vh * 0.35f;
                    groundVel *= 0.5f;
                    spin *= 0.5f;
                    bounces++;
                }
                go.transform.Rotate(0f, 0f, spin * dt);
            }

            go.transform.position = ground + new Vector3(0f, h, 0f);

            if (t > lifetime)
            {
                var c = baseColor;
                c.a = baseColor.a * (1f - (t - lifetime) / fade);
                sr.color = c;
            }
            yield return null;
        }

        if (go != null) Object.Destroy(go);
        if (created != null) Object.Destroy(created);
    }

    /// <summary>Największy włączony SpriteRenderer jednostki = jej ciało (nie cień, nie pasek HP).</summary>
    public static SpriteRenderer FindBodyRenderer(GameObject unit)
    {
        // ciało jednostki jest na jej głównym obiekcie (dzieci to kółko zaznaczenia, paski HP itp.)
        var root = unit.GetComponent<SpriteRenderer>();
        if (root != null && root.enabled && root.sprite != null) return root;

        SpriteRenderer best = null;
        float bestArea = 0f;
        foreach (var r in unit.GetComponentsInChildren<SpriteRenderer>())
        {
            if (!r.enabled || r.sprite == null) continue;
            string n = r.name.ToLower();
            if (n.Contains("shadow") || n.Contains("cien") || n.Contains("ring") || n.Contains("select") ||
                n.Contains("highlight") || n.Contains("fill") || n.Contains("background")) continue;
            float a = r.bounds.size.x * r.bounds.size.y;
            if (a > bestArea) { bestArea = a; best = r; }
        }
        return best;
    }

    private static Sprite GetDot()
    {
        if (dotSprite != null) return dotSprite;
        const int s = 16;
        var tex = new Texture2D(s, s);
        for (int x = 0; x < s; x++)
            for (int y = 0; y < s; y++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(s / 2f, s / 2f));
                tex.SetPixel(x, y, d < s / 2f ? Color.white : Color.clear);
            }
        tex.Apply();
        dotSprite = Sprite.Create(tex, new Rect(0, 0, s, s), new Vector2(0.5f, 0.5f), s);
        return dotSprite;
    }

    /// <summary>Zatrzymuje animacje śmierci (przy cofnięciu gry; kawałki usuwa GameHistory).</summary>
    public static void StopAll()
    {
        if (runner != null) runner.StopAllCoroutines();
    }

    private static void EnsureRunner()
    {
        if (runner != null) return;
        var go = new GameObject("DeathAnimationsRunner");
        Object.DontDestroyOnLoad(go);
        runner = go.AddComponent<Runner>();
    }
}
