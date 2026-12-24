using UnityEngine;
using System.Collections;

[ExecuteAlways]
public class CyclicDeathTile : MonoBehaviour, IUndoAware
{
    [Header("Czas działania pola")]

    [Tooltip("Opóźnienie przed rozpoczęciem pierwszego cyklu (w sekundach)")]
    public float delayTime = 0f;

    [Tooltip("Całkowity czas jednego cyklu (Active + Inactive)")]
    [SerializeField, ReadOnlyInspector]
    private float cycleTime;

    [Tooltip("Czas, przez jaki pole jest aktywne (zabija jednostki)")]
    public float activeTime = 1.0f;

    [Tooltip("Czas, przez jaki pole jest nieaktywne (bezpieczne)")]
    public float inactiveTime = 3.0f;

    [Header("Efekty wizualne i dźwiękowe")]
    [Tooltip("Sprite w fazie aktywnej (np. gejzer w wybuchu)")]
    public Sprite activeSprite;

    [Tooltip("Sprite w fazie nieaktywnej (np. spokojny gejzer)")]
    public Sprite inactiveSprite;

    [Tooltip("Dźwięk ostrzegawczy odtwarzany 1 sekundę przed wybuchem")]
    public AudioClip warningSound;

    private SpriteRenderer spriteRenderer;
    private AudioSource audioSource;
    private bool isActive = false;
    private Vector3Int cellPosition;

    void OnValidate()
    {
        cycleTime = activeTime + inactiveTime;
    }

    void Start()
    {
        spriteRenderer = GetComponent<SpriteRenderer>();
        if (spriteRenderer == null)
        {
            Debug.LogError("❌ CyclicDeathTile: Brak SpriteRenderer!");
            return;
        }

        audioSource = GetComponent<AudioSource>();
        if (audioSource == null)
        {
            Debug.LogWarning("⚠️ CyclicDeathTile: Brak AudioSource – dźwięk nie zostanie odtworzony.");
        }

        // Ustaw sprite początkowy
        SetActiveState(false);

        // Rozpocznij działanie po opóźnieniu
        phase = 0;
        phaseRemaining = delayTime;
        StartCoroutine(CycleRoutine());
    }

    // Fazę i czas do jej końca trzymamy w polach (a nie w korutynie), żeby „Cofnij” mogło wznowić cykl.
    private int phase;              // 0 = opóźnienie startu, 1 = spokój, 2 = ostatnia sekunda spokoju, 3 = pole zabija
    private float phaseRemaining;   // ile zostało do końca fazy

    private bool hasErupted;        // był już co najmniej jeden wybuch (wygląd: opadanie wody po wybuchu)

    // --- dla wyglądu (GeyserVisual): gdzie jesteśmy w cyklu ---
    /// <summary>Pole właśnie zabija.</summary>
    public bool IsErupting => isActive;
    /// <summary>Ile sekund trwa już wybuch.</summary>
    public float EruptionElapsed => Mathf.Max(0f, activeTime - phaseRemaining);
    /// <summary>Ile sekund zostało do wybuchu (w czasie opóźnienia startu – bardzo dużo).</summary>
    public float TimeToEruption => phase == 1 ? phaseRemaining + 1f : phase == 2 ? phaseRemaining : float.MaxValue;
    /// <summary>Ile sekund minęło od końca ostatniego wybuchu (przed pierwszym – bardzo dużo).</summary>
    public float TimeSinceEruption => hasErupted && (phase == 1 || phase == 2)
        ? Mathf.Max(0f, inactiveTime - TimeToEruption) : float.MaxValue;

    private IEnumerator CycleRoutine()
    {
        while (true)
        {
            while (phaseRemaining > 0f)
            {
                phaseRemaining -= Time.deltaTime;
                yield return null;
            }

            float next;
            if (phase == 0 || phase == 3)
            {
                // 🔸 Faza nieaktywna (bezpieczna)
                SetActiveState(false);

                // 1 sekundę przed końcem fazy nieaktywnej – dźwięk ostrzegawczy
                if (inactiveTime > 1f && audioSource != null && warningSound != null)
                {
                    phase = 1;
                    next = inactiveTime - 1f;
                }
                else
                {
                    phase = 2;
                    next = inactiveTime;
                }
            }
            else if (phase == 1)
            {
                if (audioSource != null && warningSound != null)
                    audioSource.PlayOneShot(warningSound);
                phase = 2;
                next = 1f;
            }
            else
            {
                // 🔥 Faza aktywna (zabójcza)
                SetActiveState(true);
                hasErupted = true;
                phase = 3;
                next = activeTime;
            }

            phaseRemaining += next;
            if (next <= 0f)
            {
                phaseRemaining = 0f;
                yield return null;   // faza o zerowej długości trwa jedną klatkę
            }
        }
    }

    // --- Cofnij / Ponów: faza, czas i wygląd są już odtworzone – wznawiamy cykl ---
    public void OnUndoBeforeRestore() { }

    public void OnUndoRestored()
    {
        if (!Application.isPlaying || !isActiveAndEnabled || spriteRenderer == null) return;
        StartCoroutine(CycleRoutine());
    }

    private void SetActiveState(bool state)
    {
        isActive = state;
        spriteRenderer.sprite = state ? activeSprite : inactiveSprite;
    }

    void Update()
    {
        if (!Application.isPlaying || !isActive) return;
        if (GameHistory.IsPaused) return;   // gra stoi po cofnięciu

        // 🔍 Sprawdź, czy ktoś stoi na tym polu
        Collider2D hit = Physics2D.OverlapPoint(transform.position);
        if (hit != null)
        {
            Health hp = hit.GetComponent<Health>();
            if (hp != null)
            {
                hp.TakeDamage(hp.MaxHP); // natychmiastowa śmierć
                Debug.Log($"{hit.name} zginął na CyclicDeathTile ({transform.position})");
            }
        }
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = isActive ? Color.red : Color.green;
        Gizmos.DrawWireCube(transform.position, Vector3.one * 0.9f);
    }
}