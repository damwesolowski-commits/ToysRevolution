using System;
using System.Collections;
using UnityEngine;

/// <summary>
/// Pole rozbrojenia (prefab na mapie). Jednostka (żołnierz albo towarzysz), która wejdzie na pole
/// (także zepchnięta, teleportowana, wjeżdżająca po strzałkach), traci trzymaną broń.
/// Jednorazowe (reusable = false): pole znika po rozbrojeniu jednostki.
/// Wielorazowe (reusable = true): pole zostaje i rozbraja każdą kolejną jednostkę.
/// Jednostka bez broni nie uruchamia pola jednorazowego (pole zostaje).
/// </summary>
[RequireComponent(typeof(SpriteRenderer))]
public class DisarmField : MonoBehaviour, IUndoAware
{
    [Tooltip("Zaznaczone = pole wielorazowe (żółte, nigdy nie znika). Odznaczone = jednorazowe (niebieskie).")]
    public bool reusable = false;

    [Header("Wygląd (prototyp)")]
    [Tooltip("Pulsowanie poświaty: rozmiar (0 = bez zmiany rozmiaru)")]
    public float pulseScale = 0.05f;
    [Tooltip("Pulsowanie poświaty: przezroczystość (0 = bez zmiany)")]
    [Range(0f, 0.8f)] public float pulseAlpha = 0.25f;
    public float pulseSpeed = 2.2f;
    [Tooltip("Kolor drobnych iskier przy rozbrojeniu")]
    public Color burstColor = new Color(0.4f, 0.7f, 1f);

    /// <summary>Zdarzenie dla dźwięku/mowy „rozbrojenie postaci” (jednostka, pole).</summary>
    public static event Action<GameObject, DisarmField> Disarmed;

    [UndoIgnore] private SpriteRenderer sr;
    [UndoIgnore] private Vector3 baseScale;
    [UndoIgnore] private Color baseColor;
    [UndoIgnore] private bool hooked;
    [UndoIgnore] private bool cellKnown;
    [UndoIgnore] private Vector2Int cell;
    [UndoIgnore] private float phase;

    [SerializeField, UndoIgnore] private Sprite[] idleFrames;
    [SerializeField, UndoIgnore] private Sprite[] disarmFrames;
    private const float IdleFrameSeconds = 0.05f;
    private const float DisarmFrameSeconds = 0.04f;
    [UndoIgnore] private float disarmStartedAt = float.NegativeInfinity;
    [UndoIgnore] private bool spent;

    private void Awake()
    {
        sr = GetComponent<SpriteRenderer>();
        baseScale = transform.localScale;
        baseColor = sr.color;
        phase = UnityEngine.Random.value * 6.28f;
    }

    private void OnEnable()
    {
        spent = false;
        disarmStartedAt = float.NegativeInfinity;
        TryHook();
    }

    public void OnUndoBeforeRestore() => disarmStartedAt = float.NegativeInfinity;

    public void OnUndoRestored()
    {
        if (isActiveAndEnabled && idleFrames != null && idleFrames.Length > 0)
            sr.sprite = idleFrames[0];
    }

    private void OnDisable()
    {
        CancelInvoke(nameof(TryHook));
        if (hooked && TileLogicManager.Instance != null)
            TileLogicManager.Instance.OnUnitEnteredTile -= OnUnitEntered;
        hooked = false;
    }

    private void TryHook()
    {
        if (hooked) return;
        var tl = TileLogicManager.Instance;
        if (tl == null || tl.groundTilemap == null)
        {
            Invoke(nameof(TryHook), 0.1f);
            return;
        }
        cell = (Vector2Int)tl.groundTilemap.WorldToCell(transform.position);
        cellKnown = true;
        tl.OnUnitEnteredTile += OnUnitEntered;
        hooked = true;
    }

    private void Update()
    {
        if (idleFrames != null && idleFrames.Length > 0)
        {
            float elapsed = Time.time - disarmStartedAt;
            if (reusable && disarmFrames != null && elapsed < disarmFrames.Length * DisarmFrameSeconds)
                sr.sprite = disarmFrames[(int)(elapsed / DisarmFrameSeconds)];
            else
            {
                float idleTime = Mathf.Repeat(Time.time + phase, idleFrames.Length * IdleFrameSeconds);
                sr.sprite = idleFrames[Mathf.Min(idleFrames.Length - 1, (int)(idleTime / IdleFrameSeconds))];
            }
            return;
        }

        // delikatne pulsowanie poświaty dla prefabów bez klatek animacji
        float s = 0.5f + 0.5f * Mathf.Sin(Time.time * pulseSpeed + phase);
        if (pulseScale > 0f) transform.localScale = baseScale * (1f + pulseScale * s);
        if (pulseAlpha > 0f)
        {
            var c = baseColor;
            c.a = baseColor.a * (1f - pulseAlpha * (1f - s));
            sr.color = c;
        }
    }

    private void OnUnitEntered(GameObject unit, Vector2Int tile)
    {
        if (!cellKnown || tile != cell || unit == null) return;
        if (!isActiveAndEnabled || spent) return;

        var inv = unit.GetComponent<UnitInventory>();
        if (inv == null || inv.EquippedWeapon == null) return;   // nie ma czego zabierać

        // Jetpack lecący nad tym polem nie „wchodzi” na nie
        var jet = unit.GetComponent<JetpackFlyer>();
        if (jet != null && jet.IsFlyingOver(tile)) return;

        // Rozbrojenie (przy „Cofnij” broń wraca razem ze stanem jednostki)
        if (!reusable) spent = true;
        inv.ClearWeapon();

        if (disarmFrames == null || disarmFrames.Length == 0)
        {
            ProtoFx.Burst(unit.transform.position, burstColor, Color.white, 14, 1.5f, 0.1f, 0.5f, 2004);
        }
        else if (reusable)
        {
            disarmStartedAt = Time.time;
            sr.sprite = disarmFrames[0];
        }
        else
        {
            // Pole przestaje działać od razu, a efekt może dokończyć zanikanie niezależnie od niego.
            var effect = ProtoFx.Make("Disarm fade", disarmFrames[0], transform.position,
                transform.lossyScale, sr.color, sr.sortingOrder, sr.sortingLayerName);
            effect.sharedMaterial = sr.sharedMaterial;
            effect.maskInteraction = sr.maskInteraction;
            effect.flipX = sr.flipX;
            effect.flipY = sr.flipY;
            effect.transform.rotation = transform.rotation;
            ProtoFx.Host.StartCoroutine(PlayDisarmEffect(effect, disarmFrames));
        }
        Disarmed?.Invoke(unit, this);

        if (!reusable)
            GameHistory.Retire(gameObject);
    }
    private static IEnumerator PlayDisarmEffect(SpriteRenderer effect, Sprite[] frames)
    {
        float start = Time.time;
        while (effect != null)
        {
            int frame = (int)((Time.time - start) / DisarmFrameSeconds);
            if (frame >= frames.Length)
            {
                Destroy(effect.gameObject);
                yield break;
            }
            effect.sprite = frames[frame];
            yield return null;
        }
    }
}
