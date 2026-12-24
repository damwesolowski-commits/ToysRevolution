using UnityEngine;
using System;

public class Health : MonoBehaviour, IUndoAware
{
    [field: SerializeField] public int MaxHP { get; private set; } = 100;
    public int CurrentHP { get; private set; }

    public System.Action<int, int> OnHealthChanged;
    public System.Action OnDied;
    public System.Action<Transform> OnDamagedBy;

    public event Action OnDamaged;   // WYWOŁYWANE ZA KAŻDYM RAZEM, GDY JEDNOSTKA OTRZYMA OBRAŻENIA

    // referencja do paska zdrowia
    private HealthBar healthBar;

    void Awake()
    {
        CurrentHP = MaxHP;

        // znajdź pasek zdrowia nawet jeśli jest wyłączony (ale GameObject ma być aktywny)
        healthBar = GetComponentInChildren<HealthBar>(true);
    }

    public void TakeDamage(int amount, Transform attacker = null, HitReactionKind reaction = HitReactionKind.Default, bool isRanged = false)
    {
        if (amount <= 0 || CurrentHP <= 0) return;

        // 🛡️ Zbroja: obrażenia od innych jednostek (cios, wybuch, pocisk – zawsze z podanym sprawcą) o połowę, w górę
        if (attacker != null)
        {
            var inv = GetComponent<UnitInventory>();
            if (inv != null && inv.TryGetWeaponAbility(out ArmorAbility armor))
                amount = Mathf.Max(1, Mathf.CeilToInt(amount * armor.damageTakenMultiplier));
        }

        int hpBefore = CurrentHP;
        CurrentHP = Mathf.Max(0, CurrentHP - amount);
        OnHealthChanged?.Invoke(CurrentHP, MaxHP);

        // 💥 liczba straconych HP i animacja trafienia (prototypy; docelowe grafiki: CombatFxSettings)
        CombatFx.OnDamaged(this, hpBefore - CurrentHP, attacker, reaction, isRanged);

        // POWIADOMIENIE, ŻE JEDNOSTKA OTRZYMAŁA OBRAŻENIA
        OnDamaged?.Invoke();

        // powiadom subskrybentów, kto nas uderzył
        if (attacker != null)
        {
            OnDamagedBy?.Invoke(attacker);
        }

        if (CurrentHP == 0)
        {
            OnDied?.Invoke();
        }
        else UnitVoice.Hurt(this);
    }

    // --- Cofnij / Ponów: po odtworzeniu życia pasek ma pokazać nową wartość (bez zdarzeń obrażeń i śmierci) ---
    [UndoIgnore] private int undoHpBefore;

    public void OnUndoBeforeRestore() { undoHpBefore = CurrentHP; }

    public void OnUndoRestored()
    {
        if (CurrentHP != undoHpBefore)
            OnHealthChanged?.Invoke(CurrentHP, MaxHP);
    }

    public void Heal(int amount)
    {
        if (amount <= 0 || CurrentHP <= 0) return;

        CurrentHP = Mathf.Min(MaxHP, CurrentHP + amount);
        OnHealthChanged?.Invoke(CurrentHP, MaxHP);
        UnitVoice.Healed(this);

        // (opcjonalnie) jeśli chcesz też pokazywać pasek przy leczeniu:
        // if (healthBar != null) healthBar.Show();
    }
}
