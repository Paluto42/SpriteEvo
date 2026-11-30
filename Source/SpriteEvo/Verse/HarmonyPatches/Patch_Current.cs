using HarmonyLib;
using SpriteEvo.Runtime;
using SpriteEvo.Threading;
using Verse;

namespace SpriteEvo.HarmonyPatches
{
    [HarmonyPatch(typeof(Current), nameof(Current.Notify_LoadedSceneChanged))]
    internal static class Patch_Current
    {
        [HarmonyPostfix]
        static void Postfix_Notify_LoadedSceneChanged()
        {
            // 游戏构造及读档可以发生在加载线程，图形资源在场景主线程统一释放。
            EvoTaskVerseRuntime.ResetGameTick();
            EvoRuntime.Hosts.Clear();
            SkeletonControllerExtensions.DrainPendingCancellations();
            EvoRuntime.Assets.Clear();
        }
    }
}
