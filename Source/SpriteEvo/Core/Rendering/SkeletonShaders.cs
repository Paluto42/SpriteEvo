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

        public static Shader Normal
        {
            get => GetOrLoad(ref normal, "SpriteEvo_Skeleton");
            internal set => normal = value;
        }

        public static Shader NormalStraight
        {
            get => GetOrLoad(ref normalStraight, "SpriteEvo_SkeletonStraight");
            internal set => normalStraight = value;
        }

        public static Shader Additive
        {
            get => GetOrLoad(ref additive, "SpriteEvo_SkeletonAdditive");
            internal set => additive = value;
        }

        public static Shader AdditiveStraight
        {
            get => GetOrLoad(ref additiveStraight, "SpriteEvo_SkeletonAdditiveStraight");
            internal set => additiveStraight = value;
        }

        public static Shader Multiply
        {
            get => GetOrLoad(ref multiply, "SpriteEvo_SkeletonMultiply");
            internal set => multiply = value;
        }

        public static Shader MultiplyStraight
        {
            get => GetOrLoad(ref multiplyStraight, "SpriteEvo_SkeletonMultiplyStraight");
            internal set => multiplyStraight = value;
        }

        public static Shader Screen
        {
            get => GetOrLoad(ref screen, "SpriteEvo_SkeletonScreen");
            internal set => screen = value;
        }

        public static Shader ScreenStraight
        {
            get => GetOrLoad(ref screenStraight, "SpriteEvo_SkeletonScreenStraight");
            internal set => screenStraight = value;
        }

        public static Shader DepthMask
        {
            get => GetOrLoad(ref depthMask, "SpriteEvo_SkeletonDepthMask");
            internal set => depthMask = value;
        }

        public static Shader DepthCutout
        {
            get => GetOrLoad(ref depthCutout, "SpriteEvo_SkeletonDepthCutout");
            internal set => depthCutout = value;
        }

        public static Shader DepthCutoutStraight
        {
            get => GetOrLoad(ref depthCutoutStraight, "SpriteEvo_SkeletonDepthCutoutStraight");
            internal set => depthCutoutStraight = value;
        }

        public static Shader DepthCutoutAdditive
        {
            get => GetOrLoad(ref depthCutoutAdditive, "SpriteEvo_SkeletonDepthCutoutAdditive");
            internal set => depthCutoutAdditive = value;
        }

        public static Shader DepthCutoutAdditiveStraight
        {
            get => GetOrLoad(ref depthCutoutAdditiveStraight, "SpriteEvo_SkeletonDepthCutoutAdditiveStraight");
            internal set => depthCutoutAdditiveStraight = value;
        }

        public static Shader DepthCutoutMultiply
        {
            get => GetOrLoad(ref depthCutoutMultiply, "SpriteEvo_SkeletonDepthCutoutMultiply");
            internal set => depthCutoutMultiply = value;
        }

        public static Shader DepthCutoutMultiplyStraight
        {
            get => GetOrLoad(ref depthCutoutMultiplyStraight, "SpriteEvo_SkeletonDepthCutoutMultiplyStraight");
            internal set => depthCutoutMultiplyStraight = value;
        }

        public static Shader DepthCutoutScreen
        {
            get => GetOrLoad(ref depthCutoutScreen, "SpriteEvo_SkeletonDepthCutoutScreen");
            internal set => depthCutoutScreen = value;
        }

        public static Shader DepthCutoutScreenStraight
        {
            get => GetOrLoad(ref depthCutoutScreenStraight, "SpriteEvo_SkeletonDepthCutoutScreenStraight");
            internal set => depthCutoutScreenStraight = value;
        }

        public static Shader Fill
        {
            get => GetOrLoad(ref fill, "SpriteEvo_SkeletonFill");
            internal set => fill = value;
        }

        public static Shader FillStraight
        {
            get => GetOrLoad(ref fillStraight, "SpriteEvo_SkeletonFillStraight");
            internal set => fillStraight = value;
        }

        public static Shader Outline
        {
            get => GetOrLoad(ref outline, "SpriteEvo_SkeletonOutline");
            internal set => outline = value;
        }

        public static Shader OutlineOnly
        {
            get => GetOrLoad(ref outlineOnly, "SpriteEvo_SkeletonOutlineOnly");
            internal set => outlineOnly = value;
        }

        public static Shader TintBlack
        {
            get => GetOrLoad(ref tintBlack, "SpriteEvo_SkeletonTintBlack");
            internal set => tintBlack = value;
        }

        public static Shader TintBlackStraight
        {
            get => GetOrLoad(ref tintBlackStraight, "SpriteEvo_SkeletonTintBlackStraight");
            internal set => tintBlackStraight = value;
        }

        public static Shader TintBlackAdditive
        {
            get => GetOrLoad(ref tintBlackAdditive, "SpriteEvo_SkeletonTintBlackAdditive");
            internal set => tintBlackAdditive = value;
        }

        public static Shader TintBlackAdditiveStraight
        {
            get => GetOrLoad(ref tintBlackAdditiveStraight, "SpriteEvo_SkeletonTintBlackAdditiveStraight");
            internal set => tintBlackAdditiveStraight = value;
        }

        public static Shader TintBlackMultiply
        {
            get => GetOrLoad(ref tintBlackMultiply, "SpriteEvo_SkeletonTintBlackMultiply");
            internal set => tintBlackMultiply = value;
        }

        public static Shader TintBlackMultiplyStraight
        {
            get => GetOrLoad(ref tintBlackMultiplyStraight, "SpriteEvo_SkeletonTintBlackMultiplyStraight");
            internal set => tintBlackMultiplyStraight = value;
        }

        public static Shader TintBlackScreen
        {
            get => GetOrLoad(ref tintBlackScreen, "SpriteEvo_SkeletonTintBlackScreen");
            internal set => tintBlackScreen = value;
        }

        public static Shader TintBlackScreenStraight
        {
            get => GetOrLoad(ref tintBlackScreenStraight, "SpriteEvo_SkeletonTintBlackScreenStraight");
            internal set => tintBlackScreenStraight = value;
        }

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

        static Shader GetOrLoad(ref Shader cached, string shaderName)
        {
            if (cached == null)
            {
                cached = ShaderDatabase.LoadShader(shaderName);
            }

            return cached;
        }
    }
}
