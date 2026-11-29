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
            SkeletonShaders.Normal = EvoShaderDefOf.SpriteEvo_Skeleton?.Shader;
            SkeletonShaders.NormalStraight = EvoShaderDefOf.SpriteEvo_SkeletonStraight?.Shader;
            SkeletonShaders.Additive = EvoShaderDefOf.SpriteEvo_SkeletonAdditive?.Shader;
            SkeletonShaders.AdditiveStraight = EvoShaderDefOf.SpriteEvo_SkeletonAdditiveStraight?.Shader;
            SkeletonShaders.Multiply = EvoShaderDefOf.SpriteEvo_SkeletonMultiply?.Shader;
            SkeletonShaders.MultiplyStraight = EvoShaderDefOf.SpriteEvo_SkeletonMultiplyStraight?.Shader;
            SkeletonShaders.Screen = EvoShaderDefOf.SpriteEvo_SkeletonScreen?.Shader;
            SkeletonShaders.ScreenStraight = EvoShaderDefOf.SpriteEvo_SkeletonScreenStraight?.Shader;

            SkeletonShaders.DepthMask = EvoShaderDefOf.SpriteEvo_SkeletonDepthMask?.Shader;

            SkeletonShaders.DepthCutout = EvoShaderDefOf.SpriteEvo_SkeletonDepthCutout?.Shader;
            SkeletonShaders.DepthCutoutStraight = EvoShaderDefOf.SpriteEvo_SkeletonDepthCutoutStraight?.Shader;
            SkeletonShaders.DepthCutoutAdditive = EvoShaderDefOf.SpriteEvo_SkeletonDepthCutoutAdditive?.Shader;
            SkeletonShaders.DepthCutoutAdditiveStraight = EvoShaderDefOf.SpriteEvo_SkeletonDepthCutoutAdditiveStraight?.Shader;
            SkeletonShaders.DepthCutoutMultiply = EvoShaderDefOf.SpriteEvo_SkeletonDepthCutoutMultiply?.Shader;
            SkeletonShaders.DepthCutoutMultiplyStraight = EvoShaderDefOf.SpriteEvo_SkeletonDepthCutoutMultiplyStraight?.Shader;
            SkeletonShaders.DepthCutoutScreen = EvoShaderDefOf.SpriteEvo_SkeletonDepthCutoutScreen?.Shader;
            SkeletonShaders.DepthCutoutScreenStraight = EvoShaderDefOf.SpriteEvo_SkeletonDepthCutoutScreenStraight?.Shader;

            SkeletonShaders.Fill = EvoShaderDefOf.SpriteEvo_SkeletonFill?.Shader;
            SkeletonShaders.FillStraight = EvoShaderDefOf.SpriteEvo_SkeletonFillStraight?.Shader;
            SkeletonShaders.Outline = EvoShaderDefOf.SpriteEvo_SkeletonOutline?.Shader;
            SkeletonShaders.OutlineOnly = EvoShaderDefOf.SpriteEvo_SkeletonOutlineOnly?.Shader;

            SkeletonShaders.TintBlack = EvoShaderDefOf.SpriteEvo_SkeletonTintBlack?.Shader;
            SkeletonShaders.TintBlackStraight = EvoShaderDefOf.SpriteEvo_SkeletonTintBlackStraight?.Shader;
            SkeletonShaders.TintBlackAdditive = EvoShaderDefOf.SpriteEvo_SkeletonTintBlackAdditive?.Shader;
            SkeletonShaders.TintBlackAdditiveStraight = EvoShaderDefOf.SpriteEvo_SkeletonTintBlackAdditiveStraight?.Shader;
            SkeletonShaders.TintBlackMultiply = EvoShaderDefOf.SpriteEvo_SkeletonTintBlackMultiply?.Shader;
            SkeletonShaders.TintBlackMultiplyStraight = EvoShaderDefOf.SpriteEvo_SkeletonTintBlackMultiplyStraight?.Shader;
            SkeletonShaders.TintBlackScreen = EvoShaderDefOf.SpriteEvo_SkeletonTintBlackScreen?.Shader;
            SkeletonShaders.TintBlackScreenStraight = EvoShaderDefOf.SpriteEvo_SkeletonTintBlackScreenStraight?.Shader;
        }
    }
}
