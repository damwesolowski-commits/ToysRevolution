using UnityEngine;
using System.Collections;

[RequireComponent(typeof(TeleportBase))]
public class TeleportRegister : MonoBehaviour
{
    private IEnumerator Start()
    {
        yield return null;

        var manager = TileLogicManager.Instance;
        if (manager == null || manager.gridData == null)
        {
            Debug.LogWarning("⚠ Brak TileLogicManager! Teleport nie został zarejestrowany w gridData.");
            yield break;
        }

        // Resolve terrain before registering a teleport outside the baked grid.
        var cellData = manager.GetCellDataAt(transform.position);
        if (cellData == null) yield break;

        cellData.hasTeleport = true;
        cellData.teleport = GetComponent<TeleportBase>();

        Debug.Log($"✅ Zarejestrowano teleport w gridData w grupie {cellData.teleport.groupId}");
    }
}
