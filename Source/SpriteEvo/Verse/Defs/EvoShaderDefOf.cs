using RimWorld;
using Verse;

namespace SpriteEvo
{
    // SpriteEvo 内置骨骼着色器 DefOf，对应 Main/1.7/Defs/EvoShaders.xml（无后缀为 PMA，直通统一加 Straight）。
    [DefOf]
    public static class EvoShaderDefOf
    {
        public static ShaderDef SpriteEvo_Skeleton;
        public static ShaderDef SpriteEvo_SkeletonStraight;
        public static ShaderDef SpriteEvo_SkeletonAdditive;
        public static ShaderDef SpriteEvo_SkeletonAdditiveStraight;
        public static ShaderDef SpriteEvo_SkeletonMultiply;
        public static ShaderDef SpriteEvo_SkeletonMultiplyStraight;
        public static ShaderDef SpriteEvo_SkeletonScreen;
        public static ShaderDef SpriteEvo_SkeletonScreenStraight;

        public static ShaderDef SpriteEvo_SkeletonDepthMask;

        public static ShaderDef SpriteEvo_SkeletonDepthCutout;
        public static ShaderDef SpriteEvo_SkeletonDepthCutoutStraight;
        public static ShaderDef SpriteEvo_SkeletonDepthCutoutAdditive;
        public static ShaderDef SpriteEvo_SkeletonDepthCutoutAdditiveStraight;
        public static ShaderDef SpriteEvo_SkeletonDepthCutoutMultiply;
        public static ShaderDef SpriteEvo_SkeletonDepthCutoutMultiplyStraight;
        public static ShaderDef SpriteEvo_SkeletonDepthCutoutScreen;
        public static ShaderDef SpriteEvo_SkeletonDepthCutoutScreenStraight;

        public static ShaderDef SpriteEvo_SkeletonFill;
        public static ShaderDef SpriteEvo_SkeletonFillStraight;
        public static ShaderDef SpriteEvo_SkeletonOutline;
        public static ShaderDef SpriteEvo_SkeletonOutlineOnly;

        public static ShaderDef SpriteEvo_SkeletonTintBlack;
        public static ShaderDef SpriteEvo_SkeletonTintBlackStraight;
        public static ShaderDef SpriteEvo_SkeletonTintBlackAdditive;
        public static ShaderDef SpriteEvo_SkeletonTintBlackAdditiveStraight;
        public static ShaderDef SpriteEvo_SkeletonTintBlackMultiply;
        public static ShaderDef SpriteEvo_SkeletonTintBlackMultiplyStraight;
        public static ShaderDef SpriteEvo_SkeletonTintBlackScreen;
        public static ShaderDef SpriteEvo_SkeletonTintBlackScreenStraight;

        static EvoShaderDefOf()
        {
            DefOfHelper.EnsureInitializedInCtor(typeof(EvoShaderDefOf));
        }
    }
}
