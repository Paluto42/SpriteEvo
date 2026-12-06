using SpriteEvo.HarmonyPatches;
using SpriteEvo.Rendering;
using SpriteEvo.Runtime;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using Verse;

namespace SpriteEvo
{
    public class PawnRenderNode_Skeleton : PawnRenderNode
    {
        readonly CompSkeletonPawn comp;
        Rot4 facing;
        bool appendedThisPreDraw;

        public PawnRenderNode_Skeleton(Pawn pawn, PawnRenderNodeProperties properties, PawnRenderTree tree, CompSkeletonPawn comp) : base(pawn, properties, tree)
        {
            this.comp = comp;
            Patch_PawnRenderTree.MarkTreeHasSkeletonNode(tree);
            comp?.RegisterRenderNodeIfUnset(this);
        }

        public SkeletonAnimatorBase Animator => comp.Animator;
        public CompSkeletonPawn Comp => comp;
        public SkeletonAnimatorBase PreparedAnimator { get; internal set; }
        public SkeletonMapMeshes PreparedMeshes { get; internal set; }
        public int PreparedMeshRevision { get; internal set; } = -1;
        public SkeletonRenderEffect PreparedEffect { get; internal set; }
        internal RenderNodeSkipFlags LastAppliedTreeSkipFlags { get; set; }

        internal bool ConsumeAppendedFlag()
        {
            if (!appendedThisPreDraw) return false;
            appendedThisPreDraw = false;
            return true;
        }

        public virtual void AppendRequest(PawnDrawParms parms, List<PawnGraphicDrawRequest> requests)
        {
            // ParallelPreDraw 只保留绘制顺序和解析后的实际朝向，不在工作线程操作图形资源。
            appendedThisPreDraw = true;
            facing = Worker is PawnRenderNodeWorker_Skeleton skeletonWorker
                ? skeletonWorker.ResolveDrawFacing(this, parms)
                : parms.facing;
            requests.Add(new PawnGraphicDrawRequest(this));
        }

        public virtual int PrepareRequests(List<PawnGraphicDrawRequest> requests, int start, PawnDrawParms parms)
        {
            if (start < 0 || start >= requests.Count || !ReferenceEquals(requests[start].node, this))
            {
                return start + 1;
            }

            int previous = 1;
            while (start + previous < requests.Count && ReferenceEquals(requests[start + previous].node, this))
            {
                previous++;
            }

            Matrix4x4 matrix = requests[start].preDrawnComputedMatrix;
            if (!parms.Portrait && !parms.Cache && comp != null && !comp.IsDestroyed)
            {
                CompSkeletonPawn.ResolveEffectiveDrawFacing(parms.pawn, parms.facing, false, out Rot4 effectiveFacing, out bool flipHead);
                comp.RecordMapMatrix(matrix, parms.pawn.DrawPos, effectiveFacing, facing, flipHead, parms.posture);
            }

            SkeletonRenderEffect effect = !parms.Portrait && !parms.DrawNow && comp != null
                ? comp.MapEffect
                : SkeletonRenderEffect.None;
            SkeletonAnimatorBase animator = Animator;
            SkeletonFacing targetFacing = SkeletonHostUtil.ToSkeletonFacing(facing);
            bool suppressPoseModifier = parms.Portrait || parms.Cache;
            SkeletonMapMeshes meshes = animator?.PrepareMeshes(targetFacing, 0f, effect, suppressPoseModifier);
            if (start >= requests.Count || !ReferenceEquals(requests[start].node, this))
            {
                PreparedAnimator = null;
                PreparedMeshes = null;
                PreparedMeshRevision = -1;
                PreparedEffect = SkeletonRenderEffect.None;
                return Math.Min(start + 1, requests.Count);
            }

            bool validModel = meshes != null && ReferenceEquals(Animator, animator) && !animator.IsDisposed;
            int actual = validModel ? meshes.Count : 0;
            bool includeOutline = validModel && !parms.Portrait && !parms.Cache && meshes.OutlineCount > 0;
            bool includeDepthMask = validModel && !parms.Portrait && !parms.Cache && meshes.DepthMaskCount > 0;
            int totalActual = actual + (includeOutline ? meshes.OutlineCount : 0) + (includeDepthMask ? meshes.DepthMaskCount : 0);
            PreparedAnimator = actual > 0 ? animator : null;
            PreparedMeshes = actual > 0 ? meshes : null;
            PreparedMeshRevision = actual > 0 ? meshes.UploadRevision : -1;
            PreparedEffect = actual > 0 ? effect : SkeletonRenderEffect.None;
            // 全部槽位不可见或实例在回调中失效时保留一个空请求，使后续帧可安全恢复而不越界。
            int required = Math.Max(1, totalActual);
            if (required < previous)
            {
                requests.RemoveRange(start + required, previous - required);
            }
            else if (required > previous)
            {
                int tailStart = start + previous;
                int tailCount = requests.Count - tailStart;
                CollectionsMarshal.SetCount(requests, requests.Count + required - previous);
                Span<PawnGraphicDrawRequest> entries = CollectionsMarshal.AsSpan(requests);
                entries.Slice(tailStart, tailCount).CopyTo(entries[(start + required)..]);
            }

            if (totalActual == 0)
            {
                requests[start] = new PawnGraphicDrawRequest(this, null, null)
                {
                    preDrawnComputedMatrix = matrix
                };
                return start + 1;
            }

            int writeIndex = start;
            if (includeOutline)
            {
                for (int index = 0; index < actual; index++)
                {
                    Material outlineMat = meshes.GetOutlineMaterial(index);
                    if (outlineMat == null) continue;

                    requests[writeIndex++] = new PawnGraphicDrawRequest(this, meshes.GetMesh(index), outlineMat)
                    {
                        preDrawnComputedMatrix = matrix
                    };
                }
            }
            for (int index = 0; index < actual; index++)
            {
                requests[writeIndex++] = new PawnGraphicDrawRequest(this, meshes.GetMesh(index), meshes.GetMaterial(index))
                {
                    preDrawnComputedMatrix = matrix
                };
            }
            if (includeDepthMask)
            {
                for (int index = 0; index < actual; index++)
                {
                    Material depthMask = meshes.GetDepthMaskMaterial(index);
                    if (depthMask == null) continue;

                    requests[writeIndex++] = new PawnGraphicDrawRequest(this, meshes.GetMesh(index), depthMask)
                    {
                        preDrawnComputedMatrix = matrix
                    };
                }
            }
            if (writeIndex < start + required)
            {
                if (writeIndex == start)
                {
                    requests[start] = new PawnGraphicDrawRequest(this, null, null)
                    {
                        preDrawnComputedMatrix = matrix
                    };
                    writeIndex = start + 1;
                }
                if (writeIndex < start + required)
                {
                    requests.RemoveRange(writeIndex, start + required - writeIndex);
                }
            }
            return writeIndex;
        }
    }
}
