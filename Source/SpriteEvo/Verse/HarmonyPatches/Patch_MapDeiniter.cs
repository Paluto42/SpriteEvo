using HarmonyLib;
using Verse;

namespace SpriteEvo.HarmonyPatches
{
    [HarmonyPatch(typeof(MapDeiniter), nameof(MapDeiniter.Deinit), [typeof(Map), typeof(bool)])]
    internal static class Patch_MapDeiniter
    {
        [HarmonyPrefix]
        static void Prefix_Deinit(Map map)
        {
            EvoRuntime.Hosts.PrepareMapRemoval(map);
        }

        [HarmonyPostfix]
        static void Postfix_Deinit(Map map)
        {
            EvoRuntime.Hosts.FinishMapRemoval(map);
        }
    }
}
