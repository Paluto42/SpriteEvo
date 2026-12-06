using SpriteEvo.Api;
using SpriteEvo.Assets;
using SpriteEvo.Behaviors;
using SpriteEvo.Runtime;
using System;
using UnityEngine;
using Verse;

namespace SpriteEvo
{
    [PublicApi("1.0.0-rc.1", ApiStability.Experimental)]
    public class SkeletonHandle : ISkeletonController, IAnimationWaitTarget, ISkeletonRenderEffectController, ISkeletonPhysicsController
    {
        ISkeletonController target;

        Action<int, string> completedHandlers;
        Action<int, string> eventHandlers;
        Action<SkeletonEventData> eventDataHandlers;

        bool eventsHooked;
        bool active;
        bool disposed;

        public SkeletonHostKind HostKind { get; }

        public SkeletonDefBase Def { get; }

        public string VariantId { get; internal set; }

        // 宿主通道名；MapPawn 与 MapThing 为实际通道名，MapEffect 与 UI 视图为 null。
        public string Channel { get; }

        // 关联角色；在 MapPawn 下为宿主角色，在 MapEffect 下为跟随目标角色，在 UI 视图下为绑定的展示角色。
        public Pawn Pawn { get; }

        // 关联实体；MapPawn / MapThing / MapEffect 下为宿主 Thing 本身，UI 视图下与 Pawn 一致。
        public Thing Thing { get; }

        public bool IsActive => active;

        bool IAnimationWaitTarget.CanWaitForAnimation => CanControlMainThread;

        string IAnimationWaitTarget.NormalizeAnimationName(string animationName)
        {
            return CanControlMainThread && target is IAnimationWaitTarget waitTarget
                ? waitTarget.NormalizeAnimationName(animationName)
                : animationName;
        }

        internal ISkeletonController RawTarget => active ? target : null;

        public ISkeletonController Controller
        {
            get
            {
                if (!active || target == null) return null;
                return this;
            }
        }

        internal SkeletonHandle(
            SkeletonHostKind hostKind,
            SkeletonDefBase def,
            string variantId,
            string channel,
            Pawn pawn,
            Thing thing,
            ISkeletonController targetController)
        {
            HostKind = hostKind;
            Def = def;
            VariantId = variantId;
            Channel = channel;
            Pawn = pawn;
            Thing = thing ?? pawn;
            target = targetController;
        }

        bool CanControlMainThread
        {
            get
            {
                return active && target != null && UnityData.IsInMainThread;
            }
        }

        public string CurrentSkin => active && target != null ? target.CurrentSkin : null;
        public string CurrentAnimation => CanControlMainThread ? target.CurrentAnimation : null;
        public bool CurrentLoop => CanControlMainThread && target.CurrentLoop;
        public float TimeScale => active && target != null ? target.TimeScale : 0f;
        public Color Color => active && target != null ? target.Color : Color.white;
        public bool FlipX => active && target != null && target.FlipX;

        public event Action<int, string> AnimationCompleted
        {
            add
            {
                if (!active || target == null || value == null) return;
                EnsureTargetEventsHooked();
                completedHandlers += value;
            }
            remove
            {
                if (value != null)
                {
                    completedHandlers -= value;
                }
            }
        }

        public event Action<int, string> AnimationEvent
        {
            add
            {
                if (!active || target == null || value == null) return;
                EnsureTargetEventsHooked();
                eventHandlers += value;
            }
            remove
            {
                if (value != null)
                {
                    eventHandlers -= value;
                }
            }
        }

        public event Action<SkeletonEventData> AnimationEventData
        {
            add
            {
                if (!active || target == null || value == null) return;
                EnsureTargetEventsHooked();
                eventDataHandlers += value;
            }
            remove
            {
                if (value != null)
                {
                    eventDataHandlers -= value;
                }
            }
        }

        public bool SetAnimation(string animationName, bool loop) => CanControlMainThread && target.SetAnimation(animationName, loop);
        public bool SetAnimation(int track, string animationName, bool loop) => CanControlMainThread && target.SetAnimation(track, animationName, loop);
        public bool SetAnimation(int track, string animationName, bool loop, float mixDuration) => CanControlMainThread && target.SetAnimation(track, animationName, loop, mixDuration);
        public bool AddAnimation(int track, string animationName, bool loop, float delay) => CanControlMainThread && target.AddAnimation(track, animationName, loop, delay);
        public bool AddAnimation(int track, string animationName, bool loop, float delay, float mixDuration) => CanControlMainThread && target.AddAnimation(track, animationName, loop, delay, mixDuration);
        public bool SetEmptyAnimation(int track, float mixDuration) => CanControlMainThread && target.SetEmptyAnimation(track, mixDuration);
        public bool AddEmptyAnimation(int track, float mixDuration, float delay) => CanControlMainThread && target.AddEmptyAnimation(track, mixDuration, delay);
        public string GetAnimation(int track) => CanControlMainThread ? target.GetAnimation(track) : null;
        public bool GetLoop(int track) => CanControlMainThread && target.GetLoop(track);
        public bool HasAnimation(string animationName) => CanControlMainThread && target.HasAnimation(animationName);
        public bool HasSkin(string skinName) => CanControlMainThread && target.HasSkin(skinName);
        public bool HasSlot(string slotName) => CanControlMainThread && target.HasSlot(slotName);
        public bool HasAttachment(string slotName, string attachmentName) => CanControlMainThread && target.HasAttachment(slotName, attachmentName);

        public bool TryGetAnimationDuration(string animationName, out float duration)
        {
            if (!CanControlMainThread)
            {
                duration = 0f;
                return false;
            }
            return target.TryGetAnimationDuration(animationName, out duration);
        }

        public bool TryGetEventTime(string animationName, string eventName, out float time)
        {
            if (!CanControlMainThread)
            {
                time = 0f;
                return false;
            }
            return target.TryGetEventTime(animationName, eventName, out time);
        }

        public bool SetTrackTimeScale(int track, float timeScale) => CanControlMainThread && target.SetTrackTimeScale(track, timeScale);
        public bool SetTrackTime(int track, float trackTime) => CanControlMainThread && target.SetTrackTime(track, trackTime);
        public bool TryGetTrackTime(int track, out float trackTime)
        {
            if (!CanControlMainThread)
            {
                trackTime = 0f;
                return false;
            }
            return target.TryGetTrackTime(track, out trackTime);
        }
        public bool SetTrackAlpha(int track, float alpha) => CanControlMainThread && target.SetTrackAlpha(track, alpha);
        public bool ClearTrack(int track) => CanControlMainThread && target.ClearTrack(track);

        public bool TryGetBoneLocalPosition(string boneName, out Vector2 position)
        {
            if (!CanControlMainThread)
            {
                position = Vector2.zero;
                return false;
            }
            return target.TryGetBoneLocalPosition(boneName, out position);
        }

        public bool TryGetBoneLocalTransform(string boneName, out SkeletonBoneTransform transform)
        {
            if (!CanControlMainThread)
            {
                transform = default;
                return false;
            }
            return target.TryGetBoneLocalTransform(boneName, out transform);
        }

        public void SetPoseModifier(Action<ISkeletonPoseContext> modifier)
        {
            if (CanControlMainThread) target.SetPoseModifier(modifier);
        }

        public void InvalidatePose()
        {
            if (CanControlMainThread) target.InvalidatePose();
        }

        public bool TriggerAction(string actionId) => CanControlMainThread && target.TriggerAction(actionId);
        public bool TriggerAction(in SkeletonAction action) => CanControlMainThread && target.TriggerAction(in action);
        public bool SetSkin(string skinName) => CanControlMainThread && target.SetSkin(skinName);
        public bool SetOverlaySkin(string layerKey, string skinName) => CanControlMainThread && target.SetOverlaySkin(layerKey, skinName);
        public bool SetOverlaySkin(string layerKey, string skinName, int order) => CanControlMainThread && target.SetOverlaySkin(layerKey, skinName, order);
        public bool ClearOverlaySkin(string layerKey) => CanControlMainThread && target.ClearOverlaySkin(layerKey);
        public string GetOverlaySkin(string layerKey) => CanControlMainThread ? target.GetOverlaySkin(layerKey) : null;

        public void GetOverlaySkinLayers(System.Collections.Generic.List<OverlaySkinLayer> results)
        {
            if (results == null) return;
            if (CanControlMainThread)
            {
                target.GetOverlaySkinLayers(results);
                return;
            }
            results.Clear();
        }
        public bool SetAttachment(string slotName, string attachmentName) => CanControlMainThread && target.SetAttachment(slotName, attachmentName);
        public bool SetExternalAttachment(string slotName, SkeletonDataAsset sourceAsset, string sourceSkin, string sourceSlot, string sourceAttachment) =>
            CanControlMainThread && target.SetExternalAttachment(slotName, sourceAsset, sourceSkin, sourceSlot, sourceAttachment);
        public bool ClearExternalAttachment(string slotName) => CanControlMainThread && target.ClearExternalAttachment(slotName);
        public bool SetSlotColor(string slotName, Color color) => CanControlMainThread && target.SetSlotColor(slotName, color);
        public bool ClearSlotColor(string slotName) => CanControlMainThread && target.ClearSlotColor(slotName);
        public bool SetTimeScale(float value) => CanControlMainThread && target.SetTimeScale(value);
        public bool SetColor(Color color) => CanControlMainThread && target.SetColor(color);
        public bool SetFlipX(bool flipX) => CanControlMainThread && target.SetFlipX(flipX);

        public SkeletonRenderEffect MapEffect => active && target is ISkeletonRenderEffectController effectTarget
            ? effectTarget.MapEffect : SkeletonRenderEffect.None;

        public bool SetMapEffect(SkeletonRenderEffect effect) => CanControlMainThread &&
            target is ISkeletonRenderEffectController effectTarget && effectTarget.SetMapEffect(effect);

        public void ClearMapEffect()
        {
            if (CanControlMainThread && target is ISkeletonRenderEffectController effectTarget)
            {
                effectTarget.ClearMapEffect();
            }
        }

        internal void MarkActive()
        {
            if (!disposed)
            {
                active = true;
            }
        }

        internal void MarkDisposed()
        {
            if (disposed && !active) return;

            active = false;
            disposed = true;
            ISkeletonController currentTarget = target;
            target = null;

            if (eventsHooked)
            {
                eventsHooked = false;
                if (currentTarget != null)
                {
                    currentTarget.AnimationCompleted -= HandleAnimationCompleted;
                    currentTarget.AnimationEvent -= HandleAnimationEvent;
                    currentTarget.AnimationEventData -= HandleAnimationEventData;
                }
            }

            completedHandlers = null;
            eventHandlers = null;
            eventDataHandlers = null;
            SkeletonControllerExtensions.CancelWaitersForController(this);
        }

        void EnsureTargetEventsHooked()
        {
            if (eventsHooked || target == null) return;

            eventsHooked = true;
            target.AnimationCompleted += HandleAnimationCompleted;
            target.AnimationEvent += HandleAnimationEvent;
            target.AnimationEventData += HandleAnimationEventData;
        }

        void HandleAnimationCompleted(int track, string animationName)
        {
            if (active)
            {
                SafeEventDispatch.Invoke(completedHandlers, nameof(SkeletonHandle), track, animationName);
            }
        }

        void HandleAnimationEvent(int track, string eventName)
        {
            if (active)
            {
                SafeEventDispatch.Invoke(eventHandlers, nameof(SkeletonHandle), track, eventName);
            }
        }

        void HandleAnimationEventData(SkeletonEventData eventData)
        {
            if (active)
            {
                SafeEventDispatch.Invoke(eventDataHandlers, nameof(SkeletonHandle), in eventData);
            }
        }

        public float PhysicsWind => CanControlMainThread && target is ISkeletonPhysicsController physics ? physics.PhysicsWind : 0f;

        public float PhysicsGravity => CanControlMainThread && target is ISkeletonPhysicsController physics ? physics.PhysicsGravity : 0f;

        public float PhysicsMixScale => CanControlMainThread && target is ISkeletonPhysicsController physics ? physics.PhysicsMixScale : 1f;

        public void PhysicsTranslate(Vector2 delta)
        {
            if (CanControlMainThread && target is ISkeletonPhysicsController physics)
            {
                physics.PhysicsTranslate(delta);
            }
        }

        public void PhysicsRotate(Vector2 center, float degrees)
        {
            if (CanControlMainThread && target is ISkeletonPhysicsController physics)
            {
                physics.PhysicsRotate(center, degrees);
            }
        }

        public void ResetPhysics()
        {
            if (CanControlMainThread && target is ISkeletonPhysicsController physics)
            {
                physics.ResetPhysics();
            }
        }

        public void SetPhysicsWind(float windOffset)
        {
            if (CanControlMainThread && target is ISkeletonPhysicsController physics)
            {
                physics.SetPhysicsWind(windOffset);
            }
        }

        public void SetPhysicsGravity(float gravityOffset)
        {
            if (CanControlMainThread && target is ISkeletonPhysicsController physics)
            {
                physics.SetPhysicsGravity(gravityOffset);
            }
        }

        public void SetPhysicsMixScale(float mixScale)
        {
            if (CanControlMainThread && target is ISkeletonPhysicsController physics)
            {
                physics.SetPhysicsMixScale(mixScale);
            }
        }
    }
}
