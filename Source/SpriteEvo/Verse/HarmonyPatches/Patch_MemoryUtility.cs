using HarmonyLib;
using SpriteEvo.Behaviors;
using SpriteEvo.Threading;
using Verse;
using Verse.Profile;

namespace SpriteEvo.HarmonyPatches
{
    [HarmonyPatch(typeof(MemoryUtility), nameof(MemoryUtility.ClearAllMapsAndWorld))]
    internal static class Patch_MemoryUtility
    {
        [HarmonyPostfix]
        static void Postfix_ClearAllMapsAndWorld()
        {
            EvoTaskVerseRuntime.ResetGameTick();
            if (UnityData.IsInMainThread)
            {
                BehaviorRunner.ClearActiveGameTickRunners();
            }
        }
    }
}
