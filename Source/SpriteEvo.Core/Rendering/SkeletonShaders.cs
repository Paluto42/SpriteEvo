using SpriteEvo.Runtime;
using UnityEngine;
using Verse;

namespace SpriteEvo.Rendering
{
    // 内置着色器表；由启动阶段从 EvoShaderDefOf 绑定。
    [StaticConstructorOnStartup]
    public static class SkeletonShaders
    {
        static Shader straight;
        static Shader premultiplied;
        static Shader additive;
        static Shader additivePma;
        static Shader multiply;
        static Shader multiplyStraight;
        static Shader screen;
        static Shader screenStraight;

        static Shader depthMask;

        static Shader depthCutoutStraight;
        static Shader depthCutoutPremultiplied;
        static Shader depthCutoutAdditive;
        static Shader depthCutoutAdditivePma;
        static Shader depthCutoutMultiply;
        static Shader depthCutoutMultiplyStraight;
        static Shader depthCutoutScreen;
        static Shader depthCutoutScreenStraight;

        static Shader fillStraight;
        static Shader fillPremultiplied;
        static Shader outline;
        static Shader outlineOnly;

        static Shader tintBlackStraight;
        static Shader tintBlackPremultiplied;
        static Shader tintBlackAdditive;
        static Shader tintBlackAdditivePma;
        static Shader tintBlackMultiply;
        static Shader tintBlackMultiplyStraight;
        static Shader tintBlackScreen;
        static Shader tintBlackScreenStraight;

        public static Shader Straight
        {
            get => GetOrLoad(ref straight, "SpriteEvo_Straight");
            internal set => straight = value;
        }

        public static Shader Premultiplied
        {
            get => GetOrLoad(ref premultiplied, "SpriteEvo_Premultiplied");
            internal set => premultiplied = value;
        }

        public static Shader Additive
        {
            get => GetOrLoad(ref additive, "SpriteEvo_Additive");
            internal set => additive = value;
        }

        public static Shader AdditivePMA
        {
            get => GetOrLoad(ref additivePma, "SpriteEvo_AdditivePMA");
            internal set => additivePma = value;
        }

        public static Shader Multiply
        {
            get => GetOrLoad(ref multiply, "SpriteEvo_Multiply");
            internal set => multiply = value;
        }

        public static Shader MultiplyStraight
        {
            get => GetOrLoad(ref multiplyStraight, "SpriteEvo_MultiplyStraight");
            internal set => multiplyStraight = value;
        }

        public static Shader Screen
        {
            get => GetOrLoad(ref screen, "SpriteEvo_Screen");
            internal set => screen = value;
        }

        public static Shader ScreenStraight
        {
            get => GetOrLoad(ref screenStraight, "SpriteEvo_ScreenStraight");
            internal set => screenStraight = value;
        }

        public static Shader DepthMask
        {
            get => GetOrLoad(ref depthMask, "SpriteEvo_DepthMask");
            internal set => depthMask = value;
        }

        public static Shader DepthCutoutStraight
        {
            get => GetOrLoad(ref depthCutoutStraight, "SpriteEvo_DepthCutoutStraight");
            internal set => depthCutoutStraight = value;
        }

        public static Shader DepthCutoutPremultiplied
        {
            get => GetOrLoad(ref depthCutoutPremultiplied, "SpriteEvo_DepthCutoutPremultiplied");
            internal set => depthCutoutPremultiplied = value;
        }

        public static Shader DepthCutoutAdditive
        {
            get => GetOrLoad(ref depthCutoutAdditive, "SpriteEvo_DepthCutoutAdditive");
            internal set => depthCutoutAdditive = value;
        }

        public static Shader DepthCutoutAdditivePMA
        {
            get => GetOrLoad(ref depthCutoutAdditivePma, "SpriteEvo_DepthCutoutAdditivePMA");
            internal set => depthCutoutAdditivePma = value;
        }

        public static Shader DepthCutoutMultiply
        {
            get => GetOrLoad(ref depthCutoutMultiply, "SpriteEvo_DepthCutoutMultiply");
            internal set => depthCutoutMultiply = value;
        }

        public static Shader DepthCutoutMultiplyStraight
        {
            get => GetOrLoad(ref depthCutoutMultiplyStraight, "SpriteEvo_DepthCutoutMultiplyStraight");
            internal set => depthCutoutMultiplyStraight = value;
        }

        public static Shader DepthCutoutScreen
        {
            get => GetOrLoad(ref depthCutoutScreen, "SpriteEvo_DepthCutoutScreen");
            internal set => depthCutoutScreen = value;
        }

        public static Shader DepthCutoutScreenStraight
        {
            get => GetOrLoad(ref depthCutoutScreenStraight, "SpriteEvo_DepthCutoutScreenStraight");
            internal set => depthCutoutScreenStraight = value;
        }

        public static Shader FillStraight
        {
            get => GetOrLoad(ref fillStraight, "SpriteEvo_FillStraight");
            internal set => fillStraight = value;
        }

        public static Shader FillPremultiplied
        {
            get => GetOrLoad(ref fillPremultiplied, "SpriteEvo_FillPremultiplied");
            internal set => fillPremultiplied = value;
        }

        public static Shader Outline
        {
            get => GetOrLoad(ref outline, "SpriteEvo_Outline");
            internal set => outline = value;
        }

        public static Shader OutlineOnly
        {
            get => GetOrLoad(ref outlineOnly, "SpriteEvo_OutlineOnly");
            internal set => outlineOnly = value;
        }

        public static Shader TintBlackStraight
        {
            get => GetOrLoad(ref tintBlackStraight, "SpriteEvo_TintBlackStraight");
            internal set => tintBlackStraight = value;
        }

        public static Shader TintBlackPremultiplied
        {
            get => GetOrLoad(ref tintBlackPremultiplied, "SpriteEvo_TintBlackPremultiplied");
            internal set => tintBlackPremultiplied = value;
        }

        public static Shader TintBlackAdditive
        {
            get => GetOrLoad(ref tintBlackAdditive, "SpriteEvo_TintBlackAdditive");
            internal set => tintBlackAdditive = value;
        }

        public static Shader TintBlackAdditivePMA
        {
            get => GetOrLoad(ref tintBlackAdditivePma, "SpriteEvo_TintBlackAdditivePMA");
            internal set => tintBlackAdditivePma = value;
        }

        public static Shader TintBlackMultiply
        {
            get => GetOrLoad(ref tintBlackMultiply, "SpriteEvo_TintBlackMultiply");
            internal set => tintBlackMultiply = value;
        }

        public static Shader TintBlackMultiplyStraight
        {
            get => GetOrLoad(ref tintBlackMultiplyStraight, "SpriteEvo_TintBlackMultiplyStraight");
            internal set => tintBlackMultiplyStraight = value;
        }

        public static Shader TintBlackScreen
        {
            get => GetOrLoad(ref tintBlackScreen, "SpriteEvo_TintBlackScreen");
            internal set => tintBlackScreen = value;
        }

        public static Shader TintBlackScreenStraight
        {
            get => GetOrLoad(ref tintBlackScreenStraight, "SpriteEvo_TintBlackScreenStraight");
            internal set => tintBlackScreenStraight = value;
        }

        public static Shader ResolveTintBlack(SkeletonBlendMode blendMode, bool premultipliedAlpha)
        {
            return blendMode switch
            {
                SkeletonBlendMode.Additive => premultipliedAlpha ? TintBlackAdditivePMA : TintBlackAdditive,
                SkeletonBlendMode.Multiply => premultipliedAlpha ? TintBlackMultiply : TintBlackMultiplyStraight,
                SkeletonBlendMode.Screen => premultipliedAlpha ? TintBlackScreen : TintBlackScreenStraight,
                _ => premultipliedAlpha ? TintBlackPremultiplied : TintBlackStraight
            };
        }

        public static Shader Resolve(SkeletonBlendMode blendMode, bool premultipliedAlpha, bool frontToBackDepth)
        {
            if (frontToBackDepth)
            {
                return blendMode switch
                {
                    SkeletonBlendMode.Additive => premultipliedAlpha ? DepthCutoutAdditivePMA : DepthCutoutAdditive,
                    SkeletonBlendMode.Multiply => premultipliedAlpha ? DepthCutoutMultiply : DepthCutoutMultiplyStraight,
                    SkeletonBlendMode.Screen => premultipliedAlpha ? DepthCutoutScreen : DepthCutoutScreenStraight,
                    _ => premultipliedAlpha ? DepthCutoutPremultiplied : DepthCutoutStraight
                };
            }

            return blendMode switch
            {
                SkeletonBlendMode.Additive => premultipliedAlpha ? AdditivePMA : Additive,
                SkeletonBlendMode.Multiply => premultipliedAlpha ? Multiply : MultiplyStraight,
                SkeletonBlendMode.Screen => premultipliedAlpha ? Screen : ScreenStraight,
                _ => premultipliedAlpha ? Premultiplied : Straight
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
