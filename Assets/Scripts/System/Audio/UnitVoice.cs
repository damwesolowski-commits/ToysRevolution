using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Głosy żołnierzy: losuje kwestię z VoiceLibrary i ją odtwarza. Tworzy się sam przy pierwszej kwestii,
/// nie wymaga zmian w scenie ani w prefabach.
/// Zasady: w jednej chwili mówi tylko jeden żołnierz i nikt nikomu nie przerywa – kliknięcia w trakcie kwestii są
/// ciche. Jedyny wyjątek: ostatnie słowa ginącego żołnierza (Died).
/// Zdarzenia (podniesiona rzecz, kolce, zwycięstwo…) czekają na swoją kolej – ważne kilka sekund, drobne krótko (Announce).
/// Klikanie w kółko w to samo pole, na które żołnierz nie wejdzie: dwie zwykłe odmowy, potem kwestie z grupy
/// „Repeat” po kolei, a po ostatniej same burknięcia („Grumble”) – aż gracz wyda temu żołnierzowi rozkaz w inne miejsce.
/// </summary>
[UndoIgnore]
public sealed class UnitVoice : MonoBehaviour
{
    private const string LibraryPath = "VoiceLibrary";
    private const float FadeSeconds = 0.05f;        // wyciszenie przerywanej kwestii, żeby nie było trzasku

    private static UnitVoice instance;

    private VoiceLibrary library;
    private AudioSource current;
    private AudioSource previous;
    private AudioSource dying;       // ostatnie słowa ginącego żołnierza
    private AudioSource effects;     // plusk – to nie głos, więc nikogo nie ucisza

    private readonly Dictionary<VoiceSituation, List<AudioClip>> recent = new Dictionary<VoiceSituation, List<AudioClip>>();
    private readonly Dictionary<GameObject, Vector2Int> moveOrders = new Dictionary<GameObject, Vector2Int>();   // kto i dokąd idzie na rozkaz gracza

    private const int NormalRefusals = 2;   // tyle zwykłych odmów, zanim żołnierz zacznie się złościć
    private GameObject repeatUnit;
    private Vector2Int repeatCell;
    private int repeatCount;
    private int lastOrderFrame = -1;        // rozkaz dla kilku zaznaczonych = odzywa się jeden

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() { instance = null; }

    // żołnierze odzywają się też sami (bezczynność), więc obiekt powstaje od razu, a nie przy pierwszej kwestii
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void CreateAtStart() { Ensure(); }

    // ------------------------------------------------------------------
    //  Wywołania z gry
    // ------------------------------------------------------------------

    /// <summary>Lista przeszkód do rozbicia (z VoiceLibrary).</summary>
    public static BreakableTilesConfig BreakableTiles
    {
        get { var lib = Ensure().library; return lib != null ? lib.breakableTiles : null; }
    }

    /// <summary>Gracz zaznaczył tę jednostkę.</summary>
    public static void Selected(Component unit)
    {
        PlayerActive();
        if (CanSpeak(unit)) Ensure().Say(VoiceSituation.Select);
    }

    /// <summary>
    /// Gracz wydał rozkaz ruchu na pole. reaction = jednostka od razu coś mówi: odmawia (mur, skała, woda bez dętki…)
    /// albo idzie, ale się boi (Fear). null = zwykłe „Idę!”. Gdy utknie w drodze, odezwie się przez MoveFailed.
    /// </summary>
    public static void MoveOrdered(Component unit, Vector2Int cell, VoiceSituation? reaction)
    {
        if (!CanSpeak(unit)) return;
        var v = Ensure();
        var go = unit.gameObject;

        // rozkaz w inne miejsce kończy obrażanie się
        if (v.repeatUnit == go && v.repeatCell != cell) v.ForgetRepeats();

        if (reaction.HasValue && reaction.Value != VoiceSituation.Fear)
        {
            v.moveOrders.Remove(go);
            v.Refuse(go, cell, reaction.Value);
            return;
        }

        v.moveOrders[go] = cell;
        if (reaction.HasValue)
        {
            if (v.FirstThisFrame()) v.Say(VoiceSituation.Fear);
            return;
        }

        // już kilka razy nie dał rady tam dojść – nie obiecuje, że idzie; odezwie się, gdy znów utknie
        if (v.repeatUnit == go && v.repeatCount >= NormalRefusals) return;

        // klik w pole, na którym sam stoi, to nie marsz
        var here = GridMover.GetOccupantOrReserver(cell);
        if (here != null && here.gameObject == go && !here.IsMoving()) return;

        if (v.FirstThisFrame()) v.Say(VoiceSituation.Move);
    }

    /// <summary>Gracz kazał zaatakować wroga.</summary>
    public static void AttackOrdered(Component unit)
    {
        MoveForgotten(unit);
        if (!CanSpeak(unit)) return;
        var v = Ensure();
        if (v.repeatUnit == unit.gameObject) v.ForgetRepeats();
        if (v.FirstThisFrame()) v.Say(VoiceSituation.Attack);
    }

    /// <summary>Jednostka zginęła. inCombat = zabiła ją inna jednostka albo wybuch; inne przyczyny (kolce, kula, lawa…) milczą.</summary>
    public static void Died(Component unit, DeathCause cause, bool inCombat)
    {
        if (unit == null) return;
        var v = Ensure();
        if (cause == DeathCause.Drown) v.PlaySplash();   // także towarzysze
        if (!unit.CompareTag("Player")) return;
        v.moveOrders.Remove(unit.gameObject);
        if (cause == DeathCause.FallInHole) v.SayLastWords(VoiceSituation.Fall);
        else if (inCombat && cause != DeathCause.Drown) v.SayLastWords(VoiceSituation.Death);
    }

    // ------------------------------------------------------------------
    //  Zdarzenia: gdy ktoś mówi, kwestia czeka na koniec (najwyżej „wait” sekund, potem przepada)
    // ------------------------------------------------------------------

    private struct Waiting
    {
        public Component unit;
        public bool anyone;         // kwestia bez konkretnego żołnierza (zwycięstwo)
        public VoiceSituation situation;
        public int priority;
        public float expires;
    }

    private readonly List<Waiting> waiting = new List<Waiting>();
    private readonly HashSet<GameObject> lowHealth = new HashSet<GameObject>();   // już wołali o mleko
    private const float LowHealthPart = 0.3f;
    private const float SlideGap = 3f;              // jeden długi ślizg = jedna kwestia
    private float lastSlide = -10f;

    private const float IdleSeconds = 30f;          // tyle bez rozkazu, zanim ktoś się odezwie
    private const float IdleGap = 60f;              // najwyżej raz na minutę
    private float idleTime;
    private float lastIdle = -1000f;

    /// <summary>Etap ukończony.</summary>
    public static void Victory() => Ensure().Announce(null, true, VoiceSituation.Victory, 8f, 9);

    /// <summary>Żołnierz podniósł kawałek mapy.</summary>
    public static void MapPieceTaken(Component unit) => Announce(unit, VoiceSituation.MapPiece, 4f, 6);

    /// <summary>Żołnierz oddaje kawałek mapy generałowi.</summary>
    public static void MapPieceDelivered(Component unit) => Announce(unit, VoiceSituation.MapDelivered, 4f, 7);

    public static void StarTaken(Component unit) => Announce(unit, VoiceSituation.Star, 4f, 5);

    /// <summary>Żołnierz wziął mleko: od razu jedna kwestia (Milk), a po animacji picia druga (MilkAfter).</summary>
    public static void MilkTaken(Component unit)
    {
        if (unit == null || !unit.CompareTag("Player")) return;
        Announce(unit, VoiceSituation.Milk, 0.3f, 5);   // krótko, żeby nie nałożyła się na beknięcie z animacji
        var driver = unit.GetComponent<GridMoverAnimatorDriver>();
        if (driver != null) Ensure().drinking.Add(driver);
    }

    private readonly List<GridMoverAnimatorDriver> drinking = new List<GridMoverAnimatorDriver>();   // właśnie piją mleko

    private void WatchDrinking()
    {
        if (GameHistory.IsRestoring) { drinking.Clear(); return; }
        for (int i = drinking.Count - 1; i >= 0; i--)
        {
            var driver = drinking[i];
            if (driver != null && driver.IsPlayingPickup) continue;
            drinking.RemoveAt(i);
            if (driver != null) Announce(driver, VoiceSituation.MilkAfter, 4f, 5);
        }
    }

    /// <summary>Żołnierz dostał broń (z ziemi albo z plecaka wspólnego). Broń bez własnych kwestii milczy.</summary>
    public static void WeaponTaken(Component unit)
    {
        var inv = unit != null ? unit.GetComponent<UnitInventory>() : null;
        if (inv == null || inv.EquippedWeapon == null) return;
        if (WeaponLines.TryGetValue(inv.EquippedWeapon.id ?? "", out var situation)) Announce(unit, situation, 4f, 5);
    }

    /// <summary>Pole „id” z WeaponConfig → kwestie przy wzięciu tej broni. Nowa broń = nowy wiersz.</summary>
    private static readonly Dictionary<string, VoiceSituation> WeaponLines = new Dictionary<string, VoiceSituation>
    {
        { "Weapon_Pickaxe", VoiceSituation.TakePickaxe },
        { "Weapon_Builder", VoiceSituation.TakeBuilder },
        { "Weapon_Cook", VoiceSituation.TakeCook },
        { "Weapon_Tube", VoiceSituation.TakeTube },
        { "Weapon_Stilts", VoiceSituation.TakeStilts },
        { "Weapon_TNT", VoiceSituation.TakeTnt },
        { "Weapon_Armor", VoiceSituation.TakeShield },
        { "Weapon_Jetpack", VoiceSituation.TakeJetpack },
        { "Weapon_WaterRifle", VoiceSituation.TakeWaterRifle },
        { "Weapon_RunningShoes", VoiceSituation.TakeShoes },
        { "Weapon_ThievesSet", VoiceSituation.TakeThiefSet },
        { "Weapon_Camouflage", VoiceSituation.TakeCamouflage },
        { "Weapon_SpikedFlail", VoiceSituation.TakeFlail },
        { "Weapon_Lightsaber", VoiceSituation.TakeLightsaber },
        { "Weapon_Flamethrower", VoiceSituation.TakeFlamethrower },
        { "Weapon_Slingshot", VoiceSituation.TakeSlingshot },
        { "Weapon_WaterBalloons", VoiceSituation.TakeBalloons },
        { "Weapon_Dynamite", VoiceSituation.TakeDynamite },
        { "Weapon_Bazooka", VoiceSituation.TakeBazooka },
    };

    /// <summary>Żołnierz dostał przybór (z ziemi albo z plecaka wspólnego).</summary>
    public static void ItemTaken(Component unit, ItemConfig item)
    {
        if (item == null) return;
        switch (item.itemType)
        {
            case ItemType.Chocolate: Announce(unit, VoiceSituation.TakeChocolate, 4f, 5); break;
            case ItemType.GreenPaint: Announce(unit, VoiceSituation.TakePaint, 4f, 5); break;
            case ItemType.Solvent: Announce(unit, VoiceSituation.TakeSolvent, 4f, 5); break;
            case ItemType.SpeedElixir: Announce(unit, VoiceSituation.TakeElixir, 4f, 5); break;
        }
    }

    /// <summary>Żołnierz podniósł kopertę z tajemnym kodem.</summary>
    public static void SecretCodeTaken(Component unit) => Announce(unit, VoiceSituation.SecretCode, 4f, 6);

    public static void BoxTaken(Component unit) => Announce(unit, VoiceSituation.Box, 4f, 5);

    /// <summary>Kilof zniszczył się po rozbiciu przeszkody.</summary>
    public static void PickaxeBroken(Component unit) => Announce(unit, VoiceSituation.PickaxeBroken, 4f, 6);

    /// <summary>Ze skały albo kopca wypadł przedmiot (kilof, Budowniczy albo wybuch) – odzywa się najbliższy żywy żołnierz.</summary>
    public static void HiddenItemFound(Vector3 position)
    {
        Component nearest = null;
        float best = float.MaxValue;
        foreach (var u in FindObjectsByType<ClickToMove2D>(FindObjectsSortMode.None))
        {
            if (!u.CompareTag("Player") || !CanSpeak(u)) continue;
            float d = ((Vector2)(u.transform.position - position)).sqrMagnitude;
            if (d < best) { best = d; nearest = u; }
        }
        Announce(nearest, VoiceSituation.HiddenItem, 4f, 5);
    }

    /// <summary>Rozkaz użycia broni: Break, Build albo CreateSoldier.</summary>
    public static void WorkOrdered(Component unit, VoiceSituation work)
    {
        MoveForgotten(unit);
        if (instance != null && unit != null && instance.repeatUnit == unit.gameObject) instance.ForgetRepeats();
        Announce(unit, work, 1.5f, 4);
    }

    /// <summary>Żołnierz zabił wroga.</summary>
    public static void EnemyKilled(Component killer) => Announce(killer, VoiceSituation.EnemyKilled, 2f, 3);

    /// <summary>Żołnierz wchodzi na kolce (wołane tuż przed obrażeniami; ginący nie jęczy).</summary>
    public static void SteppedOnSpikes(Component unit, int damage)
    {
        var hp = unit != null ? unit.GetComponent<Health>() : null;
        if (hp != null && hp.CurrentHP > damage) Announce(unit, VoiceSituation.Spikes, 1f, 2);
    }

    public static void SlideStarted(Component unit)
    {
        if (unit == null || !unit.CompareTag("Player")) return;
        var v = Ensure();
        if (Time.unscaledTime - v.lastSlide < SlideGap) return;
        v.lastSlide = Time.unscaledTime;
        Announce(unit, VoiceSituation.Slide, 0.8f, 1);
    }

    /// <summary>Żołnierz przeżył obrażenia: przy 30% życia woła o mleko – raz, aż do wyleczenia.</summary>
    public static void Hurt(Health hp)
    {
        if (hp == null || !hp.CompareTag("Player")) return;
        var v = Ensure();
        if (hp.CurrentHP > hp.MaxHP * LowHealthPart) v.lowHealth.Remove(hp.gameObject);   // np. po „Cofnij”
        else if (v.lowHealth.Add(hp.gameObject)) Announce(hp, VoiceSituation.LowHealth, 4f, 8);
    }

    public static void Healed(Health hp)
    {
        if (instance != null && hp != null && hp.CurrentHP > hp.MaxHP * LowHealthPart) instance.lowHealth.Remove(hp.gameObject);
    }

    /// <summary>Gracz coś zrobił – odliczanie bezczynności od nowa.</summary>
    public static void PlayerActive()
    {
        if (instance != null) instance.idleTime = 0f;
    }

    private static void Announce(Component unit, VoiceSituation situation, float wait, int priority)
    {
        if (unit != null && unit.CompareTag("Player")) Ensure().Announce(unit, false, situation, wait, priority);
    }

    private void Announce(Component unit, bool anyone, VoiceSituation situation, float wait, int priority)
    {
        if (GameHistory.IsRestoring) return;
        waiting.RemoveAll(w => w.situation == situation);
        waiting.Add(new Waiting
        {
            unit = unit, anyone = anyone, situation = situation, priority = priority, expires = Time.unscaledTime + wait
        });
    }

    private void SayWaiting()
    {
        if (waiting.Count == 0) return;
        if (GameHistory.IsRestoring) { waiting.Clear(); return; }
        float now = Time.unscaledTime;
        waiting.RemoveAll(w => w.expires < now || !w.anyone && !CanSpeak(w.unit));
        if (waiting.Count == 0 || current.isPlaying || dying.isPlaying) return;

        int best = 0;
        for (int i = 1; i < waiting.Count; i++)
            if (waiting[i].priority > waiting[best].priority) best = i;
        var next = waiting[best].situation;
        waiting.RemoveAt(best);
        SayNow(next);
    }

    private void CountIdle()
    {
        if (StageFlow.Active || StageGoals.Exists && StageGoals.Instance.StageCompleted) { idleTime = 0f; return; }
        idleTime += Time.deltaTime;   // w pauzie i po „Cofnij” czas stoi
        if (idleTime < IdleSeconds || Time.unscaledTime - lastIdle < IdleGap || IsTalking) return;

        idleTime = 0f;
        var idlers = new List<ClickToMove2D>();
        foreach (var u in FindObjectsByType<ClickToMove2D>(FindObjectsSortMode.None))
        {
            if (!u.isActiveAndEnabled || !u.CompareTag("Player") || !CanSpeak(u)) continue;
            var mover = u.GetComponent<GridMover>();
            if (mover != null && !mover.IsMoving()) idlers.Add(u);
        }
        if (idlers.Count == 0) return;   // menu, edytor map albo wszyscy w ruchu
        lastIdle = Time.unscaledTime;
        SayNow(VoiceSituation.Idle);
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        waiting.Clear();
        drinking.Clear();
        moveOrders.Clear();
        lowHealth.Clear();
        ForgetRepeats();
        idleTime = 0f;
    }

    /// <summary>Jednostka dostała inny rozkaz (np. atak) – jej kłopoty z drogą nie są już odmową ruchu.</summary>
    public static void MoveForgotten(Component unit)
    {
        if (instance != null && unit != null) instance.moveOrders.Remove(unit.gameObject);
    }

    /// <summary>Jednostka nie znalazła drogi albo utknęła. Odzywa się tylko raz na rozkaz ruchu wydany przez gracza.</summary>
    public static void MoveFailed(Component unit)
    {
        if (!TakeOrder(unit, out var cell)) return;
        var other = GridMover.GetOccupantOrReserver(cell);   // kolega zajął cel, zanim ten doszedł
        bool occupied = other != null && other.gameObject != unit.gameObject && other.CompareTag("Player");
        instance.Refuse(unit.gameObject, cell, occupied ? VoiceSituation.Occupied : VoiceSituation.NoPath);
    }

    /// <summary>Jednostka idąca na rozkaz gracza nie może pchnąć skrzyni.</summary>
    public static void BoxStuck(Component unit)
    {
        if (TakeOrder(unit, out var cell)) instance.Refuse(unit.gameObject, cell, VoiceSituation.BoxStuck);
    }

    private static bool TakeOrder(Component unit, out Vector2Int cell)
    {
        cell = default;
        return instance != null && CanSpeak(unit) && instance.moveOrders.Remove(unit.gameObject, out cell);
    }

    private bool FirstThisFrame()
    {
        if (lastOrderFrame == Time.frameCount) return false;
        lastOrderFrame = Time.frameCount;
        return true;
    }

    private bool IsTalking => current.isPlaying || dying.isPlaying || waiting.Count > 0;

    private void ForgetRepeats()
    {
        repeatUnit = null;
        repeatCount = 0;
    }

    private void Refuse(GameObject unit, Vector2Int cell, VoiceSituation situation)
    {
        if (!FirstThisFrame()) return;

        // kliknięcia w trakcie kwestii się nie liczą, więc żadna odmowa z kolejki nie przepada
        if (IsTalking) return;

        if (repeatUnit != unit || repeatCell != cell)
        {
            repeatUnit = unit;
            repeatCell = cell;
            repeatCount = 0;
        }
        repeatCount++;

        var angry = library != null ? library.Find(VoiceSituation.Repeat) : null;
        if (repeatCount <= NormalRefusals || angry == null || angry.lines.Count == 0)
        {
            Say(situation);
            return;
        }

        int index = repeatCount - NormalRefusals - 1;
        if (index < angry.lines.Count) Play(angry.lines[index].clip);
        else Say(VoiceSituation.Grumble);   // obrażony – już tylko burczy
    }

    private static bool CanSpeak(Component unit)
    {
        if (unit == null || !unit.gameObject.activeInHierarchy || unit.CompareTag("Enemy")) return false;
        var hp = unit.GetComponent<Health>();
        return hp == null || hp.CurrentHP > 0;
    }

    // ------------------------------------------------------------------
    //  Odtwarzanie
    // ------------------------------------------------------------------

    private static UnitVoice Ensure()
    {
        if (instance != null) return instance;
        var go = new GameObject("UnitVoice");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<UnitVoice>();
        return instance;
    }

    private void Awake()
    {
        library = Resources.Load<VoiceLibrary>(LibraryPath);
        if (library == null) Debug.LogWarning("[Głosy] Brak pliku Assets/Resources/VoiceLibrary.asset – żołnierze milczą.");
        current = NewSource();
        previous = NewSource();
        dying = NewSource();
        effects = NewSource();
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private void OnDestroy() { SceneManager.sceneLoaded -= OnSceneLoaded; }

    private AudioSource NewSource()
    {
        var s = gameObject.AddComponent<AudioSource>();
        s.playOnAwake = false;
        s.loop = false;
        s.spatialBlend = 0f;    // tak samo głośno w każdym miejscu mapy
        return s;
    }

    private void Update()
    {
        if (previous.isPlaying)
        {
            previous.volume -= Time.unscaledDeltaTime / FadeSeconds;
            if (previous.volume <= 0f) previous.Stop();
        }
        WatchDrinking();
        SayWaiting();
        CountIdle();
    }

    private void Say(VoiceSituation situation)
    {
        if (!IsTalking) SayNow(situation);   // nikt nikomu nie przerywa
    }

    private void SayNow(VoiceSituation situation)
    {
        var group = library != null ? library.Find(situation) : null;
        if (group == null) return;

        if (group.chance < 1f && Random.value > group.chance) return;

        Play(Pick(group));
    }

    /// <summary>Ostatnie słowa: jako jedyne przerywają to, co właśnie słychać; dopóki trwają, inni milczą.</summary>
    private void SayLastWords(VoiceSituation situation)
    {
        var group = library != null ? library.Find(situation) : null;
        if (group == null || dying.isPlaying) return;   // kilka śmierci naraz (wybuch) = jeden głos
        if (group.chance < 1f && Random.value > group.chance) return;

        var clip = Pick(group);
        if (clip == null) return;
        if (current.isPlaying)
        {
            previous.Stop();
            (current, previous) = (previous, current);
        }
        dying.clip = clip;
        dying.volume = library.volume;
        dying.Play();
    }

    private void PlaySplash()
    {
        var group = library != null ? library.Find(VoiceSituation.Splash) : null;
        var clip = group != null ? Pick(group) : null;
        if (clip != null) effects.PlayOneShot(clip, library.volume);
    }

    private void Play(AudioClip clip)
    {
        if (clip == null) return;

        if (current.isPlaying)
        {
            previous.Stop();
            (current, previous) = (previous, current);
        }

        current.clip = clip;
        current.volume = library.volume;
        current.Play();
    }

    /// <summary>Losowanie z wagami, bez kilku ostatnio użytych kwestii.</summary>
    private AudioClip Pick(VoiceLibrary.Group group)
    {
        if (!recent.TryGetValue(group.situation, out var used))
            recent[group.situation] = used = new List<AudioClip>();

        int available = 0;
        foreach (var l in group.lines)
            if (l != null && l.clip != null && l.weight > 0f) available++;
        if (available == 0) return null;

        int keep = Mathf.Min(group.noRepeat, available - 1);
        while (used.Count > keep) used.RemoveAt(0);

        float total = 0f;
        foreach (var l in group.lines)
            if (l != null && l.clip != null && !used.Contains(l.clip)) total += l.weight;

        float roll = Random.value * total;
        AudioClip chosen = null;
        foreach (var l in group.lines)
        {
            if (l == null || l.clip == null || l.weight <= 0f || used.Contains(l.clip)) continue;
            chosen = l.clip;
            roll -= l.weight;
            if (roll <= 0f) break;
        }

        if (chosen != null) used.Add(chosen);
        return chosen;
    }
}
