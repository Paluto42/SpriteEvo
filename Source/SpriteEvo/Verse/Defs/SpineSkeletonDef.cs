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
        // 跳过全部原版角色渲染节点及携带原版部位标记/继承原版部位类的第三方节点（保留状态覆盖层与无关第三方节点）；请勿在局部通道上设置。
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

    /// <summary>按单个床铺朝向覆写卧床时的角度、偏移、朝向与水平翻转。</summary>
    public class BedDrawTransform
    {
        public float? angle;

        public Vector3? offset;

        public Rot4? facing;

        public bool? flipX;

        public bool? ignoreRotation;
    }

    /// <summary>按床铺四向朝向（north/east/south/west，对应床自身 Rotation）覆写卧床绘制参数。</summary>
    public class BedDrawOverrides
    {
        public BedDrawTransform north;

        public BedDrawTransform east;

        public BedDrawTransform south;

        public BedDrawTransform west;

        public bool HasAny => north != null || east != null || south != null || west != null;

        public BedDrawTransform Resolve(Rot4 bedRotation)
        {
            return bedRotation.AsInt switch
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

        public Vector3 bedOffset = Vector3.zero;

        // 留空保持原版 LayingFacing；填写 South/East/West 时卧床固定朝向并屏蔽 KeepHorizontal 记忆。
        public Rot4? bedFacing;

        // 留空继承 meshRender.ignoreBodyRotation；设为 true 卧床保持竖直，设为 false 跟随床朝向旋转。
        public bool? ignoreBedRotation;

        // 卧床时附加的旋转角度（度，绕 Y 轴顺时针）；横躺睡姿的骨骼可设为 90 或 -90 沿床铺纵向对齐。
        public float bedAngle;

        // 留空按默认朝向规则计算；填写 true/false 时卧床强制水平翻转。
        public bool? bedFlipX;

        // 可选按床铺朝向（Building_Bed.Rotation）细化卧床角度、偏移与翻转。
        public BedDrawOverrides bedDraw;

        // 设为 true 时在盖被床（bed_showSleeperBody 为 false）隐藏整身骨骼并放行原版露出头部。
        public bool hideInCoveredBed;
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
                if (!float.IsFinite(pawnRender.bedOffset.x) || !float.IsFinite(pawnRender.bedOffset.y) || !float.IsFinite(pawnRender.bedOffset.z))
                {
                    yield return $"{defName}: pawnRender.bedOffset must be finite.";
                }
                if (pawnRender.bedFacing.HasValue && !pawnRender.bedFacing.Value.IsValid)
                {
                    yield return $"{defName}: pawnRender.bedFacing '{pawnRender.bedFacing.Value}' is invalid.";
                }
                if (!float.IsFinite(pawnRender.bedAngle))
                {
                    yield return $"{defName}: pawnRender.bedAngle must be finite.";
                }
                if (pawnRender.bedDraw != null)
                {
                    foreach (string error in ValidateBedDraw(defName, "north", pawnRender.bedDraw.north))
                    {
                        yield return error;
                    }
                    foreach (string error in ValidateBedDraw(defName, "east", pawnRender.bedDraw.east))
                    {
                        yield return error;
                    }
                    foreach (string error in ValidateBedDraw(defName, "south", pawnRender.bedDraw.south))
                    {
                        yield return error;
                    }
                    foreach (string error in ValidateBedDraw(defName, "west", pawnRender.bedDraw.west))
                    {
                        yield return error;
                    }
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

        static IEnumerable<string> ValidateBedDraw(string defName, string direction, BedDrawTransform transform)
        {
            if (transform == null) yield break;

            if (transform.angle.HasValue && !float.IsFinite(transform.angle.Value))
            {
                yield return $"{defName}: pawnRender.bedDraw.{direction}.angle must be finite.";
            }
            if (transform.offset.HasValue)
            {
                Vector3 offset = transform.offset.Value;
                if (!float.IsFinite(offset.x) || !float.IsFinite(offset.y) || !float.IsFinite(offset.z))
                {
                    yield return $"{defName}: pawnRender.bedDraw.{direction}.offset must be finite.";
                }
            }
            if (transform.facing.HasValue && !transform.facing.Value.IsValid)
            {
                yield return $"{defName}: pawnRender.bedDraw.{direction}.facing '{transform.facing.Value}' is invalid.";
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
