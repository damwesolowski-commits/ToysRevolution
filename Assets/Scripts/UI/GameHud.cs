using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Panel gry (HUD) według projektu „skórzany brąz, konsola przy prawej krawędzi”:
///  - prawy panel: minimapa, cel etapu (kawałek mapy), dodatkowe (gwiazdki, tajemny kod), wspólny plecak,
///    przyciski Cofnij / Ponów (na razie nieaktywne),
///  - dół ekranu: portrety żołnierzy (zaznaczenie, życie, broń, ekwipunek).
/// Cały panel jest budowany kodem (prototyp bez grafik) i tworzy się sam po starcie sceny gry.
/// Obsługę myszy robi sam (bez EventSystemu): klik w portret zaznacza żołnierza, przedmiot z plecaka
/// można przeciągnąć na portret lub na żołnierza na mapie albo kliknąć go i potem kliknąć żołnierza.
/// </summary>
public class GameHud : MonoBehaviour
{
    public const float PanelContentWidth = 336f;
    public const float PanelBorder = 5f;
    public const float PanelWidth = PanelContentWidth + PanelBorder;
    private const float RefHeight = 1080f;
    private const int MaxSoldiers = 100;   // panel pokazuje wszystkich żołnierzy (nadmiar przewijają strzałki)

    public static GameHud Instance { get; private set; }

    // ------------------------------------------------------------------
    //  API dla reszty gry
    // ------------------------------------------------------------------

    /// <summary>Krótki zielony komunikat nad portretami (np. „Do plecaka: Proca”).</summary>
    public static void Toast(string text)
    {
        if (Instance != null) Instance.ShowToast(text);
    }

    /// <summary>Czy kursor jest nad panelem gry (wtedy kliknięcia nie trafiają w mapę).</summary>
    public static bool IsPointerOverUi()
    {
        return Instance != null && Instance.Visible && Instance.HitTest(Input.mousePosition).kind != HitKind.None;
    }

    /// <summary>Panel właśnie obsługuje kliknięcie w mapę (przydzielanie przedmiotu) – reszta sterowania ma je pominąć.</summary>
    public static bool BlocksWorldInput
    {
        get
        {
            return StageFlow.Active || (Instance != null && Instance.Visible &&
                   (Instance.armedKind != SlotKind.None || Instance.dragging || Instance.swallowClick));
        }
    }

    // Atrybut działa tylko raz, przy starcie gry – dlatego panel tworzymy też po każdym załadowaniu sceny
    // (gra uruchomiona z menu głównego trafia do sceny etapu dopiero później).
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Boot()
    {
        UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnSceneLoaded;
        UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoaded;
        Create();
    }

    private static void OnSceneLoaded(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode)
    {
        Create();
    }

    private static void Create()
    {
        if (Instance != null) return;
        if (FindFirstObjectByType<TileLogicManager>() == null) return;   // to nie jest scena gry

        var go = new GameObject("GameHud");
        DontDestroyOnLoad(go);
        go.AddComponent<GameHud>();
    }

    // ------------------------------------------------------------------
    //  Stan
    // ------------------------------------------------------------------

    private enum HitKind { None, Panel, Minimap, Slot, Card, Arrow, History }
    private enum SlotKind { None, Weapon, Item }

    private struct Hit
    {
        public HitKind kind;
        public SlotKind slotKind;
        public int index;
    }

    private class Chip { public Image border, fill; public Text text; }

    private class Slot
    {
        public RectTransform rt;
        public Image border, fill, icon, armedRing;
        public SlotKind kind;
        public int index;
        public bool filled;
        public string itemName;
    }

    private class Card
    {
        public RectTransform rt;
        public GameObject unit;
        public Health health;
        public UnitInventory inventory;
        public SelectableHighlight selectable;
        public QuestCarrier quest;
        public SpriteRenderer body;
        public Image portrait, selRing, selRingInk, dropFill, dropRing, hpFill;
        public Image weaponBorder, weaponFill, weaponIcon, gearBorder, gearFill, gearIcon, questBadge, questIcon;
        public RectTransform pill;
        public Text pillText;
        public float baseX;

        // tło portretu, czaszka po śmierci, płynne przesuwanie i znikanie
        public Image background, hoverRing;
        public RectTransform skull;
        public CanvasGroup group;
        public PlayerMeleeAttack melee;
        public float x;
        public bool placed;
        public bool dead;
        public float deadSince;
        public float lastHurt = -100f;
        public System.Action onDamaged;
    }

    // tło portretów
    private static readonly Color CardWhite = Color.white;
    private static readonly Color CombatRed = HudUi.Hex(0xf4a29a);   // lekko czerwone (miga)
    private static readonly Color DyingRed = HudUi.Hex(0xe2564a);    // mocny czerwony (nie miga)
    private static readonly Color DeadGrey = HudUi.Hex(0x5a4a3d);
    private const float CombatMemory = 2f;       // tyle sekund po otrzymaniu ciosu jednostka „walczy”
    private const float DyingHpRatio = 0.3f;     // poniżej tej części życia jednostka „umiera”
    private const float SkullSeconds = 1.3f;     // jak długo widać czaszkę
    private const float FadeSeconds = 0.4f;      // znikanie portretu
    private const float SlideSpeed = 600f;       // przesuwanie pozostałych portretów (px/s)

    private Canvas canvas;
    private RectTransform root, panel, content, bar;
    private HudMinimap minimap;
    private bool built;

    // cel etapu
    private Text goalTitle, starsCount;
    private Chip chipFound, chipBase;
    private RectTransform starRow;
    private readonly List<Image> starFills = new List<Image>();
    private readonly List<Image> starOutlines = new List<Image>();
    private CanvasGroup codeCardGroup;
    private Image codeFoundBorder, codeFoundFill, codeFoundCheck, codeBaseBorder, codeBaseFill;
    private Text codeFoundMark;

    // plecak
    private readonly List<Slot> slots = new List<Slot>();
    private Text weaponsCount, itemsCount;

    // żołnierze
    private readonly List<GameObject> roster = new List<GameObject>();
    private readonly List<Card> cards = new List<Card>();

    // przewijanie portretów, gdy się nie mieszczą
    private const float CardStep = 92f + 14f;
    private const float ArrowWidth = 44f, ArrowHeight = 60f, ArrowGap = 12f;
    private int scrollIndex;
    private float entryX = 400f;   // skąd wjeżdża nowy portret (prawa strona grupy)
    private RectTransform arrowLeft, arrowRight;
    private CanvasGroup arrowLeftGroup, arrowRightGroup;
    private Image arrowLeftFill, arrowRightFill;
    private RectTransform cardsRoot;   // portrety; przy przewijaniu przycinane do obszaru między strzałkami

    // portret i kolor tła każdego żołnierza ustalane RAZ (przy pierwszym pojawieniu się w panelu) –
    // przebudowa portretów (np. gdy ktoś zginie) nie zmienia już jego wyglądu
    private readonly Dictionary<GameObject, Sprite> portraitByUnit = new Dictionary<GameObject, Sprite>();
    private readonly Dictionary<GameObject, int> tintByUnit = new Dictionary<GameObject, int>();
    private int nextTint;

    // komunikaty
    private RectTransform hintPill, toastPill, banner;
    private Text hintText, toastText;
    private float toastUntil = -1f;

    // mysz
    private Hit pressHit;
    private Vector2 pressPos;
    private bool pressing, dragging, swallowClick;
    private int swallowReleaseFrame = -1;
    private SlotKind armedKind = SlotKind.None, dragKind = SlotKind.None;
    private int armedIndex = -1, dragIndex = -1;
    private Image ghost;

    private float refreshTimer;

    private static readonly Color[] PortraitTints =
    {
        HudUi.Hex(0xf6d9d5), HudUi.Hex(0xd6e5f3), HudUi.Hex(0xd9edde), HudUi.Hex(0xf0dcec), HudUi.Hex(0xf6e3cd),
        HudUi.Hex(0xdde6f1), HudUi.Hex(0xe2eed6), HudUi.Hex(0xf0ddd4), HudUi.Hex(0xf2e8cc), HudUi.Hex(0xe5dcf2)
    };

    private bool Visible => built && canvas != null && canvas.enabled;

    // kolory stanów (nieprzezroczyste odpowiedniki półprzezroczystych kolorów z projektu)
    private static Color Todo(Color background, float ink) { return Color.Lerp(background, HudUi.Ink, ink); }

    // ------------------------------------------------------------------
    //  Budowa
    // ------------------------------------------------------------------

    private void Awake()
    {
        Instance = this;
        Build();
        GameHistory.Restored += OnHistoryRestored;
    }

    private void OnDestroy()
    {
        GameHistory.Restored -= OnHistoryRestored;
        RestoreCamera();
        if (Instance == this) Instance = null;
    }

    /// <summary>
    /// Po „Cofnij” / „Ponów”: portrety budujemy od nowa (bez animacji wjazdu), bo jednostki mogły wrócić do gry
    /// albo z niej zniknąć. Wygląd portretu (rysunek, kolor tła) jest zapamiętany dla każdej jednostki.
    /// </summary>
    private void OnHistoryRestored()
    {
        if (!built) return;

        CancelItem();
        foreach (var c in cards) RemoveCard(c);
        cards.Clear();
        roster.Clear();

        RefreshRoster();
        LayoutCards();
        foreach (var c in cards)
        {
            c.x = c.baseX;
            c.placed = true;
        }
        RefreshGoals();
        RefreshBackpack();
        refreshTimer = 0.15f;
    }

    private void OnDisable() { RestoreCamera(); }

    private void Build()
    {
        canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 500;   // nad ramką zaznaczenia, pod kursorem zdolności
        canvas.pixelPerfect = true;  // elementy i napisy wyrównane do pikseli ekranu (ostre litery)

        var scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, RefHeight);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 1f;   // skala według wysokości ekranu: panel ma zawsze 336/1080 wysokości

        root = (RectTransform)transform;

        BuildPanel();
        BuildSoldierBar();

        // ikona przeciąganego przedmiotu
        ghost = HudUi.Img("DragGhost", root, null, new Color(1f, 1f, 1f, 0.9f));
        ghost.preserveAspect = true;
        ghost.rectTransform.sizeDelta = new Vector2(60f, 60f);
        ghost.gameObject.SetActive(false);

        built = true;
    }

    private void BuildPanel()
    {
        panel = HudUi.Node("RightPanel", root);
        panel.anchorMin = new Vector2(1f, 0f);
        panel.anchorMax = new Vector2(1f, 1f);
        panel.pivot = new Vector2(1f, 0.5f);
        panel.anchoredPosition = Vector2.zero;
        panel.sizeDelta = new Vector2(PanelWidth, 0f);

        var borderImg = panel.gameObject.AddComponent<Image>();   // ciemna krawędź po lewej (reszta przykryta tłem)
        borderImg.color = HudUi.Ink;

        var shadow = HudUi.Img("Shadow", panel, null, new Color(0f, 0f, 0f, 0.18f));
        shadow.rectTransform.anchorMin = new Vector2(0f, 0f);
        shadow.rectTransform.anchorMax = new Vector2(0f, 1f);
        shadow.rectTransform.pivot = new Vector2(1f, 0.5f);
        shadow.rectTransform.anchoredPosition = Vector2.zero;
        shadow.rectTransform.sizeDelta = new Vector2(8f, 0f);

        var bg = HudUi.Img("Content", panel, null, HudUi.Panel);
        content = bg.rectTransform;
        HudUi.Stretch(content, PanelBorder, 0f, 0f, 0f);

        // 1) minimapa
        float mapSize = PanelContentWidth - 24f;
        minimap = HudMinimap.Create(content, 12f, 12f, mapSize);
        float y = 12f + mapSize + 10f;

        var div1 = HudUi.Img("Divider", content, null, HudUi.Ink);
        HudUi.Place(div1, 0f, y, PanelContentWidth, 5f);
        y += 5f;

        // 2) cel etapu + dodatkowe
        var goals = HudUi.Img("Goals", content, null, HudUi.PanelDark);
        HudUi.Place(goals, 0f, y, PanelContentWidth, 195f);
        BuildGoals(goals.rectTransform);
        y += 195f;

        // 3) wspólny plecak
        var backpack = HudUi.Node("Backpack", content);
        HudUi.Place(backpack, 0f, y, PanelContentWidth, 300f);
        BuildBackpack(backpack);

        // 4) dół: Cofnij / Ponów
        var bottom = HudUi.Img("Bottom", content, null, HudUi.PanelDark);
        bottom.rectTransform.anchorMin = new Vector2(0f, 0f);
        bottom.rectTransform.anchorMax = new Vector2(1f, 0f);
        bottom.rectTransform.pivot = new Vector2(0.5f, 0f);
        bottom.rectTransform.anchoredPosition = Vector2.zero;
        bottom.rectTransform.sizeDelta = new Vector2(0f, 90f);

        var div2 = HudUi.Img("Divider", content, null, HudUi.Ink);
        div2.rectTransform.anchorMin = new Vector2(0f, 0f);
        div2.rectTransform.anchorMax = new Vector2(1f, 0f);
        div2.rectTransform.pivot = new Vector2(0.5f, 0f);
        div2.rectTransform.anchoredPosition = new Vector2(0f, 90f);
        div2.rectTransform.sizeDelta = new Vector2(0f, 5f);

        undoButton = MakeHistoryButton(bottom.rectTransform, 14f, "undo", "Cofnij");
        redoButton = MakeHistoryButton(bottom.rectTransform, 14f + 149f + 10f, "redo", "Ponów");
        BuildDebugKillButton();   // DEBUG-KILL
    }

    // ===== DEBUG-KILL: przycisk testowy do usunięcia (ta metoda, pole, 2 wpisy w HitTest/ClickHistory) =====
    private RectTransform debugKillRt;
    private void BuildDebugKillButton()
    {
        var b = HudUi.BorderBox("DebugKill", root, new Color(0.85f, 0.2f, 0.2f), HudUi.Ink, 3, 12, out _);
        HudUi.Place(b.rectTransform, 20f, 20f, 300f, 56f);
        debugKillRt = b.rectTransform;
        var t = HudUi.Label("Text", b.transform, "[TEST] Zabij wszystkich", 18, Color.white, TextAnchor.MiddleCenter);
        HudUi.Place(t, 0f, 0f, 300f, 56f);
    }

    private static void DebugKillAll()
    {
        GameHistory.BeforeOrder();
        foreach (var p in GameObject.FindGameObjectsWithTag("Player"))
        {
            if (p == null || !p.activeInHierarchy || p.GetComponent<UnitInventory>() == null) continue;
            UnitDeathHandler.Kill(p.GetComponent<Health>(), DeathCause.Combat);
        }
    }
    // ===== /DEBUG-KILL =====

    private void BuildGoals(RectTransform g)
    {
        var mapIcon = HudUi.Img("MapIcon", g, HudUi.Icon("map"), HudUi.Ink);
        HudUi.Place(mapIcon, 14f, 12f, 26f, 26f);

        var caption = HudUi.Label("Caption", g, "CEL ETAPU", 11, HudUi.LabelBrown);
        HudUi.Place(caption, 50f, 8f, 200f, 14f);

        goalTitle = HudUi.Label("Title", g, "Fragment mapy", 18, HudUi.Ink);
        HudUi.Place(goalTitle, 50f, 22f, 270f, 26f);

        const float chipW = 119f;
        chipFound = MakeChip(g, 50f, 52f, chipW, "map", "Znaleziony");
        var arrow = HudUi.Img("Arrow", g, HudUi.Icon("arrow", 2.8f), HudUi.InkA(0.75f));
        HudUi.Place(arrow, 50f + chipW + 7f, 60f, 20f, 20f);
        chipBase = MakeChip(g, 50f + chipW + 34f, 52f, chipW, "flag", "Do bazy");

        // --- DODATKOWE ---
        var l1 = HudUi.Img("Line", g, null, HudUi.InkA(0.18f));
        HudUi.Place(l1, 14f, 105f, 100f, 2f);
        var extra = HudUi.Label("Extra", g, "DODATKOWE", 10, HudUi.LabelBrown, TextAnchor.MiddleCenter);
        HudUi.Place(extra, 114f, 98f, 108f, 16f);
        var l2 = HudUi.Img("Line", g, null, HudUi.InkA(0.18f));
        HudUi.Place(l2, 222f, 105f, 100f, 2f);

        // gwiazdki
        var starsCard = HudUi.BorderBox("Stars", g, HudUi.Cream, HudUi.Ink, 2, 12, out _);
        HudUi.Place(starsCard, 14f, 121f, 168f, 63f);

        var starFill = HudUi.Img("StarFill", starsCard.transform, HudUi.StarFilled, HudUi.Orange);
        HudUi.Place(starFill, 10f, 8f, 20f, 20f);
        var starLine = HudUi.Img("StarLine", starsCard.transform, HudUi.Icon("star", 2f), HudUi.Ink);
        HudUi.Place(starLine, 10f, 8f, 20f, 20f);

        var starsLabel = HudUi.Label("Label", starsCard.transform, "Gwiazdki", 14, HudUi.Ink);
        HudUi.Place(starsLabel, 37f, 7f, 80f, 22f);
        starsCount = HudUi.Label("Count", starsCard.transform, "0/0", 14, HudUi.Ink, TextAnchor.MiddleRight);
        HudUi.Place(starsCount, 168f - 10f - 60f, 7f, 60f, 22f);

        starRow = HudUi.Node("Row", starsCard.transform);
        HudUi.Place(starRow, 10f, 35f, 148f, 20f);

        // tajemny kod
        Color codeBg = Todo(HudUi.PanelDark, 0.14f);
        var codeCard = HudUi.BorderBox("SecretCode", g, codeBg, Todo(HudUi.PanelDark, 0.5f), 2, 12, out _);
        HudUi.Place(codeCard, 190f, 121f, 132f, 63f);
        codeCardGroup = codeCard.gameObject.AddComponent<CanvasGroup>();
        codeCardGroup.blocksRaycasts = false;

        var docIcon = HudUi.Img("Doc", codeCard.transform, HudUi.Icon("doc"), HudUi.Ink);
        HudUi.Place(docIcon, 12f, 8f, 17f, 17f);
        var codeLabel = HudUi.Label("Label", codeCard.transform, "Tajemny kod", 12, HudUi.Ink);
        HudUi.Place(codeLabel, 33f, 6f, 95f, 20f);

        codeFoundBorder = HudUi.BorderBox("Found", codeCard.transform, codeBg, HudUi.Ink, 2, 6, out codeFoundFill);
        HudUi.Place(codeFoundBorder, 22f, 31f, 30f, 26f);
        codeFoundMark = HudUi.Label("Mark", codeFoundBorder.transform, "?", 15, HudUi.Ink, TextAnchor.MiddleCenter);
        HudUi.Stretch(codeFoundMark.rectTransform);
        codeFoundCheck = HudUi.Img("Check", codeFoundBorder.transform, HudUi.Icon("check", 3f), HudUi.Ink);
        HudUi.Center(codeFoundCheck.rectTransform, 18f, 18f);

        var codeArrow = HudUi.Img("Arrow", codeCard.transform, HudUi.Icon("arrow", 2.6f), HudUi.InkA(0.75f));
        HudUi.Place(codeArrow, 57f, 35f, 18f, 18f);

        codeBaseBorder = HudUi.BorderBox("Delivered", codeCard.transform, codeBg, HudUi.Ink, 2, 6, out codeBaseFill);
        HudUi.Place(codeBaseBorder, 80f, 31f, 30f, 26f);
        var codeFlag = HudUi.Img("Flag", codeBaseBorder.transform, HudUi.Icon("flag"), HudUi.Ink);
        HudUi.Center(codeFlag.rectTransform, 17f, 17f);
    }

    private Chip MakeChip(RectTransform parent, float x, float y, float w, string icon, string label)
    {
        var chip = new Chip();
        chip.border = HudUi.BorderBox("Chip", parent, HudUi.Orange, HudUi.Ink, 2, 8, out chip.fill);
        HudUi.Place(chip.border, x, y, w, 36f);

        var ic = HudUi.Img("Icon", chip.border.transform, HudUi.Icon(icon, 2.4f), HudUi.Ink);
        HudUi.Place(ic, 9f, 9f, 18f, 18f);

        chip.text = HudUi.Label("Text", chip.border.transform, label, 12, HudUi.Ink, TextAnchor.MiddleCenter);
        HudUi.Place(chip.text, 28f, 0f, w - 34f, 36f);
        return chip;
    }

    private static void SetChip(Chip chip, bool done)
    {
        chip.border.color = done ? HudUi.Ink : Todo(HudUi.PanelDark, 0.6f);
        chip.fill.color = done ? HudUi.Orange : Todo(HudUi.PanelDark, 0.14f);
    }

    private void BuildBackpack(RectTransform b)
    {
        var badge = HudUi.BorderBox("Badge", b, HudUi.Green, HudUi.Ink, 2, 9, out _);
        HudUi.Place(badge, 14f, 12f, 30f, 30f);
        var bag = HudUi.Img("Bag", badge.transform, HudUi.Icon("bag"), Color.white);
        HudUi.Center(bag.rectTransform, 18f, 18f);

        var title = HudUi.Label("Title", b, "Wspólny plecak", 19, HudUi.Ink);
        HudUi.Place(title, 53f, 12f, 260f, 30f);

        var w = HudUi.Label("Weapons", b, "BRONIE", 12, HudUi.LabelBrown);
        HudUi.Place(w, 14f, 54f, 150f, 16f);
        weaponsCount = HudUi.Label("WeaponsCount", b, "0/4", 12, HudUi.LabelBrown, TextAnchor.MiddleRight);
        HudUi.Place(weaponsCount, PanelContentWidth - 14f - 60f, 54f, 60f, 16f);

        const float slot = 71f;
        for (int i = 0; i < SharedBackpack.Capacity; i++)
            slots.Add(MakeSlot(b, 14f + i * (slot + 8f), 78f, slot, SlotKind.Weapon, i));

        var g = HudUi.Label("Items", b, "EKWIPUNEK", 12, HudUi.LabelBrown);
        HudUi.Place(g, 14f, 165f, 150f, 16f);
        itemsCount = HudUi.Label("ItemsCount", b, "0/4", 12, HudUi.LabelBrown, TextAnchor.MiddleRight);
        HudUi.Place(itemsCount, PanelContentWidth - 14f - 60f, 165f, 60f, 16f);

        for (int i = 0; i < SharedBackpack.Capacity; i++)
            slots.Add(MakeSlot(b, 14f + i * (slot + 8f), 189f, slot, SlotKind.Item, i));

        var hint = HudUi.Label("Hint", b, "Chwyć i przeciągnij na żołnierza", 12, HudUi.LabelBrown, TextAnchor.MiddleLeft, false);
        HudUi.Place(hint, 14f, 268f, 308f, 16f);
    }

    private Slot MakeSlot(RectTransform parent, float x, float y, float size, SlotKind kind, int index)
    {
        var s = new Slot { kind = kind, index = index };
        s.border = HudUi.BorderBox("Slot", parent, HudUi.Cream, HudUi.Ink, 2, 13, out s.fill);
        s.rt = s.border.rectTransform;
        HudUi.Place(s.rt, x, y, size, size);

        s.icon = HudUi.Img("Icon", s.border.transform, null, Color.white);
        s.icon.preserveAspect = true;
        HudUi.Stretch(s.icon.rectTransform, 11f, 11f, 11f, 11f);

        s.armedRing = HudUi.Frame("ArmedRing", s.border.transform, HudUi.Blue, 4, 17);
        HudUi.Stretch(s.armedRing.rectTransform, -5f, -5f, -5f, -5f);
        s.armedRing.gameObject.SetActive(false);
        return s;
    }

    // ----- Cofnij / Ponów -----

    private class HistoryButton
    {
        public RectTransform rt;
        public Image border, fill;
        public CanvasGroup group;
    }

    private HistoryButton undoButton, redoButton;

    /// <summary>Przycisk Cofnij / Ponów. Wyszarzony, gdy nie ma czego cofnąć albo ponowić (stan ustawia RefreshHistoryButton).</summary>
    private HistoryButton MakeHistoryButton(RectTransform parent, float x, string icon, string label)
    {
        var h = new HistoryButton();
        h.border = HudUi.BorderBox("Button_" + label, parent, HudUi.DisabledButton, Todo(HudUi.PanelDark, 0.4f), 3, 15, out h.fill);
        HudUi.Place(h.border, x, 14f, 149f, 62f);
        h.rt = h.border.rectTransform;
        h.group = h.border.gameObject.AddComponent<CanvasGroup>();
        h.group.alpha = 0.55f;
        h.group.blocksRaycasts = false;

        var ic = HudUi.Img("Icon", h.border.transform, HudUi.Icon(icon, 2.4f), HudUi.Ink);
        HudUi.Place(ic, 26f, 17f, 28f, 28f);
        var t = HudUi.Label("Text", h.border.transform, label, 16, HudUi.Ink);
        HudUi.Place(t, 61f, 16f, 80f, 30f);
        return h;
    }

    private void RefreshHistoryButton(HistoryButton b, bool active)
    {
        if (b == null) return;
        bool hovered = active && Contains(b.rt, Input.mousePosition);
        b.group.alpha = active ? 1f : 0.55f;
        b.border.color = active ? HudUi.Ink : Todo(HudUi.PanelDark, 0.4f);
        b.fill.color = !active ? HudUi.DisabledButton : (hovered ? Color.white : HudUi.Cream);
    }

    /// <summary>Skróty: Ctrl+Z = Cofnij, Ctrl+Y albo Ctrl+Shift+Z = Ponów (na Macu także Cmd).</summary>
    private void HandleHistoryShortcuts()
    {
        if (SaveLoadPanel.IsOpen || SaveSystem.Busy) return;
        bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl) ||
                    Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand);
        if (!ctrl) return;
        bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);

        if (Input.GetKeyDown(KeyCode.Z))
            ClickHistory(shift ? 1 : -1);
        else if (Input.GetKeyDown(KeyCode.Y))
            ClickHistory(1);
    }

    private void ClickHistory(int which)
    {
        CancelItem();
        if (which == 2) { DebugKillAll(); return; }   // DEBUG-KILL
        if (which < 0)
        {
            if (GameHistory.CanUndo) GameHistory.Undo();
        }
        else
        {
            if (GameHistory.CanRedo) GameHistory.Redo();
        }
    }

    private void BuildSoldierBar()
    {
        // pasek na dole, wyśrodkowany w obszarze mapy (bez prawego panelu)
        bar = HudUi.Node("Soldiers", root);
        bar.anchorMin = new Vector2(0f, 0f);
        bar.anchorMax = new Vector2(1f, 0f);
        bar.pivot = new Vector2(0.5f, 0f);
        bar.offsetMin = new Vector2(0f, 24f);
        bar.offsetMax = new Vector2(-PanelWidth, 24f + 140f);

        // portrety leżą w osobnym obszarze (przycinanym między strzałkami), strzałki są nad nimi
        cardsRoot = HudUi.Node("Cards", bar);
        cardsRoot.anchorMin = Vector2.zero;
        cardsRoot.anchorMax = Vector2.one;
        cardsRoot.pivot = new Vector2(0.5f, 0f);
        cardsRoot.offsetMin = new Vector2(0f, 0f);
        cardsRoot.offsetMax = new Vector2(0f, 40f);
        cardsRoot.gameObject.AddComponent<RectMask2D>().enabled = false;

        arrowLeft = MakeArrow(bar, true, out arrowLeftGroup, out arrowLeftFill);
        arrowRight = MakeArrow(bar, false, out arrowRightGroup, out arrowRightFill);

        hintPill = MakePill(bar, HudUi.Blue, 15, 186f, out hintText);
        toastPill = MakePill(bar, HudUi.Green, 15, 150f, out toastText);

        // „Etap ukończony!” u góry obszaru mapy
        var top = HudUi.Node("TopArea", root);
        top.anchorMin = new Vector2(0f, 1f);
        top.anchorMax = new Vector2(1f, 1f);
        top.pivot = new Vector2(0.5f, 1f);
        top.offsetMin = new Vector2(0f, -110f);
        top.offsetMax = new Vector2(-PanelWidth, -30f);
        banner = MakePill(top, HudUi.Green, 30, 10f, out var bannerText);
        bannerText.text = "Etap ukończony!";
        FitPill(banner, bannerText, 56f, 44f);
    }

    /// <summary>Strzałka do przewijania portretów (lewa albo prawa).</summary>
    private RectTransform MakeArrow(RectTransform parent, bool left, out CanvasGroup group, out Image fill)
    {
        var box = HudUi.BorderBox(left ? "ArrowLeft" : "ArrowRight", parent, HudUi.Cream, HudUi.Ink, 3, 14, out fill);
        var rt = box.rectTransform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(ArrowWidth, ArrowHeight);

        var icon = HudUi.Img("Icon", box.transform, HudUi.Icon("arrow", 3f), HudUi.Ink);
        HudUi.Center(icon.rectTransform, 26f, 26f);
        if (left) icon.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 180f);

        group = box.gameObject.AddComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        box.gameObject.SetActive(false);
        return rt;
    }

    /// <summary>
    /// Układ portretów: jeśli wszystkie się mieszczą – wyśrodkowane; jeśli nie – widać tylu, ilu się zmieści,
    /// a po bokach pojawiają się strzałki do przewijania.
    /// </summary>
    private void LayoutCards()
    {
        int count = cards.Count;

        // szerokość obszaru mapy liczona z rozmiaru ekranu (bar.rect bywa niepoprawny w pierwszych klatkach,
        // zanim Canvas przeliczy skalę – wtedy strzałki pokazywały się na chwilę bez potrzeby)
        if (Screen.width <= 0 || Screen.height <= 0) return;
        float barWidth = Screen.width / (Screen.height / RefHeight) - PanelWidth;
        if (barWidth < 200f) return;

        // strzałki tylko wtedy, gdy portrety naprawdę się nie mieszczą (bez strzałek)
        float allWidth = count * CardStep - 14f + 20f;
        bool scroll = allWidth > barWidth;

        float available = barWidth - 2f * (ArrowWidth + ArrowGap) - 20f;
        int maxVisible = Mathf.Max(1, Mathf.FloorToInt((available + 14f) / CardStep));

        int visible = scroll ? maxVisible : count;
        scrollIndex = scroll ? Mathf.Clamp(scrollIndex, 0, count - visible) : 0;

        float first = -(visible - 1) * CardStep * 0.5f;
        entryX = first + visible * CardStep;   // miejsce tuż za prawym brzegiem grupy
        for (int i = 0; i < count; i++)
        {
            var c = cards[i];
            int slot = i - scrollIndex;
            bool show = slot >= 0 && slot < visible;
            if (c.rt.gameObject.activeSelf != show) c.rt.gameObject.SetActive(show);

            if (show)
            {
                c.baseX = first + slot * CardStep;
            }
            else
            {
                // ukryte portrety czekają tuż za krawędzią grupy – po przewinięciu wjeżdżają z właściwej strony
                c.baseX = slot < 0 ? first - CardStep : entryX;
                c.x = c.baseX;
                c.placed = true;
            }
        }

        if (arrowLeft.gameObject.activeSelf != scroll) arrowLeft.gameObject.SetActive(scroll);
        if (arrowRight.gameObject.activeSelf != scroll) arrowRight.gameObject.SetActive(scroll);

        // przy przewijaniu portrety są przycinane do obszaru między strzałkami – wysuwają się spod strzałek
        var mask = cardsRoot.GetComponent<RectMask2D>();
        if (mask.enabled != scroll) mask.enabled = scroll;
        float clip = scroll ? Mathf.Max(0f, barWidth * 0.5f - ((visible - 1) * CardStep * 0.5f + 46f + ArrowGap)) : 0f;
        cardsRoot.offsetMin = new Vector2(clip, 0f);
        cardsRoot.offsetMax = new Vector2(-clip, 40f);
        if (!scroll) return;

        // strzałki przy krawędziach widocznej grupy, na wysokości środka portretów
        float halfGroup = (visible - 1) * CardStep * 0.5f + 46f;
        const float centerY = 132f - 46f;
        arrowLeft.anchoredPosition = new Vector2(-halfGroup - ArrowGap - ArrowWidth * 0.5f, centerY);
        arrowRight.anchoredPosition = new Vector2(halfGroup + ArrowGap + ArrowWidth * 0.5f, centerY);

        // na końcu listy strzałka jest wyszarzona
        arrowLeftGroup.alpha = scrollIndex > 0 ? 1f : 0.35f;
        arrowRightGroup.alpha = scrollIndex < count - visible ? 1f : 0.35f;
    }

    /// <summary>Delikatny hover strzałki: jaśniejsze tło i minimalne powiększenie (tylko gdy da się przewinąć).</summary>
    private void UpdateArrowHover(RectTransform arrow, Image fill, CanvasGroup group)
    {
        if (arrow == null || !arrow.gameObject.activeInHierarchy) return;
        bool active = group.alpha > 0.9f;
        bool hovered = active && RectTransformUtility.RectangleContainsScreenPoint(arrow, Input.mousePosition, null);

        fill.color = hovered ? Color.white : HudUi.Cream;
        float target = hovered ? 1.05f : 1f;
        float s = Mathf.MoveTowards(arrow.localScale.x, target, 0.6f * Time.unscaledDeltaTime);
        arrow.localScale = new Vector3(s, s, 1f);
    }

    private void Scroll(int delta)
    {
        scrollIndex += delta;
        LayoutCards();
    }

    /// <summary>Zaokrąglona pastylka z tekstem, wyśrodkowana w poziomie, y = odległość od dołu rodzica.</summary>
    private RectTransform MakePill(RectTransform parent, Color color, int fontSize, float y, out Text text)
    {
        var box = HudUi.BorderBox("Pill", parent, color, HudUi.Ink, 2, 18, out _);
        var rt = box.rectTransform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0f);
        rt.pivot = new Vector2(0.5f, 0f);
        rt.anchoredPosition = new Vector2(0f, y);
        rt.sizeDelta = new Vector2(200f, 32f);

        text = HudUi.Label("Text", box.transform, "", fontSize, HudUi.Cream, TextAnchor.MiddleCenter);
        HudUi.Stretch(text.rectTransform);
        box.gameObject.SetActive(false);
        return rt;
    }

    private static void FitPill(RectTransform pill, Text text, float padding = 36f, float height = 32f)
    {
        pill.sizeDelta = new Vector2(Mathf.Max(80f, text.preferredWidth + padding), height);
    }

    // ------------------------------------------------------------------
    //  Portrety żołnierzy
    // ------------------------------------------------------------------

    private Card MakeCard(GameObject unit, int index, float x)
    {
        var c = new Card
        {
            unit = unit,
            health = unit.GetComponent<Health>(),
            inventory = unit.GetComponent<UnitInventory>(),
            selectable = unit.GetComponent<SelectableHighlight>(),
            quest = unit.GetComponent<QuestCarrier>(),
            body = DeathAnimations.FindBodyRenderer(unit),
            melee = unit.GetComponent<PlayerMeleeAttack>(),
            baseX = x
        };
        if (c.health != null)
        {
            var card = c;
            c.onDamaged = () => card.lastHurt = Time.time;
            c.health.OnDamaged += c.onDamaged;
        }

        c.rt = HudUi.Node("Soldier_" + index, cardsRoot);
        c.rt.anchorMin = c.rt.anchorMax = new Vector2(0.5f, 0f);
        c.rt.pivot = new Vector2(0.5f, 0f);
        c.rt.anchoredPosition = new Vector2(x, 0f);
        c.rt.sizeDelta = new Vector2(92f, 132f);
        c.group = c.rt.gameObject.AddComponent<CanvasGroup>();
        c.group.blocksRaycasts = false;

        // podświetlenie miejsca upuszczenia przedmiotu
        c.dropFill = HudUi.Img("DropFill", c.rt, HudUi.Circle, new Color(HudUi.Blue.r, HudUi.Blue.g, HudUi.Blue.b, 0.22f));
        HudUi.Place(c.dropFill, -3f, -3f, 98f, 98f);
        c.dropRing = HudUi.Img("DropRing", c.rt, HudUi.Ring(6), HudUi.Blue);
        HudUi.Place(c.dropRing, -3f, -3f, 98f, 98f);

        // zaznaczenie: zielony pierścień z ciemną obwódką
        c.selRingInk = HudUi.Img("SelectInk", c.rt, HudUi.Ring(12), HudUi.Ink);
        HudUi.Place(c.selRingInk, 0f, 0f, 92f, 92f);
        c.selRing = HudUi.Img("Select", c.rt, HudUi.Ring(7), HudUi.SelectGreen);
        HudUi.Place(c.selRing, 2f, 2f, 88f, 88f);

        // portret: koło w kolorze żołnierza + obrazek jednostki przycięty do koła
        var circle = HudUi.Img("Portrait", c.rt, HudUi.Circle, CardWhite);
        c.background = circle;
        HudUi.Place(circle, 8f, 8f, 76f, 76f);
        circle.gameObject.AddComponent<Mask>().showMaskGraphic = true;

        // portret statyczny: obrazek jednostki z chwili utworzenia karty (nie podąża za animacją chodu)
        c.portrait = HudUi.Img("Unit", circle.transform, PortraitFor(unit, c.body), Color.white);
        c.portrait.preserveAspect = true;
        HudUi.Center(c.portrait.rectTransform, 92f, 92f, 0f, -8f);

        // czaszka (pokazywana po śmierci) – prototyp z kształtów
        c.skull = BuildSkull(circle.transform);
        c.skull.gameObject.SetActive(false);

        var rim = HudUi.Img("Rim", c.rt, HudUi.Ring(5), HudUi.Ink);
        HudUi.Place(rim, 8f, 8f, 76f, 76f);

        // hover: jasny pierścień wokół portretu
        c.hoverRing = HudUi.Img("Hover", c.rt, HudUi.Ring(6), new Color(1f, 1f, 1f, 0.85f));
        HudUi.Place(c.hoverRing, 3f, 3f, 86f, 86f);
        c.hoverRing.enabled = false;

        // broń (lewy dół) i ekwipunek (prawy dół)
        c.weaponBorder = HudUi.BorderBox("Weapon", c.rt, HudUi.Cream, HudUi.Ink, 3, 10, out c.weaponFill);
        HudUi.Place(c.weaponBorder, 0f, 54f, 32f, 32f);
        c.weaponIcon = HudUi.Img("Icon", c.weaponBorder.transform, null, Color.white);
        c.weaponIcon.preserveAspect = true;
        HudUi.Stretch(c.weaponIcon.rectTransform, 5f, 5f, 5f, 5f);

        c.gearBorder = HudUi.BorderBox("Gear", c.rt, HudUi.Cream, HudUi.Ink, 3, 10, out c.gearFill);
        HudUi.Place(c.gearBorder, 60f, 54f, 32f, 32f);
        c.gearIcon = HudUi.Img("Icon", c.gearBorder.transform, null, Color.white);
        c.gearIcon.preserveAspect = true;
        HudUi.Stretch(c.gearIcon.rectTransform, 5f, 5f, 5f, 5f);

        // kawałek mapy / tajemny kod (prawy górny róg)
        c.questBadge = HudUi.BorderBox("Quest", c.rt, HudUi.Orange, HudUi.Ink, 2, 13, out _);
        HudUi.Place(c.questBadge, 64f, 0f, 28f, 28f);
        c.questIcon = HudUi.Img("Icon", c.questBadge.transform, null, Color.white);
        c.questIcon.preserveAspect = true;
        HudUi.Stretch(c.questIcon.rectTransform, 4f, 4f, 4f, 4f);

        // pasek życia
        var hpBorder = HudUi.BorderBox("Hp", c.rt, new Color(0.19f, 0.17f, 0.15f), HudUi.Ink, 2, 4, out _);
        HudUi.Place(hpBorder, 8f, 92f, 76f, 9f);
        var hpArea = HudUi.Node("Area", hpBorder.transform);
        HudUi.Stretch(hpArea, 2f, 2f, 2f, 2f);
        c.hpFill = HudUi.Img("Fill", hpArea, null, HudUi.SelectGreen);
        HudUi.Stretch(c.hpFill.rectTransform);   // szerokość ustawia anchorMax.x = część życia

        // nazwa broni
        var pill = HudUi.RoundBox("Label", c.rt, new Color(0.176f, 0.102f, 0.055f, 0.85f), 11);
        c.pill = pill.rectTransform;
        c.pill.anchorMin = c.pill.anchorMax = new Vector2(0.5f, 1f);
        c.pill.pivot = new Vector2(0.5f, 1f);
        c.pill.anchoredPosition = new Vector2(0f, -107f);
        c.pill.sizeDelta = new Vector2(80f, 22f);
        c.pillText = HudUi.Label("Text", pill.transform, "", 12, HudUi.Cream, TextAnchor.MiddleCenter);
        HudUi.Stretch(c.pillText.rectTransform);

        return c;
    }

    private void RefreshCard(Card c, bool dropHover)
    {
        // płynne przesuwanie na nowe miejsce (np. gdy ktoś zginął)
        if (!c.placed) { c.x = Mathf.Max(entryX, c.baseX + CardStep); c.placed = true; }   // nowy portret wjeżdża z prawej
        c.x = Mathf.MoveTowards(c.x, c.baseX, SlideSpeed * Time.unscaledDeltaTime);
        c.rt.anchoredPosition = new Vector2(c.x, 0f);   // portret nie podskakuje przy zaznaczeniu

        // śmierć: czaszka, potem znikanie
        if (!c.dead && (c.unit == null || (c.health != null && c.health.CurrentHP <= 0)))
            MarkDead(c);
        if (c.dead)
        {
            float t = Time.unscaledTime - c.deadSince;
            c.group.alpha = t < SkullSeconds ? 1f : Mathf.Clamp01(1f - (t - SkullSeconds) / FadeSeconds);
            return;
        }

        bool selected = c.selectable != null && c.selectable.IsSelected;
        c.selRing.enabled = selected;
        c.selRingInk.enabled = selected;

        // hover: tylko biały pierścień (portret nie zmienia rozmiaru)
        bool hovered = !dropHover && InCardArea(c, Input.mousePosition) && CardUnderPointer(Input.mousePosition) == cards.IndexOf(c);
        c.hoverRing.enabled = hovered && !selected;
        if (c.rt.localScale.x != 1f) c.rt.localScale = new Vector3(1f, 1f, 1f);

        // tło: białe; walka – lekko czerwone i miga; umiera (mało życia) – mocno czerwone, bez migania
        float hpNow = c.health != null && c.health.MaxHP > 0 ? c.health.CurrentHP / (float)c.health.MaxHP : 1f;
        bool fighting = Time.time - c.lastHurt < CombatMemory || (c.melee != null && c.melee.IsInCombat);
        if (hpNow <= DyingHpRatio)
            c.background.color = DyingRed;
        else if (fighting)
            c.background.color = Color.Lerp(CardWhite, CombatRed, 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 6f));
        else
            c.background.color = CardWhite;

        c.dropFill.enabled = dropHover;
        c.dropRing.enabled = dropHover;

        // portret
        if (c.portrait.sprite == null) c.portrait.sprite = PortraitFor(c.unit, c.body);
        c.portrait.enabled = c.portrait.sprite != null;

        // życie
        float hp = c.health != null && c.health.MaxHP > 0 ? Mathf.Clamp01(c.health.CurrentHP / (float)c.health.MaxHP) : 1f;
        c.hpFill.rectTransform.anchorMax = new Vector2(hp, 1f);
        c.hpFill.color = hp > 0.6f ? HudUi.SelectGreen : (hp > 0.3f ? HudUi.HpYellow : HudUi.HpRed);

        // broń
        var weapon = c.inventory != null ? c.inventory.EquippedWeapon : null;
        SetBadge(c.weaponBorder, c.weaponFill, c.weaponIcon, weapon != null ? weapon.icon : null, weapon != null);

        // ekwipunek
        var item = c.inventory != null && c.inventory.HasItem() ? c.inventory.CarriedItem : null;
        SetBadge(c.gearBorder, c.gearFill, c.gearIcon, item != null ? item.icon : null, item != null);

        // kawałek mapy / tajemny kod
        bool carrying = c.quest != null && c.quest.Carried != QuestItem.None;
        if (c.questBadge.gameObject.activeSelf != carrying) c.questBadge.gameObject.SetActive(carrying);
        if (carrying)
        {
            c.questIcon.sprite = c.quest.CarriedIcon;
            c.questIcon.enabled = c.quest.CarriedIcon != null;
        }

        // podpis: nazwa broni
        string label = weapon != null && !string.IsNullOrEmpty(weapon.displayName) ? weapon.displayName : "Bez broni";
        if (c.pillText.text != label)
        {
            c.pillText.text = label;
            c.pill.sizeDelta = new Vector2(Mathf.Clamp(c.pillText.preferredWidth + 18f, 60f, 150f), 22f);
        }
    }

    /// <summary>Stały obrazek portretu: z ustawień albo zapamiętany przy pierwszym pojawieniu się żołnierza.</summary>
    private Sprite PortraitFor(GameObject unit, SpriteRenderer body)
    {
        var s = GameHudSettings.Instance;
        if (s != null && s.portraitSprite != null) return s.portraitSprite;
        if (unit == null) return null;
        if (portraitByUnit.TryGetValue(unit, out var cached) && cached != null) return cached;

        var sprite = body != null ? body.sprite : null;
        if (sprite != null) portraitByUnit[unit] = sprite;
        return sprite;
    }

    private int TintFor(GameObject unit)
    {
        if (unit == null) return 0;
        if (!tintByUnit.TryGetValue(unit, out int t))
        {
            t = nextTint++;
            tintByUnit[unit] = t;
        }
        return t;
    }

    private static void SetBadge(Image border, Image fill, Image icon, Sprite sprite, bool filled)
    {
        border.color = filled ? HudUi.Ink : new Color(HudUi.Ink.r, HudUi.Ink.g, HudUi.Ink.b, 0.55f);
        fill.color = filled ? HudUi.Cream : new Color(HudUi.Cream.r, HudUi.Cream.g, HudUi.Cream.b, 0.55f);
        icon.sprite = sprite;
        icon.enabled = filled && sprite != null;
    }

    private static bool IsAlivePlayer(GameObject u)
    {
        if (u == null || !u.activeInHierarchy) return false;
        if (u.GetComponent<UnitInventory>() == null) return false;
        var hp = u.GetComponent<Health>();
        return hp == null || hp.CurrentHP > 0;
    }

    private void RefreshRoster()
    {
        bool changed = roster.RemoveAll(u => !IsAlivePlayer(u)) > 0;

        var players = GameObject.FindGameObjectsWithTag("Player");
        System.Array.Sort(players, (a, b) => string.CompareOrdinal(a.name, b.name));
        foreach (var p in players)
        {
            if (roster.Count >= MaxSoldiers) break;
            if (!IsAlivePlayer(p) || roster.Contains(p)) continue;
            roster.Add(p);
            changed = true;
        }

        // nowi żołnierze dostają portret na końcu listy; zmarli zostają (czaszka), dopóki nie znikną
        bool added = false;
        foreach (var u in roster)
        {
            bool has = false;
            foreach (var c in cards) if (c.unit == u) { has = true; break; }
            if (has) continue;
            var card = MakeCard(u, cards.Count, 0f);
            card.placed = false;
            cards.Add(card);
            added = true;
        }

        // portrety, które już znikły, usuwamy – pozostałe płynnie zajmą ich miejsce
        for (int i = cards.Count - 1; i >= 0; i--)
        {
            var c = cards[i];
            if (!c.dead || Time.unscaledTime - c.deadSince < SkullSeconds + FadeSeconds) continue;
            RemoveCard(c);
            cards.RemoveAt(i);
            changed = true;
        }

        if (added || changed)
        {
            // komunikaty zawsze nad portretami
            hintPill.SetAsLastSibling();
            toastPill.SetAsLastSibling();
        }
    }

    private void MarkDead(Card c)
    {
        c.dead = true;
        c.deadSince = Time.unscaledTime;
        c.background.color = DeadGrey;
        c.portrait.enabled = false;
        c.skull.gameObject.SetActive(true);
        c.hoverRing.enabled = false;
        c.rt.localScale = Vector3.one;
        c.selRing.enabled = false;
        c.selRingInk.enabled = false;
        c.dropFill.enabled = false;
        c.dropRing.enabled = false;
        c.weaponBorder.gameObject.SetActive(false);
        c.gearBorder.gameObject.SetActive(false);
        c.questBadge.gameObject.SetActive(false);
        c.hpFill.rectTransform.anchorMax = new Vector2(0f, 1f);
        c.pillText.text = "Poległ";
        c.pill.sizeDelta = new Vector2(Mathf.Clamp(c.pillText.preferredWidth + 18f, 60f, 150f), 22f);
    }

    private void RemoveCard(Card c)
    {
        if (c.health != null && c.onDamaged != null) c.health.OnDamaged -= c.onDamaged;
        if (c.rt != null) Destroy(c.rt.gameObject);
    }

    /// <summary>Prototyp czaszki z prostych kształtów (docelowo grafika).</summary>
    private static RectTransform BuildSkull(Transform parent)
    {
        var root = HudUi.Node("Skull", parent);
        HudUi.Center(root, 76f, 76f);

        Color bone = HudUi.Hex(0xf3ead8);
        var head = HudUi.Img("Head", root, HudUi.Circle, bone);
        HudUi.Center(head.rectTransform, 46f, 42f, 0f, 6f);
        var jaw = HudUi.RoundBox("Jaw", root, bone, 6);
        HudUi.Center(jaw.rectTransform, 30f, 16f, 0f, -16f);

        var eyeL = HudUi.Img("EyeL", root, HudUi.Circle, HudUi.Ink);
        HudUi.Center(eyeL.rectTransform, 13f, 14f, -9f, 6f);
        var eyeR = HudUi.Img("EyeR", root, HudUi.Circle, HudUi.Ink);
        HudUi.Center(eyeR.rectTransform, 13f, 14f, 9f, 6f);
        var nose = HudUi.Img("Nose", root, HudUi.Circle, HudUi.Ink);
        HudUi.Center(nose.rectTransform, 6f, 7f, 0f, -5f);

        for (int i = -1; i <= 1; i++)
        {
            var tooth = HudUi.Img("Tooth", root, null, HudUi.Ink);
            HudUi.Center(tooth.rectTransform, 2f, 9f, i * 7f, -17f);
        }
        return root;
    }

    // ------------------------------------------------------------------
    //  Odświeżanie: cel etapu i plecak
    // ------------------------------------------------------------------

    private void RefreshGoals()
    {
        int total = 0, found = 0, delivered = 0, starsTotal = 0, starsFound = 0;
        bool codeExists = false, codeFound = false, codeDelivered = false, completed = false;

        if (StageGoals.Exists)
        {
            var g = StageGoals.Instance;
            total = g.MapPiecesTotal; found = g.MapPiecesFound; delivered = g.MapPiecesDelivered;
            starsTotal = g.StarsTotal; starsFound = g.StarsFound;
            codeExists = g.SecretCodeExists; codeFound = g.SecretCodeFound; codeDelivered = g.SecretCodeDelivered;
            completed = g.StageCompleted;
        }

        // kawałki mapy: przy jednym – jak w projekcie; przy kilku – liczniki (liczba znana dopiero po znalezieniu pierwszego)
        if (total <= 1)
        {
            goalTitle.text = "Fragment mapy";
            chipFound.text.text = "Znaleziony";
            chipBase.text.text = "Do bazy";
        }
        else
        {
            goalTitle.text = "Fragmenty mapy";
            chipFound.text.text = found > 0 ? "Znalezione " + found + "/" + total : "Znalezione ?";
            chipBase.text.text = found > 0 ? "W bazie " + delivered + "/" + total : "Do bazy";
        }
        SetChip(chipFound, total > 0 && found >= total);
        SetChip(chipBase, total > 0 && delivered >= total);

        // gwiazdki
        starsCount.text = starsTotal > 0 ? starsFound + "/" + starsTotal : "–";
        if (starFills.Count != starsTotal) RebuildStars(starsTotal);
        for (int i = 0; i < starFills.Count; i++)
        {
            bool on = i < starsFound;
            starFills[i].color = on ? HudUi.Orange : Todo(HudUi.Cream, 0.14f);
            starOutlines[i].color = on ? HudUi.Ink : Todo(HudUi.Cream, 0.5f);
        }

        // tajemny kod
        codeCardGroup.alpha = codeExists ? 1f : 0.45f;
        codeFoundBorder.color = codeFound ? HudUi.Ink : Todo(HudUi.PanelDark, 0.6f);
        codeFoundFill.color = codeFound ? HudUi.Orange : Todo(HudUi.PanelDark, 0.14f);
        codeFoundMark.enabled = !codeFound;
        codeFoundCheck.enabled = codeFound;
        codeBaseBorder.color = codeDelivered ? HudUi.Ink : Todo(HudUi.PanelDark, 0.6f);
        codeBaseFill.color = codeDelivered ? HudUi.Orange : Todo(HudUi.PanelDark, 0.14f);

        if (banner.gameObject.activeSelf != completed) banner.gameObject.SetActive(completed);
    }

    private void RebuildStars(int total)
    {
        for (int i = starRow.childCount - 1; i >= 0; i--) Destroy(starRow.GetChild(i).gameObject);
        starFills.Clear();
        starOutlines.Clear();
        if (total <= 0) return;

        float cell = 148f / total;
        float size = Mathf.Min(20f, cell - 1f);
        for (int i = 0; i < total; i++)
        {
            float x = i * cell + (cell - size) * 0.5f;
            var fill = HudUi.Img("StarFill", starRow, HudUi.StarFilled, HudUi.Orange);
            HudUi.Place(fill, x, (20f - size) * 0.5f, size, size);
            var line = HudUi.Img("StarLine", starRow, HudUi.Icon("star", 2f), HudUi.Ink);
            HudUi.Place(line, x, (20f - size) * 0.5f, size, size);
            starFills.Add(fill);
            starOutlines.Add(line);
        }
    }

    private void RefreshBackpack()
    {
        int weapons = 0, items = 0;
        if (SharedBackpack.Exists)
        {
            weapons = SharedBackpack.Instance.Weapons.Count;
            items = SharedBackpack.Instance.Items.Count;
        }

        weaponsCount.text = weapons + "/" + SharedBackpack.Capacity;
        itemsCount.text = items + "/" + SharedBackpack.Capacity;

        foreach (var s in slots)
        {
            Sprite icon = null;
            string itemName = null;
            bool filled = false;

            if (s.kind == SlotKind.Weapon && s.index < weapons)
            {
                var w = SharedBackpack.Instance.Weapons[s.index];
                filled = w != null;
                if (filled) { icon = w.icon; itemName = w.displayName; }
            }
            else if (s.kind == SlotKind.Item && s.index < items)
            {
                var it = SharedBackpack.Instance.Items[s.index];
                filled = it != null;
                if (filled) { icon = it.icon; itemName = it.displayName; }
            }

            s.filled = filled;
            s.itemName = itemName;
            s.border.color = filled ? HudUi.Ink : Todo(HudUi.Panel, 0.65f);
            s.fill.color = filled ? HudUi.Cream : Todo(HudUi.Panel, 0.1f);
            s.icon.sprite = icon;
            s.icon.enabled = filled && icon != null;
            s.armedRing.gameObject.SetActive(filled && armedKind == s.kind && armedIndex == s.index);
        }

        // uzbrojony / przeciągany przedmiot zniknął z plecaka
        if (armedKind != SlotKind.None && FindSlot(armedKind, armedIndex) is Slot a && !a.filled) CancelItem();
        if (dragging && FindSlot(dragKind, dragIndex) is Slot d && !d.filled) CancelItem();
    }

    private Slot FindSlot(SlotKind kind, int index)
    {
        foreach (var s in slots)
            if (s.kind == kind && s.index == index) return s;
        return null;
    }

    // ------------------------------------------------------------------
    //  Pętla
    // ------------------------------------------------------------------

    private void Update()
    {
        if (!built) return;

        bool show = (GameHudSettings.Instance == null || GameHudSettings.Instance.showHud) && TileLogicManager.Instance != null;
        if (canvas.enabled != show) canvas.enabled = show;
        ApplyCameraRect(show);
        if (!show)
        {
            CancelItem();
            swallowClick = false;
            return;
        }

        // ekran zwycięstwa/porażki zasłania panel – bez obsługi myszy pod spodem
        if (StageFlow.Active)
        {
            CancelItem();
            swallowClick = false;
            return;
        }

        HandleHistoryShortcuts();

        refreshTimer -= Time.unscaledDeltaTime;
        if (refreshTimer <= 0f)
        {
            refreshTimer = 0.15f;
            RefreshRoster();
            LayoutCards();
            RefreshGoals();
            RefreshBackpack();
        }

        HandleInput();
        UpdateGhost();

        // portrety (co klatkę – zaznaczenie i życie reagują od razu)
        int hover = dragging || armedKind != SlotKind.None ? CardUnderPointer(Input.mousePosition) : -1;
        for (int i = 0; i < cards.Count; i++) RefreshCard(cards[i], i == hover);

        minimap.Tick(roster);
        UpdateArrowHover(arrowLeft, arrowLeftFill, arrowLeftGroup);
        UpdateArrowHover(arrowRight, arrowRightFill, arrowRightGroup);
        RefreshHistoryButton(undoButton, GameHistory.CanUndo);
        RefreshHistoryButton(redoButton, GameHistory.CanRedo);
        UpdatePills();
    }

    /// <summary>Kamera gry rysuje tylko obszar na lewo od panelu (mapa nie chowa się pod panelem).</summary>
    private void ApplyCameraRect(bool hudVisible)
    {
        var cam = Camera.main;
        if (cam == null) return;

        float width = 1f;
        if (hudVisible && Screen.width > 0 && Screen.height > 0)
        {
            float scale = Screen.height / RefHeight;
            width = Mathf.Clamp(1f - PanelWidth * scale / Screen.width, 0.3f, 1f);
        }

        var r = cam.rect;
        if (Mathf.Abs(r.width - width) > 0.0005f || Mathf.Abs(r.x) > 0.0005f)
            cam.rect = new Rect(0f, r.y, width, r.height);
    }

    private void RestoreCamera()
    {
        var cam = Camera.main;
        if (cam == null) return;
        var r = cam.rect;
        if (r.width < 0.999f) cam.rect = new Rect(0f, r.y, 1f, r.height);
    }

    // ------------------------------------------------------------------
    //  Mysz
    // ------------------------------------------------------------------

    private static bool Contains(RectTransform rt, Vector2 screenPoint)
    {
        return rt != null && rt.gameObject.activeInHierarchy &&
               RectTransformUtility.RectangleContainsScreenPoint(rt, screenPoint, null);
    }

    private int CardUnderPointer(Vector2 p)
    {
        for (int i = 0; i < cards.Count; i++)
            if (!cards[i].dead && InCardArea(cards[i], p)) return i;
        return -1;
    }

    /// <summary>
    /// Pole klikalne portretu: pełna szerokość kroku (portret + połowa odstępu z każdej strony), więc pola
    /// sąsiednich portretów stykają się, ale nie nachodzą na siebie (lewa krawędź należy do pola, prawa – już nie).
    /// Liczone w układzie paska, więc powiększenie przy hover go nie zmienia.
    /// </summary>
    private bool InCardArea(Card c, Vector2 screen)
    {
        if (c.rt == null || !c.rt.gameObject.activeInHierarchy) return false;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(bar, screen, null, out var local)) return false;

        // local: (0,0) na środku dolnej krawędzi paska (pivot paska) – tam też kotwiczą portrety
        float dx = local.x - c.x;
        float dy = local.y;
        const float half = CardStep * 0.5f;
        return dx >= -half && dx < half && dy >= -8f && dy <= 132f + 8f;
    }

    private Hit HitTest(Vector2 p)
    {
        var hit = new Hit { kind = HitKind.None, slotKind = SlotKind.None, index = -1 };
        if (!Visible) return hit;

        if (Contains(arrowLeft, p)) { hit.kind = HitKind.Arrow; hit.index = -1; return hit; }
        if (Contains(arrowRight, p)) { hit.kind = HitKind.Arrow; hit.index = 1; return hit; }

        int card = CardUnderPointer(p);
        if (card >= 0)
        {
            hit.kind = HitKind.Card;
            hit.index = card;
            return hit;
        }

        if (debugKillRt != null && Contains(debugKillRt, p)) { hit.kind = HitKind.History; hit.index = 2; return hit; }   // DEBUG-KILL

        if (Contains(panel, p))
        {
            hit.kind = HitKind.Panel;
            if (minimap != null && minimap.Contains(p)) { hit.kind = HitKind.Minimap; return hit; }
            if (undoButton != null && Contains(undoButton.rt, p)) { hit.kind = HitKind.History; hit.index = -1; return hit; }
            if (redoButton != null && Contains(redoButton.rt, p)) { hit.kind = HitKind.History; hit.index = 1; return hit; }
            foreach (var s in slots)
            {
                if (!Contains(s.rt, p)) continue;
                hit.kind = HitKind.Slot;
                hit.slotKind = s.kind;
                hit.index = s.index;
                break;
            }
        }
        return hit;
    }

    private void HandleInput()
    {
        Vector2 m = Input.mousePosition;

        // PPM albo Esc anuluje wybór / przeciąganie przedmiotu
        if ((Input.GetMouseButtonDown(1) || Input.GetKeyDown(KeyCode.Escape)) && (armedKind != SlotKind.None || dragging))
        {
            CancelItem();
            swallowClick = true;
        }

        if (Input.GetMouseButtonDown(0))
        {
            pressHit = HitTest(m);
            pressPos = m;
            pressing = pressHit.kind != HitKind.None;

            // klik w mapę z wybranym przedmiotem: daj go żołnierzowi pod kursorem albo anuluj wybór
            if (!pressing && armedKind != SlotKind.None)
            {
                var unit = UnitUnderCursor(m);
                if (unit != null) Assign(armedKind, armedIndex, unit);
                else CancelItem();
                swallowClick = true;
            }
        }

        if (pressing && Input.GetMouseButton(0))
        {
            if (pressHit.kind == HitKind.Minimap)
            {
                minimap.MoveCameraTo(m);
            }
            else if (pressHit.kind == HitKind.Slot && !dragging && Vector2.Distance(m, pressPos) > 8f)
            {
                var s = FindSlot(pressHit.slotKind, pressHit.index);
                if (s != null && s.filled) BeginDrag(s);
            }
        }


        if (pressing && Input.GetMouseButtonUp(0))
        {
            pressing = false;
            if (dragging)
            {
                EndDrag(m);
            }
            else
            {
                var now = HitTest(m);
                if (pressHit.kind == HitKind.Slot && now.kind == HitKind.Slot &&
                    now.slotKind == pressHit.slotKind && now.index == pressHit.index)
                    ClickSlot(pressHit.slotKind, pressHit.index);
                else if (pressHit.kind == HitKind.Arrow && now.kind == HitKind.Arrow && now.index == pressHit.index)
                    Scroll(pressHit.index);
                else if (pressHit.kind == HitKind.Card && now.kind == HitKind.Card && now.index == pressHit.index)
                    ClickCard(pressHit.index);
                else if (pressHit.kind == HitKind.History && now.kind == HitKind.History && now.index == pressHit.index)
                    ClickHistory(pressHit.index);
            }
        }

        // „połknięte” kliknięcie odblokowujemy dopiero klatkę po puszczeniu przycisków
        if (swallowClick)
        {
            if (Input.GetMouseButton(0) || Input.GetMouseButton(1)) swallowReleaseFrame = -1;
            else if (swallowReleaseFrame < 0) swallowReleaseFrame = Time.frameCount;
            else if (Time.frameCount > swallowReleaseFrame)
            {
                swallowClick = false;
                swallowReleaseFrame = -1;
            }
        }
    }

    /// <summary>Ikona wybranego / przeciąganego przedmiotu przy kursorze; cały czas kołysze się jak kursor zdolności.</summary>
    private void UpdateGhost()
    {
        if (ghost == null) return;

        Sprite sp = null;
        if (dragging || armedKind != SlotKind.None)
        {
            var s = dragging ? FindSlot(dragKind, dragIndex) : FindSlot(armedKind, armedIndex);
            if (s != null && s.icon != null) sp = s.icon.sprite;
        }

        bool show = sp != null;
        if (ghost.gameObject.activeSelf != show) ghost.gameObject.SetActive(show);
        if (!show) return;

        if (ghost.sprite != sp) ghost.sprite = sp;
        ghost.transform.SetAsLastSibling();
        ghost.rectTransform.position = Input.mousePosition;
        // kołysze się tylko nad żołnierzem (portretem lub na mapie), któremu można dać przedmiot
        Vector2 mp = Input.mousePosition;
        bool canDrop = CardUnderPointer(mp) >= 0 || (!Contains(panel, mp) && UnitUnderCursor(mp) != null);
        ghost.rectTransform.localRotation = canDrop
            ? Quaternion.Euler(0f, 0f, Mathf.Sin(Time.unscaledTime * 1.5f * Mathf.PI * 2f) * 15f)
            : Quaternion.identity;
    }

    private void ClickCard(int index)
    {
        if (index < 0 || index >= cards.Count) return;
        var unit = cards[index].unit;
        if (unit == null || cards[index].dead) return;

        // wybrany przedmiot z plecaka → przydziel temu żołnierzowi
        if (armedKind != SlotKind.None)
        {
            Assign(armedKind, armedIndex, unit);
            return;
        }

        bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);

        // kamera: żołnierz na środku widoku (CameraController sam pilnuje granic mapy).
        // Przy Shift (zaznaczanie kilku) kamera zostaje na miejscu.
        var cam = Camera.main;
        if (cam != null && !shift)
        {
            var p = cam.transform.position;
            cam.transform.position = new Vector3(unit.transform.position.x, unit.transform.position.y, p.z);
        }

        // zaznaczenie żołnierza (Shift = dodaj / odejmij)
        var sel = cards[index].selectable;
        var manager = SelectionManager.Instance;
        if (sel == null || manager == null) return;

        if (shift) manager.ToggleSelection(sel);
        else manager.SelectOnly(sel);
    }

    private void ClickSlot(SlotKind kind, int index)
    {
        var s = FindSlot(kind, index);
        if (s == null || !s.filled) { CancelItem(); return; }

        // ponowny klik w ten sam przedmiot odznacza go
        if (armedKind == kind && armedIndex == index) { CancelItem(); return; }

        armedKind = kind;
        armedIndex = index;
        RefreshBackpack();
    }

    private void BeginDrag(Slot s)
    {
        dragging = true;
        dragKind = s.kind;
        dragIndex = s.index;
        armedKind = SlotKind.None;
        armedIndex = -1;

        ghost.sprite = s.icon.sprite;
        ghost.gameObject.SetActive(s.icon.sprite != null);
        ghost.transform.SetAsLastSibling();
        ghost.rectTransform.position = Input.mousePosition;
        RefreshBackpack();
    }

    private void EndDrag(Vector2 m)
    {
        var kind = dragKind;
        int index = dragIndex;

        GameObject target = null;
        int card = CardUnderPointer(m);
        if (card >= 0) target = cards[card].unit;
        else if (!Contains(panel, m)) target = UnitUnderCursor(m);

        dragging = false;
        dragKind = SlotKind.None;
        dragIndex = -1;
        ghost.gameObject.SetActive(false);
        swallowClick = true;

        if (target != null) Assign(kind, index, target);
    }

    private void CancelItem()
    {
        bool had = armedKind != SlotKind.None || dragging;
        armedKind = SlotKind.None;
        armedIndex = -1;
        dragging = false;
        dragKind = SlotKind.None;
        dragIndex = -1;
        if (ghost != null) ghost.gameObject.SetActive(false);
        if (had && built) foreach (var s in slots) s.armedRing.gameObject.SetActive(false);
    }

    private void Assign(SlotKind kind, int index, GameObject unit)
    {
        string itemName = null;
        if (SharedBackpack.Exists)
        {
            GameHistory.BeforeOrder();   // rozkaz gracza: zapis stanu gry dla „Cofnij”
            itemName = kind == SlotKind.Weapon
                ? SharedBackpack.Instance.AssignWeapon(index, unit)
                : SharedBackpack.Instance.AssignItem(index, unit);
        }

        CancelItem();
        if (itemName != null) ShowToast("Przydzielono: " + itemName);
        RefreshBackpack();
    }

    /// <summary>Żołnierz gracza stojący na polu pod kursorem (albo null).</summary>
    private GameObject UnitUnderCursor(Vector2 screen)
    {
        var cam = Camera.main;
        if (cam == null) return null;

        Vector3 world = cam.ScreenToWorldPoint(screen);
        world.z = 0f;

        GameObject best = null;
        float bestDist = 0.75f;
        foreach (var u in roster)
        {
            if (!IsAlivePlayer(u)) continue;
            float d = Vector2.Distance(u.transform.position, world);
            if (d < bestDist) { bestDist = d; best = u; }
        }
        return best;
    }

    // ------------------------------------------------------------------
    //  Komunikaty
    // ------------------------------------------------------------------

    private void ShowToast(string text)
    {
        if (!built || string.IsNullOrEmpty(text)) return;
        toastText.text = text;
        FitPill(toastPill, toastText);
        toastUntil = Time.unscaledTime + 2.4f;
    }

    private void UpdatePills()
    {
        // podpowiedź przy przeciąganiu / wybranym przedmiocie
        string hint = null;
        if (dragging)
        {
            var s = FindSlot(dragKind, dragIndex);
            hint = "Upuść na żołnierza: " + (s != null ? s.itemName : "");
        }
        else if (armedKind != SlotKind.None)
        {
            var s = FindSlot(armedKind, armedIndex);
            hint = "Kliknij żołnierza: " + (s != null ? s.itemName : "");
        }
        else if (GameHistory.IsPaused)
        {
            // po „Cofnij” gra stoi do pierwszego rozkazu
            hint = "Wydaj rozkaz, aby kontynuować";
        }

        bool showHint = hint != null;
        if (hintPill.gameObject.activeSelf != showHint) hintPill.gameObject.SetActive(showHint);
        if (showHint && hintText.text != hint)
        {
            hintText.text = hint;
            FitPill(hintPill, hintText);
        }

        bool showToast = Time.unscaledTime < toastUntil;
        if (toastPill.gameObject.activeSelf != showToast) toastPill.gameObject.SetActive(showToast);

        // gdy widać oba, komunikat jest nad podpowiedzią
        toastPill.anchoredPosition = new Vector2(0f, showHint ? 186f : 150f);
        hintPill.anchoredPosition = new Vector2(0f, 150f);
    }
}
