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

    [Tooltip("Zestaw par dla podłoża, np. Forest. Brak zestawu używa obrazków powyżej.")]
    public HoleAppearanceSet appearanceSet;

    // Pole jest zapisywane również przez GameHistory: wczytanie i cofanie nie losuje ponownie.
    [SerializeField, HideInInspector] private int appearanceVariantIndex = -1;
    public int AppearanceVariantIndex => appearanceVariantIndex;

    private SpriteRenderer sr;
    private bool isOpen;
    private Vector2Int cell;

    // Rejestr dziur po polach siatki – po to, żeby Budowniczy mógł znaleźć dziurę pod kursorem
    private static readonly Dictionary<Vector2Int, Hole> Registry = new();

    public bool IsOpen => isOpen;

    public static Hole GetAt(Vector2Int cell)
    {
        // kopiec odkopany razem z ukrytym przedmiotem jest odłożony (nieaktywny) – nie liczy się
        return Registry.TryGetValue(cell, out var h) && h != null && h.isActiveAndEnabled ? h : null;
    }

    internal void ConfigureAppearance(HoleAppearanceSet selected, int objectId)
    {
        if (selected == null) return;
        appearanceSet = selected;

        // Etap z pliku i edytor map: wariant jest ustalony już tutaj (Start losuje tylko w scenach zbudowanych ręcznie).
        appearanceVariantIndex = selected.PickVariant(appearanceVariantIndex, objectId);
        if (selected.TryGetVariant(appearanceVariantIndex, out var variant))
            GetComponent<SpriteRenderer>().sprite = startOpen ? variant.open : variant.buried;
    }

    private void Awake()
    {
        sr = GetComponent<SpriteRenderer>();
    }

    private void Start()
    {
        isOpen = startOpen;
        ApplyVisual();

        var tl = TileLogicManager.Instance;
        if (tl == null || tl.groundTilemap == null) return;

        cell = (Vector2Int)tl.groundTilemap.WorldToCell(transform.position);
        Registry[cell] = this;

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

    /// <summary>
    /// Kopiec (zasypana dziura) z ukrytym przedmiotem: Budowniczy go odkopuje → kopiec znika (pole zwykłe),
    /// a na polu pojawia się przedmiot (HiddenItems). False = nie ma tu ukrytego przedmiotu.
    /// </summary>
    public bool TryDigOutHiddenItem()
    {
        if (isOpen || !HiddenItems.Has(cell)) return false;
        var tl = TileLogicManager.Instance;
        GameHistory.Retire(gameObject);   // „Cofnij” przywróci kopiec
        if (tl != null)
        {
            var c3 = new Vector3Int(cell.x, cell.y, 0);
            tl.SetOpenHole(c3, false);
            GraphCellUpdater.OnCellChanged(tl, c3);
        }
        HiddenItems.Reveal(cell);
        return true;
    }

    private void ApplyVisual()
    {
        if (sr == null) return;
        var s = isOpen ? openSprite : buriedSprite;
        if (appearanceSet != null)
        {
            // Wyboru dokonujemy tylko raz, nigdy przy samej zmianie stanu dziury.
            if (!appearanceSet.TryGetVariant(appearanceVariantIndex, out var variant))
            {
                appearanceVariantIndex = appearanceSet.ChooseVariant();
                appearanceSet.TryGetVariant(appearanceVariantIndex, out variant);
            }
            if (variant.IsComplete) s = isOpen ? variant.open : variant.buried;
        }
        if (s != null) sr.sprite = s;
    }
}
