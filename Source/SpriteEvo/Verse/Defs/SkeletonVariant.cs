using RimWorld;
using SpriteEvo.Runtime;
using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace SpriteEvo
{
    // 通用骨骼变体筛选条件（未填项不限制）；Pawn 专属筛选字段请使用 SkeletonVariantFilter_Pawn。
    public class SkeletonVariantFilter
    {
        public List<ThingDef> races;

        public virtual bool Matches(Thing hostThing)
        {
            if (hostThing == null) return true;

            if (races != null && races.Count > 0 && !races.Contains(hostThing.def))
            {
                return false;
            }

            return true;
        }

        public virtual IEnumerable<string> ConfigErrors(string context)
        {
            if (races != null)
            {
                for (int index = 0; index < races.Count; index++)
                {
                    if (races[index] == null) yield return $"{context}: filter.races[{index}] cannot be null.";
                }
            }
        }

        protected static bool ContainsName(List<string> list, string value)
        {
            for (int index = 0; index < list.Count; index++)
            {
                if (list[index] == value) return true;
            }
            return false;
        }
    }

    // 面向 Pawn 的骨骼变体筛选条件（XML 中通过 <filter Class="SpriteEvo.SkeletonVariantFilter_Pawn"> 启用）。
    public class SkeletonVariantFilter_Pawn : SkeletonVariantFilter
    {
        public Gender gender = Gender.None;
        public DevelopmentalStage developmentalStages = DevelopmentalStage.None;
        public List<LifeStageDef> lifeStages;
        public List<HeadTypeDef> headTypes;
        public List<string> xenotypes;
        public List<string> genes;

        public override bool Matches(Thing hostThing)
        {
            if (!base.Matches(hostThing)) return false;
            if (hostThing == null) return true;
            if (hostThing is not Pawn pawn) return false;

            if (gender != Gender.None && pawn.gender != gender) return false;

            if (developmentalStages != DevelopmentalStage.None && (pawn.DevelopmentalStage & developmentalStages) == 0)
            {
                return false;
            }

            if (lifeStages != null && lifeStages.Count > 0)
            {
                LifeStageDef currentLifeStage = pawn.ageTracker?.CurLifeStage;
                if (currentLifeStage == null || !lifeStages.Contains(currentLifeStage)) return false;
            }

            if (headTypes != null && headTypes.Count > 0)
            {
                HeadTypeDef headType = pawn.story?.headType;
                if (headType == null || !headTypes.Contains(headType)) return false;
            }

            if (xenotypes != null && xenotypes.Count > 0)
            {
                string xenoName = pawn.genes?.Xenotype?.defName;
                if (string.IsNullOrEmpty(xenoName) || !ContainsName(xenotypes, xenoName)) return false;
            }

            if (genes != null && genes.Count > 0 && !HasAnyGene(pawn, genes))
            {
                return false;
            }

            return true;
        }

        public override IEnumerable<string> ConfigErrors(string context)
        {
            foreach (string error in base.ConfigErrors(context))
            {
                yield return error;
            }

            if (lifeStages != null)
            {
                for (int index = 0; index < lifeStages.Count; index++)
                {
                    if (lifeStages[index] == null) yield return $"{context}: filter.lifeStages[{index}] cannot be null.";
                }
            }

            if (headTypes != null)
            {
                for (int index = 0; index < headTypes.Count; index++)
                {
                    if (headTypes[index] == null) yield return $"{context}: filter.headTypes[{index}] cannot be null.";
                }
            }

            if (xenotypes != null)
            {
                for (int index = 0; index < xenotypes.Count; index++)
                {
                    if (string.IsNullOrWhiteSpace(xenotypes[index])) yield return $"{context}: filter.xenotypes[{index}] cannot be null or whitespace.";
                }
            }

            if (genes != null)
            {
                for (int index = 0; index < genes.Count; index++)
                {
                    if (string.IsNullOrWhiteSpace(genes[index])) yield return $"{context}: filter.genes[{index}] cannot be null or whitespace.";
                }
            }
        }

        static bool HasAnyGene(Pawn pawn, List<string> targetGenes)
        {
            List<Gene> pawnGenes = pawn.genes?.GenesListForReading;
            if (pawnGenes == null || pawnGenes.Count == 0) return false;

            for (int geneIndex = 0; geneIndex < pawnGenes.Count; geneIndex++)
            {
                GeneDef def = pawnGenes[geneIndex]?.def;
                if (def != null && ContainsName(targetGenes, def.defName)) return true;
            }
            return false;
        }
    }

    public class SkeletonModelVariant
    {
        public string id;

        public float weight = 1f;  // 权重 <= 0 时不参与随机抽取，仅支持代码显式指定。

        public SkeletonVariantFilter filter;

        public SpineAssetDef asset;
        public FacingAssetOverrides facingAssets;
        public SpineFacingRuleDef facingRule;
        public HorizontalFlipMode? flipMode;

        public Type animatorClass;

        public string skin;
        public string idleAnimation;
        public bool? loop;
        public float? timeScale;

        public Color32? skeletonColor;
        public List<SlotSetting> slotSettings;

        public Vector2? drawSize;
        public Vector3? drawOffset;
        public FacingDrawOverrides facingDraw;

        public Vector2? uiCenter;
        public float? uiViewHeight;
        public Vector2? uiScale;

        public List<ApparelSkinRule> apparelSkins;
    }

    public abstract class SkeletonVariantWorker
    {
        public abstract SkeletonModelVariant SelectVariant(
            SkeletonDefBase def,
            Thing hostThing,
            List<SkeletonModelVariant> variants);
    }

    public class SkeletonVariantWorker_Weighted : SkeletonVariantWorker
    {
        public override SkeletonModelVariant SelectVariant(SkeletonDefBase def, Thing hostThing, List<SkeletonModelVariant> variants)
        {
            if (variants == null || variants.Count == 0) return null;

            float matchedWeight = 0f;
            SkeletonModelVariant firstMatched = null;

            for (int index = 0; index < variants.Count; index++)
            {
                SkeletonModelVariant candidate = variants[index];
                if (candidate == null || !float.IsFinite(candidate.weight) || candidate.weight <= 0f) continue;

                if (hostThing != null && candidate.filter != null && !candidate.filter.Matches(hostThing))
                {
                    continue;
                }

                firstMatched ??= candidate;
                matchedWeight += candidate.weight;
            }

            if (firstMatched == null) return null;
            if (hostThing == null || matchedWeight <= 0f) return firstMatched;

            // 基于实体 ID 与 Def 哈希确定性抽取，避免无实体预览或旧档回填时抖动。
            int seed = Gen.HashCombineInt(hostThing.thingIDNumber, def != null ? def.shortHash : 0);
            Rand.PushState(seed);
            float roll = Rand.Range(0f, matchedWeight);
            Rand.PopState();

            float cursor = 0f;
            for (int index = 0; index < variants.Count; index++)
            {
                SkeletonModelVariant candidate = variants[index];
                if (candidate == null || !float.IsFinite(candidate.weight) || candidate.weight <= 0f) continue;
                if (candidate.filter != null && !candidate.filter.Matches(hostThing)) continue;

                cursor += candidate.weight;
                if (roll <= cursor) return candidate;
            }

            return firstMatched;
        }
    }
}
