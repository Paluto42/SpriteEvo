using HarmonyLib;
using RimWorld;
using SpriteEvo.Runtime;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;
using Verse;

namespace SpriteEvo.HarmonyPatches
{
    [HarmonyPatch(typeof(PawnRenderTree))]
    internal static class Patch_PawnRenderTree
    {
        static readonly Assembly vanillaAssembly = typeof(Pawn).Assembly;
        static readonly ConditionalWeakTable<PawnRenderTree, object> skeletonTrees = new();
        static readonly object skeletonTreeMarker = new();
        static volatile bool hasAnySkeletonTree;

        internal static void MarkTreeHasSkeletonNode(PawnRenderTree tree)
        {
            if (tree == null) return;
            skeletonTrees.AddOrUpdate(tree, skeletonTreeMarker);
            hasAnySkeletonTree = true;
        }

        [HarmonyPatch(nameof(PawnRenderTree.Draw), [typeof(PawnDrawParms)])]
        [HarmonyPrefix]
        static void Prefix_Draw(PawnRenderTree __instance, PawnDrawParms parms, List<PawnGraphicDrawRequest> ___drawRequests, out int __state)
        {
            __state = -1;
            if (!hasAnySkeletonTree || !skeletonTrees.TryGetValue(__instance, out _)) return;
            int index = 0;
            while (index < ___drawRequests.Count && ___drawRequests[index].node is not PawnRenderNode_Skeleton)
            {
                index++;
            }
            if (index == ___drawRequests.Count) return;

            DeepProfiler.Start("SpriteEvo.PawnRenderTree.Prepare");
            try
            {
                __state = PawnDrawCommitScope.Begin(__instance.pawn);
                while (index < ___drawRequests.Count)
                {
                    if (___drawRequests[index].node is PawnRenderNode_Skeleton spine)
                    {
                        index = spine.PrepareRequests(___drawRequests, index, parms);
                    }
                    else
                    {
                        index++;
                    }
                }

                // 若 B 通道在 PrepareGeometry 回调中修改/清除了先前已写入的 A 通道，提交阶段按节点 O(1) 比对动画器与版本并清理失效请求。
                for (int requestIndex = 0; requestIndex < ___drawRequests.Count; requestIndex++)
                {
                    PawnGraphicDrawRequest request = ___drawRequests[requestIndex];
                    if (request.node is not PawnRenderNode_Skeleton spineNode) continue;

                    if (request.mesh == null && request.material == null) continue;

                    SkeletonAnimatorBase currentAnimator = spineNode.Animator;
                    if (currentAnimator == null ||
                        currentAnimator.IsDisposed ||
                        !ReferenceEquals(currentAnimator, spineNode.PreparedAnimator) ||
                        spineNode.PreparedMeshes == null ||
                        spineNode.PreparedMeshes.UploadRevision != spineNode.PreparedMeshRevision ||
                        !spineNode.PreparedMeshes.MatchesCurrentGeometry())
                    {
                        ___drawRequests[requestIndex] = new PawnGraphicDrawRequest(spineNode, null, null)
                        {
                            preDrawnComputedMatrix = request.preDrawnComputedMatrix
                        };
                    }
                }
            }
            finally
            {
                DeepProfiler.End();
            }
        }

        [HarmonyPatch(nameof(PawnRenderTree.Draw), [typeof(PawnDrawParms)])]
        [HarmonyFinalizer]
        static void Finalizer_Draw(PawnRenderTree __instance, int __state)
        {
            if (__state >= 0)
            {
                PawnDrawCommitScope.End(__instance.pawn, __state);
            }
        }

        [HarmonyPatch(nameof(PawnRenderTree.ParallelPreDraw), [typeof(PawnDrawParms)])]
        [HarmonyPostfix]
        static void Postfix_ParallelPreDraw(PawnRenderTree __instance, List<PawnGraphicDrawRequest> ___drawRequests, PawnDrawParms parms)
        {
            if (!hasAnySkeletonTree || __instance.rootNode == null || ___drawRequests.Count == 0 || !skeletonTrees.TryGetValue(__instance, out _)) return;

            RenderNodeSkipFlags flags = CollectSkipFlags(___drawRequests, parms, out bool hasSkeletonNode, out bool rebuilt, out RenderNodeSkipFlags previousFlags);
            if (!hasSkeletonNode) return;

            if (!rebuilt)
            {
                if (flags == previousFlags) return;

                // 若当前跳过标记比缓存时更宽松，原版未触发重建则先前被移除的节点不会回来，此处主动重建请求并刷新矩阵/材质。
                if ((previousFlags & ~flags) != 0)
                {
                    RebuildDrawRequests(__instance, ___drawRequests, parms);
                    return;
                }
            }

            if (flags != RenderNodeSkipFlags.None)
            {
                FilterDrawRequests(___drawRequests, flags);
            }
            StoreAppliedSkipFlags(___drawRequests, flags);
        }

        static RenderNodeSkipFlags CollectSkipFlags(
            List<PawnGraphicDrawRequest> drawRequests,
            PawnDrawParms parms,
            out bool hasSkeletonNode,
            out bool rebuilt,
            out RenderNodeSkipFlags previousFlags)
        {
            RenderNodeSkipFlags flags = RenderNodeSkipFlags.None;
            hasSkeletonNode = false;
            rebuilt = false;
            previousFlags = RenderNodeSkipFlags.None;
            PawnRenderNode_Skeleton lastNode = null;
            for (int index = 0; index < drawRequests.Count; index++)
            {
                if (drawRequests[index].node is not PawnRenderNode_Skeleton node || ReferenceEquals(node, lastNode)) continue;

                lastNode = node;
                if (!hasSkeletonNode)
                {
                    hasSkeletonNode = true;
                    previousFlags = node.LastAppliedTreeSkipFlags;
                }
                if (node.ConsumeAppendedFlag())
                {
                    rebuilt = true;
                }
                if (node.Comp != null)
                {
                    flags |= node.Comp.ResolveSkipNodes(parms);
                }
            }

            return flags;
        }

        static void FilterDrawRequests(List<PawnGraphicDrawRequest> drawRequests, RenderNodeSkipFlags flags)
        {
            bool hideAllVanilla = (flags & RenderNodeSkipFlags.AllVanilla) != 0;
            for (int index = drawRequests.Count - 1; index >= 0; index--)
            {
                PawnRenderNode node = drawRequests[index].node;
                if (node is null or PawnRenderNode_Skeleton) continue;

                if (hideAllVanilla)
                {
                    if (ShouldSkipForAllVanilla(node))
                    {
                        drawRequests.RemoveAt(index);
                    }
                    continue;
                }

                if (ShouldSkipNode(node, flags))
                {
                    drawRequests.RemoveAt(index);
                }
            }
        }

        static void StoreAppliedSkipFlags(List<PawnGraphicDrawRequest> drawRequests, RenderNodeSkipFlags flags)
        {
            PawnRenderNode_Skeleton lastNode = null;
            for (int index = 0; index < drawRequests.Count; index++)
            {
                if (drawRequests[index].node is not PawnRenderNode_Skeleton node || ReferenceEquals(node, lastNode)) continue;

                lastNode = node;
                node.LastAppliedTreeSkipFlags = flags;
            }
        }

        static void RebuildDrawRequests(PawnRenderTree tree, List<PawnGraphicDrawRequest> drawRequests, PawnDrawParms parms)
        {
            drawRequests.Clear();
            tree.rootNode.AppendRequests(parms, drawRequests);
            RenderNodeSkipFlags flags = CollectSkipFlags(drawRequests, parms, out _, out _, out _);
            if (flags != RenderNodeSkipFlags.None)
            {
                FilterDrawRequests(drawRequests, flags);
            }
            StoreAppliedSkipFlags(drawRequests, flags);

            for (int index = 0; index < drawRequests.Count; index++)
            {
                PawnGraphicDrawRequest request = drawRequests[index];
                if (!tree.TryGetMatrix(request.node, parms, out Matrix4x4 matrix))
                {
                    break;
                }
                if (request.node.CheckMaterialEveryDrawRequest)
                {
                    request.material = request.node.Worker.GetFinalizedMaterial(request.node, parms);
                }
                request.preDrawnComputedMatrix = matrix;
                drawRequests[index] = request;
            }
        }

        public static bool ShouldSkipForAllVanilla(PawnRenderNode node)
        {
            if (node.Worker is PawnRenderNodeWorker_OverlayStatus) return false;
            if (IsVanillaNode(node)) return true;

            // 仅隐藏携带原版身体/头部 skipFlag 或继承原版部位节点类的第三方部位节点；
            // 保留使用自定义 skipFlag 或直接继承 PawnRenderNode 的第三方 HUD/附件节点。
            if (IsVanillaBodyPartSkipFlag(node.Props?.skipFlag)) return true;

            return node is PawnRenderNode_Body
                || node is PawnRenderNode_Head
                || node is PawnRenderNode_Hair
                || node is PawnRenderNode_Apparel
                || node is PawnRenderNode_Beard
                || node is PawnRenderNode_Stump
                || node is PawnRenderNode_Swaddle
                || node is PawnRenderNode_Tattoo_Body
                || node is PawnRenderNode_Tattoo_Head
                || node is PawnRenderNode_AnimalPart
                || node is PawnRenderNode_AttachmentHead
                || node.Worker is PawnRenderNodeWorker_Carried;
        }

        static bool IsVanillaBodyPartSkipFlag(RenderSkipFlagDef skipFlag)
        {
            if (skipFlag == null || skipFlag == RenderSkipFlagDefOf.None) return false;

            return skipFlag == RenderSkipFlagDefOf.Hair
                || skipFlag == RenderSkipFlagDefOf.Head
                || skipFlag == RenderSkipFlagDefOf.Beard
                || skipFlag == RenderSkipFlagDefOf.Eyes
                || (RenderSkipFlagDefOf.Tattoos != null && skipFlag == RenderSkipFlagDefOf.Tattoos);
        }

        public static bool IsVanillaNode(PawnRenderNode node)
        {
            if (node.GetType().Assembly != vanillaAssembly) return false;

            if (node.Worker != null && node.Worker.GetType().Assembly != vanillaAssembly) return false;

            PawnRenderNodeProperties properties = node.Props;
            if (properties != null)
            {
                if (properties.GetType().Assembly != vanillaAssembly) return false;

                List<PawnRenderSubWorker> subWorkers = properties.SubWorkers;
                if (subWorkers != null)
                {
                    for (int index = 0; index < subWorkers.Count; index++)
                    {
                        if (subWorkers[index] != null && subWorkers[index].GetType().Assembly != vanillaAssembly)
                        {
                            return false;
                        }
                    }
                }
            }

            return true;
        }

        public static bool ShouldSkipNode(PawnRenderNode node, RenderNodeSkipFlags flags)
        {
            PawnRenderNodeProperties properties = node.Props;
            if (properties != null)
            {
                if ((flags & RenderNodeSkipFlags.Hair) != 0 && properties.skipFlag == RenderSkipFlagDefOf.Hair)
                {
                    return true;
                }
                if ((flags & RenderNodeSkipFlags.Head) != 0 && properties.skipFlag == RenderSkipFlagDefOf.Head)
                {
                    return true;
                }
            }
            if ((flags & RenderNodeSkipFlags.Head) != 0 &&
                (node is PawnRenderNode_Beard || node is PawnRenderNode_Tattoo_Head || node is PawnRenderNode_Stump))
            {
                return true;
            }
            if ((flags & RenderNodeSkipFlags.HeadBase) != 0 &&
                (node is PawnRenderNode_Head || node is PawnRenderNode_Stump))
            {
                return true;
            }
            if ((flags & RenderNodeSkipFlags.Beard) != 0 && node is PawnRenderNode_Beard) return true;
            if ((flags & RenderNodeSkipFlags.HeadTattoo) != 0 && node is PawnRenderNode_Tattoo_Head) return true;
            if ((flags & RenderNodeSkipFlags.Body) != 0 &&
                (node is PawnRenderNode_Body || node is PawnRenderNode_Tattoo_Body || node is PawnRenderNode_Swaddle))
            {
                return true;
            }
            if ((flags & RenderNodeSkipFlags.Apparel) != 0 && node is PawnRenderNode_Apparel) return true;
            if ((flags & RenderNodeSkipFlags.AnimalBody) != 0 && node is PawnRenderNode_AnimalPart)
            {
                return true;
            }
            if ((flags & RenderNodeSkipFlags.Carried) != 0 && node.Worker is PawnRenderNodeWorker_Carried)
            {
                return true;
            }
            if ((flags & RenderNodeSkipFlags.Overlays) != 0 && IsOverlayOrAccessoryNode(node)) return true;
            return false;
        }

        public static bool IsOverlayOrAccessoryNode(PawnRenderNode node)
        {
            return node is PawnRenderNode_Beard ||
                node is PawnRenderNode_Stump ||
                node is PawnRenderNode_Swaddle ||
                node is PawnRenderNode_Tattoo_Body ||
                node is PawnRenderNode_Tattoo_Head ||
                node.Worker is PawnRenderNodeWorker_OverlayWounds ||
                node.Worker is PawnRenderNodeWorker_OverlayFirefoam;
        }
    }
}
