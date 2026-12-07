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
            if (node is not PawnRenderNode_Skeleton spine || spine.Animator == null) return false;
            if (IsInBed(parms) && !ShouldDrawInBed(spine, parms)) return false;

            return base.CanDrawNow(node, parms);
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
            if (node is PawnRenderNode_Skeleton spine)
            {
                Rot4 drawFacing = ResolveDrawFacing(spine, parms);
                Vector3 resolvedOffset = ResolveDrawOffset(spine, parms, drawFacing);
                Vector3 extraOffset = ShouldIgnoreBodyRotation(spine, parms)
                    ? GetInverseRootRotation(parms) * resolvedOffset
                    : resolvedOffset;
                offset += extraOffset;
            }
            return offset;
        }

        public override Quaternion RotationFor(PawnRenderNode node, PawnDrawParms parms)
        {
            if (node is not PawnRenderNode_Skeleton spine) return base.RotationFor(node, parms);

            Quaternion localRotation = base.RotationFor(node, parms);
            float extraAngle = ResolveDrawAngle(spine, parms);
            Quaternion extraRotation = Mathf.Abs(extraAngle) > 0.0001f
                ? Quaternion.AngleAxis(extraAngle, Vector3.up)
                : Quaternion.identity;

            if (ShouldIgnoreBodyRotation(spine, parms))
            {
                return GetInverseRootRotation(parms) * localRotation * extraRotation;
            }
            return localRotation * extraRotation;
        }

        public override Vector3 ScaleFor(PawnRenderNode node, PawnDrawParms parms)
        {
            Vector3 scale = base.ScaleFor(node, parms);
            if (node is PawnRenderNode_Skeleton spine)
            {
                Rot4 drawFacing = ResolveDrawFacing(spine, parms);
                if (node.Props is PawnRenderNodeProperties_Skeleton properties &&
                    !properties.hasDrawScaleOverride &&
                    properties.facingDraw != null &&
                    properties.facingDraw.TryResolveDrawSize(drawFacing, out Vector2 facingSize))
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
                if (ResolveFlipX(spine, parms, drawFacing))
                {
                    scale.x *= -1f;
                }
            }
            return scale;
        }

        public override void PostDraw(PawnRenderNode node, PawnDrawParms parms, Mesh mesh, Matrix4x4 matrix)
        {
            if (node is not PawnRenderNode_Skeleton spine) return;

            // 兼容外部覆写了旧版 PrepareRequests 的子类（已将多段展开到请求表，mesh != null）。
            if (mesh != null)
            {
                if (parms.DrawNow)
                {
                    PawnDrawCommitScope.PopMaterialColor(parms.pawn, spine);
                }
                return;
            }

            if (spine.UsesLegacyPrepareRequests) return;

            DrawSkeletonSegments(spine, parms, matrix);
        }

        void DrawSkeletonSegments(PawnRenderNode_Skeleton spine, PawnDrawParms parms, Matrix4x4 matrix)
        {
            DeepProfiler.Start("SpriteEvo.PawnRenderTree.Prepare");
            int savedColorStack = PawnDrawCommitScope.Begin(parms.pawn);
            try
            {
                CompSkeletonPawn comp = spine.Comp;
                Rot4 drawFacing = spine.ResolvedFacing;
                // 先记录本帧原版矩阵再准备网格，确保姿势回调（如瞄准解算）反查世界矩阵时命中最新值。
                if (!parms.Portrait && !parms.Cache && comp != null && !comp.IsDestroyed)
                {
                    CompSkeletonPawn.ResolveEffectiveDrawFacing(parms.pawn, parms.facing, false, out Rot4 effectiveFacing, out bool flipHead);
                    comp.RecordMapMatrix(matrix, parms.pawn.DrawPos, effectiveFacing, drawFacing, flipHead, parms.posture);
                }

                SkeletonRenderEffect effect = !parms.Portrait && !parms.DrawNow && comp != null
                    ? comp.MapEffect
                    : SkeletonRenderEffect.None;
                SkeletonAnimatorBase animator = spine.Animator;
                SkeletonFacing targetFacing = SkeletonHostUtil.ToSkeletonFacing(drawFacing);
                bool suppressPoseModifier = parms.Portrait || parms.Cache;
                SkeletonMapMeshes meshes = animator?.PrepareMapMeshes(targetFacing, effect, suppressPoseModifier, comp?.AimTargets, in matrix);

                bool validModel = meshes != null && ReferenceEquals(spine.Animator, animator) && !animator.IsDisposed && meshes.Count > 0;
                if (!validModel)
                {
                    spine.ClearPreparedDrawState();
                    return;
                }

                int actual = meshes.Count;
                int expectedRevision = meshes.UploadRevision;
                bool includeOutline = !parms.Portrait && !parms.Cache && meshes.OutlineCount > 0;
                bool includeDepthMask = !parms.Portrait && !parms.Cache && meshes.DepthMaskCount > 0;
                spine.SetPreparedDrawState(animator, meshes, effect);

                if (includeOutline)
                {
                    for (int index = 0; index < actual; index++)
                    {
                        Material outlineMat = meshes.GetOutlineMaterial(index);
                        if (outlineMat == null) continue;
                        if (!IsPreparedStateStillValid(spine, animator, meshes, expectedRevision)) return;

                        SubmitSegment(spine, meshes.GetOutlineMesh(index), outlineMat, parms, matrix);
                    }
                }

                for (int index = 0; index < actual; index++)
                {
                    if (!IsPreparedStateStillValid(spine, animator, meshes, expectedRevision)) return;

                    SubmitSegment(spine, meshes.GetMesh(index), meshes.GetMaterial(index), parms, matrix);
                }

                if (includeDepthMask)
                {
                    for (int index = 0; index < actual; index++)
                    {
                        Material depthMask = meshes.GetDepthMaskMaterial(index);
                        if (depthMask == null) continue;
                        if (!IsPreparedStateStillValid(spine, animator, meshes, expectedRevision)) return;

                        SubmitSegment(spine, meshes.GetMesh(index), depthMask, parms, matrix);
                    }
                }
            }
            finally
            {
                PawnDrawCommitScope.End(parms.pawn, savedColorStack);
                DeepProfiler.End();
            }
        }

        void SubmitSegment(PawnRenderNode_Skeleton spine, Mesh segMesh, Material segMat, PawnDrawParms parms, Matrix4x4 matrix)
        {
            if (segMesh == null || segMat == null) return;

            PreDraw(spine, segMat, parms);
            if (parms.DrawNow)
            {
                try
                {
                    GenDraw.DrawMeshNowOrLater(segMesh, matrix, segMat, true, null);
                }
                finally
                {
                    PawnDrawCommitScope.PopMaterialColor(parms.pawn, spine);
                }
                return;
            }

            MaterialPropertyBlock block = GetMaterialPropertyBlock(spine, segMat, parms);
            List<PawnRenderSubWorker> subWorkers = spine.Props?.SubWorkers;
            if (subWorkers != null)
            {
                for (int index = 0; index < subWorkers.Count; index++)
                {
                    subWorkers[index].EditMaterialPropertyBlock(spine, segMat, parms, ref block);
                }
            }
            GenDraw.DrawMeshNowOrLater(segMesh, matrix, segMat, false, block);
            block.Clear();
        }

        static bool IsPreparedStateStillValid(
            PawnRenderNode_Skeleton spine,
            SkeletonAnimatorBase animator,
            SkeletonMapMeshes meshes,
            int expectedRevision)
        {
            return ReferenceEquals(spine.Animator, animator) &&
                !animator.IsDisposed &&
                meshes.UploadRevision == expectedRevision &&
                meshes.MatchesCurrentGeometry();
        }

        // 解析角色卧床时是否绘制骨骼；返回 false 时由 SpriteEvo 自动放行原版节点（如盖被床露出原版头）。
        protected virtual bool ShouldDrawInBed(PawnRenderNode_Skeleton node, PawnDrawParms parms)
        {
            if (node.Props is not PawnRenderNodeProperties_Skeleton properties || !properties.hideInCoveredBed) return true;

            bool showBody = parms.pawn?.mindState?.duty?.def?.drawBodyOverride
                ?? parms.bed?.def?.building?.bed_showSleeperBody
                ?? true;
            return showBody;
        }

        // 解析最终绘制与动画朝向（可由工作线程 ParallelPreDraw 调用，实现须无状态且只读）
        // 可重载以按床朝向或睡姿自定义朝向。
        public virtual Rot4 ResolveDrawFacing(PawnRenderNode_Skeleton node, PawnDrawParms parms)
        {
            if (IsInBed(parms) && node.Props is PawnRenderNodeProperties_Skeleton properties)
            {
                BedDrawTransform bedOverride = ResolveBedDraw(properties, parms);
                if (bedOverride?.facing is { IsValid: true } overrideFacing) return overrideFacing;
                if (properties.bedFacing is { IsValid: true } bedFacing) return bedFacing;
            }
            return parms.facing;
        }

        // 解析本次绘制是否忽略宿主身体旋转（如卧床/倒地角度）；
        // 支持按床铺与四向床铺朝向单独重载。
        protected virtual bool ShouldIgnoreBodyRotation(PawnRenderNode_Skeleton node, PawnDrawParms parms)
        {
            if (node.Props is not PawnRenderNodeProperties_Skeleton properties) return false;

            if (IsInBed(parms))
            {
                BedDrawTransform bedOverride = ResolveBedDraw(properties, parms);
                if (bedOverride?.ignoreRotation.HasValue == true) return bedOverride.ignoreRotation.Value;
                if (properties.ignoreBedRotation.HasValue) return properties.ignoreBedRotation.Value;
            }
            return properties.ignoreBodyRotation;
        }

        // 解析本次绘制附加的骨骼旋转角度（度，绕 Y 轴顺时针）；
        // 卧床时优先读取 bedDraw 对应床向覆写，其次回退 bedAngle；子类可重载以按睡姿或当前动画自定义旋转角。
        protected virtual float ResolveDrawAngle(PawnRenderNode_Skeleton node, PawnDrawParms parms)
        {
            if (!IsInBed(parms) || node.Props is not PawnRenderNodeProperties_Skeleton properties) return 0f;

            BedDrawTransform bedOverride = ResolveBedDraw(properties, parms);
            return bedOverride?.angle ?? properties.bedAngle;
        }

        // 解析本次绘制附加的骨骼偏移（含朝向覆写、肖像偏移与床铺偏移）。
        protected virtual Vector3 ResolveDrawOffset(PawnRenderNode_Skeleton node, PawnDrawParms parms, Rot4 drawFacing)
        {
            if (node.Props is not PawnRenderNodeProperties_Skeleton properties) return Vector3.zero;

            Vector3 resolvedOffset = !properties.hasDrawOffsetOverride && properties.facingDraw != null
                ? properties.facingDraw.ResolveOffset(drawFacing, properties.drawOffset)
                : properties.drawOffset;
            if (parms.Portrait && properties.portraitOffset != Vector3.zero)
            {
                resolvedOffset += properties.portraitOffset;
            }
            else if (IsInBed(parms))
            {
                BedDrawTransform bedOverride = ResolveBedDraw(properties, parms);
                Vector3 effectiveBedOffset = bedOverride?.offset ?? properties.bedOffset;
                if (effectiveBedOffset != Vector3.zero)
                {
                    resolvedOffset += effectiveBedOffset;
                }
            }
            return resolvedOffset;
        }

        // 解析本次绘制是否水平镜像
        // 可重载以按床朝向或睡姿锁定左右翻转。
        protected virtual bool ResolveFlipX(PawnRenderNode_Skeleton node, PawnDrawParms parms, Rot4 drawFacing)
        {
            bool flipX;
            PawnRenderNodeProperties_Skeleton properties = node.Props as PawnRenderNodeProperties_Skeleton;
            if (parms.Portrait && properties != null && properties.portraitFlipX.HasValue)
            {
                flipX = properties.portraitFlipX.Value;
            }
            else if (IsInBed(parms) && properties != null)
            {
                BedDrawTransform bedOverride = ResolveBedDraw(properties, parms);
                if ((bedOverride?.flipX ?? properties.bedFlipX) is bool forcedBedFlip)
                {
                    flipX = forcedBedFlip;
                }
                else
                {
                    // 卧床且指定了固定床位朝向时，直接按解析后的朝向计算翻转，避免沿用入床前的行走朝向记忆。
                    bool hasFixedBedFacing = bedOverride?.facing is { IsValid: true } || properties.bedFacing is { IsValid: true };
                    flipX = node.Comp.GetEffectiveFlipX(properties.flipMode, drawFacing, !hasFixedBedFacing);
                }
            }
            else if (properties != null)
            {
                flipX = node.Comp.GetEffectiveFlipX(properties.flipMode, drawFacing, !parms.Portrait);
            }
            else
            {
                flipX = node.Comp.GetEffectiveFlipX(drawFacing, !parms.Portrait);
            }
            if (parms.flipHead && node.Props?.parentTagDef == PawnRenderNodeTagDefOf.Head)
            {
                flipX = !flipX;
            }
            return flipX;
        }

        internal bool ResolveFlipXForAnchor(PawnRenderNode_Skeleton node, PawnDrawParms parms, Rot4 drawFacing)
        {
            return ResolveFlipX(node, parms, drawFacing);
        }

        static BedDrawTransform ResolveBedDraw(PawnRenderNodeProperties_Skeleton properties, PawnDrawParms parms)
        {
            if (properties?.bedDraw == null || parms.bed == null) return null;
            return properties.bedDraw.Resolve(parms.bed.Rotation);
        }

        internal static bool IsInBed(PawnDrawParms parms)
        {
            return !parms.Portrait && parms.bed != null && parms.posture.InBed();
        }

        // 供 worldMotion 与绘制路径复用同一套朝向、翻转、忽略旋转和附加角度解析。
        internal void ResolveWorldMotionTransform(
            PawnRenderNode_Skeleton node,
            PawnDrawParms parms,
            Rot4 drawFacing,
            out bool flipX,
            out bool ignoreRotation,
            out float drawAngle)
        {
            flipX = ResolveFlipX(node, parms, drawFacing);
            ignoreRotation = ShouldIgnoreBodyRotation(node, parms);
            drawAngle = ResolveDrawAngle(node, parms);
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
