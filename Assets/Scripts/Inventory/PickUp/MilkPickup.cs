using UnityEngine;
using System.Collections;

public class MilkPickup : GridPickupBase
{
    [Header("Ustawienia")]
    [SerializeField] private int healAmount = 100;
    [SerializeField] private AudioClip healSound;
    [SerializeField] private float rotationSpeed = 90f;

    private void Update()
    {
        // 🔄 Obracanie butelki (czysto wizualne)
        transform.Rotate(Vector3.forward * rotationSpeed * Time.deltaTime);
    }

    protected override bool OnTryPickup(GameObject unit)
    {
        var inv = unit.GetComponent<UnitInventory>();
        if (inv == null) return false;
        if (!inv.CanPickupItems) return false;

        var health = unit.GetComponent<Health>();
        if (health == null) return false;

        if (unit.TryGetComponent<GridMoverAnimatorDriver>(out var visuals))
            visuals.PlayMilkPickup();
        UnitVoice.MilkTaken(inv);

        // Leczenie trwa tylko podczas wypijania zawartości (klatki 10–18 / 20 fps).
        int amount = Mathf.Min(Mathf.Max(0, healAmount), health.MaxHP - health.CurrentHP);
        if (amount > 0)
            ProtoFx.Host.StartCoroutine(Drink(new DrinkState { health = health, amount = amount }));

        // 🔊 Dźwięk
        if (healSound != null)
            AudioSource.PlayClipAtPoint(healSound, transform.position);

        // 🧼 Usuń mleko
        GameHistory.Retire(gameObject);   // znika z gry, ale „Cofnij” może je przywrócić
        return true;
    }

    private const float DrinkStart = 9f / 20f;
    private const float DrinkDuration = 8f / 20f;

    // The effect lives on ProtoFx.Host because the floor pickup retires immediately.
    // GameHistory snapshots this state, including the HP already granted, for undo/redo.
    private sealed class DrinkState
    {
        public Health health;
        public int amount;
        public int applied;
        public float elapsed;
    }

    private static IEnumerator Drink(DrinkState state)
    {
        object handle = GameHistory.BeginEffect(state, saved => Drink((DrinkState)saved));
        try
        {
            while (state.health != null && state.health.isActiveAndEnabled &&
                   state.health.CurrentHP > 0 && state.elapsed < DrinkStart + DrinkDuration)
            {
                yield return null;
                if (GameHistory.IsPaused) continue;
                if (state.health == null || !state.health.isActiveAndEnabled || state.health.CurrentHP <= 0)
                    break;

                state.elapsed += Time.deltaTime;
                float progress = Mathf.Clamp01((state.elapsed - DrinkStart) / DrinkDuration);
                int earned = Mathf.FloorToInt(state.amount * progress);
                int increase = earned - state.applied;
                if (increase <= 0) continue;

                state.health.Heal(increase);
                state.applied = earned;
            }
        }
        finally
        {
            GameHistory.EndEffect(handle);
        }
    }

}
