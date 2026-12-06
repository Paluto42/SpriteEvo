using RimWorld;
using SpriteEvo.Rendering;
using SpriteEvo.Runtime;
using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace SpriteEvo
{
    // 宿主朝向、水平镜像、服装皮肤映射与材质特效属性写入工具，供内置组件及自定义渲染 Worker 复用。
    public static class SkeletonHostUtil
    {
        static readonly int AlphaCutoffPropertyId = Shader.PropertyToID("_AlphaCutoff");
        static readonly int MaskTexPropertyId = Shader.PropertyToID("_MaskTex");
        static readonly int FillColorPropertyId = Shader.PropertyToID("_FillColor");
        static readonly int FillPhasePropertyId = Shader.PropertyToID("_FillPhase");
        static readonly int OutlineColorPropertyId = Shader.PropertyToID("_OutlineColor");
        static readonly int OutlineWidthPropertyId = Shader.PropertyToID("_OutlineWidth");
        static readonly int OutlineAlphaCutoffPropertyId = Shader.PropertyToID("_OutlineAlphaCutoff");

        // 将 RimWorld 的 Rot4 朝向转换为 SpriteEvo.Core 使用的 SkeletonFacing。
        public static SkeletonFacing ToSkeletonFacing(Rot4 facing)
        {
            return (SkeletonFacing)(facing.AsInt & 3);
        }

        // 按水平翻转模式更新最近一次东西朝向记忆（用于 KeepHorizontal 模式）。
        public static void UpdateHorizontalFacing(HorizontalFlipMode mode, Rot4 facing, ref bool lastHorizontalWest)
        {
            if (mode != HorizontalFlipMode.KeepHorizontal) return;

            if (facing == Rot4.West)
            {
                lastHorizontalWest = true;
            }
            else if (facing == Rot4.East)
            {
                lastHorizontalWest = false;
            }
        }

        // 结合翻转模式、当前朝向、显式镜像标志与水平朝向记忆，计算最终是否水平镜像。
        public static bool GetEffectiveFlipX(HorizontalFlipMode mode, Rot4 facing, bool explicitFlipX, bool lastHorizontalWest)
        {
            switch (mode)
            {
                case HorizontalFlipMode.WestOnly:
                    return (facing == Rot4.West) ^ explicitFlipX;

                case HorizontalFlipMode.EastOnly:
                    return (facing == Rot4.East) ^ explicitFlipX;

                case HorizontalFlipMode.KeepHorizontal:
                    bool horizontalWest = facing == Rot4.West || (facing != Rot4.East && lastHorizontalWest);
                    return horizontalWest ^ explicitFlipX;

                case HorizontalFlipMode.None:
                default:
                    return explicitFlipX;
            }
        }

        // 按默认变体的服装皮肤映射规则，将角色当前穿戴服装同步为派生叠加皮肤。
        public static void ApplyApparelSkins(Pawn pawn, SpineSkeletonDef def, SkeletonAnimatorBase animator, List<string> tmpSkins)
        {
            ApplyApparelSkins(pawn, def, null, animator, tmpSkins);
        }

        // 按指定变体的服装皮肤映射规则，将角色当前穿戴服装同步为派生叠加皮肤。
        public static void ApplyApparelSkins(Pawn pawn, SpineSkeletonDef def, string variantId, SkeletonAnimatorBase animator, List<string> tmpSkins)
        {
            if (pawn == null || def == null || animator == null || animator.IsDisposed) return;

            List<ApparelSkinRule> rules = def.ResolveApparelSkins(variantId);
            if (rules == null || rules.Count == 0)
            {
                animator.SetDerivedOverlaySkins(null);
                return;
            }

            tmpSkins.Clear();
            List<Apparel> worn = pawn.apparel?.WornApparel;
            if (worn != null)
            {
                for (int wornIndex = 0; wornIndex < worn.Count; wornIndex++)
                {
                    ThingDef apparelDef = worn[wornIndex].def;
                    for (int ruleIndex = 0; ruleIndex < rules.Count; ruleIndex++)
                    {
                        ApparelSkinRule rule = rules[ruleIndex];
                        if (rule != null && rule.apparel == apparelDef && !string.IsNullOrEmpty(rule.skin))
                        {
                            tmpSkins.Add(rule.skin);
                            break;
                        }
                    }
                }
            }

            animator.SetDerivedOverlaySkins(tmpSkins);
            tmpSkins.Clear();
        }

        // 判断颜色四个通道是否均为有限数值。
        public static bool IsFiniteColor(Color color)
        {
            return SkeletonColorMath.IsFinite(in color);
        }

        // 按“骨骼挂点 -> 原版 AttachPoint -> Thing.DrawPos”的统一优先级解析目标世界锚点与宿主水平翻转状态。
        internal static bool TryResolveAnchor(Thing target, CompSkeletonBase excludedComp, string channel, string boneName, AttachPointType attachPoint,
            out Vector3 anchor, out bool hostFlip, out bool hasBoneAltitude)
        {
            anchor = Vector3.zero;
            hostFlip = false;
            hasBoneAltitude = false;
            if (target == null || target.Destroyed) return false;

            anchor = target.DrawPos;
            hostFlip = target.Rotation == Rot4.West;
            string lookupChannel = !string.IsNullOrWhiteSpace(channel) ? channel.Trim() : SkeletonUtil.DefaultChannel;
            CompSkeletonBase hostComp = target.GetSkeletonCompBase(lookupChannel);
            if (hostComp != null && !ReferenceEquals(hostComp, excludedComp) && hostComp.ActiveSkeletonDef != null)
            {
                hostFlip = hostComp.ResolveAnchorFlipX();
                if (!string.IsNullOrEmpty(boneName) && hostComp.TryGetBoneWorldPosition(boneName, out Vector3 boneWorld))
                {
                    anchor = boneWorld;
                    hasBoneAltitude = true;
                    return true;
                }
            }

            if (attachPoint != AttachPointType.RootNone && target.TryGetComp(out CompAttachPoints attachComp))
            {
                anchor = attachComp.points.GetWorldPos(attachPoint);
            }

            return true;
        }

        // 将渲染效果参数写入主材质或描边材质的 MaterialPropertyBlock。
        public static void ApplyMapEffectProperties(MaterialPropertyBlock block, Material material, in SkeletonRenderEffect effect)
        {
            if (!effect.Enabled || block == null || material == null) return;

            block.SetFloat(AlphaCutoffPropertyId, effect.AlphaCutoff);
            if (effect.FillPhase > 0f)
            {
                block.SetColor(FillColorPropertyId, effect.FillColor);
                block.SetFloat(FillPhasePropertyId, effect.FillPhase);
            }
            bool applyOutline = effect.HasOutline ||
                effect.IsOutlineOnly ||
                effect.OutlineWidth > 0f ||
                ReferenceEquals(material.shader, SkeletonShaders.Outline) ||
                ReferenceEquals(material.shader, SkeletonShaders.OutlineOnly);
            if (applyOutline)
            {
                block.SetColor(OutlineColorPropertyId, effect.OutlineColor);
                block.SetFloat(OutlineWidthPropertyId, effect.OutlineWidth);
                block.SetFloat(OutlineAlphaCutoffPropertyId, effect.OutlineAlphaCutoff);
            }
            ApplySharedEffectBindings(block, material, in effect);
        }

        // 仅同步深度遮罩段适用的掩码纹理与自定义属性回调，保留深度遮罩材质自身的 depthAlphaCutoff。
        public static void ApplyDepthMaskEffectProperties(MaterialPropertyBlock block, Material material, in SkeletonRenderEffect effect)
        {
            if (!effect.Enabled || block == null || material == null) return;

            ApplySharedEffectBindings(block, material, in effect);
        }

        static void ApplySharedEffectBindings(MaterialPropertyBlock block, Material material, in SkeletonRenderEffect effect)
        {
            if (effect.MaskTexture != null)
            {
                if (material.HasProperty(MaskTexPropertyId))
                {
                    block.SetTexture(MaskTexPropertyId, effect.MaskTexture);
                }
                else
                {
                    string shaderName = material.shader != null ? material.shader.name : "<null>";
                    Log.WarningOnce(
                        $"[SpriteEvo] SkeletonRenderEffect.MaskTexture ignored: shader '{shaderName}' does not declare '_MaskTex'.",
                        shaderName.GetHashCode() ^ 0x51e7a01);
                }
            }

            Action<MaterialPropertyBlock, Shader> configure = effect.ConfigureProperties;
            if (configure == null) return;

            try
            {
                configure(block, material.shader);
            }
            catch (Exception exception)
            {
                int key = Gen.HashCombine(
                    configure.Method.GetHashCode(),
                    (material.shader != null ? material.shader.name : string.Empty).GetHashCode());
                Log.ErrorOnce($"[SpriteEvo] Exception in SkeletonRenderEffect.ConfigureProperties callback: {exception}", key);
            }
        }
    }
}
