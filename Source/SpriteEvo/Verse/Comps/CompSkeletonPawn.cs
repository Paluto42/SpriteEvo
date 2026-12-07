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
        Map registeredTickMap;

        bool hasLastMapMatrix;
        int lastMapFrame;
        Vector3 lastMapDrawPos;
        Rot4 lastMapFacing;
        Rot4 lastMapResolvedFacing;
        bool lastMapFlipHead;
        PawnPosture lastMapPosture;
        Matrix4x4 lastMapMatrix;

        public CompProperties_SkeletonPawn Props => (CompProperties_SkeletonPawn)props;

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

        void SyncMapTickRegistration(Pawn pawn)
        {
            Map targetMap = pawn != null && pawn.Spawned && !IsDestroyed && ActiveSkeletonDef != null ? pawn.Map : null;
            if (ReferenceEquals(registeredTickMap, targetMap)) return;

            if (registeredTickMap != null)
            {
                EvoRuntime.Hosts.UnregisterMapPawn(registeredTickMap, this);
                registeredTickMap = null;
            }

            if (targetMap != null)
            {
                EvoRuntime.Hosts.RegisterMapPawn(targetMap, this);
                registeredTickMap = targetMap;
            }
        }

        public override void PostSpawnSetup(bool respawningAfterLoad)
        {
            base.PostSpawnSetup(respawningAfterLoad);
            initFailed = false;
            if (parent is Pawn pawn && !string.IsNullOrEmpty(Channel) && !IsDestroyed)
            {
                // 空通道在动态分配骨骼前不注册到地图宿主表，确保无骨骼角色不进入任何每帧补丁路径。
                SpineSkeletonDef def = ActiveSkeletonDef;
                if (def == null) return;

                string variantId = EnsureVariantSelected(def);
                EvoRuntime.Hosts.Register(pawn, this);
                SyncMapTickRegistration(pawn);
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
                SyncMapTickRegistration(pawn);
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

            PawnRenderNodeProperties_Skeleton nodeProperties = new();
            nodeProperties.CopyFromTemplate(pawnRender);
            nodeProperties.nodeClass = pawnRender.nodeClass ?? typeof(PawnRenderNode_Skeleton);
            nodeProperties.workerClass = resolvedWorker;
            nodeProperties.drawSize = drawScaleOverride ?? def.ResolveDrawSize(variantId);
            nodeProperties.drawOffset = drawOffsetOverride ?? def.ResolveDrawOffset(variantId);
            nodeProperties.facingDraw = def.ResolveFacingDraw(variantId);
            nodeProperties.flipMode = def.ResolveFlipMode(variantId);
            nodeProperties.ignoreBodyRotation = render.ignoreBodyRotation;
            nodeProperties.rotateIndependently = render.ignoreBodyRotation;
            nodeProperties.hasDrawScaleOverride = drawScaleOverride.HasValue;
            nodeProperties.hasDrawOffsetOverride = drawOffsetOverride.HasValue;
            nodeProperties.debugLabel = $"SpriteEvo:{def.defName}:{Channel}";
            return nodeProperties;
        }

        public override void Notify_PassedToWorld()
        {
            using (SkeletonCommitGuard.Enter(ref commitSerial, ref isReleasing))
            {
                if (Animator != null)
                {
                    state.SaveFromAnimator(Animator);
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

        internal void RecordMapMatrix(Matrix4x4 matrix, Vector3 drawPos, Rot4 facing, Rot4 resolvedFacing, bool flipHead, PawnPosture posture)
        {
            lastMapMatrix = matrix;
            lastMapDrawPos = drawPos;
            lastMapFacing = facing;
            lastMapResolvedFacing = resolvedFacing;
            lastMapFlipHead = flipHead;
            lastMapPosture = posture;
            lastMapFrame = Time.frameCount;
            hasLastMapMatrix = true;
        }

        /// <summary>立即按宿主当前朝向与卧床姿势同步动画器面与行为朝向，供 Tick 内先于视觉推进发生的即时骨骼查询使用。</summary>
        public Rot4 SyncFacingNow()
        {
            if (!UnityData.IsInMainThread || IsDestroyed || parent is not Pawn { Spawned: true } pawn)
            {
                return parent != null ? parent.Rotation : Rot4.South;
            }

            SkeletonAnimatorBase currentAnimator = EnsureAnimator();
            if (currentAnimator == null || currentAnimator.IsDisposed) return pawn.Rotation;

            SpineSkeletonDef def = ActiveSkeletonDef;
            HorizontalFlipMode mode = def != null
                ? def.ResolveFlipMode(state.activeVariantId)
                : HorizontalFlipMode.None;
            PawnPosture posture = pawn.GetPosture();
            if (posture == PawnPosture.Standing || pawn.Crawling)
            {
                SkeletonHostUtil.UpdateHorizontalFacing(mode, pawn.Rotation, ref state.lastHorizontalWest);
            }

            Rot4 resolvedFacing = ResolveTickFacing(pawn, def, posture);
            int serial = commitSerial;
            currentAnimator.NotifyFacingChanged(SkeletonHostUtil.ToSkeletonFacing(resolvedFacing));
            if (serial == commitSerial && !currentAnimator.IsDisposed)
            {
                behaviorRunner?.NotifyFacingChanged(resolvedFacing);
            }
            return resolvedFacing;
        }

        internal void ProcessMapLogicalTicks(int ticksPassed)
        {
            if (ticksPassed <= 0 || IsDestroyed || isReleasing || parent is not Pawn { Spawned: true, Suspended: false, Dead: false } pawn) return;

            SkeletonAnimatorBase currentAnimator = EnsureAnimator();
            BehaviorRunner runner = behaviorRunner;
            int serial = commitSerial;
            if (currentAnimator == null || currentAnimator.IsDisposed) return;

            SpineSkeletonDef def = ActiveSkeletonDef;
            HorizontalFlipMode mode = def != null
                ? def.ResolveFlipMode(state.activeVariantId)
                : HorizontalFlipMode.None;
            PawnPosture posture = pawn.GetPosture();
            if (posture == PawnPosture.Standing || pawn.Crawling)
            {
                SkeletonHostUtil.UpdateHorizontalFacing(mode, pawn.Rotation, ref state.lastHorizontalWest);
            }
            Rot4 resolvedFacing = ResolveTickFacing(pawn, def, posture);
            currentAnimator.NotifyFacingChanged(SkeletonHostUtil.ToSkeletonFacing(resolvedFacing));
            if (serial != commitSerial || currentAnimator.IsDisposed) return;

            if (def?.physics != null && def.physics.worldMotion)
            {
                if (!ReferenceEquals(lastMotionMap, pawn.Map))
                {
                    currentAnimator.ResetWorldMotion();
                    lastMotionMap = pawn.Map;
                }
                SyncWorldMotion(currentAnimator, def, state.activeVariantId, pawn, posture, resolvedFacing, state.lastHorizontalWest);
            }

            runner?.NotifyFacingChanged(resolvedFacing);

            float deltaSeconds = Mathf.Clamp(ticksPassed / 60f, 0f, 0.25f);
            if (serial != commitSerial || currentAnimator.IsDisposed) return;

            // 先由行为管线更新状态/切变体/调倍速，再推进当前动画器，消除起步与停步慢一拍。
            runner?.Tick(deltaSeconds);
            if (IsDestroyed || isReleasing || !ReferenceEquals(behaviorRunner, runner)) return;

            SkeletonAnimatorBase activeAnimator = hostRecord?.Animator;
            if (activeAnimator == null || activeAnimator.IsDisposed) return;
            activeAnimator.Advance(deltaSeconds);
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

        static PawnDrawParms BuildTickDrawParms(Pawn pawn, PawnPosture posture, Building_Bed bed, Rot4 baseFacing)
        {
            ResolveEffectiveDrawFacing(pawn, baseFacing, false, out Rot4 effectiveFacing, out bool flipHead);
            return new PawnDrawParms
            {
                pawn = pawn,
                facing = effectiveFacing,
                posture = posture,
                bed = bed,
                dead = pawn.Dead,
                crawling = pawn.Crawling,
                swimming = pawn.Swimming,
                flipHead = flipHead
            };
        }

        Rot4 ResolveTickFacing(Pawn pawn, SpineSkeletonDef def, PawnPosture posture)
        {
            if (posture == PawnPosture.Standing || pawn.Crawling)
            {
                ResolveEffectiveDrawFacing(pawn, pawn.Rotation, false, out Rot4 effectiveFacing, out _);
                return effectiveFacing;
            }

            PawnRenderer renderer = pawn.Drawer?.renderer;
            Rot4 baseFacing = renderer != null ? renderer.LayingFacing() : pawn.Rotation;
            Building_Bed bed = posture.InBed() ? pawn.CurrentBed() : null;
            if (renderNode != null && renderNode.Worker is PawnRenderNodeWorker_Skeleton worker)
            {
                PawnDrawParms parms = BuildTickDrawParms(pawn, posture, bed, baseFacing);
                return worker.ResolveDrawFacing(renderNode, parms);
            }
            if (bed != null && def?.pawnRender != null)
            {
                BedDrawTransform bedOverride = def.pawnRender.bedDraw?.Resolve(bed.Rotation);
                if (bedOverride?.facing is { IsValid: true } overrideFacing) return overrideFacing;
                if (def.pawnRender.bedFacing is { IsValid: true } bedFacing) return bedFacing;
            }
            return baseFacing;
        }

        internal override bool ResolveAnchorFlipX()
        {
            if (parent is not Pawn pawn) return base.ResolveAnchorFlipX();

            SpineSkeletonDef def = ActiveSkeletonDef;
            PawnPosture posture = pawn.GetPosture();
            Building_Bed bed = posture.InBed() ? pawn.CurrentBed() : null;
            PawnRenderer renderer = pawn.Drawer?.renderer;
            Rot4 baseFacing = posture == PawnPosture.Standing || pawn.Crawling
                ? pawn.Rotation
                : (renderer != null ? renderer.LayingFacing() : pawn.Rotation);
            if (renderNode != null && renderNode.Worker is PawnRenderNodeWorker_Skeleton worker)
            {
                PawnDrawParms parms = BuildTickDrawParms(pawn, posture, bed, baseFacing);
                Rot4 drawFacing = worker.ResolveDrawFacing(renderNode, parms);
                return worker.ResolveFlipXForAnchor(renderNode, parms, drawFacing);
            }

            Rot4 resolvedFacing = ResolveTickFacing(pawn, def, posture);
            ResolveEffectiveDrawFacing(pawn, baseFacing, false, out _, out bool flipHead);
            return ResolveFallbackFlipX(def, state.activeVariantId, bed, resolvedFacing, flipHead, state.lastHorizontalWest);
        }

        bool ResolveFallbackFlipX(
            SpineSkeletonDef def,
            string variantId,
            Building_Bed bed,
            Rot4 facing,
            bool flipHead,
            bool lastHorizontalWest)
        {
            PawnRenderProperties pawnRender = def?.pawnRender;
            BedDrawTransform bedOverride = bed != null ? pawnRender?.bedDraw?.Resolve(bed.Rotation) : null;
            bool flipX;
            if (bed != null && (bedOverride?.flipX ?? pawnRender?.bedFlipX) is bool forcedBedFlip)
            {
                flipX = forcedBedFlip;
            }
            else
            {
                bool hasFixedBedFacing = bed != null && (bedOverride?.facing is { IsValid: true } || pawnRender?.bedFacing is { IsValid: true });
                HorizontalFlipMode mode = def != null ? def.ResolveFlipMode(variantId) : HorizontalFlipMode.None;
                flipX = SkeletonHostUtil.GetEffectiveFlipX(mode, facing, FlipX, !hasFixedBedFacing && lastHorizontalWest);
            }
            if (flipHead && pawnRender?.parentTagDef == PawnRenderNodeTagDefOf.Head)
            {
                flipX = !flipX;
            }
            return flipX;
        }

        void SyncWorldMotion(
            SkeletonAnimatorBase targetAnimator,
            SpineSkeletonDef def,
            string variantId,
            Pawn pawn,
            PawnPosture posture,
            Rot4 facing,
            bool lastHorizontalWest)
        {
            if (targetAnimator == null || def?.meshRender == null || pawn == null) return;

            Vector3 drawPos = pawn.DrawPos;
            Building_Bed bed = posture.InBed() ? pawn.CurrentBed() : null;
            Vector2 drawSize = def.ResolveEffectiveDrawSize(variantId, facing, drawScaleOverride);
            bool flipX;
            bool ignoreRotation;
            float drawAngle;
            if (renderNode != null && renderNode.Worker is PawnRenderNodeWorker_Skeleton worker)
            {
                PawnRenderer renderer = pawn.Drawer?.renderer;
                Rot4 baseFacing = posture == PawnPosture.Standing || pawn.Crawling
                    ? pawn.Rotation
                    : (renderer != null ? renderer.LayingFacing() : pawn.Rotation);
                PawnDrawParms parms = BuildTickDrawParms(pawn, posture, bed, baseFacing);
                worker.ResolveWorldMotionTransform(renderNode, parms, facing, out flipX, out ignoreRotation, out drawAngle);
            }
            else
            {
                PawnRenderProperties pawnRender = def.pawnRender;
                BedDrawTransform bedOverride = bed != null ? pawnRender?.bedDraw?.Resolve(bed.Rotation) : null;
                PawnRenderer renderer = pawn.Drawer?.renderer;
                Rot4 baseFacing = posture == PawnPosture.Standing || pawn.Crawling
                    ? pawn.Rotation
                    : (renderer != null ? renderer.LayingFacing() : pawn.Rotation);
                ResolveEffectiveDrawFacing(pawn, baseFacing, false, out _, out bool flipHead);
                flipX = ResolveFallbackFlipX(def, variantId, bed, facing, flipHead, lastHorizontalWest);
                ignoreRotation = bed != null && (bedOverride?.ignoreRotation ?? pawnRender?.ignoreBedRotation) is bool forcedIgnoreBed
                    ? forcedIgnoreBed
                    : def.meshRender.ignoreBodyRotation;
                drawAngle = bed != null ? (bedOverride?.angle ?? pawnRender?.bedAngle ?? 0f) : 0f;
            }
            Vector2 signedScale = new(drawSize.x * (flipX ? -1f : 1f), drawSize.y);
            float rotationDeg = ignoreRotation || pawn.Drawer?.renderer == null
                ? drawAngle
                : pawn.Drawer.renderer.BodyAngle(PawnRenderFlags.None) + drawAngle;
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
                resolvedFacing = lastMapResolvedFacing;
                nodeMatrix = lastMapMatrix;
                return true;
            }

            PawnRenderFlags flags = renderer.DefaultRenderFlagsNow | PawnRenderFlags.Clothes | PawnRenderFlags.Headgear;
            if (pawn.Swimming)
            {
                flags &= ~(PawnRenderFlags.Headgear | PawnRenderFlags.Clothes | PawnRenderFlags.NeverAimWeapon);
                flags |= PawnRenderFlags.NoBody;
            }

            if (renderNode == null || !renderTree.Resolved)
            {
                renderTree.EnsureInitialized(flags);
            }

            if (renderNode == null || !ReferenceEquals(renderNode.tree, renderTree))
            {
                nodeMatrix = Matrix4x4.identity;
                return false;
            }

            Vector3 bodyPos = renderer.GetBodyPos(pawn.DrawPos, posture, out _);
            float bodyAngle = posture == PawnPosture.Standing ? 0f : renderer.BodyAngle(flags);
            PawnDrawParms parms = renderer.GetDrawParms(bodyPos, bodyAngle, expectedFacing, renderer.CurRotDrawMode, flags);
            parms.flipHead = flipHead;
            if (renderNode.Worker is PawnRenderNodeWorker_Skeleton worker)
            {
                resolvedFacing = worker.ResolveDrawFacing(renderNode, parms);
            }
            return renderTree.TryGetMatrix(renderNode, parms, out nodeMatrix);
        }

        internal override bool TryCreateCandidate(SpineSkeletonDef def, string variantId, out SkeletonHostRecord record)
        {
            return EvoRuntime.Hosts.TryCreatePawnCandidate((Pawn)parent, this, def, variantId, out record);
        }

        internal override bool CommitRecord(SkeletonHostRecord record)
        {
            Pawn pawn = (Pawn)parent;
            if (!EvoRuntime.Hosts.CommitPawnRecord(pawn, Channel, this, record)) return false;
            if (pawn.Spawned)
            {
                EvoRuntime.Hosts.Register(pawn, this);
            }
            return true;
        }

        internal override void PrepareVariantAnimator(SkeletonAnimatorBase previousAnimator, SkeletonAnimatorBase nextAnimator, SpineSkeletonDef def, string variantId, SkeletonCompState.VariantAppearance prepared)
        {
            Pawn pawn = (Pawn)parent;
            PawnPosture posture = pawn.GetPosture();
            if (posture == PawnPosture.Standing || pawn.Crawling)
            {
                SkeletonHostUtil.UpdateHorizontalFacing(def.ResolveFlipMode(variantId), pawn.Rotation, ref prepared.lastHorizontalWest);
            }
            Rot4 facing = ResolveTickFacing(pawn, def, posture);
            nextAnimator.NotifyFacingChanged(SkeletonHostUtil.ToSkeletonFacing(facing));
            state.FilterAndApplyStateForVariant(previousAnimator, nextAnimator, prepared);
            SkeletonHostUtil.ApplyApparelSkins(pawn, def, variantId, nextAnimator, tmpApparelSkins ??= []);
            if (def.physics != null && def.physics.worldMotion && pawn.Spawned)
            {
                SyncWorldMotion(nextAnimator, def, variantId, pawn, posture, facing, prepared.lastHorizontalWest);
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
            PawnPosture posture = pawn.GetPosture();
            HorizontalFlipMode mode = def.ResolveFlipMode(variantId);
            if (posture == PawnPosture.Standing || pawn.Crawling)
            {
                SkeletonHostUtil.UpdateHorizontalFacing(mode, pawn.Rotation, ref state.lastHorizontalWest);
            }
            Rot4 initialFacing = ResolveTickFacing(pawn, def, posture);
            targetModel.Animator.NotifyFacingChanged(SkeletonHostUtil.ToSkeletonFacing(initialFacing));
            state.ApplySavedState(targetModel.Animator, def, out bool restoredFromSave);
            SkeletonHostUtil.ApplyApparelSkins(pawn, def, variantId, targetModel.Animator, tmpApparelSkins ??= []);
            if (def.physics != null && def.physics.worldMotion && pawn.Spawned)
            {
                lastMotionMap = pawn.Map;
                SyncWorldMotion(targetModel.Animator, def, variantId, pawn, posture, initialFacing, state.lastHorizontalWest);
            }
            SyncMapTickRegistration(pawn);

            FinalizeCreatedRecord(targetModel, def, variantId, expectedCommitSerial, restoredFromSave, SkeletonHostKind.MapPawn, pawn, initialFacing);
        }

        void RequestGraphicsRefresh(Pawn pawn)
        {
            if (pawn == null || IsDestroyed) return;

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

        internal override void OnLiveDefRenderRefresh()
        {
            hasLastMapMatrix = false;
            if (renderNode != null)
            {
                renderNode.PreparedAnimator = null;
                renderNode.PreparedMeshes = null;
                renderNode.PreparedMeshRevision = -1;
                renderNode.PreparedEffect = SkeletonRenderEffect.None;
            }
            if (parent is Pawn pawn)
            {
                PawnDrawCommitScope.RequestPawnRenderTreeDirty(pawn);
                RequestGraphicsRefresh(pawn);
            }
        }

        internal override void ResetHostDrawState()
        {
            portraitDirtyTracks = null;
        }

        internal override bool HasValidHost => parent is Pawn { Dead: false, Destroyed: false };

        internal override void ReleaseInstance(bool unregister)
        {
            if (unregister) ClearAimTargetsOnRelease();
            bool hadRenderNode = renderNode != null;
            BehaviorRunner runner = behaviorRunner;
            SkeletonHostRecord currentModel = hostRecord;
            behaviorRunner = null;
            hostRecord = null;
            renderNode = null;
            lastMotionMap = null;
            hasLastMapMatrix = false;

            if (unregister && registeredTickMap != null)
            {
                EvoRuntime.Hosts.UnregisterMapPawn(registeredTickMap, this);
                registeredTickMap = null;
            }

            try
            {
                DetachBehaviorsAndEvents(runner, currentModel);
            }
            finally
            {
                Pawn pawn = currentModel != null ? currentModel.Handle.Pawn : parent as Pawn;
                try
                {
                    if (unregister && pawn != null) EvoRuntime.Hosts.Unregister(pawn, this);
                }
                finally
                {
                    if (currentModel != null) EvoRuntime.Hosts.ReleasePawnRecord(pawn, currentModel.Handle.Channel, currentModel);
                }
            }

            if ((hadRenderNode || currentModel != null) && parent is Pawn owner && !IsDestroyed)
            {
                PawnDrawCommitScope.RequestPawnRenderTreeDirty(owner);
            }
        }
    }
}
