using Brutal.ImGuiApi;
using Brutal.Numerics;
using RimWorldWaylith.Imgui;
using SpriteEvo.Rendering;
using SpriteEvo.Runtime;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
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
        // Brutal.ImGui 的 IdxBuffer 为 16-bit ushort（上限 65535 顶点），单次批量 PrimReserve 限制在 49152 顶点以内。
        const int MaxVerticesPerChunk = 49152;

        static readonly WaylithShader[] shaders = new WaylithShader[8];
        static readonly bool[] failedShaders = new bool[8];
        static readonly MaterialUniformBytes whiteUniforms = CreateUniforms(0f, default, false);

        static bool backendBridgeFailed;
        static int reloadHooked;
        static int shadersDirty;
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

        internal static void EnsureShaderReloadHook()
        {
            if (Interlocked.Exchange(ref reloadHooked, 1) != 0) return;

            ShaderHotReloader.ShadersReloaded += HandleShadersReloaded;
        }

        static void HandleShadersReloaded()
        {
            Interlocked.Exchange(ref shadersDirty, 1);
        }

        internal static void Warmup()
        {
            if (!UnityData.IsInMainThread) return;

            EnsureShaderReloadHook();
            FlushDirtyShadersIfNeeded();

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

        internal static void ResetShaders()
        {
            if (!UnityData.IsInMainThread) return;

            Interlocked.Exchange(ref shadersDirty, 0);
            Array.Clear(shaders, 0, shaders.Length);
            Array.Clear(failedShaders, 0, failedShaders.Length);
            vertexSpirv = null;
            straightFragSpirv = null;
            premultiplyFragSpirv = null;
        }

        static void FlushDirtyShadersIfNeeded()
        {
            if (Interlocked.Exchange(ref shadersDirty, 0) != 0)
            {
                ResetShaders();
            }
        }

        internal static void DrawInstance(ISkeletonInstance instance, Color32 skeletonColor, in Rect guiRect, in Vector2 localOrigin, in Vector2 localScale,
            Color tint, bool clipToRect, float grayscale)
        {
            DrawInstance<object>(instance, skeletonColor, in guiRect, in localOrigin, in localScale, tint, clipToRect, grayscale, null, null, null);
        }

        internal static void DrawInstance<T>(ISkeletonInstance instance, Color32 skeletonColor, in Rect guiRect, in Vector2 localOrigin, in Vector2 localScale,
            Color tint, bool clipToRect, float grayscale, T materialState, ResolveGraphicMaterial<T> resolveMaterial, Func<bool> isDrawValid)
        {
            if (backendBridgeFailed || instance == null) return;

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
                // 按四角极值计算设备坐标包围盒，确保 GUI.matrix 旋转或斜切后软遮罩区域仍正确。
                Vector2 c0 = backend.GuiToDevicePoint(new Vector2(guiRect.xMin, guiRect.yMin));
                Vector2 c1 = backend.GuiToDevicePoint(new Vector2(guiRect.xMax, guiRect.yMin));
                Vector2 c2 = backend.GuiToDevicePoint(new Vector2(guiRect.xMin, guiRect.yMax));
                Vector2 c3 = backend.GuiToDevicePoint(new Vector2(guiRect.xMax, guiRect.yMax));
                deviceMin = new Vector2(
                    Mathf.Min(Mathf.Min(c0.x, c1.x), Mathf.Min(c2.x, c3.x)),
                    Mathf.Min(Mathf.Min(c0.y, c1.y), Mathf.Min(c2.y, c3.y)));
                deviceMax = new Vector2(
                    Mathf.Max(Mathf.Max(c0.x, c1.x), Mathf.Max(c2.x, c3.x)),
                    Mathf.Max(Mathf.Max(c0.y, c1.y), Mathf.Max(c2.y, c3.y)));
            }

            int expectedGeometryVersion = instance.GeometryVersion;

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
                        List<Color32> darkCheck = hasDarkList ? darkColors : null;
                        int runStart = offset;
                        int runIndexCount = 0;
                        int runVertexCount = 0;

                        // 按相同暗色合并连续有效四边形与三角形，并受 16-bit 顶点上限分块。
                        while (offset < usableIndices)
                        {
                            if (runVertexCount + 4 <= MaxVerticesPerChunk &&
                                IsStandardQuadPair(indices, colors, offset, usableIndices, vertexLimit, darkCheck, runDark, out _, out _, out _, out _))
                            {
                                runIndexCount += 6;
                                runVertexCount += 4;
                                offset += 6;
                                continue;
                            }

                            int n0 = indices[offset];
                            int n1 = indices[offset + 1];
                            int n2 = indices[offset + 2];
                            if ((uint)n0 >= vertexLimit || (uint)n1 >= vertexLimit || (uint)n2 >= vertexLimit)
                            {
                                offset += 3;
                                continue;
                            }

                            if (darkCheck != null && !SameRgb(darkCheck[n0], runDark))
                            {
                                break;
                            }

                            if (runVertexCount + 3 > MaxVerticesPerChunk)
                            {
                                break;
                            }

                            runIndexCount += 3;
                            runVertexCount += 3;
                            offset += 3;
                        }

                        if (runVertexCount == 0) continue;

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
                                try
                                {
                                    if (resolveMaterial(materialState, in request, out WaylithShader customShader, out MaterialUniformBytes customUniforms) &&
                                        customShader != null)
                                    {
                                        drawShader = customShader;
                                        uniforms = customUniforms;
                                        useCustom = true;
                                    }
                                }
                                catch (Exception callbackException)
                                {
                                    // 隔离下游材质回调异常，不误判为 Waylith 桥接失效；该段回退内置着色器。
                                    Log.ErrorOnce(
                                        $"[SpriteEvo] Exception in ResolveGraphicMaterial callback; falling back to built-in UI shader: {callbackException}",
                                        Gen.HashCombine(0x51a7e2, callbackException.GetType().GetHashCode()));
                                    useCustom = false;
                                }

                                if (instance.GeometryVersion != expectedGeometryVersion ||
                                    (isDrawValid != null && !isDrawValid()) ||
                                    segIndex >= instance.SegmentCount ||
                                    segment.Texture == null)
                                {
                                    return;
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

                        drawList.PrimReserve(runIndexCount, runVertexCount);
                        int triOffset = runStart;
                        while (triOffset < runEnd)
                        {
                            if (IsStandardQuadPair(indices, colors, triOffset, runEnd, vertexLimit, darkCheck, runDark, out int q0, out int q1, out int q2, out int q3))
                            {
                                EmitQuad(backend, drawList, positions[q0], positions[q1], positions[q2], positions[q3],
                                    uvs[q0], uvs[q1], uvs[q2], uvs[q3], colors[q0], centerX, centerY, in localOrigin, in localScale, in segmentTint);
                                triOffset += 6;
                                continue;
                            }

                            int t0 = indices[triOffset];
                            int t1 = indices[triOffset + 1];
                            int t2 = indices[triOffset + 2];
                            triOffset += 3;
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

        static bool IsStandardQuadPair(
            List<int> indices,
            List<Color32> colors,
            int offset,
            int limitOffset,
            uint vertexLimit,
            List<Color32> darkColors,
            Color32 runDark,
            out int v0,
            out int v1,
            out int v2,
            out int v3)
        {
            if (offset + 6 > limitOffset)
            {
                v0 = v1 = v2 = v3 = 0;
                return false;
            }

            int i0 = indices[offset];
            int i1 = indices[offset + 1];
            int i2 = indices[offset + 2];
            int i3 = indices[offset + 3];
            int i4 = indices[offset + 4];
            int i5 = indices[offset + 5];
            if (i3 != i2 || i5 != i0 ||
                (uint)i0 >= vertexLimit ||
                (uint)i1 >= vertexLimit ||
                (uint)i2 >= vertexLimit ||
                (uint)i4 >= vertexLimit)
            {
                v0 = v1 = v2 = v3 = 0;
                return false;
            }

            if (darkColors != null && (!SameRgb(darkColors[i0], runDark) || !SameRgb(darkColors[i3], runDark)))
            {
                v0 = v1 = v2 = v3 = 0;
                return false;
            }

            Color32 c0 = colors[i0];
            if (!SameRgba(c0, colors[i1]) || !SameRgba(c0, colors[i2]) || !SameRgba(c0, colors[i4]))
            {
                v0 = v1 = v2 = v3 = 0;
                return false;
            }

            v0 = i0;
            v1 = i1;
            v2 = i2;
            v3 = i4;
            return true;
        }

        static bool SameRgb(Color32 a, Color32 b)
        {
            return a.r == b.r && a.g == b.g && a.b == b.b;
        }

        static bool SameRgba(Color32 a, Color32 b)
        {
            return a.r == b.r && a.g == b.g && a.b == b.b && a.a == b.a;
        }

        static void EmitQuad(
            ImGuiGuiBackend backend,
            ImDrawListPtr drawList,
            Vector2 p0,
            Vector2 p1,
            Vector2 p2,
            Vector2 p3,
            Vector2 uv0,
            Vector2 uv1,
            Vector2 uv2,
            Vector2 uv3,
            Color32 quadColor,
            float centerX,
            float centerY,
            in Vector2 localOrigin,
            in Vector2 localScale,
            in Color segmentTint)
        {
            Vector2 d0 = backend.GuiToDevicePoint(SkeletonGraphicLayout.LocalToGui(SkeletonGraphicLayout.SkeletonToLocal(in p0, in localOrigin, in localScale), centerX, centerY));
            Vector2 d1 = backend.GuiToDevicePoint(SkeletonGraphicLayout.LocalToGui(SkeletonGraphicLayout.SkeletonToLocal(in p1, in localOrigin, in localScale), centerX, centerY));
            Vector2 d2 = backend.GuiToDevicePoint(SkeletonGraphicLayout.LocalToGui(SkeletonGraphicLayout.SkeletonToLocal(in p2, in localOrigin, in localScale), centerX, centerY));
            Vector2 d3 = backend.GuiToDevicePoint(SkeletonGraphicLayout.LocalToGui(SkeletonGraphicLayout.SkeletonToLocal(in p3, in localOrigin, in localScale), centerX, centerY));
            float2 a = new(d0.x, d0.y);
            float2 b = new(d1.x, d1.y);
            float2 c = new(d2.x, d2.y);
            float2 d = new(d3.x, d3.y);
            float2 t0 = new(uv0.x, uv0.y);
            float2 t1 = new(uv1.x, uv1.y);
            float2 t2 = new(uv2.x, uv2.y);
            float2 t3 = new(uv3.x, uv3.y);
            Color32 tinted = SkeletonGraphicLayout.MultiplyColor(quadColor, in segmentTint);
            drawList.PrimQuadUV(in a, in b, in c, in d, in t0, in t1, in t2, in t3, new ImColor8(tinted.r, tinted.g, tinted.b, tinted.a));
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
            EnsureShaderReloadHook();
            FlushDirtyShadersIfNeeded();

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
