using HarmonyLib;
using SpriteEvo.Threading;
using Verse;

namespace SpriteEvo.HarmonyPatches
{
    [HarmonyPatch(typeof(TickManager), nameof(TickManager.DoSingleTick))]
    internal static class Patch_TickManager
    {
        [HarmonyPostfix]
        static void Postfix_DoSingleTick()
        {
            EvoTaskVerseRuntime.TickGame();
        }
    }
}
