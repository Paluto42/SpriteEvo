using SpriteEvo.Runtime;
using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace SpriteEvo.UI
{
    internal sealed class SkelInspectorPreviewPane
    {
        static readonly Color[] BackgroundSwatches =
        [
            new(0.11f, 0.11f, 0.115f, 1f),
            new(0.20f, 0.20f, 0.205f, 1f),
            new(0.12f, 0.28f, 0.17f, 1f),
            new(0.76f, 0.76f, 0.77f, 1f)
        ];

        readonly List<int> activeTrackIndices = [];
        readonly List<SkeletonAnimationInfo> cachedAnimations = [];
        readonly List<string> cachedAnimationDurations = [];
        readonly List<int> filteredAnimationIndices = [];
        readonly List<SkeletonAnimationEventKey> cachedClipEvents = [];

        SkeletonAnimatorBase cachedAnimationsOwner;
        SkeletonFacing cachedAnimationsFacing = (SkeletonFacing)255;
        int cachedAnimationsCount = -1;

        SkeletonFacing? previewFacing;
        bool previewLastHorizontalWest;
        int backgroundIndex;
        float previewZoom = 1f;
        Vector2 previewOffset = Vector2.zero;
        bool draggingPreview;
        bool scrubbingTimeline;

        bool showOrigin = true;
        bool showBones;
        bool showBounds;

        bool hasAutoBounds;
        Vector2 autoBoundsMin;
        Vector2 autoBoundsMax;
        SkeletonAnimatorBase boundsOwner;
        SkeletonFacing? boundsFacing;
        Vector2 lastOrigin;
        Vector2 lastScale = Vector2.one;
        int lastTriCount;
        int lastSegmentCount;

        int selectedTrack;
        bool loopAnimation = true;
        float mixDuration = 0.2f;
        float savedTimeScaleBeforePause = 1f;
        bool liveWhilePaused;
        string animSearch = string.Empty;
        string cachedEventsAnimName;
        SkeletonAnimatorBase cachedEventsOwner;
        bool tracksExpanded = true;
        Vector2 animScrollPos;
        Vector2 trackScrollPos;

        public SkeletonFacing? PreviewFacing => previewFacing;

        public bool LiveWhilePaused => liveWhilePaused;

        public ISkeletonInstance LastPreparedInstance { get; private set; }

        public void ResetForTarget()
        {
            hasAutoBounds = false;
            boundsOwner = null;
            LastPreparedInstance = null;
            previewLastHorizontalWest = false;
            previewOffset = Vector2.zero;
            previewZoom = 1f;
            selectedTrack = 0;
            savedTimeScaleBeforePause = 1f;
            liveWhilePaused = false;
            cachedAnimationsOwner = null;
            cachedAnimationsCount = -1;
            cachedAnimations.Clear();
            cachedAnimationDurations.Clear();
            filteredAnimationIndices.Clear();
            cachedEventsAnimName = null;
            cachedEventsOwner = null;
            cachedClipEvents.Clear();
            animScrollPos = Vector2.zero;
            trackScrollPos = Vector2.zero;
        }

        public void Draw(
            Rect rect,
            SkelInspectorTarget target,
            SkelInspectorTreePane treePane,
            ISkeletonInstance preparedInstance,
            List<SkeletonBoneInfo> bones)
        {
            SkelInspectorUi.DrawPanel(rect);
            Rect inner = rect.ContractedBy(6f);

            SkeletonAnimatorBase animator = target.Animator;
            ISkeletonController controller = target.Controller;
            if (animator == null || animator.IsDisposed || controller == null)
            {
                LastPreparedInstance = null;
                Text.Font = GameFont.Tiny;
                SkelInspectorUi.DrawTruncatedLabel(
                    inner,
                    target.IsDefPreview
                        ? "Select a Skeleton Def or Asset Def from the top bar"
                        : "No active skeleton bound — select an entity or switch to Defs mode",
                    SkelInspectorUi.TextMuted,
                    TextAnchor.MiddleCenter);
                Text.Font = GameFont.Small;
                return;
            }

            // 画布独占中栏主体高度，仅在底部保留紧凑时间轴与视口控制条；动画与活动轨道面板已移至右栏 Anim 页。
            const float bottomDockHeight = 80f;
            float viewportH = Mathf.Max(160f, inner.height - bottomDockHeight);
            Rect viewportRect = new(inner.x, inner.y, inner.width, viewportH);
            DrawViewport(viewportRect, target, animator, treePane, preparedInstance, bones);

            float y = viewportRect.yMax + 4f;
            DrawTimelineBar(new Rect(inner.x, y, inner.width, 26f), animator, controller);
            y += 30f;

            DrawViewportControls(new Rect(inner.x, y, inner.width, 46f), target, animator, controller);
        }

        public void DrawAnimationsTab(Rect rect, SkelInspectorTarget target)
        {
            SkeletonAnimatorBase animator = target.Animator;
            ISkeletonController controller = target.Controller;
            if (animator == null || animator.IsDisposed || controller == null)
            {
                Text.Font = GameFont.Tiny;
                SkelInspectorUi.DrawTruncatedLabel(rect, "No active skeleton controller", SkelInspectorUi.TextMuted, TextAnchor.MiddleCenter);
                Text.Font = GameFont.Small;
                return;
            }

            DrawAnimationsPanel(rect, target, animator, controller);
        }

        void DrawViewport(
            Rect previewRect,
            SkelInspectorTarget target,
            SkeletonAnimatorBase animator,
            SkelInspectorTreePane treePane,
            ISkeletonInstance preparedInstance,
            List<SkeletonBoneInfo> bones)
        {
            Widgets.DrawBoxSolidWithOutline(previewRect, BackgroundSwatches[backgroundIndex], SkelInspectorUi.PanelBorder);

            Event current = Event.current;
            if (current != null)
            {
                if (current.type == EventType.MouseDown && current.button == 0 && previewRect.Contains(current.mousePosition))
                {
                    draggingPreview = true;
                    current.Use();
                }
                else if (current.type == EventType.MouseDrag && draggingPreview)
                {
                    previewOffset.x += current.delta.x;
                    previewOffset.y -= current.delta.y;
                    current.Use();
                }
                else if ((current.type == EventType.MouseUp || current.rawType == EventType.MouseUp) && draggingPreview)
                {
                    draggingPreview = false;
                }
                else if (current.type == EventType.ScrollWheel && previewRect.Contains(current.mousePosition))
                {
                    float factor = current.delta.y > 0f ? 0.9f : 1.11f;
                    previewZoom = Mathf.Clamp(previewZoom * factor, 0.2f, 8f);
                    current.Use();
                }
            }

            SkeletonFacing effectiveFacing = previewFacing ?? animator.CurrentFacing;
            if (!ReferenceEquals(boundsOwner, animator) || boundsFacing != effectiveFacing)
            {
                hasAutoBounds = false;
                boundsOwner = animator;
                boundsFacing = effectiveFacing;
            }

            ISkeletonInstance instance = preparedInstance ?? animator.PrepareGraphicInstance(effectiveFacing);
            LastPreparedInstance = instance;

            if (current != null && current.type == EventType.Repaint && instance != null)
            {
                Rect localFrame = new(-previewRect.width * 0.5f, -previewRect.height * 0.5f, previewRect.width, previewRect.height);
                Rot4 effectiveRot = new((int)effectiveFacing & 3);
                HorizontalFlipMode flipMode = target.Def != null
                    ? target.Def.ResolveFlipMode(target.VariantId)
                    : HorizontalFlipMode.None;
                SkeletonHostUtil.UpdateHorizontalFacing(flipMode, effectiveRot, ref previewLastHorizontalWest);
                bool effectiveFlipX = !previewFacing.HasValue && target.PawnComp != null
                    ? target.PawnComp.GetEffectiveFlipX(effectiveRot)
                    : !previewFacing.HasValue && target.DirectComp != null
                        ? target.DirectComp.GetEffectiveFlipX(effectiveRot)
                        : SkeletonHostUtil.GetEffectiveFlipX(flipMode, effectiveRot, instance.FlipX, previewLastHorizontalWest);
                SkeletonGraphicOptions uiOptions = animator.Model.Graphic;
                SkeletonGraphicLayout.ComputeTransform(
                    instance,
                    in uiOptions,
                    in localFrame,
                    100f,
                    GraphicFitMode.AutoBounds,
                    0.07f,
                    previewOffset,
                    previewZoom,
                    effectiveFlipX,
                    ref hasAutoBounds,
                    ref autoBoundsMin,
                    ref autoBoundsMax,
                    out lastOrigin,
                    out lastScale);

                lastSegmentCount = instance.SegmentCount;
                int tris = 0;
                for (int s = 0; s < lastSegmentCount; s++)
                {
                    tris += instance.GetSegment(s).Indices.Count / 3;
                }
                lastTriCount = tris;

                if (showOrigin)
                {
                    DrawOriginCrosshair(previewRect);
                }

                if (lastSegmentCount > 0)
                {
                    Color32 skeletonColor = animator.Model.MeshRender.SkeletonColor ?? new Color32(255, 255, 255, 255);
                    WaylithGraphicBridge.DrawInstance(instance, skeletonColor, in previewRect, in lastOrigin, in lastScale, Color.white, true, 0f);
                }

                if (showBounds && hasAutoBounds)
                {
                    DrawBoundsOverlay(previewRect);
                }

                int selectedBone = treePane.SelectionKind == SkelSelectionKind.Bone ? treePane.SelectedBoneIndex : -1;
                if (showBones || selectedBone >= 0)
                {
                    DrawBonesOverlay(previewRect, bones, selectedBone, showBones);
                }
            }

            // 视口左上角状态徽章
            string facingLabel = previewFacing.HasValue ? previewFacing.Value.ToString() : $"Follow ({animator.CurrentFacing})";
            string hudText = $"{facingLabel} · {previewZoom:0.00}x · {lastTriCount} tris · {lastSegmentCount} seg";
            Text.Font = GameFont.Tiny;
            float badgeW = Mathf.Min(previewRect.width - 12f, Text.CalcSize(hudText).x + 14f);
            Rect badgeRect = new(previewRect.x + 6f, previewRect.y + 6f, badgeW, 18f);
            Widgets.DrawBoxSolid(badgeRect, new Color(0.05f, 0.06f, 0.08f, 0.72f));
            SkelInspectorUi.DrawTruncatedLabel(badgeRect.ContractedBy(6f, 0f), hudText, SkelInspectorUi.TextPrimary, TextAnchor.MiddleLeft);
            Text.Font = GameFont.Small;
        }

        void DrawOriginCrosshair(Rect previewRect)
        {
            GUI.BeginGroup(previewRect);
            Vector2 originGui = SkeletonToLocalGui(previewRect, Vector2.zero);
            Color axisColor = new(1f, 1f, 1f, 0.14f);
            Widgets.DrawBoxSolid(new Rect(0f, originGui.y, previewRect.width, 1f), axisColor);
            Widgets.DrawBoxSolid(new Rect(originGui.x, 0f, 1f, previewRect.height), axisColor);
            Widgets.DrawBoxSolid(new Rect(originGui.x - 2f, originGui.y - 2f, 5f, 5f), new Color(1f, 1f, 1f, 0.35f));
            GUI.EndGroup();
        }

        void DrawBoundsOverlay(Rect previewRect)
        {
            GUI.BeginGroup(previewRect);
            Vector2 p0 = SkeletonToLocalGui(previewRect, autoBoundsMin);
            Vector2 p1 = SkeletonToLocalGui(previewRect, autoBoundsMax);
            float minX = Mathf.Min(p0.x, p1.x);
            float maxX = Mathf.Max(p0.x, p1.x);
            float minY = Mathf.Min(p0.y, p1.y);
            float maxY = Mathf.Max(p0.y, p1.y);
            Rect box = new(minX, minY, maxX - minX, maxY - minY);
            Color color = new(0.36f, 0.80f, 0.62f, 0.55f);
            Widgets.DrawBoxSolid(new Rect(box.x, box.y, box.width, 1f), color);
            Widgets.DrawBoxSolid(new Rect(box.x, box.yMax, box.width, 1f), color);
            Widgets.DrawBoxSolid(new Rect(box.x, box.y, 1f, box.height), color);
            Widgets.DrawBoxSolid(new Rect(box.xMax, box.y, 1f, box.height), color);
            GUI.EndGroup();
        }

        void DrawBonesOverlay(Rect previewRect, List<SkeletonBoneInfo> bones, int selectedBoneIndex, bool drawAll)
        {
            if (bones == null || bones.Count == 0) return;

            GUI.BeginGroup(previewRect);
            if (drawAll)
            {
                Color lineColor = new(0.45f, 0.78f, 0.98f, 0.55f);
                Color dotColor = new(0.85f, 0.94f, 1f, 0.80f);
                for (int index = 0; index < bones.Count; index++)
                {
                    if (index == selectedBoneIndex) continue;

                    SkeletonBoneInfo bone = bones[index];
                    if (!bone.Active) continue;

                    Vector2 start = SkeletonToLocalGui(previewRect, bone.WorldPosition);
                    if (bone.Length > 0.001f)
                    {
                        Vector2 tipWorld = new(bone.WorldPosition.x + (bone.A * bone.Length), bone.WorldPosition.y + (bone.C * bone.Length));
                        Widgets.DrawLine(start, SkeletonToLocalGui(previewRect, tipWorld), lineColor, 1f);
                    }
                    else if (bone.ParentIndex >= 0 && bone.ParentIndex < bones.Count)
                    {
                        Vector2 parentPos = SkeletonToLocalGui(previewRect, bones[bone.ParentIndex].WorldPosition);
                        Widgets.DrawLine(parentPos, start, new Color(0.45f, 0.78f, 0.98f, 0.25f), 1f);
                    }
                    Widgets.DrawBoxSolid(new Rect(start.x - 1.5f, start.y - 1.5f, 3f, 3f), dotColor);
                }
            }

            if ((uint)selectedBoneIndex < (uint)bones.Count)
            {
                SkeletonBoneInfo selected = bones[selectedBoneIndex];
                Vector2 start = SkeletonToLocalGui(previewRect, selected.WorldPosition);
                Color hiColor = new(0.25f, 0.92f, 1f, 0.95f);
                if (selected.Length > 0.001f)
                {
                    Vector2 tipWorld = new(selected.WorldPosition.x + (selected.A * selected.Length), selected.WorldPosition.y + (selected.C * selected.Length));
                    Vector2 tip = SkeletonToLocalGui(previewRect, tipWorld);
                    Widgets.DrawLine(start, tip, hiColor, 2.5f);
                    Widgets.DrawBoxSolid(new Rect(tip.x - 2f, tip.y - 2f, 4f, 4f), hiColor);
                }
                else if (selected.ParentIndex >= 0 && selected.ParentIndex < bones.Count)
                {
                    Vector2 parentPos = SkeletonToLocalGui(previewRect, bones[selected.ParentIndex].WorldPosition);
                    Widgets.DrawLine(parentPos, start, new Color(0.25f, 0.92f, 1f, 0.50f), 1.5f);
                }
                Widgets.DrawBoxSolid(new Rect(start.x - 3f, start.y - 3f, 6f, 6f), hiColor);

                Text.Font = GameFont.Tiny;
                float nameW = Mathf.Min(180f, Text.CalcSize(selected.Name).x + 10f);
                float labelX = Mathf.Clamp(start.x + 8f, 4f, Mathf.Max(4f, previewRect.width - nameW - 4f));
                float labelY = Mathf.Clamp(start.y - 9f, 4f, Mathf.Max(4f, previewRect.height - 20f));
                Rect labelBg = new(labelX, labelY, nameW, 17f);
                Widgets.DrawBoxSolid(labelBg, new Color(0.05f, 0.12f, 0.18f, 0.85f));
                SkelInspectorUi.DrawTruncatedLabel(labelBg.ContractedBy(4f, 0f), selected.Name, hiColor, TextAnchor.MiddleLeft);
                Text.Font = GameFont.Small;
            }
            GUI.EndGroup();
        }

        Vector2 SkeletonToLocalGui(Rect previewRect, Vector2 skelPos)
        {
            Vector2 localPos = SkeletonGraphicLayout.SkeletonToLocal(in skelPos, in lastOrigin, in lastScale);
            return SkeletonGraphicLayout.LocalToGui(in localPos, previewRect.width * 0.5f, previewRect.height * 0.5f);
        }

        void DrawTimelineBar(Rect rect, SkeletonAnimatorBase animator, ISkeletonController controller)
        {
            SkelInspectorUi.DrawWell(rect);

            bool hasTrack = controller.TryGetTrackTime(selectedTrack, out float trackTime);
            string activeAnim = hasTrack ? controller.GetAnimation(selectedTrack) : null;
            bool trackLoop = hasTrack && controller.GetLoop(selectedTrack);
            float duration = ResolveAnimationDuration(activeAnim, controller);

            if (!ReferenceEquals(cachedEventsOwner, animator) || cachedEventsAnimName != activeAnim)
            {
                cachedEventsOwner = animator;
                cachedEventsAnimName = activeAnim;
                cachedClipEvents.Clear();
                if (!string.IsNullOrEmpty(activeAnim))
                {
                    animator.GetAnimationEvents(activeAnim, cachedClipEvents);
                }
            }

            // 顶部信息文字 + 底部可拖拽时间轴进度条（含帧事件标记点）
            Rect infoRect = new(rect.x + 6f, rect.y + 1f, rect.width - 12f, 13f);
            string leftText = !string.IsNullOrEmpty(activeAnim) ? $"T{selectedTrack} · {activeAnim}" : $"T{selectedTrack} · <Idle / Empty>";
            float displayTime = 0f;
            string rightText = "Pose";
            if (hasTrack && duration > 0.0001f)
            {
                displayTime = trackLoop ? (trackTime % duration) : Mathf.Min(trackTime, duration);
                rightText = $"{displayTime:0.000} / {duration:0.000}s";
            }

            Text.Font = GameFont.Tiny;
            SkelInspectorUi.DrawTruncatedLabel(new Rect(infoRect.x, infoRect.y, infoRect.width - 108f, infoRect.height), leftText, SkelInspectorUi.TextPrimary, TextAnchor.MiddleLeft);
            SkelInspectorUi.DrawTruncatedLabel(new Rect(infoRect.xMax - 106f, infoRect.y, 106f, infoRect.height), rightText, SkelInspectorUi.TextSecondary, TextAnchor.MiddleRight);
            Text.Font = GameFont.Small;

            Rect scrubRect = new(rect.x + 6f, rect.y + 15f, rect.width - 12f, 9f);
            Widgets.DrawBoxSolid(new Rect(scrubRect.x, scrubRect.y + 3f, scrubRect.width, 3f), SkelInspectorUi.ControlBg);

            if (hasTrack && duration > 0.0001f)
            {
                float progress = Mathf.Clamp01(displayTime / duration);
                Widgets.DrawBoxSolid(new Rect(scrubRect.x, scrubRect.y + 3f, scrubRect.width * progress, 3f), SkelInspectorUi.AccentBlue);

                // 帧事件标记点与悬停提示
                for (int i = 0; i < cachedClipEvents.Count; i++)
                {
                    SkeletonAnimationEventKey ev = cachedClipEvents[i];
                    float norm = Mathf.Clamp01(ev.Time / duration);
                    float pinX = scrubRect.x + (scrubRect.width * norm);
                    Rect pinRect = new(pinX - 3f, scrubRect.y + 1f, 6f, 7f);
                    Widgets.DrawBoxSolid(pinRect, SkelInspectorUi.AccentEvent);
                    if (Mouse.IsOver(pinRect.ExpandedBy(2f)))
                    {
                        TooltipHandler.TipRegion(pinRect.ExpandedBy(2f), $"Event: {ev.Name} @ {ev.Time:0.000}s");
                    }
                }

                // 播放头
                float headX = scrubRect.x + (scrubRect.width * progress);
                Widgets.DrawBoxSolid(new Rect(headX - 1f, scrubRect.y, 2f, scrubRect.height), Color.white);

                // 支持点击与拖动时间轴定位播放时间。
                Event e = Event.current;
                if (e != null)
                {
                    if (e.type == EventType.MouseDown && e.button == 0 && scrubRect.ExpandedBy(0f, 3f).Contains(e.mousePosition))
                    {
                        scrubbingTimeline = true;
                        ApplyScrubTime(animator, controller, duration, scrubRect, e.mousePosition.x);
                        e.Use();
                    }
                    else if (e.type == EventType.MouseDrag && scrubbingTimeline)
                    {
                        ApplyScrubTime(animator, controller, duration, scrubRect, e.mousePosition.x);
                        e.Use();
                    }
                    else if ((e.type == EventType.MouseUp || e.rawType == EventType.MouseUp) && scrubbingTimeline)
                    {
                        scrubbingTimeline = false;
                    }
                }
            }
            else
            {
                scrubbingTimeline = false;
            }
        }

        void ApplyScrubTime(SkeletonAnimatorBase animator, ISkeletonController controller, float duration, Rect scrubRect, float mouseX)
        {
            float normalized = Mathf.Clamp01((mouseX - scrubRect.x) / Mathf.Max(1f, scrubRect.width));
            if (controller.SetTrackTime(selectedTrack, normalized * duration))
            {
                animator.InvalidatePose();
            }
        }

        void DrawViewportControls(Rect rect, SkelInspectorTarget target, SkeletonAnimatorBase animator, ISkeletonController controller)
        {
            // 第 1 行：朝向分段组 + 叠加层开关 + 重置视角
            float y1 = rect.y;
            float rowH = 21f;
            float facingGroupW = 148f;
            Rect facingGroup = new(rect.x, y1, facingGroupW, rowH);
            SkelInspectorUi.DrawWell(facingGroup);
            float fx = facingGroup.x + 1f;
            DrawFacingSeg(new Rect(fx, y1 + 1f, 44f, rowH - 2f), "Follow", null);
            fx += 44f;
            DrawFacingSeg(new Rect(fx, y1 + 1f, 25f, rowH - 2f), "S", SkeletonFacing.South);
            fx += 25f;
            DrawFacingSeg(new Rect(fx, y1 + 1f, 25f, rowH - 2f), "E", SkeletonFacing.East);
            fx += 25f;
            DrawFacingSeg(new Rect(fx, y1 + 1f, 25f, rowH - 2f), "N", SkeletonFacing.North);
            fx += 25f;
            DrawFacingSeg(new Rect(fx, y1 + 1f, 27f, rowH - 2f), "W", SkeletonFacing.West);

            float resetW = 46f;
            float overlayX = facingGroup.xMax + 5f;
            float overlayW = Mathf.Max(90f, rect.xMax - overlayX - resetW - 5f);
            Rect overlayGroup = new(overlayX, y1, overlayW, rowH);
            SkelInspectorUi.DrawWell(overlayGroup);
            float ovBtnW = (overlayW - 2f) / 3f;
            if (SkelInspectorUi.DrawSegmentButton(new Rect(overlayGroup.x + 1f, y1 + 1f, ovBtnW, rowH - 2f), "Origin", showOrigin, true))
            {
                showOrigin = !showOrigin;
            }
            if (SkelInspectorUi.DrawSegmentButton(new Rect(overlayGroup.x + 1f + ovBtnW, y1 + 1f, ovBtnW, rowH - 2f), "Bones", showBones, true))
            {
                showBones = !showBones;
            }
            if (SkelInspectorUi.DrawSegmentButton(new Rect(overlayGroup.x + 1f + (ovBtnW * 2f), y1 + 1f, ovBtnW, rowH - 2f), "Bounds", showBounds, true))
            {
                showBounds = !showBounds;
            }

            if (SkelInspectorUi.DrawFlatButton(new Rect(rect.xMax - resetW, y1, resetW, rowH), "Reset", false, true))
            {
                previewZoom = 1f;
                previewOffset = Vector2.zero;
                hasAutoBounds = false;
            }

            // 第 2 行：背景色块 + 缩放 + 暂停/继续 + 复位初始姿态
            float y2 = y1 + rowH + 4f;
            float x = rect.x;
            for (int index = 0; index < BackgroundSwatches.Length; index++)
            {
                Rect sw = new(x, y2 + 3f, 15f, 15f);
                Widgets.DrawBoxSolidWithOutline(
                    sw,
                    BackgroundSwatches[index],
                    index == backgroundIndex ? SkelInspectorUi.AccentBlue : SkelInspectorUi.ControlBorder);
                if (Widgets.ButtonInvisible(sw))
                {
                    backgroundIndex = index;
                }
                x += 18f;
            }

            x += 4f;
            if (SkelInspectorUi.DrawFlatButton(new Rect(x, y2, 22f, rowH), "-", false, true))
            {
                previewZoom = Mathf.Clamp(previewZoom * 0.85f, 0.2f, 8f);
            }
            x += 24f;
            if (SkelInspectorUi.DrawFlatButton(new Rect(x, y2, 22f, rowH), "+", false, true))
            {
                previewZoom = Mathf.Clamp(previewZoom * 1.18f, 0.2f, 8f);
            }
            x += 28f;

            bool paused = controller.TimeScale <= 0.0001f;
            float remain = rect.xMax - x;
            bool showLiveToggle = !target.IsDefPreview && target.Graphic == null;
            float liveW = showLiveToggle ? 46f : 0f;
            if (showLiveToggle)
            {
                Rect liveRect = new(x, y2, liveW, rowH);
                if (SkelInspectorUi.DrawFlatButton(liveRect, "Live", liveWhilePaused, true))
                {
                    liveWhilePaused = !liveWhilePaused;
                }
                if (Mouse.IsOver(liveRect))
                {
                    TooltipHandler.TipRegion(liveRect, "Keep advancing this active skeleton while the game is paused");
                }
                x += liveW + 4f;
                remain = rect.xMax - x;
            }

            float halfW = (remain - 4f) * 0.5f;
            Texture2D playPauseIcon = paused
                ? (TexButton.SpeedButtonTextures != null && TexButton.SpeedButtonTextures.Length > 1 ? TexButton.SpeedButtonTextures[1] : TexButton.Play)
                : (TexButton.SpeedButtonTextures != null && TexButton.SpeedButtonTextures.Length > 0 ? TexButton.SpeedButtonTextures[0] : null);
            Rect pauseRect = new(x, y2, halfW, rowH);
            if (SkelInspectorUi.DrawFlatIconButton(pauseRect, playPauseIcon, paused ? "Resume" : "Pause", paused, true))
            {
                if (paused)
                {
                    controller.SetTimeScale(savedTimeScaleBeforePause > 0.01f ? savedTimeScaleBeforePause : 1f);
                    if (showLiveToggle && Find.TickManager != null && Find.TickManager.Paused)
                    {
                        liveWhilePaused = true;
                    }
                }
                else
                {
                    savedTimeScaleBeforePause = controller.TimeScale;
                    controller.SetTimeScale(0f);
                }
            }
            if (Mouse.IsOver(pauseRect))
            {
                TooltipHandler.TipRegion(pauseRect, paused ? "Resume animation playback" : "Pause animation playback");
            }

            Rect setupRect = new(x + halfW + 4f, y2, halfW, rowH);
            if (SkelInspectorUi.DrawFlatIconButton(setupRect, TexButton.Reload, "Setup Pose", false, true))
            {
                animator.ResetToSetupPose();
                hasAutoBounds = false;
            }
            if (Mouse.IsOver(setupRect))
            {
                TooltipHandler.TipRegion(setupRect, "Reset skeleton to Setup Pose");
            }
        }

        void EnsureAnimationsCache(SkeletonAnimatorBase animator)
        {
            int count = animator.GetDataStats().AnimationCount;
            SkeletonFacing facing = animator.CurrentFacing;
            if (ReferenceEquals(cachedAnimationsOwner, animator) &&
                cachedAnimationsCount == count &&
                cachedAnimationsFacing == facing)
            {
                return;
            }

            cachedAnimationsOwner = animator;
            cachedAnimationsCount = count;
            cachedAnimationsFacing = facing;
            animator.GetAnimations(cachedAnimations);
            cachedAnimationDurations.Clear();
            for (int index = 0; index < cachedAnimations.Count; index++)
            {
                float dur = cachedAnimations[index].Duration;
                string durText = dur <= 0.0001f
                    ? "Pose"
                    : (dur >= 10f ? $"{dur:0.00}s" : $"{dur:0.000}s");
                cachedAnimationDurations.Add(durText);
            }
        }

        void DrawAnimationsPanel(Rect rect, SkelInspectorTarget target, SkeletonAnimatorBase animator, ISkeletonController controller)
        {
            EnsureAnimationsCache(animator);
            animator.GetActiveTrackIndices(activeTrackIndices);

            float y = rect.y;
            y = SkelInspectorUi.DrawSectionHeader(rect.x, y, rect.width, "Animations", $"{cachedAnimations.Count} Clips");

            // 轨道、循环与混合时长控制行
            Rect trackRect = new(rect.x, y, 66f, 21f);
            if (SkelInspectorUi.DrawDropdownButton(trackRect, $"Track {selectedTrack}", true))
            {
                List<FloatMenuOption> trackOptions = [];
                for (int t = 0; t <= 7; t++)
                {
                    int trackIndex = t;
                    trackOptions.Add(new FloatMenuOption($"Track {trackIndex}", () => selectedTrack = trackIndex));
                }
                Find.WindowStack.Add(new FloatMenu(trackOptions));
            }

            Rect loopRect = new(trackRect.xMax + 4f, y, 46f, 21f);
            SkelInspectorUi.DrawCompactToggle(loopRect, "Loop", ref loopAnimation);

            float mixLabelX = loopRect.xMax + 4f;
            SkelInspectorUi.DrawFieldLabel(new Rect(mixLabelX, y, 54f, 21f), $"Mix {mixDuration:0.00}s");
            mixDuration = SkelInspectorUi.DrawNativeSlider(
                new Rect(mixLabelX + 56f, y + 1f, Mathf.Max(36f, rect.xMax - (mixLabelX + 56f)), 19f),
                mixDuration,
                0f,
                1f);
            y += 25f;

            // 动画过滤框与轨道空动画 / 清空快捷按钮
            float emptyW = 48f;
            float clearW = 44f;
            float searchW = Mathf.Max(60f, rect.width - emptyW - clearW - 8f);
            Rect searchRect = new(rect.x, y, searchW, 21f);
            Text.Font = GameFont.Tiny;
            animSearch = Widgets.TextField(searchRect, animSearch ?? string.Empty);
            if (string.IsNullOrEmpty(animSearch))
            {
                SkelInspectorUi.DrawTruncatedLabel(
                    new Rect(searchRect.x + 6f, searchRect.y, searchRect.width - 10f, searchRect.height),
                    "Filter animations...",
                    SkelInspectorUi.TextMuted,
                    TextAnchor.MiddleLeft);
            }
            Text.Font = GameFont.Small;

            if (SkelInspectorUi.DrawFlatButton(new Rect(searchRect.xMax + 4f, y, emptyW, 21f), "Empty", false, true))
            {
                controller.SetEmptyAnimation(selectedTrack, mixDuration);
                NotifyInspectorTrackEdited(target, animator, controller);
            }
            if (SkelInspectorUi.DrawFlatButton(new Rect(rect.xMax - clearW, y, clearW, 21f), "Clear", false, true))
            {
                controller.ClearTrack(selectedTrack);
                NotifyInspectorTrackEdited(target, animator, controller);
            }
            y += 25f;

            // 为底部可折叠的活动轨道区预留高度
            float tracksReserve = tracksExpanded ? Mathf.Min(156f, 34f + (Mathf.Max(1, activeTrackIndices.Count) * 24f)) : 28f;
            float listHeight = Mathf.Max(52f, rect.yMax - y - tracksReserve - 4f);
            Rect listOut = new(rect.x, y, rect.width, listHeight);
            SkelInspectorUi.DrawWell(listOut);

            string currentTrackAnim = controller.GetAnimation(selectedTrack);
            bool filtering = !string.IsNullOrWhiteSpace(animSearch);
            string needle = filtering ? animSearch.Trim() : string.Empty;

            filteredAnimationIndices.Clear();
            if (filtering)
            {
                for (int index = 0; index < cachedAnimations.Count; index++)
                {
                    if (ContainsIgnoreCase(cachedAnimations[index].Name, needle))
                    {
                        filteredAnimationIndices.Add(index);
                    }
                }
            }
            int visibleCount = filtering ? filteredAnimationIndices.Count : cachedAnimations.Count;

            const float rowH = 22f;
            float viewHeight = Mathf.Max(listHeight - 2f, visibleCount * rowH);
            Rect viewRect = new(0f, 0f, Mathf.Max(40f, listOut.width - 16f), viewHeight);
            Widgets.BeginScrollView(listOut.ContractedBy(1f), ref animScrollPos, viewRect);

            if (visibleCount == 0)
            {
                Text.Font = GameFont.Tiny;
                SkelInspectorUi.DrawTruncatedLabel(new Rect(0f, 0f, viewRect.width, 24f), "No matching animations", SkelInspectorUi.TextMuted, TextAnchor.MiddleCenter);
                Text.Font = GameFont.Small;
            }
            else
            {
                int firstRow = Mathf.Max(0, Mathf.FloorToInt(animScrollPos.y / rowH));
                int lastRow = Mathf.Min(visibleCount - 1, Mathf.CeilToInt((animScrollPos.y + listHeight) / rowH));
                for (int rowCursor = firstRow; rowCursor <= lastRow; rowCursor++)
                {
                    int animIndex = filtering ? filteredAnimationIndices[rowCursor] : rowCursor;
                    SkeletonAnimationInfo anim = cachedAnimations[animIndex];
                    string durText = cachedAnimationDurations[animIndex];
                    Rect rowRect = new(0f, rowCursor * rowH, viewRect.width, rowH);
                    if ((rowCursor & 1) == 1)
                    {
                        Widgets.DrawBoxSolid(rowRect, SkelInspectorUi.RowStripeBg);
                    }
                    DrawAnimationRow(rowRect, anim, durText, currentTrackAnim == anim.Name, target, animator, controller);
                }
            }
            Widgets.EndScrollView();

            // 底部活动轨道折叠条
            float tracksY = listOut.yMax + 5f;
            if (SkelInspectorUi.DrawFoldoutHeader(rect.x, ref tracksY, rect.width, "Active Tracks", activeTrackIndices.Count.ToString(), ref tracksExpanded))
            {
                float remainH = Mathf.Max(20f, rect.yMax - tracksY);
                Rect trackOut = new(rect.x, tracksY, rect.width, remainH);
                const float tRowH = 24f;
                float tContentH = Mathf.Max(remainH, activeTrackIndices.Count * tRowH);
                Rect tView = new(0f, 0f, Mathf.Max(40f, trackOut.width - 16f), tContentH);
                Widgets.BeginScrollView(trackOut, ref trackScrollPos, tView);
                if (activeTrackIndices.Count == 0)
                {
                    Text.Font = GameFont.Tiny;
                    SkelInspectorUi.DrawTruncatedLabel(new Rect(0f, 0f, tView.width, 20f), "No active tracks", SkelInspectorUi.TextMuted, TextAnchor.MiddleCenter);
                    Text.Font = GameFont.Small;
                }
                else
                {
                    int firstTrackRow = Mathf.Max(0, Mathf.FloorToInt(trackScrollPos.y / tRowH));
                    int lastTrackRow = Mathf.Min(activeTrackIndices.Count - 1, Mathf.CeilToInt((trackScrollPos.y + remainH) / tRowH));
                    for (int index = firstTrackRow; index <= lastTrackRow; index++)
                    {
                        int trackIndex = activeTrackIndices[index];
                        bool hasTime = controller.TryGetTrackTime(trackIndex, out float trackTime);
                        string trackAnim = hasTime ? controller.GetAnimation(trackIndex) : null;
                        bool trackLoop = hasTime && controller.GetLoop(trackIndex);
                        DrawActiveTrackRow(new Rect(0f, index * tRowH, tView.width, tRowH - 2f), trackIndex, hasTime, trackAnim, trackLoop, trackTime, target, animator, controller);
                    }
                }
                Widgets.EndScrollView();
            }
        }

        void DrawAnimationRow(Rect rowRect, in SkeletonAnimationInfo anim, string durText, bool isActive, SkelInspectorTarget target, SkeletonAnimatorBase animator, ISkeletonController controller)
        {
            if (isActive)
            {
                Widgets.DrawBoxSolid(rowRect, SkelInspectorUi.RowSelectedBg);
            }
            else if (Mouse.IsOver(rowRect))
            {
                Widgets.DrawBoxSolid(rowRect, SkelInspectorUi.RowHoverBg);
            }

            // 单击立即播放按钮
            Rect playRect = new(rowRect.x + 2f, rowRect.y + 2f, 22f, rowRect.height - 4f);
            bool playHovered = Mouse.IsOver(playRect);
            Widgets.DrawBoxSolid(
                playRect,
                isActive ? SkelInspectorUi.AccentPlay : (playHovered ? SkelInspectorUi.ControlHoverBg : SkelInspectorUi.ControlBg));
            Text.Font = GameFont.Tiny;
            SkelInspectorUi.DrawTruncatedLabel(playRect, "▶", Color.white, TextAnchor.MiddleCenter);
            if (Widgets.ButtonInvisible(playRect))
            {
                controller.SetAnimation(selectedTrack, anim.Name, loopAnimation, mixDuration);
                NotifyInspectorTrackEdited(target, animator, controller);
            }

            // 排队播放按钮
            Rect addRect = new(rowRect.xMax - 22f, rowRect.y + 2f, 20f, rowRect.height - 4f);
            if (SkelInspectorUi.DrawFlatButton(addRect, "+", false, true))
            {
                controller.AddAnimation(selectedTrack, anim.Name, loopAnimation, 0f, mixDuration);
                NotifyInspectorTrackEdited(target, animator, controller);
            }

            // 动画时长
            float durW = 56f;
            SkelInspectorUi.DrawTruncatedLabel(
                new Rect(addRect.x - durW - 4f, rowRect.y, durW, rowRect.height),
                durText,
                SkelInspectorUi.TextSecondary,
                TextAnchor.MiddleRight);

            // 动画名称与点击播放区
            Rect nameRect = new(playRect.xMax + 6f, rowRect.y, Mathf.Max(20f, addRect.x - durW - playRect.xMax - 12f), rowRect.height);
            SkelInspectorUi.DrawTruncatedLabel(
                nameRect,
                anim.Name,
                isActive ? Color.white : SkelInspectorUi.TextPrimary,
                TextAnchor.MiddleLeft);
            Text.Font = GameFont.Small;

            if (Mouse.IsOver(nameRect))
            {
                TooltipHandler.TipRegion(nameRect, $"{anim.Name}\n{anim.Duration:0.000}s · {anim.TimelineCount} timelines\nClick to play on Track {selectedTrack}");
            }
            if (Widgets.ButtonInvisible(nameRect))
            {
                controller.SetAnimation(selectedTrack, anim.Name, loopAnimation, mixDuration);
                NotifyInspectorTrackEdited(target, animator, controller);
            }
        }

        void NotifyInspectorTrackEdited(SkelInspectorTarget target, SkeletonAnimatorBase animator, ISkeletonController controller)
        {
            if (controller.TimeScale <= 0.0001f)
            {
                controller.SetTimeScale(savedTimeScaleBeforePause > 0.01f ? savedTimeScaleBeforePause : 1f);
            }
            if (!target.IsDefPreview && target.Graphic == null && Find.TickManager != null && Find.TickManager.Paused)
            {
                liveWhilePaused = true;
            }
            animator.Advance(0f);
        }

        void DrawActiveTrackRow(
            Rect rowRect,
            int trackIndex,
            bool hasTrack,
            string rawAnimName,
            bool trackLoop,
            float trackTime,
            SkelInspectorTarget target,
            SkeletonAnimatorBase animator,
            ISkeletonController controller)
        {
            bool isSelected = trackIndex == selectedTrack;
            Widgets.DrawBoxSolid(rowRect, isSelected ? SkelInspectorUi.RowSelectedBg : SkelInspectorUi.CardBg);

            string animName = hasTrack && !string.IsNullOrEmpty(rawAnimName)
                ? rawAnimName
                : "<Empty>";
            float duration = ResolveAnimationDuration(animName, controller);

            if (hasTrack && duration > 0.0001f)
            {
                float displayTime = trackLoop
                    ? (trackTime % duration)
                    : Mathf.Min(trackTime, duration);
                float progress = Mathf.Clamp01(displayTime / duration);
                Widgets.DrawBoxSolid(new Rect(rowRect.x, rowRect.yMax - 2f, rowRect.width * progress, 2f), SkelInspectorUi.AccentBlue);
            }

            Rect badgeRect = new(rowRect.x + 3f, rowRect.y + 3f, 26f, rowRect.height - 6f);
            SkelInspectorUi.DrawMicroBadge(badgeRect, $"T{trackIndex}", isSelected ? SkelInspectorUi.ControlActiveBg : SkelInspectorUi.HeaderBg);

            Rect clearRect = new(rowRect.xMax - 20f, rowRect.y + 2f, 18f, rowRect.height - 4f);
            if (SkelInspectorUi.DrawFlatButton(clearRect, "×", false, true))
            {
                controller.ClearTrack(trackIndex);
                NotifyInspectorTrackEdited(target, animator, controller);
                return;
            }

            string timeText = string.Empty;
            if (hasTrack)
            {
                timeText = duration > 0.0001f
                    ? $"{(trackLoop ? trackTime % duration : Mathf.Min(trackTime, duration)):0.00}/{duration:0.00}s"
                    : "Pose";
                timeText += trackLoop ? " ↻" : " 1×";
            }

            float timeW = 78f;
            Text.Font = GameFont.Tiny;
            SkelInspectorUi.DrawTruncatedLabel(
                new Rect(badgeRect.xMax + 5f, rowRect.y, Mathf.Max(24f, clearRect.x - badgeRect.xMax - timeW - 8f), rowRect.height),
                animName,
                SkelInspectorUi.TextPrimary,
                TextAnchor.MiddleLeft);
            SkelInspectorUi.DrawTruncatedLabel(
                new Rect(clearRect.x - timeW - 3f, rowRect.y, timeW, rowRect.height),
                timeText,
                SkelInspectorUi.TextSecondary,
                TextAnchor.MiddleRight);
            Text.Font = GameFont.Small;

            if (Widgets.ButtonInvisible(new Rect(rowRect.x, rowRect.y, clearRect.x - rowRect.x - 2f, rowRect.height)))
            {
                selectedTrack = trackIndex;
            }
        }

        float ResolveAnimationDuration(string animName, ISkeletonController controller)
        {
            if (string.IsNullOrEmpty(animName) || animName == "<Empty>") return 0f;

            if (controller.TryGetAnimationDuration(animName, out float duration) && duration > 0.0001f)
            {
                return duration;
            }
            for (int index = 0; index < cachedAnimations.Count; index++)
            {
                if (cachedAnimations[index].Name == animName)
                {
                    return cachedAnimations[index].Duration;
                }
            }
            return 0f;
        }

        void DrawFacingSeg(Rect rect, string label, SkeletonFacing? facing)
        {
            if (SkelInspectorUi.DrawSegmentButton(rect, label, previewFacing == facing, true))
            {
                previewFacing = facing;
                hasAutoBounds = false;
            }
        }

        static bool ContainsIgnoreCase(string source, string needle)
        {
            return !string.IsNullOrEmpty(source) &&
                source.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
