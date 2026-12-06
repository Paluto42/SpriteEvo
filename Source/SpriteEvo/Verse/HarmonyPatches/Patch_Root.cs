using HarmonyLib;
using SpriteEvo.Runtime;
using SpriteEvo.Threading;
using UnityEngine;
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
            EvoTaskVerseRuntime.DrainGameTickMaintenance();
            EvoTaskVerseRuntime.TickRealTime(Time.unscaledDeltaTime);
        }
    }
}
