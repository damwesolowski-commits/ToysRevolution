using UnityEngine;

/// <summary>
/// Dekoracja (drzewo, krzak…) – ustawienia z edytora map (prośba Damiana z 22.12.2026).
/// - blocksUnits: dekoracja jest przeszkodą miękką – jednostki nie przechodzą przez jej pole. W etapach z pliku
///   StageBuilder kładzie na tym polu niewidoczną blokadę miękką (warstwa „ObstaclesSoftDebug”), zanim policzy dane siatki.
/// - snapToGrid: w edytorze map dekoracja przyciąga się do środka pola; wyłączone – można ją postawić w dowolnym miejscu.
/// Skrypt w grze nic nie robi; przeszkodę obsługuje wczytywanie etapu.
/// </summary>
public class Decoration : MonoBehaviour
{
    [Tooltip("Jednostki nie mogą wejść na pole dekoracji (przeszkoda miękka).")]
    public bool blocksUnits = true;

    [Tooltip("Edytor map: dekoracja stoi na środku pola. Wyłączone – można ją przesuwać dowolnie.")]
    public bool snapToGrid = true;

    [Tooltip("Gra: dekoracja rysuje się według wysokości – jednostka niżej na mapie jest przed nią, wyżej – za nią. " +
             "Wyłączone – dekoracja zawsze nad jednostkami.")]
    public bool sortWithUnits = true;

    [Tooltip("Gra: przesunięcie (w polach) punktu, od którego jednostka jest za dekoracją. Domyślnie 0 = środek pola, na którym stoi dekoracja. " +
             "Dodatnie – jednostka chowa się za dekoracją już niżej, ujemne – dopiero wyżej.")]
    public float sortOffset = 0f;

    [Tooltip("Pola blokowane przez dekorację, względem jej pola: (0,0) – pole dekoracji, (1,0) – w prawo, (0,1) – w górę, " +
             "(-1,0) – w lewo, (0,-1) – w dół. Pusta lista = dekoracja nic nie blokuje.")]
    public Vector2Int[] blockedCells = new Vector2Int[0];

    /// <summary>Pola blokowane względem pola dekoracji (pusta lista = nic nie blokuje).</summary>
    public Vector2Int[] BlockedOffsets
    {
        get { return blockedCells ?? new Vector2Int[0]; }
    }
}
