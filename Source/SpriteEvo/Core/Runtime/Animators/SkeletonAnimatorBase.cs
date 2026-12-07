using SpriteEvo.Assets;
using SpriteEvo.Profiler;
using SpriteEvo.Rendering;
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Verse;

namespace SpriteEvo.Runtime
{
    public abstract class SkeletonAnimatorBase : ISkeletonController, IAnimationWaitTarget, ISkeletonPhysicsController, IDisposable
    {
        static readonly List<int> tmpSourceTracks = [];
        static readonly List<int> tmpTargetTracks = [];

        AssetLoadService assetLoadService;
        Action<int, string> completedHandlers;
        Action<int, string> eventHandlers;
        Action<SkeletonEventData> eventDataHandlers;
        bool? strictValidationOverride;
        bool disposed;

        public SkeletonModel Model { get; private set; }

        protected bool EffectiveStrictValidation => strictValidationOverride ?? (Model != null && Model.Instance.StrictValidation);

        public SkeletonFacing CurrentFacing { get; protected set; } = SkeletonFacing.South;

        public bool IsDisposed => disposed;

        bool IAnimationWaitTarget.CanWaitForAnimation => !disposed;

        public virtual string NormalizeAnimationName(string animationName)
        {
            return animationName;
        }

        protected virtual ISkeletonInstance ActiveInspectInstance => null;

        internal virtual SkeletonAppearanceState LiveAppearance => null;

        internal void SyncExplicitAppearanceFlags(bool skinExplicit, bool timeScaleExplicit)
        {
            SkeletonAppearanceState live = LiveAppearance;
            if (live == null) return;

            live.BaseSkinExplicit = skinExplicit;
            live.TimeScaleExplicit = timeScaleExplicit;
        }

        public int ActiveSegmentCount => !disposed && ActiveInspectInstance != null ? ActiveInspectInstance.SegmentCount : 0;

        /// <summary>只读统计当前已构建分段中的三角形总数，不触发几何重建。</summary>
        public int ActiveTriangleCount
        {
            get
            {
                if (disposed) return 0;

                ISkeletonInstance active = ActiveInspectInstance;
                if (active == null) return 0;

                int total = 0;
                int segmentCount = active.SegmentCount;
                for (int index = 0; index < segmentCount; index++)
                {
                    total += active.GetSegment(index).Indices.Count / 3;
                }
                return total;
            }
        }

        public SkeletonDataStats GetDataStats() => !disposed && ActiveInspectInstance != null ? ActiveInspectInstance.GetDataStats() : default;

        public void GetSkins(List<string> results)
        {
            if (results == null) return;
            if (!disposed && ActiveInspectInstance != null)
            {
                ActiveInspectInstance.GetSkins(results);
                return;
            }
            results.Clear();
        }

        public void GetDerivedOverlaySkins(List<string> results)
        {
            if (results == null) return;
            if (!disposed && ActiveInspectInstance != null)
            {
                ActiveInspectInstance.GetDerivedOverlaySkins(results);
                return;
            }
            results.Clear();
        }

        public void GetAnimations(List<SkeletonAnimationInfo> results)
        {
            if (results == null) return;
            if (!disposed && ActiveInspectInstance != null)
            {
                ActiveInspectInstance.GetAnimations(results);
                return;
            }
            results.Clear();
        }

        public virtual void GetAnimationEvents(string animationName, List<SkeletonAnimationEventKey> results)
        {
            if (results == null) return;
            if (!disposed && ActiveInspectInstance != null)
            {
                ActiveInspectInstance.GetAnimationEvents(animationName, results);
                return;
            }
            results.Clear();
        }

        public void GetAtlasPages(List<SkeletonAtlasPageInfo> results)
        {
            if (results == null) return;
            if (!disposed && ActiveInspectInstance != null)
            {
                ActiveInspectInstance.GetAtlasPages(results);
                return;
            }
            results.Clear();
        }

        public void GetEvents(List<string> results)
        {
            if (results == null) return;
            if (!disposed && ActiveInspectInstance != null)
            {
                ActiveInspectInstance.GetEvents(results);
                return;
            }
            results.Clear();
        }

        public void GetConstraints(List<SkeletonConstraintInfo> results)
        {
            if (results == null) return;
            if (!disposed && ActiveInspectInstance != null)
            {
                ActiveInspectInstance.GetConstraints(results);
                return;
            }
            results.Clear();
        }

        public void GetBones(List<SkeletonBoneInfo> results)
        {
            if (results == null) return;
            if (!disposed && ActiveInspectInstance != null)
            {
                ActiveInspectInstance.GetBones(results);
                return;
            }
            results.Clear();
        }

        public void GetSlots(SkeletonFacing? facing, List<SkeletonSlotInfo> results)
        {
            if (results == null) return;
            if (!disposed && ActiveInspectInstance != null)
            {
                SkeletonFacing? effectiveFacing = UsesSlotFiltering ? facing : null;
                ActiveInspectInstance.GetSlots(effectiveFacing, results);
                return;
            }
            results.Clear();
        }

        public void GetSlotAttachments(string slotName, List<string> results)
        {
            if (results == null) return;
            if (!disposed && ActiveInspectInstance != null)
            {
                ActiveInspectInstance.GetSlotAttachments(slotName, results);
                return;
            }
            results.Clear();
        }

        public void GetSlotAttachmentInfos(string slotName, List<SkeletonAttachmentInfo> results)
        {
            if (results == null) return;
            if (!disposed && ActiveInspectInstance != null)
            {
                ActiveInspectInstance.GetSlotAttachmentInfos(slotName, results);
                return;
            }
            results.Clear();
        }

        public virtual void ResetToSetupPose()
        {
            if (!disposed && ActiveInspectInstance != null)
            {
                ActiveInspectInstance.ResetToSetupPose();
            }
        }

        public abstract string CurrentSkin { get; }
        public abstract string CurrentAnimation { get; }
        public abstract bool CurrentLoop { get; }

        public abstract float TimeScale { get; }

        public abstract Color Color { get; }

        public abstract bool FlipX { get; }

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

        protected bool UsesSlotFiltering
        {
            get
            {
                SkeletonFacingRule rule = Model?.FacingRule;
                return rule != null && rule.UsesSlotFiltering;
            }
        }

        protected bool UsesAnimPrefixes
        {
            get
            {
                SkeletonFacingRule rule = Model?.FacingRule;
                return rule != null && rule.UsesAnimPrefixes;
            }
        }

        public static bool TryCreate(
            SkeletonModel model,
            AssetLoadService assets,
            out SkeletonAnimatorBase animator)
        {
            return TryCreate(model, assets, null, out animator);
        }

        internal static bool TryCreate(
            SkeletonModel model,
            AssetLoadService assets,
            bool? strictValidationOverride,
            out SkeletonAnimatorBase animator)
        {
            animator = null;
            if (model == null || assets == null) return false;

            SkeletonAnimatorBase candidate = null;
            try
            {
                candidate = InstantiateAnimator(model);
                if (candidate == null) return false;

                candidate.Model = model;
                candidate.assetLoadService = assets;
                candidate.strictValidationOverride = strictValidationOverride;
                if (!candidate.OnInitialize())
                {
                    candidate.Dispose();
                    return false;
                }

                animator = candidate;
                return true;
            }
            catch (Exception exception)
            {
                string typeName = candidate != null ? candidate.GetType().Name : model.AnimatorClass?.Name ?? "<unknown>";
                Log.Error($"[SpriteEvo] Failed to initialize animator '{typeName}' for '{model.Id}': {exception}");
                candidate?.Dispose();
                return false;
            }
        }

        public abstract int GetGeometryVersion(SkeletonFacing facing);

        public abstract void Advance(float deltaSeconds);

        public virtual void NotifyFacingChanged(SkeletonFacing facing)
        {
            CurrentFacing = facing;
        }

        public abstract SkeletonMapMeshes PrepareMeshes(SkeletonFacing facing, float maxSlotDepthSpan, SkeletonRenderEffect effect);

        public virtual SkeletonMapMeshes PrepareMeshes(SkeletonFacing facing, float maxSlotDepthSpan, SkeletonRenderEffect effect, bool suppressPoseModifier)
        {
            return PrepareMeshes(facing, maxSlotDepthSpan, effect);
        }

        // 返回动画器持有的借用实例，调用方不得使用 using 或自行释放。
        public abstract ISkeletonInstance PrepareGraphicInstance(SkeletonFacing? facing);

        public abstract bool IsPremultiplied(Material material);

        public abstract void GetActiveTrackIndices(List<int> trackIndices);

        public abstract void ReadTrack(int track, List<TrackEntry> entries);

        public virtual bool RestoreTrack(int track, List<TrackEntry> entries)
        {
            return RestoreTrack(track, entries, true);
        }

        public abstract bool RestoreTrack(int track, List<TrackEntry> entries, bool resetPhysics);

        public abstract void SetDerivedOverlaySkins(IReadOnlyList<string> skins);

        public virtual void NotifyWorldPosition(Vector2 position)
        {
            NotifyWorldTransform(position, 0f, Vector2.one);
        }

        public abstract void NotifyWorldTransform(Vector2 position, float rotationDegrees, Vector2 signedScale);

        public abstract void ResetWorldMotion();

        public abstract float PhysicsWind { get; }

        public abstract float PhysicsGravity { get; }

        public abstract float PhysicsMixScale { get; }

        public abstract void PhysicsTranslate(Vector2 delta);

        public abstract void PhysicsRotate(Vector2 center, float degrees);

        public abstract void ResetPhysics();

        public abstract void SetPhysicsWind(float windOffset);

        public abstract void SetPhysicsGravity(float gravityOffset);

        public abstract void SetPhysicsMixScale(float mixScale);

        public virtual bool SetAnimation(string animationName, bool loop)
        {
            return SetAnimation(0, animationName, loop);
        }

        public abstract bool SetAnimation(int track, string animationName, bool loop);

        public abstract bool SetAnimation(int track, string animationName, bool loop, float mixDuration);

        public abstract bool AddAnimation(int track, string animationName, bool loop, float delay);

        public abstract bool AddAnimation(int track, string animationName, bool loop, float delay, float mixDuration);

        public abstract bool SetEmptyAnimation(int track, float mixDuration);

        public abstract bool AddEmptyAnimation(int track, float mixDuration, float delay);

        public abstract string GetAnimation(int track);

        public abstract bool GetLoop(int track);

        public abstract bool HasAnimation(string animationName);

        public abstract bool HasSkin(string skinName);

        public abstract bool HasSlot(string slotName);

        public abstract bool HasAttachment(string slotName, string attachmentName);

        public abstract bool TryGetAnimationDuration(string animationName, out float duration);

        public abstract bool TryGetEventTime(string animationName, string eventName, out float time);

        public abstract bool SetTrackTimeScale(int track, float timeScale);

        public abstract bool SetTrackTime(int track, float trackTime);

        public abstract bool TryGetTrackTime(int track, out float trackTime);

        public abstract bool SetTrackAlpha(int track, float alpha);

        public abstract bool ClearTrack(int track);

        public virtual bool TryGetBoneLocalPosition(string boneName, out Vector2 position)
        {
            if (!TryGetBoneLocalTransform(boneName, out SkeletonBoneTransform transform))
            {
                position = Vector2.zero;
                return false;
            }

            position = transform.Position;
            return true;
        }

        public abstract bool TryGetBoneLocalTransform(string boneName, out SkeletonBoneTransform transform);

        /// <summary>在不改变动画器当前活动朝向的前提下，按指定绘制朝向查询单根骨骼局部姿态（无朝向前缀的单资产动画器忽略朝向参数）。</summary>
        public virtual bool TryGetBoneLocalTransform(SkeletonFacing facing, string boneName, out SkeletonBoneTransform transform)
        {
            return TryGetBoneLocalTransform(boneName, out transform);
        }

        public abstract void SetPoseModifier(Action<ISkeletonPoseContext> modifier);

        public abstract void InvalidatePose();

        public virtual bool TriggerAction(string actionId)
        {
            return TriggerAction(new SkeletonAction(actionId));
        }

        public virtual bool TriggerAction(in SkeletonAction action)
        {
            return false;
        }

        public abstract bool SetSkin(string skinName);

        public virtual bool SetOverlaySkin(string layerKey, string skinName)
        {
            return SetOverlaySkin(layerKey, skinName, 0);
        }

        public abstract bool SetOverlaySkin(string layerKey, string skinName, int order);

        public abstract bool ClearOverlaySkin(string layerKey);

        public abstract string GetOverlaySkin(string layerKey);

        public abstract void GetOverlaySkinLayers(List<OverlaySkinLayer> results);

        public abstract bool SetAttachment(string slotName, string attachmentName);

        public abstract bool SetExternalAttachment(
            string slotName,
            SkeletonDataAsset sourceAsset,
            string sourceSkin,
            string sourceSlot,
            string sourceAttachment);

        public abstract bool ClearExternalAttachment(string slotName);

        public abstract bool SetSlotColor(string slotName, Color color);

        public abstract bool ClearSlotColor(string slotName);

        public abstract bool SetTimeScale(float value);

        public abstract bool SetColor(Color color);

        public abstract bool SetFlipX(bool flipX);

        public void Dispose()
        {
            if (disposed) return;

            disposed = true;
            try
            {
                SkeletonControllerExtensions.CancelWaitersForController(this);
            }
            finally
            {
                completedHandlers = null;
                eventHandlers = null;
                eventDataHandlers = null;
                OnDispose();
            }
        }

        protected abstract bool OnInitialize();

        protected abstract void OnDispose();

        static readonly SkeletonFacing[] PrefixFallbackOrder =
        [
            SkeletonFacing.South,
            SkeletonFacing.East,
            SkeletonFacing.North,
            SkeletonFacing.West
        ];

        protected bool TryGetReadyAsset(SkeletonAssetSource source, out SkeletonDataAsset asset)
        {
            asset = null;
            return !disposed && assetLoadService != null && assetLoadService.TryGetReady(source, out asset);
        }

        internal int AssetFailedClearGeneration => assetLoadService != null ? assetLoadService.FailedClearGeneration : 0;

        SkeletonAimTargets mapAimTargets;
        Matrix4x4 mapAimMatrix;
        bool evaluatingAnchorPose;

        internal SkeletonMapMeshes PrepareMapMeshes(SkeletonFacing facing, SkeletonRenderEffect effect, bool suppressPoseModifier,
            SkeletonAimTargets targets, in Matrix4x4 matrix)
        {
            SkeletonAimTargets previousTargets = mapAimTargets;
            Matrix4x4 previousMatrix = mapAimMatrix;
            mapAimTargets = suppressPoseModifier ? null : targets;
            mapAimMatrix = matrix;
            try
            {
                return PrepareMeshes(facing, 0f, effect, suppressPoseModifier);
            }
            finally
            {
                mapAimTargets = previousTargets;
                mapAimMatrix = previousMatrix;
            }
        }

        internal virtual ISkeletonInstance GetAnchorInstance(SkeletonFacing facing) => null;

        internal bool TryGetAnchor(SkeletonFacing facing, SkeletonAimTargets targets, in Matrix4x4 matrix, string anchorId,
            out Vector2 position, out Vector2 direction)
        {
            position = default;
            direction = default;
            if (disposed || evaluatingAnchorPose) return false;

            evaluatingAnchorPose = true;
            try
            {
                if (GetAnchorInstance(facing) is not ISkeletonAimInstance instance) return false;
                instance.SetAimInput(facing, ResolveGeometryFacing(facing), targets, in matrix);
                return instance.TryGetAnchor(anchorId, out position, out direction);
            }
            finally
            {
                evaluatingAnchorPose = false;
            }
        }

        internal void PrepareRenderGeometry(ISkeletonInstance instance, SkeletonFacing facing, SkeletonFacing? geometryFacing, bool suppressPoseModifier)
        {
            bool wasEvaluating = evaluatingAnchorPose;
            evaluatingAnchorPose = true;
            try
            {
                if (instance is ISkeletonAimInstance aim)
                {
                    aim.SetAimInput(facing, geometryFacing, suppressPoseModifier ? null : mapAimTargets, in mapAimMatrix);
                }
                PrepareInstanceGeometry(instance, geometryFacing, suppressPoseModifier);
            }
            finally
            {
                evaluatingAnchorPose = wasEvaluating;
            }
        }

        internal bool IsAssetMarkedFailed(SkeletonAssetSource source)
        {
            return !disposed && assetLoadService != null && assetLoadService.IsMarkedFailed(source);
        }

        protected bool TryAcquireAssetInstance(
            SkeletonAssetSource assetSource,
            bool applyInitialAnimation,
            out SkeletonDataAsset asset,
            out ISkeletonInstance instance)
        {
            asset = null;
            instance = null;
            if (disposed || assetLoadService == null || Model == null || assetSource == null) return false;

            if (!assetLoadService.TryLoad(assetSource, out asset)) return false;

            asset.RetainInstance();
            try
            {
                SkeletonInstanceOptions options = Model.Instance.WithOptions(applyInitialAnimation, EffectiveStrictValidation);
                instance = asset.BackendAsset.CreateInstance(in options);
                if (instance is ISkeletonAimInstance aim) aim.SetAimBindings(assetSource.AimBindings);
                return instance != null;
            }
            catch (Exception exception) when (exception is InvalidDataException or InvalidOperationException or ArgumentException)
            {
                Log.Error($"[SpriteEvo] Failed to create Spine instance for '{Model.Id}' (asset '{assetSource.Id}'): {exception.Message}");
                return false;
            }
            finally
            {
                if (instance == null)
                {
                    asset.ReleaseInstance();
                    asset = null;
                }
            }
        }

        // 不增加资产引用计数，生命周期必须短于宿主资产。
        protected bool TryCreateSiblingInstance(
            SkeletonDataAsset existingAsset,
            bool applyInitialAnimation,
            out ISkeletonInstance instance)
        {
            return TryCreateSiblingInstance(existingAsset, null, applyInitialAnimation, out instance);
        }

        internal bool TryCreateSiblingInstance(SkeletonDataAsset existingAsset, SkeletonAssetSource source,
            bool applyInitialAnimation, out ISkeletonInstance instance)
        {
            instance = null;
            if (disposed || existingAsset == null || Model == null) return false;

            try
            {
                SkeletonInstanceOptions options = Model.Instance.WithOptions(applyInitialAnimation, EffectiveStrictValidation);
                instance = existingAsset.BackendAsset.CreateInstance(in options);
                if (instance is ISkeletonAimInstance aim) aim.SetAimBindings(source?.AimBindings);
                return instance != null;
            }
            catch (Exception exception) when (exception is InvalidDataException or InvalidOperationException or ArgumentException)
            {
                Log.Error($"[SpriteEvo] Failed to create auxiliary Spine instance for '{Model.Id}': {exception.Message}");
                return false;
            }
        }

        protected void RaiseAnimationCompleted(int track, string animationName)
        {
            if (!disposed && completedHandlers != null)
            {
                SafeEventDispatch.Invoke(completedHandlers, GetType().Name, track, animationName);
            }
        }

        protected void RaiseAnimationEvent(int track, string eventName)
        {
            if (!disposed && eventHandlers != null)
            {
                SafeEventDispatch.Invoke(eventHandlers, GetType().Name, track, eventName);
            }
        }

        protected void RaiseAnimationEventData(in SkeletonEventData eventData)
        {
            if (!disposed && eventDataHandlers != null)
            {
                SafeEventDispatch.Invoke(eventDataHandlers, GetType().Name, in eventData);
            }
        }

        internal delegate bool TryGetAnimationDurationFunc(string animationName, out float duration);

        protected SkeletonFacing? ResolveGeometryFacing(SkeletonFacing? facing)
        {
            return UsesSlotFiltering ? facing ?? CurrentFacing : null;
        }

        protected static bool IsValidMixDuration(float mixDuration)
        {
            return float.IsFinite(mixDuration) && mixDuration >= 0f;
        }

        protected static void SyncAuxiliaryAppearance(
            ISkeletonInstance target,
            SkeletonAppearanceState appearance,
            ref int syncedAppearanceVersion)
        {
            if (syncedAppearanceVersion != appearance.Version)
            {
                appearance.ApplyTo(target);
                syncedAppearanceVersion = appearance.Version;
            }
        }

        protected static void SyncAuxiliaryTracks(
            ISkeletonInstance source,
            ISkeletonInstance target,
            ref int syncedTrackRevision,
            ref SkeletonFacing syncedFacing,
            int trackSyncRevision,
            SkeletonFacing facing,
            List<TrackEntry> readBuffer,
            List<TrackEntry> resolvedBuffer,
            Func<string, string> resolveTargetAnimation)
        {
            CopyTracksNormalized(source, target, readBuffer, resolvedBuffer, resolveTargetAnimation, resetPhysics: false);
            syncedTrackRevision = trackSyncRevision;
            syncedFacing = facing;
            if (Profiler.SkeletonPerfStats.Enabled)
            {
                Profiler.SkeletonPerfStats.RecordPortraitSync();
            }
        }

        internal static void SyncAuxiliaryTracks<TContext>(
            ISkeletonInstance source,
            ISkeletonInstance target,
            ref int syncedStructureRevision,
            ref int syncedClockRevision,
            ref SkeletonFacing syncedFacing,
            int trackStructureRevision,
            int trackClockRevision,
            SkeletonFacing facing,
            List<TrackEntry> readBuffer,
            List<TrackEntry> resolvedBuffer,
            TContext context,
            Func<TContext, string, string> resolveTargetAnimation)
        {
            if (syncedStructureRevision == trackStructureRevision &&
                syncedFacing == facing &&
                TryFastSyncAuxiliaryTrackTimes(source, target, context, resolveTargetAnimation))
            {
                syncedClockRevision = trackClockRevision;
                return;
            }

            CopyTracksNormalized(source, target, readBuffer, resolvedBuffer, context, resolveTargetAnimation, resetPhysics: false);
            syncedStructureRevision = trackStructureRevision;
            syncedClockRevision = trackClockRevision;
            syncedFacing = facing;
            if (Profiler.SkeletonPerfStats.Enabled)
            {
                Profiler.SkeletonPerfStats.RecordPortraitSync();
            }
        }

        static bool TryFastSyncAuxiliaryTrackTimes<TContext>(
            ISkeletonInstance source,
            ISkeletonInstance target,
            TContext context,
            Func<TContext, string, string> resolveTargetAnimation)
        {
            if (source is not ITrackSyncFastPathInstance sourceFast ||
                target is not ITrackSyncFastPathInstance targetFast ||
                !sourceFast.CanFastSyncTrackTimes() ||
                !targetFast.CanFastSyncTrackTimes())
            {
                return false;
            }

            source.GetActiveTrackIndices(tmpSourceTracks);
            target.GetActiveTrackIndices(tmpTargetTracks);
            try
            {
                int targetCursor = 0;
                for (int index = 0; index < tmpSourceTracks.Count; index++)
                {
                    int track = tmpSourceTracks[index];
                    string sourceAnim = source.GetAnimation(track);
                    if (string.IsNullOrEmpty(sourceAnim)) return false;

                    string expectedTarget = resolveTargetAnimation != null
                        ? resolveTargetAnimation(context, sourceAnim)
                        : sourceAnim;
                    if (string.IsNullOrEmpty(expectedTarget))
                    {
                        if (targetCursor < tmpTargetTracks.Count && tmpTargetTracks[targetCursor] == track)
                        {
                            return false;
                        }
                        continue;
                    }

                    if (targetCursor >= tmpTargetTracks.Count || tmpTargetTracks[targetCursor] != track)
                    {
                        return false;
                    }
                    if (target.GetAnimation(track) != expectedTarget)
                    {
                        return false;
                    }
                    targetCursor++;
                }

                if (targetCursor != tmpTargetTracks.Count) return false;

                for (int index = 0; index < tmpTargetTracks.Count; index++)
                {
                    int track = tmpTargetTracks[index];
                    if (!source.TryGetTrackTime(track, out float srcTime)) return false;

                    string sourceAnim = source.GetAnimation(track);
                    string targetAnim = target.GetAnimation(track);
                    float dstTime = srcTime;
                    if (sourceAnim != targetAnim &&
                        source.TryGetAnimationDuration(sourceAnim, out float srcDuration) &&
                        target.TryGetAnimationDuration(targetAnim, out float dstDuration) &&
                        srcDuration > 0.0001f &&
                        dstDuration > 0.0001f &&
                        Math.Abs(srcDuration - dstDuration) > 0.0001f)
                    {
                        dstTime = srcTime * (dstDuration / srcDuration);
                    }
                    if (!target.SetTrackTime(track, dstTime)) return false;
                }

                return true;
            }
            finally
            {
                tmpSourceTracks.Clear();
                tmpTargetTracks.Clear();
            }
        }

        internal virtual void PreparePrimaryTrackFace(string currentAnimation)
        {
        }

        internal static bool NormalizeTrackEntries(
            List<TrackEntry> sourceEntries,
            List<TrackEntry> resolvedBuffer,
            Func<string, string> resolveTargetAnimation,
            Func<string, bool> targetHasAnimation,
            TryGetAnimationDurationFunc tryGetSourceDuration,
            TryGetAnimationDurationFunc tryGetTargetDuration,
            bool forceChanged,
            out bool anyChanged)
        {
            return NormalizeTrackEntries(
                sourceEntries,
                resolvedBuffer,
                resolveTargetAnimation,
                static (resolver, name) => resolver != null ? resolver(name) : name,
                targetHasAnimation,
                tryGetSourceDuration,
                tryGetTargetDuration,
                forceChanged,
                out anyChanged);
        }

        internal static bool NormalizeTrackEntries<TContext>(
            List<TrackEntry> sourceEntries,
            List<TrackEntry> resolvedBuffer,
            TContext context,
            Func<TContext, string, string> resolveTargetAnimation,
            Func<string, bool> targetHasAnimation,
            TryGetAnimationDurationFunc tryGetSourceDuration,
            TryGetAnimationDurationFunc tryGetTargetDuration,
            bool forceChanged,
            out bool anyChanged)
        {
            bool hasCurrent = false;
            anyChanged = forceChanged;
            float prevScaleFactor = 1f;
            for (int index = 0; index < sourceEntries.Count; index++)
            {
                TrackEntry entry = sourceEntries[index];
                if (entry == null) continue;

                // Spine 中排队项的 delay 是相对前一项轨道时间的阈值，必须按前一项的时长缩放比例同步换算。
                float scaledDelay = entry.part == TrackPart.Queued
                    ? entry.delay * prevScaleFactor
                    : entry.delay;
                if (Math.Abs(scaledDelay - entry.delay) > 0.0001f)
                {
                    anyChanged = true;
                }

                string mappedName = entry.animation;
                float scaledTime = entry.trackTime;
                float entryScaleFactor = 1f;
                if (!string.IsNullOrEmpty(entry.animation))
                {
                    mappedName = resolveTargetAnimation != null
                        ? resolveTargetAnimation(context, entry.animation)
                        : entry.animation;
                    if (string.IsNullOrEmpty(mappedName) || !targetHasAnimation(mappedName))
                    {
                        // 排队链遇到首个缺失项即截断，避免把后续排队项按错误的延迟参照接到前一项上。
                        if (entry.part == TrackPart.Queued)
                        {
                            anyChanged = true;
                            break;
                        }
                        continue;
                    }

                    if (mappedName != entry.animation)
                    {
                        anyChanged = true;
                    }

                    if (tryGetSourceDuration(entry.animation, out float srcDuration) &&
                        tryGetTargetDuration(mappedName, out float dstDuration) &&
                        srcDuration > 0.0001f &&
                        dstDuration > 0.0001f &&
                        Math.Abs(srcDuration - dstDuration) > 0.0001f)
                    {
                        entryScaleFactor = dstDuration / srcDuration;
                        // 保留原始轨道时钟比例而不按动画时长截断，避免非循环末帧等待排队项时 delay 与 trackTime 失配。
                        scaledTime = entry.trackTime * entryScaleFactor;
                    }
                }

                if (entry.part == TrackPart.Current)
                {
                    hasCurrent = true;
                }

                TrackEntry normalized = entry.Clone();
                normalized.animation = mappedName;
                normalized.trackTime = scaledTime;
                normalized.delay = scaledDelay;
                resolvedBuffer.Add(normalized);

                if (entry.part != TrackPart.MixingFrom)
                {
                    prevScaleFactor = entryScaleFactor;
                }
            }

            return hasCurrent;
        }

        protected static void CopyTracksNormalized(
            ISkeletonInstance source,
            ISkeletonInstance target,
            List<TrackEntry> readBuffer,
            List<TrackEntry> resolvedBuffer,
            Func<string, string> resolveTargetAnimation,
            bool resetPhysics)
        {
            CopyTracksNormalized(
                source,
                target,
                readBuffer,
                resolvedBuffer,
                resolveTargetAnimation,
                static (resolver, name) => resolver != null ? resolver(name) : name,
                resetPhysics);
        }

        internal static void CopyTracksNormalized<TContext>(
            ISkeletonInstance source,
            ISkeletonInstance target,
            List<TrackEntry> readBuffer,
            List<TrackEntry> resolvedBuffer,
            TContext context,
            Func<TContext, string, string> resolveTargetAnimation,
            bool resetPhysics)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(target);

            CollectSyncTracks(source, target, tmpSourceTracks, tmpTargetTracks);
            try
            {
                bool sameInstance = ReferenceEquals(source, target);
                bool clearedAuxiliaryTrack = false;
                for (int trackCursor = 0; trackCursor < tmpSourceTracks.Count; trackCursor++)
                {
                    int track = tmpSourceTracks[trackCursor];
                    readBuffer.Clear();
                    resolvedBuffer.Clear();
                    source.ReadTrack(track, readBuffer);
                    if (readBuffer.Count == 0)
                    {
                        if (!sameInstance)
                        {
                            target.ClearTrack(track);
                            clearedAuxiliaryTrack = true;
                        }
                        continue;
                    }

                    bool hasCurrent = NormalizeTrackEntries(
                        readBuffer,
                        resolvedBuffer,
                        context,
                        resolveTargetAnimation,
                        target.HasAnimation,
                        source.TryGetAnimationDuration,
                        target.TryGetAnimationDuration,
                        !sameInstance,
                        out bool anyChanged);

                    if (!anyChanged) continue;

                    if (hasCurrent)
                    {
                        if (!target.RestoreTrack(track, resolvedBuffer, resetPhysics))
                        {
                            throw new InvalidOperationException($"Backend rejected the resolved entries for track {track}.");
                        }
                    }
                    else if (!sameInstance)
                    {
                        target.ClearTrack(track);
                        clearedAuxiliaryTrack = true;
                    }
                }

                // 清掉副本独有叠加轨后复位骨骼基础姿态（不抹用户附件），避免主轨未写入的骨骼残留在旧叠加姿态上。
                if (clearedAuxiliaryTrack)
                {
                    (target as IAppearanceResettableInstance)?.ResetBonesToSetupPose();
                }
            }
            finally
            {
                tmpSourceTracks.Clear();
                tmpTargetTracks.Clear();
            }
        }

        static void CollectSyncTracks(
            ISkeletonInstance source,
            ISkeletonInstance target,
            List<int> combinedTracks,
            List<int> targetTracks)
        {
            source.GetActiveTrackIndices(combinedTracks);
            if (ReferenceEquals(source, target)) return;

            target.GetActiveTrackIndices(targetTracks);
            for (int index = 0; index < targetTracks.Count; index++)
            {
                int track = targetTracks[index];
                if (!combinedTracks.Contains(track))
                {
                    combinedTracks.Add(track);
                }
            }
            combinedTracks.Sort();
        }

        protected bool RestorePrefixedTrack(
            ISkeletonInstance target,
            FacingAnimPrefixes prefixes,
            int track,
            List<TrackEntry> entries,
            List<TrackEntry> resolvedBuffer,
            bool resetPhysics)
        {
            if (target == null || entries == null) return false;

            resolvedBuffer.Clear();
            for (int index = 0; index < entries.Count; index++)
            {
                TrackEntry entry = entries[index];
                if (entry == null) continue;

                string resolvedName = null;
                if (entry.animation != null)
                {
                    resolvedName = ResolveLogicalAnimationForRestore(target, prefixes, entry.animation, CurrentFacing);
                    if (string.IsNullOrEmpty(resolvedName))
                    {
                        if (entry.part == TrackPart.Current) return false;
                        continue;
                    }
                }

                TrackEntry cloned = entry.Clone();
                cloned.animation = resolvedName;
                resolvedBuffer.Add(cloned);
            }

            if (entries.Count != 0 && resolvedBuffer.Count == 0) return false;
            return target.RestoreTrack(track, resolvedBuffer, resetPhysics);
        }

        // 直接解析失败时剥除一层已知前缀以兼容旧档真实动画名。
        protected static string ResolveLogicalAnimationForRestore(
            ISkeletonInstance instance,
            FacingAnimPrefixes prefixes,
            string savedName,
            SkeletonFacing facing)
        {
            string resolved = ResolvePrefixedAnimation(instance, prefixes, savedName, facing);
            if (!string.IsNullOrEmpty(resolved) || prefixes == null || !prefixes.HasAny) return resolved;

            string stripped = prefixes.StripKnownPrefix(savedName);
            if (stripped != savedName) return ResolvePrefixedAnimation(instance, prefixes, stripped, facing);

            return null;
        }

        protected static string ResolvePrefixedAnimation(
            ISkeletonInstance instance,
            FacingAnimPrefixes prefixes,
            string animationName,
            SkeletonFacing facing)
        {
            if (instance == null || string.IsNullOrEmpty(animationName)) return null;

            if (prefixes != null && prefixes.HasAny)
            {
                string currentPrefix = prefixes.GetPrefix(facing);
                if (!string.IsNullOrEmpty(currentPrefix) &&
                    !animationName.StartsWith(currentPrefix, StringComparison.Ordinal))
                {
                    string candidate = currentPrefix + animationName;
                    if (instance.HasAnimation(candidate)) return candidate;
                }
            }

            if (instance.HasAnimation(animationName)) return animationName;

            if (prefixes != null && prefixes.HasAny)
            {
                string fallback = TryFindWithOtherPrefix(instance, prefixes, animationName, facing);
                if (fallback != null) return fallback;
            }

            return null;
        }

        // 按 (朝向槽 × 特效态 × 禁用姿势修改) 隔离并按帧保护已提交的 Waylith 延迟网格缓冲，防止同帧多次提交互相原地覆盖顶点。
        internal sealed class SkeletonMeshCacheBank : IDisposable
        {
            readonly List<SkeletonMapMeshes>[] buckets = new List<SkeletonMapMeshes>[16];

            public SkeletonMapMeshes Prepare(
                int cacheSlot,
                bool suppressPoseModifier,
                ISkeletonInstance instance,
                SkeletonDataAsset asset,
                SkeletonMeshRenderOptions meshRender,
                float maxSlotDepthSpan,
                SkeletonRenderEffect effect)
            {
                int bucketIndex = (cacheSlot & 3) | (effect.Enabled ? 4 : 0) | (suppressPoseModifier ? 8 : 0);
                List<SkeletonMapMeshes> bucket = buckets[bucketIndex] ??= new(2);
                int currentFrame = Time.frameCount;
                Color baseTint = meshRender.SkeletonColor ?? Color.white;

                SkeletonMapMeshes selected = null;
                for (int index = 0; index < bucket.Count; index++)
                {
                    SkeletonMapMeshes candidate = bucket[index];
                    if (candidate.MatchesUploadedGeometry(instance, meshRender.SlotDepth, maxSlotDepthSpan, effect, meshRender.RenderQueue, meshRender.WriteDepth))
                    {
                        selected = candidate;
                        break;
                    }
                }

                if (selected == null)
                {
                    for (int index = 0; index < bucket.Count; index++)
                    {
                        SkeletonMapMeshes candidate = bucket[index];
                        if (candidate.LastUsedFrame != currentFrame)
                        {
                            selected = candidate;
                            break;
                        }
                    }
                }

                if (selected == null)
                {
                    selected = new SkeletonMapMeshes();
                    bucket.Add(selected);
                }

                selected.Update(
                    instance,
                    asset,
                    meshRender.SlotDepth,
                    maxSlotDepthSpan,
                    baseTint,
                    effect,
                    meshRender.RenderQueue,
                    meshRender.WriteDepth,
                    meshRender.DepthAlphaCutoff);
                selected.LastUsedFrame = currentFrame;
                return selected;
            }

            public void Dispose()
            {
                for (int bucketIndex = 0; bucketIndex < buckets.Length; bucketIndex++)
                {
                    List<SkeletonMapMeshes> bucket = buckets[bucketIndex];
                    if (bucket == null) continue;

                    for (int index = 0; index < bucket.Count; index++)
                    {
                        bucket[index]?.Dispose();
                    }
                    bucket.Clear();
                    buckets[bucketIndex] = null;
                }
            }
        }

        internal SkeletonMapMeshes UpdateMeshBank(
            SkeletonMeshCacheBank bank,
            int cacheSlot,
            bool suppressPoseModifier,
            ISkeletonInstance instance,
            SkeletonDataAsset asset,
            float maxSlotDepthSpan,
            SkeletonRenderEffect effect)
        {
            return bank.Prepare(cacheSlot, suppressPoseModifier, instance, asset, Model.MeshRender, maxSlotDepthSpan, effect);
        }

        protected SkeletonMapMeshes UpdateMeshSlot(
            SkeletonMapMeshes[] normalSlots,
            ref SkeletonMapMeshes[] effectSlots,
            int cacheSlot,
            ISkeletonInstance instance,
            SkeletonDataAsset asset,
            float maxSlotDepthSpan,
            SkeletonRenderEffect effect)
        {
            SkeletonMapMeshes[] targetSlots;
            if (effect.Enabled)
            {
                effectSlots ??= new SkeletonMapMeshes[4];
                targetSlots = effectSlots;
            }
            else
            {
                targetSlots = normalSlots;
            }

            SkeletonMapMeshes meshes = targetSlots[cacheSlot] ??= new SkeletonMapMeshes();
            SkeletonMeshRenderOptions meshRender = Model.MeshRender;
            Color baseTint = meshRender.SkeletonColor ?? Color.white;
            meshes.Update(
                instance,
                asset,
                meshRender.SlotDepth,
                maxSlotDepthSpan,
                baseTint,
                effect,
                meshRender.RenderQueue,
                meshRender.WriteDepth,
                meshRender.DepthAlphaCutoff);
            return meshes;
        }

        protected static void PrepareInstanceGeometry(ISkeletonInstance target, SkeletonFacing? geometryFacing)
        {
            if (target is ISkeletonAimInstance aim)
            {
                aim.SetAimInput(geometryFacing ?? SkeletonFacing.South, geometryFacing, null, Matrix4x4.identity);
            }
            PrepareInstanceGeometry(target, geometryFacing, false);
        }

        protected static void PrepareInstanceGeometry(ISkeletonInstance target, SkeletonFacing? geometryFacing, bool suppressPoseModifier)
        {
            long perfStart = SkeletonPerfStats.BeginTimestamp();
            target.PrepareGeometry(geometryFacing, suppressPoseModifier);
            if (perfStart != 0)
            {
                SkeletonPerfStats.RecordPrepareGeometry(perfStart);
            }
        }

        protected static void DisposeMeshSlots(SkeletonMapMeshes[] slots)
        {
            if (slots == null) return;

            for (int index = 0; index < slots.Length; index++)
            {
                slots[index]?.Dispose();
                slots[index] = null;
            }
        }

        internal static string ResolvePrefixedAnimationUncached(
            ISkeletonInstance instance,
            FacingAnimPrefixes prefixes,
            string animationName,
            SkeletonFacing facing)
        {
            return ResolvePrefixedAnimation(instance, prefixes, animationName, facing);
        }

        static string TryFindWithOtherPrefix(
            ISkeletonInstance instance,
            FacingAnimPrefixes prefixes,
            string logicalName,
            SkeletonFacing skipFacing)
        {
            string skipPrefix = prefixes.GetPrefix(skipFacing);
            for (int index = 0; index < PrefixFallbackOrder.Length; index++)
            {
                string prefix = prefixes.GetPrefix(PrefixFallbackOrder[index]);
                if (string.IsNullOrEmpty(prefix) || prefix == skipPrefix) continue;

                string candidate = prefix + logicalName;
                if (instance.HasAnimation(candidate)) return candidate;
            }

            return null;
        }

        internal sealed class FacingAnimationLookupCache
        {
            const int MaxEntriesPerFacing = 256;
            readonly Dictionary<string, string>[] resolvedByFacing = new Dictionary<string, string>[4];
            Dictionary<string, string> strippedByRaw;

            public string StripPrefix(FacingAnimPrefixes prefixes, string rawName)
            {
                if (prefixes == null || !prefixes.HasAny || string.IsNullOrEmpty(rawName)) return rawName;

                strippedByRaw ??= new Dictionary<string, string>(16, StringComparer.Ordinal);
                if (strippedByRaw.TryGetValue(rawName, out string cached)) return cached;

                string stripped = prefixes.StripKnownPrefix(rawName);
                if (strippedByRaw.Count < MaxEntriesPerFacing)
                {
                    strippedByRaw[rawName] = stripped;
                }
                return stripped;
            }

            public string ResolvePrefixed(ISkeletonInstance target, FacingAnimPrefixes prefixes, string logicalName, SkeletonFacing facing)
            {
                if (target == null || string.IsNullOrEmpty(logicalName)) return null;

                int slot = (int)facing & 3;
                Dictionary<string, string> cache = resolvedByFacing[slot];
                if (cache != null && cache.TryGetValue(logicalName, out string cached)) return cached;

                string resolved = ResolvePrefixedAnimationUncached(target, prefixes, logicalName, facing);
                if (!string.IsNullOrEmpty(resolved))
                {
                    cache ??= resolvedByFacing[slot] = new Dictionary<string, string>(16, StringComparer.Ordinal);
                    if (cache.Count < MaxEntriesPerFacing)
                    {
                        cache[logicalName] = resolved;
                    }
                }
                return resolved;
            }

            public void Clear()
            {
                strippedByRaw?.Clear();
                for (int index = 0; index < resolvedByFacing.Length; index++)
                {
                    resolvedByFacing[index]?.Clear();
                }
            }
        }

        static SkeletonAnimatorBase InstantiateAnimator(SkeletonModel model)
        {
            if (model.AnimatorClass != null)
            {
                if (!SkeletonTypeResolver.IsInstantiable<SkeletonAnimatorBase>(model.AnimatorClass))
                {
                    Log.Error($"[SpriteEvo] Invalid animatorClass '{model.AnimatorClass.FullName}' on '{model.Id}'.");
                    return null;
                }

                return (SkeletonAnimatorBase)Activator.CreateInstance(model.AnimatorClass);
            }

            if (model.HasMultiFaceAssets) return new MultiFaceSkeletonAnimator();

            if (model.FacingRule != null && model.FacingRule.UsesAnimPrefixes)
            {
                return new FacingAnimSkeletonAnimator();
            }

            return new SingleSkeletonAnimator();
        }
    }
}
