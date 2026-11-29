using HarmonyLib;
using SpriteEvo.Runtime;
using Verse;

namespace SpriteEvo.HarmonyPatches
{
    [HarmonyPatch(typeof(Root), nameof(Root.Update))]
    internal static class Patch_Root
    {
        [HarmonyPostfix]
        static void Postfix_Update()
        {
            SkeletonControllerExtensions.DrainPendingCancellations();
        }
    }
}
