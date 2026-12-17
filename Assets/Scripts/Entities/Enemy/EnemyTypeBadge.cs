using UnityEngine;

/// <summary>
/// Znaczek typu towarzysza: mała plakietka z nazwą typu pod postacią (PROTOTYP rysowany przez OnGUI).
/// Dodawany automatycznie przez EnemyAI. Docelowo zastępują go czapki z GDD: pole „Hat Sprite” w EnemyAI.
/// Osobny komponent, żeby znaczek był widoczny także wtedy, gdy samo zachowanie jest wyłączone (np. sen po czekoladzie).
/// </summary>
public class EnemyTypeBadge : MonoBehaviour
{
    private EnemyAI ai;
    private Health health;
    private GUIStyle style;

    private void Awake()
    {
        ai = GetComponent<EnemyAI>();
        health = GetComponent<Health>();
    }

    public static string NameOf(EnemyType t)
    {
        switch (t)
        {
            case EnemyType.AttackReturn: return "Powracający";
            case EnemyType.Attack: return "Atakujący";
            case EnemyType.Guard: return "Strażnik";
            case EnemyType.General: return "Generał";
            case EnemyType.Pacifist: return "Pacyfista";
            case EnemyType.Sly: return "Cwaniak";
            case EnemyType.Thief: return "Złodziej";
            default: return t.ToString();
        }
    }

    public static Color ColorOf(EnemyType t)
    {
        switch (t)
        {
            case EnemyType.AttackReturn: return new Color(0.88f, 0.27f, 0.22f);
            case EnemyType.Attack: return new Color(0.96f, 0.58f, 0.16f);
            case EnemyType.Guard: return new Color(0.28f, 0.55f, 0.95f);
            case EnemyType.General: return new Color(0.95f, 0.8f, 0.2f);
            case EnemyType.Pacifist: return new Color(0.95f, 0.95f, 0.95f);
            case EnemyType.Sly: return new Color(0.7f, 0.45f, 0.9f);
            case EnemyType.Thief: return new Color(0.25f, 0.25f, 0.3f);
            default: return Color.white;
        }
    }

    private void OnGUI()
    {
        if (Event.current.type != EventType.Repaint) return;
        if (ai == null || !ai.showTypeBadge || ai.hatSprite != null) return;
        if (!CompareTag("Enemy")) return;                              // po zielonej farbie to już żołnierz
        if (health != null && health.CurrentHP <= 0) return;
        if (TileLogicManager.Instance == null) return;
        if (StageFlow.Active || SaveLoadPanel.IsOpen) return;         // pod ekranem pauzy / końca etapu / zapisu
        var cam = Camera.main;
        if (cam == null) return;

        Vector3 w = transform.position + new Vector3(0f, -0.5f, 0f);
        Vector3 sp = cam.WorldToScreenPoint(w);
        Rect view = cam.pixelRect;
        if (sp.z < 0f || sp.x < view.xMin || sp.x > view.xMax || sp.y < view.yMin || sp.y > view.yMax) return;   // poza widokiem mapy

        if (style == null)
        {
            style = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            style.padding = new RectOffset(0, 0, 0, 0);
        }

        // wielkość napisu zależna od przybliżenia kamery (ułamek pola)
        float tilePixels = Mathf.Abs(cam.WorldToScreenPoint(w + Vector3.right).x - sp.x);
        style.fontSize = Mathf.RoundToInt(Mathf.Clamp(tilePixels * 0.17f, 8f, 20f));

        Color bg = ColorOf(ai.type);
        float lum = bg.r * 0.3f + bg.g * 0.59f + bg.b * 0.11f;
        var content = new GUIContent(NameOf(ai.type));
        Vector2 size = style.CalcSize(content);
        float padX = style.fontSize * 0.45f, padY = style.fontSize * 0.15f;
        var r = new Rect(sp.x - size.x / 2f - padX, Screen.height - sp.y - size.y / 2f - padY, size.x + padX * 2f, size.y + padY * 2f);

        Color old = GUI.color;
        GUI.color = new Color(0.1f, 0.07f, 0.05f, 0.9f);
        GUI.DrawTexture(new Rect(r.x - 1f, r.y - 1f, r.width + 2f, r.height + 2f), Texture2D.whiteTexture);
        GUI.color = new Color(bg.r, bg.g, bg.b, 0.95f);
        GUI.DrawTexture(r, Texture2D.whiteTexture);
        GUI.color = lum > 0.55f ? new Color(0.1f, 0.07f, 0.05f, 1f) : Color.white;
        GUI.Label(r, content, style);
        GUI.color = old;
    }
}
