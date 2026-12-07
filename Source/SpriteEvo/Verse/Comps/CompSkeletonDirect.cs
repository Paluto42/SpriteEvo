using SpriteEvo.Behaviors;
using SpriteEvo.Rendering;
using SpriteEvo.Runtime;
using SpriteEvo.Serialization;
using System;
using UnityEngine;
using Verse;

namespace SpriteEvo
{
    public class CompSkeletonDirect : CompSkeletonBase
    {
        public CompProperties_SkeletonDirect Props => (CompProperties_SkeletonDirect)props;

        readonly Func<bool> drawValidPredicate;
        SkeletonFollowState follow = new();
        SkeletonHostRecord activeDrawingRecord;
        Map registeredTickMap;
        int lastSyncedVisualFrame = -1;
        bool resolvingWorldTransform;

        public Thing FollowTarget => follow.target;
        protected SkeletonFollowState Follow => follow;
        internal override SkeletonFollowState FollowState => follow;

        public CompSkeletonDirect()
        {
            drawValidPredicate = IsCurrentDrawValid;
        }

        internal override void AdoptLoadedFollow(SkeletonFollowState loadedFollow)
        {
            follow = loadedFollow ?? new SkeletonFollowState();
        }

        bool IsCurrentDrawValid()
        {
            SkeletonHostRecord current = activeDrawingRecord;
            return current != null &&
                ReferenceEquals(hostRecord, current) &&
                !current.IsDisposed &&
                !IsDestroyed &&
                !isReleasing &&
                parent != null &&
                parent.Spawned;
        }

        void SyncMapTickRegistration()
        {
            Map targetMap = parent != null && parent.Spawned && !IsDestroyed && ActiveSkeletonDef != null ? parent.Map : null;
            if (ReferenceEquals(registeredTickMap, targetMap)) return;

            if (registeredTickMap != null)
            {
                EvoRuntime.Hosts.UnregisterMapDirect(registeredTickMap, this);
                registeredTickMap = null;
            }

            if (targetMap != null)
            {
                EvoRuntime.Hosts.RegisterMapDirect(targetMap, this);
                registeredTickMap = targetMap;
            }
        }

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            initFailed = false;
            lastSyncedVisualFrame = -1;
            SpineSkeletonDef def = ActiveSkeletonDef;
            if (def != null && parent != null && !IsDestroyed)
            {
                string variantId = EnsureVariantSelected(def);
                EvoRuntime.Hosts.RegisterSceneResettable(this);
                SyncMapTickRegistration();
                if (EvoMod.AutoPreloadEnabled && hostRecord == null && !initFailed)
                {
                    SpineAssetDef initialAsset = def.ResolveAssetForFacing(parent.Rotation, variantId);
                    if (initialAsset != null)
                    {
                        SkeletonUtil.Preload(initialAsset);
                    }
                }
            }
        }

        public override void CompTick()
        {
            base.CompTick();
            if (!UnityData.IsInMainThread || parent == null || !parent.Spawned) return;

            // 仅在 Tick 阶段保持 Ethereal 跟随坐标不掉队；行为与轨道步进按所属地图逻辑 Tick 统一驱动。
            SyncEtherealPosition(follow.target);
        }

        void PruneDestroyedFollowTarget()
        {
            if (follow.target != null && follow.target.Destroyed)
            {
                follow.Clear();
            }
        }

        internal void ProcessMapLogicalTicks(int ticksPassed)
        {
            if (ticksPassed <= 0 || IsDestroyed || isReleasing || parent is not { Spawned: true, Suspended: false }) return;

            PruneDestroyedFollowTarget();
            SyncEtherealPosition(follow.target);

            SkeletonAnimatorBase currentAnimator = EnsureAnimator();
            BehaviorRunner runner = behaviorRunner;
            int serial = commitSerial;
            if (currentAnimator == null || currentAnimator.IsDisposed) return;

            lastSyncedVisualFrame = Time.frameCount;
            Rot4 facing = ResolveLogicalFacing();
            UpdateHorizontalFacing(facing);
            currentAnimator.NotifyFacingChanged(SkeletonHostUtil.ToSkeletonFacing(facing));
            if (serial != commitSerial || currentAnimator.IsDisposed) return;

            SpineSkeletonDef def = ActiveSkeletonDef;
            if (def?.physics != null && def.physics.worldMotion)
            {
                if (!ReferenceEquals(lastMotionMap, parent.Map))
                {
                    currentAnimator.ResetWorldMotion();
                    lastMotionMap = parent.Map;
                }
                SyncWorldMotion(currentAnimator, def, state.activeVariantId, facing, state.lastHorizontalWest);
            }

            runner?.NotifyFacingChanged(facing);

            float deltaSeconds = Mathf.Clamp(ticksPassed / 60f, 0f, 0.25f);
            if (serial != commitSerial || currentAnimator.IsDisposed) return;

            // 与 CompSkeletonPawn 一致：先由行为管线更新状态/切变体/调倍速，再推进当前动画器。
            runner?.Tick(deltaSeconds);
            if (IsDestroyed || isReleasing || !ReferenceEquals(behaviorRunner, runner)) return;

            SkeletonAnimatorBase activeAnimator = hostRecord?.Animator;
            if (activeAnimator == null || activeAnimator.IsDisposed) return;
            activeAnimator.Advance(deltaSeconds);
        }

        void SyncVisualStateForDraw()
        {
            int frame = Time.frameCount;
            if (lastSyncedVisualFrame == frame && hostRecord != null && !hostRecord.IsDisposed) return;

            lastSyncedVisualFrame = frame;
            PruneDestroyedFollowTarget();
            SyncEtherealPosition(follow.target);

            SkeletonAnimatorBase currentAnimator = EnsureAnimator();
            int serial = commitSerial;
            if (currentAnimator == null || currentAnimator.IsDisposed) return;

            Rot4 facing = ResolveLogicalFacing();
            UpdateHorizontalFacing(facing);
            currentAnimator.NotifyFacingChanged(SkeletonHostUtil.ToSkeletonFacing(facing));
            if (serial != commitSerial || currentAnimator.IsDisposed) return;

            SpineSkeletonDef def = ActiveSkeletonDef;
            if (def?.physics != null && def.physics.worldMotion)
            {
                if (!ReferenceEquals(lastMotionMap, parent.Map))
                {
                    currentAnimator.ResetWorldMotion();
                    lastMotionMap = parent.Map;
                }
                SyncWorldMotion(currentAnimator, def, state.activeVariantId, facing, state.lastHorizontalWest);
            }

            behaviorRunner?.NotifyFacingChanged(facing);
        }

        public override void PostDraw()
        {
            base.PostDraw();
            if (!UnityData.IsInMainThread || IsDestroyed || isReleasing || parent == null || !parent.Spawned) return;

            SyncVisualStateForDraw();
            SkeletonHostRecord currentModel = hostRecord;
            if (currentModel == null || currentModel.IsDisposed || !TryComputeDrawMatrix(out Matrix4x4 matrix, out Rot4 renderFacing)) return;

            SkeletonRenderEffect effect = state.activeMapEffect;
            SkeletonMapMeshes meshes = currentModel.Animator.PrepareMapMeshes(SkeletonHostUtil.ToSkeletonFacing(renderFacing), effect, false, AimTargets, in matrix);
            if (meshes == null || IsStaleRecord(currentModel)) return;

            activeDrawingRecord = currentModel;
            try
            {
                SkeletonDraw.Submit(currentModel.Animator, meshes, in matrix, Color, in effect, drawValidPredicate);
            }
            finally
            {
                activeDrawingRecord = null;
            }
        }

        public bool SetFollowTarget(Thing target, Vector3 offset, bool followFlip)
        {
            if (!UnityData.IsInMainThread || target == null || ReferenceEquals(target, parent)) return false;

            follow.target = target;
            follow.targetChannel = null;
            follow.boneName = null;
            follow.offset = offset;
            follow.flip = followFlip;
            SyncEtherealPosition(target);
            UpdateHorizontalFacing(ResolveLogicalFacing());
            return true;
        }

        public bool SetFollowBone(Thing target, string targetChannel, string boneName, Vector3 offset, bool followFlip)
        {
            if (!UnityData.IsInMainThread || target == null || string.IsNullOrWhiteSpace(targetChannel) || string.IsNullOrEmpty(boneName)) return false;

            string normalizedChannel = targetChannel.Trim();
            if (ReferenceEquals(target, parent) && normalizedChannel == Channel) return false;

            follow.target = target;
            follow.targetChannel = normalizedChannel;
            follow.boneName = boneName;
            follow.offset = offset;
            follow.flip = followFlip;
            SyncEtherealPosition(target);
            UpdateHorizontalFacing(ResolveLogicalFacing());
            return true;
        }

        public void ClearFollowTarget()
        {
            if (!UnityData.IsInMainThread) return;

            follow.Clear();
            UpdateHorizontalFacing(ResolveLogicalFacing());
        }

        internal override bool TryGetHostMatrix(out Matrix4x4 worldMatrix)
        {
            return TryComputeDrawMatrix(out worldMatrix, out _);
        }

        internal override bool TryGetHostMatrixAndFacing(out Matrix4x4 worldMatrix, out Rot4 renderFacing)
        {
            return TryComputeDrawMatrix(out worldMatrix, out renderFacing);
        }

        void SyncWorldMotion(SkeletonAnimatorBase targetAnimator, SpineSkeletonDef def, string variantId, Rot4 facing, bool lastHorizontalWest)
        {
            if (targetAnimator == null || def?.meshRender == null || parent == null) return;

            Vector3 drawPos = parent.DrawPos;
            Vector2 drawSize = def.ResolveEffectiveDrawSize(variantId, facing, drawScaleOverride);
            bool flipX = SkeletonHostUtil.GetEffectiveFlipX(def.ResolveFlipMode(variantId), facing, FlipX, lastHorizontalWest);
            Vector2 signedScale = new(drawSize.x * (flipX ? -1f : 1f), drawSize.y);
            float rotationDeg = def.meshRender.ignoreBodyRotation || !Props.followParentRotation ? 0f : facing.AsAngle;
            targetAnimator.NotifyWorldTransform(new Vector2(drawPos.x, drawPos.z), rotationDeg, signedScale);
        }

        protected virtual bool TryComputeDrawMatrix(out Matrix4x4 matrix, out Rot4 renderFacing)
        {
            matrix = Matrix4x4.identity;
            renderFacing = Rot4.South;
            SpineSkeletonDef def = ActiveSkeletonDef;
            if (def?.meshRender == null ||
                !TryResolveWorldTransform(out Vector3 worldPos, out renderFacing, out bool resolvedFlipX))
            {
                return false;
            }

            MeshRenderProperties render = def.meshRender;
            string variantId = state.activeVariantId;
            worldPos += def.ResolveEffectiveDrawOffset(variantId, renderFacing, drawOffsetOverride) + Props.drawOffset;

            Quaternion rotation = render.ignoreBodyRotation || !Props.followParentRotation
                ? Quaternion.identity
                : renderFacing.AsQuat;
            Vector2 drawSize = def.ResolveEffectiveDrawSize(variantId, renderFacing, drawScaleOverride);
            Vector3 scale = new(drawSize.x * (resolvedFlipX ? -1f : 1f), 1f, drawSize.y);
            matrix = Matrix4x4.TRS(worldPos, rotation, scale);
            return true;
        }

        bool TryResolveWorldTransform(out Vector3 worldPos, out Rot4 renderFacing, out bool resolvedFlipX)
        {
            renderFacing = ResolveLogicalFacing();
            resolvedFlipX = GetEffectiveFlipX(renderFacing);
            if (resolvingWorldTransform)
            {
                worldPos = Vector3.zero;
                return false;
            }

            AltitudeLayer resolvedLayer = Props.altitudeLayer ?? parent.def.altitudeLayer;
            float baseAltitude = resolvedLayer.AltitudeFor() + Props.altitudeOffset;
            Thing target = follow.target;
            if (target != null && target.Destroyed)
            {
                follow.Clear();
                target = null;
            }
            if (target == null)
            {
                Vector3 parentPos = parent.DrawPos;
                worldPos = new Vector3(parentPos.x, baseAltitude, parentPos.z);
                return true;
            }

            if (!target.Spawned || target.Map != parent.Map)
            {
                worldPos = Vector3.zero;
                return false;
            }

            resolvingWorldTransform = true;
            try
            {
                string followBone = !string.IsNullOrEmpty(follow.targetChannel) ? follow.boneName : null;
                if (!SkeletonHostUtil.TryResolveAnchor(
                        target,
                        this,
                        follow.targetChannel,
                        followBone,
                        RimWorld.AttachPointType.RootNone,
                        out Vector3 anchor,
                        out bool hostFlip,
                        out bool hasBoneWorld))
                {
                    worldPos = Vector3.zero;
                    return false;
                }

                Vector3 scaledFollowOffset = follow.offset;
                if (follow.flip)
                {
                    if (hostFlip)
                    {
                        scaledFollowOffset.x = -scaledFollowOffset.x;
                    }
                    resolvedFlipX = hostFlip ^ FlipX;
                }

                float resolvedY = (hasBoneWorld ? anchor.y : baseAltitude) + scaledFollowOffset.y;
                worldPos = new Vector3(anchor.x + scaledFollowOffset.x, resolvedY, anchor.z + scaledFollowOffset.z);
                return true;
            }
            finally
            {
                resolvingWorldTransform = false;
            }
        }

        void SyncEtherealPosition(Thing target)
        {
            if (parent == null || !parent.Spawned || target == null || target.Destroyed || !target.Spawned) return;

            if (target.Map == parent.Map &&
                parent.def.category == ThingCategory.Ethereal &&
                target.Position != parent.Position &&
                target.Position.InBounds(parent.Map))
            {
                parent.Position = target.Position;
            }
        }

        protected virtual Rot4 ResolveLogicalFacing()
        {
            if (follow.target != null && follow.flip && !follow.target.Destroyed && follow.target.Spawned)
            {
                return follow.target.Rotation;
            }

            return parent != null ? parent.Rotation : Rot4.South;
        }

        void UpdateHorizontalFacing(Rot4 facing)
        {
            SpineSkeletonDef def = ActiveSkeletonDef;
            HorizontalFlipMode mode = def != null
                ? def.ResolveFlipMode(state.activeVariantId)
                : HorizontalFlipMode.None;
            SkeletonHostUtil.UpdateHorizontalFacing(mode, facing, ref state.lastHorizontalWest);
        }

        internal override bool TryCreateCandidate(SpineSkeletonDef def, string variantId, out SkeletonHostRecord record)
        {
            return EvoRuntime.Hosts.TryCreateThingCandidate(parent, this, def, variantId, out record);
        }

        internal override bool CommitRecord(SkeletonHostRecord record)
        {
            return EvoRuntime.Hosts.CommitThingRecord(parent, Channel, this, record);
        }

        internal override void PrepareVariantAnimator(SkeletonAnimatorBase previousAnimator, SkeletonAnimatorBase nextAnimator, SpineSkeletonDef def, string variantId, SkeletonCompState.VariantAppearance prepared)
        {
            Rot4 logicalFacing = ResolveLogicalFacing();
            SkeletonHostUtil.UpdateHorizontalFacing(def.ResolveFlipMode(variantId), logicalFacing, ref prepared.lastHorizontalWest);
            nextAnimator.NotifyFacingChanged(SkeletonHostUtil.ToSkeletonFacing(logicalFacing));
            state.FilterAndApplyStateForVariant(previousAnimator, nextAnimator, prepared);
            if (def.physics != null && def.physics.worldMotion && parent.Spawned)
            {
                SyncWorldMotion(nextAnimator, def, variantId, logicalFacing, prepared.lastHorizontalWest);
            }
        }

        internal override void BindCreatedRecord(SkeletonHostRecord targetModel, SpineSkeletonDef def, string variantId, int expectedCommitSerial)
        {
            Rot4 logicalFacing = ResolveLogicalFacing();
            UpdateHorizontalFacing(logicalFacing);
            targetModel.Animator.NotifyFacingChanged(SkeletonHostUtil.ToSkeletonFacing(logicalFacing));
            state.ApplySavedState(targetModel.Animator, def, out bool restoredFromSave);
            if (def.physics != null && def.physics.worldMotion && parent != null && parent.Spawned)
            {
                lastMotionMap = parent.Map;
                SyncWorldMotion(targetModel.Animator, def, variantId, logicalFacing, state.lastHorizontalWest);
            }
            SyncMapTickRegistration();

            FinalizeCreatedRecord(targetModel, def, variantId, expectedCommitSerial, restoredFromSave, SkeletonHostKind.MapThing, null, logicalFacing);
        }

        internal override bool IsPrimaryOwnerForChannel()
        {
            if (parent == null) return true;

            CompSkeletonDirect primary = SkeletonSaveContainer.FindOwner<CompSkeletonDirect>(parent, Channel);
            return primary == null || ReferenceEquals(primary, this);
        }

        internal override bool HasValidHost => parent != null;

        internal override void ResetHostDrawState()
        {
            lastSyncedVisualFrame = -1;
        }

        protected override void OnVariantChanged(bool animatorSwapped)
        {
            lastSyncedVisualFrame = -1;
            if (parent != null && !parent.Destroyed)
            {
                UpdateHorizontalFacing(ResolveLogicalFacing());
            }
        }

        internal override void OnLiveDefRenderRefresh()
        {
            lastSyncedVisualFrame = -1;
            if (parent != null && !parent.Destroyed)
            {
                UpdateHorizontalFacing(ResolveLogicalFacing());
            }
        }

        internal override void ReleaseInstance(bool unregister)
        {
            if (unregister)
            {
                ClearAimTargetsOnRelease();
                EvoRuntime.Hosts.UnregisterSceneResettable(this);
                if (registeredTickMap != null)
                {
                    EvoRuntime.Hosts.UnregisterMapDirect(registeredTickMap, this);
                    registeredTickMap = null;
                }
            }

            BehaviorRunner runner = behaviorRunner;
            SkeletonHostRecord currentModel = hostRecord;
            behaviorRunner = null;
            hostRecord = null;
            lastMotionMap = null;
            lastSyncedVisualFrame = -1;

            try
            {
                DetachBehaviorsAndEvents(runner, currentModel);
            }
            finally
            {
                if (currentModel != null)
                {
                    EvoRuntime.Hosts.ReleaseThingRecord(currentModel.Handle.Thing, currentModel.Handle.Channel, currentModel);
                }
            }
        }
    }
}
