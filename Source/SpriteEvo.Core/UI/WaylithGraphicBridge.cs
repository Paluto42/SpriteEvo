using Brutal.ImGuiApi;
using Brutal.Numerics;
using RimWorldWaylith.Imgui;
using SpriteEvo.Rendering;
using SpriteEvo.Runtime;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityStubs.Gui;
using Verse;
using Waylith.Rendering;
using Color = UnityEngine.Color;
using NumericsVector4 = System.Numerics.Vector4;
using WaylithShader = Waylith.Rendering.Shader;

namespace SpriteEvo.UI
{
    internal static class WaylithGraphicBridge
    {
        const string VertexShaderFileName = "SpriteEvo/SkeletonGraphic.vert.glsl";
        const string StraightFragmentFileName = "SpriteEvo/SkeletonGraphic.frag.glsl";
        const string PremultiplyFragmentFileName = "SpriteEvo/SkeletonGraphicPremultiply.frag.glsl";
        // Brutal.ImGui 的 IdxBuffer 为 16-bit ushort（上限 65535 顶点），单次批量 PrimReserve 限制在 16384 个三角形（49152 顶点）以内。
        const int MaxTrianglesPerChunk = 16384;

        static readonly WaylithShader[] shaders = new WaylithShader[8];
        static readonly bool[] failedShaders = new bool[8];
        static readonly MaterialUniformBytes whiteUniforms = CreateUniforms(0f, default, false);

        static bool backendBridgeFailed;
        static byte[] vertexSpirv;
        static byte[] straightFragSpirv;
        static byte[] premultiplyFragSpirv;

        internal static bool IsBackendAvailable => !backendBridgeFailed;

        // RW 1.7 (Waylith) 暂未提供自定义 IMGUI 材质提交与纹理句柄解析的公开接口
        // 经 Publicizer 直接访问并禁用内联
        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool TryAcquireBackendState(ImGuiGuiBackend backend, out ImDrawListPtr drawList, out List<ImGuiMaterialDraw> materialDraws)
        {
            if (!backend.frameActive || !backend.drawingEnabled)
            {
                drawList = default;
                materialDraws = null;
                return false;
            }

            drawList = backend.drawList;
            materialDraws = backend.materialDraws;
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool TryResolveBackendTexture(ImGuiGuiBackend backend, UnityEngine.Texture image, out ImTextureRef texRef)
        {
            return backend.TryResolveTexture(image, out texRef);
        }

        internal static void Warmup()
        {
            if (!UnityData.IsInMainThread) return;

            SkeletonBlendMode[] modes =
            [
                SkeletonBlendMode.Normal,
                SkeletonBlendMode.Additive,
                SkeletonBlendMode.Multiply,
                SkeletonBlendMode.Screen
            ];
            for (int index = 0; index < modes.Length; index++)
            {
                TryGetShader(modes[index], false);
                TryGetShader(modes[index], true);
            }
        }

        internal static void DrawInstance(ISkeletonInstance instance, Color32 skeletonColor, in Rect guiRect, in Vector2 localOrigin, in Vector2 localScale,
            Color tint, bool clipToRect, float grayscale)
        {
            DrawInstance<object>(instance, skeletonColor, in guiRect, in localOrigin, in localScale, tint, clipToRect, grayscale, null, null);
        }

        internal static void DrawInstance<T>(ISkeletonInstance instance, Color32 skeletonColor, in Rect guiRect, in Vector2 localOrigin, in Vector2 localScale,
            Color tint, bool clipToRect, float grayscale, T materialState, ResolveGraphicMaterial<T> resolveMaterial)
        {
            if (backendBridgeFailed) return;

            ImGuiGuiBackend backend;
            ImDrawListPtr drawList;
            List<ImGuiMaterialDraw> materialDraws;
            try
            {
                if (GuiBackend.Current is not ImGuiGuiBackend currentBackend ||
                    !TryAcquireBackendState(currentBackend, out drawList, out materialDraws))
                {
                    return;
                }

                backend = currentBackend;
            }
            catch (Exception exception) when (exception is MissingFieldException or MissingMethodException or MemberAccessException or TypeLoadException)
            {
                DisableBackendBridge(exception);
                return;
            }

            if (drawList.IsNull() || materialDraws == null) return;

            float clampedGrayscale = float.IsFinite(grayscale) ? Mathf.Clamp01(grayscale) : 0f;
            MaterialUniformBytes defaultUniforms = clampedGrayscale > 0.0001f
                ? CreateUniforms(clampedGrayscale, default, false)
                : whiteUniforms;

            Vector2 deviceMin = default;
            Vector2 deviceMax = default;
            if (resolveMaterial != null)
            {
                Vector2 corner0 = backend.GuiToDevicePoint(new Vector2(guiRect.xMin, guiRect.yMin));
                Vector2 corner1 = backend.GuiToDevicePoint(new Vector2(guiRect.xMax, guiRect.yMax));
                deviceMin = new Vector2(Mathf.Min(corner0.x, corner1.x), Mathf.Min(corner0.y, corner1.y));
                deviceMax = new Vector2(Mathf.Max(corner0.x, corner1.x), Mathf.Max(corner0.y, corner1.y));
            }

            Color baseTint = (Color)skeletonColor * instance.Color * tint;
            Color premultipliedTint = SkeletonColorMath.Premultiply(in baseTint);
            float centerX = guiRect.x + (guiRect.width * 0.5f);
            float centerY = guiRect.y + (guiRect.height * 0.5f);

            if (clipToRect)
            {
                backend.PushClipRect(guiRect);
            }

            bool texturePushed = false;
            UnityEngine.Texture2D activeTexture = null;
            SkeletonBlendMode activeBlend = SkeletonBlendMode.Normal;
            bool activePma = false;
            Color32 activeDark = default;

            try
            {
                int segmentCount = instance.SegmentCount;
                for (int segIndex = 0; segIndex < segmentCount; segIndex++)
                {
                    SkeletonDrawSegment segment = instance.GetSegment(segIndex);
                    if (segment.Texture == null ||
                        segment.Positions == null ||
                        segment.UVs == null ||
                        segment.Colors == null ||
                        segment.Indices == null)
                    {
                        continue;
                    }

                    int usableIndices = segment.Indices.Count - (segment.Indices.Count % 3);
                    int vertexCount = segment.Positions.Count;
                    if (usableIndices <= 0 || vertexCount == 0 || segment.UVs.Count < vertexCount || segment.Colors.Count < vertexCount)
                    {
                        continue;
                    }

                    bool pma = segment.PremultipliedAlpha;
                    Color segmentTint = pma ? premultipliedTint : baseTint;
                    List<Vector2> positions = segment.Positions;
                    List<Vector2> uvs = segment.UVs;
                    List<Color32> colors = segment.Colors;
                    List<Color32> darkColors = segment.HasDarkColor ? segment.DarkColors : null;
                    List<int> indices = segment.Indices;
                    uint vertexLimit = (uint)vertexCount;
                    bool hasDarkList = darkColors != null && darkColors.Count >= vertexCount;

                    WaylithShader cachedFallbackShader = null;
                    bool fallbackShaderResolved = false;
                    ImTextureRef cachedFallbackTex = default;
                    bool textureResolved = false;

                    int offset = 0;
                    while (offset < usableIndices)
                    {
                        // 跳过无效三角形以定位下一个有效游程起点。
                        int i0 = indices[offset];
                        int i1 = indices[offset + 1];
                        int i2 = indices[offset + 2];
                        if ((uint)i0 >= vertexLimit || (uint)i1 >= vertexLimit || (uint)i2 >= vertexLimit)
                        {
                            offset += 3;
                            continue;
                        }

                        Color32 runDark = hasDarkList ? darkColors[i0] : default;
                        int runStart = offset;
                        int runValidTriangles = 1;
                        offset += 3;

                        // 按相同暗色合并连续有效三角形，并受 16-bit 顶点上限分块。
                        while (offset < usableIndices && runValidTriangles < MaxTrianglesPerChunk)
                        {
                            int n0 = indices[offset];
                            int n1 = indices[offset + 1];
                            int n2 = indices[offset + 2];
                            if ((uint)n0 >= vertexLimit || (uint)n1 >= vertexLimit || (uint)n2 >= vertexLimit)
                            {
                                offset += 3;
                                continue;
                            }

                            if (hasDarkList)
                            {
                                Color32 nextDark = darkColors[n0];
                                if (nextDark.r != runDark.r || nextDark.g != runDark.g || nextDark.b != runDark.b)
                                {
                                    break;
                                }
                            }

                            runValidTriangles++;
                            offset += 3;
                        }

                        int runEnd = offset;
                        Color32 tintedDark = SkeletonGraphicLayout.MultiplyDarkRgb(runDark, in baseTint);
                        if (!texturePushed ||
                            !ReferenceEquals(activeTexture, segment.Texture) ||
                            activeBlend != segment.BlendMode ||
                            activePma != pma ||
                            activeDark.r != tintedDark.r ||
                            activeDark.g != tintedDark.g ||
                            activeDark.b != tintedDark.b)
                        {
                            if (!textureResolved)
                            {
                                textureResolved = true;
                                if (!TryResolveBackendTexture(backend, segment.Texture, out cachedFallbackTex))
                                {
                                    break;
                                }
                            }

                            WaylithShader drawShader = null;
                            MaterialUniformBytes uniforms = default;
                            bool useCustom = false;
                            if (resolveMaterial != null)
                            {
                                GraphicMaterialRequest request = new(
                                    guiRect,
                                    deviceMin,
                                    deviceMax,
                                    segment.BlendMode,
                                    pma,
                                    tintedDark,
                                    clampedGrayscale);
                                if (resolveMaterial(materialState, in request, out WaylithShader customShader, out MaterialUniformBytes customUniforms) &&
                                    customShader != null)
                                {
                                    drawShader = customShader;
                                    uniforms = customUniforms;
                                    useCustom = true;
                                }
                            }

                            if (!useCustom)
                            {
                                if (!fallbackShaderResolved)
                                {
                                    fallbackShaderResolved = true;
                                    cachedFallbackShader = TryGetShader(segment.BlendMode, pma);
                                }
                                if (cachedFallbackShader == null)
                                {
                                    break;
                                }

                                drawShader = cachedFallbackShader;
                                bool hasDark = tintedDark.r != 0 || tintedDark.g != 0 || tintedDark.b != 0;
                                uniforms = hasDark
                                    ? CreateUniforms(clampedGrayscale, tintedDark, pma)
                                    : defaultUniforms;
                            }

                            if (texturePushed)
                            {
                                drawList.PopTexture();
                                texturePushed = false;
                            }

                            int drawIndex = materialDraws.Count;
                            materialDraws.Add(new ImGuiMaterialDraw(
                                drawShader,
                                segment.Texture.CoreTexture,
                                cachedFallbackTex._TexID.Value,
                                uniforms,
                                default,
                                Array.Empty<MaterialStorageArray>()));

                            ImTextureRef materialTexRef = new()
                            {
                                _TexID = (ImTextureID)(-drawIndex - 1)
                            };
                            drawList.PushTexture(materialTexRef);
                            texturePushed = true;
                            activeTexture = segment.Texture;
                            activeBlend = segment.BlendMode;
                            activePma = pma;
                            activeDark = tintedDark;
                        }

                        int reserveCount = runValidTriangles * 3;
                        drawList.PrimReserve(reserveCount, reserveCount);
                        for (int triOffset = runStart; triOffset < runEnd; triOffset += 3)
                        {
                            int t0 = indices[triOffset];
                            int t1 = indices[triOffset + 1];
                            int t2 = indices[triOffset + 2];
                            if ((uint)t0 >= vertexLimit || (uint)t1 >= vertexLimit || (uint)t2 >= vertexLimit)
                            {
                                continue;
                            }

                            EmitVertex(backend, drawList, positions[t0], uvs[t0], colors[t0], centerX, centerY, in localOrigin, in localScale, in segmentTint);
                            EmitVertex(backend, drawList, positions[t1], uvs[t1], colors[t1], centerX, centerY, in localOrigin, in localScale, in segmentTint);
                            EmitVertex(backend, drawList, positions[t2], uvs[t2], colors[t2], centerX, centerY, in localOrigin, in localScale, in segmentTint);
                        }
                    }
                }
            }
            catch (Exception exception) when (exception is MissingFieldException or MissingMethodException or MemberAccessException or TypeLoadException)
            {
                DisableBackendBridge(exception);
            }
            finally
            {
                if (texturePushed)
                {
                    drawList.PopTexture();
                }
                if (clipToRect)
                {
                    backend.PopClipRect();
                }
            }
        }

        static void DisableBackendBridge(Exception exception)
        {
            backendBridgeFailed = true;
            Log.ErrorOnce($"[SpriteEvo] Waylith ImGui backend internals changed; native UI Spine rendering disabled: {exception.Message}", 0x51a7e1);
        }

        static void EmitVertex(ImGuiGuiBackend backend, ImDrawListPtr drawList, Vector2 pos, Vector2 uv, Color32 vertexColor,
            float centerX, float centerY, in Vector2 localOrigin, in Vector2 localScale, in Color segmentTint)
        {
            Vector2 localPos = SkeletonGraphicLayout.SkeletonToLocal(in pos, in localOrigin, in localScale);
            Vector2 device = backend.GuiToDevicePoint(SkeletonGraphicLayout.LocalToGui(in localPos, centerX, centerY));
            float2 screenPos = new(device.x, device.y);
            float2 texUv = new(uv.x, uv.y);
            Color32 tinted = SkeletonGraphicLayout.MultiplyColor(vertexColor, in segmentTint);
            drawList.PrimVtx(in screenPos, in texUv, new ImColor8(tinted.r, tinted.g, tinted.b, tinted.a));
        }

        static WaylithShader TryGetShader(SkeletonBlendMode mode, bool pma)
        {
            int key = ((int)mode * 2) + (pma ? 1 : 0);
            WaylithShader cached = shaders[key];
            if (cached != null) return cached;
            if (failedShaders[key]) return null;

            try
            {
                bool needsPremultiply = !pma && (mode == SkeletonBlendMode.Multiply || mode == SkeletonBlendMode.Screen);
                string fragmentFileName = needsPremultiply ? PremultiplyFragmentFileName : StraightFragmentFileName;
                byte[] vert = EnsureVertexSpirv();
                byte[] frag = EnsureFragmentSpirv(needsPremultiply);

                BlendState blend = mode switch
                {
                    SkeletonBlendMode.Normal when !pma => BlendState.Alpha,
                    SkeletonBlendMode.Normal => Blend(BlendFactor.One, BlendFactor.OneMinusSrcAlpha),
                    SkeletonBlendMode.Additive => Blend(pma ? BlendFactor.One : BlendFactor.SrcAlpha, BlendFactor.One),
                    SkeletonBlendMode.Multiply => Blend(BlendFactor.DstColor, BlendFactor.OneMinusSrcAlpha),
                    SkeletonBlendMode.Screen => Blend(BlendFactor.One, BlendFactor.OneMinusSrcColor),
                    _ => throw new ArgumentOutOfRangeException(nameof(mode))
                };

                ShaderProgramDefinition program = new()
                {
                    vertexShaderFileName = VertexShaderFileName,
                    fragmentShaderFileName = fragmentFileName,
                    useTexture = true,
                    transparent = true,
                    depthTest = false,
                    depthWrite = false,
                    flipTextureST = false,
                    cullMode = FaceCull.None
                };
                PipelineState pipelineState = new(blend, new DepthState(false, false), FaceCull.None);
                PrecompiledShaderStages stages = new(vert, frag, false);
                string shaderKey = $"SpriteEvo_NativeUI_{mode}_{(pma ? "PMA" : "Straight")}";
                WaylithShader compiled = new(
                    shaderKey,
                    shaderKey,
                    program,
                    pipelineState: pipelineState,
                    precompiledStages: stages);
                if (compiled.HasErrors)
                {
                    throw new InvalidOperationException($"Compiled UI shader has layout errors: {shaderKey}.");
                }

                shaders[key] = compiled;
                return compiled;
            }
            catch (Exception exception)
            {
                failedShaders[key] = true;
                Log.ErrorOnce(
                    $"[SpriteEvo] Failed to compile native UI shader ({mode}, pma={pma}): {exception.Message}",
                    Gen.HashCombine(0x51a7e0, key));
                return null;
            }
        }

        static byte[] EnsureVertexSpirv()
        {
            if (vertexSpirv != null) return vertexSpirv;

            string source = ShaderSourceLoader.ReadShaderSource(VertexShaderFileName);
            vertexSpirv = RuntimeShaderCompiler.Compile(
                source,
                VertexShaderFileName,
                "main",
                RuntimeShaderLanguage.Glsl,
                RuntimeShaderStage.Vertex);
            return vertexSpirv;
        }

        static byte[] EnsureFragmentSpirv(bool premultiply)
        {
            if (premultiply)
            {
                if (premultiplyFragSpirv != null) return premultiplyFragSpirv;

                string source = ShaderSourceLoader.ReadShaderSource(PremultiplyFragmentFileName);
                premultiplyFragSpirv = RuntimeShaderCompiler.Compile(
                    source,
                    PremultiplyFragmentFileName,
                    "main",
                    RuntimeShaderLanguage.Glsl,
                    RuntimeShaderStage.Fragment);
                return premultiplyFragSpirv;
            }

            if (straightFragSpirv != null) return straightFragSpirv;

            string straightSource = ShaderSourceLoader.ReadShaderSource(StraightFragmentFileName);
            straightFragSpirv = RuntimeShaderCompiler.Compile(
                straightSource,
                StraightFragmentFileName,
                "main",
                RuntimeShaderLanguage.Glsl,
                RuntimeShaderStage.Fragment);
            return straightFragSpirv;
        }

        static BlendState Blend(BlendFactor src, BlendFactor dst)
        {
            return new BlendState(true, src, dst, BlendOp.Add, BlendFactor.One, BlendFactor.OneMinusSrcAlpha, BlendOp.Add);
        }

        static MaterialUniformBytes CreateUniforms(float grayscale, Color32 darkColor, bool pma)
        {
            MaterialUniformBytes uniforms = default;
            uniforms.Write(0, MaterialUniformValue.FromVector(MaterialUniformType.Vector4, NumericsVector4.One));
            NumericsVector4 darkVec = new(
                darkColor.r * (1f / 255f),
                darkColor.g * (1f / 255f),
                darkColor.b * (1f / 255f),
                pma ? 1f : 0f);
            uniforms.Write(16, MaterialUniformValue.FromVector(MaterialUniformType.Vector4, darkVec));
            uniforms.Write(32, MaterialUniformValue.FromFloat(grayscale));
            return uniforms;
        }
    }
}
