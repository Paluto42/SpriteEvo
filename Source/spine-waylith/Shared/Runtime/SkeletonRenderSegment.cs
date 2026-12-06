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

internal class SkeletonRenderSegment
{
    public List<Vector2> Positions { get; } = [];
    public List<Vector2> UVs { get; } = [];
    public List<Color32> Colors { get; } = [];
    public List<Color32> DarkColors { get; } = [];
    public List<int> Indices { get; } = [];
    public List<int> SlotOrders { get; } = [];
    public Texture2D Texture { get; private set; }
    public BlendMode BlendMode { get; private set; }
    public bool PremultipliedAlpha { get; private set; }
    public bool HasDarkColor { get; private set; }
    public int MaxSlotOrder { get; private set; }

    internal void Begin(AtlasTexture page, BlendMode blend)
    {
        Texture = page.Texture;
        BlendMode = blend;
        PremultipliedAlpha = page.PremultipliedAlpha;
        HasDarkColor = false;
        MaxSlotOrder = 0;
        Positions.Clear();
        UVs.Clear();
        Colors.Clear();
        DarkColors.Clear();
        Indices.Clear();
        SlotOrders.Clear();
    }

    internal void Append(float[] positions, int coordinateCount, float[] uv, Color32 color, Color32 darkColor, bool hasDark,
        int order, int[] indices, int indexCount)
    {
        int localVertexCount = coordinateCount / 2;
        int usableIndices = indexCount - (indexCount % 3);
        if (localVertexCount <= 0 || usableIndices <= 0) return;

        int firstVertex = Positions.Count;
        bool verticesAdded = false;
        for (int t = 0; t < usableIndices; t += 3)
        {
            int i0 = indices[t];
            int i1 = indices[t + 1];
            int i2 = indices[t + 2];
            if ((uint)i0 >= (uint)localVertexCount ||
                (uint)i1 >= (uint)localVertexCount ||
                (uint)i2 >= (uint)localVertexCount)
            {
                continue;
            }

            if (!verticesAdded)
            {
                if (hasDark && !HasDarkColor)
                {
                    HasDarkColor = true;
                    for (int existing = 0; existing < firstVertex; existing++)
                    {
                        DarkColors.Add(default);
                    }
                }

                if (order > MaxSlotOrder)
                {
                    MaxSlotOrder = order;
                }
                int usableCoords = localVertexCount * 2;
                for (int v = 0; v < usableCoords; v += 2)
                {
                    Positions.Add(new Vector2(positions[v], positions[v + 1]));
                    UVs.Add(new Vector2(uv[v], uv[v + 1]));
                    Colors.Add(color);
                    if (HasDarkColor)
                    {
                        DarkColors.Add(darkColor);
                    }
                    SlotOrders.Add(order);
                }
                verticesAdded = true;
            }

            Indices.Add(firstVertex + i0);
            Indices.Add(firstVertex + i1);
            Indices.Add(firstVertex + i2);
        }
    }
}
