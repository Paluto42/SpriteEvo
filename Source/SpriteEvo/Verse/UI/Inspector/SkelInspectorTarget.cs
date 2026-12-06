using RimWorld;
using SpriteEvo.Assets;
using SpriteEvo.Behaviors;
using SpriteEvo.Runtime;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using Verse;

namespace SpriteEvo.UI
{
    internal enum SkelInspectorSourceMode : byte
    {
        Active = 0,
        Defs = 1
    }

    internal sealed class SkelInspectorTarget
    {
        readonly List<int> tempTrackIndices = [];
        readonly List<SkeletonAnimationInfo> tempAnimations = [];
        SkeletonAnimatorBase previewAnimator;

        public SkelInspectorSourceMode SourceMode { get; private set; } = SkelInspectorSourceMode.Active;

        public SkeletonHandle Handle { get; private set; }
        public CompSkeletonPawn PawnComp { get; private set; }
        public CompSkeletonDirect DirectComp { get; private set; }
        public Mote_Skeleton Mote { get; private set; }
        public SkeletonGraphic Graphic { get; private set; }

        public SkeletonDefBase PreviewDef { get; private set; }
        public string PreviewVariantId { get; private set; }
        public SpineAssetDef StandaloneAssetDef { get; private set; }

        public bool IsDefPreview => SourceMode == SkelInspectorSourceMode.Defs;

        public bool IsValid
        {
            get
            {
                if (SourceMode == SkelInspectorSourceMode.Defs)
                {
                    return (PreviewDef != null || StandaloneAssetDef != null) &&
                        previewAnimator != null &&
                        !previewAnimator.IsDisposed;
                }
                if (Handle != null) return Handle.IsActive && Animator != null && !Animator.IsDisposed;
                if (PawnComp != null) return !PawnComp.IsDestroyed && PawnComp.parent != null && !PawnComp.parent.Destroyed;
                if (DirectComp != null) return DirectComp.parent != null && !DirectComp.parent.Destroyed;
                return false;
            }
        }

        public SkeletonAnimatorBase Animator
        {
            get
            {
                if (SourceMode == SkelInspectorSourceMode.Defs) return previewAnimator;
                if (PawnComp != null) return PawnComp.Animator;
                if (DirectComp != null) return DirectComp.Animator;
                if (Mote != null) return Mote.Animator;
                if (Graphic != null) return Graphic.Animator;
                return null;
            }
        }

        public ISkeletonController Controller
        {
            get
            {
                if (SourceMode == SkelInspectorSourceMode.Defs) return previewAnimator != null && !previewAnimator.IsDisposed ? previewAnimator : null;
                if (Handle != null && Handle.IsActive) return Handle.Controller;
                if (PawnComp != null && PawnComp.Animator != null) return PawnComp;
                if (DirectComp != null && DirectComp.Animator != null) return DirectComp;
                return null;
            }
        }

        public SkeletonDefBase Def
        {
            get
            {
                if (SourceMode == SkelInspectorSourceMode.Defs) return PreviewDef;
                if (PawnComp != null) return PawnComp.ActiveSkeletonDef;
                if (DirectComp != null) return DirectComp.ActiveSkeletonDef;
                if (Mote != null) return Mote.EffectDef;
                if (Graphic != null) return Graphic.Def;
                return Handle?.Def;
            }
        }

        public SpineAssetDef ActiveAssetDef
        {
            get
            {
                if (StandaloneAssetDef != null) return StandaloneAssetDef;

                SkeletonDefBase def = Def;
                if (def == null) return null;

                SkeletonAnimatorBase animator = Animator;
                Rot4 facing = animator != null ? new Rot4((int)animator.CurrentFacing) : Rot4.South;
                return def.ResolveAssetForFacing(facing, VariantId) ?? def.asset;
            }
        }

        public Pawn Pawn
        {
            get
            {
                if (SourceMode == SkelInspectorSourceMode.Defs) return null;
                if (PawnComp != null) return PawnComp.parent as Pawn;
                if (Graphic != null) return Graphic.BoundPawn;
                return Handle?.Pawn;
            }
        }

        public Thing Thing
        {
            get
            {
                if (SourceMode == SkelInspectorSourceMode.Defs) return null;
                if (PawnComp != null) return PawnComp.parent;
                if (DirectComp != null) return DirectComp.parent;
                if (Mote != null) return Mote;
                return Handle?.Thing;
            }
        }

        public string Channel
        {
            get
            {
                if (SourceMode == SkelInspectorSourceMode.Defs) return Def is SpineSkeletonDef skelDef ? skelDef.channel : null;
                if (PawnComp != null) return PawnComp.Channel;
                if (DirectComp != null) return DirectComp.Channel;
                return Handle?.Channel;
            }
        }

        public string VariantId
        {
            get
            {
                if (SourceMode == SkelInspectorSourceMode.Defs) return PreviewVariantId;
                if (PawnComp != null) return PawnComp.ActiveVariantId;
                if (DirectComp != null) return DirectComp.ActiveVariantId;
                if (Mote != null) return Mote.ActiveVariantId;
                if (Graphic != null) return Graphic.ActiveVariantId;
                return Handle?.VariantId;
            }
        }

        public SkeletonHostKind HostKind
        {
            get
            {
                if (Handle != null) return Handle.HostKind;
                if (PawnComp != null) return SkeletonHostKind.MapPawn;
                if (DirectComp != null) return SkeletonHostKind.MapThing;
                if (Mote != null) return SkeletonHostKind.MapEffect;
                return SkeletonHostKind.Graphic;
            }
        }

        public string HostKindLabel
        {
            get
            {
                if (SourceMode == SkelInspectorSourceMode.Defs)
                {
                    if (StandaloneAssetDef != null) return "Asset";
                    return PreviewDef is SpineEffectDef ? "VFX Def" : "Skel Def";
                }
                return HostKind switch
                {
                    SkeletonHostKind.MapPawn => "Pawn",
                    SkeletonHostKind.MapThing => "Direct",
                    SkeletonHostKind.MapEffect => "Mote",
                    SkeletonHostKind.Graphic => "UI",
                    SkeletonHostKind.ExternalGraphic => "ExtUI",
                    _ => "Host"
                };
            }
        }

        public SpineRuntimeVersion? RuntimeVersion
        {
            get
            {
                SkeletonAnimatorBase animator = Animator;
                if (animator?.Model != null)
                {
                    SkeletonAssetSource assetSource = animator.Model.ResolveAsset(animator.CurrentFacing);
                    if (assetSource != null) return assetSource.RuntimeVersion;
                }
                return ActiveAssetDef?.runtimeVersion;
            }
        }

        public bool DefaultWriteDepth => Def is not SpineEffectDef;

        public string DisplayName
        {
            get
            {
                if (SourceMode == SkelInspectorSourceMode.Defs)
                {
                    if (StandaloneAssetDef != null) return $"[Asset] {StandaloneAssetDef.defName}";
                    if (PreviewDef != null)
                    {
                        string variantSuffix = !string.IsNullOrEmpty(PreviewVariantId) ? $"#{PreviewVariantId}" : string.Empty;
                        return $"[{HostKindLabel}] {PreviewDef.defName}{variantSuffix}";
                    }
                    return "Select Asset or Def...";
                }

                string entityLabel = Thing != null
                    ? Thing.LabelShortCap
                    : (Pawn != null ? Pawn.LabelShortCap : Def?.defName ?? "<None>");
                string channel = Channel;
                string variantId = VariantId;
                string defLabel = Def != null
                    ? (!string.IsNullOrEmpty(variantId) ? $"{Def.defName}#{variantId}" : Def.defName)
                    : "<No Def>";
                if (!string.IsNullOrEmpty(channel))
                {
                    return $"[{HostKindLabel}] {entityLabel} · {channel} · {defLabel}";
                }
                return $"[{HostKindLabel}] {entityLabel} · {defLabel}";
            }
        }

        public bool CanAssignSkeletonDef => SourceMode == SkelInspectorSourceMode.Active && (PawnComp != null || DirectComp != null);

        public bool CanSwitchVariant => Def != null && Def.HasVariants && (SourceMode == SkelInspectorSourceMode.Defs || PawnComp != null || DirectComp != null || Graphic != null);

        public bool CanJumpToMapTarget
        {
            get
            {
                if (SourceMode == SkelInspectorSourceMode.Defs) return false;
                Thing thing = Thing;
                return thing != null && thing.Spawned && !thing.Destroyed && thing.Map != null;
            }
        }

        public void SetSourceMode(SkelInspectorSourceMode mode)
        {
            if (SourceMode == mode) return;

            Clear();
            SourceMode = mode;
        }

        public void SetFromHandle(SkeletonHandle handle)
        {
            Clear();
            SourceMode = SkelInspectorSourceMode.Active;
            if (handle == null || !handle.IsActive) return;

            Handle = handle;
            ISkeletonController raw = handle.RawTarget;
            if (raw is CompSkeletonPawn pawnComp)
            {
                PawnComp = pawnComp;
            }
            else if (raw is CompSkeletonDirect direct)
            {
                DirectComp = direct;
            }
            else if (raw is Mote_Skeleton mote)
            {
                Mote = mote;
            }
            else if (raw is SkeletonGraphic uiView)
            {
                Graphic = uiView;
            }
        }

        public void SetFromPawnComp(CompSkeletonPawn comp)
        {
            Clear();
            SourceMode = SkelInspectorSourceMode.Active;
            if (comp == null || comp.IsDestroyed) return;

            PawnComp = comp;
            if (comp.HostRecord != null && comp.HostRecord.Handle.IsActive)
            {
                Handle = comp.HostRecord.Handle;
            }
        }

        public void SetFromDirectComp(CompSkeletonDirect comp)
        {
            Clear();
            SourceMode = SkelInspectorSourceMode.Active;
            if (comp == null || comp.parent == null || comp.parent.Destroyed) return;

            DirectComp = comp;
            if (comp.HostRecord != null && comp.HostRecord.Handle.IsActive)
            {
                Handle = comp.HostRecord.Handle;
            }
        }

        public bool TrySetPreviewDef(SkeletonDefBase def, string variantId)
        {
            return TrySetPreviewDef(def, variantId, true, false);
        }

        public bool TrySetPreviewDef(SkeletonDefBase def, string variantId, bool autoSelectInitialVariant, bool preservePlayback)
        {
            if (def == null) return false;

            string resolvedVariant = !string.IsNullOrEmpty(variantId)
                ? variantId
                : (autoSelectInitialVariant && def.HasVariants ? def.SelectInitialVariant(null)?.id : null);
            if (!EvoRuntime.Hosts.TryCreateAnimator(def, resolvedVariant, false, out SkeletonAnimatorBase created))
            {
                return false;
            }

            bool migratedTracks = false;
            if (preservePlayback && previewAnimator != null && !previewAnimator.IsDisposed)
            {
                migratedTracks = MigratePreviewPlayback(previewAnimator, created);
            }

            Clear();
            SourceMode = SkelInspectorSourceMode.Defs;
            PreviewDef = def;
            PreviewVariantId = resolvedVariant;
            previewAnimator = created;
            if (!migratedTracks)
            {
                EnsureDefaultPreviewAnimation(created);
            }
            return true;
        }

        public bool TrySetPreviewAsset(SpineAssetDef assetDef)
        {
            return TrySetPreviewAsset(assetDef, false);
        }

        public bool TrySetPreviewAsset(SpineAssetDef assetDef, bool preservePlayback)
        {
            if (assetDef == null) return false;

            SkeletonAssetSource source = assetDef.ToSource();
            SkeletonInstanceOptions instanceOptions = new(
                "default",
                null,
                true,
                1f,
                true,
                false,
                null,
                null,
                false,
                assetDef.defName);
            SkeletonMeshRenderOptions mapOptions = new(null, 0.001f, null, true, 0.25f, null);
            SkeletonGraphicOptions uiOptions = new(Vector2.zero, 0f, GraphicFitMode.AutoBounds, 0.06f, Vector2.one);
            SkeletonModel ephemeralModel = new(
                assetDef.defName,
                source,
                null,
                null,
                null,
                in instanceOptions,
                in mapOptions,
                in uiOptions);

            if (!SkeletonAnimatorBase.TryCreate(ephemeralModel, EvoRuntime.Assets, out SkeletonAnimatorBase created))
            {
                return false;
            }

            bool migratedTracks = false;
            if (preservePlayback && previewAnimator != null && !previewAnimator.IsDisposed)
            {
                migratedTracks = MigratePreviewPlayback(previewAnimator, created);
            }

            Clear();
            SourceMode = SkelInspectorSourceMode.Defs;
            StandaloneAssetDef = assetDef;
            previewAnimator = created;
            if (!migratedTracks)
            {
                EnsureDefaultPreviewAnimation(created);
            }
            return true;
        }

        bool MigratePreviewPlayback(SkeletonAnimatorBase source, SkeletonAnimatorBase destination)
        {
            if (source == null || source.IsDisposed || destination == null || destination.IsDisposed) return false;

            destination.NotifyFacingChanged(source.CurrentFacing);
            if (!string.IsNullOrEmpty(source.CurrentSkin))
            {
                destination.SetSkin(source.CurrentSkin);
            }
            destination.SetTimeScale(source.TimeScale);
            destination.SetColor(source.Color);
            destination.SetFlipX(source.FlipX);

            tempTrackIndices.Clear();
            source.GetActiveTrackIndices(tempTrackIndices);
            List<TrackEntry> entries = [];
            bool restoredAny = false;
            for (int index = 0; index < tempTrackIndices.Count; index++)
            {
                int track = tempTrackIndices[index];
                entries.Clear();
                source.ReadTrack(track, entries);
                if (entries.Count > 0 && destination.RestoreTrack(track, entries, false))
                {
                    restoredAny = true;
                }
            }
            if (restoredAny)
            {
                destination.Advance(0f);
            }
            return restoredAny;
        }

        void EnsureDefaultPreviewAnimation(SkeletonAnimatorBase animator)
        {
            if (animator == null || animator.IsDisposed) return;

            animator.GetActiveTrackIndices(tempTrackIndices);
            if (tempTrackIndices.Count > 0) return;

            animator.GetAnimations(tempAnimations);
            for (int index = 0; index < tempAnimations.Count; index++)
            {
                string clipName = tempAnimations[index].Name;
                if (string.IsNullOrEmpty(clipName)) continue;

                if (animator.SetAnimation(0, clipName, true))
                {
                    animator.Advance(0f);
                    return;
                }
            }
        }

        public bool TryReloadDefPreview()
        {
            if (SourceMode != SkelInspectorSourceMode.Defs) return false;

            if (StandaloneAssetDef != null)
            {
                return TrySetPreviewAsset(StandaloneAssetDef, true);
            }
            if (PreviewDef != null)
            {
                PreviewDef.InvalidateCachedModels();
                return TrySetPreviewDef(PreviewDef, PreviewVariantId, false, true);
            }
            return false;
        }

        public void AdvanceDefPreview(float deltaSeconds)
        {
            if (SourceMode == SkelInspectorSourceMode.Defs && previewAnimator != null && !previewAnimator.IsDisposed)
            {
                previewAnimator.Advance(deltaSeconds);
            }
        }

        public void AdvanceWhileTickPaused(float deltaSeconds)
        {
            if (SourceMode != SkelInspectorSourceMode.Active || Graphic != null) return;

            SkeletonAnimatorBase animator = Animator;
            if (animator != null && !animator.IsDisposed)
            {
                animator.Advance(deltaSeconds);
            }
        }

        public void SyncHandleReference()
        {
            if (SourceMode == SkelInspectorSourceMode.Defs) return;

            if (PawnComp != null)
            {
                Handle = PawnComp.HostRecord != null && PawnComp.HostRecord.Handle.IsActive ? PawnComp.HostRecord.Handle : null;
            }
            else if (DirectComp != null)
            {
                Handle = DirectComp.HostRecord != null && DirectComp.HostRecord.Handle.IsActive ? DirectComp.HostRecord.Handle : null;
            }
            else if (Graphic != null)
            {
                Handle = Graphic.Handle != null && Graphic.Handle.IsActive ? Graphic.Handle : null;
            }
        }

        public void Clear()
        {
            DisposePreview();
            Handle = null;
            PawnComp = null;
            DirectComp = null;
            Mote = null;
            Graphic = null;
            PreviewDef = null;
            PreviewVariantId = null;
            StandaloneAssetDef = null;
        }

        void DisposePreview()
        {
            SkeletonAnimatorBase old = previewAnimator;
            previewAnimator = null;
            old?.Dispose();
        }

        public bool TryResolveBoneMapWorldPos(string boneName, out Vector3 worldPos)
        {
            if (SourceMode == SkelInspectorSourceMode.Active)
            {
                if (PawnComp != null) return PawnComp.TryGetBoneWorldPosition(boneName, out worldPos);
                if (DirectComp != null) return DirectComp.TryGetBoneWorldPosition(boneName, out worldPos);
            }

            worldPos = Vector3.zero;
            return false;
        }

        public bool TryAssignSkeleton(SpineSkeletonDef def)
        {
            if (SourceMode != SkelInspectorSourceMode.Active || def == null) return false;

            if (PawnComp != null)
            {
                bool assigned = PawnComp.TrySetSkeleton(def);
                SyncHandleReference();
                return assigned;
            }
            if (DirectComp != null)
            {
                bool assigned = DirectComp.TrySetSkeleton(def);
                SyncHandleReference();
                return assigned;
            }
            return false;
        }

        public bool TryAssignVariant(string variantId)
        {
            if (SourceMode == SkelInspectorSourceMode.Defs)
            {
                return PreviewDef != null && TrySetPreviewDef(PreviewDef, variantId, false, true);
            }
            if (PawnComp != null)
            {
                bool switched = PawnComp.TrySetVariant(variantId, true);
                SyncHandleReference();
                return switched;
            }
            if (DirectComp != null)
            {
                bool switched = DirectComp.TrySetVariant(variantId, true);
                SyncHandleReference();
                return switched;
            }
            if (Graphic != null)
            {
                bool switched = Graphic.TrySetVariant(variantId, true);
                SyncHandleReference();
                return switched;
            }
            return false;
        }

        public bool TryAssignAutoVariant()
        {
            if (SourceMode == SkelInspectorSourceMode.Defs)
            {
                return PreviewDef != null && TrySetPreviewDef(PreviewDef, null, true, true);
            }
            return TryAssignVariant(null);
        }

        public bool TryClearSkeleton()
        {
            if (SourceMode != SkelInspectorSourceMode.Active) return false;

            if (PawnComp != null)
            {
                bool cleared = PawnComp.ClearSkeleton();
                SyncHandleReference();
                return cleared;
            }
            if (DirectComp != null)
            {
                bool cleared = DirectComp.ClearSkeleton();
                SyncHandleReference();
                return cleared;
            }
            return false;
        }

        public void TryResetToSetupPose()
        {
            if (SourceMode == SkelInspectorSourceMode.Active)
            {
                if (PawnComp != null)
                {
                    PawnComp.ResetToSetupPose();
                    return;
                }
                if (DirectComp != null)
                {
                    DirectComp.ResetToSetupPose();
                    return;
                }
                if (Graphic != null)
                {
                    Graphic.ResetToSetupPose();
                    return;
                }
            }

            SkeletonAnimatorBase animator = Animator;
            if (animator != null && !animator.IsDisposed)
            {
                animator.ResetToSetupPose();
            }
        }

        public void TryJumpToMapTarget()
        {
            if (!CanJumpToMapTarget) return;

            CameraJumper.TryJumpAndSelect(Thing);
        }

        public void RefreshAfterMeshRenderEdit()
        {
            SkeletonDefBase def = Def;
            if (def == null) return;

            def.SyncModelFromMeshRender();
            EvoRuntime.Hosts.RefreshHostsForDef(def, false);
            if (SourceMode == SkelInspectorSourceMode.Active && PawnComp != null && PawnComp.HostRecord == null)
            {
                PawnComp.RefreshForLiveDefEdit(false);
            }
            else if (SourceMode == SkelInspectorSourceMode.Active && DirectComp != null && DirectComp.HostRecord == null)
            {
                DirectComp.RefreshForLiveDefEdit(false);
            }
        }

        // 朝向规则、裁切与世界运动归属实例构建参数：先失效模型缓存，再同步刷新所有同 Def 活跃宿主与 Def 预览。
        public void RefreshAfterStructuralRenderEdit()
        {
            SkeletonDefBase def = Def;
            if (def == null) return;

            def.InvalidateCachedModels();
            EvoRuntime.Hosts.RefreshHostsForDef(def, true);
            if (SourceMode == SkelInspectorSourceMode.Defs)
            {
                TryReloadDefPreview();
                return;
            }

            if (PawnComp != null && PawnComp.HostRecord == null)
            {
                PawnComp.RefreshForLiveDefEdit(false);
            }
            else if (DirectComp != null && DirectComp.HostRecord == null)
            {
                DirectComp.RefreshForLiveDefEdit(false);
            }
            SyncHandleReference();
        }

        public string BuildMeshRenderXml()
        {
            MeshRenderProperties meshRender = Def?.meshRender;
            if (meshRender == null) return string.Empty;

            CultureInfo inv = CultureInfo.InvariantCulture;
            StringBuilder sb = new(256);
            SkeletonPhysicsProperties physics = Def.physics;
            if (physics != null &&
                (physics.worldMotion ||
                 physics.positionFactor != Vector2.one ||
                 Mathf.Abs(physics.rotationFactor - 1f) > 0.0001f))
            {
                sb.AppendLine("<physics>");
                if (physics.worldMotion)
                {
                    sb.AppendLine("  <worldMotion>true</worldMotion>");
                }
                if (physics.positionFactor != Vector2.one)
                {
                    sb.Append("  <positionFactor>(")
                        .Append(physics.positionFactor.x.ToString("0.###", inv)).Append(", ")
                        .Append(physics.positionFactor.y.ToString("0.###", inv)).AppendLine(")</positionFactor>");
                }
                if (Mathf.Abs(physics.rotationFactor - 1f) > 0.0001f)
                {
                    sb.Append("  <rotationFactor>")
                        .Append(physics.rotationFactor.ToString("0.###", inv)).AppendLine("</rotationFactor>");
                }
                sb.AppendLine("</physics>");
            }

            sb.AppendLine("<meshRender>");
            if (meshRender.drawSize != Vector2.one)
            {
                sb.Append("  <drawSize>(")
                    .Append(meshRender.drawSize.x.ToString("0.####", inv)).Append(", ")
                    .Append(meshRender.drawSize.y.ToString("0.####", inv)).AppendLine(")</drawSize>");
            }
            if (meshRender.drawOffset != Vector3.zero)
            {
                sb.Append("  <drawOffset>(")
                    .Append(meshRender.drawOffset.x.ToString("0.####", inv)).Append(", ")
                    .Append(meshRender.drawOffset.y.ToString("0.####", inv)).Append(", ")
                    .Append(meshRender.drawOffset.z.ToString("0.####", inv)).AppendLine(")</drawOffset>");
            }
            if (meshRender.facingDraw != null && meshRender.facingDraw.HasAny)
            {
                sb.AppendLine("  <facingDraw>");
                AppendFacingDrawXml(sb, "north", meshRender.facingDraw.north, inv);
                AppendFacingDrawXml(sb, "east", meshRender.facingDraw.east, inv);
                AppendFacingDrawXml(sb, "south", meshRender.facingDraw.south, inv);
                AppendFacingDrawXml(sb, "west", meshRender.facingDraw.west, inv);
                sb.AppendLine("  </facingDraw>");
            }
            if (meshRender.facingRule != null)
            {
                sb.Append("  <facingRule>").Append(meshRender.facingRule.defName).AppendLine("</facingRule>");
            }
            if (meshRender.flipMode.HasValue)
            {
                sb.Append("  <flipMode>").Append(meshRender.flipMode.Value).AppendLine("</flipMode>");
            }
            if (meshRender.ignoreBodyRotation)
            {
                sb.AppendLine("  <ignoreBodyRotation>true</ignoreBodyRotation>");
            }
            if (!meshRender.useClipping)
            {
                sb.AppendLine("  <useClipping>false</useClipping>");
            }
            sb.Append("  <slotDepth>").Append(meshRender.slotDepth.ToString("0.#####", inv)).AppendLine("</slotDepth>");
            if (meshRender.renderQueue.HasValue)
            {
                sb.Append("  <renderQueue>").Append(meshRender.renderQueue.Value.ToString(inv)).AppendLine("</renderQueue>");
            }
            if (meshRender.writeDepth.HasValue)
            {
                sb.Append("  <writeDepth>").Append(meshRender.writeDepth.Value ? "true" : "false").AppendLine("</writeDepth>");
            }
            if (Mathf.Abs(meshRender.depthAlphaCutoff - 0.25f) > 0.0005f)
            {
                sb.Append("  <depthAlphaCutoff>").Append(meshRender.depthAlphaCutoff.ToString("0.###", inv)).AppendLine("</depthAlphaCutoff>");
            }
            sb.Append("</meshRender>");

            PawnRenderProperties pawnRender = (Def as SpineSkeletonDef)?.pawnRender;
            if (pawnRender != null)
            {
                bool hasCustomWorker = pawnRender.workerClass != null && pawnRender.workerClass != typeof(PawnRenderNodeWorker_Skeleton);
                bool hasCustomRotMode = pawnRender.rotDrawMode != (RotDrawMode.Fresh | RotDrawMode.Rotting | RotDrawMode.Dessicated);
                if (hasCustomWorker ||
                    pawnRender.parentTagDef != null ||
                    pawnRender.skipFlag != null ||
                    hasCustomRotMode ||
                    pawnRender.useRottenColor ||
                    pawnRender.baseLayer != 0f ||
                    pawnRender.skipNodes != RenderNodeSkipFlags.None ||
                    pawnRender.portraitOffset != Vector3.zero ||
                    pawnRender.portraitFlipX.HasValue ||
                    pawnRender.bedOffset != Vector3.zero ||
                    pawnRender.bedFacing is { IsValid: true } ||
                    pawnRender.ignoreBedRotation.HasValue ||
                    pawnRender.bedAngle != 0f ||
                    pawnRender.bedFlipX.HasValue ||
                    (pawnRender.bedDraw != null && pawnRender.bedDraw.HasAny) ||
                    pawnRender.hideInCoveredBed)
                {
                    sb.AppendLine();
                    sb.AppendLine("<pawnRender>");
                    if (hasCustomWorker)
                    {
                        sb.Append("  <workerClass>").Append(pawnRender.workerClass.FullName).AppendLine("</workerClass>");
                    }
                    if (pawnRender.parentTagDef != null)
                    {
                        sb.Append("  <parentTagDef>").Append(pawnRender.parentTagDef.defName).AppendLine("</parentTagDef>");
                    }
                    if (pawnRender.skipFlag != null)
                    {
                        sb.Append("  <skipFlag>").Append(pawnRender.skipFlag.defName).AppendLine("</skipFlag>");
                    }
                    if (hasCustomRotMode)
                    {
                        sb.Append("  <rotDrawMode>").Append(pawnRender.rotDrawMode).AppendLine("</rotDrawMode>");
                    }
                    if (pawnRender.useRottenColor)
                    {
                        sb.AppendLine("  <useRottenColor>true</useRottenColor>");
                    }
                    if (pawnRender.baseLayer != 0f)
                    {
                        sb.Append("  <baseLayer>").Append(pawnRender.baseLayer.ToString("0.###", inv)).AppendLine("</baseLayer>");
                    }
                    if (pawnRender.skipNodes != RenderNodeSkipFlags.None)
                    {
                        sb.Append("  <skipNodes>").Append(pawnRender.skipNodes).AppendLine("</skipNodes>");
                    }
                    if (pawnRender.portraitOffset != Vector3.zero)
                    {
                        sb.Append("  <portraitOffset>(")
                            .Append(pawnRender.portraitOffset.x.ToString("0.####", inv)).Append(", ")
                            .Append(pawnRender.portraitOffset.y.ToString("0.####", inv)).Append(", ")
                            .Append(pawnRender.portraitOffset.z.ToString("0.####", inv)).AppendLine(")</portraitOffset>");
                    }
                    if (pawnRender.portraitFlipX.HasValue)
                    {
                        sb.Append("  <portraitFlipX>").Append(pawnRender.portraitFlipX.Value ? "true" : "false").AppendLine("</portraitFlipX>");
                    }
                    if (pawnRender.bedOffset != Vector3.zero)
                    {
                        sb.Append("  <bedOffset>(")
                            .Append(pawnRender.bedOffset.x.ToString("0.####", inv)).Append(", ")
                            .Append(pawnRender.bedOffset.y.ToString("0.####", inv)).Append(", ")
                            .Append(pawnRender.bedOffset.z.ToString("0.####", inv)).AppendLine(")</bedOffset>");
                    }
                    if (pawnRender.bedFacing is { IsValid: true } bedFacing)
                    {
                        sb.Append("  <bedFacing>").Append(bedFacing.ToStringWord()).AppendLine("</bedFacing>");
                    }
                    if (pawnRender.ignoreBedRotation.HasValue)
                    {
                        sb.Append("  <ignoreBedRotation>").Append(pawnRender.ignoreBedRotation.Value ? "true" : "false").AppendLine("</ignoreBedRotation>");
                    }
                    if (pawnRender.bedAngle != 0f)
                    {
                        sb.Append("  <bedAngle>").Append(pawnRender.bedAngle.ToString("0.####", inv)).AppendLine("</bedAngle>");
                    }
                    if (pawnRender.bedFlipX.HasValue)
                    {
                        sb.Append("  <bedFlipX>").Append(pawnRender.bedFlipX.Value ? "true" : "false").AppendLine("</bedFlipX>");
                    }
                    if (pawnRender.bedDraw != null && pawnRender.bedDraw.HasAny)
                    {
                        sb.AppendLine("  <bedDraw>");
                        AppendBedDrawXml(sb, "north", pawnRender.bedDraw.north, inv);
                        AppendBedDrawXml(sb, "east", pawnRender.bedDraw.east, inv);
                        AppendBedDrawXml(sb, "south", pawnRender.bedDraw.south, inv);
                        AppendBedDrawXml(sb, "west", pawnRender.bedDraw.west, inv);
                        sb.AppendLine("  </bedDraw>");
                    }
                    if (pawnRender.hideInCoveredBed)
                    {
                        sb.AppendLine("  <hideInCoveredBed>true</hideInCoveredBed>");
                    }
                    sb.Append("</pawnRender>");
                }
            }

            return sb.ToString();
        }

        static void AppendBedDrawXml(StringBuilder sb, string tag, BedDrawTransform transform, CultureInfo inv)
        {
            if (transform == null ||
                (!transform.angle.HasValue && !transform.offset.HasValue && !transform.facing.HasValue && !transform.flipX.HasValue && !transform.ignoreRotation.HasValue))
            {
                return;
            }

            sb.Append("    <").Append(tag).AppendLine(">");
            if (transform.angle.HasValue)
            {
                sb.Append("      <angle>").Append(transform.angle.Value.ToString("0.####", inv)).AppendLine("</angle>");
            }
            if (transform.offset.HasValue)
            {
                Vector3 offset = transform.offset.Value;
                sb.Append("      <offset>(")
                    .Append(offset.x.ToString("0.####", inv)).Append(", ")
                    .Append(offset.y.ToString("0.####", inv)).Append(", ")
                    .Append(offset.z.ToString("0.####", inv)).AppendLine(")</offset>");
            }
            if (transform.facing is { IsValid: true } facing)
            {
                sb.Append("      <facing>").Append(facing.ToStringWord()).AppendLine("</facing>");
            }
            if (transform.flipX.HasValue)
            {
                sb.Append("      <flipX>").Append(transform.flipX.Value ? "true" : "false").AppendLine("</flipX>");
            }
            if (transform.ignoreRotation.HasValue)
            {
                sb.Append("      <ignoreRotation>").Append(transform.ignoreRotation.Value ? "true" : "false").AppendLine("</ignoreRotation>");
            }
            sb.Append("    </").Append(tag).AppendLine(">");
        }

        static void AppendFacingDrawXml(StringBuilder sb, string tag, FacingDrawTransform transform, CultureInfo inv)
        {
            if (transform == null || (!transform.drawSize.HasValue && !transform.drawOffset.HasValue)) return;

            sb.Append("    <").Append(tag).AppendLine(">");
            if (transform.drawSize.HasValue)
            {
                Vector2 size = transform.drawSize.Value;
                sb.Append("      <drawSize>(")
                    .Append(size.x.ToString("0.####", inv)).Append(", ")
                    .Append(size.y.ToString("0.####", inv)).AppendLine(")</drawSize>");
            }
            if (transform.drawOffset.HasValue)
            {
                Vector3 offset = transform.drawOffset.Value;
                sb.Append("      <drawOffset>(")
                    .Append(offset.x.ToString("0.####", inv)).Append(", ")
                    .Append(offset.y.ToString("0.####", inv)).Append(", ")
                    .Append(offset.z.ToString("0.####", inv)).AppendLine(")</drawOffset>");
            }
            sb.Append("    </").Append(tag).AppendLine(">");
        }

        public static bool TryFindSelectedMapTarget(SkelInspectorTarget target, List<SkeletonHandle> activeHandles)
        {
            if (Find.CurrentMap == null || Find.Selector == null) return false;

            List<object> selected = Find.Selector.SelectedObjects;
            if (selected == null || selected.Count == 0) return false;

            for (int index = 0; index < selected.Count; index++)
            {
                if (selected[index] is not Thing thing || thing.Destroyed) continue;

                for (int handleIndex = 0; handleIndex < activeHandles.Count; handleIndex++)
                {
                    SkeletonHandle handle = activeHandles[handleIndex];
                    if (handle.IsActive && ReferenceEquals(handle.Thing, thing))
                    {
                        target.SetFromHandle(handle);
                        return true;
                    }
                }

                if (thing is Pawn pawn)
                {
                    CompSkeletonPawn pawnComp = pawn.GetSkeletonComp();
                    if (pawnComp != null && !pawnComp.IsDestroyed)
                    {
                        target.SetFromPawnComp(pawnComp);
                        return true;
                    }
                }
                else
                {
                    CompSkeletonDirect direct = thing.GetSkeletonDirectComp();
                    if (direct != null)
                    {
                        target.SetFromDirectComp(direct);
                        return true;
                    }
                }
            }

            return false;
        }
    }
}
