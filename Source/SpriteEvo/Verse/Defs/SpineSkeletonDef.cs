using RimWorld;
using SpriteEvo.Runtime;
using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace SpriteEvo
{
    public class SlotSetting
    {
        public string slot;

        public Color32 color = Color.white;
    }

    [Flags]
    public enum RenderNodeSkipFlags : ushort
    {
        None = 0,
        Hair = 1,
        // 跳过原版头部及附带的胡子与面部纹身；若需保留胡子/纹身请使用 HeadBase。
        Head = 2,
        Body = 4,
        Apparel = 8,
        AnimalBody = 16,
        Carried = 32,
        Overlays = 64,
        // 跳过全部原版角色渲染节点（含上述各项以外的其余原版节点）；请勿在局部通道（如仅替换头部）上设置。
        AllVanilla = 128,
        // 仅跳过原版头底与断头残端，保留胡子与面部纹身。
        HeadBase = 256,
        Beard = 512,
        HeadTattoo = 1024
    }

    public class FacingDrawTransform
    {
        public Vector2? drawSize;
        public Vector3? drawOffset;
    }

    // 按朝向覆写绘制尺寸与偏移；省略 west 时自动镜像 east。
    public class FacingDrawOverrides
    {
        public FacingDrawTransform north;

        public FacingDrawTransform east;

        public FacingDrawTransform south;

        public FacingDrawTransform west;

        public bool HasAny => north != null || east != null || south != null || west != null;

        public Vector3 ResolveOffset(Rot4 facing, Vector3 fallback)
        {
            FacingDrawTransform direct = GetDirect(facing);
            if (direct?.drawOffset.HasValue == true) return direct.drawOffset.Value;

            if (facing == Rot4.West && west == null && east?.drawOffset.HasValue == true)
            {
                Vector3 eastOffset = east.drawOffset.Value;
                return new Vector3(-eastOffset.x, eastOffset.y, eastOffset.z);
            }

            return fallback;
        }

        public bool TryResolveDrawSize(Rot4 facing, out Vector2 size)
        {
            FacingDrawTransform direct = GetDirect(facing);
            if (direct?.drawSize.HasValue == true)
            {
                size = direct.drawSize.Value;
                return true;
            }

            if (facing == Rot4.West && west == null && east?.drawSize.HasValue == true)
            {
                size = east.drawSize.Value;
                return true;
            }

            size = Vector2.one;
            return false;
        }

        FacingDrawTransform GetDirect(Rot4 facing)
        {
            return facing.AsInt switch
            {
                0 => north,
                1 => east,
                2 => south,
                3 => west,
                _ => null
            };
        }
    }

    public class ApparelSkinRule
    {
        public ThingDef apparel;

        public string skin;
    }

    // 纯骨骼外观与播放参数（UI、地图与特效共用）。
    public class SkeletonProperties
    {
        public string skin = "default";

        public string idleAnimation;

        // 留空按宿主默认：SpineSkeletonDef 为 true，SpineEffectDef 为 false。
        public bool? loop;

        public float timeScale = 1f;

        public Color32? skeletonColor;

        public List<SlotSetting> slotSettings = [];
    }

    // UI、UGUI 与检视器预览共用的取景参数。
    public class SkeletonUiProperties
    {
        public Vector2 center = Vector2.zero;

        public float viewHeight;

        public GraphicFitMode fitMode = GraphicFitMode.Default;

        public float autoBoundsPadding = 0.05f;

        public Vector2 scale = Vector2.one;
    }

    // Spine 4.2 物理模拟通用参数。
    public class SkeletonPhysicsProperties
    {
        // 是否将宿主世界位姿变化同步给物理约束（含镜像与缩放换算）。
        public bool worldMotion;

        // 位移物理继承倍率（骨骼局部 X/Y 轴）。
        public Vector2 positionFactor = Vector2.one;

        // 旋转物理继承倍率（0 表示不继承宿主旋转）。
        public float rotationFactor = 1f;
    }

    // 地图网格渲染通用参数（Pawn、Direct 与 Effect 共用）。
    public class MeshRenderProperties
    {
        public Vector2 drawSize = Vector2.one;

        public Vector3 drawOffset = Vector3.zero;

        public FacingDrawOverrides facingDraw;

        public SpineFacingRuleDef facingRule;

        // 留空继承 facingRule.defaultFlipMode，无规则时为 None。
        public HorizontalFlipMode? flipMode;

        public bool ignoreBodyRotation;

        public bool useClipping = true;

        public float slotDepth = 0.001f;

        // 留空沿用内置着色器默认队列（2900）；填写 1000~5000 可覆写地图材质 renderQueue。
        public int? renderQueue;

        // 留空按宿主默认：SpineSkeletonDef 为 true，SpineEffectDef 为 false。
        public bool? writeDepth;

        // 开启 writeDepth 时 DepthMask 写入深度的透明度裁切阈值。
        public float depthAlphaCutoff = 0.25f;

        public HorizontalFlipMode ResolveFlipMode()
        {
            if (flipMode.HasValue) return flipMode.Value;

            if (facingRule != null) return facingRule.defaultFlipMode;

            return HorizontalFlipMode.None;
        }
    }

    // 仅在 PawnRenderTree 生效的节点挂接与原版节点跳过参数。
    public class PawnRenderProperties
    {
        public Type nodeClass = typeof(PawnRenderNode_Skeleton);
        public Type workerClass = typeof(PawnRenderNodeWorker_Skeleton);

        public PawnRenderNodeTagDef parentTagDef;

        public RenderSkipFlagDef skipFlag;

        public RotDrawMode rotDrawMode = RotDrawMode.Fresh | RotDrawMode.Rotting | RotDrawMode.Dessicated;

        public bool useRottenColor;

        public DrawData drawData;

        public float baseLayer;

        public RenderNodeSkipFlags skipNodes;

        public Vector3 portraitOffset = Vector3.zero;

        public bool? portraitFlipX;
    }

    public class SpineSkeletonDef : SkeletonDefBase
    {
        public string channel = SkeletonUtil.DefaultChannel;

        public List<ApparelSkinRule> apparelSkins = [];

        public PawnRenderProperties pawnRender = new();

        // 返回去除首尾空白后的默认通道名，为空时回退至默认主通道。
        public string ResolveChannel()
        {
            return string.IsNullOrWhiteSpace(channel) ? SkeletonUtil.DefaultChannel : channel.Trim();
        }

        public List<ApparelSkinRule> ResolveApparelSkins()
        {
            return ResolveApparelSkins(null);
        }

        public List<ApparelSkinRule> ResolveApparelSkins(string variantId)
        {
            SkeletonModelVariant variant = ResolveVariant(variantId);
            if (variant != null && variant.apparelSkins != null) return variant.apparelSkins;

            return apparelSkins;
        }

        public override IEnumerable<string> ConfigErrors()
        {
            foreach (string error in base.ConfigErrors())
            {
                yield return error;
            }

            if (string.IsNullOrWhiteSpace(channel))
            {
                yield return $"{defName}: channel cannot be null or whitespace.";
            }

            if (pawnRender == null)
            {
                yield return $"{defName}: pawnRender cannot be null.";
            }
            else
            {
                if (pawnRender.nodeClass != null &&
                    (pawnRender.nodeClass.IsAbstract ||
                     !typeof(PawnRenderNode_Skeleton).IsAssignableFrom(pawnRender.nodeClass) ||
                     pawnRender.nodeClass.GetConstructor([typeof(Pawn), typeof(PawnRenderNodeProperties), typeof(PawnRenderTree), typeof(CompSkeletonPawn)]) == null))
                {
                    yield return $"{defName}: pawnRender.nodeClass '{pawnRender.nodeClass.FullName}' must be a non-abstract subclass of {nameof(PawnRenderNode_Skeleton)} with a public (Pawn, PawnRenderNodeProperties, PawnRenderTree, {nameof(CompSkeletonPawn)}) constructor.";
                }
                if (!SkeletonTypeResolver.TryValidate<PawnRenderNodeWorker_Skeleton>(pawnRender.workerClass, out string renderWorkerReason))
                {
                    yield return $"{defName}: pawnRender.workerClass '{pawnRender.workerClass.FullName}' {renderWorkerReason}";
                }
                if (!float.IsFinite(pawnRender.baseLayer))
                {
                    yield return $"{defName}: pawnRender.baseLayer must be finite.";
                }
                if (!float.IsFinite(pawnRender.portraitOffset.x) || !float.IsFinite(pawnRender.portraitOffset.y) || !float.IsFinite(pawnRender.portraitOffset.z))
                {
                    yield return $"{defName}: pawnRender.portraitOffset must be finite.";
                }
            }

            foreach (string error in ValidateApparelSkins(defName, "apparelSkins", apparelSkins))
            {
                yield return error;
            }

            if (HasVariants)
            {
                for (int index = 0; index < variants.Count; index++)
                {
                    SkeletonModelVariant variant = variants[index];
                    if (variant == null) continue;

                    string label = variant.id ?? index.ToString();
                    foreach (string error in ValidateApparelSkins(defName, $"variant '{label}' apparelSkins", variant.apparelSkins))
                    {
                        yield return error;
                    }
                }
            }
        }

        static IEnumerable<string> ValidateApparelSkins(string defName, string label, List<ApparelSkinRule> rules)
        {
            if (rules == null) yield break;

            for (int index = 0; index < rules.Count; index++)
            {
                ApparelSkinRule rule = rules[index];
                if (rule == null)
                {
                    yield return $"{defName}: {label}[{index}] cannot be null.";
                    continue;
                }
                if (rule.apparel == null)
                {
                    yield return $"{defName}: {label}[{index}].apparel cannot be null.";
                }
                if (string.IsNullOrWhiteSpace(rule.skin))
                {
                    yield return $"{defName}: {label}[{index}].skin cannot be null or whitespace.";
                }
            }
        }
    }
}
