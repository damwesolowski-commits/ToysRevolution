using UnityEngine;

/// <summary>
/// Prototyp animacji trafienia: postać miga na czerwono. Jeden komponent na jednostkę pilnuje koloru bazowego,
/// więc kilka trafień naraz nie zostawia postaci zabarwionej na stałe. Dodawany automatycznie przy pierwszym trafieniu.
/// </summary>
public class HitFlash : MonoBehaviour
{
    private SpriteRenderer body;
    private Color baseColor;
    private float timer, duration;
    private bool active;

    public static void Play(GameObject unit, float duration = 0.3f)
    {
        if (unit == null) return;
        var f = unit.GetComponent<HitFlash>();
        if (f == null) f = unit.AddComponent<HitFlash>();
        f.Begin(duration);
    }

    /// <summary>Przerywa miganie i przywraca kolor (np. tuż przed animacją śmierci).</summary>
    public static void Stop(GameObject unit)
    {
        if (unit == null) return;
        var f = unit.GetComponent<HitFlash>();
        if (f != null) f.End();
    }

    private void Begin(float d)
    {
        if (body == null) body = DeathAnimations.FindBodyRenderer(gameObject);
        if (body == null) return;

        if (!active) baseColor = body.color;   // kolor bazowy zapamiętujemy tylko, gdy nie trwa inne miganie
        active = true;
        duration = Mathf.Max(0.05f, d);
        timer = 0f;
    }

    private void End()
    {
        if (active && body != null) body.color = baseColor;
        active = false;
    }

    private void Update()
    {
        if (!active) return;
        if (body == null) { active = false; return; }

        timer += Time.deltaTime;
        float k = timer / duration;
        if (k >= 1f) { End(); return; }

        // mocny błysk od razu, potem szybkie pulsowanie i wygasanie
        float pulse = Mathf.Abs(Mathf.Cos(timer * 18f)) * (1f - k);
        body.color = Color.Lerp(baseColor, new Color(1f, 0.35f, 0.35f, baseColor.a), pulse);
    }

    private void OnDisable() => End();
}
