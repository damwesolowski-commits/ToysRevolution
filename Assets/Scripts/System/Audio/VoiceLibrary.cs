using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Sytuacja, w której żołnierz się odzywa. Nowe sytuacje dopisywać na końcu (asset zapisuje numer).</summary>
public enum VoiceSituation
{
    Select = 0,     // zaznaczenie żołnierza
    Refuse = 1,     // nie da się wykonać rozkazu ruchu
    Water = 2,      // rozkaz wejścia do wody bez dętki
    Breakable = 3,  // pole z przeszkodą, którą da się rozbić (kilof, TNT, dynamit)
    BreakableReady = 4,  // to samo, ale ten żołnierz ma już kilof
    Occupied = 5,   // na polu stoi inny żołnierz gracza
    Block = 6,      // wysunięty klocek (chowa go przycisk)
    Wall = 7,       // mur, którego nie da się rozbić
    NoPath = 8,     // żołnierz nie znalazł drogi albo utknął
    BoxStuck = 9,   // skrzynia, której nie da się teraz pchnąć
    Fear = 10,      // pole, które zabija – żołnierz idzie, ale się boi
    Repeat = 11,    // klikanie w kółko w to samo pole: kwestie po kolei z listy, potem Grumble
    Grumble = 12,   // obrażony żołnierz: burknięcie przy każdym kolejnym kliknięciu
    Move = 13,      // rusza na zwykłe pole
    Attack = 14,    // rozkaz ataku na wroga
    Death = 15,     // śmierć w walce (cios, pocisk, wybuch)
    Fall = 16,      // wpada do dziury albo przepaści
    Victory = 17,   // etap ukończony
    Idle = 18,      // gracz długo nie wydaje rozkazów
    MapPiece = 19,  // podniósł kawałek mapy
    MapDelivered = 20,   // oddaje kawałek mapy generałowi
    Star = 21,      // gwiazdka
    Milk = 22,      // bierze mleko – mówi od razu, przed wypiciem
    TakePickaxe = 23,    // dostał kilof
    TakeBuilder = 24,    // dostał zestaw budowniczego
    TakeCook = 25,  // dostał sprzęt kucharski
    TakeTube = 26,  // dostał dętkę
    Break = 27,     // rozkaz rozbicia przeszkody kilofem
    Build = 28,     // rozkaz budowy muru
    CreateSoldier = 29,  // kucharz tworzy żołnierza
    EnemyKilled = 30,    // pokonał wroga
    LowHealth = 31, // zostało najwyżej 30% życia
    Spikes = 32,    // wszedł na kolce
    Slide = 33,     // zaczyna ślizg po lodzie
    Splash = 34,    // ktoś wpadł do wody – sam plusk (Audio/SFX/Water), bez głosu
    MilkAfter = 35, // wypił mleko – mówi po animacji picia

    // żołnierz dostał broń (z ziemi albo z plecaka wspólnego); kilof, budowniczy, kucharz i dętka – wyżej
    TakeStilts = 36,
    TakeTnt = 37,
    TakeShield = 38,
    TakeJetpack = 39,
    TakeWaterRifle = 40,
    TakeShoes = 41,
    TakeThiefSet = 42,
    TakeCamouflage = 43,
    TakeFlail = 44,
    TakeLightsaber = 45,
    TakeFlamethrower = 46,
    TakeSlingshot = 47,
    TakeBalloons = 48,
    TakeDynamite = 49,
    TakeBazooka = 50,

    // żołnierz dostał przybór
    TakeChocolate = 51,
    TakePaint = 52,     // pomarańczowa farba
    TakeSolvent = 53,
    TakeElixir = 54,

    SecretCode = 55,    // wziął kopertę z tajemnym kodem
    Box = 56,           // wziął pudełko
    HiddenItem = 57,    // ze skały albo kopca wypadł przedmiot
    PickaxeBroken = 58  // kilof zniszczył się po rozbiciu betonu albo muru
}

/// <summary>
/// Lista kwestii żołnierza: Assets/Resources/VoiceLibrary.asset (wczytuje ją UnitVoice).
/// Nagrania leżą w Assets/Audio/Voice/Soldier. Nowa kwestia = przeciągnąć plik na listę „Lines” w Inspectorze.
/// </summary>
[CreateAssetMenu(fileName = "VoiceLibrary", menuName = "Toys Revolution/Voice Library")]
public class VoiceLibrary : ScriptableObject
{
    [Serializable]
    public class Line
    {
        public AudioClip clip;
        [Tooltip("Jak często pada ta kwestia: 3 = trzy razy częściej niż 1")]
        [Min(0f)] public float weight = 1f;
    }

    [Serializable]
    public class Group
    {
        public VoiceSituation situation;
        [Tooltip("Jak często żołnierz w ogóle się odzywa (1 = zawsze, 0.5 = co drugi raz)")]
        [Range(0f, 1f)] public float chance = 1f;
        [Tooltip("Tyle ostatnich kwestii nie może się powtórzyć")]
        [Min(0)] public int noRepeat = 1;
        public List<Line> lines = new List<Line>();
    }

    [Range(0f, 1f)] public float volume = 0.85f;
    [Tooltip("Lista przeszkód do rozbicia – ta sama, której używa kilof")]
    public BreakableTilesConfig breakableTiles;
    public List<Group> groups = new List<Group>();

    public Group Find(VoiceSituation situation)
    {
        foreach (var g in groups)
            if (g != null && g.situation == situation) return g;
        return null;
    }
}
