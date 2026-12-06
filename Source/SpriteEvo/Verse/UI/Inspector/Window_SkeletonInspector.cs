using LudeonTK;
using SpriteEvo.Profiler;
using SpriteEvo.Runtime;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace SpriteEvo.UI
{
    public class Window_SkeletonInspector : Window, ISceneResettable
    {
        const float MinWindowWidth = 860f;
        const float MinWindowHeight = 520f;
        const float MaxWindowWidth = 1920f;
        const float MaxWindowHeight = 1200f;
        const float SplitterWidth = 8f;
        const float MinLeftWidth = 200f;
        const float MinMidWidth = 280f;
        const float MinRightWidth = 270f;
        const float DefaultLeftRatio = 0.23f;
        const float DefaultMidRatio = 0.44f;
        const float HandleRefreshIntervalSeconds = 0.25f;

        static float savedLeftRatio = DefaultLeftRatio;
        static float savedMidRatio = DefaultMidRatio;

        readonly SkelInspectorTarget target = new();
        readonly SkelInspectorTreePane treePane = new();
        readonly SkelInspectorPreviewPane previewPane = new();
        readonly SkelInspectorDetailsPane detailsPane = new();
        readonly SkelInspectorPerfPane perfPane = new();

        readonly List<SkeletonHandle> activeHandles = [];
        readonly List<SkeletonBoneInfo> cachedBones = [];
        readonly List<SkeletonSlotInfo> cachedSlots = [];

        bool followMapSelection = true;
        bool perfMode;
        SkeletonAnimatorBase lastObservedAnimator;
        int lastSelectedObjectHash;
        int lastAdvanceFrame = -1;
        float lastHandlesRefreshTime = -1f;
        int draggingSplitter;

        public override Vector2 InitialSize => new(1180f, 760f);

        protected override float Margin => 10f;

        public Window_SkeletonInspector()
        {
            doCloseX = true;
            doCloseButton = false;
            draggable = true;
            resizeable = true;
            drawShadow = false;
            absorbInputAroundWindow = false;
            preventCameraMotion = false;
            forcePause = false;
            onlyOneOfTypeAllowed = true;
            closeOnClickedOutside = false;
            layer = WindowLayer.GameUI;
        }

        public static void Toggle()
        {
            if (Find.WindowStack == null) return;

            Window_SkeletonInspector existing = Find.WindowStack.WindowOfType<Window_SkeletonInspector>();
            if (existing != null)
            {
                existing.Close();
                return;
            }

            Find.WindowStack.Add(new Window_SkeletonInspector());
        }

        [DebugAction("SpriteEvo", "Open Skeleton Inspector", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        static void DebugOpenInspector()
        {
            Toggle();
        }

        protected override void SetInitialSizeAndPosition()
        {
            base.SetInitialSizeAndPosition();
            ClampInitialWindowRect();
        }

        public override void WindowOnGUI()
        {
            ClampWindowSize();
            base.WindowOnGUI();
            ClampWindowSize();
        }

        void ClampInitialWindowRect()
        {
            ClampWindowSize();
            float screenW = global::Verse.UI.screenWidth;
            float screenH = global::Verse.UI.screenHeight;
            windowRect.x = Mathf.Clamp(windowRect.x, 0f, Mathf.Max(0f, screenW - windowRect.width));
            windowRect.y = Mathf.Clamp(windowRect.y, 0f, Mathf.Max(0f, screenH - windowRect.height));
        }

        void ClampWindowSize()
        {
            float screenW = global::Verse.UI.screenWidth;
            float screenH = global::Verse.UI.screenHeight;
            float maxW = Mathf.Max(MinWindowWidth, Mathf.Min(MaxWindowWidth, screenW - 40f));
            float maxH = Mathf.Max(MinWindowHeight, Mathf.Min(MaxWindowHeight, screenH - 40f));
            windowRect.width = Mathf.Clamp(windowRect.width, MinWindowWidth, maxW);
            windowRect.height = Mathf.Clamp(windowRect.height, MinWindowHeight, maxH);
        }

        public override void PreOpen()
        {
            base.PreOpen();
            EvoRuntime.Hosts.RegisterSceneResettable(this);
            RefreshActiveTarget(true);
        }

        public override void PostClose()
        {
            EvoRuntime.Hosts.UnregisterSceneResettable(this);
            ClearRuntimeReferences();
            base.PostClose();
        }

        void ISceneResettable.ReleaseForSceneChange()
        {
            ClearRuntimeReferences();
        }

        public override void DoWindowContents(Rect inRect)
        {
            if (perfMode)
            {
                // 切到性能页后仍需校验原保留目标，避免已销毁或被移除地图的实体一直被窗口持有。
                if (!target.IsDefPreview && !target.IsValid)
                {
                    target.Clear();
                    lastObservedAnimator = null;
                }
                if (SkeletonPerfStats.Enabled)
                {
                    SkeletonPerfStats.EnsureFrame(Time.frameCount);
                    perfPane.ObserveCurrentFrame();
                }
                if (perfPane.NeedsRefresh())
                {
                    SkeletonUtil.GetActiveHandles(activeHandles);
                    lastHandlesRefreshTime = Time.realtimeSinceStartup;
                }
            }
            else
            {
                RefreshActiveTarget(false);

                if (Time.frameCount != lastAdvanceFrame)
                {
                    lastAdvanceFrame = Time.frameCount;
                    float rawDt = Time.unscaledDeltaTime > 0f ? Time.unscaledDeltaTime : Time.deltaTime;
                    float delta = float.IsFinite(rawDt) ? Mathf.Clamp(rawDt, 0f, 0.1f) : 0f;
                    if (target.IsDefPreview)
                    {
                        target.AdvanceDefPreview(delta);
                    }
                    else if (previewPane.LiveWhilePaused && Find.TickManager != null && Find.TickManager.Paused)
                    {
                        target.AdvanceWhileTickPaused(delta);
                    }
                }
            }

            Rect titleRect = new(inRect.x, inRect.y, inRect.width - 28f, 24f);
            DrawTitleRow(titleRect);

            Rect toolbarRect = new(inRect.x, titleRect.yMax + 4f, inRect.width, 24f);
            DrawToolbar(toolbarRect);

            float bodyY = toolbarRect.yMax + 6f;
            float bodyH = Mathf.Max(140f, inRect.yMax - bodyY);

            if (perfMode)
            {
                Rect perfBodyRect = new(inRect.x, bodyY, inRect.width, bodyH);
                SkeletonHandle selectedHandle = perfPane.Draw(perfBodyRect, activeHandles);
                if (selectedHandle != null && selectedHandle.IsActive)
                {
                    SetPerfMode(false);
                    followMapSelection = false;
                    target.SetFromHandle(selectedHandle);
                }
                return;
            }

            SkeletonAnimatorBase animator = target.Animator;
            if (!ReferenceEquals(animator, lastObservedAnimator))
            {
                lastObservedAnimator = animator;
                treePane.ResetSelection();
                previewPane.ResetForTarget();
                detailsPane.ResetBuffers();
            }

            cachedBones.Clear();
            cachedSlots.Clear();
            ISkeletonInstance preparedUi = null;
            if (animator != null && !animator.IsDisposed)
            {
                SkeletonFacing effectiveFacing = previewPane.PreviewFacing ?? animator.CurrentFacing;
                preparedUi = animator.PrepareGraphicInstance(effectiveFacing);
                if (preparedUi != null)
                {
                    preparedUi.GetBones(cachedBones);
                    SkeletonFacing? slotFacing = animator.Model?.FacingRule?.UsesSlotFiltering == true ? effectiveFacing : null;
                    preparedUi.GetSlots(slotFacing, cachedSlots);
                }
                else
                {
                    animator.GetBones(cachedBones);
                    animator.GetSlots(effectiveFacing, cachedSlots);
                }
            }

            float usableW = Mathf.Max(MinLeftWidth + MinMidWidth + MinRightWidth, inRect.width - (SplitterWidth * 2f));
            ResolvePaneWidths(usableW, out float leftW, out float midW, out float rightW);

            Rect leftRect = new(inRect.x, bodyY, leftW, bodyH);
            Rect splitter1Rect = new(leftRect.xMax, bodyY, SplitterWidth, bodyH);
            Rect midRect = new(splitter1Rect.xMax, bodyY, midW, bodyH);
            Rect splitter2Rect = new(midRect.xMax, bodyY, SplitterWidth, bodyH);
            Rect rightRect = new(splitter2Rect.xMax, bodyY, rightW, bodyH);

            if (HandleSplitters(inRect.x, usableW, splitter1Rect, splitter2Rect, leftW, rightW, midRect.x))
            {
                ResolvePaneWidths(usableW, out leftW, out midW, out rightW);
                leftRect = new(inRect.x, bodyY, leftW, bodyH);
                splitter1Rect = new(leftRect.xMax, bodyY, SplitterWidth, bodyH);
                midRect = new(splitter1Rect.xMax, bodyY, midW, bodyH);
                splitter2Rect = new(midRect.xMax, bodyY, SplitterWidth, bodyH);
                rightRect = new(splitter2Rect.xMax, bodyY, rightW, bodyH);
            }

            // 中栏直接复用本次事件已准备好的实例，左栏 DrawOrder 与右栏 Draw Segments 共享同一份几何。
            previewPane.Draw(midRect, target, treePane, preparedUi, cachedBones);
            ISkeletonInstance liveUi = previewPane.LastPreparedInstance ?? preparedUi;
            treePane.Draw(leftRect, target, liveUi, cachedBones, cachedSlots);
            if (treePane.ConsumeSelectionChanged())
            {
                detailsPane.SwitchToInspectTab();
            }
            detailsPane.Draw(rightRect, target, treePane, previewPane, liveUi, cachedBones, cachedSlots);

            DrawSplitterGrip(splitter1Rect, draggingSplitter == 1);
            DrawSplitterGrip(splitter2Rect, draggingSplitter == 2);
        }

        static void ResolvePaneWidths(float usableW, out float leftW, out float midW, out float rightW)
        {
            float maxLeft = Mathf.Max(MinLeftWidth, usableW - MinMidWidth - MinRightWidth);
            leftW = Mathf.Clamp(usableW * savedLeftRatio, MinLeftWidth, maxLeft);

            float maxMid = Mathf.Max(MinMidWidth, usableW - leftW - MinRightWidth);
            midW = Mathf.Clamp(usableW * savedMidRatio, MinMidWidth, maxMid);

            rightW = Mathf.Max(MinRightWidth, usableW - leftW - midW);
        }

        bool HandleSplitters(
            float originX,
            float usableW,
            Rect splitter1Rect,
            Rect splitter2Rect,
            float currentLeftW,
            float currentRightW,
            float midStartX)
        {
            Event current = Event.current;
            if (current == null) return false;

            if (current.type == EventType.MouseDown && current.button == 0)
            {
                if (splitter1Rect.Contains(current.mousePosition))
                {
                    if (current.clickCount == 2)
                    {
                        savedLeftRatio = DefaultLeftRatio;
                        savedMidRatio = DefaultMidRatio;
                        draggingSplitter = 0;
                        current.Use();
                        return true;
                    }
                    draggingSplitter = 1;
                    current.Use();
                    return false;
                }
                if (splitter2Rect.Contains(current.mousePosition))
                {
                    if (current.clickCount == 2)
                    {
                        savedLeftRatio = DefaultLeftRatio;
                        savedMidRatio = DefaultMidRatio;
                        draggingSplitter = 0;
                        current.Use();
                        return true;
                    }
                    draggingSplitter = 2;
                    current.Use();
                    return false;
                }
            }
            else if (current.type == EventType.MouseDrag && draggingSplitter != 0)
            {
                if (draggingSplitter == 1)
                {
                    float maxLeft = Mathf.Max(MinLeftWidth, usableW - currentRightW - MinMidWidth);
                    float nextLeftW = Mathf.Clamp(current.mousePosition.x - originX - (SplitterWidth * 0.5f), MinLeftWidth, maxLeft);
                    float nextMidW = Mathf.Max(MinMidWidth, usableW - nextLeftW - currentRightW);
                    savedLeftRatio = nextLeftW / usableW;
                    savedMidRatio = nextMidW / usableW;
                }
                else if (draggingSplitter == 2)
                {
                    float maxMid = Mathf.Max(MinMidWidth, usableW - currentLeftW - MinRightWidth);
                    float nextMidW = Mathf.Clamp(current.mousePosition.x - midStartX - (SplitterWidth * 0.5f), MinMidWidth, maxMid);
                    savedLeftRatio = currentLeftW / usableW;
                    savedMidRatio = nextMidW / usableW;
                }
                current.Use();
                return true;
            }
            else if ((current.type == EventType.MouseUp || current.rawType == EventType.MouseUp) && draggingSplitter != 0)
            {
                draggingSplitter = 0;
            }

            return false;
        }

        static void DrawSplitterGrip(Rect rect, bool active)
        {
            bool hovered = Mouse.IsOver(rect);
            if (active || hovered)
            {
                Rect lineRect = new(rect.x + ((rect.width - 2f) * 0.5f), rect.y + 4f, 2f, Mathf.Max(8f, rect.height - 8f));
                Widgets.DrawBoxSolid(lineRect, active ? SkelInspectorUi.ControlActiveBorder : SkelInspectorUi.PanelBorder);
                return;
            }

            float gripH = Mathf.Min(32f, rect.height * 0.25f);
            Rect idleGrip = new(rect.x + ((rect.width - 2f) * 0.5f), rect.y + ((rect.height - gripH) * 0.5f), 2f, gripH);
            Widgets.DrawBoxSolid(idleGrip, SkelInspectorUi.DividerColor);
        }

        void DrawTitleRow(Rect rect)
        {
            Text.Font = GameFont.Medium;
            Text.Anchor = TextAnchor.MiddleLeft;
            GUI.color = Color.white;
            Widgets.Label(new Rect(rect.x, rect.y, 210f, rect.height), "Skeleton Inspector");

            string statusBadge = perfMode
                ? perfPane.StatusBadge
                : (target.RuntimeVersion.HasValue
                    ? $"{target.RuntimeVersion.Value} · {target.HostKindLabel}"
                    : "Idle");
            Text.Font = GameFont.Tiny;
            SkelInspectorUi.DrawTruncatedLabel(
                new Rect(rect.x + 214f, rect.y + 3f, Mathf.Max(60f, rect.width - 218f), rect.height - 4f),
                statusBadge,
                SkelInspectorUi.TextSecondary,
                TextAnchor.MiddleLeft);

            GUI.color = Color.white;
            Text.Anchor = TextAnchor.UpperLeft;
            Text.Font = GameFont.Small;
        }

        void DrawToolbar(Rect rect)
        {
            float x = rect.x;
            float btnY = rect.y;
            float btnH = rect.height;

            // 来源模式分段切换（运行态实例 / Def 预览 / 性能监控）
            const float modeW = 156f;
            Rect modeGroup = new(x, btnY, modeW, btnH);
            SkelInspectorUi.DrawWell(modeGroup);
            float modeBtnW = (modeW - 2f) / 3f;
            if (SkelInspectorUi.DrawSegmentButton(new Rect(x + 1f, btnY + 1f, modeBtnW, btnH - 2f), "Active", !perfMode && !target.IsDefPreview, true))
            {
                SetPerfMode(false);
                target.SetSourceMode(SkelInspectorSourceMode.Active);
                lastSelectedObjectHash = 0;
                RefreshActiveTarget(true);
            }
            if (SkelInspectorUi.DrawSegmentButton(new Rect(x + 1f + modeBtnW, btnY + 1f, modeBtnW, btnH - 2f), "Defs", !perfMode && target.IsDefPreview, true))
            {
                SetPerfMode(false);
                activeHandles.Clear();
                lastHandlesRefreshTime = -1f;
                target.SetSourceMode(SkelInspectorSourceMode.Defs);
                EnsureDefaultDefPreview();
            }
            if (SkelInspectorUi.DrawSegmentButton(new Rect(x + 1f + (modeBtnW * 2f), btnY + 1f, modeBtnW, btnH - 2f), "Perf", perfMode, true))
            {
                SetPerfMode(true);
            }
            x = modeGroup.xMax + 8f;

            if (perfMode)
            {
                bool inspectorActive = SkeletonPerfStats.InspectorEnabled;
                bool externalActive = SkeletonPerfStats.ExternalEnabled;
                string captureLabel = inspectorActive
                    ? (externalActive ? "Capture (Ext)" : "Capturing")
                    : (externalActive ? "Paused (Ext)" : "Paused");
                if (SkelInspectorUi.DrawFlatButton(new Rect(x, btnY, 96f, btnH), captureLabel, inspectorActive || externalActive, true))
                {
                    SkeletonPerfStats.InspectorEnabled = !inspectorActive;
                    perfPane.NotifyMetricsInvalidated();
                }
                x += 102f;

                if (SkelInspectorUi.DrawFlatButton(new Rect(x, btnY, 80f, btnH), "Reset Peak", false, true))
                {
                    SkeletonPerfStats.ResetPeak();
                    perfPane.NotifyMetricsInvalidated();
                }
                x += 86f;

                if (SkelInspectorUi.DrawFlatButton(new Rect(x, btnY, 76f, btnH), "Reset All", false, true))
                {
                    SkeletonPerfStats.Reset();
                    perfPane.ResetMetrics();
                }
                x += 84f;

                bool deepVerbose = DeepProfiler.enabled && Prefs.LogVerbose;
                string deepStatus = deepVerbose ? "DeepProfiler: Verbose" : "DeepProfiler: Idle";
                Text.Font = GameFont.Tiny;
                SkelInspectorUi.DrawTruncatedLabel(
                    new Rect(x, btnY, Mathf.Max(80f, rect.xMax - x), btnH),
                    deepStatus,
                    deepVerbose ? SkelInspectorUi.AccentEvent : SkelInspectorUi.TextMuted,
                    TextAnchor.MiddleRight);
                Text.Font = GameFont.Small;
                return;
            }

            if (target.IsDefPreview)
            {
                const float reloadW = 64f;
                const float gap = 6f;
                float pickerW = Mathf.Max(160f, rect.xMax - x - reloadW - gap);
                if (SkelInspectorUi.DrawDropdownButton(new Rect(x, btnY, pickerW, btnH), target.DisplayName, true))
                {
                    OpenDefsSelectorMenu();
                }
                if (SkelInspectorUi.DrawFlatButton(new Rect(rect.xMax - reloadW, btnY, reloadW, btnH), "Reload", false, target.IsValid))
                {
                    target.TryReloadDefPreview();
                }
                return;
            }

            Rect followRect = new(x, btnY, 64f, btnH);
            if (SkelInspectorUi.DrawCompactToggle(followRect, "Follow", ref followMapSelection) && followMapSelection)
            {
                lastSelectedObjectHash = 0;
                RefreshActiveTarget(true);
            }
            x = followRect.xMax + 8f;

            const float locateW = 54f;
            const float assignW = 62f;
            const float clearW = 50f;
            const float actGap = 5f;
            float actionsTotalW = locateW + assignW + clearW + (actGap * 3f);
            float targetBtnW = Mathf.Max(160f, rect.xMax - x - actionsTotalW);
            string targetLabel = target.IsValid
                ? target.DisplayName
                : $"Select Active Instance ({activeHandles.Count})";
            if (SkelInspectorUi.DrawDropdownButton(new Rect(x, btnY, targetBtnW, btnH), targetLabel, true))
            {
                OpenActiveSelectorMenu();
            }

            float actionX = x + targetBtnW + actGap;
            if (SkelInspectorUi.DrawFlatButton(new Rect(actionX, btnY, locateW, btnH), "Locate", false, target.CanJumpToMapTarget))
            {
                target.TryJumpToMapTarget();
            }
            actionX += locateW + actGap;

            if (SkelInspectorUi.DrawFlatButton(new Rect(actionX, btnY, assignW, btnH), "Assign", false, target.CanAssignSkeletonDef))
            {
                OpenAssignDefMenu();
            }
            actionX += assignW + actGap;

            bool canClear = target.CanAssignSkeletonDef && target.Def != null;
            if (SkelInspectorUi.DrawFlatButton(new Rect(actionX, btnY, clearW, btnH), "Clear", false, canClear))
            {
                target.TryClearSkeleton();
            }
        }

        void OpenActiveSelectorMenu()
        {
            SkeletonUtil.GetActiveHandles(activeHandles);
            lastHandlesRefreshTime = Time.realtimeSinceStartup;
            List<FloatMenuOption> options = [];
            for (int index = 0; index < activeHandles.Count; index++)
            {
                SkeletonHandle handle = activeHandles[index];
                if (!handle.IsActive) continue;

                string label = FormatHandleOptionLabel(handle);
                options.Add(new FloatMenuOption(label, () =>
                {
                    followMapSelection = false;
                    target.SetFromHandle(handle);
                }));
            }

            if (options.Count == 0)
            {
                options.Add(new FloatMenuOption("No active skeleton instances", null));
            }

            Find.WindowStack.Add(new FloatMenu(options));
        }

        void OpenDefsSelectorMenu()
        {
            List<FloatMenuOption> options = [];

            List<SpineSkeletonDef> skelDefs = DefDatabase<SpineSkeletonDef>.AllDefsListForReading;
            for (int index = 0; index < skelDefs.Count; index++)
            {
                SpineSkeletonDef candidate = skelDefs[index];
                if (candidate == null) continue;

                string variantHint = candidate.HasVariants ? $" · {candidate.variants.Count}v" : string.Empty;
                options.Add(new FloatMenuOption($"[Skel] {candidate.defName}{variantHint}", () => target.TrySetPreviewDef(candidate, null)));
            }

            List<SpineEffectDef> effectDefs = DefDatabase<SpineEffectDef>.AllDefsListForReading;
            for (int index = 0; index < effectDefs.Count; index++)
            {
                SpineEffectDef candidate = effectDefs[index];
                if (candidate == null) continue;

                options.Add(new FloatMenuOption($"[VFX] {candidate.defName}", () => target.TrySetPreviewDef(candidate, null)));
            }

            List<SpineAssetDef> assetDefs = DefDatabase<SpineAssetDef>.AllDefsListForReading;
            for (int index = 0; index < assetDefs.Count; index++)
            {
                SpineAssetDef candidate = assetDefs[index];
                if (candidate == null) continue;

                options.Add(new FloatMenuOption($"[Asset] {candidate.defName} ({candidate.runtimeVersion})", () => target.TrySetPreviewAsset(candidate)));
            }

            if (options.Count == 0)
            {
                options.Add(new FloatMenuOption("No Spine Defs loaded", null));
            }

            Find.WindowStack.Add(new FloatMenu(options));
        }

        void EnsureDefaultDefPreview()
        {
            if (target.IsValid) return;

            List<SpineSkeletonDef> skelDefs = DefDatabase<SpineSkeletonDef>.AllDefsListForReading;
            for (int i = 0; i < skelDefs.Count; i++)
            {
                if (skelDefs[i] != null && target.TrySetPreviewDef(skelDefs[i], null)) return;
            }

            List<SpineAssetDef> assetDefs = DefDatabase<SpineAssetDef>.AllDefsListForReading;
            for (int i = 0; i < assetDefs.Count; i++)
            {
                if (assetDefs[i] != null && target.TrySetPreviewAsset(assetDefs[i])) return;
            }
        }

        void OpenAssignDefMenu()
        {
            string requiredChannel = target.Channel;
            List<SpineSkeletonDef> allDefs = DefDatabase<SpineSkeletonDef>.AllDefsListForReading;
            List<FloatMenuOption> options = [];
            for (int index = 0; index < allDefs.Count; index++)
            {
                SpineSkeletonDef candidate = allDefs[index];
                if (candidate == null) continue;
                if (!string.IsNullOrEmpty(requiredChannel) && candidate.channel != requiredChannel) continue;

                options.Add(new FloatMenuOption($"{candidate.defName} ({candidate.asset?.runtimeVersion})", () =>
                {
                    target.TryAssignSkeleton(candidate);
                }));
            }

            if (options.Count == 0)
            {
                options.Add(new FloatMenuOption($"No SpineSkeletonDef for channel '{requiredChannel}'", null));
            }

            Find.WindowStack.Add(new FloatMenu(options));
        }

        void RefreshActiveTarget(bool forceFollowCheck)
        {
            if (target.IsDefPreview)
            {
                if (activeHandles.Count > 0) activeHandles.Clear();
                return;
            }

            target.SyncHandleReference();
            float now = Time.realtimeSinceStartup;
            bool intervalElapsed = lastHandlesRefreshTime < 0f ||
                now < lastHandlesRefreshTime ||
                now - lastHandlesRefreshTime >= HandleRefreshIntervalSeconds;

            int currentSelectionHash = followMapSelection ? ComputeSelectionHash() : lastSelectedObjectHash;
            bool needFollowCheck = followMapSelection && (forceFollowCheck || currentSelectionHash != lastSelectedObjectHash || !target.IsValid);
            if (forceFollowCheck || intervalElapsed || needFollowCheck || !target.IsValid)
            {
                SkeletonUtil.GetActiveHandles(activeHandles);
                lastHandlesRefreshTime = now;
            }

            if (needFollowCheck)
            {
                lastSelectedObjectHash = currentSelectionHash;
                if (SkelInspectorTarget.TryFindSelectedMapTarget(target, activeHandles))
                {
                    return;
                }
            }

            if (!target.IsValid)
            {
                target.Clear();
                if (activeHandles.Count > 0)
                {
                    target.SetFromHandle(activeHandles[0]);
                }
            }
        }

        void SetPerfMode(bool enabled)
        {
            if (perfMode == enabled) return;

            perfMode = enabled;
            SkeletonPerfStats.InspectorEnabled = enabled;
            perfPane.Reset();
            if (!enabled && target.IsDefPreview)
            {
                activeHandles.Clear();
                lastHandlesRefreshTime = -1f;
            }
        }

        void ClearRuntimeReferences()
        {
            SkeletonPerfStats.InspectorEnabled = false;
            perfMode = false;
            perfPane.Reset();
            target.Clear();
            activeHandles.Clear();
            cachedBones.Clear();
            cachedSlots.Clear();
            lastObservedAnimator = null;
            lastSelectedObjectHash = 0;
            lastAdvanceFrame = -1;
            lastHandlesRefreshTime = -1f;
            draggingSplitter = 0;
            treePane.ResetSelection();
            previewPane.ResetForTarget();
            detailsPane.ResetBuffers();
            SkelInspectorUi.ClearTextCache();
        }

        static int ComputeSelectionHash()
        {
            if (Find.CurrentMap == null || Find.Selector == null) return 0;

            List<object> selected = Find.Selector.SelectedObjects;
            if (selected == null || selected.Count == 0) return 0;

            int hash = selected.Count;
            for (int index = 0; index < selected.Count; index++)
            {
                if (selected[index] is Thing thing)
                {
                    hash = (hash * 31) ^ thing.thingIDNumber;
                }
            }
            return hash;
        }

        static string FormatHandleOptionLabel(SkeletonHandle handle)
        {
            string kind = handle.HostKind switch
            {
                Behaviors.SkeletonHostKind.MapPawn => "Pawn",
                Behaviors.SkeletonHostKind.MapThing => "Direct",
                Behaviors.SkeletonHostKind.MapEffect => "Mote",
                Behaviors.SkeletonHostKind.Graphic => "UI",
                Behaviors.SkeletonHostKind.ExternalGraphic => "ExtUI",
                _ => "Host"
            };
            string entity = handle.Thing != null
                ? handle.Thing.LabelShortCap
                : (handle.Pawn != null ? handle.Pawn.LabelShortCap : handle.Def?.defName ?? "<Unnamed>");
            string channel = !string.IsNullOrEmpty(handle.Channel) ? $" · {handle.Channel}" : string.Empty;
            string variant = !string.IsNullOrEmpty(handle.VariantId) ? $"#{handle.VariantId}" : string.Empty;
            string defName = handle.Def != null ? $" · {handle.Def.defName}{variant}" : string.Empty;
            return $"[{kind}] {entity}{channel}{defName}";
        }
    }
}
