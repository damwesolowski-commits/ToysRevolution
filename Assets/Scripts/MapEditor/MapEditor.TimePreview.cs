using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// EDYTOR MAP – „Uruchom” przy przycisku czasowym (prośba Damiana z 22.12.2026): podgląd cyklu na mapie, tak jak w grze
/// (TimeButton + TimedColorBlock): 0,5 s fazy resetu, potem klocki czasowe grupy wykonują swoje kroki, na przycisku
/// odliczanie pełnych sekund; po końcu wszystko wraca do stanu z początku etapu. Tylko podgląd – model się nie zmienia
/// (bez „Cofnij”, bez zapisu). Przerywa: „Zatrzymaj”, Esc, każda zmiana mapy (OpenStep).
/// </summary>
public sealed partial class MapEditor
{
    private const float TimeResetPhase = 0.5f;   // jak TimeButton.RESET_PHASE

    private sealed class TimePreviewBlock
    {
        public StageObject block;
        public bool start;
        public List<CycleStep> steps;
        public bool? shown;   // stan wymuszony teraz w widoku
    }

    private StageObject timePreviewButton;
    private readonly List<TimePreviewBlock> timePreviewBlocks = new List<TimePreviewBlock>();
    private float timePreviewT, timePreviewTotal;
    private int timePreviewShown = -1;   // liczba na przycisku

    private bool TimePreviewRunning(StageObject button) { return timePreviewButton != null && timePreviewButton == button; }

    /// <summary>Odliczanie na przycisku w trakcie podglądu (−1 = podgląd nie dotyczy tego przycisku).</summary>
    private int TimePreviewCountdown(StageObject button) { return TimePreviewRunning(button) ? timePreviewShown : -1; }

    private void ToggleTimePreview(StageObject button)
    {
        if (TimePreviewRunning(button)) { StopTimePreview(); return; }
        StopTimePreview();
        var bk = MapObjects.Of(button);
        int group = MapObjects.GroupOf(button, bk);
        float max = 0f;
        foreach (var o in model.Data.objects)
        {
            var k = MapObjects.Of(o);
            if (k.timedComponent == null || k.family != bk.family || MapObjects.GroupOf(o, k) != group) continue;
            var steps = CycleOf(o, k);
            float total = 0f;
            foreach (var s in steps) total += s.duration;
            if (total > max) max = total;
            timePreviewBlocks.Add(new TimePreviewBlock { block = o, start = StartsExtended(o, k), steps = steps });
        }
        if (timePreviewBlocks.Count == 0)
        {
            Toast("Ten przycisk nie ma klocków czasowych – dodaj je przyciskiem „Dodaj klocek”.", true);
            return;
        }
        timePreviewButton = button;
        timePreviewT = 0f;
        timePreviewTotal = TimeResetPhase + max;
        timePreviewShown = Mathf.CeilToInt(timePreviewTotal);
        RefreshMarks();
        RefreshAll();
    }

    private void StopTimePreview()
    {
        if (timePreviewButton == null) return;
        foreach (var b in timePreviewBlocks)
            if (b.shown.HasValue && view != null) view.ForceBlockState(b.block, null);
        timePreviewBlocks.Clear();
        timePreviewButton = null;
        timePreviewShown = -1;
        RefreshMarks();
        RefreshAll();
    }

    /// <summary>Co klatkę: stan klocków i odliczanie.</summary>
    private void UpdateTimePreview()
    {
        if (timePreviewButton == null) return;
        if (!model.Data.objects.Contains(timePreviewButton)) { StopTimePreview(); return; }
        timePreviewT += Time.unscaledDeltaTime;
        if (timePreviewT >= timePreviewTotal) { StopTimePreview(); return; }

        foreach (var b in timePreviewBlocks)
        {
            bool state = b.start;
            float t = timePreviewT - TimeResetPhase;
            if (t >= 0f)
            {
                float end = 0f;
                for (int i = 0; i < b.steps.Count; i++)
                {
                    end += b.steps[i].duration;
                    if (t < end) { state = b.steps[i].show; break; }
                }
            }
            if (b.shown != state)
            {
                b.shown = state;
                if (view != null) view.ForceBlockState(b.block, state == b.start ? (bool?)null : state);
                if (state == b.start) b.shown = state;   // stan początkowy – zwykła podobizna
            }
        }
        int left = Mathf.CeilToInt(timePreviewTotal - timePreviewT);
        if (left != timePreviewShown) { timePreviewShown = left; RefreshMarks(); }
    }
}
