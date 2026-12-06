using RimWorld;
using SpriteEvo.Assets;
using SpriteEvo.Behaviors;
using SpriteEvo.Rendering;
using SpriteEvo.Runtime;
using System;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace SpriteEvo
{
    public class Mote_Skeleton : Mote, ISkeletonController, IAnimationWaitTarget, ISkeletonRenderEffectController, ISkeletonPhysicsController, ISceneResettable
    {
        readonly Func<bool> drawValidPredicate;

        SpineEffectDef effectDef;
        string activeVariantId;
        SkeletonAnimatorBase animator;
        SkeletonHandle handle;
        BehaviorRunner behaviorRunner;

        Action<int, string> completedHandlers;
        Action<int, string> eventHandlers;
        Action<SkeletonEventData> eventDataHandlers;

        Color activeColor = Color.white;
        SkeletonRenderEffect activeMapEffect;
        bool activeFlipX;
        bool lastHorizontalWest;

        Thing followTarget;
        string followBoneChannel;
        string followBoneName;
        AttachPointType followAttachPoint;
        Vector3 followOffset;
        bool followFlip;
        bool followRotation;
        bool hasLastFollowPose;
        Vector3 lastFollowWorldPos;
        bool lastFollowFlipX;
        float lastFollowRotation;
        Rot4 lastFollowFacing;
        bool? detachedFlipOverride;

        float elapsedSeconds;
        float fadeOutElapsed;
        float yFightingOffset;

        bool fadingOut;
        bool pendingComplete;
        bool finishRequested;
        bool skipFadeOut;
        bool isUpdating;
        bool isReleased;

        public Mote_Skeleton()
        {
            drawValidPredicate = IsCurrentDrawValid;
        }

        bool IsCurrentDrawValid()
        {
            return !isReleased && !Destroyed && animator != null && !animator.IsDisposed;
        }

        public SpineEffectDef EffectDef => effectDef;

        public string ActiveVariantId => activeVariantId;

        public Thing FollowTarget => followTarget;

        internal SkeletonAnimatorBase Animator => animator;

        internal bool IsReleased => isReleased;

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

        public string CurrentSkin => !isReleased && animator != null ? animator.CurrentSkin : null;

        public string CurrentAnimation => !isReleased && UnityData.IsInMainThread && animator != null ? animator.CurrentAnimation : null;

        public bool CurrentLoop => !isReleased && UnityData.IsInMainThread && animator != null && animator.CurrentLoop;

        public float TimeScale => !isReleased && animator != null ? animator.TimeScale : 0f;

        public Color Color => activeColor;

        public bool FlipX => activeFlipX;

        public SkeletonRenderEffect MapEffect => activeMapEffect;

        public override float Alpha
        {
            get
            {
                if (effectDef == null || isReleased) return 0f;

                if (fadingOut)
                {
                    return effectDef.fadeOutTime > 0.0001f ? Mathf.Clamp01(1f - (fadeOutElapsed / effectDef.fadeOutTime)) : 0f;
                }

                if (effectDef.fadeInTime > 0.0001f && elapsedSeconds < effectDef.fadeInTime)
                {
                    return Mathf.Clamp01(elapsedSeconds / effectDef.fadeInTime);
                }
                return 1f;
            }
        }

        protected override bool EndOfLife => false;

        // 在动画回调或行为更新期间调用会延迟到本步末尾安全释放。
        public void RequestFinish(bool withFadeOut)
        {
            if (isReleased || Destroyed) return;

            if (isUpdating)
            {
                finishRequested = true;
                if (!withFadeOut)
                {
                    skipFadeOut = true;
                }
                return;
            }

            if (withFadeOut && effectDef != null && effectDef.fadeOutTime > 0.0001f)
            {
                if (!fadingOut)
                {
                    fadingOut = true;
                    fadeOutElapsed = 0f;
                }
                return;
            }

            Destroy();
        }

        internal void ApplyOverrideSpawnTick(int tick)
        {
            ForceSpawnTick(tick);
            if (isReleased || Destroyed || effectDef == null || animator == null || animator.IsDisposed || Find.TickManager == null)
            {
                return;
            }

            int ageTicks = Find.TickManager.TicksGame - tick;
            if (ageTicks <= 0) return;

            float ageSeconds = ageTicks / 60f;
            elapsedSeconds += ageSeconds;
            exactRotation += rotationRate * ageSeconds;

            isUpdating = true;
            try
            {
                animator.Advance(ageSeconds);
            }
            finally
            {
                isUpdating = false;
            }

            if (isReleased || Destroyed) return;

            float solidDuration = solidTimeOverride >= 0f ? solidTimeOverride : effectDef.solidTime;
            if (solidDuration >= 0f)
            {
                float activeSpan = effectDef.fadeInTime + solidDuration;
                if (elapsedSeconds >= activeSpan)
                {
                    float fadeElapsed = elapsedSeconds - activeSpan;
                    if (!skipFadeOut && effectDef.fadeOutTime > 0.0001f && fadeElapsed < effectDef.fadeOutTime)
                    {
                        fadingOut = true;
                        fadeOutElapsed = fadeElapsed;
                    }
                    else
                    {
                        Destroy();
                    }
                    return;
                }
            }

            if (finishRequested || (pendingComplete && effectDef.destroyOnComplete))
            {
                if (!skipFadeOut && effectDef.fadeOutTime > 0.0001f)
                {
                    fadingOut = true;
                    fadeOutElapsed = 0f;
                }
                else
                {
                    Destroy();
                }
            }
        }

        public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
        {
            ReleaseInstance();
            base.DeSpawn(mode);
        }

        public override void Notify_MyMapRemoved()
        {
            ReleaseInstance();
            base.Notify_MyMapRemoved();
        }

        void ISceneResettable.ReleaseForSceneChange()
        {
            ReleaseInstance();
        }

        protected override void TimeInterval(float deltaTime)
        {
            if (isReleased || Destroyed || effectDef == null || animator == null || animator.IsDisposed)
            {
                if (!Destroyed)
                {
                    Destroy();
                }
                return;
            }

            if (paused) return;

            if (!UpdateFollowPosition(true)) return;

            float clampedDt = float.IsFinite(deltaTime) ? Mathf.Clamp(deltaTime, 0f, 0.25f) : 0f;
            if (clampedDt > 0f)
            {
                elapsedSeconds += clampedDt;
                exactRotation += rotationRate * clampedDt;

                Rot4 facing = ResolveLogicalFacing();
                UpdateHorizontalFacing(facing);

                isUpdating = true;
                try
                {
                    animator.NotifyFacingChanged(SkeletonHostUtil.ToSkeletonFacing(facing));
                    if (effectDef.physics != null && effectDef.physics.worldMotion)
                    {
                        SyncWorldMotion(facing);
                    }

                    behaviorRunner?.NotifyFacingChanged(facing);
                    if (!isReleased && !Destroyed)
                    {
                        behaviorRunner?.Tick(clampedDt);
                    }
                    if (!isReleased && !Destroyed && animator != null && !animator.IsDisposed)
                    {
                        animator.Advance(clampedDt);
                    }
                }
                finally
                {
                    isUpdating = false;
                }
            }

            if (isReleased || Destroyed) return;

            if (fadingOut)
            {
                if (skipFadeOut)
                {
                    Destroy();
                    return;
                }

                fadeOutElapsed += clampedDt;
                if (fadeOutElapsed >= effectDef.fadeOutTime)
                {
                    Destroy();
                }
                return;
            }

            float solidDuration = solidTimeOverride >= 0f ? solidTimeOverride : effectDef.solidTime;
            bool solidExpired = solidDuration >= 0f && elapsedSeconds >= effectDef.fadeInTime + solidDuration;
            bool shouldEnd = finishRequested || solidExpired || (pendingComplete && effectDef.destroyOnComplete);

            if (!shouldEnd) return;

            if (!skipFadeOut && effectDef.fadeOutTime > 0.0001f)
            {
                fadingOut = true;
                fadeOutElapsed = 0f;
            }
            else
            {
                Destroy();
            }
        }

        protected override void DrawAt(Vector3 drawLoc, bool flip = false)
        {
            if (!UnityData.IsInMainThread || isReleased || Destroyed ||
                paused || Find.UIRoot == null || Find.UIRoot.HideMotes ||
                effectDef == null || animator == null || animator.IsDisposed)
            {
                return;
            }

            if (!TryComputeDrawMatrix(out Matrix4x4 matrix, out Rot4 renderFacing)) return;

            float alpha = Alpha;
            if (alpha <= 0.0005f) return;

            SkeletonRenderEffect renderEffect = ResolveRenderEffect(alpha);
            SkeletonMapMeshes meshes = animator.PrepareMeshes(
                SkeletonHostUtil.ToSkeletonFacing(renderFacing),
                effectDef.maxSlotDepthSpan,
                renderEffect);
            if (meshes == null || isReleased || Destroyed || animator == null || animator.IsDisposed) return;

            Color combinedTint = instanceColor * activeColor;
            combinedTint.a *= alpha;
            if (!SkeletonColorMath.IsFinite(in combinedTint) || combinedTint.a <= 0.0005f) return;

            SkeletonDraw.Submit(animator, meshes, in matrix, in combinedTint, in renderEffect, drawValidPredicate);
        }

        #region ISkeletonController && ISkeletonRenderEffectController

        public bool SetAnimation(string animationName, bool loop) => SetAnimation(0, animationName, loop);

        public bool SetAnimation(int track, string animationName, bool loop)
        {
            if (!CanControlMainThread || !animator.SetAnimation(track, animationName, loop)) return false;

            if (track == 0)
            {
                pendingComplete = false;
            }

            return true;
        }

        public bool SetAnimation(int track, string animationName, bool loop, float mixDuration)
        {
            if (!CanControlMainThread || !animator.SetAnimation(track, animationName, loop, mixDuration)) return false;

            if (track == 0)
            {
                pendingComplete = false;
            }

            return true;
        }

        public bool AddAnimation(int track, string animationName, bool loop, float delay) =>
            CanControlMainThread && animator.AddAnimation(track, animationName, loop, delay);

        public bool AddAnimation(int track, string animationName, bool loop, float delay, float mixDuration) =>
            CanControlMainThread && animator.AddAnimation(track, animationName, loop, delay, mixDuration);

        public bool SetEmptyAnimation(int track, float mixDuration) =>
            CanControlMainThread && animator.SetEmptyAnimation(track, mixDuration);

        public bool AddEmptyAnimation(int track, float mixDuration, float delay) =>
            CanControlMainThread && animator.AddEmptyAnimation(track, mixDuration, delay);

        public string GetAnimation(int track) =>
            CanControlMainThread ? animator.GetAnimation(track) : null;

        public bool GetLoop(int track) =>
            CanControlMainThread && animator.GetLoop(track);

        public bool HasAnimation(string animationName) =>
            CanControlMainThread && animator.HasAnimation(animationName);

        public bool HasSkin(string skinName) =>
            CanControlMainThread && animator.HasSkin(skinName);

        public bool HasSlot(string slotName) =>
            CanControlMainThread && animator.HasSlot(slotName);

        public bool HasAttachment(string slotName, string attachmentName) =>
            CanControlMainThread && animator.HasAttachment(slotName, attachmentName);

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

        public bool SetTrackTimeScale(int track, float timeScale) =>
            CanControlMainThread && animator.SetTrackTimeScale(track, timeScale);

        public bool SetTrackTime(int track, float trackTime) =>
            CanControlMainThread && animator.SetTrackTime(track, trackTime);

        public bool TryGetTrackTime(int track, out float trackTime)
        {
            if (!CanControlMainThread)
            {
                trackTime = 0f;
                return false;
            }
            return animator.TryGetTrackTime(track, out trackTime);
        }

        public bool SetTrackAlpha(int track, float alpha) =>
            CanControlMainThread && animator.SetTrackAlpha(track, alpha);

        public bool ClearTrack(int track) =>
            CanControlMainThread && animator.ClearTrack(track);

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

        public bool TriggerAction(string actionId) => TriggerAction(new SkeletonAction(actionId));

        public bool TriggerAction(in SkeletonAction action) =>
            CanControlMainThread && behaviorRunner != null && behaviorRunner.TriggerAction(in action);

        public bool SetSkin(string skinName) =>
            CanControlMainThread && animator.SetSkin(skinName);

        public bool SetOverlaySkin(string layerKey, string skinName) =>
            CanControlMainThread && animator.SetOverlaySkin(layerKey, skinName);

        public bool SetOverlaySkin(string layerKey, string skinName, int order) =>
            CanControlMainThread && animator.SetOverlaySkin(layerKey, skinName, order);

        public bool ClearOverlaySkin(string layerKey) =>
            CanControlMainThread && animator.ClearOverlaySkin(layerKey);

        public string GetOverlaySkin(string layerKey) =>
            CanControlMainThread ? animator.GetOverlaySkin(layerKey) : null;

        public void GetOverlaySkinLayers(System.Collections.Generic.List<OverlaySkinLayer> results)
        {
            if (results == null) return;
            if (CanControlMainThread)
            {
                animator.GetOverlaySkinLayers(results);
                return;
            }
            results.Clear();
        }

        public bool SetAttachment(string slotName, string attachmentName) =>
            CanControlMainThread && animator.SetAttachment(slotName, attachmentName);

        public bool SetExternalAttachment(
            string slotName,
            SkeletonDataAsset sourceAsset,
            string sourceSkin,
            string sourceSlot,
            string sourceAttachment) =>
            CanControlMainThread && animator.SetExternalAttachment(slotName, sourceAsset, sourceSkin, sourceSlot, sourceAttachment);

        /// <summary>从同版本外部 SpineAssetDef 借用附件覆盖特效指定槽位。</summary>
        public bool SetExternalAttachment(
            string slotName,
            SpineAssetDef sourceAssetDef,
            string sourceSkin,
            string sourceSlot,
            string sourceAttachment)
        {
            if (!CanControlMainThread || sourceAssetDef == null) return false;
            if (!EvoRuntime.Assets.TryAcquire(sourceAssetDef.ToSource(), out SkeletonAssetLease tempLease)) return false;

            using (tempLease)
            {
                return animator.SetExternalAttachment(slotName, tempLease.Asset, sourceSkin, sourceSlot, sourceAttachment);
            }
        }

        public bool ClearExternalAttachment(string slotName) =>
            CanControlMainThread && animator.ClearExternalAttachment(slotName);

        public bool SetSlotColor(string slotName, Color color) =>
            CanControlMainThread && animator.SetSlotColor(slotName, color);

        public bool ClearSlotColor(string slotName) =>
            CanControlMainThread && animator.ClearSlotColor(slotName);

        public bool SetTimeScale(float value) =>
            CanControlMainThread && float.IsFinite(value) && value >= 0f && animator.SetTimeScale(value);

        public bool SetColor(Color value)
        {
            if (!CanControlMainThread || !SkeletonHostUtil.IsFiniteColor(value) || !animator.SetColor(value))
            {
                return false;
            }
            activeColor = value;
            return true;
        }

        public bool SetFlipX(bool value)
        {
            if (!CanControlMainThread || !animator.SetFlipX(value)) return false;
            activeFlipX = value;
            return true;
        }

        public bool SetMapEffect(SkeletonRenderEffect effect)
        {
            if (!UnityData.IsInMainThread || isReleased) return false;
            activeMapEffect = effect;
            return true;
        }

        public void ClearMapEffect()
        {
            if (UnityData.IsInMainThread)
            {
                activeMapEffect = SkeletonRenderEffect.None;
            }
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

        void SyncWorldMotion(Rot4 facing)
        {
            if (animator == null || effectDef?.meshRender == null) return;

            Vector2 drawSize = effectDef.ResolveEffectiveDrawSize(activeVariantId, facing, null);
            Vector2 worldPos2D;
            float rotationDeg;
            bool flipX;
            if (followTarget != null && TryResolveFollowPosition(out Vector3 followPos, out bool followFlipX, out float followRot, out _))
            {
                worldPos2D = new Vector2(followPos.x, followPos.z);
                rotationDeg = followRot;
                flipX = followFlipX;
            }
            else
            {
                worldPos2D = new Vector2(exactPosition.x, exactPosition.z);
                rotationDeg = exactRotation;
                flipX = GetEffectiveFlipX(facing);
            }

            Vector2 signedScale = new(
                drawSize.x * linearScale.x * curvedScale.x * (flipX ? -1f : 1f),
                drawSize.y * linearScale.z * curvedScale.z);
            animator.NotifyWorldTransform(worldPos2D, rotationDeg, signedScale);
        }

        #endregion

        bool IAnimationWaitTarget.CanWaitForAnimation => CanControlMainThread;

        string IAnimationWaitTarget.NormalizeAnimationName(string animationName)
        {
            return CanControlMainThread ? animator.NormalizeAnimationName(animationName) : animationName;
        }

        bool CanControlMainThread => UnityData.IsInMainThread && !isReleased && !Destroyed && animator != null && !animator.IsDisposed;

        public static Mote_Skeleton CreateAndSpawn(SpineEffectDef effectDef, Map map, in EffectSpawnOptions options)
        {
            if (!UnityData.IsInMainThread || effectDef == null) return null;

            Thing target = options.AttachTarget;
            Vector3 worldPos = options.WorldPosition;
            EffectSpawnOptions resolvedOptions = options;
            if (target != null)
            {
                if (target.Destroyed || !target.Spawned) return null;

                map ??= target.Map;
                Vector3 anchor = SkeletonUtil.TryResolveEffectAnchor(target, options.BoneChannel, options.BoneName, options.AttachPoint, out Vector3 resolved)
                    ? resolved
                    : target.DrawPos;
                if (!options.HasWorldPosition)
                {
                    worldPos = anchor + options.AttachOffset;
                }
                else if (options.AttachOffset == Vector3.zero)
                {
                    // 同时传 AttachTarget 与显式 WorldPosition 且未指定 AttachOffset 时，将出生位置换算为相对锚点偏移以免首帧跳回锚点。
                    resolvedOptions = options with { AttachOffset = worldPos - anchor };
                }
            }

            return SpawnAtResolvedPosition(effectDef, map, worldPos, in resolvedOptions);
        }

        internal static Mote_Skeleton SpawnAtResolvedPosition(SpineEffectDef effectDef, Map map, Vector3 worldPos, in EffectSpawnOptions options)
        {
            if (!UnityData.IsInMainThread || map == null || effectDef == null) return null;

            string variantId = options.VariantId;
            if (!string.IsNullOrEmpty(variantId) && effectDef.ResolveVariant(variantId) == null)
            {
                Log.Warning($"[SpriteEvo] Variant '{variantId}' not found on SpineEffectDef '{effectDef.defName}'.");
                return null;
            }

            Thing attachTarget = options.AttachTarget;
            IntVec3 cell = worldPos.ToIntVec3();
            if (!cell.InBounds(map)) return null;
            if (!effectDef.ignoreMoteSaturation && map.moteCounter.Saturated) return null;

            ThingDef moteDef = effectDef.realTime ? EvoDefOf.SpriteEvo_MoteSkeletonRealtime : EvoDefOf.SpriteEvo_MoteSkeleton;
            if (moteDef == null)
            {
                Log.ErrorOnce(
                    $"[SpriteEvo] Missing built-in mote ThingDef '{(effectDef.realTime ? nameof(EvoDefOf.SpriteEvo_MoteSkeletonRealtime) : nameof(EvoDefOf.SpriteEvo_MoteSkeleton))}'.",
                    0x51e7e01);
                return null;
            }

            Mote_Skeleton mote = (Mote_Skeleton)ThingMaker.MakeThing(moteDef);
            mote.effectDef = effectDef;
            if (!effectDef.TryResolveTargetVariantId(variantId, attachTarget, out string resolvedVariantId))
            {
                return null;
            }
            mote.activeVariantId = resolvedVariantId;
            mote.exactPosition = worldPos;
            mote.exactRotation = float.IsFinite(options.Rotation) ? options.Rotation : 0f;
            float validScale = float.IsFinite(options.Scale) && options.Scale > 0f ? options.Scale : 1f;
            mote.linearScale = new Vector3(validScale, 1f, validScale);
            Color resolvedColor = options.Color ?? Color.white;
            mote.instanceColor = SkeletonColorMath.IsFinite(in resolvedColor) ? resolvedColor : Color.white;
            mote.activeFlipX = options.FlipX;
            mote.followTarget = attachTarget;
            mote.followBoneChannel = options.BoneChannel;
            mote.followBoneName = options.BoneName;
            mote.followAttachPoint = options.AttachPoint;
            mote.followOffset = options.AttachOffset;
            mote.followFlip = options.FollowFlip ?? effectDef.followTargetFlip;
            mote.followRotation = options.FollowRotation ?? effectDef.followTargetRotation;

            // 对齐原版 Verse.Mote.DrawPos 的实例哈希 Y 轴防闪烁抖动公式。
            int hash = mote.GetHashCode();
            if (hash == int.MinValue)
            {
                hash++;
            }
            mote.yFightingOffset = (Mathf.Abs(hash) / (float)int.MaxValue) * Altitudes.AltInc * effectDef.yFightingOffsetScalar01;

            try
            {
                if (!mote.InitializeSkeleton(options.Animation, options.Loop)) return null;

                GenSpawn.Spawn(mote, cell, map);
                // 原版 Mote.SpawnSetup 会把零坐标改到所在格的高度，这里保留调用方的出生点。
                if (worldPos == Vector3.zero) mote.exactPosition = worldPos;
                if (effectDef.soundOnSpawn != null)
                {
                    effectDef.soundOnSpawn.PlayOneShot(new TargetInfo(cell, map));
                }
                return mote;
            }
            catch (Exception exception)
            {
                mote.ReleaseInstance();
                if (!mote.Destroyed)
                {
                    mote.Destroy();
                }
                Log.Error($"[SpriteEvo] Failed to spawn SpineEffectDef '{effectDef.defName}': {exception}");
                return null;
            }
        }

        bool InitializeSkeleton(string animationOverride, bool? loopOverride)
        {
            if (!EvoRuntime.Hosts.TryCreateAnimator(effectDef, activeVariantId, true, out SkeletonAnimatorBase createdAnimator))
            {
                return false;
            }

            animator = createdAnimator;
            animator.AnimationCompleted += HandleAnimationCompleted;
            animator.AnimationEvent += HandleAnimationEvent;
            animator.AnimationEventData += HandleAnimationEventData;

            Rot4 initialFacing = ResolveLogicalFacing();
            UpdateHorizontalFacing(initialFacing);
            animator.NotifyFacingChanged(SkeletonHostUtil.ToSkeletonFacing(initialFacing));

            if (!string.IsNullOrEmpty(animationOverride))
            {
                bool targetLoop = loopOverride ?? effectDef.ResolveLoop(activeVariantId);
                if (!animator.SetAnimation(0, animationOverride, targetLoop))
                {
                    Log.WarningOnce(
                        $"[SpriteEvo] Animation '{animationOverride}' not found on SpineEffectDef '{effectDef.defName}'; effect spawn aborted.",
                        Gen.HashCombine(effectDef.shortHash, animationOverride.GetHashCode()));
                    ReleaseInstance();
                    if (!Destroyed)
                    {
                        Destroy();
                    }
                    return false;
                }
            }
            else if (loopOverride.HasValue && !string.IsNullOrEmpty(animator.CurrentAnimation) && animator.CurrentLoop != loopOverride.Value)
            {
                animator.SetAnimation(0, animator.CurrentAnimation, loopOverride.Value);
            }

            if (activeFlipX)
            {
                animator.SetFlipX(true);
            }

            if (effectDef.physics != null && effectDef.physics.worldMotion)
            {
                SyncWorldMotion(initialFacing);
            }

            Pawn attachedPawn = followTarget as Pawn;
            handle = new SkeletonHandle(SkeletonHostKind.MapEffect, effectDef, activeVariantId, null, attachedPawn, this, this);
            handle.MarkActive();
            EvoRuntime.Hosts.RegisterEffectHandle(handle);
            EvoRuntime.Hosts.RegisterSceneResettable(this);

            behaviorRunner = BehaviorRunner.TryCreate(
                new BehaviorContext(this, effectDef, activeVariantId, SkeletonHostKind.MapEffect, attachedPawn, this, null, false, initialFacing, RequestFinish),
                effectDef.behaviors);
            isUpdating = true;
            try
            {
                behaviorRunner?.Attach();
            }
            finally
            {
                isUpdating = false;
            }

            if (Destroyed || isReleased || (finishRequested && (skipFadeOut || effectDef.fadeOutTime <= 0.0001f)))
            {
                ReleaseInstance();
                if (!Destroyed)
                {
                    Destroy();
                }
                return false;
            }

            // 无固定寿命、依赖播完销毁且行为未开播或请求结束时拒绝登记，避免留下永不结束的特效实例。
            if (effectDef.solidTime < 0f &&
                effectDef.destroyOnComplete &&
                string.IsNullOrEmpty(animator.CurrentAnimation) &&
                !finishRequested &&
                !fadingOut)
            {
                Log.WarningOnce(
                    $"[SpriteEvo] SpineEffectDef '{effectDef.defName}' has no active track-0 animation and no solidTime/finish source; effect spawn aborted.",
                    effectDef.shortHash ^ 0x51e7e11);
                ReleaseInstance();
                if (!Destroyed)
                {
                    Destroy();
                }
                return false;
            }

            if (finishRequested && !fadingOut)
            {
                fadingOut = true;
                fadeOutElapsed = 0f;
            }

            return true;
        }

        bool UpdateFollowPosition(bool allowDestroy)
        {
            if (followTarget == null) return true;

            if (followTarget.Destroyed || !followTarget.Spawned || followTarget.Map != Map)
            {
                if (effectDef.destroyIfTargetLost)
                {
                    if (allowDestroy && !Destroyed)
                    {
                        Destroy();
                    }
                    return false;
                }

                // 保留式脱离跟随目标时固化最后一次有效的世界姿态（位置、高度、朝向、旋转、镜像），避免脱离帧跳变。
                if (hasLastFollowPose)
                {
                    exactPosition = lastFollowWorldPos;
                    yOffset = lastFollowWorldPos.y - (effectDef.altitudeLayer.AltitudeFor() + effectDef.altitudeOffset + yFightingOffset);
                    exactRotation = lastFollowRotation;
                    Rotation = lastFollowFacing;
                    detachedFlipOverride = lastFollowFlipX;
                }
                else
                {
                    yOffset += followOffset.y;
                }
                followOffset = Vector3.zero;
                followTarget = null;
                return true;
            }

            if (TryResolveFollowPosition(out Vector3 targetPos, out bool resolvedFlipX, out float resolvedRotation, out bool hasBoneAltitude))
            {
                float resolvedY = hasBoneAltitude
                    ? targetPos.y + effectDef.altitudeOffset + yOffset + yFightingOffset
                    : effectDef.altitudeLayer.AltitudeFor() + effectDef.altitudeOffset + yOffset + yFightingOffset + followOffset.y;
                lastFollowWorldPos = new Vector3(targetPos.x, resolvedY, targetPos.z);
                lastFollowFlipX = resolvedFlipX;
                lastFollowRotation = resolvedRotation;
                lastFollowFacing = ResolveLogicalFacing();
                hasLastFollowPose = true;

                exactPosition = targetPos;
                IntVec3 cell = targetPos.ToIntVec3();
                if (Spawned && Map != null)
                {
                    if (!cell.InBounds(Map))
                    {
                        if (allowDestroy && !Destroyed)
                        {
                            Destroy();
                        }
                        return false;
                    }
                    if (cell != Position)
                    {
                        Position = cell;
                    }
                }
            }

            return true;
        }

        bool TryComputeDrawMatrix(out Matrix4x4 matrix, out Rot4 renderFacing)
        {
            matrix = Matrix4x4.identity;
            renderFacing = ResolveLogicalFacing();
            MeshRenderProperties render = effectDef.meshRender;
            if (render == null) return false;

            float baseAltitude = effectDef.altitudeLayer.AltitudeFor() + effectDef.altitudeOffset + yOffset + yFightingOffset;
            Vector3 worldPos;
            bool resolvedFlipX;
            float resolvedRotation;

            if (followTarget != null)
            {
                if (!TryResolveFollowPosition(out worldPos, out resolvedFlipX, out resolvedRotation, out bool hasBoneAltitude))
                {
                    return false;
                }

                if (hasBoneAltitude)
                {
                    // 骨骼挂点高度优先于绝对层级，但仍叠加特效独立高度偏移与实例防闪烁偏移。
                    worldPos.y += effectDef.altitudeOffset + yOffset + yFightingOffset;
                }
                else
                {
                    worldPos.y = baseAltitude + followOffset.y;
                }

                lastFollowWorldPos = worldPos;
                lastFollowFlipX = resolvedFlipX;
                lastFollowRotation = resolvedRotation;
                lastFollowFacing = renderFacing;
                hasLastFollowPose = true;
            }
            else
            {
                worldPos = new Vector3(exactPosition.x, baseAltitude, exactPosition.z);
                resolvedFlipX = detachedFlipOverride ?? GetEffectiveFlipX(renderFacing);
                resolvedRotation = exactRotation;
            }

            worldPos += effectDef.ResolveEffectiveDrawOffset(activeVariantId, renderFacing, null);
            Quaternion rotationQuat = resolvedRotation == 0f
                ? Quaternion.identity
                : Quaternion.AngleAxis(resolvedRotation, Vector3.up);
            Vector2 drawSize = effectDef.ResolveEffectiveDrawSize(activeVariantId, renderFacing, null);
            Vector3 scale = new(
                drawSize.x * linearScale.x * curvedScale.x * (resolvedFlipX ? -1f : 1f),
                1f,
                drawSize.y * linearScale.z * curvedScale.z);
            matrix = Matrix4x4.TRS(worldPos, rotationQuat, scale);
            return true;
        }

        bool TryResolveFollowPosition(out Vector3 worldPos, out bool resolvedFlipX, out float resolvedRotation, out bool hasBoneAltitude)
        {
            worldPos = Vector3.zero;
            resolvedFlipX = activeFlipX;
            resolvedRotation = exactRotation;
            hasBoneAltitude = false;

            Thing target = followTarget;
            if (target == null || target.Destroyed || !target.Spawned || target.Map != Map) return false;

            if (!SkeletonHostUtil.TryResolveAnchor(
                    target,
                    null,
                    followBoneChannel,
                    followBoneName,
                    followAttachPoint,
                    out Vector3 anchor,
                    out bool hostFlip,
                    out hasBoneAltitude))
            {
                return false;
            }

            Vector3 scaledOffset = followOffset;
            if (followFlip)
            {
                if (hostFlip)
                {
                    scaledOffset.x = -scaledOffset.x;
                }
                resolvedFlipX = hostFlip ^ activeFlipX;
            }
            else
            {
                resolvedFlipX = GetEffectiveFlipX(ResolveLogicalFacing());
            }

            if (followRotation)
            {
                resolvedRotation = exactRotation + target.Rotation.AsAngle;
            }

            worldPos = new Vector3(anchor.x + scaledOffset.x, anchor.y + scaledOffset.y, anchor.z + scaledOffset.z);
            return true;
        }

        SkeletonRenderEffect ResolveRenderEffect(float alpha)
        {
            if (activeMapEffect.Enabled) return activeMapEffect;

            if (effectDef.antiOverlapFade && alpha < 0.999f)
            {
                return SkeletonRenderEffect.CreateAntiOverlapFade(effectDef.fadeAlphaCutoff);
            }

            return SkeletonRenderEffect.None;
        }

        Rot4 ResolveLogicalFacing()
        {
            // 跟随目标存在时朝向始终跟随目标，FollowFlip 仅控制水平镜像而不把多向动画切回 Mote 自身朝向。
            if (followTarget != null && !followTarget.Destroyed && followTarget.Spawned)
            {
                return followTarget.Rotation;
            }
            return Rotation;
        }

        void UpdateHorizontalFacing(Rot4 facing)
        {
            HorizontalFlipMode mode = effectDef != null
                ? effectDef.ResolveFlipMode(activeVariantId)
                : HorizontalFlipMode.None;
            SkeletonHostUtil.UpdateHorizontalFacing(mode, facing, ref lastHorizontalWest);
        }

        bool GetEffectiveFlipX(Rot4 facing)
        {
            HorizontalFlipMode mode = effectDef != null
                ? effectDef.ResolveFlipMode(activeVariantId)
                : HorizontalFlipMode.None;
            return SkeletonHostUtil.GetEffectiveFlipX(mode, facing, activeFlipX, lastHorizontalWest);
        }

        void HandleAnimationCompleted(int track, string animationName)
        {
            if (isReleased || Destroyed) return;

            if (track == 0)
            {
                pendingComplete = true;
            }

            behaviorRunner?.NotifyAnimationCompleted(track, animationName);
            SafeEventDispatch.Invoke(completedHandlers, nameof(Mote_Skeleton), track, animationName);
        }

        void HandleAnimationEvent(int track, string eventName)
        {
            if (isReleased || Destroyed) return;

            SafeEventDispatch.Invoke(eventHandlers, nameof(Mote_Skeleton), track, eventName);
        }

        void HandleAnimationEventData(SkeletonEventData eventData)
        {
            if (isReleased || Destroyed) return;

            behaviorRunner?.NotifyAnimationEvent(in eventData);
            SafeEventDispatch.Invoke(eventDataHandlers, nameof(Mote_Skeleton), in eventData);
        }

        internal void RefreshForLiveDefEdit(bool structural)
        {
            if (!UnityData.IsInMainThread || isReleased || Destroyed || effectDef == null) return;

            Rot4 logicalFacing = ResolveLogicalFacing();
            UpdateHorizontalFacing(logicalFacing);
            if (!structural || animator == null || animator.IsDisposed) return;

            if (!EvoRuntime.Hosts.TryCreateAnimator(effectDef, activeVariantId, false, out SkeletonAnimatorBase nextAnimator))
            {
                return;
            }

            SkeletonAnimatorBase previousAnimator = animator;
            bool committed = false;
            try
            {
                nextAnimator.NotifyFacingChanged(SkeletonHostUtil.ToSkeletonFacing(logicalFacing));
                if (!string.IsNullOrEmpty(previousAnimator.CurrentSkin))
                {
                    nextAnimator.SetSkin(previousAnimator.CurrentSkin);
                }
                nextAnimator.SetTimeScale(previousAnimator.TimeScale);
                nextAnimator.SetColor(previousAnimator.Color);
                nextAnimator.SetFlipX(previousAnimator.FlipX);
                nextAnimator.SetPhysicsWind(previousAnimator.PhysicsWind);
                nextAnimator.SetPhysicsGravity(previousAnimator.PhysicsGravity);
                nextAnimator.SetPhysicsMixScale(previousAnimator.PhysicsMixScale);
                SkeletonCompState.MigrateTracks(previousAnimator, nextAnimator, effectDef, activeVariantId);

                if (isReleased || Destroyed || !ReferenceEquals(animator, previousAnimator)) return;

                previousAnimator.AnimationCompleted -= HandleAnimationCompleted;
                previousAnimator.AnimationEvent -= HandleAnimationEvent;
                previousAnimator.AnimationEventData -= HandleAnimationEventData;
                nextAnimator.AnimationCompleted += HandleAnimationCompleted;
                nextAnimator.AnimationEvent += HandleAnimationEvent;
                nextAnimator.AnimationEventData += HandleAnimationEventData;

                animator = nextAnimator;
                committed = true;
                if (effectDef.physics != null && effectDef.physics.worldMotion)
                {
                    SyncWorldMotion(logicalFacing);
                }
            }
            finally
            {
                if (committed)
                {
                    previousAnimator.Dispose();
                    SkeletonControllerExtensions.CancelUnmigratedWaitersForController(this);
                }
                else
                {
                    nextAnimator.AnimationCompleted -= HandleAnimationCompleted;
                    nextAnimator.AnimationEvent -= HandleAnimationEvent;
                    nextAnimator.AnimationEventData -= HandleAnimationEventData;
                    nextAnimator.Dispose();
                }
            }
        }

        void ReleaseInstance()
        {
            if (isReleased) return;

            isReleased = true;
            EvoRuntime.Hosts.UnregisterSceneResettable(this);

            BehaviorRunner oldRunner = behaviorRunner;
            SkeletonHandle oldHandle = handle;
            SkeletonAnimatorBase oldAnimator = animator;

            behaviorRunner = null;
            handle = null;
            animator = null;
            followTarget = null;
            SkeletonControllerExtensions.CancelWaitersForController(this);
            completedHandlers = null;
            eventHandlers = null;
            eventDataHandlers = null;

            try
            {
                oldRunner?.Detach();
            }
            catch (Exception exception)
            {
                Log.Error($"[SpriteEvo] Failed to detach behavior on SpineEffectDef '{effectDef?.defName ?? "<unknown>"}': {exception}");
            }

            if (oldHandle != null)
            {
                oldHandle.MarkDisposed();
                EvoRuntime.Hosts.UnregisterEffectHandle(oldHandle);
            }

            if (oldAnimator != null)
            {
                oldAnimator.AnimationCompleted -= HandleAnimationCompleted;
                oldAnimator.AnimationEvent -= HandleAnimationEvent;
                oldAnimator.AnimationEventData -= HandleAnimationEventData;
                oldAnimator.Dispose();
            }
        }
    }
}
