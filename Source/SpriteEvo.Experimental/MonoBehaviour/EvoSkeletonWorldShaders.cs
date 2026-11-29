#if RIMWORLD_1_7
using System;
using global::RimUnity;
using SpriteEvo.Rendering;
using SpriteEvo.Runtime;
using CoreShader = UnityEngine.Shader;

namespace SpriteEvo.Experimental.RimUnity;

static class EvoSkeletonWorldShaders
{
    public static Shader Get(SkeletonBlendMode mode, bool pma, bool hasDarkColor)
    {
        CoreShader source = hasDarkColor
            ? SkeletonShaders.ResolveTintBlack(mode, pma)
            : SkeletonShaders.Resolve(mode, pma, false);
        if (source == null) throw new InvalidOperationException($"未加载骨架地图着色器：{mode}，PMA={pma}，暗色={hasDarkColor}。");
        Shader shader = Shader.Find(source.name);
        if (shader == null) throw new InvalidOperationException($"Waylith 未登记地图着色器 {source.name}。");
        return shader;
    }
}
#endif
