using SpriteEvo.Profiler;
using SpriteEvo.Rendering;
using SpriteEvo.Runtime;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Verse;

namespace SpriteEvo;

// 3D 骨骼三段式（描边、主体、深度遮罩）绘制提交工具，支持按 Waylith 渲染层路由与 GPU 实例化合批。
public static class SkeletonDraw
{
    static readonly Stack<MaterialPropertyBlock> blockPool = new();

    // 不指定渲染层时提交到地图层。
    public static void Submit(SkeletonAnimatorBase animator, SkeletonMapMeshes meshes, in Matrix4x4 matrix, in Color baseTint, in SkeletonRenderEffect effect)
    {
        Submit(animator, meshes, in matrix, in baseTint, in effect, 0);
    }

    // layer = 0 为地图层，WorldCameraManager.WorldLayer 为星球 3D 层。
    public static void Submit(SkeletonAnimatorBase animator, SkeletonMapMeshes meshes, in Matrix4x4 matrix, in Color baseTint, in SkeletonRenderEffect effect,
        int layer)
    {
        Submit(animator, meshes, new DrawBatch { Matrix = matrix, Layer = layer }, in baseTint, in effect, null);
    }

    internal static void Submit(SkeletonAnimatorBase animator, SkeletonMapMeshes meshes, in Matrix4x4 matrix, in Color baseTint, in SkeletonRenderEffect effect,
        Func<bool> isStillValid)
    {
        Submit(animator, meshes, new DrawBatch { Matrix = matrix, Layer = 0 }, in baseTint, in effect, isStillValid);
    }

    public static void SubmitInstanced(SkeletonAnimatorBase animator, SkeletonMapMeshes meshes, Matrix4x4[] matrices, int instanceCount,
        in Color baseTint, in SkeletonRenderEffect effect, int layer)
    {
        if (matrices == null || instanceCount <= 0 || matrices.Length == 0) return;
        DrawBatch batch = new() { MatrixArray = matrices, InstanceCount = Math.Min(instanceCount, matrices.Length), Layer = layer };
        Submit(animator, meshes, in batch, in baseTint, in effect, null);
    }

    public static void SubmitInstanced(SkeletonAnimatorBase animator, SkeletonMapMeshes meshes, List<Matrix4x4> matrices,
        in Color baseTint, in SkeletonRenderEffect effect, int layer)
    {
        if (matrices == null || matrices.Count == 0) return;
        Submit(animator, meshes, new DrawBatch { MatrixList = matrices, Layer = layer }, in baseTint, in effect, null);
    }

    static void Submit(SkeletonAnimatorBase animator, SkeletonMapMeshes meshes, in DrawBatch batch, in Color baseTint, in SkeletonRenderEffect effect,
        Func<bool> isStillValid)
    {
        if (!UnityData.IsInMainThread || animator == null || meshes == null) return;
        int count = meshes.Count;
        if (count <= 0) return;

        long perfStart = SkeletonPerfStats.BeginTimestamp();
        int drawCalls = 0;
        int submittedSegments = 0;
        MaterialPropertyBlock block = blockPool.Count > 0 ? blockPool.Pop() : new MaterialPropertyBlock();
        bool StillValid() => isStillValid == null || isStillValid();
        try
        {
            if (meshes.OutlineCount > 0)
            {
                for (int index = 0; index < count; index++)
                {
                    if (!StillValid() || index >= meshes.Count) return;

                    Mesh mesh = meshes.GetOutlineMesh(index);
                    Material outlineMat = meshes.GetOutlineMaterial(index);
                    if (mesh == null || outlineMat == null) continue;

                    Color outlineBase = meshes.GetOutlineBaseColor(index);
                    block.Clear();
                    block.SetColor(ShaderPropertyIDs.Color, SkeletonColorMath.Multiply(in baseTint, in outlineBase));
                    SkeletonHostUtil.ApplyMapEffectProperties(block, outlineMat, in effect);
                    if (!StillValid() || mesh == null) return;
                    batch.Draw(mesh, outlineMat, block);
                    if (perfStart != 0) drawCalls++;
                }
            }

            for (int index = 0; index < count; index++)
            {
                if (!StillValid() || index >= meshes.Count) return;

                Mesh mesh = meshes.GetMesh(index);
                Material material = meshes.GetMaterial(index);
                if (mesh == null || material == null) continue;

                Color baseColor = meshes.GetMaterialBaseColor(index);
                Color tint = SkeletonColorMath.ResolveMaterialTint(in baseTint, in baseColor, animator.IsPremultiplied(material));
                block.Clear();
                block.SetColor(ShaderPropertyIDs.Color, tint);
                SkeletonHostUtil.ApplyMapEffectProperties(block, material, in effect);
                if (!StillValid() || mesh == null) return;
                batch.Draw(mesh, material, block);
                if (perfStart != 0)
                {
                    drawCalls++;
                    submittedSegments++;
                }
            }

            if (meshes.DepthMaskCount <= 0) return;
            for (int index = 0; index < count; index++)
            {
                if (!StillValid() || index >= meshes.Count) return;

                Mesh mesh = meshes.GetMesh(index);
                Material depthMask = meshes.GetDepthMaskMaterial(index);
                if (mesh == null || depthMask == null) continue;

                Color depthMaskBase = meshes.GetDepthMaskBaseColor(index);
                block.Clear();
                block.SetColor(ShaderPropertyIDs.Color, SkeletonColorMath.Multiply(in baseTint, in depthMaskBase));
                SkeletonHostUtil.ApplyDepthMaskEffectProperties(block, depthMask, in effect);
                if (!StillValid() || mesh == null) return;
                batch.Draw(mesh, depthMask, block);
                if (perfStart != 0) drawCalls++;
            }
        }
        finally
        {
            block.Clear();
            if (blockPool.Count < 8) blockPool.Push(block);
            if (perfStart != 0) SkeletonPerfStats.RecordDrawSubmit(perfStart, submittedSegments, drawCalls);
        }
    }

    readonly struct DrawBatch
    {
        public Matrix4x4 Matrix { get; init; }
        public Matrix4x4[] MatrixArray { get; init; }
        public List<Matrix4x4> MatrixList { get; init; }
        public int InstanceCount { get; init; }
        public int Layer { get; init; }

        public void Draw(Mesh mesh, Material material, MaterialPropertyBlock block)
        {
            if (MatrixArray != null)
            {
                Graphics.DrawMeshInstanced(mesh, 0, material, MatrixArray, InstanceCount, block, ShadowCastingMode.Off, false, Layer);
            }
            else if (MatrixList != null)
            {
                Graphics.DrawMeshInstanced(mesh, 0, material, MatrixList, block, ShadowCastingMode.Off, false, Layer);
            }
            else if (Layer == 0)
            {
                GenDraw.DrawMeshNowOrLater(mesh, Matrix, material, false, block);
            }
            else
            {
                Graphics.DrawMesh(mesh, Matrix, material, Layer, null, 0, block);
            }
        }
    }
}
