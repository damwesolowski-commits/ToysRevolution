using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Dziura na mapie (prefab). Otwarta dziura zabija jednostkę, która na nią wejdzie; zasypana to zwykłe pole.
/// Budowniczy zasypuje otwartą dziurę i odkopuje zasypaną (BuilderBuilder wywołuje Toggle()).
/// </summary>
[RequireComponent(typeof(SpriteRenderer))]
public class Hole : MonoBehaviour
{
    [Header("Stan na starcie")]
    [Tooltip("Zaznaczone = otwarta dziura (śmiertelna), odznaczone = zasypana")]
    public bool startOpen = true;

    [Header("Wygląd")]
    public Sprite openSprite;     // Hole_sprites_unburied (otwarta)
    public Sprite buriedSprite;   // Hole_sprites_buried (zasypana)

    private SpriteRenderer sr;
    private bool isOpen;
    private Vector2Int cell;

    // Rejestr dziur po polach siatki – po to, żeby Budowniczy mógł znaleźć dziurę pod kursorem
    private static readonly Dictionary<Vector2Int, Hole> Registry = new();

    public bool IsOpen => isOpen;

    public static Hole GetAt(Vector2Int cell)
    {
        return Registry.TryGetValue(cell, out var h) && h != null ? h : null;
    }

    private void Awake()
    {
        sr = GetComponent<SpriteRenderer>();
    }

    private void Start()
    {
        var tl = TileLogicManager.Instance;
        if (tl == null || tl.groundTilemap == null) return;

        cell = (Vector2Int)tl.groundTilemap.WorldToCell(transform.position);
        Registry[cell] = this;

        isOpen = startOpen;
        ApplyVisual();
        tl.SetOpenHole(new Vector3Int(cell.x, cell.y, 0), isOpen);

        // Graf A* dostaje dane startowe dopiero po jego skanie, więc odświeżamy pole chwilę po starcie
        StartCoroutine(RefreshAfterStart(tl));
    }

    private IEnumerator RefreshAfterStart(TileLogicManager tl)
    {
        yield return new WaitForSeconds(0.3f);
        if (this != null && tl != null)
            GraphCellUpdater.OnCellChanged(tl, new Vector3Int(cell.x, cell.y, 0));
    }

    private void OnDestroy()
    {
        if (Registry.TryGetValue(cell, out var h) && h == this)
            Registry.Remove(cell);

        var tl = TileLogicManager.Instance;
        if (tl != null) tl.SetOpenHole(new Vector3Int(cell.x, cell.y, 0), false);
    }

    /// <summary>Zasypuje otwartą dziurę albo odkopuje zasypaną.</summary>
    public void Toggle()
    {
        var tl = TileLogicManager.Instance;
        if (tl == null) return;

        isOpen = !isOpen;
        ApplyVisual();

        var c3 = new Vector3Int(cell.x, cell.y, 0);
        tl.SetOpenHole(c3, isOpen);
        GraphCellUpdater.OnCellChanged(tl, c3);
    }

    private void ApplyVisual()
    {
        if (sr == null) return;
        var s = isOpen ? openSprite : buriedSprite;
        if (s != null) sr.sprite = s;
    }
}
