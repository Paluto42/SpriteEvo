using SpriteEvo.Assets;
using SpriteEvo.Behaviors;
using SpriteEvo.Profiler;
using SpriteEvo.Runtime;
using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace SpriteEvo.UI
{
    internal sealed class SkelInspectorPerfPane
    {
        enum PerfSortMode : byte
        {
            Triangles = 0,
            Segments = 1,
            Bones = 2,
            Slots = 3
        }

        readonly struct PerfInstanceRow
        {
            public readonly SkeletonHandle Handle;
            public readonly string AnimName;
            public readonly int Segments;
            public readonly int Triangles;
            public readonly int Bones;
            public readonly int Slots;

            public PerfInstanceRow(
                SkeletonHandle handle,
                string animName,
                int segments,
                int triangles,
                int bones,
                int slots)
            {
                Handle = handle;
                AnimName = animName;
                Segments = segments;
                Triangles = triangles;
                Bones = bones;
                Slots = slots;
            }
        }

        sealed class CachedRowText
        {
            public SkeletonHostKind HostKind;
            public Thing Thing;
            public Pawn Pawn;
            public SkeletonDefBase Def;
            public string Channel;
            public string EntityName;
            public string Label;
            public int Segments = int.MinValue;
            public int Triangles = int.MinValue;
            public int Bones = int.MinValue;
            public int Slots = int.MinValue;
            public string SegmentsText;
            public string TrianglesText;
            public string BonesText;
            public string SlotsText;
        }

        const float MetricsRefreshIntervalSeconds = 0.5f;
        const float RowHeight = 22f;

        static readonly Color AdvanceBarColor = new(0.42f, 0.62f, 0.82f, 0.90f);
        static readonly Color GeometryBarColor = new(0.76f, 0.60f, 0.34f, 0.90f);
        static readonly Color UploadBarColor = new(0.74f, 0.42f, 0.40f, 0.90f);
        static readonly Color DrawBarColor = new(0.44f, 0.68f, 0.50f, 0.90f);

        readonly List<PerfInstanceRow> rows = [];
        readonly Dictionary<SkeletonHandle, CachedRowText> rowTextCache = new(ReferenceEqualityComparer.Instance);
        readonly List<SkeletonHandle> tmpStaleCacheKeys = [];
        PerfSortMode sortMode = PerfSortMode.Triangles;
        Vector2 leftScroll;
        Vector2 rightScroll;
        float lastLeftContentHeight = 520f;
        float lastRowsRefreshTime = -1f;
        int lastHandleCount = -1;
        bool sortDirty = true;

        // 按固定时间窗口聚合已结算帧并间歇刷新 UI，避免渲染帧率高于游戏 TPS 时读数在有/无 Tick 帧之间高频跳变。
        int lastObservedRecordedFrames = -1;
        float lastPublishTime = -1f;
        float lastLiveCountersTime = -1f;
        bool hasPublishedDisplay;
        bool metricsDirty = true;
        bool lastObservedEnabled;

        int windowFrames;
        long windowAdvCount;
        long windowAdvTicks;
        long windowGeoCount;
        long windowGeoTicks;
        long windowUpCount;
        long windowUpTicks;
        long windowDrawCount;
        long windowDrawTicks;
        long windowUpSegs;
        long windowUpTris;
        long windowDrawCalls;
        long windowSubSegs;
        long windowMatRebinds;
        long windowPortraitSyncs;

        double displayAdvMs;
        double displayGeoMs;
        double displayUpMs;
        double displayDrawMs;

        string cachedStatusBadge = "Perf · Paused";
        string cachedFrameBadge = "Paused";
        string cachedSummaryLine = "Avg: 0.00 ms   EMA: 0.00 ms   Peak: 0.00 ms";
        string cachedAdvCount = "0", cachedAdvAvg = "0.00", cachedAdvEma = "0.00", cachedAdvPeak = "0.00";
        string cachedGeoCount = "0", cachedGeoAvg = "0.00", cachedGeoEma = "0.00", cachedGeoPeak = "0.00";
        string cachedUpCount = "0", cachedUpAvg = "0.00", cachedUpEma = "0.00", cachedUpPeak = "0.00";
        string cachedDrawCount = "0", cachedDrawAvg = "0.00", cachedDrawEma = "0.00", cachedDrawPeak = "0.00";
        string cachedUploadThru = "0 / 0   (Peak 0 / 0)";
        string cachedDrawThru = "0 / 0   (Peak 0 / 0)";
        string cachedMatRebind = "0   (Peak 0)";
        string cachedPortraitSync = "0   (Peak 0)";
        string cachedHostTotalBadge = "Total 0";
        string cachedPawnDirect = "0  /  0";
        string cachedMoteUi = "0  /  0";
        string cachedIdleCapBadge = "IdleCap 0";
        string cachedLoadedAssets = "0  (0 active / 0 idle)";
        string cachedFailedAssets = "0";
        string cachedPreloadCounts = "0  /  0  /  0";
        string cachedInstanceHeader = "Heaviest Active Instances (0)";

        public string StatusBadge => cachedStatusBadge;

        public bool NeedsRefresh()
        {
            float now = Time.realtimeSinceStartup;
            return sortDirty ||
                metricsDirty ||
                lastRowsRefreshTime < 0f ||
                now - lastRowsRefreshTime >= MetricsRefreshIntervalSeconds ||
                now < lastRowsRefreshTime;
        }

        public void NotifyMetricsInvalidated()
        {
            metricsDirty = true;
        }

        public void ResetMetrics()
        {
            ClearWindowAccumulator();
            int recorded = SkeletonPerfStats.RecordedFrames;
            bool enabled = SkeletonPerfStats.Enabled;
            lastObservedRecordedFrames = recorded;
            lastObservedEnabled = enabled;
            lastPublishTime = -1f;
            lastLiveCountersTime = -1f;
            hasPublishedDisplay = false;
            metricsDirty = true;
            displayAdvMs = 0.0;
            displayGeoMs = 0.0;
            displayUpMs = 0.0;
            displayDrawMs = 0.0;
            cachedStatusBadge = enabled ? $"Perf · Capturing ({recorded}f)" : "Perf · Paused";
            cachedFrameBadge = enabled ? $"{MetricsRefreshIntervalSeconds:0.0}s avg · 0f" : "Paused";
        }

        public void Reset()
        {
            rows.Clear();
            rowTextCache.Clear();
            tmpStaleCacheKeys.Clear();
            leftScroll = Vector2.zero;
            rightScroll = Vector2.zero;
            lastLeftContentHeight = 520f;
            lastRowsRefreshTime = -1f;
            lastHandleCount = -1;
            sortDirty = true;
            ResetMetrics();
        }

        public SkeletonHandle Draw(Rect rect, List<SkeletonHandle> activeHandles)
        {
            GameFont prevFont = Text.Font;
            TextAnchor prevAnchor = Text.Anchor;
            Color prevColor = GUI.color;
            try
            {
                RefreshRowsIfNeeded(activeHandles);

                const float gap = 8f;
                float leftW = Mathf.Clamp(rect.width * 0.43f, 300f, Mathf.Max(300f, rect.width - 320f - gap));
                float rightW = Mathf.Max(220f, rect.width - leftW - gap);

                Rect leftRect = new(rect.x, rect.y, leftW, rect.height);
                Rect rightRect = new(leftRect.xMax + gap, rect.y, rightW, rect.height);

                DrawMetricsColumn(leftRect, activeHandles.Count);
                return DrawInstancesColumn(rightRect);
            }
            finally
            {
                Text.Font = prevFont;
                Text.Anchor = prevAnchor;
                GUI.color = prevColor;
            }
        }

        public void ObserveCurrentFrame()
        {
            int recorded = SkeletonPerfStats.RecordedFrames;
            if (recorded < lastObservedRecordedFrames)
            {
                ClearWindowAccumulator();
                hasPublishedDisplay = false;
                metricsDirty = true;
            }
            if (recorded > 0 && recorded != lastObservedRecordedFrames)
            {
                SkeletonPerfFrame committed = SkeletonPerfStats.LastFrame;
                windowFrames++;
                windowAdvCount += committed.AdvanceCount;
                windowAdvTicks += committed.AdvanceTicks;
                windowGeoCount += committed.PrepareGeometryCount;
                windowGeoTicks += committed.PrepareGeometryTicks;
                windowUpCount += committed.MeshUploadCount;
                windowUpTicks += committed.MeshUploadTicks;
                windowDrawCount += committed.DrawSubmitCount;
                windowDrawTicks += committed.DrawSubmitTicks;
                windowUpSegs += committed.UploadedSegments;
                windowUpTris += committed.UploadedTriangles;
                windowDrawCalls += committed.DrawCallCount;
                windowSubSegs += committed.SubmittedSegments;
                windowMatRebinds += committed.MaterialRebindCount;
                windowPortraitSyncs += committed.PortraitSyncCount;
                lastObservedRecordedFrames = recorded;
            }
        }

        void ClearWindowAccumulator()
        {
            windowFrames = 0;
            windowAdvCount = 0;
            windowAdvTicks = 0;
            windowGeoCount = 0;
            windowGeoTicks = 0;
            windowUpCount = 0;
            windowUpTicks = 0;
            windowDrawCount = 0;
            windowDrawTicks = 0;
            windowUpSegs = 0;
            windowUpTris = 0;
            windowDrawCalls = 0;
            windowSubSegs = 0;
            windowMatRebinds = 0;
            windowPortraitSyncs = 0;
        }

        void RefreshMetricsCacheIfNeeded(int totalActiveHandles)
        {
            ObserveCurrentFrame();

            float now = Time.realtimeSinceStartup;
            bool enabled = SkeletonPerfStats.Enabled;
            bool stateChanged = enabled != lastObservedEnabled;
            bool intervalElapsed = lastPublishTime < 0f ||
                now - lastPublishTime >= MetricsRefreshIntervalSeconds ||
                now < lastPublishTime;
            bool needInitialData = !hasPublishedDisplay && windowFrames > 0;
            bool countersIntervalElapsed = lastLiveCountersTime < 0f ||
                now - lastLiveCountersTime >= MetricsRefreshIntervalSeconds ||
                now < lastLiveCountersTime;
            bool refreshTiming = metricsDirty || stateChanged || needInitialData || (enabled && intervalElapsed);
            if (!refreshTiming && !countersIntervalElapsed)
            {
                return;
            }

            if (refreshTiming)
            {
                lastObservedEnabled = enabled;
                metricsDirty = false;

                SkeletonPerfFrame peak = SkeletonPerfStats.PeakFrame;
                int recorded = SkeletonPerfStats.RecordedFrames;
                cachedStatusBadge = enabled ? $"Perf · Capturing ({recorded}f)" : "Perf · Paused";

                if (windowFrames > 0)
                {
                    double invFrames = 1.0 / windowFrames;
                    displayAdvMs = SkeletonPerfFrame.TicksToMs(windowAdvTicks) * invFrames;
                    displayGeoMs = SkeletonPerfFrame.TicksToMs(windowGeoTicks) * invFrames;
                    displayUpMs = SkeletonPerfFrame.TicksToMs(windowUpTicks) * invFrames;
                    displayDrawMs = SkeletonPerfFrame.TicksToMs(windowDrawTicks) * invFrames;
                    double displayTotalMs = displayAdvMs + displayGeoMs + displayUpMs + displayDrawMs;

                    cachedFrameBadge = enabled ? $"{MetricsRefreshIntervalSeconds:0.0}s avg · {windowFrames}f" : "Paused";
                    cachedSummaryLine = $"Avg: {displayTotalMs:0.00} ms   EMA: {SkeletonPerfStats.SmoothedTotalMs:0.00} ms   Peak: {SkeletonPerfStats.PeakTotalMs:0.00} ms";

                    cachedAdvCount = FormatWindowAvg(windowAdvCount * invFrames);
                    cachedAdvAvg = displayAdvMs.ToString("0.00");
                    cachedGeoCount = FormatWindowAvg(windowGeoCount * invFrames);
                    cachedGeoAvg = displayGeoMs.ToString("0.00");
                    cachedUpCount = FormatWindowAvg(windowUpCount * invFrames);
                    cachedUpAvg = displayUpMs.ToString("0.00");
                    cachedDrawCount = FormatWindowAvg(windowDrawCount * invFrames);
                    cachedDrawAvg = displayDrawMs.ToString("0.00");

                    cachedUploadThru = $"{FormatWindowAvg(windowUpSegs * invFrames)} / {FormatWindowAvg(windowUpTris * invFrames)}   (Peak {peak.UploadedSegments} / {peak.UploadedTriangles})";
                    cachedDrawThru = $"{FormatWindowAvg(windowDrawCalls * invFrames)} / {FormatWindowAvg(windowSubSegs * invFrames)}   (Peak {peak.DrawCallCount} / {peak.SubmittedSegments})";
                    cachedMatRebind = $"{FormatWindowAvg(windowMatRebinds * invFrames)}   (Peak {peak.MaterialRebindCount})";
                    cachedPortraitSync = $"{FormatWindowAvg(windowPortraitSyncs * invFrames)}   (Peak {peak.PortraitSyncCount})";

                    ClearWindowAccumulator();
                    hasPublishedDisplay = true;
                    lastPublishTime = now;
                }
                else if (!hasPublishedDisplay)
                {
                    displayAdvMs = 0.0;
                    displayGeoMs = 0.0;
                    displayUpMs = 0.0;
                    displayDrawMs = 0.0;
                    cachedFrameBadge = enabled ? $"{MetricsRefreshIntervalSeconds:0.0}s avg · 0f" : "Paused";
                    cachedSummaryLine = $"Avg: 0.00 ms   EMA: {SkeletonPerfStats.SmoothedTotalMs:0.00} ms   Peak: {SkeletonPerfStats.PeakTotalMs:0.00} ms";
                    cachedAdvCount = "0"; cachedAdvAvg = "0.00";
                    cachedGeoCount = "0"; cachedGeoAvg = "0.00";
                    cachedUpCount = "0"; cachedUpAvg = "0.00";
                    cachedDrawCount = "0"; cachedDrawAvg = "0.00";
                    cachedUploadThru = $"0 / 0   (Peak {peak.UploadedSegments} / {peak.UploadedTriangles})";
                    cachedDrawThru = $"0 / 0   (Peak {peak.DrawCallCount} / {peak.SubmittedSegments})";
                    cachedMatRebind = $"0   (Peak {peak.MaterialRebindCount})";
                    cachedPortraitSync = $"0   (Peak {peak.PortraitSyncCount})";
                    lastPublishTime = now;
                }
                else
                {
                    // 暂停或点击 Reset Peak 后保留上一窗口均值，仅即时刷新峰值与状态标签。
                    double displayTotalMs = displayAdvMs + displayGeoMs + displayUpMs + displayDrawMs;
                    if (!enabled) cachedFrameBadge = "Paused";
                    cachedSummaryLine = $"Avg: {displayTotalMs:0.00} ms   EMA: {SkeletonPerfStats.SmoothedTotalMs:0.00} ms   Peak: {SkeletonPerfStats.PeakTotalMs:0.00} ms";
                    cachedUploadThru = ReplacePeakSuffix(cachedUploadThru, $"Peak {peak.UploadedSegments} / {peak.UploadedTriangles}");
                    cachedDrawThru = ReplacePeakSuffix(cachedDrawThru, $"Peak {peak.DrawCallCount} / {peak.SubmittedSegments}");
                    cachedMatRebind = ReplacePeakSuffix(cachedMatRebind, $"Peak {peak.MaterialRebindCount}");
                    cachedPortraitSync = ReplacePeakSuffix(cachedPortraitSync, $"Peak {peak.PortraitSyncCount}");
                    if (intervalElapsed) lastPublishTime = now;
                }

                cachedAdvEma = SkeletonPerfStats.SmoothedAdvanceMs.ToString("0.00");
                cachedAdvPeak = peak.AdvanceMs.ToString("0.00");
                cachedGeoEma = SkeletonPerfStats.SmoothedGeometryMs.ToString("0.00");
                cachedGeoPeak = peak.PrepareGeometryMs.ToString("0.00");
                cachedUpEma = SkeletonPerfStats.SmoothedUploadMs.ToString("0.00");
                cachedUpPeak = peak.MeshUploadMs.ToString("0.00");
                cachedDrawEma = SkeletonPerfStats.SmoothedDrawMs.ToString("0.00");
                cachedDrawPeak = peak.DrawSubmitMs.ToString("0.00");
            }

            // 暂停仅冻结耗时采样，宿主数量与资产池状态保持与右侧实例列表同步刷新。
            lastLiveCountersTime = now;
            SkeletonHostService hosts = EvoRuntime.Hosts;
            cachedHostTotalBadge = $"Total {totalActiveHandles}";
            cachedPawnDirect = $"{hosts.ActivePawnCount}  /  {hosts.ActiveDirectCount}";
            cachedMoteUi = $"{hosts.ActiveEffectCount}  /  {hosts.ActiveGraphicCount}";

            AssetLoadService assets = EvoRuntime.Assets;
            assets.GetPreloaderCounts(out int queued, out int inFlight, out int readyUnclaimed);
            cachedIdleCapBadge = $"IdleCap {assets.MaxIdleAssets}";
            cachedLoadedAssets = $"{assets.LoadedAssetCount}  ({assets.ActiveAssetCount} active / {assets.IdleAssetCount} idle)";
            cachedFailedAssets = assets.FailedAssetCount.ToString();
            cachedPreloadCounts = $"{queued}  /  {inFlight}  /  {readyUnclaimed}";
        }

        static string FormatWindowAvg(double value)
        {
            if (value <= 0.0001) return "0";
            if (value < 10.0)
            {
                double rounded = Math.Round(value, 1);
                if (Math.Abs(rounded - Math.Round(rounded)) < 0.001) return ((int)Math.Round(rounded)).ToString();
                return rounded.ToString("0.0");
            }

            return ((int)Math.Round(value)).ToString();
        }

        static string ReplacePeakSuffix(string existing, string peakInner)
        {
            int idx = existing.IndexOf("(Peak ", StringComparison.Ordinal);
            if (idx < 0) return existing;
            return $"{existing.Substring(0, idx)}({peakInner})";
        }

        void DrawMetricsColumn(Rect rect, int totalActiveHandles)
        {
            SkelInspectorUi.DrawPanel(rect);
            Rect inner = rect.ContractedBy(6f);

            float contentHeight = Mathf.Max(inner.height, lastLeftContentHeight);
            Rect viewRect = new(0f, 0f, Mathf.Max(100f, inner.width - (contentHeight > inner.height + 0.5f ? 16f : 0f)), contentHeight);
            Widgets.BeginScrollView(inner, ref leftScroll, viewRect);
            try
            {
                float y = 0f;
                float w = viewRect.width;

                RefreshMetricsCacheIfNeeded(totalActiveHandles);

                y = SkelInspectorUi.DrawSectionHeader(0f, y, w, "Pipeline Timing (ms)", cachedFrameBadge);

                Rect summaryRect = new(0f, y, w, 46f);
                SkelInspectorUi.DrawCard(summaryRect);
                Text.Font = GameFont.Tiny;
                SkelInspectorUi.DrawTruncatedLabel(new Rect(6f, y + 4f, w - 12f, 18f), cachedSummaryLine, SkelInspectorUi.TextPrimary, TextAnchor.MiddleLeft);
                DrawBreakdownBar(new Rect(6f, y + 26f, w - 12f, 12f), displayAdvMs, displayGeoMs, displayUpMs, displayDrawMs);
                y += summaryRect.height + 6f;

                DrawStageTableHeader(ref y, w);
                DrawStageRow(ref y, w, "Advance", cachedAdvCount, cachedAdvAvg, cachedAdvEma, cachedAdvPeak, AdvanceBarColor, false);
                DrawStageRow(ref y, w, "Geometry", cachedGeoCount, cachedGeoAvg, cachedGeoEma, cachedGeoPeak, GeometryBarColor, true);
                DrawStageRow(ref y, w, "MeshUpload", cachedUpCount, cachedUpAvg, cachedUpEma, cachedUpPeak, UploadBarColor, false);
                DrawStageRow(ref y, w, "MapDraw*", cachedDrawCount, cachedDrawAvg, cachedDrawEma, cachedDrawPeak, DrawBarColor, true);
                y += 6f;

                y = SkelInspectorUi.DrawSectionHeader(0f, y, w, "Frame Throughput", "0.5s avg · *Map/Mote");
                SkelInspectorUi.DrawKeyValueRow(ref y, w, 118f, "Uploaded Seg / Tri", cachedUploadThru);
                SkelInspectorUi.DrawKeyValueRow(ref y, w, 118f, "MapDraw Call / Seg", cachedDrawThru);
                SkelInspectorUi.DrawKeyValueRow(ref y, w, 118f, "Material Rebind", cachedMatRebind);
                SkelInspectorUi.DrawKeyValueRow(ref y, w, 118f, "Portrait Sync", cachedPortraitSync);
                y += 8f;

                y = SkelInspectorUi.DrawSectionHeader(0f, y, w, "Active Hosts", cachedHostTotalBadge);
                SkelInspectorUi.DrawKeyValueRow(ref y, w, 118f, "Pawn / Direct", cachedPawnDirect);
                SkelInspectorUi.DrawKeyValueRow(ref y, w, 118f, "Mote / UI Graphic", cachedMoteUi);
                y += 8f;

                AssetLoadService assets = EvoRuntime.Assets;
                y = SkelInspectorUi.DrawSectionHeader(0f, y, w, "Asset Pool & Preloader", cachedIdleCapBadge);
                SkelInspectorUi.DrawKeyValueRow(ref y, w, 118f, "Loaded (Act/Idle)", cachedLoadedAssets);
                SkelInspectorUi.DrawKeyValueRow(ref y, w, 118f, "Failed Cache", cachedFailedAssets);
                SkelInspectorUi.DrawKeyValueRow(ref y, w, 118f, "Preload Q / Run / Rdy", cachedPreloadCounts);

                Rect trimBtn = new(0f, y + 4f, Mathf.Min(140f, w), 22f);
                if (SkelInspectorUi.DrawFlatButton(trimBtn, "Trim Idle Assets", false, assets.IdleAssetCount > 0))
                {
                    assets.TrimIdleAssets();
                    metricsDirty = true;
                }
                lastLeftContentHeight = trimBtn.yMax + 8f;
            }
            finally
            {
                Widgets.EndScrollView();
            }
        }

        SkeletonHandle DrawInstancesColumn(Rect rect)
        {
            SkelInspectorUi.DrawPanel(rect);
            Rect inner = rect.ContractedBy(6f);

            float y = inner.y;
            float w = inner.width;

            const float sortGroupW = 196f;
            float headerW = Mathf.Max(80f, w - sortGroupW - 6f);
            SkelInspectorUi.DrawSectionHeader(inner.x, y, headerW, cachedInstanceHeader, "Click to inspect");

            Rect sortWell = new(inner.x + headerW + 6f, y, sortGroupW, 24f);
            SkelInspectorUi.DrawWell(sortWell);
            float segW = (sortGroupW - 2f) * 0.25f;
            if (SkelInspectorUi.DrawSegmentButton(new Rect(sortWell.x + 1f, y + 1f, segW, 22f), "Tris", sortMode == PerfSortMode.Triangles, true))
            {
                sortMode = PerfSortMode.Triangles;
                sortDirty = true;
            }
            if (SkelInspectorUi.DrawSegmentButton(new Rect(sortWell.x + 1f + segW, y + 1f, segW, 22f), "Segs", sortMode == PerfSortMode.Segments, true))
            {
                sortMode = PerfSortMode.Segments;
                sortDirty = true;
            }
            if (SkelInspectorUi.DrawSegmentButton(new Rect(sortWell.x + 1f + (segW * 2f), y + 1f, segW, 22f), "Bones", sortMode == PerfSortMode.Bones, true))
            {
                sortMode = PerfSortMode.Bones;
                sortDirty = true;
            }
            if (SkelInspectorUi.DrawSegmentButton(new Rect(sortWell.x + 1f + (segW * 3f), y + 1f, segW, 22f), "Slots", sortMode == PerfSortMode.Slots, true))
            {
                sortMode = PerfSortMode.Slots;
                sortDirty = true;
            }
            y += 28f;

            const float segColW = 42f;
            const float triColW = 54f;
            const float boneColW = 48f;
            const float slotColW = 46f;
            const float animColW = 96f;
            float nameColW = Mathf.Max(100f, w - segColW - triColW - boneColW - slotColW - animColW - 18f);

            Rect tableHeader = new(inner.x, y, w, 20f);
            Widgets.DrawBoxSolid(tableHeader, SkelInspectorUi.HeaderBg);
            Text.Font = GameFont.Tiny;
            float colX = tableHeader.x + 4f;
            SkelInspectorUi.DrawTruncatedLabel(new Rect(colX, y, nameColW, 20f), "Target", SkelInspectorUi.TextSecondary, TextAnchor.MiddleLeft);
            colX += nameColW;
            SkelInspectorUi.DrawTruncatedLabel(new Rect(colX, y, segColW, 20f), "Segs", SkelInspectorUi.TextSecondary, TextAnchor.MiddleRight);
            colX += segColW;
            SkelInspectorUi.DrawTruncatedLabel(new Rect(colX, y, triColW, 20f), "Tris", SkelInspectorUi.TextSecondary, TextAnchor.MiddleRight);
            colX += triColW;
            SkelInspectorUi.DrawTruncatedLabel(new Rect(colX, y, boneColW, 20f), "Bones", SkelInspectorUi.TextSecondary, TextAnchor.MiddleRight);
            colX += boneColW;
            SkelInspectorUi.DrawTruncatedLabel(new Rect(colX, y, slotColW, 20f), "Slots", SkelInspectorUi.TextSecondary, TextAnchor.MiddleRight);
            colX += slotColW + 6f;
            SkelInspectorUi.DrawTruncatedLabel(new Rect(colX, y, animColW, 20f), "Anim", SkelInspectorUi.TextSecondary, TextAnchor.MiddleLeft);
            y += 22f;

            Rect listOuter = new(inner.x, y, w, Mathf.Max(60f, inner.yMax - y));
            if (rows.Count == 0)
            {
                SkelInspectorUi.DrawWell(listOuter);
                Text.Font = GameFont.Tiny;
                SkelInspectorUi.DrawTruncatedLabel(listOuter, "No active skeleton instances", SkelInspectorUi.TextMuted, TextAnchor.MiddleCenter);
                return null;
            }

            float contentH = rows.Count * RowHeight;
            bool hasScroll = contentH > listOuter.height;
            float rowW = Mathf.Max(100f, listOuter.width - (hasScroll ? 16f : 0f));
            float scrollNameW = Mathf.Max(80f, rowW - segColW - triColW - boneColW - slotColW - animColW - 14f);
            Rect viewRect = new(0f, 0f, rowW, contentH);

            SkeletonHandle clicked = null;
            Widgets.BeginScrollView(listOuter, ref rightScroll, viewRect);
            try
            {
                int firstVisible = Math.Max(0, (int)(rightScroll.y / RowHeight));
                int lastVisible = Math.Min(rows.Count - 1, (int)((rightScroll.y + listOuter.height) / RowHeight) + 1);
                for (int index = firstVisible; index <= lastVisible; index++)
                {
                    PerfInstanceRow row = rows[index];
                    Rect rowRect = new(0f, index * RowHeight, rowW, RowHeight);
                    bool hovered = Mouse.IsOver(rowRect);
                    if (hovered)
                    {
                        Widgets.DrawBoxSolid(rowRect, SkelInspectorUi.RowHoverBg);
                    }
                    else if ((index & 1) == 1)
                    {
                        Widgets.DrawBoxSolid(rowRect, SkelInspectorUi.RowStripeBg);
                    }

                    CachedRowText text = GetOrUpdateRowText(in row);
                    Text.Font = GameFont.Tiny;
                    float rx = 4f;
                    SkelInspectorUi.DrawTruncatedLabel(new Rect(rx, rowRect.y, scrollNameW, RowHeight), text.Label, SkelInspectorUi.TextPrimary, TextAnchor.MiddleLeft);
                    rx += scrollNameW;
                    SkelInspectorUi.DrawTruncatedLabel(new Rect(rx, rowRect.y, segColW, RowHeight), text.SegmentsText, row.Segments >= 8 ? SkelInspectorUi.AccentEvent : SkelInspectorUi.TextSecondary, TextAnchor.MiddleRight);
                    rx += segColW;
                    SkelInspectorUi.DrawTruncatedLabel(new Rect(rx, rowRect.y, triColW, RowHeight), text.TrianglesText, SkelInspectorUi.TextPrimary, TextAnchor.MiddleRight);
                    rx += triColW;
                    SkelInspectorUi.DrawTruncatedLabel(new Rect(rx, rowRect.y, boneColW, RowHeight), text.BonesText, SkelInspectorUi.TextSecondary, TextAnchor.MiddleRight);
                    rx += boneColW;
                    SkelInspectorUi.DrawTruncatedLabel(new Rect(rx, rowRect.y, slotColW, RowHeight), text.SlotsText, SkelInspectorUi.TextSecondary, TextAnchor.MiddleRight);
                    rx += slotColW + 6f;
                    SkelInspectorUi.DrawTruncatedLabel(new Rect(rx, rowRect.y, animColW, RowHeight), row.AnimName, SkelInspectorUi.TextMuted, TextAnchor.MiddleLeft);

                    if (Widgets.ButtonInvisible(rowRect))
                    {
                        clicked = row.Handle;
                    }
                }
            }
            finally
            {
                Widgets.EndScrollView();
            }

            return clicked;
        }

        void RefreshRowsIfNeeded(List<SkeletonHandle> activeHandles)
        {
            float now = Time.realtimeSinceStartup;
            if (!sortDirty &&
                lastRowsRefreshTime >= 0f &&
                lastHandleCount == activeHandles.Count &&
                now >= lastRowsRefreshTime &&
                now - lastRowsRefreshTime < MetricsRefreshIntervalSeconds)
            {
                return;
            }

            lastRowsRefreshTime = now;
            lastHandleCount = activeHandles.Count;
            sortDirty = false;
            rows.Clear();
            for (int index = 0; index < activeHandles.Count; index++)
            {
                SkeletonHandle handle = activeHandles[index];
                if (handle == null || !handle.IsActive) continue;

                SkeletonAnimatorBase animator = ResolveAnimator(handle);
                int segments = 0;
                int triangles = 0;
                int bones = 0;
                int slots = 0;
                string animName = "-";
                if (animator != null && !animator.IsDisposed)
                {
                    segments = animator.ActiveSegmentCount;
                    triangles = animator.ActiveTriangleCount;
                    SkeletonDataStats stats = animator.GetDataStats();
                    bones = stats.BoneCount;
                    slots = stats.SlotCount;
                    animName = animator.CurrentAnimation ?? "-";
                }

                rows.Add(new PerfInstanceRow(
                    handle,
                    animName,
                    segments,
                    triangles,
                    bones,
                    slots));
            }

            PruneInactiveRowTextCache();
            rows.Sort(CompareRows);
            cachedInstanceHeader = $"Heaviest Active Instances ({rows.Count})";
        }

        int CompareRows(PerfInstanceRow a, PerfInstanceRow b)
        {
            int primary = sortMode switch
            {
                PerfSortMode.Segments => b.Segments.CompareTo(a.Segments),
                PerfSortMode.Bones => b.Bones.CompareTo(a.Bones),
                PerfSortMode.Slots => b.Slots.CompareTo(a.Slots),
                _ => b.Triangles.CompareTo(a.Triangles)
            };
            if (primary != 0) return primary;

            int secondary = b.Triangles.CompareTo(a.Triangles);
            if (secondary != 0) return secondary;

            return CompareHandleTieBreak(a.Handle, b.Handle);
        }

        static int CompareHandleTieBreak(SkeletonHandle a, SkeletonHandle b)
        {
            int kindCmp = a.HostKind.CompareTo(b.HostKind);
            if (kindCmp != 0) return kindCmp;

            int aId = a.Thing?.thingIDNumber ?? a.Pawn?.thingIDNumber ?? -1;
            int bId = b.Thing?.thingIDNumber ?? b.Pawn?.thingIDNumber ?? -1;
            int idCmp = aId.CompareTo(bId);
            if (idCmp != 0) return idCmp;

            int defCmp = string.CompareOrdinal(a.Def?.defName, b.Def?.defName);
            if (defCmp != 0) return defCmp;

            return string.CompareOrdinal(a.Channel, b.Channel);
        }

        CachedRowText GetOrUpdateRowText(in PerfInstanceRow row)
        {
            SkeletonHandle handle = row.Handle;
            if (!rowTextCache.TryGetValue(handle, out CachedRowText cache))
            {
                cache = new CachedRowText();
                rowTextCache[handle] = cache;
            }

            string entity = ResolveEntityName(handle);
            if (cache.Label == null ||
                cache.HostKind != handle.HostKind ||
                !ReferenceEquals(cache.Thing, handle.Thing) ||
                !ReferenceEquals(cache.Pawn, handle.Pawn) ||
                !ReferenceEquals(cache.Def, handle.Def) ||
                !string.Equals(cache.Channel, handle.Channel, StringComparison.Ordinal) ||
                !string.Equals(cache.EntityName, entity, StringComparison.Ordinal))
            {
                cache.HostKind = handle.HostKind;
                cache.Thing = handle.Thing;
                cache.Pawn = handle.Pawn;
                cache.Def = handle.Def;
                cache.Channel = handle.Channel;
                cache.EntityName = entity;
                cache.Label = FormatRowLabel(handle, entity);
            }

            if (cache.Segments != row.Segments)
            {
                cache.Segments = row.Segments;
                cache.SegmentsText = row.Segments.ToString();
            }
            if (cache.Triangles != row.Triangles)
            {
                cache.Triangles = row.Triangles;
                cache.TrianglesText = row.Triangles.ToString();
            }
            if (cache.Bones != row.Bones)
            {
                cache.Bones = row.Bones;
                cache.BonesText = row.Bones.ToString();
            }
            if (cache.Slots != row.Slots)
            {
                cache.Slots = row.Slots;
                cache.SlotsText = row.Slots.ToString();
            }
            return cache;
        }

        void PruneInactiveRowTextCache()
        {
            if (rowTextCache.Count == 0) return;

            tmpStaleCacheKeys.Clear();
            foreach (SkeletonHandle handle in rowTextCache.Keys)
            {
                if (handle == null || !handle.IsActive)
                {
                    tmpStaleCacheKeys.Add(handle);
                }
            }
            for (int index = 0; index < tmpStaleCacheKeys.Count; index++)
            {
                rowTextCache.Remove(tmpStaleCacheKeys[index]);
            }
            tmpStaleCacheKeys.Clear();
        }

        static void DrawBreakdownBar(Rect rect, double advanceMs, double geometryMs, double uploadMs, double drawMs)
        {
            SkelInspectorUi.DrawWell(rect);
            double total = advanceMs + geometryMs + uploadMs + drawMs;
            if (total <= 0.0001) return;

            float x = rect.x;
            float advW = (float)(advanceMs / total) * rect.width;
            float geoW = (float)(geometryMs / total) * rect.width;
            float upW = (float)(uploadMs / total) * rect.width;
            float drawW = Mathf.Max(0f, rect.width - advW - geoW - upW);

            if (advW > 0.5f)
            {
                Widgets.DrawBoxSolid(new Rect(x, rect.y, advW, rect.height), AdvanceBarColor);
                x += advW;
            }
            if (geoW > 0.5f)
            {
                Widgets.DrawBoxSolid(new Rect(x, rect.y, geoW, rect.height), GeometryBarColor);
                x += geoW;
            }
            if (upW > 0.5f)
            {
                Widgets.DrawBoxSolid(new Rect(x, rect.y, upW, rect.height), UploadBarColor);
                x += upW;
            }
            if (drawW > 0.5f)
            {
                Widgets.DrawBoxSolid(new Rect(x, rect.y, drawW, rect.height), DrawBarColor);
            }
        }

        static void DrawStageTableHeader(ref float y, float width)
        {
            Rect row = new(0f, y, width, 18f);
            Widgets.DrawBoxSolid(row, SkelInspectorUi.HeaderBg);
            float colW = (width - 96f) * 0.25f;
            Text.Font = GameFont.Tiny;
            SkelInspectorUi.DrawTruncatedLabel(new Rect(6f, y, 90f, 18f), "Stage", SkelInspectorUi.TextSecondary, TextAnchor.MiddleLeft);
            SkelInspectorUi.DrawTruncatedLabel(new Rect(96f, y, colW, 18f), "Avg/f", SkelInspectorUi.TextSecondary, TextAnchor.MiddleRight);
            SkelInspectorUi.DrawTruncatedLabel(new Rect(96f + colW, y, colW, 18f), "Avg", SkelInspectorUi.TextSecondary, TextAnchor.MiddleRight);
            SkelInspectorUi.DrawTruncatedLabel(new Rect(96f + (colW * 2f), y, colW, 18f), "EMA", SkelInspectorUi.TextSecondary, TextAnchor.MiddleRight);
            SkelInspectorUi.DrawTruncatedLabel(new Rect(96f + (colW * 3f), y, colW - 4f, 18f), "Peak", SkelInspectorUi.TextSecondary, TextAnchor.MiddleRight);
            y += 20f;
        }

        static void DrawStageRow(
            ref float y,
            float width,
            string stageName,
            string countText,
            string lastText,
            string emaText,
            string peakText,
            Color swatch,
            bool striped)
        {
            Rect row = new(0f, y, width, 20f);
            if (striped)
            {
                Widgets.DrawBoxSolid(row, SkelInspectorUi.RowStripeBg);
            }

            Widgets.DrawBoxSolid(new Rect(4f, y + 5f, 4f, 10f), swatch);
            float colW = (width - 96f) * 0.25f;
            Text.Font = GameFont.Tiny;
            SkelInspectorUi.DrawTruncatedLabel(new Rect(12f, y, 84f, 20f), stageName, SkelInspectorUi.TextPrimary, TextAnchor.MiddleLeft);
            SkelInspectorUi.DrawTruncatedLabel(new Rect(96f, y, colW, 20f), countText, SkelInspectorUi.TextSecondary, TextAnchor.MiddleRight);
            SkelInspectorUi.DrawTruncatedLabel(new Rect(96f + colW, y, colW, 20f), lastText, SkelInspectorUi.TextPrimary, TextAnchor.MiddleRight);
            SkelInspectorUi.DrawTruncatedLabel(new Rect(96f + (colW * 2f), y, colW, 20f), emaText, SkelInspectorUi.TextSecondary, TextAnchor.MiddleRight);
            SkelInspectorUi.DrawTruncatedLabel(new Rect(96f + (colW * 3f), y, colW - 4f, 20f), peakText, SkelInspectorUi.TextSecondary, TextAnchor.MiddleRight);
            y += 20f;
        }

        static SkeletonAnimatorBase ResolveAnimator(SkeletonHandle handle)
        {
            ISkeletonController raw = handle.RawTarget;
            if (raw is CompSkeletonBase comp) return comp.Animator;
            if (raw is Mote_Skeleton mote) return mote.Animator;
            if (raw is SkeletonGraphic graphic) return graphic.Animator;
            return null;
        }

        static string ResolveEntityName(SkeletonHandle handle)
        {
            return handle.Thing != null
                ? handle.Thing.LabelShortCap
                : (handle.Pawn != null ? handle.Pawn.LabelShortCap : handle.Def?.defName ?? "<Unnamed>");
        }

        static string FormatRowLabel(SkeletonHandle handle, string entity)
        {
            string kind = handle.HostKind switch
            {
                SkeletonHostKind.MapPawn => "Pawn",
                SkeletonHostKind.MapThing => "Direct",
                SkeletonHostKind.MapEffect => "Mote",
                SkeletonHostKind.Graphic => "UI",
                SkeletonHostKind.ExternalGraphic => "ExtUI",
                _ => "Host"
            };
            string channel = !string.IsNullOrEmpty(handle.Channel) ? $" · {handle.Channel}" : string.Empty;
            string defName = handle.Def != null ? $" · {handle.Def.defName}" : string.Empty;
            return $"[{kind}] {entity}{channel}{defName}";
        }
    }
}
