using HarmonyLib;
using RimWorld;
using SpriteEvo.Runtime;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using Verse;
using WeakNodeRef = System.WeakReference<SpriteEvo.PawnRenderNode_Skeleton>;

namespace SpriteEvo.HarmonyPatches
{
    [HarmonyPatch(typeof(PawnRenderTree))]
    internal static class Patch_PawnRenderTree
    {
        sealed class TreeSkeletonState
        {
            readonly Lock sync = new();
            WeakNodeRef[] nodes = [];
            public bool HasRecordedState;
            public ulong LastNodeCanDrawMask;
            public RenderNodeSkipFlags LastAppliedSkipFlags;
            public bool PendingActive;
            public ulong PendingNodeCanDrawMask;
            public PawnDrawParms PendingParms;

            public void RegisterNode(PawnRenderTree tree, PawnRenderNode_Skeleton node)
            {
                lock (sync)
                {
                    List<WeakNodeRef> live = new(nodes.Length + 1);
                    bool exists = false;
                    for (int index = 0; index < nodes.Length; index++)
                    {
                        if (nodes[index].TryGetTarget(out PawnRenderNode_Skeleton existing) &&
                            ReferenceEquals(existing.tree, tree))
                        {
                            if (ReferenceEquals(existing, node)) exists = true;
                            live.Add(nodes[index]);
                        }
                    }
                    if (!exists)
                    {
                        live.Add(new WeakNodeRef(node));
                    }
                    nodes = live.ToArray();
                    HasRecordedState = false;
                    LastNodeCanDrawMask = 0;
                    LastAppliedSkipFlags = RenderNodeSkipFlags.None;
                    PendingActive = false;
                    PendingNodeCanDrawMask = 0;
                    PendingParms = default;
                }
            }

            public WeakNodeRef[] NodesSnapshot => nodes;
        }

        static readonly ConditionalWeakTable<PawnRenderTree, TreeSkeletonState> skeletonTrees = new();
        static volatile bool hasAnySkeletonTree;
        static volatile bool hasLegacyPrepareNode;

        internal static void MarkTreeHasSkeletonNode(PawnRenderTree tree, PawnRenderNode_Skeleton node, bool usesLegacyPrepareRequests)
        {
            if (tree == null || node == null) return;
            TreeSkeletonState state = skeletonTrees.GetOrCreateValue(tree);
            state.RegisterNode(tree, node);
            hasAnySkeletonTree = true;
            if (usesLegacyPrepareRequests)
            {
                hasLegacyPrepareNode = true;
            }
        }

        [HarmonyPatch(nameof(PawnRenderTree.Draw), [typeof(PawnDrawParms)])]
        [HarmonyPrefix]
        static void Prefix_Draw(PawnRenderTree __instance, PawnDrawParms parms, List<PawnGraphicDrawRequest> ___drawRequests, out int __state)
        {
            __state = -1;
            // 内置骨骼节点直接由原版 PawnRenderTree.Draw -> Worker.PostDraw 自绘，不再改写整树请求表；
            // 仅当存在覆写旧版 PrepareRequests 的外部自定义节点子类时走兼容路径。
            if (!hasLegacyPrepareNode || !hasAnySkeletonTree || !skeletonTrees.TryGetValue(__instance, out _)) return;

            int index = 0;
            while (index < ___drawRequests.Count &&
                   (___drawRequests[index].node is not PawnRenderNode_Skeleton first || !first.UsesLegacyPrepareRequests))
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
                    if (___drawRequests[index].node is PawnRenderNode_Skeleton spine && spine.UsesLegacyPrepareRequests)
                    {
                        index = spine.PrepareRequests(___drawRequests, index, parms);
                    }
                    else
                    {
                        index++;
                    }
                }

                for (int requestIndex = 0; requestIndex < ___drawRequests.Count; requestIndex++)
                {
                    PawnGraphicDrawRequest request = ___drawRequests[requestIndex];
                    if (request.node is not PawnRenderNode_Skeleton spineNode || !spineNode.UsesLegacyPrepareRequests) continue;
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

        [HarmonyPatch("AdjustParms", [typeof(PawnDrawParms)], [ArgumentType.Ref])]
        [HarmonyPostfix]
        static void Postfix_AdjustParms(PawnRenderTree __instance, ref PawnDrawParms parms, List<PawnGraphicDrawRequest> ___drawRequests)
        {
            if (!hasAnySkeletonTree || __instance.rootNode == null || !skeletonTrees.TryGetValue(__instance, out TreeSkeletonState treeState))
            {
                return;
            }

            treeState.PendingActive = false;
            ulong nodeCanDrawMask = EvaluateNodeCanDrawMask(__instance, treeState, parms, out bool hasLiveNode);
            if (!hasLiveNode)
            {
                if (treeState.HasRecordedState && (treeState.LastNodeCanDrawMask != 0 || treeState.LastAppliedSkipFlags != RenderNodeSkipFlags.None))
                {
                    __instance.rootNode.requestRecache = true;
                    treeState.HasRecordedState = false;
                    treeState.LastNodeCanDrawMask = 0;
                    treeState.LastAppliedSkipFlags = RenderNodeSkipFlags.None;
                }
                return;
            }

            // 仅用节点自身可见性变化或当前已入列节点的替换放宽触发原版重算，不再跨祖先预测替代原版 AppendRequests。
            if (treeState.HasRecordedState)
            {
                bool shouldRecache = treeState.LastNodeCanDrawMask != nodeCanDrawMask;
                if (!shouldRecache && treeState.LastAppliedSkipFlags != RenderNodeSkipFlags.None)
                {
                    RenderNodeSkipFlags currentActiveFlags = CollectSkipFlagsFromRequests(___drawRequests, parms);
                    if ((treeState.LastAppliedSkipFlags & ~currentActiveFlags) != 0)
                    {
                        shouldRecache = true;
                    }
                }
                if (shouldRecache)
                {
                    __instance.rootNode.requestRecache = true;
                }
            }

            treeState.PendingNodeCanDrawMask = nodeCanDrawMask;
            treeState.PendingParms = parms;
            treeState.PendingActive = true;
        }

        [HarmonyPatch(nameof(PawnRenderTree.ParallelPreDraw), [typeof(PawnDrawParms)])]
        [HarmonyPostfix]
        static void Postfix_ParallelPreDraw(PawnRenderTree __instance, List<PawnGraphicDrawRequest> ___drawRequests)
        {
            if (!hasAnySkeletonTree || __instance.rootNode == null || !skeletonTrees.TryGetValue(__instance, out TreeSkeletonState treeState))
            {
                return;
            }
            if (!treeState.PendingActive) return;

            treeState.PendingActive = false;
            RenderNodeSkipFlags effectiveFlags = ConsumeAppendedAndResolveSkipFlags(___drawRequests, treeState.PendingParms, out bool rebuilt);

            if (!rebuilt &&
                treeState.HasRecordedState &&
                treeState.LastNodeCanDrawMask == treeState.PendingNodeCanDrawMask &&
                treeState.LastAppliedSkipFlags == effectiveFlags)
            {
                return;
            }

            if (effectiveFlags != RenderNodeSkipFlags.None && ___drawRequests.Count > 0)
            {
                FilterDrawRequests(___drawRequests, effectiveFlags);
            }
            treeState.HasRecordedState = true;
            treeState.LastNodeCanDrawMask = treeState.PendingNodeCanDrawMask;
            treeState.LastAppliedSkipFlags = effectiveFlags;
        }

        static ulong EvaluateNodeCanDrawMask(PawnRenderTree tree, TreeSkeletonState treeState, PawnDrawParms parms, out bool hasLiveNode)
        {
            ulong mask = 0;
            hasLiveNode = false;
            WeakNodeRef[] snapshot = treeState.NodesSnapshot;
            int bitIndex = 0;
            for (int index = 0; index < snapshot.Length; index++)
            {
                if (!snapshot[index].TryGetTarget(out PawnRenderNode_Skeleton node)) continue;
                if (!IsAttachedToRoot(tree, node)) continue;

                hasLiveNode = true;
                if (bitIndex < 64 && node.Props?.Worker != null && node.Props.Worker.CanDrawNow(node, parms))
                {
                    mask |= 1UL << bitIndex;
                }
                bitIndex++;
            }
            return mask;
        }

        static bool IsAttachedToRoot(PawnRenderTree tree, PawnRenderNode node)
        {
            if (node == null || !ReferenceEquals(node.tree, tree) || tree.rootNode == null) return false;

            PawnRenderNode current = node;
            while (current.parent != null)
            {
                current = current.parent;
            }
            return ReferenceEquals(current, tree.rootNode);
        }

        static RenderNodeSkipFlags CollectSkipFlagsFromRequests(List<PawnGraphicDrawRequest> drawRequests, PawnDrawParms parms)
        {
            RenderNodeSkipFlags flags = RenderNodeSkipFlags.None;
            PawnRenderNode_Skeleton lastNode = null;
            for (int index = 0; index < drawRequests.Count; index++)
            {
                if (drawRequests[index].node is not PawnRenderNode_Skeleton node || ReferenceEquals(node, lastNode)) continue;

                lastNode = node;
                if (node.Comp != null)
                {
                    flags |= node.Comp.ResolveSkipNodes(parms);
                }
            }
            return flags;
        }

        static RenderNodeSkipFlags ConsumeAppendedAndResolveSkipFlags(
            List<PawnGraphicDrawRequest> drawRequests,
            PawnDrawParms parms,
            out bool rebuilt)
        {
            rebuilt = false;
            RenderNodeSkipFlags flags = RenderNodeSkipFlags.None;
            PawnRenderNode_Skeleton lastNode = null;
            for (int index = 0; index < drawRequests.Count; index++)
            {
                if (drawRequests[index].node is not PawnRenderNode_Skeleton node || ReferenceEquals(node, lastNode)) continue;

                lastNode = node;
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

        // 按部位 tagDef、skipFlag 与原版具体身体/服装/动物/覆盖层节点职责判定 AllVanilla，不再用 CLR 程序集归属冒充内容来源。
        public static bool ShouldSkipForAllVanilla(PawnRenderNode node)
        {
            if (node == null || node is PawnRenderNode_Skeleton) return false;
            if (node.Worker is PawnRenderNodeWorker_OverlayStatus) return false;

            PawnRenderNodeProperties props = node.Props;
            if (props != null)
            {
                if (IsVanillaBodyPartSkipFlag(props.skipFlag)) return true;
                if (IsVanillaBodyPartTag(props.tagDef)) return true;
                if (props is PawnRenderNodeProperties_Eye
                    or PawnRenderNodeProperties_Overlay
                    or PawnRenderNodeProperties_Carried
                    or PawnRenderNodeProperties_Swaddle
                    or PawnRenderNodeProperties_Tattoo
                    or PawnRenderNodeProperties_Spastic
                    or PawnRenderNodeProperties_BulbfreakTentacle
                    or PawnRenderNodeProperties_NociosphereSegment)
                {
                    return true;
                }
            }

            if (node is PawnRenderNode_Body
                or PawnRenderNode_Head
                or PawnRenderNode_Hair
                or PawnRenderNode_Apparel
                or PawnRenderNode_Beard
                or PawnRenderNode_Stump
                or PawnRenderNode_Swaddle
                or PawnRenderNode_Tattoo
                or PawnRenderNode_AnimalPart
                or PawnRenderNode_AttachmentHead
                or PawnRenderNode_Fur
                or PawnRenderNode_Spastic
                or PawnRenderNode_Devourer
                or PawnRenderNode_NociosphereSegment
                or PawnRenderNode_TurretGun)
            {
                return true;
            }

            return node.Worker is PawnRenderNodeWorker_Body
                or PawnRenderNodeWorker_Head
                or PawnRenderNodeWorker_Apparel_Body
                or PawnRenderNodeWorker_Apparel_Head
                or PawnRenderNodeWorker_AnimalBody
                or PawnRenderNodeWorker_AnimalPack
                or PawnRenderNodeWorker_AttachmentBody
                or PawnRenderNodeWorker_Beard
                or PawnRenderNodeWorker_Carried
                or PawnRenderNodeWorker_Eye
                or PawnRenderNodeWorker_Fur
                or PawnRenderNodeWorker_Hediff
                or PawnRenderNodeWorker_NociosphereSegment
                or PawnRenderNodeWorker_Overlay
                or PawnRenderNodeWorker_Spastic
                or PawnRenderNodeWorker_Stump
                or PawnRenderNodeWorker_Swaddle
                or PawnRenderNodeWorker_TurretGun;
        }

        static bool IsVanillaBodyPartSkipFlag(RenderSkipFlagDef skipFlag)
        {
            if (skipFlag == null || skipFlag == RenderSkipFlagDefOf.None) return false;

            return skipFlag == RenderSkipFlagDefOf.Hair
                || skipFlag == RenderSkipFlagDefOf.Head
                || skipFlag == RenderSkipFlagDefOf.Beard
                || skipFlag == RenderSkipFlagDefOf.Eyes
                || (RenderSkipFlagDefOf.Tattoos != null && skipFlag == RenderSkipFlagDefOf.Tattoos)
                || skipFlag.defName == "Body";
        }

        static bool IsVanillaBodyPartTag(PawnRenderNodeTagDef tagDef)
        {
            if (tagDef == null) return false;

            return tagDef == PawnRenderNodeTagDefOf.Body
                || tagDef == PawnRenderNodeTagDefOf.Head
                || tagDef == PawnRenderNodeTagDefOf.ApparelBody
                || tagDef == PawnRenderNodeTagDefOf.ApparelHead;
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
