using UnityEngine;

/// <summary>
/// Cele etapu: kawałki mapy (znalezione / dostarczone generałowi Titowi), gwiazdki i tajemny kod.
/// Tworzy się sam, gdy pierwszy przedmiot się zarejestruje. Żyje tylko w bieżącej scenie (nowy etap = od zera).
/// Panel gry (GameHud) odczytuje stąd stan.
/// </summary>
public class StageGoals : MonoBehaviour
{
    private static StageGoals instance;

    public static bool Exists => instance != null;

    public static StageGoals Instance
    {
        get
        {
            if (instance == null)
            {
                var go = new GameObject("StageGoals");
                instance = go.AddComponent<StageGoals>();
            }
            return instance;
        }
    }

    // --- kawałki mapy (cel główny) ---
    public int MapPiecesTotal { get; private set; }
    public int MapPiecesFound { get; private set; }       // podniesione przynajmniej raz
    public int MapPiecesDelivered { get; private set; }

    // --- gwiazdki (dodatkowe) ---
    public int StarsTotal { get; private set; }
    public int StarsFound { get; private set; }

    // --- tajemny kod (dodatkowy, najwyżej jeden na etap) ---
    public bool SecretCodeExists { get; private set; }
    public bool SecretCodeFound { get; private set; }
    public bool SecretCodeDelivered { get; private set; }

    /// <summary>Wszystkie kawałki mapy dostarczone – etap ukończony.</summary>
    public bool StageCompleted => MapPiecesTotal > 0 && MapPiecesDelivered >= MapPiecesTotal;

    public void RegisterMapPiece() { MapPiecesTotal++; }
    public void MapPieceFound() { MapPiecesFound = Mathf.Min(MapPiecesTotal, MapPiecesFound + 1); }

    public void MapPieceDelivered()
    {
        MapPiecesDelivered = Mathf.Min(MapPiecesTotal, MapPiecesDelivered + 1);
        if (StageCompleted)
            Debug.Log("[StageGoals] Wszystkie kawałki mapy dostarczone – etap ukończony.");
    }

    public void RegisterStar() { StarsTotal++; }
    public void StarFound() { StarsFound = Mathf.Min(StarsTotal, StarsFound + 1); }

    public void RegisterSecretCode() { SecretCodeExists = true; }
    public void SecretCodeWasFound() { SecretCodeFound = true; }
    public void SecretCodeWasDelivered() { SecretCodeDelivered = true; }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
    }
}
