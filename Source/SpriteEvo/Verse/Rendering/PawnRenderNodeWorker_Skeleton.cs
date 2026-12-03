using RimWorld;
using SpriteEvo.Rendering;
using SpriteEvo.Runtime;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace SpriteEvo
{
    public class PawnRenderNodeWorker_Skeleton : PawnRenderNodeWorker
    {
        public override bool CanDrawNow(PawnRenderNode node, PawnDrawParms parms)
        {
            return node is PawnRenderNode_Skeleton spine && spine.Animator != null && base.CanDrawNow(node, parms);
        }

        public override void AppendDrawRequests(PawnRenderNode node, PawnDrawParms parms, List<PawnGraphicDrawRequest> requests)
        {
            ((PawnRenderNode_Skeleton)node).AppendRequest(parms, requests);
        }

        public override void PreDraw(PawnRenderNode node, Material material, PawnDrawParms parms)
        {
            base.PreDraw(node, material, parms);
            if (!parms.DrawNow || parms.pawn == null || node is not PawnRenderNode_Skeleton spine || material == null)
            {
                return;
            }

            SkeletonAnimatorBase currentAnimator = spine.Animator;
            if (currentAnimator == null || currentAnimator.IsDisposed) return;

            Color baseMaterialColor = PawnDrawCommitScope.GetMaterialBaseColor(material);
            PawnDrawCommitScope.PushMaterialColor(
                parms.pawn,
                spine,
                material,
                ApplyMaterialTint(GetTintColor(spine, parms), currentAnimator, material, baseMaterialColor, parms));
        }

        public override MaterialPropertyBlock GetMaterialPropertyBlock(PawnRenderNode node, Material material, PawnDrawParms parms)
        {
            PawnRenderNode_Skeleton spine = (PawnRenderNode_Skeleton)node;
            MaterialPropertyBlock block = node.MatPropBlock;
            SkeletonAnimatorBase currentAnimator = spine.Animator;
            if (parms.DrawNow || currentAnimator == null || currentAnimator.IsDisposed || material == null)
            {
                return block;
            }

            SkeletonMapMeshes meshes = spine.PreparedMeshes;
            if (meshes == null || !meshes.TryGetCachedMaterialInfo(material, out Color baseMaterialColor, out bool isDepthMask, out bool isOutline))
            {
                baseMaterialColor = material.color;
                isDepthMask = meshes != null && meshes.IsDepthMaskMaterial(material);
                isOutline = false;
            }

            Color tint = GetTintColor(spine, parms);
            Color color = isOutline || isDepthMask
                ? SkeletonColorMath.Multiply(in tint, in baseMaterialColor)
                : ApplyMaterialTint(tint, currentAnimator, material, baseMaterialColor, parms);
            block.Clear();
            block.SetColor(ShaderPropertyIDs.Color, color);

            SkeletonRenderEffect effect = spine.PreparedEffect;
            if (!parms.Portrait && effect.Enabled)
            {
                if (isDepthMask)
                {
                    SkeletonHostUtil.ApplyDepthMaskEffectProperties(block, material, in effect);
                }
                else
                {
                    SkeletonHostUtil.ApplyMapEffectProperties(block, material, in effect);
                }
            }

            return block;
        }

        public override Vector3 OffsetFor(PawnRenderNode node, PawnDrawParms parms, out Vector3 pivot)
        {
            Vector3 offset = base.OffsetFor(node, parms, out pivot);
            if (node.Props is PawnRenderNodeProperties_Skeleton properties)
            {
                Vector3 resolvedOffset = !properties.hasDrawOffsetOverride && properties.facingDraw != null
                    ? properties.facingDraw.ResolveOffset(parms.facing, properties.drawOffset)
                    : properties.drawOffset;
                if (parms.Portrait && properties.portraitOffset != Vector3.zero)
                {
                    resolvedOffset += properties.portraitOffset;
                }
                Vector3 extraOffset = properties.ignoreBodyRotation
                    ? GetInverseRootRotation(parms) * resolvedOffset
                    : resolvedOffset;
                offset += extraOffset;
            }
            return offset;
        }

        public override Quaternion RotationFor(PawnRenderNode node, PawnDrawParms parms)
        {
            if (node.Props is PawnRenderNodeProperties_Skeleton properties && properties.ignoreBodyRotation)
            {
                return GetInverseRootRotation(parms);
            }
            return base.RotationFor(node, parms);
        }

        public override Vector3 ScaleFor(PawnRenderNode node, PawnDrawParms parms)
        {
            Vector3 scale = base.ScaleFor(node, parms);
            if (node.Props is PawnRenderNodeProperties_Skeleton properties &&
                !properties.hasDrawScaleOverride &&
                properties.facingDraw != null &&
                properties.facingDraw.TryResolveDrawSize(parms.facing, out Vector2 facingSize))
            {
                if (properties.drawSize.x > 0.0001f)
                {
                    scale.x *= facingSize.x / properties.drawSize.x;
                }
                if (properties.drawSize.y > 0.0001f)
                {
                    scale.z *= facingSize.y / properties.drawSize.y;
                }
            }
            if (node is PawnRenderNode_Skeleton spine)
            {
                // 肖像绘制遵循原版固定正面语义，不继承地图 KeepHorizontal 的最后东西朝向记忆。
                bool flipX;
                if (parms.Portrait && node.Props is PawnRenderNodeProperties_Skeleton portraitProps && portraitProps.portraitFlipX.HasValue)
                {
                    flipX = portraitProps.portraitFlipX.Value;
                }
                else
                {
                    flipX = spine.Comp.GetEffectiveFlipX(parms.facing, !parms.Portrait);
                }
                if (parms.flipHead && node.Props?.parentTagDef == PawnRenderNodeTagDefOf.Head)
                {
                    flipX = !flipX;
                }
                if (flipX)
                {
                    scale.x *= -1f;
                }
            }
            return scale;
        }

        public override void PostDraw(PawnRenderNode node, PawnDrawParms parms, Mesh mesh, Matrix4x4 matrix)
        {
            if (parms.DrawNow && node is PawnRenderNode_Skeleton spine)
            {
                PawnDrawCommitScope.PopMaterialColor(parms.pawn, spine);
            }
        }

        protected virtual Color GetTintColor(PawnRenderNode_Skeleton node, PawnDrawParms parms)
        {
            if (parms.Statue && parms.statueColor.HasValue)
            {
                return parms.statueColor.Value;
            }

            Color tint = parms.tint * node.Comp.Color;
            if (parms.rotDrawMode == RotDrawMode.Rotting && node.Props != null && node.Props.useRottenColor)
            {
                tint = PawnRenderUtility.GetRottenColor(tint);
            }
            return tint;
        }

        static Color ApplyMaterialTint(
            Color tint,
            SkeletonAnimatorBase currentAnimator,
            Material material,
            Color baseMaterialColor,
            PawnDrawParms parms)
        {
            if (currentAnimator.IsPremultiplied(material))
            {
                tint = SkeletonColorMath.Premultiply(in tint);
            }
            if (!parms.Statue || !parms.statueColor.HasValue)
            {
                tint = SkeletonColorMath.Multiply(in tint, in baseMaterialColor);
            }

            return tint;
        }

        static Quaternion GetInverseRootRotation(PawnDrawParms parms)
        {
            if (parms.matrix.GetColumn(2).sqrMagnitude <= 0.0001f) return Quaternion.identity;

            return Quaternion.Inverse(parms.matrix.rotation);
        }
    }
}
