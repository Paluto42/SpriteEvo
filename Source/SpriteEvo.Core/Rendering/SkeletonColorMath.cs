using UnityEngine;

namespace SpriteEvo.Rendering
{
    // Spine 渲染通用的颜色预乘、相乘与有限性校验工具。
    public static class SkeletonColorMath
    {
        // 将直通颜色的 RGB 通道按 Alpha 预乘，用于预乘 Alpha 着色器提交。
        public static Color Premultiply(in Color tint)
        {
            return new Color(tint.r * tint.a, tint.g * tint.a, tint.b * tint.a, tint.a);
        }

        // 按需将颜色按 Alpha 预乘后再与材质基色逐通道相乘。
        public static Color ResolveMaterialTint(in Color tint, in Color baseMaterialColor, bool premultiplied)
        {
            Color resolved = premultiplied ? Premultiply(in tint) : tint;
            return Multiply(in resolved, in baseMaterialColor);
        }

        // 计算两个颜色的逐通道乘积。
        public static Color Multiply(in Color left, in Color right)
        {
            return new Color(left.r * right.r, left.g * right.g, left.b * right.b, left.a * right.a);
        }

        // 判断颜色四个通道是否均为有限数值。
        public static bool IsFinite(in Color color)
        {
            return
                float.IsFinite(color.r) &&
                float.IsFinite(color.g) &&
                float.IsFinite(color.b) &&
                float.IsFinite(color.a);
        }
    }
}
