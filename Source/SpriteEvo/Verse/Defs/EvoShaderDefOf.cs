using RimWorld;
using Verse;

namespace SpriteEvo
{
    // SpriteEvo 内置地图着色器 DefOf，对应 Main/1.7/Defs/EvoShaders.xml。
    [DefOf]
    public static class EvoShaderDefOf
    {
        public static ShaderDef SpriteEvo_Straight;
        public static ShaderDef SpriteEvo_Premultiplied;
        public static ShaderDef SpriteEvo_Additive;
        public static ShaderDef SpriteEvo_AdditivePMA;
        public static ShaderDef SpriteEvo_Multiply;
        public static ShaderDef SpriteEvo_MultiplyStraight;
        public static ShaderDef SpriteEvo_Screen;
        public static ShaderDef SpriteEvo_ScreenStraight;

        public static ShaderDef SpriteEvo_DepthMask;

        public static ShaderDef SpriteEvo_DepthCutoutStraight;
        public static ShaderDef SpriteEvo_DepthCutoutPremultiplied;
        public static ShaderDef SpriteEvo_DepthCutoutAdditive;
        public static ShaderDef SpriteEvo_DepthCutoutAdditivePMA;
        public static ShaderDef SpriteEvo_DepthCutoutMultiply;
        public static ShaderDef SpriteEvo_DepthCutoutMultiplyStraight;
        public static ShaderDef SpriteEvo_DepthCutoutScreen;
        public static ShaderDef SpriteEvo_DepthCutoutScreenStraight;

        public static ShaderDef SpriteEvo_FillStraight;
        public static ShaderDef SpriteEvo_FillPremultiplied;
        public static ShaderDef SpriteEvo_Outline;
        public static ShaderDef SpriteEvo_OutlineOnly;

        public static ShaderDef SpriteEvo_TintBlackStraight;
        public static ShaderDef SpriteEvo_TintBlackPremultiplied;
        public static ShaderDef SpriteEvo_TintBlackAdditive;
        public static ShaderDef SpriteEvo_TintBlackAdditivePMA;
        public static ShaderDef SpriteEvo_TintBlackMultiply;
        public static ShaderDef SpriteEvo_TintBlackMultiplyStraight;
        public static ShaderDef SpriteEvo_TintBlackScreen;
        public static ShaderDef SpriteEvo_TintBlackScreenStraight;

        static EvoShaderDefOf()
        {
            DefOfHelper.EnsureInitializedInCtor(typeof(EvoShaderDefOf));
        }
    }
}
