using HarmonyLib;
using System;
using UnityEngine;
using Verse;

namespace SpriteEvo.HarmonyPatches
{
    [HarmonyPatch(typeof(PawnRenderer), "ParallelGetPreRenderResults", [typeof(Vector3), typeof(Rot4?), typeof(bool), typeof(bool)])]
    internal static class Patch_PawnRenderer
    {
        [HarmonyPrefix]
        static void Prefix_ParallelGetPreRenderResults(Pawn ___pawn, ref bool disableCache)
        {
            if (disableCache || ___pawn == null || !___pawn.Spawned || !EvoRuntime.Hosts.TryGetComps(___pawn, out ReadOnlySpan<CompSkeletonPawn> comps)) return;

            // 远景原本绘制一张缓存贴图，动态节点不会再进入 PawnRenderTree.Draw。
            for (int index = 0; index < comps.Length; index++)
            {
                if (comps[index].Animator != null)
                {
                    disableCache = true;
                    return;
                }
            }
        }
    }
}
