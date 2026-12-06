using SpriteEvo.Assets;
using SpriteEvo.Profiler;
using SpriteEvo.Rendering;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace SpriteEvo.Runtime
{
    public class SingleSkeletonAnimator : SkeletonAnimatorBase
    {
        readonly SkeletonMapMeshes[] normalMeshes = new SkeletonMapMeshes[4];
        SkeletonMapMeshes[] effectMeshes;
        SkeletonDataAsset asset;
        ISkeletonInstance instance;

        public override string CurrentSkin => !IsDisposed && instance != null ? instance.CurrentSkin : null;
        public override string CurrentAnimation => !IsDisposed && instance != null ? instance.CurrentAnimation : null;
        public override bool CurrentLoop => !IsDisposed && instance != null && instance.CurrentLoop;
        public override float TimeScale => !IsDisposed && instance != null ? instance.TimeScale : 0f;
        public override Color Color => !IsDisposed && instance != null ? instance.Color : Color.white;
        public override bool FlipX => !IsDisposed && instance != null && instance.FlipX;

        protected ISkeletonInstance Instance => !IsDisposed ? instance : null;

        protected SkeletonDataAsset Asset => asset;

        protected override ISkeletonInstance ActiveInspectInstance => instance;

        protected virtual int ResolveMeshSlot(SkeletonFacing facing)
        {
            return UsesSlotFiltering ? (int)facing : 0;
        }

        protected override bool OnInitialize()
        {
            if (!TryAcquireAssetInstance(Model.PrimaryAsset, true, out asset, out instance)) return false;

            instance.AnimationCompleted += HandleAnimationCompleted;
            instance.AnimationEvent += HandleAnimationEvent;
            instance.AnimationEventData += HandleAnimationEventData;
            return true;
        }

        public override int GetGeometryVersion(SkeletonFacing facing)
        {
            return !IsDisposed && instance != null ? instance.GeometryVersion : -1;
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
            }
        }

        public override SkeletonMapMeshes PrepareMeshes(SkeletonFacing facing, float maxSlotDepthSpan, SkeletonRenderEffect effect)
        {
            return PrepareMeshes(facing, maxSlotDepthSpan, effect, false);
        }

        public override SkeletonMapMeshes PrepareMeshes(SkeletonFacing facing, float maxSlotDepthSpan, SkeletonRenderEffect effect, bool suppressPoseModifier)
        {
            if (IsDisposed || instance == null || asset == null) return null;

            SkeletonFacing? geometryFacing = ResolveGeometryFacing(facing);
            int cacheSlot = ResolveMeshSlot(facing);
            PrepareInstanceGeometry(instance, geometryFacing, suppressPoseModifier);
            if (IsDisposed || instance == null) return null;

            return UpdateMeshSlot(normalMeshes, ref effectMeshes, cacheSlot, instance, asset, maxSlotDepthSpan, effect);
        }

        public override ISkeletonInstance PrepareGraphicInstance(SkeletonFacing? facing)
        {
            if (IsDisposed || instance == null) return null;

            SkeletonFacing? geometryFacing = ResolveGeometryFacing(facing);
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
            if (!IsDisposed && instance != null)
            {
                instance.ReadTrack(track, entries);
            }
            else
            {
                entries?.Clear();
            }
        }

        public override bool RestoreTrack(int track, List<TrackEntry> entries, bool resetPhysics)
        {
            return !IsDisposed && instance != null && instance.RestoreTrack(track, entries, resetPhysics);
        }

        public override void SetDerivedOverlaySkins(IReadOnlyList<string> skins)
        {
            if (!IsDisposed && instance != null)
            {
                instance.SetDerivedOverlaySkins(skins);
            }
        }

        public override void NotifyWorldTransform(Vector2 position, float rotationDegrees, Vector2 signedScale)
        {
            if (!IsDisposed && instance != null)
            {
                instance.NotifyWorldTransform(position, rotationDegrees, signedScale);
            }
        }

        public override void ResetWorldMotion()
        {
            if (!IsDisposed && instance != null)
            {
                instance.ResetWorldMotion();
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
            }
        }

        public override void SetPhysicsWind(float windOffset)
        {
            if (!IsDisposed && instance != null)
            {
                instance.SetPhysicsWind(windOffset);
            }
        }

        public override void SetPhysicsGravity(float gravityOffset)
        {
            if (!IsDisposed && instance != null)
            {
                instance.SetPhysicsGravity(gravityOffset);
            }
        }

        public override void SetPhysicsMixScale(float mixScale)
        {
            if (!IsDisposed && instance != null)
            {
                instance.SetPhysicsMixScale(mixScale);
            }
        }

        public override bool SetAnimation(int track, string animationName, bool loop)
        {
            return !IsDisposed && instance != null && instance.SetAnimation(track, animationName, loop);
        }

        public override bool SetAnimation(int track, string animationName, bool loop, float mixDuration)
        {
            return !IsDisposed && instance != null && IsValidMixDuration(mixDuration) && instance.SetAnimation(track, animationName, loop, mixDuration);
        }

        public override bool AddAnimation(int track, string animationName, bool loop, float delay)
        {
            return !IsDisposed && instance != null && instance.AddAnimation(track, animationName, loop, delay);
        }

        public override bool AddAnimation(int track, string animationName, bool loop, float delay, float mixDuration)
        {
            return !IsDisposed && instance != null && IsValidMixDuration(mixDuration) && instance.AddAnimation(track, animationName, loop, delay, mixDuration);
        }

        public override bool SetEmptyAnimation(int track, float mixDuration)
        {
            return !IsDisposed && instance != null && instance.SetEmptyAnimation(track, mixDuration);
        }

        public override bool AddEmptyAnimation(int track, float mixDuration, float delay)
        {
            return !IsDisposed && instance != null && instance.AddEmptyAnimation(track, mixDuration, delay);
        }

        public override string GetAnimation(int track)
        {
            return !IsDisposed && instance != null ? instance.GetAnimation(track) : null;
        }

        public override bool GetLoop(int track)
        {
            return !IsDisposed && instance != null && instance.GetLoop(track);
        }

        public override bool HasAnimation(string animationName)
        {
            return !IsDisposed && instance != null && instance.HasAnimation(animationName);
        }

        public override bool HasSkin(string skinName)
        {
            return !IsDisposed && instance != null && instance.HasSkin(skinName);
        }

        public override bool HasSlot(string slotName)
        {
            return !IsDisposed && instance != null && instance.HasSlot(slotName);
        }

        public override bool HasAttachment(string slotName, string attachmentName)
        {
            return !IsDisposed && instance != null && instance.HasAttachment(slotName, attachmentName);
        }

        public override bool TryGetAnimationDuration(string animationName, out float duration)
        {
            if (IsDisposed || instance == null)
            {
                duration = 0f;
                return false;
            }

            return instance.TryGetAnimationDuration(animationName, out duration);
        }

        public override bool TryGetEventTime(string animationName, string eventName, out float time)
        {
            if (IsDisposed || instance == null)
            {
                time = 0f;
                return false;
            }

            return instance.TryGetEventTime(animationName, eventName, out time);
        }

        public override bool SetTrackTimeScale(int track, float timeScale)
        {
            return !IsDisposed && instance != null && instance.SetTrackTimeScale(track, timeScale);
        }

        public override bool SetTrackTime(int track, float trackTime)
        {
            return !IsDisposed && instance != null && instance.SetTrackTime(track, trackTime);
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

        public override bool SetTrackAlpha(int track, float alpha)
        {
            return !IsDisposed && instance != null && instance.SetTrackAlpha(track, alpha);
        }

        public override bool ClearTrack(int track)
        {
            return !IsDisposed && instance != null && instance.ClearTrack(track);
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

        public override void SetPoseModifier(Action<ISkeletonPoseContext> modifier)
        {
            if (!IsDisposed && instance != null) instance.SetPoseModifier(modifier);
        }

        public override void InvalidatePose()
        {
            if (!IsDisposed && instance != null) instance.InvalidatePose();
        }

        public override bool SetSkin(string skinName)
        {
            return !IsDisposed && instance != null && instance.SetSkin(skinName);
        }

        public override bool SetOverlaySkin(string layerKey, string skinName, int order)
        {
            if (IsDisposed || instance == null || string.IsNullOrEmpty(layerKey)) return false;

            if (string.IsNullOrEmpty(skinName)) return ClearOverlaySkin(layerKey);

            return instance.SetOverlaySkin(layerKey, skinName, order);
        }

        public override bool ClearOverlaySkin(string layerKey)
        {
            return !IsDisposed && instance != null && instance.ClearOverlaySkin(layerKey);
        }

        public override string GetOverlaySkin(string layerKey)
        {
            return !IsDisposed && instance != null ? instance.GetOverlaySkin(layerKey) : null;
        }

        public override void GetOverlaySkinLayers(List<OverlaySkinLayer> results)
        {
            if (results == null) return;
            if (!IsDisposed && instance != null)
            {
                instance.GetOverlaySkinLayers(results);
                return;
            }
            results.Clear();
        }

        public override bool SetAttachment(string slotName, string attachmentName)
        {
            return !IsDisposed && instance != null && instance.SetAttachment(slotName, attachmentName);
        }

        public override bool SetExternalAttachment(
            string slotName,
            SkeletonDataAsset sourceAsset,
            string sourceSkin,
            string sourceSlot,
            string sourceAttachment)
        {
            return !IsDisposed &&
                instance != null &&
                instance.SetExternalAttachment(slotName, sourceAsset, sourceSkin, sourceSlot, sourceAttachment);
        }

        public override bool ClearExternalAttachment(string slotName)
        {
            return !IsDisposed && instance != null && instance.ClearExternalAttachment(slotName);
        }

        public override bool SetSlotColor(string slotName, Color color)
        {
            return !IsDisposed && instance != null && instance.SetSlotColor(slotName, color);
        }

        public override bool ClearSlotColor(string slotName)
        {
            return !IsDisposed && instance != null && instance.ClearSlotColor(slotName);
        }

        public override bool SetTimeScale(float value)
        {
            return !IsDisposed && instance != null && instance.SetTimeScale(value);
        }

        public override bool SetColor(Color color)
        {
            return !IsDisposed && instance != null && instance.SetColor(color);
        }

        public override bool SetFlipX(bool flipX)
        {
            return !IsDisposed && instance != null && instance.SetFlipX(flipX);
        }

        protected override void OnDispose()
        {
            ISkeletonInstance oldInstance = instance;
            SkeletonDataAsset oldAsset = asset;
            instance = null;
            asset = null;

            DisposeMeshSlots(normalMeshes);
            DisposeMeshSlots(effectMeshes);
            effectMeshes = null;

            if (oldInstance != null)
            {
                oldInstance.AnimationCompleted -= HandleAnimationCompleted;
                oldInstance.AnimationEvent -= HandleAnimationEvent;
                oldInstance.AnimationEventData -= HandleAnimationEventData;
                try
                {
                    oldInstance.Dispose();
                }
                finally
                {
                    oldAsset?.ReleaseInstance();
                }
            }
            else
            {
                oldAsset?.ReleaseInstance();
            }
        }

        void HandleAnimationCompleted(int track, string animationName)
        {
            RaiseAnimationCompleted(track, animationName);
        }

        void HandleAnimationEvent(int track, string eventName)
        {
            RaiseAnimationEvent(track, eventName);
        }

        void HandleAnimationEventData(SkeletonEventData eventData)
        {
            RaiseAnimationEventData(in eventData);
        }
    }
}
