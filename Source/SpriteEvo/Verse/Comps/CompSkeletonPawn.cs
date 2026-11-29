using RimWorld;
using SpriteEvo.Behaviors;
using SpriteEvo.Runtime;
using SpriteEvo.Serialization;
using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace SpriteEvo
{
    //基于 PawnRenderNode 进行绘制，与CompSkeletonDirect实现不同
    public class CompSkeletonPawn : CompSkeletonBase
    {
        List<string> tmpApparelSkins;
        PawnRenderNode_Skeleton renderNode;
        HashSet<int> portraitDirtyTracks;

        bool hasLastMapMatrix;
        int lastMapFrame;
        Vector3 lastMapDrawPos;
        Rot4 lastMapFacing;
        bool lastMapFlipHead;
        PawnPosture lastMapPosture;
        Matrix4x4 lastMapMatrix;

        public CompProperties_SkeletonPawn Props => (CompProperties_SkeletonPawn)props;

        internal bool IsDestroyed => isDestroyed;

        public RenderNodeSkipFlags SkipNodes
        {
            get
            {
                SpineSkeletonDef def = ActiveSkeletonDef;
                if (hostRecord == null || def?.pawnRender == null) return RenderNodeSkipFlags.None;

                return def.pawnRender.skipNodes;
            }
        }

        // 节点不可绘制时自动放行原版节点，避免白骨化/断头/全罩头盔下留空。
        public virtual RenderNodeSkipFlags ResolveSkipNodes(PawnDrawParms parms)
        {
            RenderNodeSkipFlags flags = SkipNodes;
            if (flags == RenderNodeSkipFlags.None) return RenderNodeSkipFlags.None;

            PawnRenderNode_Skeleton node = renderNode;
            if (node != null && !node.Worker.CanDrawNow(node, parms))
            {
                return RenderNodeSkipFlags.None;
            }

            return flags;
        }

        protected PawnRenderNode_Skeleton RenderNode
        {
            get => renderNode;
            set => renderNode = value;
        }

        internal void RegisterRenderNodeIfUnset(PawnRenderNode_Skeleton node)
        {
            renderNode ??= node;
        }

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            initFailed = false;
            if (parent is Pawn pawn && !string.IsNullOrEmpty(Channel) && !isDestroyed)
            {
                // 空通道在动态分配骨骼前不注册到地图宿主表，确保无骨骼角色不进入任何每帧补丁路径。
                SpineSkeletonDef def = ActiveSkeletonDef;
                if (def == null) return;

                string variantId = EnsureVariantSelected(def);
                EvoRuntime.Hosts.Register(pawn, this);
                if (EvoMod.AutoPreloadEnabled && hostRecord == null && !initFailed)
                {
                    SpineAssetDef initialAsset = def.ResolveAssetForFacing(pawn.Rotation, variantId);
                    if (initialAsset != null)
                    {
                        SkeletonUtil.Preload(initialAsset);
                    }
                }
            }
        }

        public override List<PawnRenderNode> CompRenderNodes()
        {
            SkeletonAnimatorBase currentAnimator = EnsureAnimator();
            SpineSkeletonDef def = ActiveSkeletonDef;
            if (currentAnimator == null || parent is not Pawn pawn || def?.meshRender == null)
            {
                renderNode = null;
                return null;
            }

            string variantId = state.activeVariantId;
            SkeletonHostUtil.ApplyApparelSkins(pawn, def, variantId, currentAnimator, tmpApparelSkins ??= []);

            if (pawn.Spawned)
            {
                EvoRuntime.Hosts.Register(pawn, this);
            }
            else
            {
                EvoRuntime.Hosts.RegisterSceneResettable(this);
            }

            PawnRenderNodeProperties_Skeleton nodeProperties = CreateRenderNodeProperties(pawn, def, variantId);
            PawnRenderNode_Skeleton node = CreateRenderNode(pawn, nodeProperties, pawn.Drawer.renderer.renderTree);
            renderNode = node;
            return [node];
        }

        PawnRenderNode_Skeleton CreateRenderNode(Pawn pawn, PawnRenderNodeProperties_Skeleton nodeProperties, PawnRenderTree tree)
        {
            Type nodeType = nodeProperties?.nodeClass;
            if (nodeType != null &&
                nodeType != typeof(PawnRenderNode_Skeleton) &&
                !nodeType.IsAbstract &&
                typeof(PawnRenderNode_Skeleton).IsAssignableFrom(nodeType))
            {
                try
                {
                    if (Activator.CreateInstance(nodeType, pawn, nodeProperties, tree, this) is PawnRenderNode_Skeleton customNode)
                    {
                        return customNode;
                    }
                }
                catch (Exception exception)
                {
                    Log.ErrorOnce(
                        $"[SpriteEvo] Failed to create custom PawnRenderNode_Skeleton '{nodeType.FullName}': {exception}",
                        nodeType.GetHashCode());
                }
            }

            return new PawnRenderNode_Skeleton(pawn, nodeProperties, tree, this);
        }

        protected virtual PawnRenderNodeProperties_Skeleton CreateRenderNodeProperties(Pawn pawn, SpineSkeletonDef def, string variantId)
        {
            MeshRenderProperties render = def.meshRender;
            PawnRenderProperties pawnRender = def.pawnRender ?? new PawnRenderProperties();
            Type resolvedWorker = SkeletonTypeResolver.IsInstantiable<PawnRenderNodeWorker_Skeleton>(pawnRender.workerClass)
                ? pawnRender.workerClass
                : typeof(PawnRenderNodeWorker_Skeleton);

            return new PawnRenderNodeProperties_Skeleton
            {
                nodeClass = pawnRender.nodeClass ?? typeof(PawnRenderNode_Skeleton),
                workerClass = resolvedWorker,
                useGraphic = false,
                pawnType = PawnRenderNodeProperties.RenderNodePawnType.Any,
                parentTagDef = pawnRender.parentTagDef,
                skipFlag = pawnRender.skipFlag,
                rotDrawMode = pawnRender.rotDrawMode,
                useRottenColor = pawnRender.useRottenColor,
                drawData = pawnRender.drawData,
                baseLayer = pawnRender.baseLayer,
                drawSize = drawScaleOverride ?? def.ResolveDrawSize(variantId),
                drawOffset = drawOffsetOverride ?? def.ResolveDrawOffset(variantId),
                facingDraw = def.ResolveFacingDraw(variantId),
                flipMode = def.ResolveFlipMode(variantId),
                ignoreBodyRotation = render.ignoreBodyRotation,
                rotateIndependently = render.ignoreBodyRotation,
                hasDrawScaleOverride = drawScaleOverride.HasValue,
                hasDrawOffsetOverride = drawOffsetOverride.HasValue,
                debugLabel = $"SpriteEvo:{def.defName}:{Channel}"
            };
        }

        public override void Notify_PassedToWorld()
        {
            using (SkeletonCommitGuard.Enter(ref commitSerial, ref isReleasing))
            {
                if (Animator != null)
                {
                    state.SaveTracks(Animator);
                }
                ReleaseInstance(true);
            }
            base.Notify_PassedToWorld();
        }

        internal static void ResolveEffectiveDrawFacing(Pawn pawn, Rot4 rawFacing, bool portrait, out Rot4 effectiveFacing, out bool flipHead)
        {
            effectiveFacing = rawFacing;
            flipHead = false;
            if (pawn != null &&
                pawn.RaceProps.Humanlike &&
                pawn.Crawling &&
                !portrait &&
                effectiveFacing == Rot4.South)
            {
                effectiveFacing = Rot4.North;
                flipHead = true;
            }
        }

        internal void RecordMapMatrix(Matrix4x4 matrix, Vector3 drawPos, Rot4 facing, bool flipHead, PawnPosture posture)
        {
            lastMapMatrix = matrix;
            lastMapDrawPos = drawPos;
            lastMapFacing = facing;
            lastMapFlipHead = flipHead;
            lastMapPosture = posture;
            lastMapFrame = Time.frameCount;
            hasLastMapMatrix = true;
        }

        internal void ProcessPostTickVisuals(int ticksPassed)
        {
            if (ticksPassed <= 0 || parent is not Pawn { Spawned: true } pawn) return;

            SkeletonAnimatorBase currentAnimator = EnsureAnimator();
            BehaviorRunner runner = behaviorRunner;
            int serial = commitSerial;
            if (currentAnimator == null || currentAnimator.IsDisposed) return;

            SpineSkeletonDef def = ActiveSkeletonDef;
            HorizontalFlipMode mode = def != null
                ? def.ResolveFlipMode(state.activeVariantId)
                : HorizontalFlipMode.None;
            SkeletonHostUtil.UpdateHorizontalFacing(mode, pawn.Rotation, ref state.lastHorizontalWest);
            currentAnimator.NotifyFacingChanged(SkeletonHostUtil.ToSkeletonFacing(pawn.Rotation));
            if (serial != commitSerial || currentAnimator.IsDisposed) return;

            if (def?.physics != null && def.physics.worldMotion)
            {
                if (!ReferenceEquals(lastMotionMap, pawn.Map))
                {
                    currentAnimator.ResetWorldMotion();
                    lastMotionMap = pawn.Map;
                }
                SyncWorldMotion(currentAnimator, def, state.activeVariantId, pawn);
            }

            runner?.NotifyFacingChanged(pawn.Rotation);

            float deltaSeconds = Mathf.Clamp(ticksPassed / 60f, 0f, 0.25f);
            if (serial != commitSerial || currentAnimator.IsDisposed) return;
            currentAnimator.Advance(deltaSeconds);
            if (serial == commitSerial && !currentAnimator.IsDisposed)
            {
                runner?.Tick(deltaSeconds);
            }
        }

        internal override bool TryGetHostMatrix(out Matrix4x4 worldMatrix)
        {
            return TryGetNodeWorldMatrix((Pawn)parent, out worldMatrix, out _);
        }

        internal override bool TryGetHostMatrixAndFacing(out Matrix4x4 worldMatrix, out Rot4 renderFacing)
        {
            return TryGetNodeWorldMatrix((Pawn)parent, out worldMatrix, out renderFacing);
        }

        public void SetTrackUpdatesPortrait(int track, bool enabled)
        {
            if (track < 0) return;

            portraitDirtyTracks ??= [0];
            if (enabled)
            {
                portraitDirtyTracks.Add(track);
            }
            else
            {
                portraitDirtyTracks.Remove(track);
            }
        }

        public bool TrackUpdatesPortrait(int track)
        {
            if (track < 0) return false;

            return portraitDirtyTracks == null ? track == 0 : portraitDirtyTracks.Contains(track);
        }

        public void MarkPortraitDirty()
        {
            // 地图只在实际绘制时重建变化的网格；切动画不必重建整棵原版树。
            if (parent is Pawn pawn)
            {
                PortraitsCache.SetDirty(pawn);
            }
        }

        void SyncWorldMotion(SkeletonAnimatorBase targetAnimator, SpineSkeletonDef def, string variantId, Pawn pawn)
        {
            if (targetAnimator == null || def?.meshRender == null || pawn == null) return;

            Vector3 drawPos = pawn.DrawPos;
            Rot4 facing = pawn.Rotation;
            Vector2 drawSize = def.ResolveEffectiveDrawSize(variantId, facing, drawScaleOverride);
            bool flipX = SkeletonHostUtil.GetEffectiveFlipX(def.ResolveFlipMode(variantId), facing, state.activeFlipX, state.lastHorizontalWest);
            Vector2 signedScale = new(drawSize.x * (flipX ? -1f : 1f), drawSize.y);
            float rotationDeg = def.meshRender.ignoreBodyRotation || pawn.Drawer?.renderer == null
                ? 0f
                : pawn.Drawer.renderer.BodyAngle(PawnRenderFlags.None);
            targetAnimator.NotifyWorldTransform(new Vector2(drawPos.x, drawPos.z), rotationDeg, signedScale);
        }

        bool TryGetNodeWorldMatrix(Pawn pawn, out Matrix4x4 nodeMatrix, out Rot4 resolvedFacing)
        {
            resolvedFacing = pawn != null ? pawn.Rotation : Rot4.South;
            PawnRenderer renderer = pawn.Drawer?.renderer;
            PawnRenderTree renderTree = renderer?.renderTree;
            if (renderTree == null)
            {
                nodeMatrix = Matrix4x4.identity;
                return false;
            }

            PawnPosture posture = pawn.GetPosture();
            Rot4 baseFacing = posture == PawnPosture.Standing || pawn.Crawling
                ? pawn.Rotation
                : renderer.LayingFacing();
            ResolveEffectiveDrawFacing(pawn, baseFacing, false, out Rot4 expectedFacing, out bool flipHead);
            resolvedFacing = expectedFacing;
            if (hasLastMapMatrix &&
                lastMapFrame == Time.frameCount &&
                lastMapFacing == expectedFacing &&
                lastMapFlipHead == flipHead &&
                lastMapPosture == posture &&
                Vector3.SqrMagnitude(pawn.DrawPos - lastMapDrawPos) < 0.000001f)
            {
                nodeMatrix = lastMapMatrix;
                return true;
            }

            if (renderNode == null || !renderTree.Resolved)
            {
                renderTree.EnsureInitialized(PawnRenderFlags.Clothes | PawnRenderFlags.Headgear);
            }

            if (renderNode == null || !ReferenceEquals(renderNode.tree, renderTree))
            {
                nodeMatrix = Matrix4x4.identity;
                return false;
            }

            float bodyAngle = posture == PawnPosture.Standing
                ? 0f
                : renderer.BodyAngle(PawnRenderFlags.Clothes | PawnRenderFlags.Headgear);
            Vector3 bodyPos = ResolveBodyPos(pawn, renderer, pawn.DrawPos, posture);
            Vector3 lifeStageOffset = pawn.ageTracker?.CurLifeStage?.bodyDrawOffset ?? Vector3.zero;
            PawnDrawParms parms = new()
            {
                pawn = pawn,
                matrix = Matrix4x4.TRS(bodyPos + lifeStageOffset, Quaternion.AngleAxis(bodyAngle, Vector3.up), Vector3.one),
                facing = expectedFacing,
                rotDrawMode = renderer.CurRotDrawMode,
                posture = posture,
                flags = PawnRenderFlags.Clothes | PawnRenderFlags.Headgear,
                tint = Color.white,
                bed = pawn.CurrentBed(),
                carriedThing = pawn.carryTracker?.CarriedThing,
                dead = pawn.Dead,
                crawling = pawn.Crawling,
                swimming = pawn.Swimming,
                flipHead = flipHead
            };
            return renderTree.TryGetMatrix(renderNode, parms, out nodeMatrix);
        }

        static Vector3 ResolveBodyPos(Pawn pawn, PawnRenderer renderer, Vector3 drawLoc, PawnPosture posture)
        {
            if (posture == PawnPosture.Standing) return drawLoc;

            Building_Bed bed = pawn.CurrentBed();
            if (bed != null && pawn.RaceProps.Humanlike)
            {
                AltitudeLayer altLayer = (AltitudeLayer)Mathf.Max((int)bed.def.altitudeLayer, 20);
                Vector3 bedCenter = pawn.Position.ToVector3ShiftedWithAltitude(altLayer);
                Rot4 rot = bed.Rotation;
                rot.AsInt += 2;
                float bedOffset = pawn.story?.bodyType?.bedOffset ?? 0f;
                float headOffset = renderer.BaseHeadOffsetAt(Rot4.South).z + bedOffset + bed.def.building.bed_pawnDrawOffset;
                return bedCenter - rot.FacingCell.ToVector3() * headOffset;
            }

            Vector3 result = drawLoc;
            if (pawn.ParentHolder is IThingHolderWithDrawnPawn holder)
            {
                result.y = holder.HeldPawnDrawPos_Y;
            }
            else if (pawn.ParentHolder?.ParentHolder is IThingHolderWithDrawnPawn outerHolder)
            {
                result.y = outerHolder.HeldPawnDrawPos_Y;
            }
            else if (!pawn.Dead && pawn.CarriedBy == null && pawn.ParentHolder.Isnt<PawnFlyer>())
            {
                result.y = AltitudeLayer.LayingPawn.AltitudeFor();
            }

            return result;
        }

        internal override bool TryCreateCandidate(SpineSkeletonDef def, string variantId, out SkeletonHostRecord record)
        {
            return EvoRuntime.Hosts.TryCreatePawnCandidate((Pawn)parent, this, def, variantId, out record);
        }

        internal override void CommitRecord(SkeletonHostRecord record)
        {
            Pawn pawn = (Pawn)parent;
            EvoRuntime.Hosts.CommitPawnRecord(pawn, Channel, record);
            if (pawn.Spawned)
            {
                EvoRuntime.Hosts.Register(pawn, this);
            }
            else
            {
                EvoRuntime.Hosts.RegisterSceneResettable(this);
            }
        }

        internal override void PrepareVariantAnimator(SkeletonAnimatorBase nextAnimator, SpineSkeletonDef def, string variantId)
        {
            Pawn pawn = (Pawn)parent;
            Rot4 facing = pawn.Rotation;
            SkeletonHostUtil.UpdateHorizontalFacing(def.ResolveFlipMode(variantId), facing, ref state.lastHorizontalWest);
            nextAnimator.NotifyFacingChanged(SkeletonHostUtil.ToSkeletonFacing(facing));
            state.FilterAndApplyStateForVariant(nextAnimator, def, variantId);
            SkeletonHostUtil.ApplyApparelSkins(pawn, def, variantId, nextAnimator, tmpApparelSkins ??= []);
            if (def.physics != null && def.physics.worldMotion && pawn.Spawned)
            {
                lastMotionMap = pawn.Map;
                SyncWorldMotion(nextAnimator, def, variantId, pawn);
            }
        }

        internal override void DisposePreviousAnimator(SkeletonAnimatorBase previousAnimator)
        {
            PawnDrawCommitScope.DeferDispose(parent as Pawn, previousAnimator);
        }

        protected override void OnVariantChanged(bool animatorSwapped)
        {
            if (animatorSwapped)
            {
                hasLastMapMatrix = false;

                if (renderNode != null)
                {
                    renderNode.PreparedAnimator = null;
                    renderNode.PreparedMeshes = null;
                    renderNode.PreparedMeshRevision = -1;
                    renderNode.PreparedEffect = SkeletonRenderEffect.None;
                }
            }

            Pawn pawn = (Pawn)parent;
            // 同帧脏化渲染树，避免变体修改 drawSize / drawOffset / flipMode 后出现单帧错位。
            PawnDrawCommitScope.RequestPawnRenderTreeDirty(pawn);
            RequestGraphicsRefresh(pawn);
        }

        internal override void BindCreatedRecord(SkeletonHostRecord targetModel, SpineSkeletonDef def, string variantId, int expectedCommitSerial)
        {
            Pawn pawn = (Pawn)parent;
            Rot4 initialFacing = pawn.Rotation;
            HorizontalFlipMode mode = def.ResolveFlipMode(variantId);
            SkeletonHostUtil.UpdateHorizontalFacing(mode, initialFacing, ref state.lastHorizontalWest);
            targetModel.Animator.NotifyFacingChanged(SkeletonHostUtil.ToSkeletonFacing(initialFacing));
            state.ApplySavedState(targetModel.Animator, def, out bool restoredFromSave);
            SkeletonHostUtil.ApplyApparelSkins(pawn, def, variantId, targetModel.Animator, tmpApparelSkins ??= []);
            if (def.physics != null && def.physics.worldMotion && pawn.Spawned)
            {
                lastMotionMap = pawn.Map;
                SyncWorldMotion(targetModel.Animator, def, variantId, pawn);
            }

            PostSkeletonSetup(targetModel.Animator, def, variantId, restoredFromSave);
            if (IsStaleCommit(expectedCommitSerial, targetModel)) return;

            targetModel.Animator.AnimationCompleted += Notify_AnimationCompleted;
            targetModel.Animator.AnimationEvent += Notify_AnimationEvent;
            targetModel.Animator.AnimationEventData += Notify_AnimationEventData;
            BehaviorRunner candidateRunner = BehaviorRunner.TryCreate(
                new BehaviorContext(this, def, variantId, SkeletonHostKind.MapPawn, pawn, pawn, Channel, restoredFromSave, initialFacing),
                def.behaviors);
            if (IsStaleCommit(expectedCommitSerial, targetModel)) return;

            behaviorRunner = candidateRunner;
            candidateRunner?.Attach();
            if (!IsStaleCommit(expectedCommitSerial, targetModel))
            {
                targetModel.ActivateHandle();
            }
        }

        void RequestGraphicsRefresh(Pawn pawn)
        {
            if (pawn == null || isDestroyed) return;

            PawnDrawCommitScope.RequestPawnGraphicsRefresh(pawn);
            PortraitsCache.SetDirty(pawn);
        }

        internal override bool IsPrimaryOwnerForChannel()
        {
            if (parent is not Pawn pawn) return true;

            CompSkeletonPawn primary = SkeletonSaveContainer.FindOwner<CompSkeletonPawn>(pawn, Channel);
            return primary == null || ReferenceEquals(primary, this);
        }

        protected override void OnTrackChanged(int track)
        {
            if (TrackUpdatesPortrait(track))
            {
                MarkPortraitDirty();
            }
        }

        protected override void OnAppearanceChanged()
        {
            MarkPortraitDirty();
        }

        protected override void OnFlipChanged()
        {
            hasLastMapMatrix = false;
            MarkPortraitDirty();
        }

        protected override void OnDrawOverrideChanged()
        {
            RefreshHostGraphics();
        }

        protected override void RefreshHostGraphics()
        {
            if (parent is Pawn pawn) RequestGraphicsRefresh(pawn);
        }

        internal override void ResetHostDrawState()
        {
            portraitDirtyTracks = null;
        }

        internal override bool HasValidHost => parent is Pawn;

        internal override void ReleaseInstance(bool unregister)
        {
            bool hadRenderNode = renderNode != null;
            BehaviorRunner runner = behaviorRunner;
            SkeletonHostRecord currentModel = hostRecord;
            behaviorRunner = null;
            hostRecord = null;
            renderNode = null;
            lastMotionMap = null;
            hasLastMapMatrix = false;

            DetachBehaviorsAndEvents(runner, currentModel);

            if (currentModel != null)
            {
                if (parent is Pawn pawn)
                {
                    if (unregister)
                    {
                        EvoRuntime.Hosts.Unregister(pawn, this);
                    }
                    EvoRuntime.Hosts.ReleasePawnRecord(pawn, Channel, currentModel);
                }
                else
                {
                    currentModel.Dispose();
                }
            }
            else if (unregister && parent is Pawn pawn)
            {
                EvoRuntime.Hosts.Unregister(pawn, this);
            }

            if ((hadRenderNode || currentModel != null) && parent is Pawn owner && !isDestroyed && !owner.Destroyed)
            {
                PawnDrawCommitScope.RequestPawnRenderTreeDirty(owner);
            }
        }
    }
}
