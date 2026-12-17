using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public abstract class TeleportBase : MonoBehaviour, IUndoAware
{
    [Header("Group Settings")]
    public int groupId;

    [Header("Teleport Visuals")]
    public Sprite idleSprite;
    public Sprite activeSprite;

    [Header("Teleport Sounds")]
    public AudioClip enterSound;
    public AudioClip exitSound;

    protected SpriteRenderer spriteRenderer;
    protected AudioSource audioSource;
    private readonly List<GameObject> occupants = new();

    // 🔹 Każdy konkretny teleport wskaże SWÓJ rejestr (BiDirectional / OneWay / OneTime)
    protected abstract TeleportRegistryBase Registry { get; }

    protected virtual void Awake()
    {
        spriteRenderer = GetComponent<SpriteRenderer>();
        audioSource = GetComponent<AudioSource>();

        if (spriteRenderer != null && idleSprite != null)
            spriteRenderer.sprite = idleSprite;
    }

    // ───────────────────────────────
    // 🔹 Wywoływane przez TileLogicManager
    // ───────────────────────────────
    public void HandleTeleport(GameObject unit)
    {
        if (!isActiveAndEnabled) return;   // zużyty teleport jednorazowy jest odłożony (nieaktywny)
        if (!CanTeleportFromThis()) return;

        StartCoroutine(TeleportRoutine(unit));
    }

    public void HandleUnitStepOn(GameObject unit)
    {
        // Jeśli jednostka już stoi na teleporcie → NIE uruchamiamy teleportu
        if (occupants.Contains(unit))
            return;

        occupants.Add(unit);

        // Dopiero teraz pozwalamy na teleport
        HandleTeleport(unit);
    }

    public void HandleUnitStepOff(GameObject unit)
    {
        if (occupants.Contains(unit))
            occupants.Remove(unit);
    }

    public void RegisterOccupantSilently(GameObject unit)
    {
        // Dodaj jednostkę do listy, ale NIE uruchamiaj teleportu
        if (unit == null) return;

        if (!occupants.Contains(unit))
            occupants.Add(unit);
    }

    /// <summary>
    /// Zabija wszystkie jednostki stojące na polu wyjścia (poza teleportowaną).
    /// </summary>
    protected void KillUnitsStandingOnExit(Vector3 exitPos, GameObject teleportingUnit)
    {
        var hits = Physics2D.OverlapPointAll(exitPos);

        foreach (var hit in hits)
        {
            if (hit == null) continue;
            var other = hit.gameObject;

            if (other == teleportingUnit)
                continue;

            var hp = other.GetComponent<Health>();
            if (hp == null)
                continue;

            if (occupants.Contains(other))
                occupants.Remove(other);

            hp.TakeDamage(hp.MaxHP);
        }
    }

    // 🔹 Domyślnie KAŻDY teleport może być wyjściem
    public virtual bool CanBeExit()
    {
        return true;
    }

    // Teleportacje w toku trzymamy w polach (a nie w korutynie), żeby „Cofnij” mogło je dokończyć.
    protected class PendingTeleport
    {
        public GameObject unit;
        public SpriteRenderer[] renders;
        public bool[] wasEnabled;
        public bool playerWasSelected;
        public float remaining;          // ile zostało do pojawienia się jednostki na wyjściu
    }
    private readonly List<PendingTeleport> pending = new List<PendingTeleport>();

    protected virtual IEnumerator TeleportRoutine(GameObject unit)
    {
        // 1) Czy jednostka była zaznaczona? (do kamery)
        bool playerWasSelected = false;
        SelectableHighlight highlight = unit.GetComponent<SelectableHighlight>();
        if (unit.CompareTag("Player") && highlight != null && highlight.IsSelected)
            playerWasSelected = true;

        // 2) Zmień sprite na aktywny
        if (spriteRenderer != null && activeSprite != null)
            spriteRenderer.sprite = activeSprite;

        // 3) Dźwięk wejścia
        PlaySound(enterSound);

        // 4) Zniknij jednostkę
        GridMover mover = unit.GetComponent<GridMover>();
        if (mover != null) mover.enabled = false;

        // 🔹 Zapamiętaj stan wszystkich SpriteRendererów
        SpriteRenderer[] renders = unit.GetComponentsInChildren<SpriteRenderer>();
        bool[] wasEnabled = new bool[renders.Length];

        for (int i = 0; i < renders.Length; i++)
        {
            wasEnabled[i] = renders[i].enabled;
            renders[i].enabled = false;
        }

        // 5) 2 sekundy, potem wyjście
        var p = new PendingTeleport
        {
            unit = unit, renders = renders, wasEnabled = wasEnabled,
            playerWasSelected = playerWasSelected, remaining = 2f
        };
        pending.Add(p);
        yield return FinishTeleport(p);
    }

    private IEnumerator FinishTeleport(PendingTeleport p)
    {
        while (p.remaining > 0f)
        {
            p.remaining -= Time.deltaTime;
            yield return null;
        }
        pending.Remove(p);

        GameObject unit = p.unit;
        if (unit == null) yield break;
        GridMover mover = unit.GetComponent<GridMover>();
        if (mover == null) yield break;

        // 6) Pobierz rejestr odpowiedni dla TEGO typu teleportu
        var registry = Registry;
        if (registry == null)
        {
            Debug.LogWarning($"[{GetType().Name}] Brak rejestru teleportów w scenie.");
            yield break;
        }

        // 7) Wybierz inny teleport z tej samej grupy (ale tylko tego samego typu)
        TeleportBase target = registry.GetRandomTargetTeleport(this);

        if (target == null)
        {
            Debug.LogWarning($"Teleport group {groupId} has no other teleports!");
            yield break;
        }

        Vector3 exitPos = target.GetExitCenter();

        // Najpierw zabij jednostki stojące na polu wyjściowym (Player/Enemy)
        target.KillUnitsStandingOnExit(exitPos, unit);

        // 🔁 Przenieś „zajęcie” z teleportu źródłowego na docelowy
        HandleUnitStepOff(unit);
        target.RegisterOccupantSilently(unit);

        // 8) Teleportuj
        mover.TeleportTo(exitPos);

        // 9) Kamera tylko jeśli Player był zaznaczony
        if (p.playerWasSelected && unit.CompareTag("Player"))
            FocusCamera(exitPos);

        // 10) Przywróć poprzedni stan rendererów
        for (int i = 0; i < p.renders.Length; i++)
        {
            if (p.renders[i] != null)
                p.renders[i].enabled = p.wasEnabled[i];
        }

        // 11) Włącz ruch
        mover.enabled = true;

        // 12) Dźwięk wyjścia
        PlaySound(exitSound);

        // 13) To, co klasa pochodna robi po teleportacji (musi być przed zniknięciem teleportu jednorazowego)
        AfterTeleport(unit);

        // 14) Jednorazowy teleport znika po użyciu (odkładany, żeby „Cofnij” mogło go przywrócić)
        if (IsOneTime())
        {
            GameHistory.Retire(gameObject);
        }
        else
        {
            // powrót do idle
            if (spriteRenderer != null && idleSprite != null)
                spriteRenderer.sprite = idleSprite;
        }
    }

    /// <summary>Wołane tuż po przeniesieniu jednostki na wyjście (dla klas pochodnych).</summary>
    protected virtual void AfterTeleport(GameObject unit) { }

    // --- Cofnij / Ponów: teleportacje trwające w chwili zapisu kończą się po pozostałym czasie ---
    public virtual void OnUndoBeforeRestore() { }

    public virtual void OnUndoRestored()
    {
        if (!isActiveAndEnabled || pending.Count == 0) return;
        foreach (var p in pending.ToArray())
            StartCoroutine(FinishTeleport(p));
    }

    // ───────────────────────────────
    // Pomocnicze
    // ───────────────────────────────

    protected void PlaySound(AudioClip clip)
    {
        if (clip == null) return;

        if (audioSource == null)
        {
            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
        }

        audioSource.PlayOneShot(clip);
    }

    public Vector3 GetExitCenter()
    {
        return new Vector3(
            Mathf.Floor(transform.position.x) + 0.5f,
            Mathf.Floor(transform.position.y) + 0.5f,
            0f
        );
    }

    protected void FocusCamera(Vector3 newPos)
    {
        Camera cam = Camera.main;
        if (cam == null) return;

        Vector3 camPos = cam.transform.position;
        camPos.x = newPos.x;
        camPos.y = newPos.y;
        cam.transform.position = camPos;
    }

    // ───────────────────────────────
    // 🔸 Abstrakcje do nadpisania
    // ───────────────────────────────
    protected abstract bool CanTeleportFromThis(); // np. OneTime_Exit blokuje wejście
    protected abstract bool IsOneTime();
}
