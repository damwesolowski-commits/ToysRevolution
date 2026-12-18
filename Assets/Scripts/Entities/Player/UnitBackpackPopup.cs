using UnityEngine;

/// <summary>
/// Plecak jednostki gracza: LPM na zaznaczonej własnej jednostce pokazuje nad nią jej broń i przybór (ikony).
/// Kucharz ma tu dodatkowo przycisk „Stwórz żołnierza”.
/// Zamyka się po kliknięciu gdzie indziej (LPM lub PPM poza okienkiem), czyli także po wydaniu rozkazu.
/// Kawałek mapy i tajemny kod zajmują miejsce przyboru (decyzja Damiana z 17.12.2026). Przycisk „Odłóż” pod tym miejscem:
/// wskazanie pola, na które przedmiot zostanie odłożony – pole dalej: żołnierz podchodzi; stoi tam żołnierz z wolnym
/// miejscem: dostaje przedmiot do ręki. Broni nie da się odłożyć (GDD). Rysowane przez OnGUI – bez prefabów i Canvasa.
/// Dodawany automatycznie przez ClickToMove2D (tylko jednostki gracza).
/// </summary>
public class UnitBackpackPopup : MonoBehaviour
{
    [SerializeField] private float heightAboveUnit = 1.1f;   // jednostki świata nad środkiem postaci
    [SerializeField] private float slotSize = 44f;           // rozmiar bazowy; całość skaluje się z wysokością ekranu
    private float ui = 2f;                                   // mnożnik rozmiaru okienka
    private int closedByClickFrame = -1;

    private static UnitBackpackPopup current;               // otwarty może być tylko jeden plecak

    private UnitInventory inventory;
    private CookSummoner cook;
    private TntCarrier tnt;
    private RangedShooter shooter;
    private UnitEffects effects;
    private JetpackFlyer jet;
    private Health health;

    private bool isOpen;
    private Rect guiRect;          // ostatni prostokąt okienka (współrzędne GUI: y od góry)
    private bool hasRect;

    private GUIStyle boxStyle, labelStyle, emptyStyle, buttonStyle;

    public bool IsOpen => isOpen;

    /// <summary>Czy plecak był otwarty w chwili wciśnięcia przycisku (także gdy ten klik właśnie go zamknął).</summary>
    public bool WasOpenAtPress => isOpen || closedByClickFrame == Time.frameCount;

    /// <summary>Czy kursor jest nad otwartym plecakiem (wtedy klik nie zaznacza jednostek i nie wydaje rozkazów).</summary>
    public static bool IsMouseOverAny()
    {
        if (current == null || !current.isOpen || !current.hasRect) return false;
        Vector2 m = Input.mousePosition;
        return current.guiRect.Contains(new Vector2(m.x, Screen.height - m.y));
    }

    public static void CloseAny()
    {
        if (current != null) current.Close();
    }

    private void Awake()
    {
        inventory = GetComponent<UnitInventory>();
        cook = GetComponent<CookSummoner>();
        health = GetComponent<Health>();
        if (health != null) health.OnDied += Close;
    }

    private void OnDestroy()
    {
        if (health != null) health.OnDied -= Close;
        if (current == this) current = null;
    }

    private void OnDisable() => Close();

    public void Open()
    {
        if (current != null && current != this) current.Close();
        current = this;
        isOpen = true;
        hasRect = false;
    }

    public void Close()
    {
        isOpen = false;
        hasRect = false;
        if (current == this) current = null;
    }

    private void Update()
    {
        if (!isOpen) return;

        // klik gdziekolwiek poza okienkiem zamyka plecak (ponowny LPM na jednostce otworzy go od nowa)
        if ((Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1)) && !IsMouseOverAny())
        {
            closedByClickFrame = Time.frameCount;
            Close();
        }
    }

    private void OnGUI()
    {
        if (!isOpen || Camera.main == null) return;
        if (cook == null) cook = GetComponent<CookSummoner>();

        Vector3 sp = Camera.main.WorldToScreenPoint(transform.position + Vector3.up * heightAboveUnit);
        if (sp.z < 0f || sp.x > Camera.main.pixelRect.xMax) return;   // poza widokiem mapy (pod panelem gry)

        ui = Mathf.Max(1.3f, Screen.height / 720f);
        EnsureStyles();
        labelStyle.fontSize = Mathf.RoundToInt(11f * ui);
        buttonStyle.fontSize = Mathf.RoundToInt(12f * ui);

        float slotSize = this.slotSize * ui;
        bool showCook = cook != null && cook.IsCookEquipped;
        if (jet == null) jet = GetComponent<JetpackFlyer>();
        bool showFuel = jet != null && jet.HasJetpack;
        if (shooter == null) shooter = GetComponent<RangedShooter>();
        if (tnt == null) tnt = GetComponent<TntCarrier>();
        bool busy = tnt != null && tnt.IsCommitted;
        var quest = GetComponent<QuestCarrier>();
        bool showQuest = quest != null && quest.Carried != QuestItem.None;
        bool showDropItem = shooter != null && shooter.CanDropItem && !busy;
        bool showDropQuest = showQuest && shooter != null && shooter.CanDropQuest && !busy;
        bool showDrop = showDropItem || showDropQuest;
        int slotCount = 2;
        float dropH = 22f * ui;
        float pad = 8f * ui, gap = 8f * ui, labelH = 16f * ui, buttonH = 24f * ui, infoH = 18f * ui;
        float w = pad * 2f + slotSize * slotCount + gap * (slotCount - 1);
        if (showCook) w = Mathf.Max(w, 150f * ui);
        float h = pad * 2f + slotSize + labelH + (showDrop ? dropH + 4f * ui : 0f) +
                  (showCook ? buttonH + 6f * ui : 0f) + (showFuel ? infoH + 4f * ui : 0f);

        guiRect = new Rect(sp.x - w * 0.5f, Screen.height - sp.y - h, w, h);
        hasRect = true;

        GUI.Box(guiRect, GUIContent.none, boxStyle);

        float slotsW = slotSize * slotCount + gap * (slotCount - 1);
        float x0 = guiRect.x + (w - slotsW) * 0.5f;
        float y0 = guiRect.y + pad;

        var weaponRect = new Rect(x0, y0, slotSize, slotSize);
        DrawSlot(weaponRect,
            inventory != null && inventory.EquippedWeapon != null ? inventory.EquippedWeapon.icon : null, "Broń");

        // 🧨 klik w beczkę TNT = wybór pola ataku (kursor zmienia się na beczkę)
        if (tnt == null) tnt = GetComponent<TntCarrier>();
        if (tnt != null && tnt.HasTnt)
        {
            if (!tnt.IsBusy && GUI.Button(weaponRect, new GUIContent("", "Kliknij i wskaż pole ataku"), GUIStyle.none))
            {
                Close();
                tnt.BeginTargeting();
                return;
            }
        }
        else
        {
            // 🎯 klik w każdą inną broń = wybór pola ataku (widać zasięg; wręcz – 1 pole)
            if (shooter == null) shooter = GetComponent<RangedShooter>();
            if (shooter != null && shooter.HasTargetableWeapon &&
                GUI.Button(weaponRect, new GUIContent("", "Kliknij i wskaż pole ataku"), GUIStyle.none))
            {
                Close();
                shooter.BeginTargeting();
                return;
            }
        }
        var itemRect = new Rect(x0 + slotSize + gap, y0, slotSize, slotSize);
        if (showQuest) DrawSlot(itemRect, quest.CarriedIcon, quest.Carried == QuestItem.MapPiece ? "Mapa" : "Kod");
        else DrawSlot(itemRect, inventory != null && inventory.HasItem() ? inventory.CarriedItem.icon : null, "Przybór");

        // 🍫 klik w przybór = użycie: czekolada / farba / rozpuszczalnik → wskaż wroga, eliksir → od razu na sobie
        var item = inventory != null && inventory.HasItem() ? inventory.CarriedItem : null;
        if (effects == null) effects = GetComponent<UnitEffects>();
        if (item != null && effects != null && UnitEffects.IsUsable(item) && !(tnt != null && (tnt.HasTnt || tnt.IsCommitted)))
        {
            string tip = UnitEffects.NeedsTarget(item) ? "Kliknij i wskaż wroga" : "Kliknij, aby użyć";
            if (GUI.Button(itemRect, new GUIContent("", tip), GUIStyle.none))
            {
                Close();
                if (UnitEffects.NeedsTarget(item))
                {
                    if (shooter == null) shooter = GetComponent<RangedShooter>();
                    if (shooter != null) shooter.BeginItemTargeting(item);
                }
                else effects.UseSpeedElixir();
                return;
            }
        }

        // 📦 Odłóż przybór / mapę / kod (pole obok albo dalej – żołnierz podejdzie; stoi tam żołnierz – dostaje do ręki)
        float extraY = y0 + slotSize + labelH;
        if (showDrop)
        {
            var oldSize = buttonStyle.fontSize;
            buttonStyle.fontSize = Mathf.RoundToInt(11f * ui);
            var tip = new GUIContent("Odłóż", "Kliknij i wskaż pole, na które żołnierz ma odłożyć przedmiot");
            RangedShooter.DropKind clicked = RangedShooter.DropKind.None;
            if (showDropItem && GUI.Button(new Rect(itemRect.x - 4f * ui, extraY + 2f * ui, itemRect.width + 8f * ui, dropH), tip, buttonStyle))
                clicked = RangedShooter.DropKind.Item;
            if (showDropQuest && GUI.Button(new Rect(itemRect.x - 4f * ui, extraY + 2f * ui, itemRect.width + 8f * ui, dropH), tip, buttonStyle))
                clicked = RangedShooter.DropKind.Quest;
            buttonStyle.fontSize = oldSize;
            if (clicked != RangedShooter.DropKind.None)
            {
                Close();
                shooter.BeginDropTargeting(clicked);
                return;
            }
            extraY += dropH + 4f * ui;
        }

        // 🚀 Jetpack: ile paliwa zostało
        if (showFuel)
        {
            var fRect = new Rect(guiRect.x + pad, extraY + 4f * ui, w - pad * 2f, infoH);
            var old2 = labelStyle.fontSize;
            labelStyle.fontSize = Mathf.RoundToInt(12f * ui);
            GUI.Label(fRect, $"Paliwo {Mathf.RoundToInt(jet.Fuel)}/{jet.MaxFuel}", labelStyle);
            labelStyle.fontSize = old2;
        }

        if (showCook)
        {
            var bRect = new Rect(guiRect.x + pad, extraY + 6f * ui + (showFuel ? infoH + 4f * ui : 0f), w - pad * 2f, buttonH);
            bool can = cook.CanCreateSoldierNow;
            var old = GUI.enabled;
            GUI.enabled = can;
            if (GUI.Button(bRect, $"Stwórz żołnierza ({cook.RemainsCount}/{cook.MaxRemains})", buttonStyle))
            {
                if (cook.TryStartCreateSoldier())
                    Close();
            }
            GUI.enabled = old;
        }
    }

    private void DrawSlot(Rect r, Sprite icon, string label)
    {
        GUI.Box(r, GUIContent.none, emptyStyle);

        if (icon != null && icon.texture != null)
        {
            var tr = icon.textureRect;
            var tex = icon.texture;
            var uv = new Rect(tr.x / tex.width, tr.y / tex.height, tr.width / tex.width, tr.height / tex.height);

            // zachowaj proporcje ikony
            float inner = r.width - 6f * ui;
            float aspect = tr.width / Mathf.Max(1f, tr.height);
            float iw = aspect >= 1f ? inner : inner * aspect;
            float ih = aspect >= 1f ? inner / aspect : inner;
            var ir = new Rect(r.x + (r.width - iw) * 0.5f, r.y + (r.height - ih) * 0.5f, iw, ih);
            GUI.DrawTextureWithTexCoords(ir, tex, uv);
        }

        GUI.Label(new Rect(r.x - 10f * ui, r.yMax, r.width + 20f * ui, 16f * ui), label, labelStyle);
    }

    private void EnsureStyles()
    {
        if (boxStyle != null) return;

        boxStyle = new GUIStyle(GUI.skin.box) { normal = { background = MakeTex(new Color(0.1f, 0.08f, 0.06f, 0.85f)) } };
        emptyStyle = new GUIStyle(GUI.skin.box) { normal = { background = MakeTex(new Color(1f, 1f, 1f, 0.15f)) } };
        labelStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 11,
            alignment = TextAnchor.MiddleCenter,
            normal = { textColor = Color.white }
        };
        buttonStyle = new GUIStyle(GUI.skin.button) { fontSize = 12 };
    }

    private static Texture2D MakeTex(Color c)
    {
        var t = new Texture2D(1, 1);
        t.SetPixel(0, 0, c);
        t.Apply();
        return t;
    }
}
