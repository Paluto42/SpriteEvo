using SpriteEvo.Rendering;
using System;
using UnityEngine;

namespace SpriteEvo.Runtime
{
    public enum SkeletonRenderOrderMode : byte
    {
        Normal = 0,
        // Normal 段反向写深度防内部槽位叠色；非 Normal 段不写深度但受深度裁剪。
        FrontToBackDepth = 1
    }

    public readonly struct SkeletonRenderEffect
    {
        static readonly SkeletonRenderEffect DefaultEnabled = new()
        {
            Enabled = true,
            RenderOrder = SkeletonRenderOrderMode.Normal,
            AlphaCutoff = 0.25f,
            FillColor = Color.white,
            OutlineColor = Color.white,
            OutlineAlphaCutoff = 0.15f
        };

        public static SkeletonRenderEffect None => default;

        public bool Enabled { get; private init; }

        public SkeletonRenderOrderMode RenderOrder { get; private init; }

        public float AlphaCutoff { get; private init; }

        public Shader NormalStraightShader { get; private init; }

        public Shader NormalPremultipliedShader { get; private init; }

        public Shader NonNormalShader { get; private init; }

        public Color FillColor { get; private init; }

        public float FillPhase { get; private init; }

        public bool HasOutline { get; private init; }

        internal bool IsOutlineOnly { get; private init; }

        public Color OutlineColor { get; private init; }

        public float OutlineWidth { get; private init; }

        public float OutlineAlphaCutoff { get; private init; }

        public Shader OutlineShader { get; private init; }

        // MaskTexture 与 ConfigureProperties 不随存档持久化，读档后需重新绑定。
        public Texture2D MaskTexture { get; private init; }

        public Action<MaterialPropertyBlock, Shader> ConfigureProperties { get; private init; }

        // 为 true 时表示临时渲染效果（如受击闪白），存档时不会持久化到组件数据中。
        public bool Transient { get; private init; }

        static float NormalizeCutoff(float value, float fallback)
        {
            return float.IsFinite(value) ? Mathf.Clamp(value, 0.001f, 0.999f) : fallback;
        }

        static float NormalizeFillPhase(float value)
        {
            return float.IsFinite(value) ? Mathf.Clamp01(value) : 0f;
        }

        static float NormalizeOutlineWidth(float value)
        {
            return float.IsFinite(value) ? Mathf.Clamp(value, 0f, 16f) : 0f;
        }

        public static SkeletonRenderEffect CreateAntiOverlapFade(float alphaCutoff)
        {
            return DefaultEnabled with
            {
                RenderOrder = SkeletonRenderOrderMode.FrontToBackDepth,
                AlphaCutoff = NormalizeCutoff(alphaCutoff, 0.25f)
            };
        }

        public static SkeletonRenderEffect CreateFill(Color fillColor, float fillPhase)
        {
            return DefaultEnabled with
            {
                FillColor = fillColor,
                FillPhase = NormalizeFillPhase(fillPhase)
            };
        }

        public static SkeletonRenderEffect CreateOutline(Color outlineColor, float outlineWidth)
        {
            return CreateOutline(outlineColor, outlineWidth, 0.15f);
        }

        public static SkeletonRenderEffect CreateOutline(Color outlineColor, float outlineWidth, float outlineAlphaCutoff)
        {
            float width = NormalizeOutlineWidth(outlineWidth);
            return DefaultEnabled with
            {
                HasOutline = width > 0f,
                OutlineColor = outlineColor,
                OutlineWidth = width,
                OutlineAlphaCutoff = NormalizeCutoff(outlineAlphaCutoff, 0.15f)
            };
        }

        // 仅输出描边轮廓：仅绘制 Normal 段并使用 OutlineOnly 着色器，跳过非 Normal 混合段且不启用额外描边段。
        public static SkeletonRenderEffect CreateOutlineOnly(Color outlineColor, float outlineWidth, float outlineAlphaCutoff)
        {
            Shader outlineOnly = SkeletonShaders.OutlineOnly;
            return DefaultEnabled with
            {
                IsOutlineOnly = true,
                NormalStraightShader = outlineOnly,
                NormalPremultipliedShader = outlineOnly,
                OutlineColor = outlineColor,
                OutlineWidth = NormalizeOutlineWidth(outlineWidth),
                OutlineAlphaCutoff = NormalizeCutoff(outlineAlphaCutoff, 0.15f)
            };
        }

        public static SkeletonRenderEffect CreateCustom(
            SkeletonRenderOrderMode renderOrder,
            float alphaCutoff,
            Shader normalStraightShader,
            Shader normalPremultipliedShader,
            Shader nonNormalShader,
            Texture2D maskTexture,
            Action<MaterialPropertyBlock, Shader> configureProperties)
        {
            return DefaultEnabled with
            {
                RenderOrder = renderOrder,
                AlphaCutoff = NormalizeCutoff(alphaCutoff, 0.25f),
                NormalStraightShader = normalStraightShader,
                NormalPremultipliedShader = normalPremultipliedShader,
                NonNormalShader = nonNormalShader,
                MaskTexture = maskTexture,
                ConfigureProperties = configureProperties
            };
        }

        public SkeletonRenderEffect WithFill(Color fillColor, float fillPhase)
        {
            SkeletonRenderEffect source = Enabled ? this : DefaultEnabled;
            return source with
            {
                FillColor = fillColor,
                FillPhase = NormalizeFillPhase(fillPhase)
            };
        }

        public SkeletonRenderEffect WithOutline(Color outlineColor, float outlineWidth, float outlineAlphaCutoff)
        {
            SkeletonRenderEffect source = Enabled ? this : DefaultEnabled;
            float width = NormalizeOutlineWidth(outlineWidth);
            return source with
            {
                HasOutline = width > 0f,
                OutlineColor = outlineColor,
                OutlineWidth = width,
                OutlineAlphaCutoff = NormalizeCutoff(outlineAlphaCutoff, 0.15f)
            };
        }

        // 返回当前渲染效果的瞬态副本，存档时自动跳过，适用于受击闪白等短时特效。
        public SkeletonRenderEffect AsTransient()
        {
            if (!Enabled || Transient) return this;

            return this with { Transient = true };
        }

        public SkeletonRenderEffect WithOutlineShader(Shader outlineShader)
        {
            return this with { OutlineShader = outlineShader };
        }

        public static SkeletonRenderEffect CreateFull(
            SkeletonRenderOrderMode renderOrder,
            float alphaCutoff,
            Shader normalStraightShader,
            Shader normalPremultipliedShader,
            Shader nonNormalShader,
            Color fillColor,
            float fillPhase,
            bool hasOutline,
            Color outlineColor,
            float outlineWidth,
            float outlineAlphaCutoff,
            Shader outlineShader)
        {
            float width = NormalizeOutlineWidth(outlineWidth);
            return DefaultEnabled with
            {
                RenderOrder = renderOrder,
                AlphaCutoff = NormalizeCutoff(alphaCutoff, 0.25f),
                NormalStraightShader = normalStraightShader,
                NormalPremultipliedShader = normalPremultipliedShader,
                NonNormalShader = nonNormalShader,
                FillColor = fillColor,
                FillPhase = NormalizeFillPhase(fillPhase),
                HasOutline = hasOutline && width > 0f,
                OutlineColor = outlineColor,
                OutlineWidth = width,
                OutlineAlphaCutoff = NormalizeCutoff(outlineAlphaCutoff, 0.15f),
                OutlineShader = outlineShader
            };
        }
    }

    public interface ISkeletonRenderEffectController
    {
        SkeletonRenderEffect MapEffect { get; }

        bool SetMapEffect(SkeletonRenderEffect effect);

        void ClearMapEffect();
    }
}
