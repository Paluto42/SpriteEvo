using HarmonyLib;
using SpriteEvo.Threading;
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
        }
    }
}
