using HarmonyLib;
using RimWorld;
using SpriteEvo.Runtime;
using System.Collections.Generic;
using System.Reflection;
using Verse;

namespace SpriteEvo.HarmonyPatches
{
    [HarmonyPatch(typeof(PawnRenderTree))]
    internal static class Patch_PawnRenderTree
    {
        static readonly Assembly vanillaAssembly = typeof(Pawn).Assembly;

        [HarmonyPatch(nameof(PawnRenderTree.Draw), [typeof(PawnDrawParms)])]
        [HarmonyPrefix]
        static void Prefix_Draw(PawnRenderTree __instance, PawnDrawParms parms, List<PawnGraphicDrawRequest> ___drawRequests, out int __state)
        {
            __state = -1;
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
        static void Postfix_ParallelPreDraw(List<PawnGraphicDrawRequest> ___drawRequests, PawnDrawParms parms)
        {
            RenderNodeSkipFlags flags = RenderNodeSkipFlags.None;
            PawnRenderNode_Skeleton lastNode = null;
            for (int index = 0; index < ___drawRequests.Count; index++)
            {
                if (___drawRequests[index].node is not PawnRenderNode_Skeleton node || ReferenceEquals(node, lastNode)) continue;

                lastNode = node;
                if (node.Comp != null)
                {
                    flags |= node.Comp.ResolveSkipNodes(parms);
                }
            }
            if (flags == RenderNodeSkipFlags.None) return;

            bool hideAllVanilla = (flags & RenderNodeSkipFlags.AllVanilla) != 0;
            for (int index = ___drawRequests.Count - 1; index >= 0; index--)
            {
                PawnRenderNode node = ___drawRequests[index].node;
                if (node is null or PawnRenderNode_Skeleton) continue;

                if (hideAllVanilla)
                {
                    if (IsVanillaNode(node) && node.Worker is not PawnRenderNodeWorker_OverlayStatus)
                    {
                        ___drawRequests.RemoveAt(index);
                    }
                    continue;
                }

                if (ShouldSkipNode(node, flags))
                {
                    ___drawRequests.RemoveAt(index);
                }
            }
        }

        static bool IsVanillaNode(PawnRenderNode node)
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

        static bool ShouldSkipNode(PawnRenderNode node, RenderNodeSkipFlags flags)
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

        static bool IsOverlayOrAccessoryNode(PawnRenderNode node)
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
