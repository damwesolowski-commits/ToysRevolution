using UnityEngine;
using UnityEngine.Tilemaps;
using UnityEngine.InputSystem;
using System.Collections;

public class TileCursorController : MonoBehaviour
{
    [Header("Po kliknięciu na tę warstwę Ping Effect będzie miał czerwony kolor")]
    [SerializeField] private LayerMask enemyLayers;

    [Header("References")]
    [SerializeField] private Camera mainCamera;
    [SerializeField] private Tilemap groundTilemap;
    [SerializeField] private InputActionReference rightClickAction; // <Mouse>/rightButton
    [SerializeField] private GameObject pingRingPrefab;             // Prefab efektu ping
    [SerializeField] private GameObject cursorPrefab;               // Prefab kursora (np. TileCursorRing)

    [Header("Settings")]
    [SerializeField] private float zOffset = -0.01f;
    [SerializeField] private bool useRawMouseFallback = true;       // nasłuchuje PPM bez Input Actions
    [SerializeField] private Color abilityColor = new Color(1f, 0.55f, 0f, 1f); // pomarańczowy, gdy można użyć zdolności broni
    [SerializeField] private Color attackColor = new Color(0.95f, 0.15f, 0.12f, 1f); // czerwony, gdy pod kursorem jest wróg

    private SpriteRenderer _cursorSr;
    private Color _cursorBaseColor = Color.white;

    private InputAction _clickAction;
    private GameObject _cursorInstance;
    private Vector3 _pingBaseScale = Vector3.one;                   // skala dopasowana do kafla

    private void OnEnable()
    {
        if (rightClickAction == null) return;

        _clickAction = rightClickAction.action;
        if (_clickAction == null) return;

        _clickAction.started += OnPointerDown;
        _clickAction.canceled += OnPointerUp;
        _clickAction.Enable();
    }

    private void OnDisable()
    {
        if (_clickAction == null) return;

        _clickAction.started -= OnPointerDown;
        _clickAction.canceled -= OnPointerUp;
        _clickAction.Disable();
    }

    private void Start()
    {
        // Tworzymy instancję kursora prefab
        if (cursorPrefab != null && groundTilemap != null)
        {
            _cursorInstance = Instantiate(cursorPrefab, transform);
            _cursorInstance.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);

            // dopasowanie rozmiaru do kafla
            var sr = _cursorInstance.GetComponent<SpriteRenderer>();
            _cursorSr = sr;
            if (sr != null) _cursorBaseColor = sr.color;
            if (sr != null && sr.sprite != null)
            {
                Vector2 cell = groundTilemap.layoutGrid.cellSize;
                Vector2 spriteSize = sr.sprite.bounds.size;
                if (spriteSize.x > 0.0001f && spriteSize.y > 0.0001f)
                {
                    _cursorInstance.transform.localScale = new Vector3(
                        cell.x / spriteSize.x,
                        cell.y / spriteSize.y,
                        1f
                    );
                }
            }
        }

        // dopasowanie pingu do kafla
        if (pingRingPrefab != null && groundTilemap != null)
        {
            var psr = pingRingPrefab.GetComponent<SpriteRenderer>();
            if (psr != null && psr.sprite != null)
            {
                Vector2 cell = groundTilemap.layoutGrid.cellSize;
                Vector2 pingSize = psr.sprite.bounds.size;
                if (pingSize.x > 0.0001f && pingSize.y > 0.0001f)
                {
                    _pingBaseScale = new Vector3(
                        cell.x / pingSize.x,
                        cell.y / pingSize.y,
                        1f
                    );
                }
            }
        }
    }

    private void Update()
    {
        // Ukrywanie kursora podczas przeciągania zaznaczenia i nad panelem gry (tam działa stan hover portretów)
        if ((SelectionManager.Instance != null && SelectionManager.Instance.IsDragging()) || GameHud.IsPointerOverUi())
        {
            if (_cursorInstance != null)
                _cursorInstance.SetActive(false);

            return;
        }
        else if (_cursorInstance != null && !_cursorInstance.activeSelf)
        {
            _cursorInstance.SetActive(true);
        }

        // pomarańczowy kolor, gdy na tym polu można użyć zdolności broni
        if (_cursorSr != null)
            _cursorSr.color = AbilityCursor.AbilityAvailable ? abilityColor
                            : AbilityCursor.Current == AbilityCursor.Kind.Attack ? attackColor
                            : _cursorBaseColor;

        // ruch kursora po siatce
        if (mainCamera != null && groundTilemap != null)
        {
            Vector2 mouseScreen = Mouse.current != null
                ? Mouse.current.position.ReadValue()
                : Vector2.zero;

            Ray ray = mainCamera.ScreenPointToRay(mouseScreen);
            Plane plane = new Plane(
                Vector3.forward,
                new Vector3(0, 0, groundTilemap.transform.position.z)
            );

            if (plane.Raycast(ray, out float distance))
            {
                transform.position = GetCursorCenter(ray.GetPoint(distance));
            }
        }

        // LPM na polu, na którym można użyć zdolności broni (kursor pomarańczowy) = rozkaz: pomarańczowy ping
        if (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame && AbilityCursor.AbilityAvailable)
            SpawnPingEffect(abilityColor);

        // fallback na czysty PPM (bez Input Actions)
        if (useRawMouseFallback && Mouse.current != null)
        {
            if (Mouse.current.rightButton.wasPressedThisFrame)
                OnPointerDown(default);

            if (Mouse.current.rightButton.wasReleasedThisFrame)
                OnPointerUp(default);
        }
    }

    private Vector3 GetCursorCenter(Vector3 worldPosition)
    {
        // The ground artwork can be shifted independently of the gameplay grid.
        Grid grid = groundTilemap.layoutGrid;
        Vector3 center = grid.GetCellCenterWorld(grid.WorldToCell(worldPosition));
        center.z = groundTilemap.transform.position.z + zOffset;
        return center;
    }

    private void OnPointerDown(InputAction.CallbackContext ctx)
    {
        if (_cursorInstance != null)
            _cursorInstance.SetActive(false);
    }

    private void OnPointerUp(InputAction.CallbackContext ctx)
    {
        if (_cursorInstance != null)
            _cursorInstance.SetActive(true);

        if (SelectionManager.Instance != null &&
            SelectionManager.Instance.HasSelectedUnits())
        {
            SpawnPingEffect();
        }
    }

    private bool IsEnemyOnCursorTile()
    {
        // Cursor jest ustawiony w centrum kafelka, więc bierzemy jego pozycję
        Vector2 pos2D = new Vector2(transform.position.x, transform.position.y);

        // Sprawdzamy, czy na tym punkcie jest collider z warstwy enemyLayers
        Collider2D hit = Physics2D.OverlapPoint(pos2D, enemyLayers);
        return hit != null;
    }

    private void SpawnPingEffect(Color? tint = null)
    {
        if (pingRingPrefab == null) return;
        if (GameHud.IsPointerOverUi() || GameHud.BlocksWorldInput) return;   // klik w panel gry to nie rozkaz

        GameObject ping = Instantiate(pingRingPrefab, transform.position, Quaternion.identity);
        ping.transform.localScale = _pingBaseScale;

        var sr = ping.GetComponent<SpriteRenderer>();
        if (sr != null)
        {
            // 🔴 Jeśli na tym kafelku stoi Enemy → czerwony
            // 🟩 w przeciwnym wypadku → zielony (ruch)
            if (tint.HasValue)
                sr.color = tint.Value;          // rozkaz zdolnością broni (LPM): pomarańczowy
            else if (IsEnemyOnCursorTile())
                sr.color = Color.red;
            else
                sr.color = Color.green;
        }

        StartCoroutine(PingPulse(ping));
    }

    private IEnumerator PingPulse(GameObject ping)
    {
        SpriteRenderer pingSR = ping.GetComponent<SpriteRenderer>();
        float duration = 0.3f;
        float elapsed = 0f;

        const float startFactor = 1.0f;
        const float endFactor = 0.2f;

        Color baseColor = pingSR != null ? pingSR.color : Color.white;

        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);

            float factor = Mathf.Lerp(
                startFactor,
                endFactor,
                Mathf.SmoothStep(0f, 1f, t)
            );
            ping.transform.localScale = _pingBaseScale * factor;

            if (pingSR != null)
            {
                Color c = baseColor;
                c.a = Mathf.Lerp(1f, 0f, t);
                pingSR.color = c;
            }

            yield return null;
        }

        Destroy(ping);
    }
}
