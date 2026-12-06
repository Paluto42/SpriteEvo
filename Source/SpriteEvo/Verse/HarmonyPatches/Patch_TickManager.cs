using HarmonyLib;
using SpriteEvo.Behaviors;
using SpriteEvo.Threading;
using Verse;

namespace SpriteEvo.HarmonyPatches
{
    [HarmonyPatch(typeof(TickManager), nameof(TickManager.DoSingleTick))]
    internal static class Patch_TickManager
    {
        [HarmonyPrefix]
        static void Prefix_DoSingleTick()
        {
            EvoTaskVerseRuntime.BeginGameTick();
        }

        [HarmonyPostfix]
        static void Postfix_DoSingleTick()
        {
            EvoTaskVerseRuntime.TickGame();
            BehaviorRunner.DispatchGameTick();
        }
    }
}
