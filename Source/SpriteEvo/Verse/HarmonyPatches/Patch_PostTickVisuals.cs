using HarmonyLib;
using Verse;

namespace SpriteEvo.HarmonyPatches
{
    [HarmonyPatch(typeof(PostTickVisuals), nameof(PostTickVisuals.ProcessPostTickVisuals))]
    internal static class Patch_PostTickVisuals
    {
        [HarmonyPostfix]
        static void Postfix_ProcessPostTickVisuals(Map ___map)
        {
            int ticksThisFrame = Find.TickManager?.TicksThisFrame ?? 0;
            if (ticksThisFrame > 0)
            {
                EvoRuntime.Hosts.ProcessMapLogicalTicks(___map, ticksThisFrame);
            }
        }
    }
}
