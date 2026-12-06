using HarmonyLib;
using SpriteEvo.Rendering;
using SpriteEvo.UI;
using Verse;

namespace SpriteEvo
{
    [StaticConstructorOnStartup]
    internal static class EvoStartup
    {
        static EvoStartup()
        {
            Harmony harmony = new("SpriteEvo.Runtime");
            harmony.PatchAll(typeof(EvoStartup).Assembly);
            SkeletonShaders.ResetCache();
            WaylithGraphicBridge.EnsureShaderReloadHook();
            LongEventHandler.ExecuteWhenFinished(WaylithGraphicBridge.Warmup);
        }
    }
}
