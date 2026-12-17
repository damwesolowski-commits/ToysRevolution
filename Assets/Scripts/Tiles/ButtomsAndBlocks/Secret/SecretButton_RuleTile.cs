using UnityEngine;
using UnityEngine.Tilemaps;
using System.Collections;
using System.Collections.Generic;

[RequireComponent(typeof(SpriteRenderer))]
[RequireComponent(typeof(AudioSource))]
public class SecretButton_RuleTile : ButtonBase, IUndoAware
{
    [Header("Sekretne Tilemapy")]
    public List<SecretTileData> secretTiles = new();

    [Header("Dźwięki sekretu")]
    public AudioClip secretLoopSound;
    public float secretLoopVolume = 1f;

    [UndoIgnore] private AudioSource loopAudioSource;
    private bool hasBeenPressed = false;

    // Przebieg każdego sekretnego kafelka trzymamy w polach (a nie w korutynach), żeby „Cofnij” mogło go wznowić.
    private class SecretRun
    {
        public int index;              // który wpis z secretTiles
        public int phase;              // 0 = czeka na start, 1 = efekt trwa, 2 = zakończony
        public float remaining;        // ile zostało do końca fazy
        public TileBase originalTile;  // kafelek sprzed efektu
    }
    private readonly List<SecretRun> runs = new List<SecretRun>();

    protected override void OnPressed(GameObject unit)
    {
        if (hasBeenPressed) return; // tylko jedno kliknięcie
        hasBeenPressed = true;
        suppressRelease = true;

        SetPressedVisuals(true);
        PlaySound(pressSound);

        // 🔊 dźwięk sekretu gra przez cały cykl
        StartLoopSound();

        // 🔁 uruchom sekwencję zmian kafli
        runs.Clear();
        for (int i = 0; i < secretTiles.Count; i++)
        {
            var data = secretTiles[i];
            if (data == null || data.targetTilemap == null) continue;
            runs.Add(new SecretRun { index = i, phase = 0, remaining = data.startDelay });
        }
        StartCoroutine(RunSecretTiles());
    }

    private IEnumerator RunSecretTiles()
    {
        yield return null;

        while (true)
        {
            bool anyActive = false;

            for (int i = 0; i < runs.Count; i++)
            {
                var r = runs[i];
                if (r.phase >= 2) continue;

                var data = r.index >= 0 && r.index < secretTiles.Count ? secretTiles[r.index] : null;
                if (data == null || data.targetTilemap == null) { r.phase = 2; continue; }

                if (r.remaining > 0f)
                {
                    r.remaining -= Time.deltaTime;
                    anyActive = true;
                    continue;
                }

                Tilemap tilemap = data.targetTilemap;
                Vector3Int pos = data.position;

                if (r.phase == 0)
                {
                    // 🔹 aktywacja kafla
                    r.originalTile = tilemap.GetTile(pos);
                    tilemap.SetTile(pos, data.removeOnActivate ? null : data.tileToPlace);
                    r.phase = 1;
                    r.remaining = data.effectDuration;
                    anyActive = true;
                }
                else
                {
                    // 🔹 powrót do pierwotnego kafla
                    tilemap.SetTile(pos, r.originalTile);
                    r.phase = 2;
                }

                // 🔄 Odśwież logikę kafla i graf tras A* (kara ruchu: wody pod mostem już nie ma, a po powrocie kafla wraca)
                if (TileLogicManager.Instance != null)
                    GraphCellUpdater.OnCellChanged(TileLogicManager.Instance, pos);
            }

            if (!anyActive) break;
            yield return null;
        }

        // 🔇 zakończ dźwięk sekretu
        StopLoopSound();
    }

    private void StartLoopSound()
    {
        if (secretLoopSound == null || loopAudioSource != null) return;

        loopAudioSource = gameObject.AddComponent<AudioSource>();
        loopAudioSource.clip = secretLoopSound;
        loopAudioSource.volume = secretLoopVolume;
        loopAudioSource.loop = true;
        loopAudioSource.Play();
    }

    private void StopLoopSound()
    {
        if (loopAudioSource == null) return;

        loopAudioSource.Stop();
        Destroy(loopAudioSource);
        loopAudioSource = null;
    }

    // --- Cofnij / Ponów: sekwencja biegnie dalej od zapisanych faz ---
    public void OnUndoBeforeRestore() { }

    public void OnUndoRestored()
    {
        bool running = false;
        foreach (var r in runs)
            if (r.phase < 2) { running = true; break; }

        if (running && isActiveAndEnabled)
        {
            StartLoopSound();
            StartCoroutine(RunSecretTiles());
        }
        else
        {
            StopLoopSound();
        }
    }

#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        if (secretTiles == null) return;
        Gizmos.color = new Color(1f, 0.8f, 0.1f, 0.5f);

        foreach (var data in secretTiles)
        {
            if (data.targetTilemap == null) continue;
            Vector3 worldPos = data.targetTilemap.CellToWorld(data.position) + new Vector3(0.5f, 0.5f, 0);
            Gizmos.DrawWireCube(worldPos, Vector3.one * 0.9f);
        }
    }
#endif
}
