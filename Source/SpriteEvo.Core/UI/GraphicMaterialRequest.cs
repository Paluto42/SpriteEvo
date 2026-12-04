using SpriteEvo.Runtime;
using UnityEngine;
using Waylith.Rendering;
using WaylithShader = Waylith.Rendering.Shader;

namespace SpriteEvo.UI
{
    /// <summary>原生 Waylith UI 按材质段解析自定义着色器与参数时的上下文。</summary>
    public readonly struct GraphicMaterialRequest
    {
        public Rect GuiRect { get; }
        public Vector2 DeviceMin { get; }
        public Vector2 DeviceMax { get; }
        public SkeletonBlendMode BlendMode { get; }
        public bool PremultipliedAlpha { get; }
        public Color32 DarkColor { get; }
        public float Grayscale { get; }

        public GraphicMaterialRequest(
            Rect guiRect,
            Vector2 deviceMin,
            Vector2 deviceMax,
            SkeletonBlendMode blendMode,
            bool premultipliedAlpha,
            Color32 darkColor,
            float grayscale)
        {
            GuiRect = guiRect;
            DeviceMin = deviceMin;
            DeviceMax = deviceMax;
            BlendMode = blendMode;
            PremultipliedAlpha = premultipliedAlpha;
            DarkColor = darkColor;
            Grayscale = grayscale;
        }
    }

    /// <summary>原生 Waylith UI 材质段着色自定义回调；返回 false 或空着色器时该段自动回退到内置着色器。</summary>
    public delegate bool ResolveGraphicMaterial<T>(
        T target,
        in GraphicMaterialRequest request,
        out WaylithShader shader,
        out MaterialUniformBytes uniforms);
}
