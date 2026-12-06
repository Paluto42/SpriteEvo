using SpriteEvo.Assets;
using SpriteEvo.Behaviors;
using SpriteEvo.Runtime;
using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace SpriteEvo
{
    public class FacingAssetOverrides
    {
        public SpineAssetDef north;
        public SpineAssetDef east;
        public SpineAssetDef south;
        public SpineAssetDef west;

        public bool HasAny => north != null || east != null || south != null || west != null;

        public SpineAssetDef ResolveForFacing(Rot4 facing, SpineAssetDef fallback)
        {
            SpineAssetDef overrideAsset = facing.AsInt switch
            {
                0 => north,
                1 => east,
                2 => south,
                3 => west,
                _ => null
            };
            return overrideAsset ?? fallback;
        }

        public SkeletonAssetSource[] ToSourceArray()
        {
            if (!HasAny) return null;

            return
            [
                north?.ToSource(),
                east?.ToSource(),
                south?.ToSource(),
                west?.ToSource()
            ];
        }
    }

    // 保持抽象类，确保 SpineSkeletonDef 与 SpineEffectDef 各自拥有独立 DefDatabase。
    public abstract class SkeletonDefBase : Def
    {
        public SpineAssetDef asset;

        public FacingAssetOverrides facingAssets;

        public Type animatorClass;

        public List<SkeletonModelVariant> variants = [];

        public Type variantWorkerClass = typeof(SkeletonVariantWorker_Weighted);

        public SkeletonProperties properties = new();

        public SkeletonUiProperties ui = new();

        public SkeletonPhysicsProperties physics = new();

        public MeshRenderProperties meshRender = new();

        public List<SkeletonBehavior> behaviors = [];

        [Unsaved] SkeletonVariantWorker variantWorkerInt;

        [Unsaved] SkeletonModel cachedDefaultModel;

        [Unsaved] Dictionary<string, SkeletonModel> cachedVariantModels;

        protected virtual bool DefaultWriteDepth => true;

        protected virtual bool DefaultLoop => true;

        public bool ResolveLoop(string variantId)
        {
            SkeletonModelVariant variant = ResolveVariant(variantId);
            return variant?.loop ?? properties?.loop ?? DefaultLoop;
        }

        public bool HasVariants => variants != null && variants.Count > 0;

        public bool HasMatchingVariant(Thing hostThing)
        {
            if (!HasVariants) return true;

            for (int index = 0; index < variants.Count; index++)
            {
                SkeletonModelVariant candidate = variants[index];
                if (candidate == null || !float.IsFinite(candidate.weight) || candidate.weight <= 0f) continue;

                if (candidate.filter == null || candidate.filter.Matches(hostThing)) return true;
            }

            return false;
        }

        public SkeletonVariantWorker VariantWorker
        {
            get
            {
                variantWorkerInt ??= SkeletonTypeResolver.Resolve<SkeletonVariantWorker>(
                    variantWorkerClass,
                    new SkeletonVariantWorker_Weighted(),
                    $"{defName}.variantWorkerClass");
                return variantWorkerInt;
            }
        }

        // 校验并解析目标变体 ID；显式传入不存在的 ID 时打印告警并返回 false。
        internal bool TryResolveTargetVariantId(string requestedId, Thing host, out string resolvedId)
        {
            if (!string.IsNullOrEmpty(requestedId))
            {
                if (ResolveVariant(requestedId) == null)
                {
                    Log.Warning($"[SpriteEvo] Variant '{requestedId}' not found on {GetType().Name} '{defName}'.");
                    resolvedId = null;
                    return false;
                }
                resolvedId = requestedId;
                return true;
            }

            resolvedId = HasVariants ? SelectInitialVariant(host)?.id : null;
            return !HasVariants || asset != null || !string.IsNullOrEmpty(resolvedId);
        }

        // 校验已保存的变体 ID；若该变体已从 Def 移除则自动回退到默认变体并仅告警一次。
        internal string EnsureVariantSelected(ref string currentVariantId, Thing host)
        {
            if (!HasVariants)
            {
                currentVariantId = null;
                return null;
            }

            if (!string.IsNullOrEmpty(currentVariantId))
            {
                if (ResolveVariant(currentVariantId) != null) return currentVariantId;

                string missingId = currentVariantId;
                string fallbackId = SelectInitialVariant(host)?.id;
                Log.WarningOnce(
                    $"[SpriteEvo] Variant '{missingId}' on '{defName}' no longer exists; falling back to '{fallbackId ?? "<default>"}'.",
                    Gen.HashCombine(defName.GetHashCode(), missingId.GetHashCode()));
                currentVariantId = fallbackId;
                return fallbackId;
            }

            string selectedId = SelectInitialVariant(host)?.id;
            currentVariantId = selectedId;
            return selectedId;
        }

        public SkeletonModelVariant ResolveVariant(string variantId)
        {
            if (string.IsNullOrEmpty(variantId) || !HasVariants) return null;

            for (int index = 0; index < variants.Count; index++)
            {
                SkeletonModelVariant candidate = variants[index];
                if (candidate != null && candidate.id == variantId)
                {
                    return candidate;
                }
            }

            return null;
        }

        public SkeletonModelVariant SelectInitialVariant(Thing hostThing)
        {
            if (!HasVariants) return null;

            SkeletonModelVariant selected = VariantWorker.SelectVariant(this, hostThing, variants);
            if (selected != null) return selected;

            // 有真实宿主但筛选无命中时，绝不越权挑选 weight=0 的显式限定变体；交由顶层默认资产或由上层决定。
            if (hostThing != null) return null;

            for (int index = 0; index < variants.Count; index++)
            {
                if (variants[index] != null && variants[index].weight > 0f) return variants[index];
            }

            return asset == null ? variants[0] : null;
        }

        public SpineAssetDef ResolveAssetForFacing(Rot4 facing)
        {
            return ResolveAssetForFacing(facing, null);
        }

        public SpineAssetDef ResolveAssetForFacing(Rot4 facing, string variantId)
        {
            SkeletonModelVariant variant = ResolveVariant(variantId);
            if (variant != null)
            {
                SpineAssetDef baseAsset = variant.asset ?? asset;
                FacingAssetOverrides effectiveOverrides = ResolveFacingOverrides(variant);
                return effectiveOverrides != null
                    ? effectiveOverrides.ResolveForFacing(facing, baseAsset)
                    : baseAsset;
            }

            if (asset == null && HasVariants)
            {
                SkeletonModelVariant fallbackVariant = SelectInitialVariant(null);
                if (fallbackVariant != null)
                {
                    SpineAssetDef baseAsset = fallbackVariant.asset ?? asset;
                    FacingAssetOverrides effectiveOverrides = ResolveFacingOverrides(fallbackVariant);
                    return effectiveOverrides != null
                        ? effectiveOverrides.ResolveForFacing(facing, baseAsset)
                        : baseAsset;
                }
            }

            return facingAssets != null ? facingAssets.ResolveForFacing(facing, asset) : asset;
        }

        public Vector2 ResolveDrawSize()
        {
            return ResolveDrawSize(null);
        }

        public Vector2 ResolveDrawSize(string variantId)
        {
            SkeletonModelVariant variant = ResolveVariant(variantId);
            if (variant != null && variant.drawSize.HasValue) return variant.drawSize.Value;

            return meshRender != null ? meshRender.drawSize : Vector2.one;
        }

        public Vector3 ResolveDrawOffset()
        {
            return ResolveDrawOffset(null);
        }

        public Vector3 ResolveDrawOffset(string variantId)
        {
            SkeletonModelVariant variant = ResolveVariant(variantId);
            if (variant != null && variant.drawOffset.HasValue) return variant.drawOffset.Value;

            return meshRender != null ? meshRender.drawOffset : Vector3.zero;
        }

        public FacingDrawOverrides ResolveFacingDraw(string variantId)
        {
            SkeletonModelVariant variant = ResolveVariant(variantId);
            if (variant?.facingDraw != null) return variant.facingDraw;

            return meshRender?.facingDraw;
        }

        public Vector2 ResolveEffectiveDrawSize(string variantId, Rot4 facing, Vector2? scaleOverride)
        {
            if (scaleOverride.HasValue) return scaleOverride.Value;

            FacingDrawOverrides facingDraw = ResolveFacingDraw(variantId);
            if (facingDraw != null && facingDraw.TryResolveDrawSize(facing, out Vector2 facingSize))
            {
                return facingSize;
            }
            return ResolveDrawSize(variantId);
        }

        public Vector3 ResolveEffectiveDrawOffset(string variantId, Rot4 facing, Vector3? offsetOverride)
        {
            if (offsetOverride.HasValue) return offsetOverride.Value;

            Vector3 baseOffset = ResolveDrawOffset(variantId);
            FacingDrawOverrides facingDraw = ResolveFacingDraw(variantId);
            return facingDraw != null ? facingDraw.ResolveOffset(facing, baseOffset) : baseOffset;
        }

        public HorizontalFlipMode ResolveFlipMode()
        {
            return ResolveFlipMode(null);
        }

        public HorizontalFlipMode ResolveFlipMode(string variantId)
        {
            SkeletonModelVariant variant = ResolveVariant(variantId);
            if (variant != null)
            {
                if (variant.flipMode.HasValue) return variant.flipMode.Value;
                if (variant.facingRule != null) return variant.facingRule.defaultFlipMode;
            }

            return meshRender != null ? meshRender.ResolveFlipMode() : HorizontalFlipMode.None;
        }

        public Color32? ResolveSkeletonColor()
        {
            return ResolveSkeletonColor(null);
        }

        public Color32? ResolveSkeletonColor(string variantId)
        {
            SkeletonModelVariant variant = ResolveVariant(variantId);
            if (variant != null && variant.skeletonColor.HasValue) return variant.skeletonColor;

            return properties?.skeletonColor;
        }

        public SkeletonModel ToModel()
        {
            return ToModel(null);
        }

        // 静态作者配置只按单一模型解释并缓存，不再因存在兄弟变体而静默降级校验严格度；
        // 热切换迁移或检视器宽容预览由 SkeletonAnimatorBase.TryCreate 传入运行期宽容覆盖。
        public SkeletonModel ToModel(string variantId)
        {
            SkeletonModelVariant variant = ResolveVariant(variantId);
            if (variant == null && asset == null && HasVariants)
            {
                variant = SelectInitialVariant(null);
            }

            if (variant == null)
            {
                cachedDefaultModel ??= BuildModel(null);
                return cachedDefaultModel;
            }

            Dictionary<string, SkeletonModel> cache = cachedVariantModels ??= [];
            if (!cache.TryGetValue(variant.id, out SkeletonModel model))
            {
                model = BuildModel(variant);
                cache[variant.id] = model;
            }

            return model;
        }

        // 供检视器运行期微调 meshRender 后同步底层渲染参数。
        internal void SyncModelFromMeshRender()
        {
            if (meshRender == null) return;

            SyncSingleModel(cachedDefaultModel, null);
            SyncVariantCache(cachedVariantModels);
        }

        // 朝向规则、裁切或世界运动等实例构建参数被检视器修改后，清空旧模型缓存以便重建时生效。
        internal void InvalidateCachedModels()
        {
            cachedDefaultModel = null;
            cachedVariantModels?.Clear();
        }

        // 变体仅换皮肤/外观而未替换 asset 时继承顶层 facingAssets；若变体换了独立 asset 则不混用顶层切面。
        internal FacingAssetOverrides ResolveFacingOverrides(SkeletonModelVariant variant)
        {
            if (variant == null) return facingAssets;
            if (variant.facingAssets != null) return variant.facingAssets;

            return variant.asset == null ? facingAssets : null;
        }

        SkeletonModel BuildModel(SkeletonModelVariant variant)
        {
            List<SlotSetting> effectiveSlotSettings = variant?.slotSettings ?? properties?.slotSettings;
            List<SlotTint> slotTints = null;
            if (effectiveSlotSettings != null && effectiveSlotSettings.Count > 0)
            {
                slotTints = new List<SlotTint>(effectiveSlotSettings.Count);
                for (int index = 0; index < effectiveSlotSettings.Count; index++)
                {
                    SlotSetting setting = effectiveSlotSettings[index];
                    if (setting != null)
                    {
                        slotTints.Add(new SlotTint(setting.slot, setting.color));
                    }
                }
            }

            SpineAssetDef primaryAssetDef = variant?.asset ?? asset;
            FacingAssetOverrides resolvedFacingOverrides = ResolveFacingOverrides(variant);
            SpineFacingRuleDef resolvedFacingRuleDef = variant?.facingRule ?? meshRender?.facingRule;
            SkeletonFacingRule facingRule = resolvedFacingRuleDef?.ToRuntimeRule();
            Type resolvedAnimatorClass = variant?.animatorClass ?? animatorClass;
            string resolvedSkin = !string.IsNullOrEmpty(variant?.skin)
                ? variant.skin
                : (properties != null ? properties.skin : "default");
            string resolvedIdleAnimation = !string.IsNullOrEmpty(variant?.idleAnimation)
                ? variant.idleAnimation
                : properties?.idleAnimation;
            bool resolvedLoop = variant?.loop ?? properties?.loop ?? DefaultLoop;
            float resolvedTimeScale = variant?.timeScale ?? (properties != null ? properties.timeScale : 1f);
            string modelId = variant != null ? $"{defName}:{variant.id}" : defName;

            SkeletonInstanceOptions instanceOptions = new(
                resolvedSkin,
                resolvedIdleAnimation,
                resolvedLoop,
                resolvedTimeScale,
                meshRender == null || meshRender.useClipping,
                physics != null && physics.worldMotion,
                physics != null ? physics.positionFactor : Vector2.one,
                physics != null ? physics.rotationFactor : 1f,
                facingRule,
                slotTints,
                true,
                modelId);

            SkeletonMeshRenderOptions meshRenderOptions = BuildMeshRenderOptions(variant);

            SkeletonGraphicOptions uiOptions = new(
                variant?.uiCenter ?? (ui != null ? ui.center : Vector2.zero),
                variant?.uiViewHeight ?? (ui != null ? ui.viewHeight : 0f),
                ui != null ? ui.fitMode : GraphicFitMode.Default,
                ui != null ? ui.autoBoundsPadding : 0.05f,
                variant?.uiScale ?? (ui != null ? ui.scale : Vector2.one));

            return new SkeletonModel(
                modelId,
                primaryAssetDef?.ToSource(),
                resolvedFacingOverrides?.ToSourceArray(),
                resolvedAnimatorClass,
                facingRule,
                in instanceOptions,
                in meshRenderOptions,
                in uiOptions);
        }

        SkeletonMeshRenderOptions BuildMeshRenderOptions(SkeletonModelVariant variant)
        {
            Color32? skeletonColor = variant?.skeletonColor ?? properties?.skeletonColor;
            HorizontalFlipMode? flipMode = variant?.flipMode ?? (variant?.facingRule != null ? variant.facingRule.defaultFlipMode : meshRender?.flipMode);
            return new SkeletonMeshRenderOptions(
                skeletonColor,
                meshRender != null ? meshRender.slotDepth : 0.001f,
                meshRender?.renderQueue,
                meshRender?.writeDepth ?? DefaultWriteDepth,
                meshRender != null ? meshRender.depthAlphaCutoff : 0.25f,
                flipMode);
        }

        void SyncSingleModel(SkeletonModel model, SkeletonModelVariant variant)
        {
            if (model == null) return;

            SkeletonMeshRenderOptions nextOptions = BuildMeshRenderOptions(variant);
            model.UpdateMeshRender(in nextOptions);
        }

        void SyncVariantCache(Dictionary<string, SkeletonModel> cache)
        {
            if (cache == null || cache.Count == 0) return;

            foreach (KeyValuePair<string, SkeletonModel> pair in cache)
            {
                SyncSingleModel(pair.Value, ResolveVariant(pair.Key));
            }
        }

        public override IEnumerable<string> ConfigErrors()
        {
            foreach (string error in base.ConfigErrors())
            {
                yield return error;
            }

            if (!HasVariants && asset == null && RequiresPrimaryAsset(animatorClass))
            {
                yield return $"{defName}: asset cannot be null when variants is empty.";
            }

            if (HasVariants)
            {
                if (variantWorkerClass == null)
                {
                    yield return $"{defName}: variantWorkerClass must be a non-abstract subclass of {nameof(SkeletonVariantWorker)}.";
                }
                else if (!SkeletonTypeResolver.TryValidate<SkeletonVariantWorker>(variantWorkerClass, out string workerReason))
                {
                    yield return $"{defName}: variantWorkerClass '{variantWorkerClass.FullName}' {workerReason}";
                }

                HashSet<string> seenIds = [];
                for (int index = 0; index < variants.Count; index++)
                {
                    SkeletonModelVariant variant = variants[index];
                    if (variant == null)
                    {
                        yield return $"{defName}: variants[{index}] cannot be null.";
                        continue;
                    }
                    string variantLabel = variant.id ?? index.ToString();
                    if (string.IsNullOrWhiteSpace(variant.id))
                    {
                        yield return $"{defName}: variants[{index}].id cannot be null or whitespace.";
                    }
                    else if (!seenIds.Add(variant.id))
                    {
                        yield return $"{defName}: duplicate variant id '{variant.id}'.";
                    }
                    if (variant.asset == null && asset == null && RequiresPrimaryAsset(variant.animatorClass ?? animatorClass))
                    {
                        yield return $"{defName}: variant '{variantLabel}' requires a primary asset on the variant or the parent Def; facingAssets do not replace it.";
                    }
                    if (!float.IsFinite(variant.weight) || variant.weight < 0f)
                    {
                        yield return $"{defName}: variant '{variantLabel}' weight must be finite and non-negative.";
                    }
                    if (!SkeletonTypeResolver.TryValidate<SkeletonAnimatorBase>(variant.animatorClass, out string variantAnimReason))
                    {
                        yield return $"{defName}: variant '{variantLabel}' animatorClass '{variant.animatorClass.FullName}' {variantAnimReason}";
                    }
                    if (variant.timeScale.HasValue && (!float.IsFinite(variant.timeScale.Value) || variant.timeScale.Value < 0f))
                    {
                        yield return $"{defName}: variant '{variantLabel}' timeScale must be finite and non-negative.";
                    }
                    if (variant.drawSize.HasValue && !IsValidDrawSize(variant.drawSize.Value))
                    {
                        yield return $"{defName}: variant '{variantLabel}' drawSize must be greater than zero.";
                    }
                    if (variant.drawOffset.HasValue && !IsFiniteVector3(variant.drawOffset.Value))
                    {
                        yield return $"{defName}: variant '{variantLabel}' drawOffset must be finite.";
                    }
                    if (variant.facingDraw != null)
                    {
                        foreach (string error in ValidateFacingDrawOverrides(defName, $"variant '{variantLabel}' facingDraw", variant.facingDraw)) yield return error;
                    }
                    if (variant.uiCenter.HasValue && (!float.IsFinite(variant.uiCenter.Value.x) || !float.IsFinite(variant.uiCenter.Value.y)))
                    {
                        yield return $"{defName}: variant '{variantLabel}' uiCenter must be finite.";
                    }
                    if (variant.uiViewHeight.HasValue && (!float.IsFinite(variant.uiViewHeight.Value) || variant.uiViewHeight.Value < 0f))
                    {
                        yield return $"{defName}: variant '{variantLabel}' uiViewHeight cannot be negative.";
                    }
                    if (variant.uiScale.HasValue && (!float.IsFinite(variant.uiScale.Value.x) || variant.uiScale.Value.x == 0f || !float.IsFinite(variant.uiScale.Value.y) || variant.uiScale.Value.y == 0f))
                    {
                        yield return $"{defName}: variant '{variantLabel}' uiScale cannot be zero.";
                    }
                    foreach (string error in ValidateSlotSettings(defName, $"variant '{variantLabel}' slotSettings", variant.slotSettings))
                    {
                        yield return error;
                    }
                    if (variant.filter != null)
                    {
                        foreach (string error in variant.filter.ConfigErrors($"{defName} variant '{variantLabel}'")) yield return error;
                    }
                }
            }

            if (!SkeletonTypeResolver.TryValidate<SkeletonAnimatorBase>(animatorClass, out string animatorReason))
            {
                yield return $"{defName}: animatorClass '{animatorClass.FullName}' {animatorReason}";
            }

            if (properties == null)
            {
                yield return $"{defName}: properties cannot be null.";
            }
            else
            {
                if (!float.IsFinite(properties.timeScale) || properties.timeScale < 0f)
                {
                    yield return $"{defName}: properties.timeScale must be finite and non-negative.";
                }
                foreach (string error in ValidateSlotSettings(defName, "properties.slotSettings", properties.slotSettings))
                {
                    yield return error;
                }
            }

            if (ui == null)
            {
                yield return $"{defName}: ui cannot be null.";
            }
            else
            {
                if (!float.IsFinite(ui.center.x) || !float.IsFinite(ui.center.y))
                {
                    yield return $"{defName}: ui.center must be finite.";
                }
                if (!float.IsFinite(ui.scale.x) || ui.scale.x == 0f || !float.IsFinite(ui.scale.y) || ui.scale.y == 0f)
                {
                    yield return $"{defName}: ui.scale cannot be zero.";
                }
                if (!float.IsFinite(ui.viewHeight) || ui.viewHeight < 0f)
                {
                    yield return $"{defName}: ui.viewHeight cannot be negative.";
                }
                if (!float.IsFinite(ui.autoBoundsPadding) || ui.autoBoundsPadding < 0f || ui.autoBoundsPadding >= 0.45f)
                {
                    yield return $"{defName}: ui.autoBoundsPadding must be in [0, 0.45).";
                }
            }

            if (physics == null)
            {
                yield return $"{defName}: physics cannot be null.";
            }
            else
            {
                if (!float.IsFinite(physics.positionFactor.x) || !float.IsFinite(physics.positionFactor.y))
                {
                    yield return $"{defName}: physics.positionFactor must be finite.";
                }
                if (!float.IsFinite(physics.rotationFactor))
                {
                    yield return $"{defName}: physics.rotationFactor must be finite.";
                }
            }

            if (meshRender == null)
            {
                yield return $"{defName}: meshRender cannot be null.";
            }
            else
            {
                if (!IsFiniteVector3(meshRender.drawOffset))
                {
                    yield return $"{defName}: meshRender.drawOffset must be finite.";
                }
                if (!IsValidDrawSize(meshRender.drawSize))
                {
                    yield return $"{defName}: meshRender.drawSize must be greater than zero.";
                }
                if (!float.IsFinite(meshRender.slotDepth) || meshRender.slotDepth < 0f)
                {
                    yield return $"{defName}: meshRender.slotDepth cannot be negative.";
                }
                if (meshRender.renderQueue.HasValue && (meshRender.renderQueue.Value < 1000 || meshRender.renderQueue.Value > 5000))
                {
                    yield return $"{defName}: meshRender.renderQueue must be in [1000, 5000].";
                }
                if (meshRender.renderQueue.HasValue && meshRender.renderQueue.Value <= 2500 && (meshRender.writeDepth ?? DefaultWriteDepth))
                {
                    yield return $"{defName}: meshRender.renderQueue ({meshRender.renderQueue.Value}) <= 2500 disables depth mask and outline passes and breaks multi-segment Spine draw order in Waylith; use renderQueue > 2500 (or writeDepth=false only for single-segment assets).";
                }
                if (!float.IsFinite(meshRender.depthAlphaCutoff) || meshRender.depthAlphaCutoff <= 0f || meshRender.depthAlphaCutoff >= 1f)
                {
                    yield return $"{defName}: meshRender.depthAlphaCutoff must be in (0, 1).";
                }
                if (meshRender.facingDraw != null)
                {
                    foreach (string error in ValidateFacingDrawOverrides(defName, "meshRender.facingDraw", meshRender.facingDraw)) yield return error;
                }
            }

            if (behaviors != null)
            {
                for (int index = 0; index < behaviors.Count; index++)
                {
                    SkeletonBehavior behavior = behaviors[index];
                    if (behavior == null)
                    {
                        yield return $"{defName}: behaviors[{index}] cannot be null.";
                        continue;
                    }

                    foreach (string error in behavior.ConfigErrors(this))
                    {
                        yield return error;
                    }
                }
            }
        }

        static bool RequiresPrimaryAsset(Type animatorType)
        {
            return animatorType == null || animatorType == typeof(SingleSkeletonAnimator) ||
                animatorType == typeof(MultiFaceSkeletonAnimator) || animatorType == typeof(FacingAnimSkeletonAnimator);
        }

        static IEnumerable<string> ValidateSlotSettings(string defName, string label, List<SlotSetting> slotSettings)
        {
            if (slotSettings == null) yield break;

            for (int index = 0; index < slotSettings.Count; index++)
            {
                SlotSetting setting = slotSettings[index];
                if (setting == null || string.IsNullOrEmpty(setting.slot))
                {
                    yield return $"{defName}: {label}[{index}] has a null or empty slot name.";
                }
            }
        }

        static IEnumerable<string> ValidateFacingDrawOverrides(string defName, string prefix, FacingDrawOverrides overrides)
        {
            foreach (string error in ValidateFacingDrawTransform(defName, prefix, "north", overrides.north)) yield return error;
            foreach (string error in ValidateFacingDrawTransform(defName, prefix, "east", overrides.east)) yield return error;
            foreach (string error in ValidateFacingDrawTransform(defName, prefix, "south", overrides.south)) yield return error;
            foreach (string error in ValidateFacingDrawTransform(defName, prefix, "west", overrides.west)) yield return error;
        }

        static IEnumerable<string> ValidateFacingDrawTransform(string defName, string prefix, string facingName, FacingDrawTransform transform)
        {
            if (transform == null) yield break;

            if (transform.drawSize.HasValue && !IsValidDrawSize(transform.drawSize.Value))
            {
                yield return $"{defName}: {prefix}.{facingName}.drawSize must be greater than zero.";
            }
            if (transform.drawOffset.HasValue && !IsFiniteVector3(transform.drawOffset.Value))
            {
                yield return $"{defName}: {prefix}.{facingName}.drawOffset must be finite.";
            }
        }

        static bool IsValidDrawSize(Vector2 size)
        {
            return float.IsFinite(size.x) && size.x > 0f && float.IsFinite(size.y) && size.y > 0f;
        }

        static bool IsFiniteVector3(Vector3 value)
        {
            return float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
        }
    }
}
