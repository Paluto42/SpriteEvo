using SpriteEvo.Runtime;
using UnityEngine;
using Verse;

namespace SpriteEvo.Rendering
{
    // 内置着色器表（无后缀为 PMA，直通统一加 Straight）；由启动阶段从 EvoShaderDefOf 绑定。
    [StaticConstructorOnStartup]
    public static class SkeletonShaders
    {
        static Shader normal;
        static Shader normalStraight;
        static Shader additive;
        static Shader additiveStraight;
        static Shader multiply;
        static Shader multiplyStraight;
        static Shader screen;
        static Shader screenStraight;

        static Shader depthMask;

        static Shader depthCutout;
        static Shader depthCutoutStraight;
        static Shader depthCutoutAdditive;
        static Shader depthCutoutAdditiveStraight;
        static Shader depthCutoutMultiply;
        static Shader depthCutoutMultiplyStraight;
        static Shader depthCutoutScreen;
        static Shader depthCutoutScreenStraight;

        static Shader fill;
        static Shader fillStraight;
        static Shader outline;
        static Shader outlineOnly;

        static Shader tintBlack;
        static Shader tintBlackStraight;
        static Shader tintBlackAdditive;
        static Shader tintBlackAdditiveStraight;
        static Shader tintBlackMultiply;
        static Shader tintBlackMultiplyStraight;
        static Shader tintBlackScreen;
        static Shader tintBlackScreenStraight;

        public static Shader Normal => GetOrLoad(ref normal, EvoShaderDefOf.SpriteEvo_Skeleton, "SpriteEvo_Skeleton");
        public static Shader NormalStraight => GetOrLoad(ref normalStraight, EvoShaderDefOf.SpriteEvo_SkeletonStraight, "SpriteEvo_SkeletonStraight");
        public static Shader Additive => GetOrLoad(ref additive, EvoShaderDefOf.SpriteEvo_SkeletonAdditive, "SpriteEvo_SkeletonAdditive");
        public static Shader AdditiveStraight => GetOrLoad(ref additiveStraight, EvoShaderDefOf.SpriteEvo_SkeletonAdditiveStraight, "SpriteEvo_SkeletonAdditiveStraight");
        public static Shader Multiply => GetOrLoad(ref multiply, EvoShaderDefOf.SpriteEvo_SkeletonMultiply, "SpriteEvo_SkeletonMultiply");
        public static Shader MultiplyStraight => GetOrLoad(ref multiplyStraight, EvoShaderDefOf.SpriteEvo_SkeletonMultiplyStraight, "SpriteEvo_SkeletonMultiplyStraight");
        public static Shader Screen => GetOrLoad(ref screen, EvoShaderDefOf.SpriteEvo_SkeletonScreen, "SpriteEvo_SkeletonScreen");
        public static Shader ScreenStraight => GetOrLoad(ref screenStraight, EvoShaderDefOf.SpriteEvo_SkeletonScreenStraight, "SpriteEvo_SkeletonScreenStraight");

        public static Shader DepthMask => GetOrLoad(ref depthMask, EvoShaderDefOf.SpriteEvo_SkeletonDepthMask, "SpriteEvo_SkeletonDepthMask");

        public static Shader DepthCutout => GetOrLoad(ref depthCutout, EvoShaderDefOf.SpriteEvo_SkeletonDepthCutout, "SpriteEvo_SkeletonDepthCutout");
        public static Shader DepthCutoutStraight => GetOrLoad(ref depthCutoutStraight, EvoShaderDefOf.SpriteEvo_SkeletonDepthCutoutStraight, "SpriteEvo_SkeletonDepthCutoutStraight");
        public static Shader DepthCutoutAdditive => GetOrLoad(ref depthCutoutAdditive, EvoShaderDefOf.SpriteEvo_SkeletonDepthCutoutAdditive, "SpriteEvo_SkeletonDepthCutoutAdditive");
        public static Shader DepthCutoutAdditiveStraight => GetOrLoad(ref depthCutoutAdditiveStraight, EvoShaderDefOf.SpriteEvo_SkeletonDepthCutoutAdditiveStraight, "SpriteEvo_SkeletonDepthCutoutAdditiveStraight");
        public static Shader DepthCutoutMultiply => GetOrLoad(ref depthCutoutMultiply, EvoShaderDefOf.SpriteEvo_SkeletonDepthCutoutMultiply, "SpriteEvo_SkeletonDepthCutoutMultiply");
        public static Shader DepthCutoutMultiplyStraight => GetOrLoad(ref depthCutoutMultiplyStraight, EvoShaderDefOf.SpriteEvo_SkeletonDepthCutoutMultiplyStraight, "SpriteEvo_SkeletonDepthCutoutMultiplyStraight");
        public static Shader DepthCutoutScreen => GetOrLoad(ref depthCutoutScreen, EvoShaderDefOf.SpriteEvo_SkeletonDepthCutoutScreen, "SpriteEvo_SkeletonDepthCutoutScreen");
        public static Shader DepthCutoutScreenStraight => GetOrLoad(ref depthCutoutScreenStraight, EvoShaderDefOf.SpriteEvo_SkeletonDepthCutoutScreenStraight, "SpriteEvo_SkeletonDepthCutoutScreenStraight");

        public static Shader Fill => GetOrLoad(ref fill, EvoShaderDefOf.SpriteEvo_SkeletonFill, "SpriteEvo_SkeletonFill");
        public static Shader FillStraight => GetOrLoad(ref fillStraight, EvoShaderDefOf.SpriteEvo_SkeletonFillStraight, "SpriteEvo_SkeletonFillStraight");
        public static Shader Outline => GetOrLoad(ref outline, EvoShaderDefOf.SpriteEvo_SkeletonOutline, "SpriteEvo_SkeletonOutline");
        public static Shader OutlineOnly => GetOrLoad(ref outlineOnly, EvoShaderDefOf.SpriteEvo_SkeletonOutlineOnly, "SpriteEvo_SkeletonOutlineOnly");

        public static Shader TintBlack => GetOrLoad(ref tintBlack, EvoShaderDefOf.SpriteEvo_SkeletonTintBlack, "SpriteEvo_SkeletonTintBlack");
        public static Shader TintBlackStraight => GetOrLoad(ref tintBlackStraight, EvoShaderDefOf.SpriteEvo_SkeletonTintBlackStraight, "SpriteEvo_SkeletonTintBlackStraight");
        public static Shader TintBlackAdditive => GetOrLoad(ref tintBlackAdditive, EvoShaderDefOf.SpriteEvo_SkeletonTintBlackAdditive, "SpriteEvo_SkeletonTintBlackAdditive");
        public static Shader TintBlackAdditiveStraight => GetOrLoad(ref tintBlackAdditiveStraight, EvoShaderDefOf.SpriteEvo_SkeletonTintBlackAdditiveStraight, "SpriteEvo_SkeletonTintBlackAdditiveStraight");
        public static Shader TintBlackMultiply => GetOrLoad(ref tintBlackMultiply, EvoShaderDefOf.SpriteEvo_SkeletonTintBlackMultiply, "SpriteEvo_SkeletonTintBlackMultiply");
        public static Shader TintBlackMultiplyStraight => GetOrLoad(ref tintBlackMultiplyStraight, EvoShaderDefOf.SpriteEvo_SkeletonTintBlackMultiplyStraight, "SpriteEvo_SkeletonTintBlackMultiplyStraight");
        public static Shader TintBlackScreen => GetOrLoad(ref tintBlackScreen, EvoShaderDefOf.SpriteEvo_SkeletonTintBlackScreen, "SpriteEvo_SkeletonTintBlackScreen");
        public static Shader TintBlackScreenStraight => GetOrLoad(ref tintBlackScreenStraight, EvoShaderDefOf.SpriteEvo_SkeletonTintBlackScreenStraight, "SpriteEvo_SkeletonTintBlackScreenStraight");

        public static Shader ResolveTintBlack(SkeletonBlendMode blendMode, bool premultipliedAlpha)
        {
            return blendMode switch
            {
                SkeletonBlendMode.Additive => premultipliedAlpha ? TintBlackAdditive : TintBlackAdditiveStraight,
                SkeletonBlendMode.Multiply => premultipliedAlpha ? TintBlackMultiply : TintBlackMultiplyStraight,
                SkeletonBlendMode.Screen => premultipliedAlpha ? TintBlackScreen : TintBlackScreenStraight,
                _ => premultipliedAlpha ? TintBlack : TintBlackStraight
            };
        }

        public static Shader Resolve(SkeletonBlendMode blendMode, bool premultipliedAlpha, bool frontToBackDepth)
        {
            if (frontToBackDepth)
            {
                return blendMode switch
                {
                    SkeletonBlendMode.Additive => premultipliedAlpha ? DepthCutoutAdditive : DepthCutoutAdditiveStraight,
                    SkeletonBlendMode.Multiply => premultipliedAlpha ? DepthCutoutMultiply : DepthCutoutMultiplyStraight,
                    SkeletonBlendMode.Screen => premultipliedAlpha ? DepthCutoutScreen : DepthCutoutScreenStraight,
                    _ => premultipliedAlpha ? DepthCutout : DepthCutoutStraight
                };
            }

            return blendMode switch
            {
                SkeletonBlendMode.Additive => premultipliedAlpha ? Additive : AdditiveStraight,
                SkeletonBlendMode.Multiply => premultipliedAlpha ? Multiply : MultiplyStraight,
                SkeletonBlendMode.Screen => premultipliedAlpha ? Screen : ScreenStraight,
                _ => premultipliedAlpha ? Normal : NormalStraight
            };
        }

        internal static void ResetCache()
        {
            normal = null;
            normalStraight = null;
            additive = null;
            additiveStraight = null;
            multiply = null;
            multiplyStraight = null;
            screen = null;
            screenStraight = null;
            depthMask = null;
            depthCutout = null;
            depthCutoutStraight = null;
            depthCutoutAdditive = null;
            depthCutoutAdditiveStraight = null;
            depthCutoutMultiply = null;
            depthCutoutMultiplyStraight = null;
            depthCutoutScreen = null;
            depthCutoutScreenStraight = null;
            fill = null;
            fillStraight = null;
            outline = null;
            outlineOnly = null;
            tintBlack = null;
            tintBlackStraight = null;
            tintBlackAdditive = null;
            tintBlackAdditiveStraight = null;
            tintBlackMultiply = null;
            tintBlackMultiplyStraight = null;
            tintBlackScreen = null;
            tintBlackScreenStraight = null;
        }

        static Shader GetOrLoad(ref Shader cached, ShaderDef shaderDef, string shaderName)
        {
            if (cached == null)
            {
                Shader fromDef = shaderDef?.Shader;
                cached = fromDef != null ? fromDef : ShaderDatabase.LoadShader(shaderName);
            }

            return cached;
        }
    }
}
