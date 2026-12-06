using System;
using System.Collections.Generic;
using UnityEngine;

#if SPINE42
using Spine;
using Spine42.Waylith.Assets;
namespace Spine42.Waylith.Runtime;
#else
using Spine38.Waylith.Assets;
namespace Spine38.Waylith.Runtime;
#endif

internal class SkeletonMeshBuilder
{
    static readonly int[] QuadTriangles = [0, 1, 2, 2, 3, 0];
    static readonly Color32 White32 = new(255, 255, 255, 255);

    readonly List<SkeletonRenderSegment> segments = [];

    readonly bool useClipping;
    readonly int slotCount;
    readonly byte[] visibleDirections;

    SkeletonClipping clipping;
    Color32[] slotTints;
    float[] worldVertices = new float[8];

    public List<SkeletonRenderSegment> Segments => segments;
    public int ActiveSegmentCount { get; private set; }

    public SkeletonMeshBuilder(SkeletonData data, bool useClipping, byte[] visibleDirections)
    {
        this.useClipping = useClipping;
        slotCount = data.Slots.Count;
        this.visibleDirections = visibleDirections != null && visibleDirections.Length == slotCount
            ? visibleDirections
            : null;
    }

    public bool SetSlotTint(int index, Color32 color)
    {
        if (slotTints == null)
        {
            if (ColorsEqual(color, White32)) return false;

            slotTints = new Color32[slotCount];
            Array.Fill(slotTints, White32);
            slotTints[index] = color;
            return true;
        }
        if (ColorsEqual(slotTints[index], color)) return false;

        slotTints[index] = color;
        return true;
    }

    public bool ClearSlotTint(int index)
    {
        if (slotTints == null || ColorsEqual(slotTints[index], White32)) return false;

        slotTints[index] = White32;
        return true;
    }

    static bool ColorsEqual(Color32 a, Color32 b)
    {
        return a.r == b.r && a.g == b.g && a.b == b.b && a.a == b.a;
    }

    public Color32 GetSlotTint(int index)
    {
        if (slotTints == null || (uint)index >= (uint)slotTints.Length) return Color.white;

        return slotTints[index];
    }

    public bool IsSlotVisible(int slotIndex, int? facing)
    {
        if (visibleDirections == null || !facing.HasValue || (uint)facing.Value >= 4u) return true;
        if ((uint)slotIndex >= (uint)visibleDirections.Length) return true;

        return (visibleDirections[slotIndex] & (1 << facing.Value)) != 0;
    }

    public void Build(Skeleton skeleton, int? facing)
    {
        ActiveSegmentCount = 0;
        bool filterDirections = visibleDirections != null && facing.HasValue && (uint)facing.Value < 4u;
        int mask = filterDirections ? 1 << facing.Value : (int)SpriteEvo.Runtime.SkeletonFacingMask.All;
        ExposedList<Slot> order = skeleton.DrawOrder;
        try
        {
            for (int i = 0; i < order.Count; i++)
            {
                Slot slot = order.Items[i];
                if (slot.Bone.Active && (!filterDirections || (visibleDirections[slot.Data.Index] & mask) != 0))
                {
                    if (slot.Attachment is ClippingAttachment clip && useClipping)
                    {
                        // 同一过渡槽可同时结束前一裁剪区并开启新裁剪区，必须先结束旧裁剪再启动新裁剪。
                        if (clipping != null && clipping.IsClipping)
                        {
                            clipping.ClipEnd(slot);
                        }
                        clipping ??= new SkeletonClipping();
                        clipping.ClipStart(slot, clip);
                        continue;
                    }
                    AppendSlot(skeleton, slot, i);
                }
                // 结束槽可以无附件、不可见，或属于另一个朝向；都要结束当前剪裁。
                if (clipping != null && clipping.IsClipping)
                {
                    clipping.ClipEnd(slot);
                }
            }
        }
        finally
        {
            if (clipping != null && clipping.IsClipping)
            {
                clipping.ClipEnd();
            }
        }
    }

    void AppendSlot(Skeleton skeleton, Slot slot, int order)
    {
        float[] uv;
        int[] indices;
        int coordinateCount;
        AtlasRegion region;
        Color color;
        if (slot.Attachment is RegionAttachment quad)
        {
#if SPINE42
            quad.ComputeWorldVertices(slot, worldVertices, 0, 2);
            region = (AtlasRegion)quad.Region;
#else
            quad.ComputeWorldVertices(slot.Bone, worldVertices, 0, 2);
            region = (AtlasRegion)quad.RendererObject;
#endif
            coordinateCount = 8;
            uv = quad.UVs;
            indices = QuadTriangles;
            color = new Color(quad.R, quad.G, quad.B, quad.A);
        }
        else if (slot.Attachment is MeshAttachment mesh)
        {
            coordinateCount = mesh.WorldVerticesLength;
            if (worldVertices.Length < coordinateCount)
            {
                Array.Resize(ref worldVertices, Math.Max(coordinateCount, worldVertices.Length * 2));
            }
            mesh.ComputeWorldVertices(slot, 0, coordinateCount, worldVertices, 0, 2);
#if SPINE42
            region = (AtlasRegion)mesh.Region;
#else
            region = (AtlasRegion)mesh.RendererObject;
#endif
            uv = mesh.UVs;
            indices = mesh.Triangles;
            color = new Color(mesh.R, mesh.G, mesh.B, mesh.A);
        }
        else
        {
            return;
        }

        float[] positions = worldVertices;
        int indexCount = indices.Length;
        if (clipping != null && clipping.IsClipping)
        {
#if SPINE42
            clipping.ClipTriangles(positions, indices, indexCount, uv);
#else
            clipping.ClipTriangles(positions, coordinateCount, indices, indexCount, uv);
#endif
            coordinateCount = clipping.ClippedVertices.Count;
            indexCount = clipping.ClippedTriangles.Count;
            positions = clipping.ClippedVertices.Items;
            uv = clipping.ClippedUVs.Items;
            indices = clipping.ClippedTriangles.Items;
        }
        if (indexCount < 3 || coordinateCount < 2) return;

        if (region?.page?.rendererObject is not AtlasTexture page || page.Texture == null) return;

        if (slotTints != null)
        {
            color *= (Color)slotTints[slot.Data.Index];
        }
        color.a *= skeleton.A * slot.A;
        float opacity = page.PremultipliedAlpha ? color.a : 1f;
        color.r *= skeleton.R * slot.R * opacity;
        color.g *= skeleton.G * slot.G * opacity;
        color.b *= skeleton.B * slot.B * opacity;
        Color32 darkColor = default;
        bool hasDark = false;
        if (slot.HasSecondColor)
        {
            byte dr = (byte)Mathf.Clamp(Mathf.RoundToInt(slot.R2 * 255f), 0, 255);
            byte dg = (byte)Mathf.Clamp(Mathf.RoundToInt(slot.G2 * 255f), 0, 255);
            byte db = (byte)Mathf.Clamp(Mathf.RoundToInt(slot.B2 * 255f), 0, 255);
            if (dr != 0 || dg != 0 || db != 0)
            {
                darkColor = new Color32(dr, dg, db, 255);
                hasDark = true;
            }
        }
        SkeletonRenderSegment segment = SegmentFor(page, slot.Data.BlendMode);
        segment.Append(positions, coordinateCount, uv, color, darkColor, hasDark, order, indices, indexCount);
    }

    SkeletonRenderSegment SegmentFor(AtlasTexture page, BlendMode blend)
    {
        if (ActiveSegmentCount > 0)
        {
            SkeletonRenderSegment last = segments[ActiveSegmentCount - 1];
            if (ReferenceEquals(last.Texture, page.Texture) && last.BlendMode == blend && last.PremultipliedAlpha == page.PremultipliedAlpha)
            {
                return last;
            }
        }
        if (ActiveSegmentCount == segments.Count)
        {
            segments.Add(new SkeletonRenderSegment());
        }
        SkeletonRenderSegment segment = segments[ActiveSegmentCount++];
        segment.Begin(page, blend);
        return segment;
    }
}
