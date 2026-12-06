using SpriteEvo.Assets;
using SpriteEvo.Profiler;
using SpriteEvo.Runtime;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using Verse;
using Waylith.Graphics.Meshes;
using Mesh = UnityEngine.Mesh;

namespace SpriteEvo.Rendering
{
    public sealed class SkeletonMapMeshes : IDisposable
    {
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct Vertex
        {
            public float X, Y, Z;    //12B
            public byte R, G, B, A; //4B
            public float U, V;       //8B
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct TintBlackVertex
        {
            public float X, Y, Z;     //12B
            public byte R, G, B, A;  //4B
            public float U, V;        //8B
            //DarkColor
            public byte DR, DG, DB, DA; //4B
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct OutlineVertex
        {
            public float X, Y, Z;              //12B
            public byte R, G, B, A;            //4B
            public float U, V;                 //8B
            public float MinU, MinV, MaxU, MaxV; //16B
        }

        // 24 字节紧凑交错布局；通过 MarkCpuStorageChanged 复用 Mesh.CpuStorage（底层 GPU 缓冲由 Waylith 负责轮换提交），减少托管拆包分配。
        static readonly VertexLayout CompactLayout = new(
        [
            new(VertexAttributeSemantic.Position,  VertexAttributeFormat.Float32, 3, 0, -1),
            new(VertexAttributeSemantic.Color,     VertexAttributeFormat.UNorm8,  4, 0, -1),
            new(VertexAttributeSemantic.TexCoord0, VertexAttributeFormat.Float32, 2, 0, -1)
        ]);

        // 28 字节暗色混合布局；仅在绘制段存在非零暗色时启用（暗色打包在 TexCoord1）。
        static readonly VertexLayout TintBlackLayout = new(
        [
            new(VertexAttributeSemantic.Position,  VertexAttributeFormat.Float32, 3, 0, -1),
            new(VertexAttributeSemantic.Color,     VertexAttributeFormat.UNorm8,  4, 0, -1),
            new(VertexAttributeSemantic.TexCoord0, VertexAttributeFormat.Float32, 2, 0, -1),
            new(VertexAttributeSemantic.TexCoord1, VertexAttributeFormat.UNorm8,  4, 0, -1)
        ]);

        // 40 字节描边布局；仅在启用描边或仅描边模式时构建，TexCoord1 携带图区 UV 边界供外扩采样防渗色。
        static readonly VertexLayout OutlineLayout = new(
        [
            new(VertexAttributeSemantic.Position,  VertexAttributeFormat.Float32, 3, 0, -1),
            new(VertexAttributeSemantic.Color,     VertexAttributeFormat.UNorm8,  4, 0, -1),
            new(VertexAttributeSemantic.TexCoord0, VertexAttributeFormat.Float32, 2, 0, -1),
            new(VertexAttributeSemantic.TexCoord1, VertexAttributeFormat.Float32, 4, 0, -1)
        ]);

        readonly struct CachedMaterialInfo
        {
            public readonly Color BaseColor;
            public readonly bool IsDepthMask;
            public readonly bool IsOutline;

            public CachedMaterialInfo(Color baseColor, bool isDepthMask, bool isOutline)
            {
                BaseColor = baseColor;
                IsDepthMask = isDepthMask;
                IsOutline = isOutline;
            }
        }

        readonly record struct MaterialCacheKey(
            bool ReverseDepthOrder,
            Color Tint,
            Shader StraightShader,
            Shader PremultipliedShader,
            Shader NonNormalShader,
            bool UseFill,
            bool EnableOutline,
            bool IsOutlineOnly,
            int OutlineWidthBits,
            Shader OutlineShader,
            int? RenderQueue,
            bool EnableDepthMask,
            int DepthAlphaCutoffBits);

        readonly List<Mesh> meshes = [];
        readonly List<Mesh> outlineMeshes = [];
        readonly List<Material> materials = [];
        readonly List<Color> materialBaseColors = [];
        readonly List<Material> outlineMaterials = [];
        readonly List<Color> outlineBaseColors = [];
        readonly List<Material> depthMaskMaterials = [];
        readonly List<Color> depthMaskBaseColors = [];
        readonly Dictionary<Material, CachedMaterialInfo> materialInfoIndex = new(ReferenceEqualityComparer.Instance);

        readonly List<int> segmentOrder = [];
        readonly List<int> publishedSegmentIndices = [];
        readonly List<int> pendingIndexCounts = [];
        readonly List<int> pendingOutlineIndexCounts = [];

        string cachedMeshPrefix;
        ISkeletonInstance uploadedInstance;
        int uploadedVersion = -1;
        bool uploadedReverseDepth;
        bool uploadedClampDepthSpan;
        bool uploadedHasOutlineGeometry;
        bool uploadedOutlineOnly;
        int uploadedOutlineWidthBits;
        float uploadedSlotDepth;
        float uploadedMaxSlotDepthSpan;
        MaterialCacheKey uploadedMaterialKey;
        bool hasUploadedMaterialKey;

        internal int LastUsedFrame = -1;

        public int Count { get; private set; }
        public int OutlineCount { get; private set; }
        public int DepthMaskCount { get; private set; }
        public int UploadRevision { get; private set; }

        internal bool MatchesUploadedGeometry(
            ISkeletonInstance instance,
            float slotDepth,
            float maxSlotDepthSpan,
            SkeletonRenderEffect effect,
            int? renderQueue,
            bool writeDepth)
        {
            if (instance == null || !ReferenceEquals(uploadedInstance, instance) || uploadedVersion != instance.GeometryVersion)
            {
                return false;
            }

            ComputeGeometryPassFlags(
                instance,
                effect,
                renderQueue,
                writeDepth,
                out bool reverseDepthOrder,
                out bool isOutlineOnly,
                out bool clampDepthSpan,
                out bool needsOutlineGeometry,
                out int outlineWidthBits,
                out _,
                out _,
                out _);

            return uploadedReverseDepth == reverseDepthOrder &&
                uploadedClampDepthSpan == clampDepthSpan &&
                uploadedHasOutlineGeometry == needsOutlineGeometry &&
                uploadedOutlineOnly == isOutlineOnly &&
                (!needsOutlineGeometry || uploadedOutlineWidthBits == outlineWidthBits) &&
                BitConverter.SingleToInt32Bits(uploadedSlotDepth) == BitConverter.SingleToInt32Bits(slotDepth) &&
                BitConverter.SingleToInt32Bits(uploadedMaxSlotDepthSpan) == BitConverter.SingleToInt32Bits(maxSlotDepthSpan);
        }

        public bool MatchesCurrentGeometry()
        {
            return uploadedInstance != null &&
                uploadedVersion >= 0 &&
                uploadedInstance.GeometryVersion == uploadedVersion;
        }

        public void Update(ISkeletonInstance instance, SkeletonDataAsset asset, float slotDepth, Color tint, SkeletonRenderEffect effect)
        {
            Update(instance, asset, slotDepth, 0f, tint, effect, null, false, 0.25f);
        }

        public void Update(ISkeletonInstance instance, SkeletonDataAsset asset, float slotDepth, float maxSlotDepthSpan, Color tint, SkeletonRenderEffect effect)
        {
            Update(instance, asset, slotDepth, maxSlotDepthSpan, tint, effect, null, false, 0.25f);
        }

        public void Update(
            ISkeletonInstance instance,
            SkeletonDataAsset asset,
            float slotDepth,
            float maxSlotDepthSpan,
            Color tint,
            SkeletonRenderEffect effect,
            int? renderQueue,
            bool writeDepth,
            float depthAlphaCutoff)
        {
            if (instance == null || asset == null)
            {
                uploadedInstance = null;
                uploadedVersion = -1;
                hasUploadedMaterialKey = false;
                Count = 0;
                OutlineCount = 0;
                DepthMaskCount = 0;
                publishedSegmentIndices.Clear();
                materialInfoIndex.Clear();
                UploadRevision++;
                return;
            }

            ComputeGeometryPassFlags(
                instance,
                effect,
                renderQueue,
                writeDepth,
                out bool reverseDepthOrder,
                out bool isOutlineOnly,
                out bool clampDepthSpan,
                out bool needsOutlineGeometry,
                out int outlineWidthBits,
                out bool enableOutline,
                out bool enableDepthMask,
                out int? effectiveQueueOverride);
            if (effectiveQueueOverride.HasValue && (!renderQueue.HasValue || effectiveQueueOverride.Value != renderQueue.Value))
            {
                Log.WarningOnce(
                    $"[SpriteEvo] Multi-segment Spine asset '{asset.Source?.Id ?? "<unknown>"}' resolved to renderQueue <= 2500; promoting to transparent queue ({effectiveQueueOverride.Value}) to preserve Spine draw order in Waylith.",
                    (asset.Source?.Id?.GetHashCode() ?? 0) ^ 0x521e2501);
            }
            bool useFill = !reverseDepthOrder && !isOutlineOnly && effect.Enabled && effect.FillPhase > 0f;
            float outlineWidth = effect.Enabled ? effect.OutlineWidth : 0f;
            Shader outlineShader = enableOutline ? effect.OutlineShader : null;
            float clampedDepthCutoff = float.IsFinite(depthAlphaCutoff) ? Mathf.Clamp(depthAlphaCutoff, 0.001f, 0.999f) : 0.25f;

            MaterialCacheKey materialKey = new(
                reverseDepthOrder,
                tint,
                effect.Enabled ? effect.NormalStraightShader : null,
                effect.Enabled ? effect.NormalPremultipliedShader : null,
                effect.Enabled ? effect.NonNormalShader : null,
                useFill,
                enableOutline,
                isOutlineOnly,
                outlineWidthBits,
                outlineShader,
                effectiveQueueOverride,
                enableDepthMask,
                BitConverter.SingleToInt32Bits(clampedDepthCutoff));
            bool geometryMatches =
                ReferenceEquals(uploadedInstance, instance) &&
                uploadedVersion == instance.GeometryVersion &&
                uploadedReverseDepth == reverseDepthOrder &&
                uploadedClampDepthSpan == clampDepthSpan &&
                uploadedHasOutlineGeometry == needsOutlineGeometry &&
                uploadedOutlineOnly == isOutlineOnly &&
                (!needsOutlineGeometry || uploadedOutlineWidthBits == outlineWidthBits) &&
                BitConverter.SingleToInt32Bits(uploadedSlotDepth) == BitConverter.SingleToInt32Bits(slotDepth) &&
                BitConverter.SingleToInt32Bits(uploadedMaxSlotDepthSpan) == BitConverter.SingleToInt32Bits(maxSlotDepthSpan);

            if (geometryMatches)
            {
                if (hasUploadedMaterialKey && uploadedMaterialKey.Equals(materialKey)) return;

                // 仅基础色、队列或特效配置变更时只重选材质，避免无谓重建顶点与索引缓冲。
                hasUploadedMaterialKey = false;
                int publishedCount = publishedSegmentIndices.Count;
                int updatedOutlineCount = 0;
                int updatedDepthMaskCount = 0;
                for (int outIndex = 0; outIndex < publishedCount; outIndex++)
                {
                    SkeletonDrawSegment segment = instance.GetSegment(publishedSegmentIndices[outIndex]);
                    Color resolvedTint = ResolveMaterialTint(segment, tint);
                    Material bodyMaterial = asset.GetMapMaterial(segment, resolvedTint, effect, effectiveQueueOverride);
                    bool segTransparent = bodyMaterial != null && bodyMaterial.renderQueue > 2500;
                    materials[outIndex] = bodyMaterial;
                    materialBaseColors[outIndex] = resolvedTint;
                    Material outlineMat = ResolveOutlineMaterial(asset, segment, tint, outlineShader, effectiveQueueOverride, enableOutline && segTransparent);
                    outlineMaterials[outIndex] = outlineMat;
                    outlineBaseColors[outIndex] = tint;
                    if (outlineMat != null)
                    {
                        updatedOutlineCount++;
                    }
                    Material depthMask = ResolveDepthMaskMaterial(asset, segment, tint, effectiveQueueOverride, enableDepthMask && segTransparent, clampedDepthCutoff);
                    depthMaskMaterials[outIndex] = depthMask;
                    depthMaskBaseColors[outIndex] = tint;
                    if (depthMask != null)
                    {
                        updatedDepthMaskCount++;
                    }
                }

                OutlineCount = updatedOutlineCount;
                DepthMaskCount = updatedDepthMaskCount;
                RebuildMaterialIndex(publishedCount);
                uploadedMaterialKey = materialKey;
                hasUploadedMaterialKey = true;
                UploadRevision++;
                if (SkeletonPerfStats.Enabled)
                {
                    SkeletonPerfStats.RecordMaterialRebind();
                }
                return;
            }

            // 重建开始前先失效缓存并清空已公布段数，确保中途异常不会留下半新半旧的可命中缓存。
            uploadedInstance = null;
            uploadedVersion = -1;
            hasUploadedMaterialKey = false;
            Count = 0;
            OutlineCount = 0;
            DepthMaskCount = 0;
            publishedSegmentIndices.Clear();
            materialInfoIndex.Clear();

            int segmentCount = instance.SegmentCount;
            if (segmentCount <= 0 || (isOutlineOnly && outlineWidth <= 0f))
            {
                CommitCacheKeys(instance, instance.GeometryVersion, reverseDepthOrder, clampDepthSpan, needsOutlineGeometry, isOutlineOnly, outlineWidthBits, slotDepth, maxSlotDepthSpan, in materialKey, 0, 0, 0);
                return;
            }

            DeepProfiler.Start("SpriteEvo.MeshUpload");
            long perfStart = SkeletonPerfStats.BeginTimestamp();
            try
            {
                // 写深度或显式限制单层跨度时，将槽位总深度钳在当前 AltitudeLayer 内以免穿层。
                float effectiveSlotDepth = slotDepth;
                float depthSpanLimit = clampDepthSpan
                    ? (maxSlotDepthSpan is > 0f and < 0.03f ? maxSlotDepthSpan : 0.03f)
                    : maxSlotDepthSpan;
                if (clampDepthSpan || depthSpanLimit > 0f)
                {
                    int maxSlotOrder = ResolveMaxSlotOrder(instance, segmentCount);

                    if (reverseDepthOrder && effectiveSlotDepth <= 0f)
                    {
                        effectiveSlotDepth = 0.0005f;
                    }
                    if (depthSpanLimit > 0f && maxSlotOrder > 0 && effectiveSlotDepth * maxSlotOrder > depthSpanLimit)
                    {
                        effectiveSlotDepth = depthSpanLimit / maxSlotOrder;
                    }
                }

                BuildSegmentOrder(instance, segmentCount, reverseDepthOrder, segmentOrder);

                pendingIndexCounts.Clear();
                pendingOutlineIndexCounts.Clear();
                MeshBounds combined = MeshBounds.Empty;
                int publishedOutlineCount = 0;
                int publishedDepthMaskCount = 0;
                int totalUploadedTris = 0;
                try
                {
                    for (int i = 0; i < segmentCount; i++)
                    {
                        int sourceIndex = segmentOrder[i];
                        SkeletonDrawSegment segment = instance.GetSegment(sourceIndex);
                        if ((isOutlineOnly && segment.BlendMode != SkeletonBlendMode.Normal) || !HasCandidateTriangles(segment)) continue;

                        int outIndex = pendingIndexCounts.Count;
                        EnsureSegmentSlot(outIndex, asset);
                        bool reverseSegmentTris = reverseDepthOrder && segment.BlendMode == SkeletonBlendMode.Normal;
                        CpuMeshData storage = meshes[outIndex].EngineMesh.CpuStorage;
                        int indexCount = isOutlineOnly
                            ? WriteOutlineStorage(storage, segment, effectiveSlotDepth, reverseSegmentTris, outlineWidth, out MeshBounds segBounds)
                            : WriteSegmentStorage(storage, segment, effectiveSlotDepth, reverseSegmentTris, out segBounds);
                        if (indexCount <= 0) continue;

                        pendingIndexCounts.Add(indexCount);
                        if (perfStart != 0)
                        {
                            totalUploadedTris += indexCount / 3;
                        }
                        Color resolvedTint = ResolveMaterialTint(segment, tint);
                        Material bodyMaterial = asset.GetMapMaterial(segment, resolvedTint, effect, effectiveQueueOverride);
                        bool segTransparent = bodyMaterial != null && bodyMaterial.renderQueue > 2500;
                        materials[outIndex] = bodyMaterial;
                        materialBaseColors[outIndex] = resolvedTint;
                        Material outlineMat = ResolveOutlineMaterial(asset, segment, tint, outlineShader, effectiveQueueOverride, enableOutline && segTransparent);
                        outlineMaterials[outIndex] = outlineMat;
                        outlineBaseColors[outIndex] = tint;
                        int outlineIndexCount = 0;
                        if (outlineMat != null)
                        {
                            EnsureOutlineMeshSlot(outIndex, asset);
                            CpuMeshData outlineStorage = outlineMeshes[outIndex].EngineMesh.CpuStorage;
                            outlineIndexCount = WriteOutlineStorage(outlineStorage, segment, effectiveSlotDepth, reverseSegmentTris, outlineWidth, out MeshBounds outlineBounds);
                            if (outlineIndexCount > 0)
                            {
                                publishedOutlineCount++;
                                if (!outlineBounds.IsEmpty)
                                {
                                    combined = combined.Encapsulate(outlineBounds.MinX, outlineBounds.MinY, outlineBounds.MinZ);
                                    combined = combined.Encapsulate(outlineBounds.MaxX, outlineBounds.MaxY, outlineBounds.MaxZ);
                                }
                            }
                            else
                            {
                                outlineMaterials[outIndex] = null;
                            }
                        }
                        pendingOutlineIndexCounts.Add(outlineIndexCount);

                        Material depthMask = ResolveDepthMaskMaterial(asset, segment, tint, effectiveQueueOverride, enableDepthMask && segTransparent, clampedDepthCutoff);
                        depthMaskMaterials[outIndex] = depthMask;
                        depthMaskBaseColors[outIndex] = tint;
                        if (depthMask != null)
                        {
                            publishedDepthMaskCount++;
                        }
                        publishedSegmentIndices.Add(sourceIndex);
                        if (!segBounds.IsEmpty)
                        {
                            combined = combined.Encapsulate(segBounds.MinX, segBounds.MinY, segBounds.MinZ);
                            combined = combined.Encapsulate(segBounds.MaxX, segBounds.MaxY, segBounds.MaxZ);
                        }
                    }

                    // Waylith 透明排序优先按子网格包围盒中心深度排，单段与多段统一共用整副骨骼（含描边外扩）包围盒确保同深度保提交序。
                    int publishedCount = pendingIndexCounts.Count;
                    for (int index = 0; index < publishedCount; index++)
                    {
                        CpuMeshData storage = meshes[index].EngineMesh.CpuStorage;
                        int indexCount = pendingIndexCounts[index];
                        storage.Bounds = combined;
                        storage.SetSubMesh(0, new SubMesh(0, indexCount, Waylith.Graphics.Meshes.MeshTopology.Triangles, 0, combined));
                        meshes[index].EngineMesh.MarkCpuStorageChanged();

                        int outlineIndexCount = pendingOutlineIndexCounts[index];
                        if (outlineIndexCount > 0 && outlineMaterials[index] != null && index < outlineMeshes.Count && outlineMeshes[index] != null)
                        {
                            CpuMeshData outlineStorage = outlineMeshes[index].EngineMesh.CpuStorage;
                            outlineStorage.Bounds = combined;
                            outlineStorage.SetSubMesh(0, new SubMesh(0, outlineIndexCount, Waylith.Graphics.Meshes.MeshTopology.Triangles, 0, combined));
                            outlineMeshes[index].EngineMesh.MarkCpuStorageChanged();
                        }
                    }

                    CommitCacheKeys(
                        instance,
                        instance.GeometryVersion,
                        reverseDepthOrder,
                        clampDepthSpan,
                        needsOutlineGeometry,
                        isOutlineOnly,
                        outlineWidthBits,
                        slotDepth,
                        maxSlotDepthSpan,
                        in materialKey,
                        publishedCount,
                        publishedOutlineCount,
                        publishedDepthMaskCount);
                    if (perfStart != 0)
                    {
                        SkeletonPerfStats.RecordMeshUpload(perfStart, publishedCount, totalUploadedTris);
                    }
                }
                finally
                {
                    pendingIndexCounts.Clear();
                    pendingOutlineIndexCounts.Clear();
                }
            }
            finally
            {
                DeepProfiler.End();
            }
        }

        static void ComputeGeometryPassFlags(
            ISkeletonInstance instance,
            SkeletonRenderEffect effect,
            int? renderQueue,
            bool writeDepth,
            out bool reverseDepthOrder,
            out bool isOutlineOnly,
            out bool clampDepthSpan,
            out bool needsOutlineGeometry,
            out int outlineWidthBits,
            out bool enableOutline,
            out bool enableDepthMask,
            out int? effectiveQueueOverride)
        {
            reverseDepthOrder = effect.Enabled && effect.RenderOrder == SkeletonRenderOrderMode.FrontToBackDepth;
            isOutlineOnly = effect.Enabled &&
                (effect.IsOutlineOnly ||
                    (ReferenceEquals(effect.NormalStraightShader, SkeletonShaders.OutlineOnly) &&
                     ReferenceEquals(effect.NormalPremultipliedShader, SkeletonShaders.OutlineOnly) &&
                     effect.NonNormalShader == null));
            float outlineWidth = effect.Enabled ? effect.OutlineWidth : 0f;
            outlineWidthBits = BitConverter.SingleToInt32Bits(outlineWidth);

            int resolvedQueue = ResolveEffectiveRenderQueue(instance, effect, renderQueue, isOutlineOnly);
            effectiveQueueOverride = renderQueue;
            // Waylith 在 renderQueue <= 2500 时先按渲染管线排序再按提交序，多段混合材质必须进入透明队列才能保住 Spine 绘制顺序。
            if (resolvedQueue <= 2500 && HasMultiSegmentOrderDependency(instance, isOutlineOnly))
            {
                resolvedQueue = 2501;
                effectiveQueueOverride = 2501;
            }

            enableOutline = effect.Enabled && effect.HasOutline && !isOutlineOnly && resolvedQueue > 2500;
            needsOutlineGeometry = enableOutline || (isOutlineOnly && outlineWidth > 0f);
            enableDepthMask = writeDepth &&
                resolvedQueue > 2500 &&
                !reverseDepthOrder &&
                !isOutlineOnly &&
                !(effect.Enabled && (effect.NormalStraightShader != null || effect.NormalPremultipliedShader != null));
            clampDepthSpan = reverseDepthOrder || enableDepthMask;
        }

        static int ResolveEffectiveRenderQueue(ISkeletonInstance instance, SkeletonRenderEffect effect, int? renderQueue, bool isOutlineOnly)
        {
            if (renderQueue.HasValue) return renderQueue.Value;

            int minQueue = int.MaxValue;
            if (effect.Enabled)
            {
                if (effect.NormalPremultipliedShader != null) minQueue = Math.Min(minQueue, effect.NormalPremultipliedShader.renderQueue);
                if (effect.NormalStraightShader != null) minQueue = Math.Min(minQueue, effect.NormalStraightShader.renderQueue);
                if (effect.NonNormalShader != null) minQueue = Math.Min(minQueue, effect.NonNormalShader.renderQueue);
            }
            if (minQueue != int.MaxValue) return minQueue;

            Shader defaultShader = isOutlineOnly ? SkeletonShaders.OutlineOnly : SkeletonShaders.Normal;
            if (defaultShader != null) return defaultShader.renderQueue;
            return instance != null ? 3000 : 3000;
        }

        static bool HasMultiSegmentOrderDependency(ISkeletonInstance instance, bool isOutlineOnly)
        {
            if (instance == null) return false;
            int count = instance.SegmentCount;
            if (count <= 1) return false;

            int candidateCount = 0;
            SkeletonBlendMode firstBlend = default;
            bool firstPma = false;
            bool hasFirst = false;
            for (int index = 0; index < count; index++)
            {
                SkeletonDrawSegment segment = instance.GetSegment(index);
                if ((isOutlineOnly && segment.BlendMode != SkeletonBlendMode.Normal) || !HasCandidateTriangles(segment)) continue;

                candidateCount++;
                if (!hasFirst)
                {
                    firstBlend = segment.BlendMode;
                    firstPma = segment.PremultipliedAlpha;
                    hasFirst = true;
                }
                else if (segment.BlendMode != firstBlend || segment.PremultipliedAlpha != firstPma)
                {
                    return true;
                }
            }
            return candidateCount > 1;
        }

        public Mesh GetMesh(int index) => meshes[index];

        public Mesh GetOutlineMesh(int index)
        {
            if (index >= 0 && index < outlineMeshes.Count && outlineMeshes[index] != null)
            {
                return outlineMeshes[index];
            }
            return meshes[index];
        }

        public Material GetMaterial(int index) => materials[index];

        // 获取指定颜色段材质创建时缓存的基础颜色，避免热路径读取 Material.color 触发属性快照重建。
        public Color GetMaterialBaseColor(int index) => materialBaseColors[index];

        public Material GetOutlineMaterial(int index) => outlineMaterials[index];

        // 获取指定描边段材质创建时缓存的基础颜色。
        public Color GetOutlineBaseColor(int index) => outlineBaseColors[index];

        public Material GetDepthMaskMaterial(int index) => depthMaskMaterials[index];

        // 获取指定深度遮罩段材质创建时缓存的基础颜色。
        public Color GetDepthMaskBaseColor(int index) => depthMaskBaseColors[index];

        public bool TryGetCachedMaterialInfo(Material material, out Color baseColor, out bool isDepthMask, out bool isOutline)
        {
            if (material != null && materialInfoIndex.TryGetValue(material, out CachedMaterialInfo info))
            {
                baseColor = info.BaseColor;
                isDepthMask = info.IsDepthMask;
                isOutline = info.IsOutline;
                return true;
            }
            baseColor = Color.white;
            isDepthMask = false;
            isOutline = false;
            return false;
        }

        public bool IsOutlineMaterial(Material material)
        {
            return material != null && OutlineCount > 0 && materialInfoIndex.TryGetValue(material, out CachedMaterialInfo info) && info.IsOutline;
        }

        public bool IsDepthMaskMaterial(Material material)
        {
            return material != null && DepthMaskCount > 0 && materialInfoIndex.TryGetValue(material, out CachedMaterialInfo info) && info.IsDepthMask;
        }

        public void Dispose()
        {
            for (int index = 0; index < meshes.Count; index++)
            {
                Mesh mesh = meshes[index];
                if (mesh != null)
                {
                    UnityEngine.Object.Destroy(mesh);
                }
            }
            for (int index = 0; index < outlineMeshes.Count; index++)
            {
                Mesh mesh = outlineMeshes[index];
                if (mesh != null)
                {
                    UnityEngine.Object.Destroy(mesh);
                }
            }

            meshes.Clear();
            outlineMeshes.Clear();
            materials.Clear();
            materialBaseColors.Clear();
            outlineMaterials.Clear();
            outlineBaseColors.Clear();
            depthMaskMaterials.Clear();
            depthMaskBaseColors.Clear();
            materialInfoIndex.Clear();
            segmentOrder.Clear();
            publishedSegmentIndices.Clear();
            pendingIndexCounts.Clear();
            cachedMeshPrefix = null;
            Count = 0;
            OutlineCount = 0;
            DepthMaskCount = 0;
            uploadedInstance = null;
            uploadedVersion = -1;
            uploadedHasOutlineGeometry = false;
            uploadedOutlineOnly = false;
            uploadedOutlineWidthBits = 0;
            hasUploadedMaterialKey = false;
            UploadRevision++;
        }

        void CommitCacheKeys(
            ISkeletonInstance instance,
            int geometryVersion,
            bool reverseDepthOrder,
            bool clampDepthSpan,
            bool hasOutlineGeometry,
            bool isOutlineOnly,
            int outlineWidthBits,
            float slotDepth,
            float maxSlotDepthSpan,
            in MaterialCacheKey materialKey,
            int publishedCount,
            int publishedOutlineCount,
            int publishedDepthMaskCount)
        {
            Count = publishedCount;
            OutlineCount = publishedOutlineCount;
            DepthMaskCount = publishedDepthMaskCount;
            RebuildMaterialIndex(publishedCount);
            uploadedInstance = instance;
            uploadedVersion = geometryVersion;
            uploadedReverseDepth = reverseDepthOrder;
            uploadedClampDepthSpan = clampDepthSpan;
            uploadedHasOutlineGeometry = hasOutlineGeometry;
            uploadedOutlineOnly = isOutlineOnly;
            uploadedOutlineWidthBits = outlineWidthBits;
            uploadedSlotDepth = slotDepth;
            uploadedMaxSlotDepthSpan = maxSlotDepthSpan;
            uploadedMaterialKey = materialKey;
            hasUploadedMaterialKey = true;
            UploadRevision++;
        }

        void RebuildMaterialIndex(int publishedCount)
        {
            materialInfoIndex.Clear();
            for (int index = 0; index < publishedCount; index++)
            {
                Material mat = materials[index];
                if (mat != null)
                {
                    materialInfoIndex[mat] = new CachedMaterialInfo(materialBaseColors[index], false, false);
                }
                Material outlineMat = outlineMaterials[index];
                if (outlineMat != null)
                {
                    materialInfoIndex[outlineMat] = new CachedMaterialInfo(outlineBaseColors[index], false, true);
                }
                Material depthMask = depthMaskMaterials[index];
                if (depthMask != null)
                {
                    materialInfoIndex[depthMask] = new CachedMaterialInfo(depthMaskBaseColors[index], true, false);
                }
            }
        }

        void EnsureOutlineMeshSlot(int index, SkeletonDataAsset asset)
        {
            cachedMeshPrefix ??= !string.IsNullOrEmpty(asset?.Source?.SkeletonFile)
                ? System.IO.Path.GetFileNameWithoutExtension(asset.Source.SkeletonFile)
                : "Skeleton";

            while (outlineMeshes.Count <= index)
            {
                int slotIndex = outlineMeshes.Count;
                Mesh mesh = new() { name = cachedMeshPrefix + "_Outline_" + slotIndex };
                mesh.MarkDynamic();
                outlineMeshes.Add(mesh);
            }
        }

        void EnsureSegmentSlot(int index, SkeletonDataAsset asset)
        {
            if (meshes.Count > index) return;

            cachedMeshPrefix ??= !string.IsNullOrEmpty(asset?.Source?.SkeletonFile)
                ? System.IO.Path.GetFileNameWithoutExtension(asset.Source.SkeletonFile)
                : "Skeleton";

            while (meshes.Count <= index)
            {
                int slotIndex = meshes.Count;
                Mesh mesh = new() { name = cachedMeshPrefix + "_" + slotIndex };
                mesh.MarkDynamic();
                meshes.Add(mesh);
                materials.Add(null);
                materialBaseColors.Add(Color.white);
                outlineMaterials.Add(null);
                outlineBaseColors.Add(Color.white);
                depthMaskMaterials.Add(null);
                depthMaskBaseColors.Add(Color.white);
            }
        }

        static bool HasCandidateTriangles(SkeletonDrawSegment segment)
        {
            if (segment.Positions == null || segment.Indices == null || segment.UVs == null || segment.Colors == null || segment.SlotOrders == null)
            {
                return false;
            }

            int vertexCount = segment.Positions.Count;
            return vertexCount > 0 &&
                segment.Indices.Count >= 3 &&
                segment.UVs.Count >= vertexCount &&
                segment.Colors.Count >= vertexCount &&
                segment.SlotOrders.Count >= vertexCount;
        }

        static Material ResolveOutlineMaterial(
            SkeletonDataAsset asset,
            SkeletonDrawSegment segment,
            Color tint,
            Shader customOutlineShader,
            int? renderQueue,
            bool enableOutline)
        {
            if (!enableOutline || segment.BlendMode != SkeletonBlendMode.Normal) return null;

            return asset.GetOutlineMaterial(segment, tint, customOutlineShader, renderQueue);
        }

        static Material ResolveDepthMaskMaterial(
            SkeletonDataAsset asset,
            SkeletonDrawSegment segment,
            Color tint,
            int? renderQueue,
            bool enableDepthMask,
            float depthAlphaCutoff)
        {
            if (!enableDepthMask || segment.BlendMode != SkeletonBlendMode.Normal) return null;

            return asset.GetDepthMaskMaterial(segment, tint, renderQueue, depthAlphaCutoff);
        }

        static Color ResolveMaterialTint(SkeletonDrawSegment segment, Color tint)
        {
            return segment.PremultipliedAlpha ? SkeletonColorMath.Premultiply(in tint) : tint;
        }

        static int WriteOutlineStorage(
            CpuMeshData cpuData,
            SkeletonDrawSegment segment,
            float slotDepth,
            bool reverseTriangles,
            float outlineWidthPixels,
            out MeshBounds segmentBounds)
        {
            ReadOnlySpan<Vector2> positions = CollectionsMarshal.AsSpan(segment.Positions);
            ReadOnlySpan<Vector2> uvs = CollectionsMarshal.AsSpan(segment.UVs);
            ReadOnlySpan<Color32> colors = CollectionsMarshal.AsSpan(segment.Colors);
            ReadOnlySpan<int> slotOrders = CollectionsMarshal.AsSpan(segment.SlotOrders);
            ReadOnlySpan<int> indices = CollectionsMarshal.AsSpan(segment.Indices);

            int vertexCount = positions.Length;
            int usableCount = indices.Length - (indices.Length % 3);
            if (vertexCount == 0 || usableCount <= 0)
            {
                segmentBounds = MeshBounds.Empty;
                return 0;
            }

            MeshIndexFormat indexFormat = vertexCount > ushort.MaxValue + 1
                ? MeshIndexFormat.UInt32
                : MeshIndexFormat.UInt16;
            cpuData.SetIndexBufferParams(usableCount, indexFormat);
            int validIndexCount = indexFormat == MeshIndexFormat.UInt16
                ? WriteValidatedIndices(indices[..usableCount], cpuData.GetIndexBuffer().AsSpan<ushort>(), vertexCount, reverseTriangles)
                : WriteValidatedIndices(indices[..usableCount], cpuData.GetIndexBuffer().AsSpan<int>(), vertexCount, reverseTriangles);
            if (validIndexCount == 0)
            {
                segmentBounds = MeshBounds.Empty;
                return 0;
            }
            if (validIndexCount < usableCount)
            {
                cpuData.SetIndexBufferParams(validIndexCount, indexFormat);
            }

            cpuData.SetVertexLayout(OutlineLayout, vertexCount);
            Span<OutlineVertex> dstVertices = cpuData.GetVertexStream(0).AsSpan<OutlineVertex>();
            for (int v = 0; v < vertexCount; v++)
            {
                Vector2 xy = positions[v];
                Vector2 uv = uvs[v];
                Color32 color = colors[v];
                dstVertices[v] = new OutlineVertex
                {
                    X = xy.x,
                    Y = slotDepth * slotOrders[v],
                    Z = xy.y,
                    R = color.r,
                    G = color.g,
                    B = color.b,
                    A = color.a,
                    U = uv.x,
                    V = uv.y,
                    MinU = 0f,
                    MinV = 0f,
                    MaxU = 1f,
                    MaxV = 1f
                };
            }

            float texWidth = segment.Texture != null && segment.Texture.width > 0 ? segment.Texture.width : 1f;
            float texHeight = segment.Texture != null && segment.Texture.height > 0 ? segment.Texture.height : 1f;
            float clampedWidth = float.IsFinite(outlineWidthPixels) ? Mathf.Clamp(outlineWidthPixels, 0f, 16f) : 0f;

            // 按同槽位附件范围计算图区 UV 边界，并对紧裁四边形沿两轴按描边像素外扩，使紧裁图可绘出外侧轮廓且不跨图区渗色。
            int runStart = 0;
            while (runStart < vertexCount)
            {
                int order = slotOrders[runStart];
                int runEnd = runStart + 1;
                while (runEnd < vertexCount && slotOrders[runEnd] == order)
                {
                    runEnd++;
                }

                float minU = float.PositiveInfinity;
                float minV = float.PositiveInfinity;
                float maxU = float.NegativeInfinity;
                float maxV = float.NegativeInfinity;
                for (int v = runStart; v < runEnd; v++)
                {
                    Vector2 uv = uvs[v];
                    if (uv.x < minU) minU = uv.x;
                    if (uv.x > maxU) maxU = uv.x;
                    if (uv.y < minV) minV = uv.y;
                    if (uv.y > maxV) maxV = uv.y;
                }

                for (int v = runStart; v < runEnd; v++)
                {
                    dstVertices[v].MinU = minU;
                    dstVertices[v].MinV = minV;
                    dstVertices[v].MaxU = maxU;
                    dstVertices[v].MaxV = maxV;
                }

                if (clampedWidth > 0f && runEnd - runStart == 4)
                {
                    Vector2 p0 = positions[runStart];
                    Vector2 p1 = positions[runStart + 1];
                    Vector2 p2 = positions[runStart + 2];
                    Vector2 p3 = positions[runStart + 3];
                    Vector2 uv0 = uvs[runStart];
                    Vector2 uv1 = uvs[runStart + 1];
                    Vector2 uv2 = uvs[runStart + 2];
                    Vector2 uv3 = uvs[runStart + 3];

                    Vector2 dpA = p1 - p0;
                    Vector2 dpB = p3 - p0;
                    Vector2 duvA = uv1 - uv0;
                    Vector2 duvB = uv3 - uv0;
                    float lenTexA = (float)Math.Sqrt((duvA.x * texWidth * duvA.x * texWidth) + (duvA.y * texHeight * duvA.y * texHeight));
                    float lenTexB = (float)Math.Sqrt((duvB.x * texWidth * duvB.x * texWidth) + (duvB.y * texHeight * duvB.y * texHeight));
                    if (lenTexA > 0.5f && lenTexB > 0.5f)
                    {
                        float fracA = Math.Min(clampedWidth / lenTexA, 2f);
                        float fracB = Math.Min(clampedWidth / lenTexB, 2f);
                        Vector2 expPosA = dpA * fracA;
                        Vector2 expPosB = dpB * fracB;
                        Vector2 expUvA = duvA * fracA;
                        Vector2 expUvB = duvB * fracB;

                        ApplyExpandedCorner(ref dstVertices[runStart], p0 - expPosA - expPosB, uv0 - expUvA - expUvB);
                        ApplyExpandedCorner(ref dstVertices[runStart + 1], p1 + expPosA - expPosB, uv1 + expUvA - expUvB);
                        ApplyExpandedCorner(ref dstVertices[runStart + 2], p2 + expPosA + expPosB, uv2 + expUvA + expUvB);
                        ApplyExpandedCorner(ref dstVertices[runStart + 3], p3 - expPosA + expPosB, uv3 - expUvA + expUvB);
                    }
                }

                runStart = runEnd;
            }

            float minX = float.PositiveInfinity;
            float minY = float.PositiveInfinity;
            float minZ = float.PositiveInfinity;
            float maxX = float.NegativeInfinity;
            float maxY = float.NegativeInfinity;
            float maxZ = float.NegativeInfinity;
            for (int v = 0; v < vertexCount; v++)
            {
                ref readonly OutlineVertex vert = ref dstVertices[v];
                if (vert.X < minX) minX = vert.X;
                if (vert.X > maxX) maxX = vert.X;
                if (vert.Y < minY) minY = vert.Y;
                if (vert.Y > maxY) maxY = vert.Y;
                if (vert.Z < minZ) minZ = vert.Z;
                if (vert.Z > maxZ) maxZ = vert.Z;
            }

            segmentBounds = new MeshBounds(minX, minY, minZ, maxX, maxY, maxZ);
            cpuData.SetSubMeshCount(1);
            return validIndexCount;
        }

        static void ApplyExpandedCorner(ref OutlineVertex vertex, Vector2 pos, Vector2 uv)
        {
            vertex.X = pos.x;
            vertex.Z = pos.y;
            vertex.U = uv.x;
            vertex.V = uv.y;
        }

        static int WriteSegmentStorage(CpuMeshData cpuData, SkeletonDrawSegment segment, float slotDepth, bool reverseTriangles, out MeshBounds segmentBounds)
        {
            ReadOnlySpan<Vector2> positions = CollectionsMarshal.AsSpan(segment.Positions);
            ReadOnlySpan<Vector2> uvs = CollectionsMarshal.AsSpan(segment.UVs);
            ReadOnlySpan<Color32> colors = CollectionsMarshal.AsSpan(segment.Colors);
            ReadOnlySpan<int> slotOrders = CollectionsMarshal.AsSpan(segment.SlotOrders);
            ReadOnlySpan<int> indices = CollectionsMarshal.AsSpan(segment.Indices);

            int vertexCount = positions.Length;
            int usableCount = indices.Length - (indices.Length % 3);
            if (vertexCount == 0 || usableCount <= 0)
            {
                segmentBounds = MeshBounds.Empty;
                return 0;
            }

            // 单遍校验并写入索引缓冲：顶点数不超过 65536 时所有有效索引必在 ushort 范围内，省去预扫描整表。
            MeshIndexFormat indexFormat = vertexCount > ushort.MaxValue + 1
                ? MeshIndexFormat.UInt32
                : MeshIndexFormat.UInt16;
            cpuData.SetIndexBufferParams(usableCount, indexFormat);
            int validIndexCount = indexFormat == MeshIndexFormat.UInt16
                ? WriteValidatedIndices(indices[..usableCount], cpuData.GetIndexBuffer().AsSpan<ushort>(), vertexCount, reverseTriangles)
                : WriteValidatedIndices(indices[..usableCount], cpuData.GetIndexBuffer().AsSpan<int>(), vertexCount, reverseTriangles);
            if (validIndexCount == 0)
            {
                segmentBounds = MeshBounds.Empty;
                return 0;
            }
            if (validIndexCount < usableCount)
            {
                cpuData.SetIndexBufferParams(validIndexCount, indexFormat);
            }

            bool useTintBlack = segment.HasDarkColor && segment.DarkColors != null && segment.DarkColors.Count >= vertexCount;
            cpuData.SetVertexLayout(useTintBlack ? TintBlackLayout : CompactLayout, vertexCount);

            float minX = float.PositiveInfinity;
            float minY = float.PositiveInfinity;
            float minZ = float.PositiveInfinity;
            float maxX = float.NegativeInfinity;
            float maxY = float.NegativeInfinity;
            float maxZ = float.NegativeInfinity;

            if (useTintBlack)
            {
                ReadOnlySpan<Color32> darkColors = CollectionsMarshal.AsSpan(segment.DarkColors);
                Span<TintBlackVertex> dstVertices = cpuData.GetVertexStream(0).AsSpan<TintBlackVertex>();
                for (int v = 0; v < vertexCount; v++)
                {
                    Vector2 xy = positions[v];
                    float y = slotDepth * slotOrders[v];
                    Vector2 uv = uvs[v];
                    Color32 color = colors[v];
                    Color32 dark = darkColors[v];

                    dstVertices[v] = new TintBlackVertex
                    {
                        X = xy.x,
                        Y = y,
                        Z = xy.y,
                        R = color.r,
                        G = color.g,
                        B = color.b,
                        A = color.a,
                        U = uv.x,
                        V = uv.y,
                        DR = dark.r,
                        DG = dark.g,
                        DB = dark.b,
                        DA = dark.a
                    };

                    if (xy.x < minX) minX = xy.x;
                    if (xy.x > maxX) maxX = xy.x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                    if (xy.y < minZ) minZ = xy.y;
                    if (xy.y > maxZ) maxZ = xy.y;
                }
            }
            else
            {
                Span<Vertex> dstVertices = cpuData.GetVertexStream(0).AsSpan<Vertex>();
                for (int v = 0; v < vertexCount; v++)
                {
                    Vector2 xy = positions[v];
                    float y = slotDepth * slotOrders[v];
                    Vector2 uv = uvs[v];
                    Color32 color = colors[v];

                    dstVertices[v] = new Vertex
                    {
                        X = xy.x,
                        Y = y,
                        Z = xy.y,
                        R = color.r,
                        G = color.g,
                        B = color.b,
                        A = color.a,
                        U = uv.x,
                        V = uv.y
                    };

                    if (xy.x < minX) minX = xy.x;
                    if (xy.x > maxX) maxX = xy.x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                    if (xy.y < minZ) minZ = xy.y;
                    if (xy.y > maxZ) maxZ = xy.y;
                }
            }

            segmentBounds = new MeshBounds(minX, minY, minZ, maxX, maxY, maxZ);
            cpuData.SetSubMeshCount(1);
            return validIndexCount;
        }

        static int WriteValidatedIndices<T>(ReadOnlySpan<int> indices, Span<T> output, int vertexCount, bool reverse)
            where T : unmanaged, System.Numerics.IBinaryInteger<T>
        {
            int destination = 0;
            uint limit = (uint)vertexCount;
            for (int offset = 0; offset < indices.Length; offset += 3)
            {
                int triangle = reverse ? indices.Length - 3 - offset : offset;
                int a = indices[triangle];
                int b = indices[triangle + 1];
                int c = indices[triangle + 2];
                if ((uint)a >= limit || (uint)b >= limit || (uint)c >= limit) continue;

                output[destination++] = T.CreateTruncating(a);
                output[destination++] = T.CreateTruncating(b);
                output[destination++] = T.CreateTruncating(c);
            }
            return destination;
        }

        static int ResolveMaxSlotOrder(ISkeletonInstance instance, int segmentCount)
        {
            int maxSlotOrder = 0;
            if (instance is IMaxSlotOrderInstance fast)
            {
                for (int index = 0; index < segmentCount; index++)
                {
                    int segMax = fast.GetSegmentMaxSlotOrder(index);
                    if (segMax > maxSlotOrder)
                    {
                        maxSlotOrder = segMax;
                    }
                }
                return maxSlotOrder;
            }

            for (int index = 0; index < segmentCount; index++)
            {
                List<int> slotOrders = instance.GetSegment(index).SlotOrders;
                if (slotOrders == null) continue;

                for (int v = 0; v < slotOrders.Count; v++)
                {
                    if (slotOrders[v] > maxSlotOrder)
                    {
                        maxSlotOrder = slotOrders[v];
                    }
                }
            }
            return maxSlotOrder;
        }

        static void BuildSegmentOrder(ISkeletonInstance instance, int count, bool reverseDepthOrder, List<int> order)
        {
            order.Clear();
            if (!reverseDepthOrder)
            {
                for (int index = 0; index < count; index++)
                {
                    order.Add(index);
                }
                return;
            }

            // 反向顺序先由前到后绘制 Normal 段写深度防内部槽位穿帮，再正序绘制非 Normal 混合段。
            for (int index = count - 1; index >= 0; index--)
            {
                if (instance.GetSegment(index).BlendMode == SkeletonBlendMode.Normal)
                {
                    order.Add(index);
                }
            }

            for (int index = 0; index < count; index++)
            {
                if (instance.GetSegment(index).BlendMode != SkeletonBlendMode.Normal)
                {
                    order.Add(index);
                }
            }
        }
    }
}
