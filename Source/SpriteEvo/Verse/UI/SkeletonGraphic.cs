using SpriteEvo.Api;
using SpriteEvo.Behaviors;
using SpriteEvo.Rendering;
using SpriteEvo.Runtime;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityStubs.Gui;
using Verse;

namespace SpriteEvo.UI
{
    public delegate void SubmitGraphicSegment<T>(T target,
        ReadOnlySpan<GuiVertex> triangles,
        Texture2D atlas,
        SkeletonBlendMode blend,
        bool premultipliedAlpha,
        Color32 darkColor);

    public partial class SkeletonGraphic : ISkeletonController, IAnimationWaitTarget, ISkeletonPhysicsController, IDisposable, ISceneResettable
    {
        // 单批次顶点上限（16384 个三角形），防止外部 UI 框架 16-bit 索引缓冲溢出或截断。
        const int MaxVerticesPerChunk = 49152;
        // 单个三角形经矩形四边裁剪（缓冲区上限 8 顶点）最多产出 6 个三角形（18 个顶点）。
        const int MaxClippedTriangleVertices = 18;

        readonly struct AttachChainEntry
        {
            public readonly SpineSkeletonDef Def;
            public readonly string VariantId;
            public readonly Pawn Pawn;

            public AttachChainEntry(SpineSkeletonDef def, string variantId, Pawn pawn)
            {
                Def = def;
                VariantId = variantId;
                Pawn = pawn;
            }
        }

        readonly SkeletonHostKind hostKind;
        readonly bool resetOnSceneChange;
        readonly Func<bool> drawValidPredicate;
        readonly List<AttachChainEntry> attachingChain = [];
        readonly List<GuiVertex> tmpVertices = [];
        readonly List<string> tmpApparelSkins = [];
        readonly List<OverlaySkinLayer> tmpOverlayLayers = [];
        Dictionary<string, string> explicitAttachments;
        Dictionary<string, Color> explicitSlotColors;
        SkeletonAnimatorBase animator;
        BehaviorRunner behaviorRunner;
        SkeletonHandle handle;

        SkeletonAnimatorBase activeDrawAnimator;
        ISkeletonInstance activeDrawInstance;
        int activeDrawCommitSerial;
        int activeDrawGeometryVersion;
        bool isDrawing;

        SpineSkeletonDef def;
        string activeVariantId;
        SkeletonModel model;
        Pawn boundPawn;
        SkeletonFacing? facing;

        Action<int, string> completedHandlers;
        Action<int, string> eventHandlers;
        Action<SkeletonEventData> eventDataHandlers;
        Action<ISkeletonPoseContext> poseModifier;

        int bindingSerial;
        int commitSerial;
        int detachDepth;
        int lastAdvanceFrame = -1;
        bool skinExplicitlySet;
        bool timeScaleExplicitlySet;
        bool lastHorizontalWest;
        bool disposed;

        bool hasAutoBounds;
        Vector2 autoBoundsMin;
        Vector2 autoBoundsMax;

        public bool AutoAdvance { get; set; } = true;

        public bool ClipToRect { get; set; }

        public SkeletonFacing? Facing
        {
            get => facing;
            set
            {
                if (facing == value) return;

                Rot4 previousRot = ResolveBehaviorFacing();
                facing = value;
                hasAutoBounds = false;
                Rot4 nextRot = ResolveBehaviorFacing();
                UpdateHorizontalFacing(nextRot);
                // 交互式 UI 切换朝向时同步活动面，确保显示面独有事件、姿态回调与轨道迁移均命中当前朝向。
                if (!disposed && animator != null && !animator.IsDisposed)
                {
                    animator.NotifyFacingChanged(SkeletonHostUtil.ToSkeletonFacing(nextRot));
                }
                if (nextRot != previousRot)
                {
                    behaviorRunner?.NotifyFacingChanged(nextRot);
                }
            }
        }

        // 使用 RimWorld 的 Rot4 设置展示朝向，避免外部手动强转 SkeletonFacing。
        public void SetFacing(Rot4 facing)
        {
            Facing = SkeletonHostUtil.ToSkeletonFacing(facing);
        }

        public GraphicFitMode FitMode { get; set; }

        public float AutoBoundsPadding { get; set; } = -1f;

        public Vector2 ContentOffset { get; set; }

        public float ContentScale { get; set; } = 1f;

        // 原生 UI 灰度去饱和程度（0 为彩色，1 为全灰）。
        public float Grayscale { get; set; }

        public SpineSkeletonDef Def => def;

        public string ActiveVariantId => activeVariantId;

        public Pawn BoundPawn => boundPawn;

        internal SkeletonAnimatorBase Animator => animator;

        protected SkeletonAnimatorBase CurrentAnimator => animator;

        /// <summary>原生 Waylith UI 绘制后端当前是否可用；后端内部接口失效后返回 false。</summary>
        public static bool IsNativeUiAvailable => WaylithGraphicBridge.IsBackendAvailable;

        public bool HasSkeleton
        {
            get
            {
                return !disposed && animator != null && !animator.IsDisposed;
            }
        }

        [PublicApi("1.0.0-rc.1", ApiStability.Experimental)]
        public SkeletonHandle Handle => handle;

        public ISkeletonController Controller
        {
            get
            {
                if (handle == null) return null;

                return handle.Controller;
            }
        }

        public SkeletonGraphic() : this(SkeletonHostKind.Graphic, true)
        {
        }

        // 外部画布视图不随切场景自动释放，由调用方在控件销毁时显式 Dispose。
        public static SkeletonGraphic CreateExternal()
        {
            return new SkeletonGraphic(SkeletonHostKind.ExternalGraphic, false);
        }

        SkeletonGraphic(SkeletonHostKind hostKind, bool resetOnSceneChange)
        {
            this.hostKind = hostKind;
            this.resetOnSceneChange = resetOnSceneChange;
            drawValidPredicate = IsCurrentDrawValid;
        }

        bool IsCurrentDrawValid()
        {
            SkeletonAnimatorBase expectedAnimator = activeDrawAnimator;
            ISkeletonInstance expectedInstance = activeDrawInstance;
            return !disposed &&
                expectedAnimator != null &&
                expectedInstance != null &&
                ReferenceEquals(animator, expectedAnimator) &&
                !expectedAnimator.IsDisposed &&
                commitSerial == activeDrawCommitSerial &&
                expectedInstance.GeometryVersion == activeDrawGeometryVersion;
        }

        public bool TrySetSkeleton(string skeletonDefName)
        {
            return TrySetSkeleton(skeletonDefName, null, null);
        }

        public bool TrySetSkeleton(string skeletonDefName, Pawn pawn)
        {
            return TrySetSkeleton(skeletonDefName, pawn, null);
        }

        public bool TrySetSkeleton(string skeletonDefName, Pawn pawn, string variantId)
        {
            if (string.IsNullOrEmpty(skeletonDefName)) return false;

            SpineSkeletonDef skeleton = DefDatabase<SpineSkeletonDef>.GetNamedSilentFail(skeletonDefName);
            return skeleton != null && TrySetSkeleton(skeleton, pawn, variantId);
        }

        public bool TrySetSkeleton(SpineSkeletonDef skeleton)
        {
            return TrySetSkeleton(skeleton, null, null);
        }

        public bool TrySetSkeleton(SpineSkeletonDef skeleton, Pawn pawn)
        {
            return TrySetSkeleton(skeleton, pawn, null);
        }

        // 重复设置同一 Def/Variant/Pawn 保留进度；新实例失败时不破坏当前实例。
        public bool TrySetSkeleton(SpineSkeletonDef skeleton, Pawn pawn, string variantId)
        {
            if (!UnityData.IsInMainThread || disposed || detachDepth > 0 || skeleton == null) return false;

            if (!skeleton.TryResolveTargetVariantId(variantId, pawn, out string targetVariantId)) return false;

            if (def == skeleton &&
                activeVariantId == targetVariantId &&
                ReferenceEquals(boundPawn, pawn) &&
                animator != null &&
                !animator.IsDisposed && handle != null && handle.IsActive)
            {
                SkeletonHandle current = handle;
                Notify_ApparelChanged();
                return ReferenceEquals(handle, current) && current.IsActive && activeVariantId == targetVariantId;
            }

            for (int index = 0; index < attachingChain.Count; index++)
            {
                AttachChainEntry pending = attachingChain[index];
                if (pending.Def == skeleton &&
                    pending.VariantId == targetVariantId &&
                    ReferenceEquals(pending.Pawn, pawn))
                {
                    return false;
                }
            }

            int expectedBindingSerial = bindingSerial;
            int expectedCommitSerial = commitSerial;
            int expectedSceneGeneration = EvoRuntime.Hosts.SceneGeneration;
            if (!EvoRuntime.Hosts.TryCreateAnimator(skeleton, targetVariantId, true, out SkeletonAnimatorBase nextAnimator))
            {
                return false;
            }

            if (IsCommitAborted(expectedBindingSerial, expectedCommitSerial, expectedSceneGeneration))
            {
                nextAnimator.Dispose();
                return false;
            }

            try
            {
                ReleaseInstance();
            }
            catch
            {
                nextAnimator.Dispose();
                throw;
            }
            if (IsCommitAborted(expectedBindingSerial, expectedCommitSerial, expectedSceneGeneration))
            {
                nextAnimator.Dispose();
                return false;
            }

            int committedBindingSerial = ++bindingSerial;
            int committedSerial = ++commitSerial;
            bool bound = false;
            attachingChain.Add(new AttachChainEntry(skeleton, targetVariantId, pawn));
            try
            {
                animator = nextAnimator;
                def = skeleton;
                activeVariantId = targetVariantId;
                model = nextAnimator.Model;
                boundPawn = pawn;
                lastAdvanceFrame = -1;
                hasAutoBounds = false;
                skinExplicitlySet = false;
                timeScaleExplicitlySet = false;
                lastHorizontalWest = false;
                Rot4 initialFacing = ResolveBehaviorFacing();
                UpdateHorizontalFacing(initialFacing);
                nextAnimator.NotifyFacingChanged(SkeletonHostUtil.ToSkeletonFacing(initialFacing));

                nextAnimator.AnimationCompleted += Notify_AnimationCompleted;
                nextAnimator.AnimationEvent += Notify_AnimationEvent;
                nextAnimator.AnimationEventData += Notify_AnimationEventData;
                SkeletonHostUtil.ApplyApparelSkins(pawn, skeleton, targetVariantId, nextAnimator, tmpApparelSkins);

                if (IsCommitAborted(committedBindingSerial, committedSerial, expectedSceneGeneration) || !ReferenceEquals(animator, nextAnimator) || disposed) return false;

                SkeletonHandle nextHandle = new(hostKind, skeleton, targetVariantId, null, pawn, pawn, this);
                handle = nextHandle;

                BehaviorContext context = new(this, skeleton, targetVariantId, hostKind, pawn, pawn, false, ResolveBehaviorFacing());
                BehaviorRunner nextRunner = BehaviorRunner.TryCreate(context, skeleton.behaviors);
                if (IsCommitAborted(committedBindingSerial, committedSerial, expectedSceneGeneration) ||
                    !ReferenceEquals(handle, nextHandle) ||
                    animator == null ||
                    animator.IsDisposed ||
                    disposed)
                {
                    return false;
                }

                if (nextRunner != null)
                {
                    behaviorRunner = nextRunner;
                    nextRunner.Attach();
                }

                if (IsCommitAborted(committedBindingSerial, committedSerial, expectedSceneGeneration) ||
                    !ReferenceEquals(handle, nextHandle) ||
                    animator == null ||
                    animator.IsDisposed ||
                    disposed)
                {
                    return false;
                }

                nextHandle.MarkActive();
                EvoRuntime.Hosts.RegisterGraphicHandle(nextHandle);
                if (resetOnSceneChange)
                {
                    EvoRuntime.Hosts.RegisterSceneResettable(this);
                }

                bound = true;
                return true;
            }
            finally
            {
                attachingChain.RemoveAt(attachingChain.Count - 1);
                if (!bound && bindingSerial == committedBindingSerial && ReferenceEquals(animator, nextAnimator))
                {
                    ReleaseInstance();
                }
            }
        }

        public bool TrySetVariant(string variantId)
        {
            return TrySetVariant(variantId, true);
        }

        public bool TrySetVariant(string variantId, bool preserveTracks)
        {
            if (!UnityData.IsInMainThread || disposed || detachDepth > 0 || def == null || animator == null || animator.IsDisposed || handle == null || !handle.IsActive || string.IsNullOrEmpty(variantId))
            {
                return false;
            }

            if (def.ResolveVariant(variantId) == null) return false;

            if (activeVariantId == variantId) return true;

            return TrySwapAnimatorInPlace(variantId, preserveTracks, true);
        }

        bool TrySwapAnimatorInPlace(string targetVariantId, bool preserveTracks, bool notifyVariantChanged)
        {
            if (!UnityData.IsInMainThread || disposed || detachDepth > 0 || def == null || animator == null || animator.IsDisposed || handle == null || !handle.IsActive)
            {
                return false;
            }

            int expectedBindingSerial = bindingSerial;
            int expectedCommitSerial = commitSerial;
            int expectedSceneGeneration = EvoRuntime.Hosts.SceneGeneration;
            if (!EvoRuntime.Hosts.TryCreateAnimator(def, targetVariantId, false, out SkeletonAnimatorBase nextAnimator))
            {
                return false;
            }

            if (IsCommitAborted(expectedBindingSerial, expectedCommitSerial, expectedSceneGeneration) || animator == null || animator.IsDisposed)
            {
                nextAnimator.Dispose();
                return false;
            }

            int swapSerial = ++commitSerial;
            string previousVariantId = activeVariantId;
            SkeletonAnimatorBase previousAnimator = animator;
            bool committed = false;
            bool keepSkin = skinExplicitlySet;
            try
            {
                if (skinExplicitlySet)
                {
                    string previousSkin = previousAnimator.CurrentSkin;
                    if (string.IsNullOrEmpty(previousSkin) ||
                        (nextAnimator.CurrentSkin != previousSkin && !nextAnimator.SetSkin(previousSkin)))
                    {
                        keepSkin = false;
                    }
                }

                tmpOverlayLayers.Clear();
                previousAnimator.GetOverlaySkinLayers(tmpOverlayLayers);
                for (int index = 0; index < tmpOverlayLayers.Count; index++)
                {
                    OverlaySkinLayer layer = tmpOverlayLayers[index];
                    nextAnimator.SetOverlaySkin(layer.Key, layer.Skin, layer.Order);
                }
                tmpOverlayLayers.Clear();

                if (timeScaleExplicitlySet)
                {
                    nextAnimator.SetTimeScale(previousAnimator.TimeScale);
                }
                nextAnimator.SetColor(previousAnimator.Color);
                nextAnimator.SetFlipX(previousAnimator.FlipX);
                nextAnimator.SetPhysicsWind(previousAnimator.PhysicsWind);
                nextAnimator.SetPhysicsGravity(previousAnimator.PhysicsGravity);
                nextAnimator.SetPhysicsMixScale(previousAnimator.PhysicsMixScale);
                ReplayExplicitSlotOverrides(nextAnimator, out List<string> attachments, out List<string> colors);
                List<string> external = ReplayExplicitExternalAttachments(nextAnimator);
                SkeletonHostUtil.ApplyApparelSkins(boundPawn, def, targetVariantId, nextAnimator, tmpApparelSkins);
                if (poseModifier != null)
                {
                    nextAnimator.SetPoseModifier(poseModifier);
                }
                nextAnimator.NotifyFacingChanged(SkeletonHostUtil.ToSkeletonFacing(ResolveBehaviorFacing()));
                if (preserveTracks)
                {
                    SkeletonCompState.MigrateTracks(previousAnimator, nextAnimator, def, targetVariantId);
                }

                if (IsCommitAborted(expectedBindingSerial, swapSerial, expectedSceneGeneration) || !ReferenceEquals(animator, previousAnimator)) return false;

                previousAnimator.AnimationCompleted -= Notify_AnimationCompleted;
                previousAnimator.AnimationEvent -= Notify_AnimationEvent;
                previousAnimator.AnimationEventData -= Notify_AnimationEventData;
                nextAnimator.AnimationCompleted += Notify_AnimationCompleted;
                nextAnimator.AnimationEvent += Notify_AnimationEvent;
                nextAnimator.AnimationEventData += Notify_AnimationEventData;

                animator = nextAnimator;
                committed = true;
                activeVariantId = targetVariantId;
                model = nextAnimator.Model;
                hasAutoBounds = false;
                Rot4 initialFacing = ResolveBehaviorFacing();
                UpdateHorizontalFacing(initialFacing);
                nextAnimator.NotifyFacingChanged(SkeletonHostUtil.ToSkeletonFacing(initialFacing));
                if (handle != null)
                {
                    handle.VariantId = targetVariantId;
                }
                skinExplicitlySet = keepSkin;
                if (attachments != null)
                {
                    foreach (string slot in attachments)
                    {
                        explicitAttachments.Remove(slot);
                    }
                }
                if (colors != null)
                {
                    foreach (string slot in colors)
                    {
                        explicitSlotColors.Remove(slot);
                    }
                }
                if (external != null)
                {
                    foreach (string slot in external)
                    {
                        RemoveExplicitExternalAttachment(slot);
                    }
                }
            }
            finally
            {
                tmpOverlayLayers.Clear();
                if (committed)
                {
                    previousAnimator.Dispose();
                    SkeletonControllerExtensions.CancelUnmigratedWaitersForController(this);
                }
                else
                {
                    nextAnimator.AnimationCompleted -= Notify_AnimationCompleted;
                    nextAnimator.AnimationEvent -= Notify_AnimationEvent;
                    nextAnimator.AnimationEventData -= Notify_AnimationEventData;
                    nextAnimator.Dispose();
                }
            }

            if (IsCommitAborted(expectedBindingSerial, swapSerial, expectedSceneGeneration)) return false;
            if (notifyVariantChanged)
            {
                behaviorRunner?.NotifyVariantChanged(previousVariantId, targetVariantId);
            }
            return bindingSerial == expectedBindingSerial && commitSerial == swapSerial && !disposed;
        }

        internal void RefreshForLiveDefEdit(bool structural)
        {
            if (!UnityData.IsInMainThread || disposed || detachDepth > 0 || def == null) return;

            if (structural && animator != null && !animator.IsDisposed && handle != null && handle.IsActive)
            {
                if (TrySwapAnimatorInPlace(activeVariantId, true, false))
                {
                    return;
                }
            }

            hasAutoBounds = false;
            UpdateHorizontalFacing(ResolveBehaviorFacing());
        }

        public void ClearSkeleton()
        {
            if (!UnityData.IsInMainThread) return;

            bindingSerial++;
            commitSerial++;
            ReleaseInstance();
        }

        public bool Play(string animationName, bool loop)
        {
            return SetAnimation(0, animationName, loop);
        }

        public bool Queue(string animationName, bool loop)
        {
            return Queue(animationName, loop, 0f);
        }

        public bool Queue(string animationName, bool loop, float delay)
        {
            return AddAnimation(0, animationName, loop, delay);
        }

        public void Notify_ApparelChanged()
        {
            if (UnityData.IsInMainThread && !disposed && animator != null && !animator.IsDisposed)
            {
                hasAutoBounds = false;
                SkeletonHostUtil.ApplyApparelSkins(boundPawn, def, activeVariantId, animator, tmpApparelSkins);
            }
        }

        public void ResetAutoBoundsCache()
        {
            hasAutoBounds = false;
        }

        public bool TriggerAction(string actionId)
        {
            return TriggerAction(new SkeletonAction(actionId));
        }

        public bool TriggerAction(in SkeletonAction action)
        {
            if (!UnityData.IsInMainThread || disposed || animator == null || animator.IsDisposed || behaviorRunner == null)
            {
                return false;
            }

            return behaviorRunner.TriggerAction(in action);
        }

        // 同一渲染帧内重复调用仅推进一次；返回是否在本帧实际执行了推进。
        public bool Advance(float deltaSeconds)
        {
            if (!UnityData.IsInMainThread || disposed || animator == null || animator.IsDisposed || !float.IsFinite(deltaSeconds) || deltaSeconds <= 0f)
            {
                return false;
            }

            int frame = Time.frameCount;
            if (lastAdvanceFrame == frame) return false;

            lastAdvanceFrame = frame;
            BehaviorRunner runner = behaviorRunner;
            // 与地图宿主一致：先执行行为 Tick（允许切轨/切变体/调倍速），再推进当前动画器。
            runner?.Tick(deltaSeconds);
            if (disposed || !ReferenceEquals(behaviorRunner, runner)) return true;

            SkeletonAnimatorBase activeAnimator = animator;
            if (activeAnimator == null || activeAnimator.IsDisposed) return true;
            activeAnimator.Advance(deltaSeconds);

            return true;
        }

        public void Draw(Rect rect)
        {
            Draw(rect, Color.white, ClipToRect);
        }

        public void Draw(Rect rect, Color tint)
        {
            Draw(rect, tint, ClipToRect);
        }

        public virtual void Draw(Rect rect, Color tint, bool clipToRect)
        {
            DrawNative<object>(rect, tint, clipToRect, null, null);
        }

        /// <summary>绘制到原生 Waylith UI，并按材质段回调解析自定义着色器与 uniform；回调返回 false 或空着色器时该段自动回退到内置着色器。</summary>
        public virtual void Draw<T>(Rect rect, Color tint, bool clipToRect, T state, ResolveGraphicMaterial<T> resolveMaterial)
        {
            DrawNative(rect, tint, clipToRect, state, resolveMaterial);
        }

        void DrawNative<T>(Rect rect, Color tint, bool clipToRect, T state, ResolveGraphicMaterial<T> resolveMaterial)
        {
            if (isDrawing || Event.current == null || Event.current.type != EventType.Repaint) return;

            isDrawing = true;
            try
            {
                Rect localFrame = new(-rect.width * 0.5f, -rect.height * 0.5f, rect.width, rect.height);
                if (!TryPrepareFrame(in localFrame, 100f, out SkeletonAnimatorBase currentAnimator, out ISkeletonInstance currentInstance, out SkeletonModel currentModel, out Vector2 origin, out Vector2 scale))
                {
                    return;
                }

                activeDrawAnimator = currentAnimator;
                activeDrawInstance = currentInstance;
                activeDrawCommitSerial = commitSerial;
                activeDrawGeometryVersion = currentInstance.GeometryVersion;
                try
                {
                    Color32 skeletonColor = currentModel.MeshRender.SkeletonColor ?? new Color32(255, 255, 255, 255);
                    WaylithGraphicBridge.DrawInstance(currentInstance, skeletonColor, in rect, in origin, in scale, tint, clipToRect, Grayscale, state, resolveMaterial, drawValidPredicate);
                }
                finally
                {
                    activeDrawAnimator = null;
                    activeDrawInstance = null;
                }
            }
            finally
            {
                isDrawing = false;
            }
        }

        // 顶点切片为复用缓冲，必须在回调内同步消费且不可对同一视图递归调用；按暗色连续段提交以支持 Tint Black。
        public virtual void SubmitGeometry<T>(Rect localRect, float referencePixelsPerUnit, T target, SubmitGraphicSegment<T> submit)
        {
            if (isDrawing || submit == null) return;

            isDrawing = true;
            try
            {
                if (!TryPrepareFrame(in localRect, referencePixelsPerUnit, out SkeletonAnimatorBase currentAnimator, out ISkeletonInstance currentInstance, out SkeletonModel currentModel, out Vector2 origin, out Vector2 scale))
                {
                    return;
                }

                int expectedCommitSerial = commitSerial;
                int expectedGeometryVersion = currentInstance.GeometryVersion;
                Color32 light = currentModel.MeshRender.SkeletonColor ?? new Color32(255, 255, 255, 255);
                Color baseTint = (Color)light * currentInstance.Color;
                Color premultipliedTint = SkeletonColorMath.Premultiply(in baseTint);
                Span<GuiVertex> triangle = stackalloc GuiVertex[3];
                bool clipToRect = ClipToRect;

                int segmentCount = currentInstance.SegmentCount;
                for (int segIndex = 0; segIndex < segmentCount; segIndex++)
                {
                    if (disposed ||
                        commitSerial != expectedCommitSerial ||
                        !ReferenceEquals(animator, currentAnimator) ||
                        currentAnimator.IsDisposed ||
                        currentInstance.GeometryVersion != expectedGeometryVersion)
                    {
                        return;
                    }

                    SkeletonDrawSegment segment = currentInstance.GetSegment(segIndex);
                    int usableIndices = segment.Indices.Count - (segment.Indices.Count % 3);
                    if (usableIndices <= 0 || segment.Texture == null) continue;

                    bool pma = segment.PremultipliedAlpha;
                    Color segmentTint = pma ? premultipliedTint : baseTint;
                    List<Vector2> positions = segment.Positions;
                    List<Vector2> uvs = segment.UVs;
                    List<Color32> colors = segment.Colors;
                    List<Color32> darkColors = segment.HasDarkColor ? segment.DarkColors : null;
                    List<int> indices = segment.Indices;
                    int vertexCount = positions.Count;
                    if (uvs.Count < vertexCount || colors.Count < vertexCount) continue;
                    bool hasDarkList = darkColors != null && darkColors.Count >= vertexCount;

                    tmpVertices.Clear();
                    tmpVertices.EnsureCapacity(Math.Min(usableIndices, MaxVerticesPerChunk));
                    int nextTriangleMaxVertices = clipToRect ? MaxClippedTriangleVertices : 3;
                    Color32 runDark = default;
                    bool hasRun = false;

                    for (int offset = 0; offset < usableIndices; offset += 3)
                    {
                        int i0 = indices[offset];
                        int i1 = indices[offset + 1];
                        int i2 = indices[offset + 2];
                        if ((uint)i0 >= (uint)vertexCount ||
                            (uint)i1 >= (uint)vertexCount ||
                            (uint)i2 >= (uint)vertexCount)
                        {
                            continue;
                        }

                        Color32 triDark = hasDarkList ? SkeletonGraphicLayout.MultiplyDarkRgb(darkColors[i0], in baseTint) : default;
                        bool darkChanged = hasRun && (runDark.r != triDark.r || runDark.g != triDark.g || runDark.b != triDark.b);
                        if ((darkChanged || tmpVertices.Count + nextTriangleMaxVertices > MaxVerticesPerChunk) && tmpVertices.Count > 0)
                        {
                            submit(target, CollectionsMarshal.AsSpan(tmpVertices), segment.Texture, segment.BlendMode, pma, runDark);
                            tmpVertices.Clear();
                            if (disposed ||
                                commitSerial != expectedCommitSerial ||
                                !ReferenceEquals(animator, currentAnimator) ||
                                currentAnimator.IsDisposed ||
                                currentInstance.GeometryVersion != expectedGeometryVersion)
                            {
                                return;
                            }
                        }

                        if (!hasRun || darkChanged)
                        {
                            runDark = triDark;
                            hasRun = true;
                        }

                        FillVertex(ref triangle[0], positions[i0], uvs[i0], colors[i0], in origin, in scale, in segmentTint);
                        FillVertex(ref triangle[1], positions[i1], uvs[i1], colors[i1], in origin, in scale, in segmentTint);
                        FillVertex(ref triangle[2], positions[i2], uvs[i2], colors[i2], in origin, in scale, in segmentTint);

                        if (clipToRect)
                        {
                            SkeletonGraphicLayout.AppendClippedTriangle(tmpVertices, in localRect, triangle);
                        }
                        else
                        {
                            tmpVertices.Add(triangle[0]);
                            tmpVertices.Add(triangle[1]);
                            tmpVertices.Add(triangle[2]);
                        }
                    }

                    if (tmpVertices.Count == 0) continue;

                    submit(target, CollectionsMarshal.AsSpan(tmpVertices), segment.Texture, segment.BlendMode, pma, runDark);
                }
            }
            finally
            {
                tmpVertices.Clear();
                isDrawing = false;
            }
        }

        // 场景切换自动释放实例前的通知钩子，供子类清理附加状态。
        protected virtual void OnSceneChanged()
        {
        }

        void ISceneResettable.ReleaseForSceneChange()
        {
            bindingSerial++;
            commitSerial++;
            try
            {
                OnSceneChanged();
            }
            finally
            {
                ReleaseInstance();
            }
        }

        public void Dispose()
        {
            if (disposed) return;

            disposed = true;
            bindingSerial++;
            commitSerial++;
            try
            {
                ReleaseInstance();
            }
            finally
            {
                completedHandlers = null;
                eventHandlers = null;
                eventDataHandlers = null;
            }
            tmpVertices.Clear();
            tmpApparelSkins.Clear();
            tmpOverlayLayers.Clear();
        }

        #region ISkeletonController 公开转发

        bool IAnimationWaitTarget.CanWaitForAnimation => CanControlMainThread;

        string IAnimationWaitTarget.NormalizeAnimationName(string animationName)
        {
            return CanControlMainThread ? animator.NormalizeAnimationName(animationName) : animationName;
        }

        bool CanControlMainThread
        {
            get
            {
                return UnityData.IsInMainThread && !disposed && animator != null && !animator.IsDisposed;
            }
        }

        public string CurrentSkin => !disposed && animator != null ? animator.CurrentSkin : null;
        public string CurrentAnimation => CanControlMainThread ? animator.CurrentAnimation : null;
        public bool CurrentLoop => CanControlMainThread && animator.CurrentLoop;
        public float TimeScale => !disposed && animator != null ? animator.TimeScale : 0f;
        public Color Color => !disposed && animator != null ? animator.Color : Color.white;
        public bool FlipX => !disposed && animator != null && animator.FlipX;

        public event Action<int, string> AnimationCompleted
        {
            add => completedHandlers += value;
            remove => completedHandlers -= value;
        }

        public event Action<int, string> AnimationEvent
        {
            add => eventHandlers += value;
            remove => eventHandlers -= value;
        }

        public event Action<SkeletonEventData> AnimationEventData
        {
            add => eventDataHandlers += value;
            remove => eventDataHandlers -= value;
        }

        public bool SetAnimation(string animationName, bool loop) => CanControlMainThread && animator.SetAnimation(animationName, loop);
        public bool SetAnimation(int track, string animationName, bool loop) => CanControlMainThread && animator.SetAnimation(track, animationName, loop);
        public bool SetAnimation(int track, string animationName, bool loop, float mixDuration) => CanControlMainThread && animator.SetAnimation(track, animationName, loop, mixDuration);
        public bool AddAnimation(int track, string animationName, bool loop, float delay) => CanControlMainThread && animator.AddAnimation(track, animationName, loop, delay);
        public bool AddAnimation(int track, string animationName, bool loop, float delay, float mixDuration) => CanControlMainThread && animator.AddAnimation(track, animationName, loop, delay, mixDuration);
        public bool SetEmptyAnimation(int track, float mixDuration) => CanControlMainThread && animator.SetEmptyAnimation(track, mixDuration);
        public bool AddEmptyAnimation(int track, float mixDuration, float delay) => CanControlMainThread && animator.AddEmptyAnimation(track, mixDuration, delay);
        public string GetAnimation(int track) => CanControlMainThread ? animator.GetAnimation(track) : null;
        public bool GetLoop(int track) => CanControlMainThread && animator.GetLoop(track);
        public bool HasAnimation(string animationName) => CanControlMainThread && animator.HasAnimation(animationName);
        public bool HasSkin(string skinName) => CanControlMainThread && animator.HasSkin(skinName);
        public bool HasSlot(string slotName) => CanControlMainThread && animator.HasSlot(slotName);
        public bool HasAttachment(string slotName, string attachmentName) => CanControlMainThread && animator.HasAttachment(slotName, attachmentName);

        public bool TryGetAnimationDuration(string animationName, out float duration)
        {
            if (!CanControlMainThread)
            {
                duration = 0f;
                return false;
            }
            return animator.TryGetAnimationDuration(animationName, out duration);
        }

        public bool TryGetEventTime(string animationName, string eventName, out float time)
        {
            if (!CanControlMainThread)
            {
                time = 0f;
                return false;
            }
            return animator.TryGetEventTime(animationName, eventName, out time);
        }

        public bool SetTrackTimeScale(int track, float timeScale) => CanControlMainThread && animator.SetTrackTimeScale(track, timeScale);
        public bool SetTrackTime(int track, float trackTime) => CanControlMainThread && animator.SetTrackTime(track, trackTime);
        public bool TryGetTrackTime(int track, out float trackTime)
        {
            if (!CanControlMainThread)
            {
                trackTime = 0f;
                return false;
            }
            return animator.TryGetTrackTime(track, out trackTime);
        }
        public bool SetTrackAlpha(int track, float alpha) => CanControlMainThread && animator.SetTrackAlpha(track, alpha);
        public bool ClearTrack(int track) => CanControlMainThread && animator.ClearTrack(track);

        public bool TryGetBoneLocalPosition(string boneName, out Vector2 position)
        {
            if (!CanControlMainThread)
            {
                position = Vector2.zero;
                return false;
            }
            return animator.TryGetBoneLocalPosition(boneName, out position);
        }

        public void SetPoseModifier(Action<ISkeletonPoseContext> modifier)
        {
            if (!UnityData.IsInMainThread || disposed) return;
            poseModifier = modifier;
            if (CanControlMainThread) animator.SetPoseModifier(modifier);
        }

        public void InvalidatePose()
        {
            if (CanControlMainThread) animator.InvalidatePose();
        }

        public bool TryGetBoneLocalTransform(string boneName, out SkeletonBoneTransform transform)
        {
            if (!CanControlMainThread)
            {
                transform = default;
                return false;
            }
            return animator.TryGetBoneLocalTransform(boneName, out transform);
        }

        public bool SetSkin(string skinName)
        {
            if (!CanControlMainThread || !animator.SetSkin(skinName)) return false;
            skinExplicitlySet = true;
            hasAutoBounds = false;
            return true;
        }

        public bool SetOverlaySkin(string layerKey, string skinName)
        {
            return SetOverlaySkin(layerKey, skinName, 0);
        }

        public bool SetOverlaySkin(string layerKey, string skinName, int order)
        {
            if (!CanControlMainThread || !animator.SetOverlaySkin(layerKey, skinName, order)) return false;
            hasAutoBounds = false;
            return true;
        }

        public bool ClearOverlaySkin(string layerKey)
        {
            if (!CanControlMainThread || !animator.ClearOverlaySkin(layerKey)) return false;
            hasAutoBounds = false;
            return true;
        }

        public string GetOverlaySkin(string layerKey) => CanControlMainThread ? animator.GetOverlaySkin(layerKey) : null;

        public void GetOverlaySkinLayers(List<OverlaySkinLayer> results)
        {
            if (results == null) return;
            if (CanControlMainThread)
            {
                animator.GetOverlaySkinLayers(results);
                return;
            }
            results.Clear();
        }

        public bool SetAttachment(string slotName, string attachmentName)
        {
            if (!CanControlMainThread || !animator.SetAttachment(slotName, attachmentName)) return false;
            RemoveExplicitExternalAttachment(slotName);
            explicitAttachments ??= [];
            explicitAttachments[slotName] = attachmentName;
            hasAutoBounds = false;
            return true;
        }

        public bool SetSlotColor(string slotName, Color color)
        {
            if (!CanControlMainThread || !SkeletonHostUtil.IsFiniteColor(color) || !animator.SetSlotColor(slotName, color)) return false;
            explicitSlotColors ??= [];
            explicitSlotColors[slotName] = color;
            return true;
        }

        public bool ClearSlotColor(string slotName)
        {
            if (!CanControlMainThread || !animator.ClearSlotColor(slotName)) return false;
            explicitSlotColors?.Remove(slotName);
            return true;
        }

        public bool SetTimeScale(float value)
        {
            if (!CanControlMainThread || !float.IsFinite(value) || value < 0f || !animator.SetTimeScale(value)) return false;
            timeScaleExplicitlySet = true;
            return true;
        }

        public bool SetColor(Color color) => CanControlMainThread && animator.SetColor(color);
        public bool SetFlipX(bool flipX) => CanControlMainThread && animator.SetFlipX(flipX);

        #endregion

        bool IsCommitAborted(int expectedBindingSerial, int expectedCommitSerial, int expectedSceneGeneration)
        {
            return bindingSerial != expectedBindingSerial ||
                commitSerial != expectedCommitSerial ||
                disposed ||
                EvoRuntime.Hosts.IsClearing ||
                (resetOnSceneChange && EvoRuntime.Hosts.SceneGeneration != expectedSceneGeneration);
        }

        Rot4 ResolveBehaviorFacing()
        {
            SkeletonFacing effective = facing ?? (animator != null && !animator.IsDisposed ? animator.CurrentFacing : SkeletonFacing.South);
            return new Rot4((int)effective & 3);
        }

        void UpdateHorizontalFacing(Rot4 rot)
        {
            HorizontalFlipMode mode = def != null ? def.ResolveFlipMode(activeVariantId) : HorizontalFlipMode.None;
            SkeletonHostUtil.UpdateHorizontalFacing(mode, rot, ref lastHorizontalWest);
        }

        void ReplayExplicitSlotOverrides(SkeletonAnimatorBase targetAnimator, out List<string> attachments, out List<string> colors)
        {
            attachments = null;
            colors = null;
            if (explicitAttachments != null && explicitAttachments.Count > 0)
            {
                foreach (KeyValuePair<string, string> pair in explicitAttachments)
                {
                    if (!targetAnimator.SetAttachment(pair.Key, pair.Value))
                    {
                        attachments ??= [];
                        attachments.Add(pair.Key);
                    }
                }
            }

            if (explicitSlotColors != null && explicitSlotColors.Count > 0)
            {
                foreach (KeyValuePair<string, Color> pair in explicitSlotColors)
                {
                    if (!SkeletonHostUtil.IsFiniteColor(pair.Value) || !targetAnimator.SetSlotColor(pair.Key, pair.Value))
                    {
                        colors ??= [];
                        colors.Add(pair.Key);
                    }
                }
            }
        }

        bool TryPrepareFrame(
            in Rect localRect,
            float referencePixelsPerUnit,
            out SkeletonAnimatorBase currentAnimator,
            out ISkeletonInstance currentInstance,
            out SkeletonModel currentModel,
            out Vector2 origin,
            out Vector2 scale)
        {
            currentAnimator = null;
            currentInstance = null;
            currentModel = null;
            origin = Vector2.zero;
            scale = Vector2.one;
            if (!UnityData.IsInMainThread || disposed || localRect.width <= 0f || localRect.height <= 0f)
            {
                return false;
            }

            if (AutoAdvance)
            {
                Advance(Time.deltaTime);
                if (disposed) return false;
            }

            SkeletonAnimatorBase liveAnimator = animator;
            SkeletonModel liveModel = model;
            if (liveAnimator == null || liveAnimator.IsDisposed || def == null || liveModel == null)
            {
                return false;
            }

            ISkeletonInstance liveInstance = liveAnimator.PrepareGraphicInstance(Facing);
            if (liveInstance == null || disposed || !ReferenceEquals(animator, liveAnimator) || liveAnimator.IsDisposed || def == null)
            {
                return false;
            }

            Rot4 effectiveRot = ResolveBehaviorFacing();
            UpdateHorizontalFacing(effectiveRot);
            HorizontalFlipMode flipMode = def.ResolveFlipMode(activeVariantId);
            bool effectiveFlipX = SkeletonHostUtil.GetEffectiveFlipX(flipMode, effectiveRot, liveInstance.FlipX, lastHorizontalWest);

            SkeletonGraphicOptions uiOptions = liveModel.Graphic;
            SkeletonGraphicLayout.ComputeTransform(
                liveInstance,
                in uiOptions,
                in localRect,
                referencePixelsPerUnit,
                FitMode,
                AutoBoundsPadding,
                ContentOffset,
                ContentScale,
                effectiveFlipX,
                ref hasAutoBounds,
                ref autoBoundsMin,
                ref autoBoundsMax,
                out origin,
                out scale);

            currentAnimator = liveAnimator;
            currentInstance = liveInstance;
            currentModel = liveModel;
            return true;
        }

        static void FillVertex(
            ref GuiVertex dst,
            Vector2 pos,
            Vector2 uv,
            Color32 color,
            in Vector2 origin,
            in Vector2 scale,
            in Color segmentTint)
        {
            dst = new GuiVertex
            {
                position = SkeletonGraphicLayout.SkeletonToLocal(in pos, in origin, in scale),
                uv = uv,
                color = SkeletonGraphicLayout.MultiplyColor(color, in segmentTint)
            };
        }

        void Notify_AnimationCompleted(int track, string animationName)
        {
            int expectedBinding = bindingSerial;
            int expectedCommit = commitSerial;
            Action<int, string> handlers = completedHandlers;
            behaviorRunner?.NotifyAnimationCompleted(track, animationName);
            if (disposed || bindingSerial != expectedBinding || commitSerial != expectedCommit) return;

            SafeEventDispatch.Invoke(
                handlers,
                nameof(SkeletonGraphic),
                track,
                animationName,
                (Self: this, Binding: expectedBinding, Commit: expectedCommit),
                static state => !state.Self.disposed && state.Self.bindingSerial == state.Binding && state.Self.commitSerial == state.Commit);
        }

        void Notify_AnimationEvent(int track, string eventName)
        {
            if (disposed) return;

            int expectedBinding = bindingSerial;
            int expectedCommit = commitSerial;
            SafeEventDispatch.Invoke(
                eventHandlers,
                nameof(SkeletonGraphic),
                track,
                eventName,
                (Self: this, Binding: expectedBinding, Commit: expectedCommit),
                static state => !state.Self.disposed && state.Self.bindingSerial == state.Binding && state.Self.commitSerial == state.Commit);
        }

        void Notify_AnimationEventData(SkeletonEventData eventData)
        {
            int expectedBinding = bindingSerial;
            int expectedCommit = commitSerial;
            Action<SkeletonEventData> handlers = eventDataHandlers;
            behaviorRunner?.NotifyAnimationEvent(in eventData);
            if (disposed || bindingSerial != expectedBinding || commitSerial != expectedCommit) return;

            SafeEventDispatch.Invoke(
                handlers,
                nameof(SkeletonGraphic),
                in eventData,
                (Self: this, Binding: expectedBinding, Commit: expectedCommit),
                static state => !state.Self.disposed && state.Self.bindingSerial == state.Binding && state.Self.commitSerial == state.Commit);
        }

        public float PhysicsWind => CanControlMainThread ? animator.PhysicsWind : 0f;

        public float PhysicsGravity => CanControlMainThread ? animator.PhysicsGravity : 0f;

        public float PhysicsMixScale => CanControlMainThread ? animator.PhysicsMixScale : 1f;

        public void PhysicsTranslate(Vector2 delta)
        {
            if (CanControlMainThread)
            {
                animator.PhysicsTranslate(delta);
            }
        }

        public void PhysicsRotate(Vector2 center, float degrees)
        {
            if (CanControlMainThread)
            {
                animator.PhysicsRotate(center, degrees);
            }
        }

        public void ResetPhysics()
        {
            if (CanControlMainThread)
            {
                animator.ResetPhysics();
            }
        }

        public void SetPhysicsWind(float windOffset)
        {
            if (CanControlMainThread)
            {
                animator.SetPhysicsWind(windOffset);
            }
        }

        public void SetPhysicsGravity(float gravityOffset)
        {
            if (CanControlMainThread)
            {
                animator.SetPhysicsGravity(gravityOffset);
            }
        }

        public void SetPhysicsMixScale(float mixScale)
        {
            if (CanControlMainThread)
            {
                animator.SetPhysicsMixScale(mixScale);
            }
        }

        void ReleaseInstance()
        {
            if (resetOnSceneChange)
            {
                EvoRuntime.Hosts.UnregisterSceneResettable(this);
            }

            SkeletonHandle oldHandle = handle;
            BehaviorRunner oldRunner = behaviorRunner;
            SkeletonAnimatorBase oldAnimator = animator;
            handle = null;
            behaviorRunner = null;
            animator = null;
            def = null;
            activeVariantId = null;
            model = null;
            boundPawn = null;
            lastAdvanceFrame = -1;
            hasAutoBounds = false;
            skinExplicitlySet = false;
            timeScaleExplicitlySet = false;
            lastHorizontalWest = false;
            poseModifier = null;
            explicitAttachments?.Clear();
            explicitSlotColors?.Clear();
            if (oldHandle != null)
            {
                EvoRuntime.Hosts.UnregisterGraphicHandle(oldHandle);
            }

            if (oldAnimator != null)
            {
                oldAnimator.AnimationCompleted -= Notify_AnimationCompleted;
                oldAnimator.AnimationEvent -= Notify_AnimationEvent;
                oldAnimator.AnimationEventData -= Notify_AnimationEventData;
            }

            detachDepth++;
            try
            {
                try
                {
                    oldHandle?.MarkDisposed();
                }
                finally
                {
                    try
                    {
                        SkeletonControllerExtensions.CancelWaitersForController(this);
                    }
                    finally
                    {
                        oldRunner?.Detach();
                    }
                }
            }
            finally
            {
                try
                {
                    oldAnimator?.Dispose();
                }
                finally
                {
                    detachDepth--;
                    ClearExplicitExternalAttachments();
                }
            }
        }
    }
}
