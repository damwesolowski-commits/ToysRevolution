using UnityEngine;

/// <summary>Animuje tylko obrazek. Cień i miejsce zbierania pozostają na polu.</summary>
[UndoIgnore]
public sealed class StarHover : MonoBehaviour
{
    [SerializeField] private Transform visual;

    private Vector3 restPosition;

    private void Awake()
    {
        if (visual != null) restPosition = visual.localPosition;
    }

    private void Update()
    {
        if (visual == null) return;
        // Wychylenie symetryczne wokół środka pola.
        float height = .035f * Mathf.Sin(Time.time * (2f * Mathf.PI / 2.8f));
        visual.localPosition = restPosition + Vector3.up * height;
    }
}
