using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// WIDOK MAPY W EDYTORZE – na każdej kuli strzałka kierunku, w którym ruszy, i liczba z jej prędkością (1–10)
/// (prośba Damiana z 20.12.2026). Dane zbiera MapEditor.RefreshMarks po każdej zmianie etapu.
/// </summary>
public sealed partial class MapEditorView
{
    public struct BallMark
    {
        public Vector2Int cell;
        public string arrow;   // ikona strzałki (HudUi.Icon: arrowR / arrowL / arrowU / arrowD) albo null
        public int speed;      // 0 = nie pokazuj
    }

    private sealed class ArrowMark
    {
        public SpriteRenderer back, front;
    }

    private readonly List<ArrowMark> ballArrows = new List<ArrowMark>();
    private readonly List<LabelMark> ballSpeeds = new List<LabelMark>();

    public void SetBallMarks(List<BallMark> list)
    {
        int n = list != null ? list.Count : 0, arrows = 0, speeds = 0;
        for (int i = 0; i < n; i++)
        {
            var b = list[i];
            var center = MapModel.CellCenter(b.cell);
            if (b.arrow != null)
            {
                var a = ArrowAt(arrows++);
                // ciemna strzałka z jasną obwódką – widać ją na kuli i na każdym podłożu
                Place(a.back, HudUi.Icon(b.arrow, 5.2f), center, 0.62f);
                Place(a.front, HudUi.Icon(b.arrow, 2.8f), center, 0.62f);
            }
            if (b.speed > 0)
                PutLabel(ballSpeeds, speeds++, new Vector2(b.cell.x + 0.2f, b.cell.y + 0.18f), 0.3f,
                         b.speed.ToString(System.Globalization.CultureInfo.InvariantCulture), HudUi.Cream, HudUi.Ink, true);
        }
        for (int i = arrows; i < ballArrows.Count; i++)
        {
            if (ballArrows[i].back.gameObject.activeSelf) ballArrows[i].back.gameObject.SetActive(false);
            if (ballArrows[i].front.gameObject.activeSelf) ballArrows[i].front.gameObject.SetActive(false);
        }
        HideFrom(ballSpeeds, speeds);
    }

    /// <summary>Gejzer: trzy liczby z lewej strony pola – opóźnienie, zabija, bezpieczne (prośba Damiana, 20.12.2026).</summary>
    public struct TimerMark
    {
        public Vector2Int cell;
        public string[] values;   // liczby od góry (najwyżej 3); null = pomiń
        public int[] tones;       // kolor każdej liczby: 0 jasna, 1 czerwona (groźnie / zamknięte), 2 zielona, 3 ciemna („+2”)
    }

    private static readonly Color[] TimerFill = { HudUi.Cream, HudUi.HpRed, HudUi.Green, HudUi.Ink };
    private static readonly Color[] TimerInk = { HudUi.Ink, HudUi.Cream, HudUi.Cream, HudUi.Cream };
    private readonly List<LabelMark> timerLabels = new List<LabelMark>();

    public void SetTimerMarks(List<TimerMark> list)
    {
        int n = list != null ? list.Count : 0, used = 0;
        for (int i = 0; i < n; i++)
        {
            var t = list[i];
            int count = t.values != null ? Mathf.Min(3, t.values.Length) : 0;
            for (int j = 0; j < count; j++)
            {
                if (t.values[j] == null) continue;
                int c = t.tones != null && j < t.tones.Length ? t.tones[j] : 0;
                PutLabel(timerLabels, used++, new Vector2(t.cell.x + 0.24f, t.cell.y + 0.8f - j * 0.29f), 0.25f,
                         t.values[j], TimerFill[c], TimerInk[c], true);
            }
        }
        HideFrom(timerLabels, used);
    }

    private ArrowMark ArrowAt(int index)
    {
        while (ballArrows.Count <= index)
        {
            var m = new ArrowMark
            {
                back = NewRenderer("KulaStrzalkaTlo", null, HudUi.Cream, 136),
                front = NewRenderer("KulaStrzalka", null, HudUi.Ink, 137),
            };
            m.back.transform.SetParent(marksRoot, false);
            m.front.transform.SetParent(marksRoot, false);
            ballArrows.Add(m);
        }
        return ballArrows[index];
    }

    private static void Place(SpriteRenderer sr, Sprite sprite, Vector2 center, float size)
    {
        sr.sprite = sprite;
        if (!sr.gameObject.activeSelf) sr.gameObject.SetActive(true);
        sr.transform.position = new Vector3(center.x, center.y, 0f);
        float w = sprite != null ? sprite.bounds.size.x : 1f;
        float k = w > 0.0001f ? size / w : 1f;
        sr.transform.localScale = new Vector3(k, k, 1f);
    }
}
