using HarmonyLib;
using System;
using Verse;

namespace SpriteEvo.HarmonyPatches
{
    [HarmonyPatch(typeof(Pawn_DrawTracker), nameof(Pawn_DrawTracker.ProcessPostTickVisuals), [typeof(int)])]
    internal static class Patch_Pawn_DrawTracker
    {
        [HarmonyPostfix]
        static void Postfix_ProcessPostTickVisuals(Pawn ___pawn, int ticksPassed)
        {
            if (!___pawn.Spawned || !EvoRuntime.Hosts.TryGetComps(___pawn, out ReadOnlySpan<CompSkeletonPawn> comps))
            {
                return;
            }
            for (int index = 0; index < comps.Length; index++)
            {
                comps[index].ProcessPostTickVisuals(ticksPassed);
            }
        }
    }
}
