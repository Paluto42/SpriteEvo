using RimWorld;
using SpriteEvo.Api;
using SpriteEvo.Behaviors;
using SpriteEvo.Runtime;
using SpriteEvo.Threading;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace SpriteEvo.Experimental
{
    [PublicApi("1.0.0-rc.1", ApiStability.Experimental)]
    public enum SlotColorSource : byte
    {
        Fixed = 0,
        Skin = 1,
        Hair = 2,
        FavoriteColor = 3,
        Palette = 4
    }

    [PublicApi("1.0.0-rc.1", ApiStability.Experimental)]
    public class SlotColorBinding
    {
        public string slot;
        public List<string> slots;
        public SlotColorSource source = SlotColorSource.Skin;
        public Color fixedColor = Color.white;
        public List<Color> palette;
        // 同 paletteGroup 的绑定对同一角色共享抽取种子；各绑定调色板颜色及顺序一致时结果相同。
        public string paletteGroup;
        public Color tintMultiplier = Color.white;

        internal bool IsDynamic => source is SlotColorSource.Skin or
            SlotColorSource.Hair or
            SlotColorSource.FavoriteColor;
    }

    // 按 XML 配置将角色肤色、发色、偏好色或调色盘同步到指定槽位。
    [PublicApi("1.0.0-rc.1", ApiStability.Experimental)]
    public class PawnSlotColorBehavior : SkeletonBehavior
    {
        public float pollInterval = 1.0f;
        public List<SlotColorBinding> bindings;

        Color[] appliedColors;
        bool[] hasApplied;
        bool hasDynamicBindings;

        public override void OnAttach(BehaviorContext context)
        {
            if (context == null || context.Controller == null || bindings == null || bindings.Count == 0) return;

            int count = bindings.Count;
            appliedColors = new Color[count];
            hasApplied = new bool[count];
            hasDynamicBindings = false;
            for (int index = 0; index < count; index++)
            {
                if (bindings[index] != null && bindings[index].IsDynamic)
                {
                    hasDynamicBindings = true;
                    break;
                }
            }

            RefreshAllBindings(context, true);
            if (hasDynamicBindings && context.Pawn != null && float.IsFinite(pollInterval) && pollInterval > 0f)
            {
                RunSyncLoop(context).Forget();
            }
        }

        public override void OnVariantChanged(BehaviorContext context, string previousVariantId, string currentVariantId)
        {
            if (context == null || context.Controller == null || bindings == null || bindings.Count == 0) return;

            RefreshAllBindings(context, true);
        }

        protected virtual Color? ResolveBindingColor(Pawn pawn, SlotColorBinding binding)
        {
            Color baseColor;
            switch (binding.source)
            {
                case SlotColorSource.Fixed:
                    baseColor = binding.fixedColor;
                    break;
                case SlotColorSource.Skin:
                    if (pawn?.story == null) return null;
                    baseColor = pawn.story.SkinColor;
                    break;
                case SlotColorSource.Hair:
                    if (pawn?.story == null) return null;
                    baseColor = pawn.story.HairColor;
                    break;
                case SlotColorSource.FavoriteColor:
                    ColorDef fav = pawn?.story?.favoriteColor;
                    if (fav == null) return null;
                    baseColor = fav.color;
                    break;
                case SlotColorSource.Palette:
                    if (binding.palette == null || binding.palette.Count == 0) return null;
                    baseColor = PickPaletteColor(pawn, binding);
                    break;
                default:
                    return null;
            }

            return baseColor * binding.tintMultiplier;
        }

        async EvoTask RunSyncLoop(BehaviorContext context)
        {
            while (!context.DetachToken.IsCancellationRequested)
            {
                await context.Delay(pollInterval);
                RefreshAllBindings(context, false);
            }
        }

        void RefreshAllBindings(BehaviorContext context, bool force)
        {
            if (bindings == null || appliedColors == null || hasApplied == null) return;

            Pawn pawn = context.Pawn;
            ISkeletonController controller = context.Controller;
            for (int index = 0; index < bindings.Count; index++)
            {
                SlotColorBinding binding = bindings[index];
                if (binding == null) continue;
                if (!force && !binding.IsDynamic) continue;

                Color? resolved = ResolveBindingColor(pawn, binding);
                if (!resolved.HasValue) continue;

                Color targetColor = resolved.Value;
                if (!force && hasApplied[index] && ColorsEqual(appliedColors[index], targetColor))
                {
                    continue;
                }

                hasApplied[index] = ApplyToBindingSlots(controller, binding, targetColor);
                if (!hasApplied[index]) continue;
                appliedColors[index] = targetColor;
            }
        }

        static bool ApplyToBindingSlots(ISkeletonController controller, SlotColorBinding binding, Color color)
        {
            bool anyConfigured = false;
            bool accepted = true;
            if (!string.IsNullOrEmpty(binding.slot))
            {
                anyConfigured = true;
                accepted &= controller.SetSlotColor(binding.slot, color);
            }

            List<string> extraSlots = binding.slots;
            if (extraSlots == null) return anyConfigured && accepted;

            for (int index = 0; index < extraSlots.Count; index++)
            {
                string slotName = extraSlots[index];
                if (!string.IsNullOrEmpty(slotName))
                {
                    anyConfigured = true;
                    accepted &= controller.SetSlotColor(slotName, color);
                }
            }
            return anyConfigured && accepted;
        }

        static Color PickPaletteColor(Pawn pawn, SlotColorBinding binding)
        {
            int count = binding.palette.Count;
            if (count == 1 || pawn == null) return binding.palette[0];

            int groupHash = !string.IsNullOrEmpty(binding.paletteGroup)
                ? GenText.StableStringHash(binding.paletteGroup)
                : (!string.IsNullOrEmpty(binding.slot) ? GenText.StableStringHash(binding.slot) : 0);
            int seed = Gen.HashCombineInt(pawn.thingIDNumber, groupHash);
            int picked = (int)((uint)seed % (uint)count);
            return binding.palette[picked];
        }

        static bool ColorsEqual(Color a, Color b)
        {
            return Mathf.Abs(a.r - b.r) < 0.002f &&
                Mathf.Abs(a.g - b.g) < 0.002f &&
                Mathf.Abs(a.b - b.b) < 0.002f &&
                Mathf.Abs(a.a - b.a) < 0.002f;
        }

        public override IEnumerable<string> ConfigErrors(SkeletonDefBase parentDef)
        {
            if (!float.IsFinite(pollInterval) || pollInterval <= 0f)
            {
                yield return $"{parentDef.defName}: PawnSlotColorBehavior.pollInterval must be > 0.";
            }

            if (bindings == null) yield break;

            for (int index = 0; index < bindings.Count; index++)
            {
                SlotColorBinding binding = bindings[index];
                if (binding == null)
                {
                    yield return $"{parentDef.defName}: PawnSlotColorBehavior.bindings[{index}] cannot be null.";
                    continue;
                }
                if (string.IsNullOrEmpty(binding.slot) && (binding.slots == null || binding.slots.Count == 0))
                {
                    yield return $"{parentDef.defName}: PawnSlotColorBehavior.bindings[{index}] must specify slot or slots.";
                }
                if (binding.source == SlotColorSource.Palette && (binding.palette == null || binding.palette.Count == 0))
                {
                    yield return $"{parentDef.defName}: PawnSlotColorBehavior.bindings[{index}] with source=Palette requires a non-empty palette.";
                }
            }
        }
    }
}
