using SpriteEvo.Assets;
using SpriteEvo.Profiler;
using SpriteEvo.Rendering;
using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace SpriteEvo.Runtime
{
    public class MultiFaceSkeletonAnimator : SkeletonAnimatorBase
    {
        class FaceSlot
        {
            public readonly SkeletonAssetSource AssetSource;
            public readonly SkeletonMeshCacheBank MeshBank = new();
            public readonly FacingAnimationLookupCache AnimNameCache = new();

            public SkeletonDataAsset Asset;
            public ISkeletonInstance Instance;
            public ISkeletonInstance AuxiliaryInstance;

            public int SyncedAppearanceVersion = -1;
            public int SyncedStructureRevision = -1;
            public int SyncedClockRevision = -1;
            public SkeletonFacing SyncedFacing = (SkeletonFacing)255;

            public int AuxiliaryAppearanceVersion = -1;
            public int AuxiliarySyncedStructureRevision = -1;
            public int AuxiliarySyncedClockRevision = -1;
            public SkeletonFacing AuxiliarySyncedFacing = (SkeletonFacing)255;

            public bool LoadFailed;
            public int FailedClearGeneration;
            public bool AuxiliaryLoadFailed;

            public FaceSlot(SkeletonAssetSource assetSource)
            {
                AssetSource = assetSource;
            }
        }

        readonly List<FaceSlot> faces = [];
        readonly int[] faceIndexByFacing = new int[4];
        readonly List<TrackEntry> tmpReadTracks = [];
        readonly List<TrackEntry> tmpResolvedTracks = [];
        readonly SkeletonAppearanceState appearance = new();
        readonly FacingAnimationLookupCache sharedPrefixCache = new();

        FacingAnimPrefixes prefixes;
        int primaryFaceIndex = -1;
        int activeFaceIndex = -1;
        int trackStructureRevision;
        int trackClockRevision;
        float physicsWind;
        float physicsGravity;
        float physicsMixScale = 1f;
        Action<ISkeletonPoseContext> poseModifier;

        ISkeletonInstance ActiveInstance
        {
            get
            {
                if (IsDisposed || activeFaceIndex < 0 || activeFaceIndex >= faces.Count) return null;

                return faces[activeFaceIndex].Instance;
            }
        }

        public override string CurrentSkin => ActiveInstance != null ? ActiveInstance.CurrentSkin : appearance.BaseSkin;
        public override string CurrentAnimation => ActiveInstance != null ? StripPrefix(ActiveInstance.CurrentAnimation) : null;
        public override bool CurrentLoop => ActiveInstance != null && ActiveInstance.CurrentLoop;
        public override float TimeScale => ActiveInstance != null ? ActiveInstance.TimeScale : appearance.TimeScale;
        public override Color Color => ActiveInstance != null ? ActiveInstance.Color : appearance.Color;
        public override bool FlipX => ActiveInstance != null ? ActiveInstance.FlipX : appearance.FlipX;

        internal override SkeletonAppearanceState LiveAppearance => IsDisposed ? null : appearance;

        protected override ISkeletonInstance ActiveInspectInstance => ActiveInstance;

        protected override bool OnInitialize()
        {
            prefixes = Model.FacingRule?.AnimPrefixes;
            if (Model.PrimaryAsset == null) return false;

            primaryFaceIndex = GetOrAddFaceSlot(Model.PrimaryAsset);

            for (int facingInt = 0; facingInt < 4; facingInt++)
            {
                SkeletonAssetSource resolvedAsset = Model.ResolveAsset((SkeletonFacing)facingInt);
                if (resolvedAsset == null) return false;

                faceIndexByFacing[facingInt] = GetOrAddFaceSlot(resolvedAsset);
            }

            int initialFaceIndex = faceIndexByFacing[(int)CurrentFacing];
            if (!TryLoadFace(faces[initialFaceIndex], !UsesAnimPrefixes))
            {
                if (initialFaceIndex == primaryFaceIndex || !TryLoadFace(faces[primaryFaceIndex], !UsesAnimPrefixes))
                {
                    return false;
                }
                initialFaceIndex = primaryFaceIndex;
            }

            FaceSlot initial = faces[initialFaceIndex];
            activeFaceIndex = initialFaceIndex;
            appearance.InitializeFrom(initial.Instance);
            initial.SyncedAppearanceVersion = appearance.Version;
            HookFaceEvents(initial.Instance);

            string initialAnim = Model.Instance.InitialAnimation;
            if (UsesAnimPrefixes && !string.IsNullOrEmpty(initialAnim))
            {
                if (!SetAnimation(0, initialAnim, Model.Instance.Loop))
                {
                    if (EffectiveStrictValidation)
                    {
                        Log.Error($"[SpriteEvo] Initial animation '{initialAnim}' not found in '{Model.Id}' for facing {CurrentFacing}.");
                        return false;
                    }
                    Log.WarningOnce($"[SpriteEvo] Initial animation '{initialAnim}' not found in '{Model.Id}' for facing {CurrentFacing}; skipped.",
                        Gen.HashCombine(Model.Id?.GetHashCode() ?? 0, initialAnim.GetHashCode()));
                }
            }

            return true;
        }

        public override int GetGeometryVersion(SkeletonFacing facing)
        {
            if (IsDisposed || faces.Count == 0) return -1;

            int index = faceIndexByFacing[(int)facing];
            FaceSlot slot = faces[index];
            if (index == activeFaceIndex && RequiresAlternatePrefixOnSameSlot(facing) && slot.AuxiliaryInstance != null)
            {
                return slot.AuxiliaryInstance.GeometryVersion;
            }
            if (slot.Instance != null) return slot.Instance.GeometryVersion;

            ISkeletonInstance fallback = ResolveFallbackInstance();
            return fallback != null ? fallback.GeometryVersion : -1;
        }

        public override void Advance(float deltaSeconds)
        {
            SkeletonControllerExtensions.DrainPendingCancellations();
            ISkeletonInstance active = ActiveInstance;
            if (active != null)
            {
                long perfStart = SkeletonPerfStats.BeginTimestamp();
                active.Advance(deltaSeconds);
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
            if (IsDisposed || facing == CurrentFacing) return;

            string oldPrefix = prefixes?.GetPrefix(CurrentFacing);
            string newPrefix = prefixes?.GetPrefix(facing);
            int targetIndex = EnsureFaceIndexOrFallback(facing);
            if (targetIndex >= 0 && targetIndex != activeFaceIndex)
            {
                FaceSlot previous = activeFaceIndex >= 0 ? faces[activeFaceIndex] : null;
                FaceSlot next = faces[targetIndex];
                if (previous?.Instance == null || CanMapPrimaryTrack(previous.Instance, next, facing))
                {
                    SwitchActiveFace(targetIndex, facing, true);
                }
            }
            else if (targetIndex >= 0 && UsesAnimPrefixes && oldPrefix != newPrefix && ActiveInstance != null)
            {
                FaceSlot activeSlot = faces[activeFaceIndex];
                ISkeletonInstance active = activeSlot.Instance;
                CopyTracksNormalized(
                    active,
                    active,
                    tmpReadTracks,
                    tmpResolvedTracks,
                    (Self: this, Slot: activeSlot, Target: active, Facing: facing),
                    static (ctx, rawName) => ctx.Self.ResolveForSlot(ctx.Slot, ctx.Target, ctx.Self.StripPrefix(rawName), ctx.Facing),
                    resetPhysics: false);
                trackStructureRevision++;
                trackClockRevision++;
            }
            CurrentFacing = facing;
        }

        public override SkeletonMapMeshes PrepareMeshes(SkeletonFacing facing, float maxSlotDepthSpan, SkeletonRenderEffect effect)
        {
            return PrepareMeshes(facing, maxSlotDepthSpan, effect, false);
        }

        public override SkeletonMapMeshes PrepareMeshes(SkeletonFacing facing, float maxSlotDepthSpan, SkeletonRenderEffect effect, bool suppressPoseModifier)
        {
            if (IsDisposed || faces.Count == 0 || !TryPrepareRenderInstance(facing, out FaceSlot renderFace, out ISkeletonInstance renderInstance))
            {
                return null;
            }

            SkeletonFacing? geometryFacing = ResolveGeometryFacing(facing);
            int cacheSlot = UsesSlotFiltering || UsesAnimPrefixes ? (int)facing : 0;
            PrepareRenderGeometry(renderInstance, facing, geometryFacing, suppressPoseModifier);
            if (IsDisposed || renderFace.Instance == null) return null;

            return UpdateMeshBank(
                renderFace.MeshBank,
                cacheSlot,
                suppressPoseModifier,
                renderInstance,
                renderFace.Asset,
                maxSlotDepthSpan,
                effect);
        }

        internal override ISkeletonInstance GetAnchorInstance(SkeletonFacing facing)
        {
            return faces.Count > 0 && TryPrepareRenderInstance(facing, out _, out ISkeletonInstance instance) ? instance : null;
        }

        public override ISkeletonInstance PrepareGraphicInstance(SkeletonFacing? facing)
        {
            if (IsDisposed || faces.Count == 0) return null;

            SkeletonFacing targetFacing = facing ?? CurrentFacing;
            if (!TryPrepareRenderInstance(targetFacing, out _, out ISkeletonInstance renderInstance)) return null;

            SkeletonFacing? geometryFacing = ResolveGeometryFacing(targetFacing);
            PrepareInstanceGeometry(renderInstance, geometryFacing);
            return IsDisposed ? null : renderInstance;
        }

        public override bool IsPremultiplied(Material material)
        {
            if (material == null) return false;

            for (int index = 0; index < faces.Count; index++)
            {
                SkeletonDataAsset faceAsset = faces[index].Asset;
                if (faceAsset != null && faceAsset.IsPremultiplied(material)) return true;
            }

            return false;
        }

        public override void GetActiveTrackIndices(List<int> trackIndices)
        {
            if (trackIndices == null) return;

            if (ActiveInstance != null)
            {
                ActiveInstance.GetActiveTrackIndices(trackIndices);
            }
            else
            {
                trackIndices.Clear();
            }
        }

        public override void ReadTrack(int track, List<TrackEntry> entries)
        {
            if (entries == null) return;

            ISkeletonInstance active = ActiveInstance;
            if (active == null)
            {
                entries.Clear();
                return;
            }

            active.ReadTrack(track, entries);
            if (UsesAnimPrefixes)
            {
                for (int index = 0; index < entries.Count; index++)
                {
                    TrackEntry entry = entries[index];
                    if (entry != null && !string.IsNullOrEmpty(entry.animation))
                    {
                        entry.animation = StripPrefix(entry.animation);
                    }
                }
            }
        }

        internal override void PreparePrimaryTrackFace(string currentAnimation)
        {
            if (IsDisposed || string.IsNullOrEmpty(currentAnimation)) return;

            int desiredIndex = EnsureFaceIndexOrFallback(CurrentFacing);
            if (desiredIndex >= 0 &&
                desiredIndex != activeFaceIndex &&
                faces[desiredIndex].Instance != null &&
                ResolveForInstance(faces[desiredIndex].Instance, currentAnimation, CurrentFacing) != null)
            {
                SwitchActiveFace(desiredIndex, CurrentFacing, false);
            }
        }

        public override bool RestoreTrack(int track, List<TrackEntry> entries, bool resetPhysics)
        {
            if (IsDisposed || entries == null) return false;

            if (track == 0)
            {
                string currentAnim = FindCurrentAnimationName(entries);
                if (!string.IsNullOrEmpty(currentAnim))
                {
                    int desiredIndex = EnsureFaceIndexOrFallback(CurrentFacing);
                    if (desiredIndex >= 0 &&
                        desiredIndex != activeFaceIndex &&
                        faces[desiredIndex].Instance != null &&
                        ResolveForInstance(faces[desiredIndex].Instance, currentAnim, CurrentFacing) != null)
                    {
                        SwitchActiveFace(desiredIndex, CurrentFacing, false);
                    }
                }
            }

            ISkeletonInstance active = ActiveInstance;
            if (active == null) return false;

            bool restored = UsesAnimPrefixes
                ? RestorePrefixedTrack(active, prefixes, track, entries, tmpResolvedTracks, resetPhysics)
                : active.RestoreTrack(track, entries, resetPhysics);
            if (!restored) return false;

            trackStructureRevision++;
            trackClockRevision++;
            return true;
        }

        static string FindCurrentAnimationName(List<TrackEntry> entries)
        {
            for (int index = 0; index < entries.Count; index++)
            {
                TrackEntry entry = entries[index];
                if (entry != null && entry.part == TrackPart.Current)
                {
                    return entry.animation;
                }
            }
            return null;
        }

        public override void SetDerivedOverlaySkins(IReadOnlyList<string> skins)
        {
            if (IsDisposed) return;

            appearance.SetDerivedOverlaySkins(skins);
            if (ActiveInstance != null)
            {
                ActiveInstance.SetDerivedOverlaySkins(appearance.DerivedOverlaySkins);
                faces[activeFaceIndex].SyncedAppearanceVersion = appearance.Version;
            }
        }

        public override void NotifyWorldTransform(Vector2 position, float rotationDegrees, Vector2 signedScale)
        {
            ActiveInstance?.NotifyWorldTransform(position, rotationDegrees, signedScale);
        }

        public override void ResetToSetupPose()
        {
            if (IsDisposed) return;

            appearance.ClearAttachmentOverrides();
            for (int index = 0; index < faces.Count; index++)
            {
                FaceSlot slot = faces[index];
                if (slot.Instance != null)
                {
                    slot.Instance.ResetToSetupPose();
                    slot.SyncedAppearanceVersion = index == activeFaceIndex ? appearance.Version : -1;
                }
                if (slot.AuxiliaryInstance != null)
                {
                    slot.AuxiliaryInstance.ResetToSetupPose();
                    slot.AuxiliaryAppearanceVersion = -1;
                }
            }
        }

        public override void ResetWorldMotion()
        {
            for (int index = 0; index < faces.Count; index++)
            {
                FaceSlot slot = faces[index];
                slot.Instance?.ResetWorldMotion();
                slot.AuxiliaryInstance?.ResetWorldMotion();
            }
        }

        public override float PhysicsWind => ActiveInstance != null ? ActiveInstance.PhysicsWind : physicsWind;

        public override float PhysicsGravity => ActiveInstance != null ? ActiveInstance.PhysicsGravity : physicsGravity;

        public override float PhysicsMixScale => ActiveInstance != null ? ActiveInstance.PhysicsMixScale : physicsMixScale;

        public override void PhysicsTranslate(Vector2 delta)
        {
            ActiveInstance?.PhysicsTranslate(delta);
        }

        public override void PhysicsRotate(Vector2 center, float degrees)
        {
            ActiveInstance?.PhysicsRotate(center, degrees);
        }

        public override void ResetPhysics()
        {
            for (int index = 0; index < faces.Count; index++)
            {
                FaceSlot slot = faces[index];
                slot.Instance?.ResetPhysics();
                slot.AuxiliaryInstance?.ResetPhysics();
            }
        }

        public override void SetPhysicsWind(float windOffset)
        {
            if (IsDisposed || !float.IsFinite(windOffset)) return;

            physicsWind = windOffset;
            for (int index = 0; index < faces.Count; index++)
            {
                FaceSlot slot = faces[index];
                slot.Instance?.SetPhysicsWind(windOffset);
                slot.AuxiliaryInstance?.SetPhysicsWind(windOffset);
            }
        }

        public override void SetPhysicsGravity(float gravityOffset)
        {
            if (IsDisposed || !float.IsFinite(gravityOffset)) return;

            physicsGravity = gravityOffset;
            for (int index = 0; index < faces.Count; index++)
            {
                FaceSlot slot = faces[index];
                slot.Instance?.SetPhysicsGravity(gravityOffset);
                slot.AuxiliaryInstance?.SetPhysicsGravity(gravityOffset);
            }
        }

        public override void SetPhysicsMixScale(float mixScale)
        {
            if (IsDisposed || !float.IsFinite(mixScale)) return;

            float clamped = Mathf.Clamp01(mixScale);
            physicsMixScale = clamped;
            for (int index = 0; index < faces.Count; index++)
            {
                FaceSlot slot = faces[index];
                slot.Instance?.SetPhysicsMixScale(clamped);
                slot.AuxiliaryInstance?.SetPhysicsMixScale(clamped);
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
            ISkeletonInstance active = ActiveInstance;
            if (active == null) return false;

            if (mixDuration.HasValue && !IsValidMixDuration(mixDuration.Value)) return false;

            if (track == 0)
            {
                int desiredIndex = EnsureFaceIndexOrFallback(CurrentFacing);
                if (desiredIndex >= 0 &&
                    desiredIndex != activeFaceIndex &&
                    ResolveForInstance(faces[desiredIndex].Instance, animationName, CurrentFacing) != null)
                {
                    SwitchActiveFace(desiredIndex, CurrentFacing, true);
                    active = ActiveInstance;
                }
            }

            string resolved = ResolveForInstance(active, animationName, CurrentFacing);
            if (string.IsNullOrEmpty(resolved)) return false;

            bool applied = mixDuration.HasValue
                ? active.SetAnimation(track, resolved, loop, mixDuration.Value)
                : active.SetAnimation(track, resolved, loop);
            if (!applied) return false;

            trackStructureRevision++;
            trackClockRevision++;
            return true;
        }

        bool QueueAnimation(int track, string animationName, bool loop, float delay, float? mixDuration)
        {
            ISkeletonInstance active = ActiveInstance;
            if (active == null) return false;

            if (mixDuration.HasValue && !IsValidMixDuration(mixDuration.Value)) return false;

            string resolved = ResolveForInstance(active, animationName, CurrentFacing);
            if (string.IsNullOrEmpty(resolved)) return false;

            bool applied = mixDuration.HasValue
                ? active.AddAnimation(track, resolved, loop, delay, mixDuration.Value)
                : active.AddAnimation(track, resolved, loop, delay);
            if (!applied) return false;

            trackStructureRevision++;
            trackClockRevision++;
            return true;
        }

        public override bool SetEmptyAnimation(int track, float mixDuration)
        {
            if (ActiveInstance == null || !ActiveInstance.SetEmptyAnimation(track, mixDuration)) return false;

            trackStructureRevision++;
            trackClockRevision++;
            return true;
        }

        public override bool AddEmptyAnimation(int track, float mixDuration, float delay)
        {
            if (ActiveInstance == null || !ActiveInstance.AddEmptyAnimation(track, mixDuration, delay))
            {
                return false;
            }

            trackStructureRevision++;
            trackClockRevision++;
            return true;
        }

        public override string NormalizeAnimationName(string animationName) => StripPrefix(animationName);

        public override string GetAnimation(int track) => ActiveInstance != null ? StripPrefix(ActiveInstance.GetAnimation(track)) : null;
        public override bool GetLoop(int track) => ActiveInstance != null && ActiveInstance.GetLoop(track);

        // 检查活动面以及当前朝向对应的目标面（0 号轨道播动画可自动切回目标面，叠加轨仅作用在当前活动面）。
        public override bool HasAnimation(string animationName)
        {
            ISkeletonInstance active = ActiveInstance;
            if (active != null && ResolveForInstance(active, animationName, CurrentFacing) != null)
            {
                return true;
            }

            int desiredIndex = faceIndexByFacing[(int)CurrentFacing];
            if (desiredIndex != activeFaceIndex &&
                (uint)desiredIndex < (uint)faces.Count &&
                faces[desiredIndex].Instance != null)
            {
                return ResolveForInstance(faces[desiredIndex].Instance, animationName, CurrentFacing) != null;
            }

            return false;
        }

        public override bool HasSkin(string skinName)
        {
            if (IsDisposed || string.IsNullOrEmpty(skinName)) return false;

            if (ActiveInstance != null && ActiveInstance.HasSkin(skinName)) return true;

            return AnyOtherFaceHasSkin(skinName, out _);
        }

        public override bool HasSlot(string slotName)
        {
            if (IsDisposed || string.IsNullOrEmpty(slotName)) return false;

            if (ActiveInstance != null && ActiveInstance.HasSlot(slotName)) return true;

            return AnyOtherFaceHasSlot(slotName, out _);
        }

        public override bool HasAttachment(string slotName, string attachmentName)
        {
            if (IsDisposed || string.IsNullOrEmpty(slotName) || string.IsNullOrEmpty(attachmentName))
            {
                return false;
            }

            if (ActiveInstance != null && ActiveInstance.HasAttachment(slotName, attachmentName)) return true;

            for (int index = 0; index < faces.Count; index++)
            {
                if (index == activeFaceIndex) continue;

                FaceSlot slot = faces[index];
                if (slot.Instance != null)
                {
                    if (slot.Instance.HasAttachment(slotName, attachmentName)) return true;
                }
                else if (TryResolveFaceDataAsset(slot, out SkeletonDataAsset faceAsset) &&
                    faceAsset.HasAttachment(slotName, attachmentName))
                {
                    return true;
                }
            }

            return false;
        }

        public override bool TryGetAnimationDuration(string animationName, out float duration)
        {
            duration = 0f;
            ISkeletonInstance active = ActiveInstance;
            if (active != null)
            {
                string resolved = ResolveForInstance(active, animationName, CurrentFacing);
                if (!string.IsNullOrEmpty(resolved) && active.TryGetAnimationDuration(resolved, out duration))
                {
                    return true;
                }
            }

            int desiredIndex = faceIndexByFacing[(int)CurrentFacing];
            if (desiredIndex != activeFaceIndex &&
                (uint)desiredIndex < (uint)faces.Count &&
                faces[desiredIndex].Instance != null)
            {
                ISkeletonInstance desired = faces[desiredIndex].Instance;
                string resolved = ResolveForInstance(desired, animationName, CurrentFacing);
                return !string.IsNullOrEmpty(resolved) && desired.TryGetAnimationDuration(resolved, out duration);
            }

            return false;
        }

        public override bool TryGetEventTime(string animationName, string eventName, out float time)
        {
            time = 0f;
            ISkeletonInstance active = ActiveInstance;
            if (active != null)
            {
                string resolved = ResolveForInstance(active, animationName, CurrentFacing);
                if (!string.IsNullOrEmpty(resolved) && active.TryGetEventTime(resolved, eventName, out time))
                {
                    return true;
                }
            }

            int desiredIndex = faceIndexByFacing[(int)CurrentFacing];
            if (desiredIndex != activeFaceIndex &&
                (uint)desiredIndex < (uint)faces.Count &&
                faces[desiredIndex].Instance != null)
            {
                ISkeletonInstance desired = faces[desiredIndex].Instance;
                string resolved = ResolveForInstance(desired, animationName, CurrentFacing);
                return !string.IsNullOrEmpty(resolved) && desired.TryGetEventTime(resolved, eventName, out time);
            }

            return false;
        }

        public override void GetAnimationEvents(string animationName, List<SkeletonAnimationEventKey> results)
        {
            if (results == null) return;

            results.Clear();
            ISkeletonInstance active = ActiveInstance;
            if (active != null)
            {
                string resolved = ResolveForInstance(active, animationName, CurrentFacing);
                if (!string.IsNullOrEmpty(resolved))
                {
                    active.GetAnimationEvents(resolved, results);
                    return;
                }
            }

            int desiredIndex = faceIndexByFacing[(int)CurrentFacing];
            if (desiredIndex != activeFaceIndex &&
                (uint)desiredIndex < (uint)faces.Count &&
                faces[desiredIndex].Instance != null)
            {
                ISkeletonInstance desired = faces[desiredIndex].Instance;
                string resolved = ResolveForInstance(desired, animationName, CurrentFacing);
                if (!string.IsNullOrEmpty(resolved))
                {
                    desired.GetAnimationEvents(resolved, results);
                }
            }
        }

        public override bool SetTrackTimeScale(int track, float timeScale)
        {
            if (ActiveInstance == null || !ActiveInstance.SetTrackTimeScale(track, timeScale)) return false;

            trackStructureRevision++;
            trackClockRevision++;
            return true;
        }

        public override bool SetTrackTime(int track, float trackTime)
        {
            if (ActiveInstance == null || !ActiveInstance.SetTrackTime(track, trackTime)) return false;

            trackClockRevision++;
            return true;
        }

        public override bool TryGetTrackTime(int track, out float trackTime)
        {
            ISkeletonInstance active = ActiveInstance;
            if (active == null)
            {
                trackTime = 0f;
                return false;
            }
            return active.TryGetTrackTime(track, out trackTime);
        }

        public override bool SetTrackAlpha(int track, float alpha)
        {
            if (ActiveInstance == null || !ActiveInstance.SetTrackAlpha(track, alpha)) return false;

            trackStructureRevision++;
            trackClockRevision++;
            return true;
        }

        public override bool ClearTrack(int track)
        {
            if (ActiveInstance == null || !ActiveInstance.ClearTrack(track)) return false;

            trackStructureRevision++;
            trackClockRevision++;
            return true;
        }

        public override bool TryGetBoneLocalTransform(string boneName, out SkeletonBoneTransform transform)
        {
            ISkeletonInstance active = ActiveInstance;
            if (active == null)
            {
                transform = default;
                return false;
            }

            return active.TryGetBoneLocalTransform(boneName, out transform);
        }

        public override bool TryGetBoneLocalTransform(SkeletonFacing facing, string boneName, out SkeletonBoneTransform transform)
        {
            if (IsDisposed || faces.Count == 0 || !TryPrepareRenderInstance(facing, out _, out ISkeletonInstance renderInstance))
            {
                transform = default;
                return false;
            }

            return renderInstance.TryGetBoneLocalTransform(boneName, out transform);
        }

        public override void SetPoseModifier(Action<ISkeletonPoseContext> modifier)
        {
            if (IsDisposed) return;

            poseModifier = modifier;
            ActiveInstance?.SetPoseModifier(modifier);
        }

        public override void InvalidatePose()
        {
            if (!IsDisposed) ActiveInstance?.InvalidatePose();
        }

        public override bool SetSkin(string skinName)
        {
            ISkeletonInstance active = ActiveInstance;
            if (active == null || !active.SetSkin(skinName)) return false;

            appearance.BaseSkin = skinName;
            appearance.BaseSkinExplicit = true;
            appearance.Version++;
            faces[activeFaceIndex].SyncedAppearanceVersion = appearance.Version;
            return true;
        }

        public override bool SetOverlaySkin(string layerKey, string skinName, int order)
        {
            if (string.IsNullOrEmpty(layerKey)) return false;

            if (string.IsNullOrEmpty(skinName)) return ClearOverlaySkin(layerKey);

            ISkeletonInstance active = ActiveInstance;
            if (active == null) return false;

            if (active.SetOverlaySkin(layerKey, skinName, order))
            {
                appearance.SetOverlaySkin(layerKey, skinName, order);
                faces[activeFaceIndex].SyncedAppearanceVersion = appearance.Version;
                return true;
            }

            // 当前朝向面无该叠加皮肤时，若其他面存在该皮肤或仍有面尚未加载，则保留该层供转身与肖像同步。
            if (AnyOtherFaceHasSkin(skinName, out bool hasUnloadedFace) || hasUnloadedFace)
            {
                active.ClearOverlaySkin(layerKey);
                appearance.SetOverlaySkin(layerKey, skinName, order);
                return true;
            }

            return false;
        }

        public override bool ClearOverlaySkin(string layerKey)
        {
            if (string.IsNullOrEmpty(layerKey)) return false;

            ISkeletonInstance active = ActiveInstance;
            if (active == null) return false;

            active.ClearOverlaySkin(layerKey);
            appearance.ClearOverlaySkin(layerKey);
            faces[activeFaceIndex].SyncedAppearanceVersion = appearance.Version;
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
            ISkeletonInstance active = ActiveInstance;
            if (active == null || string.IsNullOrEmpty(slotName)) return false;

            if (active.SetAttachment(slotName, attachmentName))
            {
                appearance.SetAttachment(slotName, attachmentName);
                ClearExternalOnSecondaryInstances(slotName);
                faces[activeFaceIndex].SyncedAppearanceVersion = appearance.Version;
                return true;
            }

            // 当前朝向面无该槽位或附件时，若其他面匹配或仍有未加载面，则清理当前面旧外借附件并保留覆写供转身与肖像同步。
            if (AnyOtherFaceSupportsAttachment(slotName, attachmentName, out bool hasUnloadedFace) || hasUnloadedFace)
            {
                active.ClearExternalAttachment(slotName);
                appearance.SetAttachment(slotName, attachmentName);
                ClearExternalOnSecondaryInstances(slotName);
                return true;
            }

            return false;
        }

        public override bool SetExternalAttachment(
            string slotName,
            SkeletonDataAsset sourceAsset,
            string sourceSkin,
            string sourceSlot,
            string sourceAttachment)
        {
            ISkeletonInstance active = ActiveInstance;
            if (active == null ||
                string.IsNullOrEmpty(slotName) ||
                sourceAsset == null ||
                sourceAsset.IsDisposed ||
                string.IsNullOrEmpty(sourceSlot) ||
                string.IsNullOrEmpty(sourceAttachment))
            {
                return false;
            }

            if (active.SetExternalAttachment(slotName, sourceAsset, sourceSkin, sourceSlot, sourceAttachment))
            {
                appearance.SetExternalAttachment(slotName, sourceAsset, sourceSkin, sourceSlot, sourceAttachment);
                ClearExternalOnSecondaryInstances(slotName);
                faces[activeFaceIndex].SyncedAppearanceVersion = appearance.Version;
                return true;
            }

            // 当前朝向面无该槽位时：先对全部已加载目标面做真实后端与骨名验证；无已加载目标面时才允许延迟到同版本未加载面。
            if (!active.HasSlot(slotName) &&
                sourceAsset.HasAttachment(sourceSlot, sourceAttachment) &&
                (string.IsNullOrEmpty(sourceSkin) || sourceAsset.HasSkin(sourceSkin)))
            {
                bool foundLoadedFaceWithSlot = false;
                bool appliedLoadedFace = false;
                bool hasCompatibleUnloadedFace = false;
                SpineRuntimeVersion sourceVersion = sourceAsset.RuntimeVersion;
                for (int index = 0; index < faces.Count; index++)
                {
                    if (index == activeFaceIndex) continue;

                    FaceSlot slot = faces[index];
                    if (slot.Instance != null)
                    {
                        if (!slot.Instance.HasSlot(slotName)) continue;

                        foundLoadedFaceWithSlot = true;
                        if (slot.Instance.SetExternalAttachment(slotName, sourceAsset, sourceSkin, sourceSlot, sourceAttachment))
                        {
                            appliedLoadedFace = true;
                        }
                    }
                    else if (!slot.LoadFailed && slot.AssetSource.RuntimeVersion == sourceVersion)
                    {
                        if (!TryResolveFaceDataAsset(slot, out SkeletonDataAsset faceAsset) || faceAsset.HasSlot(slotName))
                        {
                            hasCompatibleUnloadedFace = true;
                        }
                    }
                }

                if (appliedLoadedFace || (!foundLoadedFaceWithSlot && hasCompatibleUnloadedFace))
                {
                    if (appliedLoadedFace)
                    {
                        for (int index = 0; index < faces.Count; index++)
                        {
                            FaceSlot slot = faces[index];
                            slot.AuxiliaryInstance?.ClearExternalAttachment(slotName);
                            if (index == activeFaceIndex) continue;

                            if (slot.Instance != null && slot.Instance.HasSlot(slotName))
                            {
                                if (!slot.Instance.SetExternalAttachment(slotName, sourceAsset, sourceSkin, sourceSlot, sourceAttachment))
                                {
                                    slot.Instance.ClearExternalAttachment(slotName);
                                }
                            }
                        }
                    }

                    appearance.SetExternalAttachment(slotName, sourceAsset, sourceSkin, sourceSlot, sourceAttachment);
                    return true;
                }
            }

            return false;
        }

        public override bool ClearExternalAttachment(string slotName)
        {
            ISkeletonInstance active = ActiveInstance;
            if (active == null || string.IsNullOrEmpty(slotName)) return false;

            bool hadOverride = appearance.HasExternalAttachmentOverride(slotName);
            if (active.ClearExternalAttachment(slotName))
            {
                appearance.ClearExternalAttachment(slotName);
                ClearExternalOnSecondaryInstances(slotName);
                faces[activeFaceIndex].SyncedAppearanceVersion = appearance.Version;
                return true;
            }

            if (hadOverride || AnyOtherFaceHasSlot(slotName, out bool hasUnloadedFace) || hasUnloadedFace)
            {
                appearance.ClearExternalAttachment(slotName);
                ClearExternalOnSecondaryInstances(slotName);
                return true;
            }

            return false;
        }

        void ClearExternalOnSecondaryInstances(string slotName)
        {
            for (int index = 0; index < faces.Count; index++)
            {
                FaceSlot slot = faces[index];
                if (index != activeFaceIndex)
                {
                    slot.Instance?.ClearExternalAttachment(slotName);
                }
                slot.AuxiliaryInstance?.ClearExternalAttachment(slotName);
            }
        }

        public override bool SetSlotColor(string slotName, Color color)
        {
            ISkeletonInstance active = ActiveInstance;
            if (active == null) return false;

            if (active.SetSlotColor(slotName, color))
            {
                appearance.SetSlotColor(slotName, color);
                faces[activeFaceIndex].SyncedAppearanceVersion = appearance.Version;
                return true;
            }

            if (!string.IsNullOrEmpty(slotName) &&
                SkeletonColorMath.IsFinite(in color) &&
                (AnyOtherFaceHasSlot(slotName, out bool hasUnloadedFace) || hasUnloadedFace))
            {
                appearance.SetSlotColor(slotName, color);
                return true;
            }

            return false;
        }

        public override bool ClearSlotColor(string slotName)
        {
            ISkeletonInstance active = ActiveInstance;
            if (active == null) return false;

            if (active.ClearSlotColor(slotName))
            {
                appearance.ClearSlotColor(slotName);
                faces[activeFaceIndex].SyncedAppearanceVersion = appearance.Version;
                return true;
            }

            if (!string.IsNullOrEmpty(slotName) && (AnyOtherFaceHasSlot(slotName, out bool hasUnloadedFace) || hasUnloadedFace))
            {
                appearance.ClearSlotColor(slotName);
                return true;
            }

            return false;
        }

        public override bool SetTimeScale(float value)
        {
            ISkeletonInstance active = ActiveInstance;
            if (active == null || !active.SetTimeScale(value)) return false;

            appearance.TimeScale = value;
            appearance.TimeScaleExplicit = true;
            appearance.Version++;
            faces[activeFaceIndex].SyncedAppearanceVersion = appearance.Version;
            return true;
        }

        public override bool SetColor(Color color)
        {
            ISkeletonInstance active = ActiveInstance;
            if (active == null || !active.SetColor(color)) return false;

            appearance.Color = color;
            appearance.Version++;
            faces[activeFaceIndex].SyncedAppearanceVersion = appearance.Version;
            return true;
        }

        public override bool SetFlipX(bool flipX)
        {
            ISkeletonInstance active = ActiveInstance;
            if (active == null || !active.SetFlipX(flipX)) return false;

            appearance.FlipX = flipX;
            appearance.Version++;
            faces[activeFaceIndex].SyncedAppearanceVersion = appearance.Version;
            return true;
        }

        protected override void OnDispose()
        {
            if (activeFaceIndex >= 0 && activeFaceIndex < faces.Count && faces[activeFaceIndex].Instance != null)
            {
                UnhookFaceEvents(faces[activeFaceIndex].Instance);
            }

            poseModifier = null;
            activeFaceIndex = -1;
            primaryFaceIndex = -1;
            Exception firstError = null;
            for (int index = 0; index < faces.Count; index++)
            {
                FaceSlot slot = faces[index];
                slot.AnimNameCache.Clear();
                slot.MeshBank.Dispose();

                ISkeletonInstance auxiliary = slot.AuxiliaryInstance;
                ISkeletonInstance faceInstance = slot.Instance;
                SkeletonDataAsset faceAsset = slot.Asset;
                slot.AuxiliaryInstance = null;
                slot.Instance = null;
                slot.Asset = null;

                try
                {
                    if (auxiliary != null)
                    {
                        try
                        {
                            auxiliary.Dispose();
                        }
                        catch (Exception exception)
                        {
                            firstError ??= exception;
                        }
                    }

                    if (faceInstance != null)
                    {
                        try
                        {
                            faceInstance.Dispose();
                        }
                        catch (Exception exception)
                        {
                            firstError ??= exception;
                        }
                    }
                }
                finally
                {
                    faceAsset?.ReleaseInstance();
                }
            }

            faces.Clear();
            appearance.Clear();
            sharedPrefixCache.Clear();
            tmpReadTracks.Clear();
            tmpResolvedTracks.Clear();

            if (firstError != null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(firstError).Throw();
            }
        }

        bool TryPrepareRenderInstance(SkeletonFacing facing, out FaceSlot renderFace, out ISkeletonInstance renderInstance)
        {
            renderFace = null;
            renderInstance = null;
            int targetIndex = EnsureFaceIndexOrFallback(facing);
            if (targetIndex < 0) return false;

            FaceSlot targetFace = faces[targetIndex];
            ISkeletonInstance active = ActiveInstance;
            if (targetIndex != activeFaceIndex && active != null)
            {
                if (!CanMapPrimaryTrack(active, targetFace, facing))
                {
                    renderFace = faces[activeFaceIndex];
                    renderInstance = active;
                    return true;
                }

                SyncAuxiliaryAppearance(targetFace.Instance, appearance, ref targetFace.SyncedAppearanceVersion);
                if (targetFace.SyncedStructureRevision != trackStructureRevision ||
                    targetFace.SyncedClockRevision != trackClockRevision ||
                    targetFace.SyncedFacing != facing)
                {
                    SyncAuxiliaryTracks(
                        active,
                        targetFace.Instance,
                        ref targetFace.SyncedStructureRevision,
                        ref targetFace.SyncedClockRevision,
                        ref targetFace.SyncedFacing,
                        trackStructureRevision,
                        trackClockRevision,
                        facing,
                        tmpReadTracks,
                        tmpResolvedTracks,
                        (Self: this, Slot: targetFace, Target: targetFace.Instance, Facing: facing),
                        static (ctx, rawName) => ctx.Self.ResolveForSlot(ctx.Slot, ctx.Target, ctx.Self.StripPrefix(rawName), ctx.Facing));
                }

                renderFace = targetFace;
                renderInstance = targetFace.Instance;
                return true;
            }

            if (targetIndex == activeFaceIndex && RequiresAlternatePrefixOnSameSlot(facing) && active != null)
            {
                ISkeletonInstance auxiliary = EnsureAuxiliaryInstance(targetFace);
                if (auxiliary != null)
                {
                    SyncAuxiliaryAppearance(auxiliary, appearance, ref targetFace.AuxiliaryAppearanceVersion);
                    if (targetFace.AuxiliarySyncedStructureRevision != trackStructureRevision ||
                        targetFace.AuxiliarySyncedClockRevision != trackClockRevision ||
                        targetFace.AuxiliarySyncedFacing != facing)
                    {
                        SyncAuxiliaryTracks(
                            active,
                            auxiliary,
                            ref targetFace.AuxiliarySyncedStructureRevision,
                            ref targetFace.AuxiliarySyncedClockRevision,
                            ref targetFace.AuxiliarySyncedFacing,
                            trackStructureRevision,
                            trackClockRevision,
                            facing,
                            tmpReadTracks,
                            tmpResolvedTracks,
                            (Self: this, Slot: targetFace, Target: auxiliary, Facing: facing),
                            static (ctx, rawName) => ctx.Self.ResolveForSlot(ctx.Slot, ctx.Target, ctx.Self.StripPrefix(rawName), ctx.Facing));
                    }

                    renderFace = targetFace;
                    renderInstance = auxiliary;
                    return true;
                }
            }

            renderFace = targetFace;
            renderInstance = targetFace.Instance;
            return renderInstance != null;
        }

        void SwitchActiveFace(int targetIndex, SkeletonFacing facing, bool syncTracks)
        {
            FaceSlot previous = activeFaceIndex >= 0 ? faces[activeFaceIndex] : null;
            FaceSlot next = faces[targetIndex];
            if (next.SyncedAppearanceVersion != appearance.Version)
            {
                appearance.ApplyTo(next.Instance);
                next.SyncedAppearanceVersion = appearance.Version;
            }

            if (syncTracks && previous?.Instance != null && next.Instance != null)
            {
                CopyTracksNormalized(
                    previous.Instance,
                    next.Instance,
                    tmpReadTracks,
                    tmpResolvedTracks,
                    (Self: this, Slot: next, Target: next.Instance, Facing: facing),
                    static (ctx, rawName) => ctx.Self.ResolveForSlot(ctx.Slot, ctx.Target, ctx.Self.StripPrefix(rawName), ctx.Facing),
                    resetPhysics: true);
            }

            next.Instance.SetPhysicsWind(physicsWind);
            next.Instance.SetPhysicsGravity(physicsGravity);
            next.Instance.SetPhysicsMixScale(physicsMixScale);
            next.Instance.SetPoseModifier(poseModifier);
            next.Instance.ResetWorldMotion();
            next.SyncedStructureRevision = -1;
            next.SyncedClockRevision = -1;
            try
            {
                HookFaceEvents(next.Instance);
            }
            catch
            {
                UnhookFaceEvents(next.Instance);
                next.Instance.SetPoseModifier(null);
                throw;
            }
            if (previous?.Instance != null)
            {
                UnhookFaceEvents(previous.Instance);
                previous.Instance.SetPoseModifier(null);
            }

            activeFaceIndex = targetIndex;
            trackStructureRevision++;
            trackClockRevision++;
        }

        bool TryResolveFaceDataAsset(FaceSlot slot, out SkeletonDataAsset asset)
        {
            if (slot.Asset != null && !slot.Asset.IsDisposed)
            {
                asset = slot.Asset;
                return true;
            }

            return TryGetReadyAsset(slot.AssetSource, out asset);
        }

        bool AnyOtherFaceHasSkin(string skinName, out bool hasUnloadedFace)
        {
            hasUnloadedFace = false;
            for (int index = 0; index < faces.Count; index++)
            {
                if (index == activeFaceIndex) continue;

                FaceSlot slot = faces[index];
                if (slot.Instance != null)
                {
                    if (slot.Instance.HasSkin(skinName)) return true;
                }
                else if (TryResolveFaceDataAsset(slot, out SkeletonDataAsset faceAsset))
                {
                    if (faceAsset.HasSkin(skinName)) return true;
                }
                else if (!slot.LoadFailed)
                {
                    hasUnloadedFace = true;
                }
            }
            return false;
        }

        bool AnyOtherFaceHasSlot(string slotName, out bool hasUnloadedFace)
        {
            hasUnloadedFace = false;
            for (int index = 0; index < faces.Count; index++)
            {
                if (index == activeFaceIndex) continue;

                FaceSlot slot = faces[index];
                if (slot.Instance != null)
                {
                    if (slot.Instance.HasSlot(slotName)) return true;
                }
                else if (TryResolveFaceDataAsset(slot, out SkeletonDataAsset faceAsset))
                {
                    if (faceAsset.HasSlot(slotName)) return true;
                }
                else if (!slot.LoadFailed)
                {
                    hasUnloadedFace = true;
                }
            }
            return false;
        }

        bool AnyOtherFaceSupportsAttachment(string slotName, string attachmentName, out bool hasUnloadedFace)
        {
            hasUnloadedFace = false;
            bool clearAttachment = string.IsNullOrEmpty(attachmentName);
            for (int index = 0; index < faces.Count; index++)
            {
                if (index == activeFaceIndex) continue;

                FaceSlot slot = faces[index];
                if (slot.Instance != null)
                {
                    if (clearAttachment ? slot.Instance.HasSlot(slotName) : slot.Instance.HasAttachment(slotName, attachmentName))
                    {
                        return true;
                    }
                }
                else if (TryResolveFaceDataAsset(slot, out SkeletonDataAsset faceAsset))
                {
                    if (clearAttachment ? faceAsset.HasSlot(slotName) : faceAsset.HasAttachment(slotName, attachmentName))
                    {
                        return true;
                    }
                }
                else if (!slot.LoadFailed)
                {
                    hasUnloadedFace = true;
                }
            }
            return false;
        }

        bool CanMapPrimaryTrack(ISkeletonInstance source, FaceSlot targetSlot, SkeletonFacing facing)
        {
            if (source == null || targetSlot?.Instance == null) return false;

            string currentAnim = source.GetAnimation(0);
            return string.IsNullOrEmpty(currentAnim) || !string.IsNullOrEmpty(ResolveForSlot(targetSlot, targetSlot.Instance, StripPrefix(currentAnim), facing));
        }

        bool RequiresAlternatePrefixOnSameSlot(SkeletonFacing facing) =>
            UsesAnimPrefixes && facing != CurrentFacing && prefixes.GetPrefix(facing) != prefixes.GetPrefix(CurrentFacing);

        ISkeletonInstance EnsureAuxiliaryInstance(FaceSlot slot)
        {
            if (slot.AuxiliaryInstance != null || slot.AuxiliaryLoadFailed || slot.Asset == null)
            {
                return slot.AuxiliaryInstance;
            }

            if (!TryCreateSiblingInstance(slot.Asset, slot.AssetSource, false, out ISkeletonInstance created))
            {
                slot.AuxiliaryLoadFailed = true;
                return null;
            }

            try
            {
                created.SetPhysicsWind(physicsWind);
                created.SetPhysicsGravity(physicsGravity);
                created.SetPhysicsMixScale(physicsMixScale);
            }
            catch
            {
                created.Dispose();
                throw;
            }
            slot.AuxiliaryInstance = created;
            slot.AuxiliaryAppearanceVersion = -1;
            slot.AuxiliarySyncedStructureRevision = -1;
            slot.AuxiliarySyncedClockRevision = -1;
            slot.AuxiliarySyncedFacing = (SkeletonFacing)255;
            return slot.AuxiliaryInstance;
        }

        int GetOrAddFaceSlot(SkeletonAssetSource assetSource)
        {
            for (int index = 0; index < faces.Count; index++)
            {
                SkeletonAssetSource existing = faces[index].AssetSource;
                if (existing.Equals(assetSource) &&
                    (ReferenceEquals(existing.AimBindings, assetSource.AimBindings) ||
                        existing.AimBindings?.Matches(assetSource.AimBindings) == true)) return index;
            }

            faces.Add(new FaceSlot(assetSource));
            return faces.Count - 1;
        }

        bool CanAttemptFaceLoad(FaceSlot slot)
        {
            if (!slot.LoadFailed) return true;

            int currentGeneration = AssetFailedClearGeneration;
            if (slot.FailedClearGeneration != currentGeneration && !IsAssetMarkedFailed(slot.AssetSource))
            {
                slot.LoadFailed = false;
                return true;
            }
            return false;
        }

        int EnsureFaceIndexOrFallback(SkeletonFacing facing)
        {
            int targetIndex = faceIndexByFacing[(int)facing];
            FaceSlot slot = faces[targetIndex];
            if (slot.Instance != null) return targetIndex;

            if (CanAttemptFaceLoad(slot) && TryLoadFace(slot, false)) return targetIndex;

            if ((uint)primaryFaceIndex < (uint)faces.Count)
            {
                FaceSlot primary = faces[primaryFaceIndex];
                if (primary.Instance != null) return primaryFaceIndex;
                if (CanAttemptFaceLoad(primary) && TryLoadFace(primary, false)) return primaryFaceIndex;
            }

            return (uint)activeFaceIndex < (uint)faces.Count && faces[activeFaceIndex].Instance != null ? activeFaceIndex : -1;
        }

        ISkeletonInstance ResolveFallbackInstance()
        {
            if ((uint)primaryFaceIndex < (uint)faces.Count && faces[primaryFaceIndex].Instance != null)
            {
                return faces[primaryFaceIndex].Instance;
            }

            return ActiveInstance;
        }

        bool TryLoadFace(FaceSlot slot, bool applyInitialAnimation)
        {
            if (TryAcquireAssetInstance(slot.AssetSource, applyInitialAnimation, out SkeletonDataAsset asset, out ISkeletonInstance created))
            {
                try
                {
                    created.SetPhysicsWind(physicsWind);
                    created.SetPhysicsGravity(physicsGravity);
                    created.SetPhysicsMixScale(physicsMixScale);
                }
                catch
                {
                    try
                    {
                        created.Dispose();
                    }
                    finally
                    {
                        asset.ReleaseInstance();
                    }
                    throw;
                }
                slot.Asset = asset;
                slot.Instance = created;
                slot.LoadFailed = false;
                slot.SyncedAppearanceVersion = -1;
                slot.SyncedStructureRevision = -1;
                slot.SyncedClockRevision = -1;
                return true;
            }

            slot.LoadFailed = true;
            slot.FailedClearGeneration = AssetFailedClearGeneration;
            return false;
        }

        string ResolveForSlot(FaceSlot slot, ISkeletonInstance target, string animationName, SkeletonFacing facing)
        {
            if (UsesAnimPrefixes) return slot.AnimNameCache.ResolvePrefixed(target, prefixes, animationName, facing);

            return !string.IsNullOrEmpty(animationName) && target.HasAnimation(animationName) ? animationName : null;
        }

        string ResolveForInstance(ISkeletonInstance target, string animationName, SkeletonFacing facing)
        {
            if (UsesAnimPrefixes)
            {
                if ((uint)activeFaceIndex < (uint)faces.Count && ReferenceEquals(faces[activeFaceIndex].Instance, target))
                {
                    return faces[activeFaceIndex].AnimNameCache.ResolvePrefixed(target, prefixes, animationName, facing);
                }
                return ResolvePrefixedAnimation(target, prefixes, animationName, facing);
            }

            return !string.IsNullOrEmpty(animationName) && target.HasAnimation(animationName) ? animationName : null;
        }

        string StripPrefix(string rawName) => UsesAnimPrefixes ? sharedPrefixCache.StripPrefix(prefixes, rawName) : rawName;

        void HookFaceEvents(ISkeletonInstance target)
        {
            if (target == null) return;

            target.AnimationCompleted += HandleAnimationCompleted;
            target.AnimationEvent += HandleAnimationEvent;
            target.AnimationEventData += HandleAnimationEventData;
        }

        void UnhookFaceEvents(ISkeletonInstance target)
        {
            if (target == null) return;

            target.AnimationCompleted -= HandleAnimationCompleted;
            target.AnimationEvent -= HandleAnimationEvent;
            target.AnimationEventData -= HandleAnimationEventData;
        }

        void HandleAnimationCompleted(int track, string animationName) => RaiseAnimationCompleted(track, StripPrefix(animationName));
        void HandleAnimationEvent(int track, string eventName) => RaiseAnimationEvent(track, eventName);
        void HandleAnimationEventData(SkeletonEventData eventData) => RaiseAnimationEventData(in eventData);
    }
}
