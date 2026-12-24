using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// WYGLĄD GEJZERA (22.12.2026): na nieruchomych kamieniach (SpriteRenderer gejzera) rysuje dwie warstwy z arkuszy klatek:
///  - woda w misie: spokojne bulgotanie, a na sekundę przed wybuchem i w jego trakcie – wrzenie,
///  - wybuch: słup wody z parą wystający ponad pole (start, pętla, opadanie).
/// Klatkę wylicza z faz skryptu CyclicDeathTile, więc „Cofnij”, zapis gry i pauza działają same. Czas, w którym pole
/// zabija, ustala tylko CyclicDeathTile – opadanie wody po wybuchu to już faza bezpieczna.
/// Podmiana grafiki: nowe arkusze o tym samym układzie klatek (Forest_Geyser_Eruption.png, Forest_Geyser_Water.png).
/// </summary>
[UndoIgnore]
[RequireComponent(typeof(CyclicDeathTile))]
public sealed class GeyserVisual : MonoBehaviour
{
    [Tooltip("Wybuch: 10 kolumn × 6 rzędów; klatki 0–15 start, 16–39 pętla, 40–59 opadanie.")]
    [SerializeField] private Texture2D eruptionSheet;
    [Tooltip("Woda w misie: 8 kolumn × 6 rzędów; klatki 0–23 spokój, 24–47 wrzenie.")]
    [SerializeField] private Texture2D waterSheet;

    // układ arkuszy (szerokość klatki w polach i wysokość środka gejzera nad dołem klatki, jako część jej wysokości)
    private const int EruptionCols = 10, EruptionRows = 6, StartFrames = 16, LoopFrames = 24, EndFrames = 20;
    private const float EruptionWidth = 1.25f, EruptionPivotY = 115f / 680f;
    private const int WaterCols = 8, WaterRows = 6, WaterLoop = 24;
    private const float WaterWidth = 0.6f, WaterPivotY = 90f / 280f;

    private const float Fps = 24f, CalmFps = 12f, WarningSeconds = 1f;

    private static readonly Dictionary<Texture2D, Sprite[]> cache = new Dictionary<Texture2D, Sprite[]>();

    private CyclicDeathTile tile;
    private SpriteRenderer body, water, eruption;
    private Sprite[] waterFrames, eruptionFrames;
    private float offset;   // sąsiednie gejzery nie bulgoczą równo

    private void Start()
    {
        tile = GetComponent<CyclicDeathTile>();
        body = GetComponent<SpriteRenderer>();
        if (body == null) { enabled = false; return; }

        waterFrames = Frames(waterSheet, WaterCols, WaterRows, WaterWidth, WaterPivotY);
        eruptionFrames = Frames(eruptionSheet, EruptionCols, EruptionRows, EruptionWidth, EruptionPivotY);
        water = Layer("Geyser water");
        water.sortingLayerID = body.sortingLayerID;
        water.sortingOrder = body.sortingOrder + 1;
        eruption = Layer("Geyser eruption");
        // słup wody zasłania jednostki stojące wyżej na mapie, a jednostki niżej są przed nim (jak w DepthSorting)
        eruption.sortingLayerID = SortingLayer.NameToID("Units");
        offset = Mathf.Repeat(transform.position.x * 0.37f + transform.position.y * 0.61f, 1f) * 2f;
        LateUpdate();
    }

    private SpriteRenderer Layer(string layerName)
    {
        var go = new GameObject(layerName);
        go.transform.SetParent(transform, false);
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sharedMaterial = body.sharedMaterial;
        return sr;
    }

    private void LateUpdate()
    {
        if (tile == null || water == null || eruption == null) return;

        bool erupting = tile.IsErupting;
        int frame = -1;
        if (erupting)
        {
            float t = tile.EruptionElapsed;
            float start = Mathf.Max(0.01f, Mathf.Min(StartFrames / Fps, tile.activeTime * 0.6f));   // krótki wybuch rośnie szybciej
            frame = t < start
                ? Mathf.Min(StartFrames - 1, (int)(t / start * StartFrames))
                : StartFrames + (StartFrames + (int)((t - start) * Fps)) % LoopFrames;
        }
        else
        {
            float t = tile.TimeSinceEruption;
            float end = Mathf.Max(0.01f, Mathf.Min(EndFrames / Fps, tile.inactiveTime * 0.5f));
            if (t < end) frame = StartFrames + LoopFrames + Mathf.Min(EndFrames - 1, (int)(t / end * EndFrames));
        }
        Show(eruption, eruptionFrames, frame);
        if (frame >= 0) eruption.sortingOrder = DepthSorting.Depth(transform.position.y) + 3;

        bool boiling = erupting || frame >= 0 || tile.TimeToEruption <= WarningSeconds;
        int step = (int)((Time.time + offset) * (boiling ? Fps : CalmFps)) % WaterLoop;
        Show(water, waterFrames, (boiling ? WaterLoop : 0) + step);
    }

    private static void Show(SpriteRenderer sr, Sprite[] frames, int index)
    {
        bool on = frames != null && index >= 0 && index < frames.Length;
        if (sr.enabled != on) sr.enabled = on;
        if (on && sr.sprite != frames[index]) sr.sprite = frames[index];
    }

    /// <summary>Tnie arkusz na klatki (raz na arkusz, wspólne dla wszystkich gejzerów); rzędy liczone od góry.</summary>
    private static Sprite[] Frames(Texture2D sheet, int cols, int rows, float widthInTiles, float pivotY)
    {
        if (sheet == null) return null;
        Sprite[] made;
        if (cache.TryGetValue(sheet, out made) && made.Length > 0 && made[0] != null) return made;

        float w = sheet.width / (float)cols, h = sheet.height / (float)rows;
        made = new Sprite[cols * rows];
        for (int i = 0; i < made.Length; i++)
        {
            var rect = new Rect(i % cols * w, sheet.height - (i / cols + 1) * h, w, h);
            made[i] = Sprite.Create(sheet, rect, new Vector2(0.5f, pivotY), w / widthInTiles, 0, SpriteMeshType.FullRect);
            made[i].name = sheet.name + "_" + i;
        }
        cache[sheet] = made;
        return made;
    }
}
