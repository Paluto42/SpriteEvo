using System.Diagnostics;
using UnityEngine;
using Verse;

namespace SpriteEvo.Profiler
{
    // 管线单帧性能采样数据（PeakFrame 按字段汇总历史最大值，FrameIndex 固定为 0）。
    public struct SkeletonPerfFrame
    {
        public int FrameIndex;
        public int AdvanceCount;
        public long AdvanceTicks;
        public int PrepareGeometryCount;
        public long PrepareGeometryTicks;
        public int MeshUploadCount;
        public long MeshUploadTicks;
        public int MaterialRebindCount;
        public int PortraitSyncCount;
        public int DrawSubmitCount;
        public int DrawCallCount;
        public long DrawSubmitTicks;
        public int UploadedSegments;
        public int UploadedTriangles;
        public int SubmittedSegments;

        public readonly double AdvanceMs => TicksToMs(AdvanceTicks);
        public readonly double PrepareGeometryMs => TicksToMs(PrepareGeometryTicks);
        public readonly double MeshUploadMs => TicksToMs(MeshUploadTicks);
        public readonly double DrawSubmitMs => TicksToMs(DrawSubmitTicks);
        public readonly double TotalTrackedMs => TicksToMs(AdvanceTicks + PrepareGeometryTicks + MeshUploadTicks + DrawSubmitTicks);

        public static double TicksToMs(long ticks)
        {
            return ticks > 0 ? (ticks * 1000.0) / Stopwatch.Frequency : 0.0;
        }
    }

    /// <summary>轻量级零分配骨骼性能探针（主线程专用）；关闭时各热路径仅执行一次静态布尔判断。</summary>
    public static class SkeletonPerfStats
    {
        const double EmaAlpha = 0.12;

        static bool externalEnabled;
        static bool inspectorEnabled;
        static bool hasFrame;
        static int recordedFrames;

        static SkeletonPerfFrame currentFrame;
        static SkeletonPerfFrame lastFrame;
        static SkeletonPerfFrame peakFrame;

        static double peakTotalMs;
        static double smoothedTotalMs;
        static double smoothedAdvanceMs;
        static double smoothedGeometryMs;
        static double smoothedUploadMs;
        static double smoothedDrawMs;

        /// <summary>是否启用性能采样（外部开关与检视器开关任一为 true 即生效）；写入仅修改外部开关，不干扰检视器内部状态。</summary>
        public static bool Enabled
        {
            get => externalEnabled || inspectorEnabled;
            set
            {
                if (UnityData.IsInMainThread)
                {
                    externalEnabled = value;
                }
            }
        }

        internal static bool ExternalEnabled => externalEnabled;

        internal static bool InspectorEnabled
        {
            get => inspectorEnabled;
            set
            {
                if (UnityData.IsInMainThread)
                {
                    inspectorEnabled = value;
                }
            }
        }

        /// <summary>最近一个已结算帧的采样数据（非主线程返回默认值）。</summary>
        public static SkeletonPerfFrame LastFrame => UnityData.IsInMainThread ? lastFrame : default;

        /// <summary>当前正在累加中的帧采样数据（非主线程返回默认值）。</summary>
        public static SkeletonPerfFrame CurrentFrame => UnityData.IsInMainThread ? currentFrame : default;

        /// <summary>各指标历史峰值记录（按字段独立取最大，无单一帧序号，FrameIndex 固定为 0；非主线程返回默认值）。</summary>
        public static SkeletonPerfFrame PeakFrame => UnityData.IsInMainThread ? peakFrame : default;

        /// <summary>历史单帧总耗时峰值（毫秒）。</summary>
        public static double PeakTotalMs => UnityData.IsInMainThread ? peakTotalMs : 0.0;

        /// <summary>滑动平均单帧总耗时（毫秒）。</summary>
        public static double SmoothedTotalMs => UnityData.IsInMainThread ? smoothedTotalMs : 0.0;

        /// <summary>滑动平均动画推进耗时（毫秒）。</summary>
        public static double SmoothedAdvanceMs => UnityData.IsInMainThread ? smoothedAdvanceMs : 0.0;

        /// <summary>滑动平均几何生成耗时（毫秒）。</summary>
        public static double SmoothedGeometryMs => UnityData.IsInMainThread ? smoothedGeometryMs : 0.0;

        /// <summary>滑动平均网格上传耗时（毫秒）。</summary>
        public static double SmoothedUploadMs => UnityData.IsInMainThread ? smoothedUploadMs : 0.0;

        /// <summary>滑动平均绘制提交耗时（毫秒）。</summary>
        public static double SmoothedDrawMs => UnityData.IsInMainThread ? smoothedDrawMs : 0.0;

        /// <summary>已结算的采样帧总数。</summary>
        public static int RecordedFrames => UnityData.IsInMainThread ? recordedFrames : 0;

        /// <summary>推进采样帧边界；若帧号变化则结算上一帧并开启新帧。</summary>
        public static void EnsureFrame(int frameIndex)
        {
            if (!Enabled || !UnityData.IsInMainThread) return;

            if (!hasFrame)
            {
                hasFrame = true;
                currentFrame = new SkeletonPerfFrame { FrameIndex = frameIndex };
                return;
            }

            if (currentFrame.FrameIndex == frameIndex) return;

            CommitCurrentFrame();
            currentFrame = new SkeletonPerfFrame { FrameIndex = frameIndex };
        }

        /// <summary>立即结算当前活动帧并清空累加器；无活动帧时忽略，不制造空帧。</summary>
        public static void FlushFrame()
        {
            if (!UnityData.IsInMainThread || !hasFrame) return;

            CommitCurrentFrame();
            hasFrame = false;
            currentFrame = default;
        }

        /// <summary>重置所有历史峰值（保留当前滑动均值与帧序号）。</summary>
        public static void ResetPeak()
        {
            if (!UnityData.IsInMainThread) return;

            peakFrame = default;
            peakTotalMs = 0.0;
        }

        /// <summary>清空全部采样数据、峰值与滑动均值。</summary>
        public static void Reset()
        {
            if (!UnityData.IsInMainThread) return;

            hasFrame = false;
            recordedFrames = 0;
            currentFrame = default;
            lastFrame = default;
            peakFrame = default;
            peakTotalMs = 0.0;
            smoothedTotalMs = 0.0;
            smoothedAdvanceMs = 0.0;
            smoothedGeometryMs = 0.0;
            smoothedUploadMs = 0.0;
            smoothedDrawMs = 0.0;
        }

        internal static long BeginTimestamp()
        {
            return (externalEnabled || inspectorEnabled) && UnityData.IsInMainThread ? Stopwatch.GetTimestamp() : 0;
        }

        internal static void RecordAdvance(long startTicks)
        {
            if (!(externalEnabled || inspectorEnabled) || startTicks == 0 || !UnityData.IsInMainThread) return;

            RollAutoFrame();
            currentFrame.AdvanceCount++;
            currentFrame.AdvanceTicks += ElapsedTicks(startTicks);
        }

        internal static void RecordPrepareGeometry(long startTicks)
        {
            if (!(externalEnabled || inspectorEnabled) || startTicks == 0 || !UnityData.IsInMainThread) return;

            RollAutoFrame();
            currentFrame.PrepareGeometryCount++;
            currentFrame.PrepareGeometryTicks += ElapsedTicks(startTicks);
        }

        internal static void RecordMeshUpload(long startTicks, int segments, int triangles)
        {
            if (!(externalEnabled || inspectorEnabled) || startTicks == 0 || !UnityData.IsInMainThread) return;

            RollAutoFrame();
            currentFrame.MeshUploadCount++;
            currentFrame.MeshUploadTicks += ElapsedTicks(startTicks);
            if (segments > 0)
            {
                currentFrame.UploadedSegments += segments;
            }
            if (triangles > 0)
            {
                currentFrame.UploadedTriangles += triangles;
            }
        }

        internal static void RecordMaterialRebind()
        {
            if (!(externalEnabled || inspectorEnabled) || !UnityData.IsInMainThread) return;

            RollAutoFrame();
            currentFrame.MaterialRebindCount++;
        }

        internal static void RecordPortraitSync()
        {
            if (!(externalEnabled || inspectorEnabled) || !UnityData.IsInMainThread) return;

            RollAutoFrame();
            currentFrame.PortraitSyncCount++;
        }

        internal static void RecordDrawSubmit(long startTicks, int segments, int drawCalls)
        {
            if (!(externalEnabled || inspectorEnabled) || startTicks == 0 || !UnityData.IsInMainThread) return;

            RollAutoFrame();
            currentFrame.DrawSubmitCount++;
            currentFrame.DrawSubmitTicks += ElapsedTicks(startTicks);
            if (segments > 0)
            {
                currentFrame.SubmittedSegments += segments;
            }
            if (drawCalls > 0)
            {
                currentFrame.DrawCallCount += drawCalls;
            }
        }

        static long ElapsedTicks(long startTicks)
        {
            long elapsed = Stopwatch.GetTimestamp() - startTicks;
            return elapsed > 0 ? elapsed : 0;
        }

        static void RollAutoFrame()
        {
            int unityFrame = Time.frameCount;
            if (!hasFrame)
            {
                hasFrame = true;
                currentFrame = new SkeletonPerfFrame { FrameIndex = unityFrame };
                return;
            }

            // 无头环境下 Time.frameCount 恒为 0，若外部已通过 EnsureFrame 设定显式帧号则保持写入该帧；真实运行时帧号变化即滚动。
            if (unityFrame == 0 && currentFrame.FrameIndex != 0) return;
            if (unityFrame == currentFrame.FrameIndex) return;

            CommitCurrentFrame();
            currentFrame = new SkeletonPerfFrame { FrameIndex = unityFrame };
        }

        static void CommitCurrentFrame()
        {
            lastFrame = currentFrame;
            recordedFrames++;

            if (lastFrame.AdvanceCount > peakFrame.AdvanceCount) peakFrame.AdvanceCount = lastFrame.AdvanceCount;
            if (lastFrame.AdvanceTicks > peakFrame.AdvanceTicks) peakFrame.AdvanceTicks = lastFrame.AdvanceTicks;
            if (lastFrame.PrepareGeometryCount > peakFrame.PrepareGeometryCount) peakFrame.PrepareGeometryCount = lastFrame.PrepareGeometryCount;
            if (lastFrame.PrepareGeometryTicks > peakFrame.PrepareGeometryTicks) peakFrame.PrepareGeometryTicks = lastFrame.PrepareGeometryTicks;
            if (lastFrame.MeshUploadCount > peakFrame.MeshUploadCount) peakFrame.MeshUploadCount = lastFrame.MeshUploadCount;
            if (lastFrame.MeshUploadTicks > peakFrame.MeshUploadTicks) peakFrame.MeshUploadTicks = lastFrame.MeshUploadTicks;
            if (lastFrame.MaterialRebindCount > peakFrame.MaterialRebindCount) peakFrame.MaterialRebindCount = lastFrame.MaterialRebindCount;
            if (lastFrame.PortraitSyncCount > peakFrame.PortraitSyncCount) peakFrame.PortraitSyncCount = lastFrame.PortraitSyncCount;
            if (lastFrame.DrawSubmitCount > peakFrame.DrawSubmitCount) peakFrame.DrawSubmitCount = lastFrame.DrawSubmitCount;
            if (lastFrame.DrawCallCount > peakFrame.DrawCallCount) peakFrame.DrawCallCount = lastFrame.DrawCallCount;
            if (lastFrame.DrawSubmitTicks > peakFrame.DrawSubmitTicks) peakFrame.DrawSubmitTicks = lastFrame.DrawSubmitTicks;
            if (lastFrame.UploadedSegments > peakFrame.UploadedSegments) peakFrame.UploadedSegments = lastFrame.UploadedSegments;
            if (lastFrame.UploadedTriangles > peakFrame.UploadedTriangles) peakFrame.UploadedTriangles = lastFrame.UploadedTriangles;
            if (lastFrame.SubmittedSegments > peakFrame.SubmittedSegments) peakFrame.SubmittedSegments = lastFrame.SubmittedSegments;

            double totalMs = lastFrame.TotalTrackedMs;
            double advMs = lastFrame.AdvanceMs;
            double geoMs = lastFrame.PrepareGeometryMs;
            double uploadMs = lastFrame.MeshUploadMs;
            double drawMs = lastFrame.DrawSubmitMs;

            if (totalMs > peakTotalMs)
            {
                peakTotalMs = totalMs;
            }

            if (recordedFrames == 1)
            {
                smoothedTotalMs = totalMs;
                smoothedAdvanceMs = advMs;
                smoothedGeometryMs = geoMs;
                smoothedUploadMs = uploadMs;
                smoothedDrawMs = drawMs;
            }
            else
            {
                smoothedTotalMs += (totalMs - smoothedTotalMs) * EmaAlpha;
                smoothedAdvanceMs += (advMs - smoothedAdvanceMs) * EmaAlpha;
                smoothedGeometryMs += (geoMs - smoothedGeometryMs) * EmaAlpha;
                smoothedUploadMs += (uploadMs - smoothedUploadMs) * EmaAlpha;
                smoothedDrawMs += (drawMs - smoothedDrawMs) * EmaAlpha;
            }
        }
    }
}
