using System;
using UnityEngine;

/// <summary>
/// Pole rozbrojenia (prefab na mapie). Jednostka (żołnierz albo towarzysz), która wejdzie na pole
/// (także zepchnięta, teleportowana, wjeżdżająca po strzałkach), traci trzymaną broń.
/// Jednorazowe (reusable = false): pole znika po rozbrojeniu jednostki.
/// Wielorazowe (reusable = true): pole zostaje i rozbraja każdą kolejną jednostkę.
/// Jednostka bez broni nie uruchamia pola jednorazowego (pole zostaje).
/// Grafika jest tymczasowa: wystarczy podmienić sprite w prefabie (Disarm_Single / Disarm_Reusable).
/// </summary>
[RequireComponent(typeof(SpriteRenderer))]
public class DisarmField : MonoBehaviour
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

    private void Awake()
    {
        sr = GetComponent<SpriteRenderer>();
        baseScale = transform.localScale;
        baseColor = sr.color;
        phase = UnityEngine.Random.value * 6.28f;
    }

    private void OnEnable() { TryHook(); }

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
        // delikatne pulsowanie poświaty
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
        if (!isActiveAndEnabled) return;

        var inv = unit.GetComponent<UnitInventory>();
        if (inv == null || inv.EquippedWeapon == null) return;   // nie ma czego zabierać

        // Jetpack lecący nad tym polem nie „wchodzi” na nie
        var jet = unit.GetComponent<JetpackFlyer>();
        if (jet != null && jet.IsFlyingOver(tile)) return;

        // Rozbrojenie (przy „Cofnij” broń wraca razem ze stanem jednostki)
        inv.ClearWeapon();

        ProtoFx.Burst(unit.transform.position, burstColor, Color.white, 14, 1.5f, 0.1f, 0.5f, 2004);
        Disarmed?.Invoke(unit, this);

        if (!reusable)
            GameHistory.Retire(gameObject);
    }
}
