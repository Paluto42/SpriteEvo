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

        // 24-byte AoS layout; reuses Mesh.CpuStorage in place via MarkCpuStorageChanged
        // to avoid legacy multi-stream unpacking and native buffer reallocation.
        static readonly VertexLayout CompactLayout = new(
        [
            new(VertexAttributeSemantic.Position,  VertexAttributeFormat.Float32, 3, 0, -1),
            new(VertexAttributeSemantic.Color,     VertexAttributeFormat.UNorm8,  4, 0, -1),
            new(VertexAttributeSemantic.TexCoord0, VertexAttributeFormat.Float32, 2, 0, -1)
        ]);

        // 28-byte tint-black layout;
        // enabled only when a segment has non-zero dark colors (packed in TexCoord1).
        static readonly VertexLayout TintBlackLayout = new(
        [
            new(VertexAttributeSemantic.Position,  VertexAttributeFormat.Float32, 3, 0, -1),
            new(VertexAttributeSemantic.Color,     VertexAttributeFormat.UNorm8,  4, 0, -1),
            new(VertexAttributeSemantic.TexCoord0, VertexAttributeFormat.Float32, 2, 0, -1),
            new(VertexAttributeSemantic.TexCoord1, VertexAttributeFormat.UNorm8,  4, 0, -1)
        ]);

        readonly record struct MaterialCacheKey(
            bool ReverseDepthOrder,
            Color Tint,
            Shader StraightShader,
            Shader PremultipliedShader,
            Shader NonNormalShader,
            bool UseFill,
            bool EnableOutline,
            Shader OutlineShader,
            int? RenderQueue,
            bool EnableDepthMask,
            int DepthAlphaCutoffBits);

        readonly List<Mesh> meshes = [];
        readonly List<Material> materials = [];
        readonly List<Color> materialBaseColors = [];
        readonly List<Material> outlineMaterials = [];
        readonly List<Color> outlineBaseColors = [];
        readonly List<Material> depthMaskMaterials = [];
        readonly List<Color> depthMaskBaseColors = [];

        readonly List<int> segmentOrder = [];
        readonly List<int> publishedSegmentIndices = [];
        readonly List<int> pendingIndexCounts = [];

        string cachedMeshPrefix;
        ISkeletonInstance uploadedInstance;
        int uploadedVersion = -1;
        bool uploadedReverseDepth;
        bool uploadedClampDepthSpan;
        float uploadedSlotDepth;
        float uploadedMaxSlotDepthSpan;
        MaterialCacheKey uploadedMaterialKey;
        bool hasUploadedMaterialKey;

        public int Count { get; private set; }
        public int OutlineCount { get; private set; }
        public int DepthMaskCount { get; private set; }
        public int UploadRevision { get; private set; }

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
                UploadRevision++;
                return;
            }

            bool reverseDepthOrder = effect.Enabled && effect.RenderOrder == SkeletonRenderOrderMode.FrontToBackDepth;
            int effectiveRenderQueue = renderQueue ?? 2900;
            bool useFill = !reverseDepthOrder && effect.Enabled && effect.FillPhase > 0f;
            bool enableOutline = effect.Enabled && effect.HasOutline && effectiveRenderQueue > 2500;
            Shader outlineShader = enableOutline ? effect.OutlineShader : null;
            // Waylith 仅在 renderQueue > 2500 时按提交顺序保序，避免低队列下Depth Mask/ZWrite排到颜色段之前自我裁剪。
            bool enableDepthMask = writeDepth &&
                effectiveRenderQueue > 2500 &&
                !reverseDepthOrder &&
                !(effect.Enabled && (effect.NormalStraightShader != null || effect.NormalPremultipliedShader != null));
            float clampedDepthCutoff = float.IsFinite(depthAlphaCutoff) ? Mathf.Clamp(depthAlphaCutoff, 0.001f, 0.999f) : 0.25f;
            bool clampDepthSpan = reverseDepthOrder || enableDepthMask;

            MaterialCacheKey materialKey = new(
                reverseDepthOrder,
                tint,
                effect.Enabled ? effect.NormalStraightShader : null,
                effect.Enabled ? effect.NormalPremultipliedShader : null,
                effect.Enabled ? effect.NonNormalShader : null,
                useFill,
                enableOutline,
                outlineShader,
                renderQueue,
                enableDepthMask,
                BitConverter.SingleToInt32Bits(clampedDepthCutoff));
            bool geometryMatches =
                ReferenceEquals(uploadedInstance, instance) &&
                uploadedVersion == instance.GeometryVersion &&
                uploadedReverseDepth == reverseDepthOrder &&
                uploadedClampDepthSpan == clampDepthSpan &&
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
                    materials[outIndex] = asset.GetMapMaterial(segment, resolvedTint, effect, renderQueue);
                    materialBaseColors[outIndex] = resolvedTint;
                    Material outlineMat = ResolveOutlineMaterial(asset, segment, tint, outlineShader, renderQueue, enableOutline);
                    outlineMaterials[outIndex] = outlineMat;
                    outlineBaseColors[outIndex] = tint;
                    if (outlineMat != null)
                    {
                        updatedOutlineCount++;
                    }
                    Material depthMask = ResolveDepthMaskMaterial(asset, segment, tint, renderQueue, enableDepthMask, clampedDepthCutoff);
                    depthMaskMaterials[outIndex] = depthMask;
                    depthMaskBaseColors[outIndex] = tint;
                    if (depthMask != null)
                    {
                        updatedDepthMaskCount++;
                    }
                }

                OutlineCount = updatedOutlineCount;
                DepthMaskCount = updatedDepthMaskCount;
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

            int segmentCount = instance.SegmentCount;
            if (segmentCount <= 0)
            {
                CommitCacheKeys(instance, instance.GeometryVersion, reverseDepthOrder, clampDepthSpan, slotDepth, maxSlotDepthSpan, in materialKey, 0, 0, 0);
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
                    int maxSlotOrder = 0;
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

                if (segmentCount == 1)
                {
                    int sourceIndex = segmentOrder[0];
                    SkeletonDrawSegment segment = instance.GetSegment(sourceIndex);
                    if (HasCandidateTriangles(segment))
                    {
                        EnsureSegmentSlot(0, asset);
                        bool reverseSegmentTris = reverseDepthOrder && segment.BlendMode == SkeletonBlendMode.Normal;
                        CpuMeshData storage = meshes[0].EngineMesh.CpuStorage;
                        int indexCount = WriteSegmentStorage(storage, segment, effectiveSlotDepth, reverseSegmentTris, out MeshBounds segBounds);
                        if (indexCount > 0)
                        {
                            Color resolvedTint = ResolveMaterialTint(segment, tint);
                            Material material = asset.GetMapMaterial(segment, resolvedTint, effect, renderQueue);
                            Material outlineMat = ResolveOutlineMaterial(asset, segment, tint, outlineShader, renderQueue, enableOutline);
                            Material depthMask = ResolveDepthMaskMaterial(asset, segment, tint, renderQueue, enableDepthMask, clampedDepthCutoff);
                            storage.Bounds = segBounds;
                            storage.SetSubMesh(0, new SubMesh(0, indexCount, Waylith.Graphics.Meshes.MeshTopology.Triangles, 0, segBounds));

                            meshes[0].EngineMesh.MarkCpuStorageChanged();
                            materials[0] = material;
                            materialBaseColors[0] = resolvedTint;
                            outlineMaterials[0] = outlineMat;
                            outlineBaseColors[0] = tint;
                            depthMaskMaterials[0] = depthMask;
                            depthMaskBaseColors[0] = tint;
                            publishedSegmentIndices.Add(sourceIndex);
                            CommitCacheKeys(
                                instance,
                                instance.GeometryVersion,
                                reverseDepthOrder,
                                clampDepthSpan,
                                slotDepth,
                                maxSlotDepthSpan,
                                in materialKey,
                                1,
                                outlineMat != null ? 1 : 0,
                                depthMask != null ? 1 : 0);
                            if (perfStart != 0)
                            {
                                SkeletonPerfStats.RecordMeshUpload(perfStart, 1, indexCount / 3);
                            }
                            return;
                        }
                    }

                    CommitCacheKeys(instance, instance.GeometryVersion, reverseDepthOrder, clampDepthSpan, slotDepth, maxSlotDepthSpan, in materialKey, 0, 0, 0);
                    if (perfStart != 0)
                    {
                        SkeletonPerfStats.RecordMeshUpload(perfStart, 0, 0);
                    }
                    return;
                }

                pendingIndexCounts.Clear();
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
                        if (!HasCandidateTriangles(segment)) continue;

                        int outIndex = pendingIndexCounts.Count;
                        EnsureSegmentSlot(outIndex, asset);
                        bool reverseSegmentTris = reverseDepthOrder && segment.BlendMode == SkeletonBlendMode.Normal;
                        CpuMeshData storage = meshes[outIndex].EngineMesh.CpuStorage;
                        int indexCount = WriteSegmentStorage(storage, segment, effectiveSlotDepth, reverseSegmentTris, out MeshBounds segBounds);
                        if (indexCount <= 0) continue;

                        pendingIndexCounts.Add(indexCount);
                        if (perfStart != 0)
                        {
                            totalUploadedTris += indexCount / 3;
                        }
                        Color resolvedTint = ResolveMaterialTint(segment, tint);
                        materials[outIndex] = asset.GetMapMaterial(segment, resolvedTint, effect, renderQueue);
                        materialBaseColors[outIndex] = resolvedTint;
                        Material outlineMat = ResolveOutlineMaterial(asset, segment, tint, outlineShader, renderQueue, enableOutline);
                        outlineMaterials[outIndex] = outlineMat;
                        outlineBaseColors[outIndex] = tint;
                        if (outlineMat != null)
                        {
                            publishedOutlineCount++;
                        }
                        Material depthMask = ResolveDepthMaskMaterial(asset, segment, tint, renderQueue, enableDepthMask, clampedDepthCutoff);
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

                    // Waylith 优先按子网格包围盒中心排序。共用整个骨骼的范围，深度相同时才会按原提交顺序画各段。
                    int publishedCount = pendingIndexCounts.Count;
                    for (int index = 0; index < publishedCount; index++)
                    {
                        CpuMeshData storage = meshes[index].EngineMesh.CpuStorage;
                        int indexCount = pendingIndexCounts[index];
                        storage.Bounds = combined;
                        storage.SetSubMesh(0, new SubMesh(0, indexCount, Waylith.Graphics.Meshes.MeshTopology.Triangles, 0, combined));
                        meshes[index].EngineMesh.MarkCpuStorageChanged();
                    }

                    CommitCacheKeys(
                        instance,
                        instance.GeometryVersion,
                        reverseDepthOrder,
                        clampDepthSpan,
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
                }
            }
            finally
            {
                DeepProfiler.End();
            }
        }

        public Mesh GetMesh(int index) => meshes[index];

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
            baseColor = Color.white;
            isDepthMask = false;
            isOutline = false;
            if (material == null) return false;

            for (int index = 0; index < Count; index++)
            {
                if (ReferenceEquals(materials[index], material))
                {
                    baseColor = materialBaseColors[index];
                    return true;
                }
                if (ReferenceEquals(outlineMaterials[index], material))
                {
                    baseColor = outlineBaseColors[index];
                    isOutline = true;
                    return true;
                }
                if (ReferenceEquals(depthMaskMaterials[index], material))
                {
                    baseColor = depthMaskBaseColors[index];
                    isDepthMask = true;
                    return true;
                }
            }
            return false;
        }

        public bool IsOutlineMaterial(Material material)
        {
            if (material == null || OutlineCount == 0) return false;

            int count = Count;
            for (int index = 0; index < count; index++)
            {
                if (ReferenceEquals(outlineMaterials[index], material)) return true;
            }
            return false;
        }

        public bool IsDepthMaskMaterial(Material material)
        {
            if (material == null || DepthMaskCount == 0) return false;

            int count = Count;
            for (int index = 0; index < count; index++)
            {
                if (ReferenceEquals(depthMaskMaterials[index], material)) return true;
            }
            return false;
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

            meshes.Clear();
            materials.Clear();
            materialBaseColors.Clear();
            outlineMaterials.Clear();
            outlineBaseColors.Clear();
            depthMaskMaterials.Clear();
            depthMaskBaseColors.Clear();
            segmentOrder.Clear();
            publishedSegmentIndices.Clear();
            pendingIndexCounts.Clear();
            cachedMeshPrefix = null;
            Count = 0;
            OutlineCount = 0;
            DepthMaskCount = 0;
            uploadedInstance = null;
            uploadedVersion = -1;
            hasUploadedMaterialKey = false;
            UploadRevision++;
        }

        void CommitCacheKeys(
            ISkeletonInstance instance,
            int geometryVersion,
            bool reverseDepthOrder,
            bool clampDepthSpan,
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
            uploadedInstance = instance;
            uploadedVersion = geometryVersion;
            uploadedReverseDepth = reverseDepthOrder;
            uploadedClampDepthSpan = clampDepthSpan;
            uploadedSlotDepth = slotDepth;
            uploadedMaxSlotDepthSpan = maxSlotDepthSpan;
            uploadedMaterialKey = materialKey;
            hasUploadedMaterialKey = true;
            UploadRevision++;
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
