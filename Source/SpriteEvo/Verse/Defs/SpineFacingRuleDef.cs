using SpriteEvo.Runtime;
using System;
using System.Collections.Generic;
using System.IO.Enumeration;
using Verse;

namespace SpriteEvo
{
    public class SlotFacingPatternRule
    {
        public string pattern;

        public SkeletonFacingMask facings = SkeletonFacingMask.All;

        public bool ignoreCase;

        // true 时沿所属骨骼向上匹配父骨骼链（整棵子树生效）。
        public bool matchBone;
    }

    public abstract class SlotFacingRuleWorker
    {
        public abstract void Resolve(
            ReadOnlySpan<SkeletonSlotMeta> slots,
            ReadOnlySpan<SkeletonBoneMeta> bones,
            Span<byte> visibleMasks,
            SpineFacingRuleDef def);
    }

    public class SlotFacingRuleWorker_Pattern : SlotFacingRuleWorker
    {
        public override void Resolve(ReadOnlySpan<SkeletonSlotMeta> slots, ReadOnlySpan<SkeletonBoneMeta> bones, Span<byte> visibleMasks, SpineFacingRuleDef def)
        {
            byte defaultMask = (byte)def.defaultFacings;
            List<SlotFacingPatternRule> rules = def.slotRules;
            int ruleCount = rules == null ? 0 : rules.Count;

            for (int slotIndex = 0; slotIndex < slots.Length; slotIndex++)
            {
                SkeletonSlotMeta slot = slots[slotIndex];
                byte resolved = defaultMask;
                for (int ruleIndex = 0; ruleIndex < ruleCount; ruleIndex++)
                {
                    SlotFacingPatternRule rule = rules[ruleIndex];
                    if (rule == null || string.IsNullOrEmpty(rule.pattern)) continue;

                    bool matched = rule.matchBone
                        ? MatchesBoneChain(slot.BoneIndex, bones, rule.pattern, rule.ignoreCase)
                        : !string.IsNullOrEmpty(slot.Name) && MatchesWildcard(slot.Name, rule.pattern, rule.ignoreCase);
                    if (matched)
                    {
                        resolved = (byte)rule.facings;
                        break;
                    }
                }

                visibleMasks[slotIndex] = resolved;
            }
        }

        static bool MatchesBoneChain(int boneIndex, ReadOnlySpan<SkeletonBoneMeta> bones, string pattern, bool ignoreCase)
        {
            int remaining = bones.Length;
            int current = boneIndex;
            while (remaining-- > 0 && (uint)current < (uint)bones.Length)
            {
                string boneName = bones[current].Name;
                if (!string.IsNullOrEmpty(boneName) && MatchesWildcard(boneName, pattern, ignoreCase))
                {
                    return true;
                }

                current = bones[current].ParentIndex;
            }

            return false;
        }

        static bool MatchesWildcard(string text, string pattern, bool ignoreCase)
        {
            return FileSystemName.MatchesSimpleExpression(pattern.AsSpan(), text.AsSpan(), ignoreCase);
        }
    }

    public class FacingAnimPrefixConfig
    {
        public string north;
        public string east;
        public string south;
        public string west;

        public bool HasAny
        {
            get
            {
                return !string.IsNullOrEmpty(north) ||
                    !string.IsNullOrEmpty(east) ||
                    !string.IsNullOrEmpty(south) ||
                    !string.IsNullOrEmpty(west);
            }
        }

        public FacingAnimPrefixes ToRuntime()
        {
            return new FacingAnimPrefixes(north, east, south, west);
        }
    }

    public class SpineFacingRuleDef : Def
    {
        public Type workerClass = typeof(SlotFacingRuleWorker_Pattern);

        public HorizontalFlipMode defaultFlipMode = HorizontalFlipMode.None;

        public List<SlotFacingPatternRule> slotRules = [];

        public SkeletonFacingMask defaultFacings = SkeletonFacingMask.All;

        public FacingAnimPrefixConfig animPrefixes;

        [Unsaved]
        SlotFacingRuleWorker workerInt;

        [Unsaved]
        SkeletonFacingRule cachedRule;

        public bool UsesSlotFiltering
        {
            get
            {
                if (workerClass != null && workerClass != typeof(SlotFacingRuleWorker_Pattern)) return true;

                return (slotRules != null && slotRules.Count > 0) || defaultFacings != SkeletonFacingMask.All;
            }
        }

        public bool UsesAnimPrefixes
        {
            get
            {
                return animPrefixes != null && animPrefixes.HasAny;
            }
        }

        public SlotFacingRuleWorker Worker
        {
            get
            {
                workerInt ??= SkeletonTypeResolver.Resolve<SlotFacingRuleWorker>(
                    workerClass,
                    new SlotFacingRuleWorker_Pattern(),
                    $"{defName}.workerClass");
                return workerInt;
            }
        }

        public SkeletonFacingRule ToRuntimeRule()
        {
            if (cachedRule != null) return cachedRule;

            SlotMaskResolver resolver = UsesSlotFiltering ? ResolveSlotMasks : null;
            FacingAnimPrefixes runtimePrefixes = animPrefixes != null && animPrefixes.HasAny ? animPrefixes.ToRuntime() : null;
            cachedRule = new SkeletonFacingRule(defaultFlipMode, runtimePrefixes, resolver);
            return cachedRule;
        }

        public byte[] ResolveSlotMasks(ReadOnlySpan<SkeletonSlotMeta> slots, ReadOnlySpan<SkeletonBoneMeta> bones)
        {
            if (!UsesSlotFiltering || slots.Length == 0) return null;

            byte[] masks = new byte[slots.Length];
            masks.AsSpan().Fill((byte)defaultFacings);
            Worker.Resolve(slots, bones, masks, this);
            return masks;
        }

        public override IEnumerable<string> ConfigErrors()
        {
            foreach (string error in base.ConfigErrors())
            {
                yield return error;
            }

            if (workerClass == null)
            {
                yield return $"{defName}: workerClass must be a non-abstract subclass of {nameof(SlotFacingRuleWorker)}.";
            }
            else if (!SkeletonTypeResolver.TryValidate<SlotFacingRuleWorker>(workerClass, out string workerReason))
            {
                yield return $"{defName}: workerClass '{workerClass.FullName}' {workerReason}";
            }

            if (slotRules != null)
            {
                for (int index = 0; index < slotRules.Count; index++)
                {
                    SlotFacingPatternRule rule = slotRules[index];
                    if (rule == null || string.IsNullOrEmpty(rule.pattern))
                    {
                        yield return $"{defName}: slotRules[{index}] has a null or empty pattern.";
                    }
                }
            }
        }
    }
}
