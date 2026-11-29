#if RIMWORLD_1_7
using SpriteEvo.Runtime;
using System;
using System.Collections.Generic;
using Waylith.Rendering;
using UiShader = global::RimUnity.Shader;

namespace SpriteEvo.Experimental.RimUnity
{
    internal static class EvoSkeletonGraphicShaders
    {
        static readonly Dictionary<(SkeletonBlendMode, bool), UiShader> shaders = new Dictionary<(SkeletonBlendMode, bool), UiShader>();
        static readonly Dictionary<string, byte[]> fragments = [];
        static byte[] vertexStage;

        internal static UiShader Get(SkeletonBlendMode mode, bool pma)
        {
            if (shaders.TryGetValue((mode, pma), out UiShader shader)) return shader;

            if (!ShaderRegistry.TryResolve("RimUnity_UI", out Shader source))
            {
                throw new InvalidOperationException("Waylith 未登记 RimUnity_UI 着色器。");
            }

            BlendState blend = mode switch
            {
                SkeletonBlendMode.Normal when !pma => BlendState.Alpha,
                SkeletonBlendMode.Normal => Blend(BlendFactor.One, BlendFactor.OneMinusSrcAlpha),
                SkeletonBlendMode.Additive => Blend(pma ? BlendFactor.One : BlendFactor.SrcAlpha, BlendFactor.One),
                SkeletonBlendMode.Multiply => Blend(BlendFactor.DstColor, BlendFactor.OneMinusSrcAlpha),
                SkeletonBlendMode.Screen => Blend(BlendFactor.One, BlendFactor.OneMinusSrcColor),
                _ => throw new ArgumentOutOfRangeException(nameof(mode))
            };

            string key = $"SpriteEvo_RimUnity_UI_{mode}_{(pma ? "PMA" : "Straight")}";
            vertexStage ??= RuntimeShaderCompiler.Compile(
                ShaderSourceLoader.ReadShaderSource(source.VertexShaderFileName),
                source.VertexShaderFileName,
                "main",
                RuntimeShaderLanguage.Glsl,
                RuntimeShaderStage.Vertex);
            PrecompiledShaderStages stages = new PrecompiledShaderStages(vertexStage, GetFragment(source, mode, pma), false);
            Shader engine = new Shader(
                key,
                key,
                source.Program,
                materialLayout: BuildDarkMaterialLayout(source.MaterialLayout),
                pipelineState: source.PipelineState with { Blend = blend },
                vertexInputLayout: source.VertexInputLayout,
                precompiledStages: stages);
            if (engine.HasErrors)
            {
                throw new InvalidOperationException($"无效的画布着色器：{key}。");
            }

            shader = UiShader.FromEngineShader(key, engine);
            shaders.Add((mode, pma), shader);
            return shader;
        }

        static MaterialLayout BuildDarkMaterialLayout(MaterialLayout baseLayout)
        {
            int darkPropertyId = ShaderPropertyId.GetOrCreate("_DarkColor");
            if (baseLayout.TryGetUniformSlot(darkPropertyId, out _)) return baseLayout;

            int lastEnd = 0;
            for (int index = 0; index < baseLayout.UniformSlots.Length; index++)
            {
                MaterialUniformSlot existing = baseLayout.UniformSlots[index];
                int slotEnd = existing.Offset + MaterialLayout.GetStd140Size(existing.Type);
                if (slotEnd > lastEnd)
                {
                    lastEnd = slotEnd;
                }
            }

            int darkOffset = (lastEnd + 15) & ~15;
            MaterialUniformSlot[] slots = new MaterialUniformSlot[baseLayout.UniformSlots.Length + 1];
            for (int index = 0; index < baseLayout.UniformSlots.Length; index++)
            {
                slots[index] = baseLayout.UniformSlots[index];
            }

            slots[slots.Length - 1] = new MaterialUniformSlot(
                darkOffset,
                MaterialUniformType.Vector4,
                "_DarkColor",
                darkPropertyId,
                MaterialUniformValue.FromVector(MaterialUniformType.Vector4, System.Numerics.Vector4.Zero),
                -1,
                true,
                true);

            return new MaterialLayout(
                slots,
                baseLayout.TextureSlots,
                darkOffset + 16,
                baseLayout.StorageBufferSlots,
                baseLayout.HasErrors,
                baseLayout.UniformBlocks);
        }

        static BlendState Blend(BlendFactor src, BlendFactor dst)
        {
            return new BlendState(true, src, dst, BlendOp.Add, BlendFactor.One, BlendFactor.OneMinusSrcAlpha, BlendOp.Add);
        }

        static byte[] GetFragment(Shader source, SkeletonBlendMode mode, bool pma)
        {
            // 复用 RimUnity_UI 的 Mask 与 RectMask2D，补充 Spine 混合预乘收尾与 Tint Black 暗部着色。
            bool premultiplyStraight = !pma && mode is SkeletonBlendMode.Multiply or SkeletonBlendMode.Screen;
            string variantKey = pma ? "pma" : (premultiplyStraight ? "straight_pm" : "straight");
            if (fragments.TryGetValue(variantKey, out byte[] stage)) return stage;

            string fragment = ShaderSourceLoader.ReadShaderSource(source.FragmentShaderFileName);
            int materialEnd = fragment.IndexOf("} material;", StringComparison.Ordinal);
            int mainIndex = fragment.IndexOf("void main()", StringComparison.Ordinal);
            if (materialEnd < 0 || mainIndex <= materialEnd)
            {
                throw new InvalidOperationException($"无法识别 RimUnity_UI 材质块或片元入口：{source.FragmentShaderFileName}。");
            }

            string prefix = fragment.Substring(0, materialEnd)
                + "    vec4 _DarkColor; // @color @default = vec4(0.0, 0.0, 0.0, 0.0)\n"
                + fragment.Substring(materialEnd, mainIndex - materialEnd);

            string mainBody = pma
                ? @"void main()
{
    applyUiMasks();
    vec2 t = uv * material._MainTex_ST.zw + material._MainTex_ST.xy;
    vec4 tex = texture(_MainTex, vec2(t.x, 1.0 - t.y));
    vec4 light = material._Color * color;
    vec3 dark = material._DarkColor.rgb;
    if (dark.r > 0.0 || dark.g > 0.0 || dark.b > 0.0)
    {
        vec3 darkTerm = max(vec3(tex.a) - tex.rgb, vec3(0.0)) * dark * (color.a * material._Color.rgb);
        outColor = vec4(tex.rgb * light.rgb + darkTerm, tex.a * light.a);
    }
    else
    {
        outColor = tex * light;
    }
    float cov = rectCoverage();
    outColor.rgb *= cov;
    outColor.a *= cov;
}
"
                : @"void main()
{
    applyUiMasks();
    vec2 t = uv * material._MainTex_ST.zw + material._MainTex_ST.xy;
    vec4 tex = texture(_MainTex, vec2(t.x, 1.0 - t.y));
    vec4 light = material._Color * color;
    vec3 dark = material._DarkColor.rgb;
    if (dark.r > 0.0 || dark.g > 0.0 || dark.b > 0.0)
    {
        vec3 rgb = tex.rgb * light.rgb + (vec3(1.0) - tex.rgb) * dark * material._Color.rgb;
        outColor = vec4(rgb, tex.a * light.a);
    }
    else
    {
        outColor = tex * light;
    }
    outColor.a *= rectCoverage();
" + (premultiplyStraight ? "    outColor.rgb *= outColor.a;\n}\n" : "}\n");

            stage = RuntimeShaderCompiler.Compile(
                prefix + mainBody,
                source.FragmentShaderFileName,
                "main",
                RuntimeShaderLanguage.Glsl,
                RuntimeShaderStage.Fragment);
            fragments.Add(variantKey, stage);
            return stage;
        }
    }
}
#endif
