using UnityEngine;
using System.Collections;

[ExecuteAlways] // Dzięki temu Cycle Time aktualizuje się też w edytorze
public class BridgeCyclic : MonoBehaviour, IUndoAware
{
    [Header("Czas działania mostu (prędkość jednostki 0,6 sek/pole")]

    [Tooltip("Opóźnienie przed rozpoczęciem pierwszego cyklu (w sekundach)")]
    public float delayTime = 0f;

    [Tooltip("Całkowity czas jednego cyklu (Visible + Hidden)")]
    [SerializeField, ReadOnlyInspector]
    private float cycleTime;

    [Tooltip("Czas, przez jaki most pozostaje widoczny (w sekundach)")]
    public float visibleTime = 2.0f;

    [Tooltip("Czas, przez jaki most pozostaje ukryty (w sekundach)")]
    public float hiddenTime = 3.5f;

    [Header("Efekty")]
    [Tooltip("Dźwięk odtwarzany przy otwieraniu/zamykaniu mostu")]
    public AudioClip bridgeSound;

    [SerializeField, UndoIgnore] private Sprite[] chasmTrapdoorFrames;
    [SerializeField] private Sprite[] submersionFrames;
    [SerializeField] private Sprite[] emergenceFrames;

    private const float SubmersionSeconds = 0.34f;
    private const float EmergenceSeconds = 0.37f;
    private const float TrapdoorSeconds = 0.375f;

    private float submersion;
    private SpriteRenderer spriteRenderer;
    private AudioSource audioSource;
    private bool isVisible = true; // zawsze zaczyna jako widoczny
    private Vector3 bridgeWorldPos;

    void OnValidate()
    {
        // Automatycznie przelicz Cycle Time przy każdej zmianie w Inspectorze
        cycleTime = visibleTime + hiddenTime;
    }

    void Start()
    {
        spriteRenderer = GetComponent<SpriteRenderer>();
        if (spriteRenderer == null)
        {
            Debug.LogError("❌ BridgeCyclic: Brak SpriteRenderer!");
            return;
        }

        audioSource = GetComponent<AudioSource>();
        if (audioSource == null)
        {
            Debug.LogWarning("⚠️ BridgeCyclic: Brak AudioSource – dźwięk nie zostanie odtworzony.");
        }

        // zapamiętaj pozycję mostu
        bridgeWorldPos = transform.position;

        // ustaw stan początkowy (zawsze widoczny)
        isVisible = true;
        submersion = 0f;
        ApplyVisual();
        ApplyState();

        // uruchom cykl po opóźnieniu
        cycleStarted = false;
        phaseRemaining = delayTime;
        StartCoroutine(CycleBridge());
    }

    // Czas do końca bieżącej fazy trzymamy w polach (a nie w korutynie), żeby „Cofnij” mogło wznowić cykl.
    private bool cycleStarted;       // opóźnienie startowe już minęło
    private float phaseRemaining;    // ile zostało do przełączenia mostu

    private IEnumerator CycleBridge()
    {
        if (!cycleStarted)
        {
            while (phaseRemaining > 0f)
            {
                phaseRemaining -= Time.deltaTime;
                yield return null;
            }
            cycleStarted = true;
            phaseRemaining = isVisible ? visibleTime : hiddenTime;
        }

        while (true)
        {
            while (phaseRemaining > 0f)
            {
                phaseRemaining -= Time.deltaTime;
                yield return null;
            }

            ToggleBridge();

            float next = isVisible ? visibleTime : hiddenTime;
            phaseRemaining += next;
            if (next <= 0f)
            {
                phaseRemaining = 0f;
                yield return null;   // faza o zerowej długości trwa jedną klatkę
            }
        }
    }

    // --- Cofnij / Ponów: stan mostu i czas do przełączenia są już odtworzone – wznawiamy cykl ---
    public void OnUndoBeforeRestore() { }

    public void OnUndoRestored()
    {
        if (!Application.isPlaying || !isActiveAndEnabled || spriteRenderer == null) return;
        ApplyVisual();
        StartCoroutine(CycleBridge());
    }

    private void ToggleBridge()
    {
        isVisible = !isVisible;
        ApplyState();

        if (audioSource != null && bridgeSound != null)
        {
            audioSource.PlayOneShot(bridgeSound);
        }
    }

    private void ApplyState()
    {
        if (spriteRenderer == null) return;

        ApplyVisual();

        // Aktualizujemy neutralizację deadly tiles
        if (TileLogicManager.Instance != null)
        {
            TileLogicManager.Instance.SetTileNeutralized(bridgeWorldPos, isVisible);

            // Przelicz karę ruchu pola w grafie A*: wysunięty most = zwykłe pole (trasa może prowadzić przez niego),
            // schowany = znów woda/przepaść (trasa go omija). Bez tego A* zostawał przy starej karze.
            if (GraphPenaltySetter.Instance != null)
                GraphPenaltySetter.Instance.RefreshPenaltyAtPosition(bridgeWorldPos);

            // Gdy most znika → od razu wymuś sprawdzenie kto stoi na polu
            if (!isVisible)
            {
                Vector3Int cell = Vector3Int.FloorToInt(bridgeWorldPos);
                TileLogicManager.Instance.RefreshTileLogic(cell);
            }
            // 🟫 Sprawdź skrzynie na tym samym polu co most (bez użycia fizyki)
            Vector3Int bridgeCell = TileLogicManager.Instance.groundTilemap.WorldToCell(bridgeWorldPos);

            foreach (var chest in GameObject.FindGameObjectsWithTag("Chest"))
            {
                Vector3Int chestCell = TileLogicManager.Instance.groundTilemap.WorldToCell(chest.transform.position);
                if (chestCell == bridgeCell)
                {
                    TileLogicManager.Instance.HandleUnitOnTile(chest);
                }
            }
        }
    }

    private void Update()
    {
        if (!Application.isPlaying || GameHistory.IsPaused || spriteRenderer == null) return;

        float target = isVisible ? 0f : 1f;
        if (submersion == target) return;
        Sprite[] frames = CurrentFrames(out bool trapdoor);
        if (frames == null || frames.Length == 0) return;

        float phaseLength = isVisible ? visibleTime : hiddenTime;
        float transition = trapdoor ? TrapdoorSeconds : (isVisible ? EmergenceSeconds : SubmersionSeconds);
        float duration = Mathf.Clamp(phaseLength, 0.01f, transition);
        submersion = Mathf.MoveTowards(submersion, target, Time.deltaTime / duration);
        ApplyVisualFrame(frames);
    }

    private Sprite[] CurrentFrames(out bool trapdoor)
    {
        var terrain = TileLogicManager.Instance;
        trapdoor = chasmTrapdoorFrames != null && chasmTrapdoorFrames.Length > 0 &&
            terrain != null && terrain.IsChasmAt(bridgeWorldPos);

        // The chasm animation uses the same frames in reverse for closing.
        if (trapdoor) return chasmTrapdoorFrames;
        if (submersionFrames == null || submersionFrames.Length == 0) return submersionFrames;
        return isVisible && emergenceFrames != null && emergenceFrames.Length > 0
            ? emergenceFrames
            : submersionFrames;
    }

    private void ApplyVisual()
    {
        ApplyVisualFrame(CurrentFrames(out _));
    }

    private void ApplyVisualFrame(Sprite[] frames)
    {
        if (spriteRenderer == null) return;
        Color color = spriteRenderer.color;
        if (frames != null && frames.Length > 0)
        {
            int index = Mathf.RoundToInt(submersion * (frames.Length - 1));
            spriteRenderer.sprite = frames[index];
            color.a = 1f;
        }
        else
        {
            color.a = isVisible ? 1f : 0.2f;
        }
        spriteRenderer.color = color;
    }

    void OnDrawGizmosSelected()
    {
        // dla ułatwienia testów w edytorze
        Gizmos.color = isVisible ? Color.green : Color.red;
        Gizmos.DrawWireCube(transform.position, Vector3.one * 0.9f);
    }
}

// 🔒 Klasa pomocnicza, by pole Cycle Time było tylko do odczytu w Inspectorze
public class ReadOnlyInspectorAttribute : PropertyAttribute { }

#if UNITY_EDITOR
[UnityEditor.CustomPropertyDrawer(typeof(ReadOnlyInspectorAttribute))]
public class ReadOnlyInspectorDrawer : UnityEditor.PropertyDrawer
{
    public override void OnGUI(Rect position, UnityEditor.SerializedProperty property, GUIContent label)
    {
        GUI.enabled = false;
        UnityEditor.EditorGUI.PropertyField(position, property, label);
        GUI.enabled = true;
    }
}
#endif
