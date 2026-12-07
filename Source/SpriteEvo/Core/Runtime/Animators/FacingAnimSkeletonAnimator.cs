using SpriteEvo.Assets;
using SpriteEvo.Profiler;
using SpriteEvo.Rendering;
using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace SpriteEvo.Runtime
{
    public class FacingAnimSkeletonAnimator : SkeletonAnimatorBase
    {
        readonly SkeletonMeshCacheBank meshBank = new();
        readonly List<TrackEntry> tmpReadTracks = [];
        readonly List<TrackEntry> tmpResolvedTracks = [];
        readonly SkeletonAppearanceState appearance = new();
        readonly FacingAnimationLookupCache animNameCache = new();

        SkeletonDataAsset asset;
        ISkeletonInstance instance;
        ISkeletonInstance portraitInstance;
        FacingAnimPrefixes prefixes;

        int trackStructureRevision;
        int trackClockRevision;
        int portraitAppearanceVersion = -1;
        int portraitSyncedStructureRevision = -1;
        int portraitSyncedClockRevision = -1;
        SkeletonFacing portraitSyncedFacing = (SkeletonFacing)255;
        bool portraitCreationFailed;

        public override string CurrentSkin => !IsDisposed && instance != null ? instance.CurrentSkin : null;
        public override string CurrentAnimation => !IsDisposed && instance != null ? StripPrefix(instance.CurrentAnimation) : null;
        public override bool CurrentLoop => !IsDisposed && instance != null && instance.CurrentLoop;
        public override float TimeScale => !IsDisposed && instance != null ? instance.TimeScale : 0f;
        public override Color Color => !IsDisposed && instance != null ? instance.Color : Color.white;
        public override bool FlipX => !IsDisposed && instance != null && instance.FlipX;

        protected override ISkeletonInstance ActiveInspectInstance => instance;

        internal override SkeletonAppearanceState LiveAppearance => IsDisposed ? null : appearance;

        protected override bool OnInitialize()
        {
            prefixes = Model.FacingRule?.AnimPrefixes;
            if (!TryAcquireAssetInstance(Model.PrimaryAsset, false, out asset, out instance)) return false;

            appearance.InitializeFrom(instance);
            instance.AnimationCompleted += HandleAnimationCompleted;
            instance.AnimationEvent += HandleAnimationEvent;
            instance.AnimationEventData += HandleAnimationEventData;

            string initialAnim = Model.Instance.InitialAnimation;
            if (!string.IsNullOrEmpty(initialAnim) && !SetAnimation(0, initialAnim, Model.Instance.Loop))
            {
                if (EffectiveStrictValidation)
                {
                    Log.Error($"[SpriteEvo] Initial animation '{initialAnim}' not found in '{Model.Id}' for facing {CurrentFacing}.");
                    return false;
                }
                Log.WarningOnce($"[SpriteEvo] Initial animation '{initialAnim}' not found in '{Model.Id}' for facing {CurrentFacing}; skipped.",
                    Gen.HashCombine(Model.Id?.GetHashCode() ?? 0, initialAnim.GetHashCode()));
            }

            return true;
        }

        public override string NormalizeAnimationName(string animationName) => StripPrefix(animationName);

        public override int GetGeometryVersion(SkeletonFacing facing)
        {
            if (IsDisposed || instance == null) return -1;

            if (RequiresAlternateFacingPose(facing) && portraitInstance != null)
            {
                return portraitInstance.GeometryVersion;
            }

            return instance.GeometryVersion;
        }

        public override void Advance(float deltaSeconds)
        {
            SkeletonControllerExtensions.DrainPendingCancellations();
            if (!IsDisposed && instance != null)
            {
                long perfStart = SkeletonPerfStats.BeginTimestamp();
                instance.Advance(deltaSeconds);
                if (perfStart != 0)
                {
                    SkeletonPerfStats.RecordAdvance(perfStart);
                }
                if (float.IsFinite(deltaSeconds) && deltaSeconds > 0f && appearance.TimeScale > 0f)
                {
                    trackClockRevision++;
                }
            }
        }

        public override void NotifyFacingChanged(SkeletonFacing facing)
        {
            if (IsDisposed || instance == null || facing == CurrentFacing) return;

            string oldPrefix = GetPrefix(CurrentFacing);
            string newPrefix = GetPrefix(facing);
            CurrentFacing = facing;
            if (oldPrefix == newPrefix) return;

            CopyTracksNormalized(
                instance,
                instance,
                tmpReadTracks,
                tmpResolvedTracks,
                (Self: this, Target: instance, Facing: facing),
                static (ctx, rawName) => ctx.Self.ResolveCached(ctx.Target, ctx.Self.StripPrefix(rawName), ctx.Facing),
                resetPhysics: false);
            trackStructureRevision++;
            trackClockRevision++;
        }

        public override SkeletonMapMeshes PrepareMeshes(SkeletonFacing facing, float maxSlotDepthSpan, SkeletonRenderEffect effect)
        {
            return PrepareMeshes(facing, maxSlotDepthSpan, effect, false);
        }

        public override SkeletonMapMeshes PrepareMeshes(SkeletonFacing facing, float maxSlotDepthSpan, SkeletonRenderEffect effect, bool suppressPoseModifier)
        {
            if (IsDisposed || instance == null || asset == null) return null;

            ISkeletonInstance renderInstance = GetAnchorInstance(facing);

            SkeletonFacing? geometryFacing = ResolveGeometryFacing(facing);
            PrepareRenderGeometry(renderInstance, facing, geometryFacing, suppressPoseModifier);
            if (IsDisposed || instance == null) return null;

            return UpdateMeshBank(meshBank, (int)facing, suppressPoseModifier, renderInstance, asset, maxSlotDepthSpan, effect);
        }

        internal override ISkeletonInstance GetAnchorInstance(SkeletonFacing facing)
        {
            ISkeletonInstance renderInstance = instance;
            if (RequiresAlternateFacingPose(facing))
            {
                ISkeletonInstance auxiliary = EnsurePortraitInstance();
                if (auxiliary != null)
                {
                    SyncPortraitInstance(auxiliary, facing);
                    renderInstance = auxiliary;
                }
            }

            return renderInstance;
        }

        public override ISkeletonInstance PrepareGraphicInstance(SkeletonFacing? facing)
        {
            if (IsDisposed || instance == null) return null;

            SkeletonFacing targetFacing = facing ?? CurrentFacing;
            SkeletonFacing? geometryFacing = ResolveGeometryFacing(targetFacing);
            if (RequiresAlternateFacingPose(targetFacing))
            {
                ISkeletonInstance auxiliary = EnsurePortraitInstance();
                if (auxiliary != null)
                {
                    SyncPortraitInstance(auxiliary, targetFacing);
                    PrepareInstanceGeometry(auxiliary, geometryFacing);
                    return IsDisposed ? null : auxiliary;
                }
            }

            PrepareInstanceGeometry(instance, geometryFacing);
            return IsDisposed ? null : instance;
        }

        public override bool IsPremultiplied(Material material)
        {
            return asset != null && asset.IsPremultiplied(material);
        }

        public override void GetActiveTrackIndices(List<int> trackIndices)
        {
            if (trackIndices == null) return;

            if (!IsDisposed && instance != null)
            {
                instance.GetActiveTrackIndices(trackIndices);
            }
            else
            {
                trackIndices.Clear();
            }
        }

        public override void ReadTrack(int track, List<TrackEntry> entries)
        {
            if (entries == null) return;
            if (IsDisposed || instance == null)
            {
                entries.Clear();
                return;
            }

            instance.ReadTrack(track, entries);
            for (int index = 0; index < entries.Count; index++)
            {
                TrackEntry entry = entries[index];
                if (entry != null && !string.IsNullOrEmpty(entry.animation))
                {
                    entry.animation = StripPrefix(entry.animation);
                }
            }
        }

        public override bool RestoreTrack(int track, List<TrackEntry> entries, bool resetPhysics)
        {
            if (IsDisposed || !RestorePrefixedTrack(instance, prefixes, track, entries, tmpResolvedTracks, resetPhysics))
            {
                return false;
            }

            trackStructureRevision++;
            trackClockRevision++;
            return true;
        }

        public override void SetDerivedOverlaySkins(IReadOnlyList<string> skins)
        {
            if (IsDisposed || instance == null) return;

            appearance.SetDerivedOverlaySkins(skins);
            instance.SetDerivedOverlaySkins(appearance.DerivedOverlaySkins);
        }

        public override void NotifyWorldTransform(Vector2 position, float rotationDegrees, Vector2 signedScale)
        {
            if (!IsDisposed && instance != null)
            {
                instance.NotifyWorldTransform(position, rotationDegrees, signedScale);
            }
        }

        public override void ResetToSetupPose()
        {
            if (IsDisposed || instance == null) return;

            instance.ResetToSetupPose();
            appearance.ClearAttachmentOverrides();
            if (portraitInstance != null)
            {
                portraitInstance.ResetToSetupPose();
                portraitAppearanceVersion = -1;
            }
        }

        public override void ResetWorldMotion()
        {
            if (!IsDisposed && instance != null)
            {
                instance.ResetWorldMotion();
                portraitInstance?.ResetWorldMotion();
            }
        }

        public override float PhysicsWind => !IsDisposed && instance != null ? instance.PhysicsWind : 0f;

        public override float PhysicsGravity => !IsDisposed && instance != null ? instance.PhysicsGravity : 0f;

        public override float PhysicsMixScale => !IsDisposed && instance != null ? instance.PhysicsMixScale : 1f;

        public override void PhysicsTranslate(Vector2 delta)
        {
            if (!IsDisposed && instance != null)
            {
                instance.PhysicsTranslate(delta);
            }
        }

        public override void PhysicsRotate(Vector2 center, float degrees)
        {
            if (!IsDisposed && instance != null)
            {
                instance.PhysicsRotate(center, degrees);
            }
        }

        public override void ResetPhysics()
        {
            if (!IsDisposed && instance != null)
            {
                instance.ResetPhysics();
                portraitInstance?.ResetPhysics();
            }
        }

        public override void SetPhysicsWind(float windOffset)
        {
            if (!IsDisposed && instance != null)
            {
                instance.SetPhysicsWind(windOffset);
                portraitInstance?.SetPhysicsWind(windOffset);
            }
        }

        public override void SetPhysicsGravity(float gravityOffset)
        {
            if (!IsDisposed && instance != null)
            {
                instance.SetPhysicsGravity(gravityOffset);
                portraitInstance?.SetPhysicsGravity(gravityOffset);
            }
        }

        public override void SetPhysicsMixScale(float mixScale)
        {
            if (!IsDisposed && instance != null)
            {
                instance.SetPhysicsMixScale(mixScale);
                portraitInstance?.SetPhysicsMixScale(mixScale);
            }
        }

        public override bool SetAnimation(int track, string animationName, bool loop)
        {
            return ApplyAnimation(track, animationName, loop, null);
        }

        public override bool SetAnimation(int track, string animationName, bool loop, float mixDuration)
        {
            return ApplyAnimation(track, animationName, loop, mixDuration);
        }

        public override bool AddAnimation(int track, string animationName, bool loop, float delay)
        {
            return QueueAnimation(track, animationName, loop, delay, null);
        }

        public override bool AddAnimation(int track, string animationName, bool loop, float delay, float mixDuration)
        {
            return QueueAnimation(track, animationName, loop, delay, mixDuration);
        }

        bool ApplyAnimation(int track, string animationName, bool loop, float? mixDuration)
        {
            if (IsDisposed || instance == null) return false;
            if (mixDuration.HasValue && !IsValidMixDuration(mixDuration.Value)) return false;

            string resolved = ResolveCached(instance, animationName, CurrentFacing);
            if (string.IsNullOrEmpty(resolved)) return false;

            bool applied = mixDuration.HasValue
                ? instance.SetAnimation(track, resolved, loop, mixDuration.Value)
                : instance.SetAnimation(track, resolved, loop);
            if (!applied) return false;

            trackStructureRevision++;
            trackClockRevision++;
            return true;
        }

        bool QueueAnimation(int track, string animationName, bool loop, float delay, float? mixDuration)
        {
            if (IsDisposed || instance == null) return false;
            if (mixDuration.HasValue && !IsValidMixDuration(mixDuration.Value)) return false;

            string resolved = ResolveCached(instance, animationName, CurrentFacing);
            if (string.IsNullOrEmpty(resolved)) return false;

            bool applied = mixDuration.HasValue
                ? instance.AddAnimation(track, resolved, loop, delay, mixDuration.Value)
                : instance.AddAnimation(track, resolved, loop, delay);
            if (!applied) return false;

            trackStructureRevision++;
            trackClockRevision++;
            return true;
        }

        public override bool SetEmptyAnimation(int track, float mixDuration)
        {
            if (IsDisposed || instance == null || !instance.SetEmptyAnimation(track, mixDuration))
            {
                return false;
            }

            trackStructureRevision++;
            trackClockRevision++;
            return true;
        }

        public override bool AddEmptyAnimation(int track, float mixDuration, float delay)
        {
            if (IsDisposed || instance == null || !instance.AddEmptyAnimation(track, mixDuration, delay))
            {
                return false;
            }

            trackStructureRevision++;
            trackClockRevision++;
            return true;
        }

        public override string GetAnimation(int track) => !IsDisposed && instance != null ? StripPrefix(instance.GetAnimation(track)) : null;
        public override bool GetLoop(int track) => !IsDisposed && instance != null && instance.GetLoop(track);
        public override bool HasAnimation(string animationName) => !IsDisposed && instance != null && ResolveCached(instance, animationName, CurrentFacing) != null;
        public override bool HasSkin(string skinName) => !IsDisposed && instance != null && instance.HasSkin(skinName);
        public override bool HasSlot(string slotName) => !IsDisposed && instance != null && instance.HasSlot(slotName);
        public override bool HasAttachment(string slotName, string attachmentName) => !IsDisposed && instance != null && instance.HasAttachment(slotName, attachmentName);

        public override bool TryGetAnimationDuration(string animationName, out float duration)
        {
            duration = 0f;
            if (IsDisposed || instance == null) return false;

            string resolved = ResolveCached(instance, animationName, CurrentFacing);
            return !string.IsNullOrEmpty(resolved) && instance.TryGetAnimationDuration(resolved, out duration);
        }

        public override bool TryGetEventTime(string animationName, string eventName, out float time)
        {
            time = 0f;
            if (IsDisposed || instance == null) return false;

            string resolved = ResolveCached(instance, animationName, CurrentFacing);
            return !string.IsNullOrEmpty(resolved) && instance.TryGetEventTime(resolved, eventName, out time);
        }

        public override void GetAnimationEvents(string animationName, List<SkeletonAnimationEventKey> results)
        {
            if (results == null) return;

            results.Clear();
            if (IsDisposed || instance == null) return;

            string resolved = ResolveCached(instance, animationName, CurrentFacing);
            if (!string.IsNullOrEmpty(resolved))
            {
                instance.GetAnimationEvents(resolved, results);
            }
        }

        public override bool SetTrackTimeScale(int track, float timeScale)
        {
            if (IsDisposed || instance == null || !instance.SetTrackTimeScale(track, timeScale)) return false;

            trackStructureRevision++;
            trackClockRevision++;
            return true;
        }

        public override bool SetTrackTime(int track, float trackTime)
        {
            if (IsDisposed || instance == null || !instance.SetTrackTime(track, trackTime)) return false;

            trackClockRevision++;
            return true;
        }

        public override bool TryGetTrackTime(int track, out float trackTime)
        {
            if (IsDisposed || instance == null)
            {
                trackTime = 0f;
                return false;
            }
            return instance.TryGetTrackTime(track, out trackTime);
        }

        public override void SetPoseModifier(Action<ISkeletonPoseContext> modifier)
        {
            if (!IsDisposed && instance != null) instance.SetPoseModifier(modifier);
        }

        public override void InvalidatePose()
        {
            if (!IsDisposed && instance != null) instance.InvalidatePose();
        }

        public override bool SetTrackAlpha(int track, float alpha)
        {
            if (IsDisposed || instance == null || !instance.SetTrackAlpha(track, alpha)) return false;

            trackStructureRevision++;
            trackClockRevision++;
            return true;
        }

        public override bool ClearTrack(int track)
        {
            if (IsDisposed || instance == null || !instance.ClearTrack(track)) return false;

            trackStructureRevision++;
            trackClockRevision++;
            return true;
        }

        public override bool TryGetBoneLocalTransform(string boneName, out SkeletonBoneTransform transform)
        {
            if (IsDisposed || instance == null)
            {
                transform = default;
                return false;
            }

            return instance.TryGetBoneLocalTransform(boneName, out transform);
        }

        public override bool TryGetBoneLocalTransform(SkeletonFacing facing, string boneName, out SkeletonBoneTransform transform)
        {
            if (IsDisposed || instance == null)
            {
                transform = default;
                return false;
            }

            if (RequiresAlternateFacingPose(facing))
            {
                ISkeletonInstance auxiliary = EnsurePortraitInstance();
                if (auxiliary != null)
                {
                    SyncPortraitInstance(auxiliary, facing);
                    return auxiliary.TryGetBoneLocalTransform(boneName, out transform);
                }
            }

            return instance.TryGetBoneLocalTransform(boneName, out transform);
        }

        public override bool SetSkin(string skinName)
        {
            if (IsDisposed || instance == null || !instance.SetSkin(skinName)) return false;

            appearance.BaseSkin = skinName;
            appearance.BaseSkinExplicit = true;
            appearance.Version++;
            return true;
        }

        public override bool SetOverlaySkin(string layerKey, string skinName, int order)
        {
            if (IsDisposed || instance == null || string.IsNullOrEmpty(layerKey)) return false;

            if (string.IsNullOrEmpty(skinName)) return ClearOverlaySkin(layerKey);

            if (!instance.SetOverlaySkin(layerKey, skinName, order)) return false;

            appearance.SetOverlaySkin(layerKey, skinName, order);
            return true;
        }

        public override bool ClearOverlaySkin(string layerKey)
        {
            if (IsDisposed || instance == null || !instance.ClearOverlaySkin(layerKey)) return false;

            appearance.ClearOverlaySkin(layerKey);
            return true;
        }

        public override string GetOverlaySkin(string layerKey)
        {
            return !IsDisposed ? appearance.GetOverlaySkin(layerKey) : null;
        }

        public override void GetOverlaySkinLayers(List<OverlaySkinLayer> results)
        {
            if (results == null) return;
            if (!IsDisposed)
            {
                appearance.GetOverlaySkinLayers(results);
                return;
            }
            results.Clear();
        }

        public override bool SetAttachment(string slotName, string attachmentName)
        {
            if (IsDisposed || instance == null || !instance.SetAttachment(slotName, attachmentName))
            {
                return false;
            }

            appearance.SetAttachment(slotName, attachmentName);
            portraitInstance?.ClearExternalAttachment(slotName);
            return true;
        }

        public override bool SetExternalAttachment(
            string slotName,
            SkeletonDataAsset sourceAsset,
            string sourceSkin,
            string sourceSlot,
            string sourceAttachment)
        {
            if (IsDisposed ||
                instance == null ||
                !instance.SetExternalAttachment(slotName, sourceAsset, sourceSkin, sourceSlot, sourceAttachment))
            {
                return false;
            }

            appearance.SetExternalAttachment(slotName, sourceAsset, sourceSkin, sourceSlot, sourceAttachment);
            portraitInstance?.ClearExternalAttachment(slotName);
            return true;
        }

        public override bool ClearExternalAttachment(string slotName)
        {
            if (IsDisposed || instance == null || !instance.ClearExternalAttachment(slotName)) return false;

            appearance.ClearExternalAttachment(slotName);
            portraitInstance?.ClearExternalAttachment(slotName);
            return true;
        }

        public override bool SetSlotColor(string slotName, Color color)
        {
            if (IsDisposed || instance == null || !instance.SetSlotColor(slotName, color)) return false;

            appearance.SetSlotColor(slotName, color);
            return true;
        }

        public override bool ClearSlotColor(string slotName)
        {
            if (IsDisposed || instance == null || !instance.ClearSlotColor(slotName)) return false;

            appearance.ClearSlotColor(slotName);
            return true;
        }

        public override bool SetTimeScale(float value)
        {
            if (IsDisposed || instance == null || !instance.SetTimeScale(value)) return false;

            appearance.TimeScale = value;
            appearance.TimeScaleExplicit = true;
            appearance.Version++;
            return true;
        }

        public override bool SetColor(Color color)
        {
            if (IsDisposed || instance == null || !instance.SetColor(color)) return false;

            appearance.Color = color;
            appearance.Version++;
            return true;
        }

        public override bool SetFlipX(bool flipX)
        {
            if (IsDisposed || instance == null || !instance.SetFlipX(flipX)) return false;

            appearance.FlipX = flipX;
            appearance.Version++;
            return true;
        }

        protected override void OnDispose()
        {
            ISkeletonInstance oldInstance = instance;
            ISkeletonInstance oldPortrait = portraitInstance;
            SkeletonDataAsset oldAsset = asset;
            instance = null;
            portraitInstance = null;
            asset = null;
            appearance.Clear();
            animNameCache.Clear();
            tmpReadTracks.Clear();
            tmpResolvedTracks.Clear();

            meshBank.Dispose();

            Exception firstError = null;
            try
            {
                try
                {
                    oldPortrait?.Dispose();
                }
                catch (Exception exception)
                {
                    firstError ??= exception;
                }

                if (oldInstance != null)
                {
                    oldInstance.AnimationCompleted -= HandleAnimationCompleted;
                    oldInstance.AnimationEvent -= HandleAnimationEvent;
                    oldInstance.AnimationEventData -= HandleAnimationEventData;
                    try
                    {
                        oldInstance.Dispose();
                    }
                    catch (Exception exception)
                    {
                        firstError ??= exception;
                    }
                }
            }
            finally
            {
                oldAsset?.ReleaseInstance();
            }

            if (firstError != null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(firstError).Throw();
            }
        }

        string GetPrefix(SkeletonFacing facing) => prefixes?.GetPrefix(facing);
        string StripPrefix(string rawName) => animNameCache.StripPrefix(prefixes, rawName);
        string ResolveCached(ISkeletonInstance target, string logicalName, SkeletonFacing facing) => animNameCache.ResolvePrefixed(target, prefixes, logicalName, facing);
        bool RequiresAlternateFacingPose(SkeletonFacing facing) => facing != CurrentFacing && GetPrefix(facing) != GetPrefix(CurrentFacing);

        ISkeletonInstance EnsurePortraitInstance()
        {
            if (portraitInstance != null || portraitCreationFailed || asset == null) return portraitInstance;

            if (!TryCreateSiblingInstance(asset, Model.PrimaryAsset, false, out portraitInstance))
            {
                portraitCreationFailed = true;
                return null;
            }

            if (instance != null)
            {
                portraitInstance.SetPhysicsWind(instance.PhysicsWind);
                portraitInstance.SetPhysicsGravity(instance.PhysicsGravity);
                portraitInstance.SetPhysicsMixScale(instance.PhysicsMixScale);
            }
            portraitAppearanceVersion = -1;
            portraitSyncedStructureRevision = -1;
            portraitSyncedClockRevision = -1;
            portraitSyncedFacing = (SkeletonFacing)255;
            return portraitInstance;
        }

        void SyncPortraitInstance(ISkeletonInstance target, SkeletonFacing facing)
        {
            SyncAuxiliaryAppearance(target, appearance, ref portraitAppearanceVersion);
            if (portraitSyncedStructureRevision == trackStructureRevision &&
                portraitSyncedClockRevision == trackClockRevision &&
                portraitSyncedFacing == facing)
            {
                return;
            }

            SyncAuxiliaryTracks(
                instance,
                target,
                ref portraitSyncedStructureRevision,
                ref portraitSyncedClockRevision,
                ref portraitSyncedFacing,
                trackStructureRevision,
                trackClockRevision,
                facing,
                tmpReadTracks,
                tmpResolvedTracks,
                (Self: this, Target: target, Facing: facing),
                static (ctx, rawName) => ctx.Self.ResolveCached(ctx.Target, ctx.Self.StripPrefix(rawName), ctx.Facing));
        }

        void HandleAnimationCompleted(int track, string animationName) => RaiseAnimationCompleted(track, StripPrefix(animationName));
        void HandleAnimationEvent(int track, string eventName) => RaiseAnimationEvent(track, eventName);
        void HandleAnimationEventData(SkeletonEventData eventData) => RaiseAnimationEventData(in eventData);
    }
}
