using UnityEngine;

/// <summary>
/// Kamuflaż: wrogowie zauważają jednostkę dopiero, gdy stoi najwyżej revealDistanceTiles pól od nich (także po skosie).
/// Gdy znów się oddali – przestają ją widzieć (przerywają pościg i atak).
/// Sprawdzają to zadania AI wrogów (FindPlayerByTag, IsTargetInRange2D, MoveToTargetOnGrid, MeleeAttack).
/// </summary>
[CreateAssetMenu(menuName = "ToysRevolution/Weapons/Abilities/Camouflage", fileName = "Ability_Camouflage")]
public class CamouflageAbility : WeaponAbility
{
    [Min(0)] public int revealDistanceTiles = 1;
}

public static class Camouflage
{
    /// <summary>Czy obserwator NIE widzi celu (cel ma kamuflaż i jest dalej niż odległość ujawnienia).</summary>
    public static bool IsHiddenFrom(GameObject target, Transform observer)
    {
        if (target == null || observer == null) return false;
        var inv = target.GetComponent<UnitInventory>();
        if (inv == null || !inv.TryGetWeaponAbility(out CamouflageAbility cam)) return false;

        Vector2Int a = Projectile.TileOf(observer);
        Vector2Int b = Projectile.TileOf(target.transform);
        return Mathf.Max(Mathf.Abs(a.x - b.x), Mathf.Abs(a.y - b.y)) > cam.revealDistanceTiles;
    }
}
