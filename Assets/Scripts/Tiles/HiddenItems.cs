using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// UKRYTE PRZEDMIOTY: przedmiot schowany w kopcu (zasypanej dziurze) albo pod skałą.
///  - Budowniczy odkopuje kopiec z przedmiotem → kopiec znika, pole jest zwykłe, przedmiot leży na tym polu
///    (kopiec bez przedmiotu działa jak dotąd: odkopanie otwiera dziurę).
///  - Kilof rozbija skałę albo wybuch TNT / dynamitu ją niszczy → przedmiot pojawia się na tym polu.
/// Przedmiot = dowolny prefab, który leży na mapie i da się podnieść (broń, przybór, pudełko, gwiazdka, kawałek mapy, kod...).
///
/// Jeden obiekt na scenę („HiddenItems”). Ustawia się go w oknie „Toys Revolution → Ukryte przedmioty”
/// (wybór przedmiotu i klik w kopiec albo skałę w oknie Scene). Stan (co już odsłonięte) jest w polach,
/// więc „Cofnij” i zapis gry działają same.
/// </summary>
public class HiddenItems : MonoBehaviour
{
    [System.Serializable]
    public class Entry
    {
        public Vector2Int cell;
        public GameObject prefab;
    }

    // ustawienia mapy (nie zmieniają się w trakcie gry, więc „Cofnij” i zapis ich nie dotykają)
    [UndoIgnore] public List<Entry> entries = new List<Entry>();

    // stan gry: pola, na których przedmiot już się pojawił („Cofnij” i zapis gry odtwarzają tę listę)
    private List<Vector2Int> revealedCells = new List<Vector2Int>();

    private static HiddenItems instance;

    public static HiddenItems Instance
    {
        get
        {
            if (instance == null) instance = FindAnyObjectByType<HiddenItems>();
            return instance;
        }
    }

    private void Awake()
    {
        instance = this;
    }

    private void Start()
    {
        // ukryte kawałki mapy, gwiazdki i tajemny kod liczą się do celów etapu od początku
        // (inaczej etap mógłby się skończyć, zanim gracz znajdzie schowany kawałek mapy)
        foreach (var e in entries)
        {
            if (e == null || e.prefab == null || revealedCells.Contains(e.cell)) continue;
            if (e.prefab.GetComponentInChildren<MapPiecePickup>(true) != null) StageGoals.Instance.RegisterMapPiece();
            else if (e.prefab.GetComponentInChildren<SecretCodePickup>(true) != null) StageGoals.Instance.RegisterSecretCode();
            else if (e.prefab.GetComponentInChildren<StarPickup>(true) != null) StageGoals.Instance.RegisterStar();
        }
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    /// <summary>Czy na tym polu czeka jeszcze ukryty przedmiot.</summary>
    public static bool Has(Vector2Int cell)
    {
        var h = Instance;
        return h != null && h.Find(cell, false) != null;
    }

    /// <summary>Odsłania przedmiot ukryty na tym polu (jeśli jest). True = przedmiot się pojawił.</summary>
    public static bool Reveal(Vector2Int cell)
    {
        var h = Instance;
        if (h == null) return false;
        var e = h.Find(cell, false);
        if (e == null) return false;

        h.revealedCells.Add(cell);
        if (e.prefab == null) return false;

        Vector3 pos = new Vector3(cell.x + 0.5f, cell.y + 0.5f, 0f);
        var tl = TileLogicManager.Instance;
        if (tl != null && tl.groundTilemap != null) pos = tl.groundTilemap.GetCellCenterWorld(new Vector3Int(cell.x, cell.y, 0));
        pos.z = e.prefab.transform.position.z;

        // obiekt główny sceny o nazwie „…(Clone)” – zapis gry odtworzy go z prefabu
        var go = Instantiate(e.prefab, pos, e.prefab.transform.rotation);
        foreach (var q in go.GetComponentsInChildren<QuestPickupBase>(true)) q.MarkGoalAlreadyRegistered();
        foreach (var st in go.GetComponentsInChildren<StarPickup>(true)) st.MarkGoalAlreadyRegistered();
        ProtoFx.Burst(pos, new Color(1f, 0.92f, 0.45f), Color.white, 14, 1.8f, 0.09f, 0.5f, 2004);
        UnitVoice.HiddenItemFound(pos);
        return true;
    }

    public Entry Find(Vector2Int cell, bool includeRevealed)
    {
        for (int i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            if (e != null && e.cell == cell && (includeRevealed || !revealedCells.Contains(cell))) return e;
        }
        return null;
    }
}
