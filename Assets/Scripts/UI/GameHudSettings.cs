using UnityEngine;

/// <summary>
/// OPCJONALNE ustawienia panelu gry (GameHud). Dodaj ten komponent do dowolnego obiektu na scenie,
/// żeby podmienić czcionkę albo wyłączyć panel. Bez niego panel używa ustawień domyślnych.
/// </summary>
public class GameHudSettings : MonoBehaviour
{
    public static GameHudSettings Instance { get; private set; }

    [Tooltip("Czcionka panelu (np. Baloo 2 albo Nunito z projektu graficznego). Puste = wbudowana czcionka Unity")]
    public Font font;

    [Tooltip("Obrazek na portretach żołnierzy w panelu na dole. Puste = obrazek żołnierza z chwili, gdy pierwszy raz pojawił się w panelu")]
    public Sprite portraitSprite;

    [Tooltip("Wyłącz, żeby ukryć cały panel gry (np. w scenie testowej)")]
    public bool showHud = true;

    private void Awake() { Instance = this; }
    private void OnDestroy() { if (Instance == this) Instance = null; }
}
