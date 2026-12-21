using UnityEngine;
using System.Collections;

[RequireComponent(typeof(ButtonBase))]
public class ButtonRegister : MonoBehaviour
{
    private IEnumerator Start()
    {
        // ⏳ Poczekaj 1 klatkę, żeby TileLogicManager i GridData były gotowe
        yield return null;

        var manager = TileLogicManager.Instance;
        if (manager == null || manager.gridData == null)
        {
            Debug.LogWarning($"[{name}] ❌ Nie można zarejestrować przycisku – brak TileLogicManager lub GridData!");
            yield break;
        }

        // 🧭 Wylicz pozycję kafelka
        Vector3 worldPos = transform.position;
        Vector3Int cellPos = manager.groundTilemap.WorldToCell(worldPos);
        Vector2Int gridPos = new Vector2Int(cellPos.x, cellPos.y);

        // Odczytaj teren przez TileLogicManager. Tworzenie pustego CellData
        // ustawia walkable=false i blokuje nowe przyciski poza zapisanym GridData.
        // Ten odczyt zachowuje również blokady ścian, przeszkód i wody.
        var cellData = manager.GetCellDataAt(worldPos);
        if (cellData == null) yield break;

        // ✅ Zarejestruj przycisk w komórce
        cellData.hasButton = true;
        cellData.button = GetComponent<ButtonBase>();
        manager.gridData.SetCell(gridPos, cellData);

        //Debug.Log($"✅ Zarejestrowano przycisk {name} w komórce {gridPos}");
    }
}
