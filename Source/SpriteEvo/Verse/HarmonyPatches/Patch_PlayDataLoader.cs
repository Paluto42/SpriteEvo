using HarmonyLib;
using SpriteEvo.Rendering;
using SpriteEvo.Runtime;
using SpriteEvo.Threading;
using SpriteEvo.UI;
using System.Threading;
using Verse;

namespace SpriteEvo.HarmonyPatches
{
    [HarmonyPatch(typeof(PlayDataLoader))]
    internal static class Patch_PlayDataLoader
    {
        static int pendingFullPlayDataClear;

        // 主菜单切语言会以异步长事件在工作线程调用 ClearAllPlayData + LoadAllPlayData 但不切场景；
        // 非主线程入口立起待清理标志并排队到主线程先释放旧一代宿主与资产，再由 ResetStaticDataPost 重绑新资源。
        [HarmonyPrefix]
        [HarmonyPatch(nameof(PlayDataLoader.ClearAllPlayData))]
        static void Prefix_ClearAllPlayData()
        {
            EvoTaskVerseRuntime.ResetGameTick();
            if (UnityData.IsInMainThread)
            {
                Interlocked.Exchange(ref pendingFullPlayDataClear, 0);
                ClearPlayDataOnMainThread();
                return;
            }

            if (Interlocked.Exchange(ref pendingFullPlayDataClear, 1) == 0 && LongEventHandler.AnyEventNowOrWaiting)
            {
                LongEventHandler.ExecuteWhenFinished(FlushPendingPlayDataClearOnMainThread);
            }
        }

        // LoadAllPlayData（切语言）与 HotReloadDefs（热重载 Def/着色器）结束前都会执行 ResetStaticDataPost。
        [HarmonyPostfix]
        [HarmonyPatch("ResetStaticDataPost")]
        static void Postfix_ResetStaticDataPost()
        {
            if (UnityData.IsInMainThread)
            {
                RefreshAssetsAndShadersOnMainThread();
            }
            else
            {
                LongEventHandler.ExecuteWhenFinished(RefreshAssetsAndShadersOnMainThread);
            }
        }

        static void FlushPendingPlayDataClearOnMainThread()
        {
            if (!UnityData.IsInMainThread) return;
            if (Interlocked.Exchange(ref pendingFullPlayDataClear, 0) == 0) return;

            ClearPlayDataOnMainThread();
        }

        static void ClearPlayDataOnMainThread()
        {
            // Hosts.Clear 仅清理已注册的常规宿主，不误伤外部自管的 SkeletonGraphic.CreateExternal() 视图。
            EvoRuntime.Hosts.Clear();
            SkeletonControllerExtensions.DrainPendingCancellations();
            EvoRuntime.Assets.Clear();
            SkeletonShaders.ResetCache();
            WaylithGraphicBridge.ResetShaders();
        }

        static void RefreshAssetsAndShadersOnMainThread()
        {
            if (!UnityData.IsInMainThread) return;

            // 若先于 Flush 触发，确保全量旧代宿主清理优先于新着色器绑定；普通 HotReloadDefs 保持非破坏刷新。
            if (Interlocked.Exchange(ref pendingFullPlayDataClear, 0) != 0)
            {
                ClearPlayDataOnMainThread();
            }

            EvoRuntime.Assets.InvalidateForHotReload();
            SkeletonShaders.ResetCache();
            WaylithGraphicBridge.ResetShaders();
            LongEventHandler.ExecuteWhenFinished(WaylithGraphicBridge.Warmup);
        }
    }
}
