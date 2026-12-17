using UnityEngine;
using TMPro;
using System.Collections;
using System.Linq;
using System.Collections.Generic;

public class TimeButton : ButtonBase, IUndoAware
{
    [Header("Timer Settings")]
    public TextMeshPro textMesh; // obiekt z licznikiem sekund

    private Coroutine timerCoroutine;
    private float remainingTime;

    // Czas krótkiej fazy resetu, podczas której wszystkie klocki są w stanie początkowym
    private const float RESET_PHASE = 0.5f;

    protected override void Awake()
    {
        base.Awake();
        if (blockRegistry == null)
            blockRegistry = FindObjectOfType<TimeBlockRegistry>();
    }

    // Odliczanie trzymamy w polach (a nie w korutynie), żeby „Cofnij” mogło je wznowić od zapisanego miejsca.
    private bool timerRunning;
    private bool timerCycleStarted;   // krótka faza resetu minęła, klocki ruszyły
    private float timerElapsed;       // czas od wciśnięcia przycisku
    private float timerCycleTime;     // długość najdłuższego cyklu klocków

    protected override void OnPressed(GameObject unit)
    {
        if (blockRegistry == null) return;

        // Jeśli cykl trwa — przerwij i natychmiast przywróć bloki do stanu początkowego
        if (timerCoroutine != null)
        {
            StopCoroutine(timerCoroutine);
            timerCoroutine = null;
            timerRunning = false;
            ResetAllBlocks();
        }

        // Zbierz wszystkie bloki czasowe w tej grupie
        var blocks = GetTimedBlocks();

        if (blocks.Count == 0)
            return;

        // Oblicz długość najdłuższego cyklu
        float maxCycle = 0f;
        foreach (var block in blocks)
        {
            float total = block.GetTotalCycleTime();
            if (total > maxCycle) maxCycle = total;
        }

        // 1) Utrzymaj stan początkowy przez krótką fazę resetu
        foreach (var block in blocks)
            block.StopCycleAndReset();

        // Całkowity czas = krótka faza resetu + najdłuższy cykl
        timerCycleTime = maxCycle;
        timerElapsed = 0f;
        timerCycleStarted = false;
        timerRunning = true;
        remainingTime = Mathf.Ceil(RESET_PHASE + maxCycle);
        timerCoroutine = StartCoroutine(TimerCountdown());
    }

    private List<TimedColorBlock> GetTimedBlocks()
    {
        return blockRegistry.GetBlocksByGroup(groupId)
            .OfType<TimedColorBlock>()
            .ToList();
    }

    private IEnumerator TimerCountdown()
    {
        float totalTime = RESET_PHASE + timerCycleTime;
        float shown = -1f;

        while (timerElapsed < totalTime)
        {
            // 2) Po fazie resetu startują właściwe cykle klocków
            if (!timerCycleStarted && timerElapsed >= RESET_PHASE)
            {
                timerCycleStarted = true;
                foreach (var block in GetTimedBlocks())
                    block.StartCycle();
            }

            // 3) Licznik: pełne sekundy do końca (zmienia się raz na sekundę)
            remainingTime = Mathf.Ceil(totalTime - timerElapsed);
            if (!Mathf.Approximately(remainingTime, shown))
            {
                shown = remainingTime;
                UpdateTimerText();
            }

            yield return null;
            timerElapsed += Time.deltaTime;
        }

        if (!timerCycleStarted)
        {
            timerCycleStarted = true;
            foreach (var block in GetTimedBlocks())
                block.StartCycle();
        }

        // 4) Koniec — posprzątaj licznik (bloki same wrócą do stanu początkowego po swoim cyklu)
        remainingTime = 0f;
        UpdateTimerText();
        timerRunning = false;
        timerCoroutine = null;
    }

    // --- Cofnij / Ponów: licznik pokazuje odtworzony czas, a trwające odliczanie biegnie dalej ---
    public void OnUndoBeforeRestore() { }

    public void OnUndoRestored()
    {
        if (textMesh != null)
            textMesh.text = remainingTime > 0 ? remainingTime.ToString("0") : "";

        if (timerRunning && isActiveAndEnabled && blockRegistry != null)
            timerCoroutine = StartCoroutine(TimerCountdown());
    }

    private void ResetAllBlocks()
    {
        var blocks = blockRegistry.GetBlocksByGroup(groupId)
            .OfType<TimedColorBlock>()
            .ToList();

        foreach (var block in blocks)
            block.StopCycleAndReset();
    }
    private void UpdateTimerText()
    {
        if (textMesh == null)
        {
            Debug.LogWarning($"[{name}] ❌ Brak przypisanego obiektu TextMeshPro do TimeButton!");
            return;
        }

        string displayText = remainingTime > 0 ? remainingTime.ToString("0") : "";

        textMesh.text = displayText;

        // 🔍 Diagnoza: pokaż aktualny tekst w konsoli (zobaczymy, czy licznik działa logicznie)
        Debug.Log($"[{name}] Timer update → {displayText}");
    }
}
