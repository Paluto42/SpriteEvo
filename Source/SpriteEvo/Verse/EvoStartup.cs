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
            BindBuiltInShaders();
            LongEventHandler.ExecuteWhenFinished(WaylithGraphicBridge.Warmup);
        }

        static void BindBuiltInShaders()
        {
            SkeletonShaders.Straight = EvoShaderDefOf.SpriteEvo_Straight?.Shader;
            SkeletonShaders.Premultiplied = EvoShaderDefOf.SpriteEvo_Premultiplied?.Shader;
            SkeletonShaders.Additive = EvoShaderDefOf.SpriteEvo_Additive?.Shader;
            SkeletonShaders.AdditivePMA = EvoShaderDefOf.SpriteEvo_AdditivePMA?.Shader;
            SkeletonShaders.Multiply = EvoShaderDefOf.SpriteEvo_Multiply?.Shader;
            SkeletonShaders.MultiplyStraight = EvoShaderDefOf.SpriteEvo_MultiplyStraight?.Shader;
            SkeletonShaders.Screen = EvoShaderDefOf.SpriteEvo_Screen?.Shader;
            SkeletonShaders.ScreenStraight = EvoShaderDefOf.SpriteEvo_ScreenStraight?.Shader;

            SkeletonShaders.DepthMask = EvoShaderDefOf.SpriteEvo_DepthMask?.Shader;

            SkeletonShaders.DepthCutoutStraight = EvoShaderDefOf.SpriteEvo_DepthCutoutStraight?.Shader;
            SkeletonShaders.DepthCutoutPremultiplied = EvoShaderDefOf.SpriteEvo_DepthCutoutPremultiplied?.Shader;
            SkeletonShaders.DepthCutoutAdditive = EvoShaderDefOf.SpriteEvo_DepthCutoutAdditive?.Shader;
            SkeletonShaders.DepthCutoutAdditivePMA = EvoShaderDefOf.SpriteEvo_DepthCutoutAdditivePMA?.Shader;
            SkeletonShaders.DepthCutoutMultiply = EvoShaderDefOf.SpriteEvo_DepthCutoutMultiply?.Shader;
            SkeletonShaders.DepthCutoutMultiplyStraight = EvoShaderDefOf.SpriteEvo_DepthCutoutMultiplyStraight?.Shader;
            SkeletonShaders.DepthCutoutScreen = EvoShaderDefOf.SpriteEvo_DepthCutoutScreen?.Shader;
            SkeletonShaders.DepthCutoutScreenStraight = EvoShaderDefOf.SpriteEvo_DepthCutoutScreenStraight?.Shader;

            SkeletonShaders.FillStraight = EvoShaderDefOf.SpriteEvo_FillStraight?.Shader;
            SkeletonShaders.FillPremultiplied = EvoShaderDefOf.SpriteEvo_FillPremultiplied?.Shader;
            SkeletonShaders.Outline = EvoShaderDefOf.SpriteEvo_Outline?.Shader;
            SkeletonShaders.OutlineOnly = EvoShaderDefOf.SpriteEvo_OutlineOnly?.Shader;

            SkeletonShaders.TintBlackStraight = EvoShaderDefOf.SpriteEvo_TintBlackStraight?.Shader;
            SkeletonShaders.TintBlackPremultiplied = EvoShaderDefOf.SpriteEvo_TintBlackPremultiplied?.Shader;
            SkeletonShaders.TintBlackAdditive = EvoShaderDefOf.SpriteEvo_TintBlackAdditive?.Shader;
            SkeletonShaders.TintBlackAdditivePMA = EvoShaderDefOf.SpriteEvo_TintBlackAdditivePMA?.Shader;
            SkeletonShaders.TintBlackMultiply = EvoShaderDefOf.SpriteEvo_TintBlackMultiply?.Shader;
            SkeletonShaders.TintBlackMultiplyStraight = EvoShaderDefOf.SpriteEvo_TintBlackMultiplyStraight?.Shader;
            SkeletonShaders.TintBlackScreen = EvoShaderDefOf.SpriteEvo_TintBlackScreen?.Shader;
            SkeletonShaders.TintBlackScreenStraight = EvoShaderDefOf.SpriteEvo_TintBlackScreenStraight?.Shader;
        }
    }
}
