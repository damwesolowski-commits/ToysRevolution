using System.Collections.Generic;
using UnityEngine;

internal static class WorldAssetVisuals
{
    public static void Apply(GameObject root, StageCatalog catalog, int world,
        Dictionary<RuntimeAnimatorController, RuntimeAnimatorController> animationVariants = null)
    {
        foreach (var renderer in root.GetComponentsInChildren<SpriteRenderer>(true))
            renderer.sprite = catalog.Resolve(renderer.sprite, world);

        if (animationVariants == null) return;
        foreach (var animator in root.GetComponentsInChildren<Animator>(true))
        {
            var controller = catalog.Resolve(animator.runtimeAnimatorController, world);
            if (controller == null) continue;
            if (!animationVariants.TryGetValue(controller, out var variant))
                animationVariants[controller] = variant = ResolveClips(controller, catalog, world);
            if (animator.runtimeAnimatorController != variant) animator.runtimeAnimatorController = variant;
        }
    }

    private static RuntimeAnimatorController ResolveClips(RuntimeAnimatorController controller, StageCatalog catalog, int world)
    {
        // Zmiana pojedynczych klipów zachowuje stany, przejścia i parametry sterownika.
        var original = controller as AnimatorOverrideController;
        var baseController = original != null ? original.runtimeAnimatorController : controller;
        if (baseController == null) return controller;
        var replacements = new List<KeyValuePair<AnimationClip, AnimationClip>>();
        if (original != null) original.GetOverrides(replacements);
        else
        {
            var clips = new HashSet<AnimationClip>(baseController.animationClips);
            foreach (var clip in clips)
                if (clip != null) replacements.Add(new KeyValuePair<AnimationClip, AnimationClip>(clip, null));
        }

        bool changed = false;
        for (int i = 0; i < replacements.Count; i++)
        {
            var pair = replacements[i];
            var clip = pair.Value != null ? pair.Value : pair.Key;
            var resolved = catalog.Resolve(clip, world);
            if (resolved == clip) continue;
            replacements[i] = new KeyValuePair<AnimationClip, AnimationClip>(pair.Key, resolved);
            changed = true;
        }
        if (!changed) return controller;

        var variant = new AnimatorOverrideController(baseController);
        variant.ApplyOverrides(replacements);
        return variant;
    }
}
