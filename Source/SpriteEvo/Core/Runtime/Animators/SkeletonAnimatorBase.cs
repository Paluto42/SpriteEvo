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
        bool disposed;

        public SkeletonModel Model { get; private set; }

        public SkeletonFacing CurrentFacing { get; protected set; } = SkeletonFacing.South;

        public bool IsDisposed => disposed;

        bool IAnimationWaitTarget.CanWaitForAnimation => !disposed;

        protected virtual ISkeletonInstance ActiveInspectInstance => null;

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
            animator = null;
            if (model == null || assets == null) return false;

            SkeletonAnimatorBase candidate = null;
            try
            {
                candidate = InstantiateAnimator(model);
                if (candidate == null) return false;

                candidate.Model = model;
                candidate.assetLoadService = assets;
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

        protected bool TryGetReadyAsset(SkeletonAssetSource source, out SkeletonDataAsset asset)
        {
            asset = null;
            return !disposed && assetLoadService != null && assetLoadService.TryGetReady(source, out asset);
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
                SkeletonInstanceOptions options = Model.Instance.WithInitialAnimation(applyInitialAnimation);
                instance = asset.BackendAsset.CreateInstance(in options);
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
            instance = null;
            if (disposed || existingAsset == null || Model == null) return false;

            try
            {
                SkeletonInstanceOptions options = Model.Instance.WithInitialAnimation(applyInitialAnimation);
                instance = existingAsset.BackendAsset.CreateInstance(in options);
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
                        ? resolveTargetAnimation(entry.animation)
                        : entry.animation;
                    if (string.IsNullOrEmpty(mappedName) || !targetHasAnimation(mappedName)) continue;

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
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(target);

            CollectSyncTracks(source, target, tmpSourceTracks, tmpTargetTracks);
            try
            {
                bool sameInstance = ReferenceEquals(source, target);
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
                        }
                        continue;
                    }

                    bool hasCurrent = NormalizeTrackEntries(
                        readBuffer,
                        resolvedBuffer,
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
                    }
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

        static string TryFindWithOtherPrefix(
            ISkeletonInstance instance,
            FacingAnimPrefixes prefixes,
            string logicalName,
            SkeletonFacing skipFacing)
        {
            SkeletonFacing[] order =
            [
                SkeletonFacing.South,
                SkeletonFacing.East,
                SkeletonFacing.North,
                SkeletonFacing.West
            ];
            string skipPrefix = prefixes.GetPrefix(skipFacing);
            for (int index = 0; index < order.Length; index++)
            {
                string prefix = prefixes.GetPrefix(order[index]);
                if (string.IsNullOrEmpty(prefix) || prefix == skipPrefix) continue;

                string candidate = prefix + logicalName;
                if (instance.HasAnimation(candidate)) return candidate;
            }

            return null;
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
