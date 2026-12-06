using SpriteEvo.Runtime;
using System;
using System.Buffers;
using System.Collections.Generic;
using UnityEngine;
using UnityStubs.Gui;

namespace SpriteEvo.UI
{
    internal static class SkeletonGraphicLayout
    {
        const byte AutoBoundsAlphaThreshold = 16;
        const int TrimmedBoundsMinVertices = 48;
        const float TrimmedBoundsLowQuantile = 0.15f;
        const float TrimmedBoundsHighQuantile = 0.85f;
        const float TrimmedBoundsExpansion = 0.30f;
        internal static void ComputeTransform(
            ISkeletonInstance instance,
            in SkeletonGraphicOptions uiOptions,
            in Rect localFrame,
            float referencePixelsPerUnit,
            GraphicFitMode fitMode,
            float autoBoundsPadding,
            Vector2 contentOffset,
            float contentScale,
            bool flipX,
            ref bool hasAutoBounds,
            ref Vector2 autoBoundsMin,
            ref Vector2 autoBoundsMax,
            out Vector2 origin,
            out Vector2 scale)
        {
            scale = new Vector2(uiOptions.Scale.x, uiOptions.Scale.y);
            if (flipX)
            {
                scale.x = -scale.x;
            }

            origin = localFrame.center;

            GraphicFitMode effectiveFitMode = fitMode != GraphicFitMode.Default ? fitMode : uiOptions.FitMode;
            if (effectiveFitMode == GraphicFitMode.AutoBounds &&
                TryResolveAutoBounds(
                    instance,
                    in uiOptions,
                    in localFrame,
                    autoBoundsPadding,
                    flipX,
                    ref hasAutoBounds,
                    ref autoBoundsMin,
                    ref autoBoundsMax,
                    out Vector2 fitOrigin,
                    out Vector2 fitScale))
            {
                origin = fitOrigin;
                scale = fitScale;
            }
            else if (uiOptions.ViewHeight > 0f)
            {
                float units = localFrame.height / uiOptions.ViewHeight;
                origin.x -= uiOptions.Center.x * units;
                origin.y -= uiOptions.Center.y * units;
                scale *= 100f * units;
            }
            else
            {
                float ppu = float.IsFinite(referencePixelsPerUnit) && referencePixelsPerUnit > 0f
                    ? referencePixelsPerUnit
                    : 100f;
                scale *= ppu;
            }

            if (float.IsFinite(contentScale) && contentScale > 0f && contentScale != 1f)
            {
                origin = localFrame.center + ((origin - localFrame.center) * contentScale);
                scale *= contentScale;
            }

            if (float.IsFinite(contentOffset.x) && float.IsFinite(contentOffset.y))
            {
                origin += contentOffset;
            }
        }

        internal static void AppendClippedTriangle(List<GuiVertex> output, in Rect frame, ReadOnlySpan<GuiVertex> triangle)
        {
            int first = Outside(triangle[0].position, in frame);
            int second = Outside(triangle[1].position, in frame);
            int third = Outside(triangle[2].position, in frame);
            if ((first | second | third) == 0)
            {
                output.Add(triangle[0]);
                output.Add(triangle[1]);
                output.Add(triangle[2]);
                return;
            }

            if ((first & second & third) != 0) return;

            Span<GuiVertex> a = stackalloc GuiVertex[8];
            Span<GuiVertex> b = stackalloc GuiVertex[8];
            int count = ClipEdge(triangle, b, frame.xMin, true, true);
            count = ClipEdge(b[..count], a, frame.xMax, true, false);
            count = ClipEdge(a[..count], b, frame.yMin, false, true);
            count = ClipEdge(b[..count], a, frame.yMax, false, false);
            for (int index = 2; index < count; index++)
            {
                output.Add(a[0]);
                output.Add(a[index - 1]);
                output.Add(a[index]);
            }
        }

        internal static Vector2 SkeletonToLocal(in Vector2 skelPos, in Vector2 origin, in Vector2 scale)
        {
            return new Vector2(
                origin.x + (skelPos.x * scale.x),
                origin.y + (skelPos.y * scale.y));
        }

        internal static Vector2 LocalToGui(in Vector2 localPos, float centerX, float centerY)
        {
            // 骨架与构图布局为 Y 向上；统一在此向 IMGUI 的 Y 向下坐标翻转。
            return new Vector2(centerX + localPos.x, centerY - localPos.y);
        }

        internal static Color32 MultiplyColor(Color32 vertexColor, in Color tint)
        {
            return new Color32(
                MultiplyChannel(vertexColor.r, tint.r),
                MultiplyChannel(vertexColor.g, tint.g),
                MultiplyChannel(vertexColor.b, tint.b),
                MultiplyChannel(vertexColor.a, tint.a));
        }

        // 仅对 Tint Black 暗部应用整体 RGB 染色；不乘 Alpha 以避免 PMA 着色器二次预乘。
        internal static Color32 MultiplyDarkRgb(Color32 darkColor, in Color tint)
        {
            if (darkColor.r == 0 && darkColor.g == 0 && darkColor.b == 0) return default;

            return new Color32(
                MultiplyChannel(darkColor.r, tint.r),
                MultiplyChannel(darkColor.g, tint.g),
                MultiplyChannel(darkColor.b, tint.b),
                darkColor.a);
        }

        static byte MultiplyChannel(byte channel, float factor)
        {
            float scaled = (channel * factor) + 0.5f;
            if (scaled <= 0f) return 0;
            if (scaled >= 255f) return 255;
            return (byte)scaled;
        }

        static bool TryResolveAutoBounds(
            ISkeletonInstance instance,
            in SkeletonGraphicOptions uiOptions,
            in Rect localFrame,
            float autoBoundsPadding,
            bool flipX,
            ref bool hasAutoBounds,
            ref Vector2 autoBoundsMin,
            ref Vector2 autoBoundsMax,
            out Vector2 origin,
            out Vector2 scale)
        {
            float absScaleX = Math.Abs(uiOptions.Scale.x);
            float absScaleY = Math.Abs(uiOptions.Scale.y);
            if (!hasAutoBounds && TryMeasureSkeletonBounds(instance, out Vector2 min, out Vector2 max))
            {
                float measuredWidth = (max.x - min.x) * absScaleX;
                float measuredHeight = (max.y - min.y) * absScaleY;
                if (measuredWidth > 0.0001f && measuredHeight > 0.0001f)
                {
                    autoBoundsMin = min;
                    autoBoundsMax = max;
                    hasAutoBounds = true;
                }
            }

            if (!hasAutoBounds)
            {
                origin = localFrame.center;
                scale = Vector2.one;
                return false;
            }

            float boundsWidth = (autoBoundsMax.x - autoBoundsMin.x) * absScaleX;
            float boundsHeight = (autoBoundsMax.y - autoBoundsMin.y) * absScaleY;
            if (boundsWidth <= 0.0001f || boundsHeight <= 0.0001f)
            {
                hasAutoBounds = false;
                origin = localFrame.center;
                scale = Vector2.one;
                return false;
            }

            float rawPadding = autoBoundsPadding >= 0f ? autoBoundsPadding : uiOptions.AutoBoundsPadding;
            float padding = Math.Clamp(rawPadding, 0f, 0.45f);
            float fitWidth = localFrame.width * (1f - (2f * padding));
            float fitHeight = localFrame.height * (1f - (2f * padding));
            float fitUnits = Math.Min(fitWidth / boundsWidth, fitHeight / boundsHeight);

            float signedScaleX = flipX ? -uiOptions.Scale.x : uiOptions.Scale.x;
            float signedScaleY = uiOptions.Scale.y;
            float centerX = (autoBoundsMin.x + autoBoundsMax.x) * 0.5f;
            float centerY = (autoBoundsMin.y + autoBoundsMax.y) * 0.5f;

            scale = new Vector2(signedScaleX * fitUnits, signedScaleY * fitUnits);
            origin = new Vector2(localFrame.center.x - (centerX * scale.x), localFrame.center.y - (centerY * scale.y));
            return true;
        }

        // 优先忽略非 Normal 混合特效层与近透明槽位，并对复杂网格按主体分位数裁边，防止巨型背景/特效把构图拉偏。
        static bool TryMeasureSkeletonBounds(ISkeletonInstance instance, out Vector2 min, out Vector2 max)
        {
            if (TryMeasureSkeletonBoundsPass(instance, true, out min, out max)) return true;

            return TryMeasureSkeletonBoundsPass(instance, false, out min, out max);
        }

        static bool TryMeasureSkeletonBoundsPass(ISkeletonInstance instance, bool normalOpaqueOnly, out Vector2 min, out Vector2 max)
        {
            int capacity = 0;
            for (int segIndex = 0; segIndex < instance.SegmentCount; segIndex++)
            {
                SkeletonDrawSegment segment = instance.GetSegment(segIndex);
                if (!ShouldIncludeSegmentInAutoBounds(in segment, normalOpaqueOnly)) continue;

                capacity += segment.Positions.Count;
            }

            if (capacity <= 0)
            {
                min = Vector2.zero;
                max = Vector2.zero;
                return false;
            }

            float[] xs = ArrayPool<float>.Shared.Rent(capacity);
            float[] ys = ArrayPool<float>.Shared.Rent(capacity);
            try
            {
                int count = 0;
                float minX = float.MaxValue;
                float minY = float.MaxValue;
                float maxX = float.MinValue;
                float maxY = float.MinValue;

                for (int segIndex = 0; segIndex < instance.SegmentCount; segIndex++)
                {
                    SkeletonDrawSegment segment = instance.GetSegment(segIndex);
                    if (!ShouldIncludeSegmentInAutoBounds(in segment, normalOpaqueOnly)) continue;

                    List<Vector2> positions = segment.Positions;
                    List<Color32> colors = segment.Colors;
                    bool checkAlpha = normalOpaqueOnly && colors != null && colors.Count >= positions.Count;
                    for (int i = 0; i < positions.Count; i++)
                    {
                        if (checkAlpha && colors[i].a < AutoBoundsAlphaThreshold) continue;

                        Vector2 pos = positions[i];
                        if (!float.IsFinite(pos.x) || !float.IsFinite(pos.y)) continue;

                        xs[count] = pos.x;
                        ys[count] = pos.y;
                        count++;
                        if (pos.x < minX) minX = pos.x;
                        if (pos.x > maxX) maxX = pos.x;
                        if (pos.y < minY) minY = pos.y;
                        if (pos.y > maxY) maxY = pos.y;
                    }
                }

                if (count <= 0)
                {
                    min = Vector2.zero;
                    max = Vector2.zero;
                    return false;
                }

                if (count >= TrimmedBoundsMinVertices)
                {
                    ComputeTrimmedAxisBounds(xs, count, minX, maxX, out minX, out maxX);
                    ComputeTrimmedAxisBounds(ys, count, minY, maxY, out minY, out maxY);
                }

                if (maxX - minX <= 0.0001f || maxY - minY <= 0.0001f)
                {
                    min = Vector2.zero;
                    max = Vector2.zero;
                    return false;
                }

                min = new Vector2(minX, minY);
                max = new Vector2(maxX, maxY);
                return true;
            }
            finally
            {
                ArrayPool<float>.Shared.Return(xs);
                ArrayPool<float>.Shared.Return(ys);
            }
        }

        static bool ShouldIncludeSegmentInAutoBounds(in SkeletonDrawSegment segment, bool normalOpaqueOnly)
        {
            if (segment.Positions == null || segment.Indices == null || segment.Indices.Count < 3) return false;
            if (normalOpaqueOnly && segment.BlendMode != SkeletonBlendMode.Normal) return false;

            return segment.Positions.Count > 0;
        }

        static void ComputeTrimmedAxisBounds(float[] values, int count, float fullMin, float fullMax, out float trimmedMin, out float trimmedMax)
        {
            Array.Sort(values, 0, count);
            int lowIndex = Math.Clamp((int)((count - 1) * TrimmedBoundsLowQuantile), 0, count - 1);
            int highIndex = Math.Clamp((int)((count - 1) * TrimmedBoundsHighQuantile), lowIndex, count - 1);
            float coreMin = values[lowIndex];
            float coreMax = values[highIndex];
            float coreSpan = coreMax - coreMin;
            if (coreSpan <= 0.0001f)
            {
                trimmedMin = fullMin;
                trimmedMax = fullMax;
                return;
            }

            // 以主体分位区间向两侧各外扩 30% 并钳位到真实包围盒，紧凑小人无裁切、巨幅背景/粒子被截除。
            float margin = coreSpan * TrimmedBoundsExpansion;
            trimmedMin = Math.Max(fullMin, coreMin - margin);
            trimmedMax = Math.Min(fullMax, coreMax + margin);
        }

        static int Outside(Vector2 position, in Rect frame)
        {
            int x = position.x < frame.xMin ? 1 : position.x > frame.xMax ? 2 : 0;
            int y = position.y < frame.yMin ? 4 : position.y > frame.yMax ? 8 : 0;
            return x | y;
        }

        static int ClipEdge(ReadOnlySpan<GuiVertex> input, Span<GuiVertex> output, float edge, bool horizontal, bool keepGreater)
        {
            if (input.IsEmpty) return 0;

            int count = 0;
            GuiVertex previous = input[^1];
            float last = horizontal ? previous.position.x : previous.position.y;
            for (int index = 0; index < input.Length; index++)
            {
                GuiVertex current = input[index];
                float next = horizontal ? current.position.x : current.position.y;
                if ((last < edge && next > edge) || (last > edge && next < edge))
                {
                    float t = (edge - last) / (next - last);
                    Color lerpedColor = Color.LerpUnclamped((Color)previous.color, (Color)current.color, t);
                    output[count++] = new GuiVertex
                    {
                        position = Vector2.LerpUnclamped(previous.position, current.position, t),
                        uv = Vector2.LerpUnclamped(previous.uv, current.uv, t),
                        color = (Color32)lerpedColor
                    };
                }

                if (keepGreater ? next >= edge : next <= edge)
                {
                    output[count++] = current;
                }

                previous = current;
                last = next;
            }

            return count;
        }
    }
}
