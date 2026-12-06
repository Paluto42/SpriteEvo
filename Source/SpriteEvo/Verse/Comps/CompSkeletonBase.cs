using SpriteEvo.Behaviors;
using SpriteEvo.Runtime;
using SpriteEvo.Serialization;
using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace SpriteEvo
{
    // 骨骼组件公共基类（外部 Mod 请继承 CompSkeletonPawn 或 CompSkeletonDirect，不要直接继承本类）。
    public abstract partial class CompSkeletonBase : ThingComp, ISkeletonController, IAnimationWaitTarget, ISkeletonRenderEffectController, ISkeletonPhysicsController, ISceneResettable
    {
        internal readonly SkeletonCompState state;
        internal SkeletonHostRecord hostRecord;
        internal BehaviorRunner behaviorRunner;
        internal Map lastMotionMap;
        internal Vector3? drawOffsetOverride;
        internal Vector2? drawScaleOverride;
        internal bool loadedFromSave;
        internal bool wasLoadedFromSave;
        internal bool initFailed;
        internal int commitSerial;
        int detachDepth;
        internal bool isReleasing;

        protected CompSkeletonBase()
        {
            state = new SkeletonCompState(EnsureAnimator);
        }

        public event Action<int, string> AnimationCompleted
        {
            add => state.completedHandlers += value;
            remove => state.completedHandlers -= value;
        }

        public event Action<int, string> AnimationEvent
        {
            add => state.eventHandlers += value;
            remove => state.eventHandlers -= value;
        }

        public event Action<SkeletonEventData> AnimationEventData
        {
            add => state.eventDataHandlers += value;
            remove => state.eventDataHandlers -= value;
        }

        public CompProperties_SkeletonBase BaseProps => (CompProperties_SkeletonBase)props;

        public virtual string Channel => BaseProps.ResolveChannel();

        public SpineSkeletonDef ActiveSkeletonDef
        {
            get
            {
                if (state.skeletonExplicitlyCleared) return null;
                return state.activeSkeletonDef;
            }
        }

        public string ActiveVariantId => ActiveSkeletonDef != null ? state.activeVariantId : null;

        public string CurrentSkin => HasLiveAnimator() ? hostRecord.Animator.CurrentSkin : state.activeSkin;

        public string CurrentAnimation => HasLiveAnimator() ? hostRecord.Animator.CurrentAnimation : state.activeAnimation;

        public bool CurrentLoop => HasLiveAnimator() ? hostRecord.Animator.CurrentLoop : state.activeLoop;

        public float TimeScale => HasLiveAnimator() ? hostRecord.Animator.TimeScale : state.activeTimeScale;

        public Color Color => HasLiveAnimator() ? hostRecord.Animator.Color : state.activeColor;

        public bool FlipX => HasLiveAnimator() ? hostRecord.Animator.FlipX : state.activeFlipX;

        public SkeletonRenderEffect MapEffect => state.activeMapEffect;

        bool IAnimationWaitTarget.CanWaitForAnimation => ActiveSkeletonDef != null && !IsDestroyed && !isReleasing && detachDepth == 0;

        string IAnimationWaitTarget.NormalizeAnimationName(string animationName)
        {
            SkeletonAnimatorBase current = Animator;
            return current != null && !current.IsDisposed
                ? current.NormalizeAnimationName(animationName)
                : animationName;
        }

        internal SkeletonHostRecord HostRecord => hostRecord;

        internal SkeletonAnimatorBase Animator => hostRecord?.Animator;

        protected SkeletonAnimatorBase CurrentAnimator => hostRecord?.Animator;

        public bool WasLoadedFromSave => wasLoadedFromSave;

        protected virtual SkeletonStateSerializer Serializer => SkeletonSerializerCache.Get(BaseProps.serializerClass);

        // 子类若在 ExposeExtraData 中持久化了非默认业务字段，应返回 true 以防通道处于 Def 默认态时被稀疏省略。
        protected virtual bool HasExtraSaveData => false;

        internal SkeletonStateSerializer ActiveSerializer => Serializer;

        internal virtual SkeletonFollowState FollowState => null;

        internal virtual void AdoptLoadedFollow(SkeletonFollowState loadedFollow)
        {
        }

        internal bool HasActivePersistence()
        {
            if (ActiveSerializer != null || HasExtraSaveData) return true;

            Type runtimeType = GetType();
            return runtimeType != typeof(CompSkeletonPawn) && runtimeType != typeof(CompSkeletonDirect);
        }

        internal bool ShouldWriteSaveEntry(SkeletonSaveContext context)
        {
            return HasExtraSaveData || ShouldSaveChannel(context);
        }

        internal void ExposeChannelEntryState(SkeletonSaveContext context)
        {
            ExposeChannelState(context);
        }

        internal void ExposeChannelExtraData()
        {
            ExposeExtraData();
        }

        internal void ResetLoadTracking()
        {
            loadedFromSave = false;
            state.ResetLoadTracking();
        }

        internal void NotifyLoadedFromChannelEntry()
        {
            loadedFromSave = true;
        }

        // 运行期按实例覆写绘制偏移（传 null 恢复为 Def 配置），不会修改共享的 CompProperties。
        public void SetDrawOffsetOverride(Vector3? offset)
        {
            if (offset.HasValue && (!float.IsFinite(offset.Value.x) || !float.IsFinite(offset.Value.y) || !float.IsFinite(offset.Value.z))) return;

            drawOffsetOverride = offset;
            OnDrawOverrideChanged();
        }

        // 运行期按实例覆写绘制尺寸（传 null 恢复为 Def 配置），不会修改共享的 CompProperties。
        public void SetDrawScaleOverride(Vector2? scale)
        {
            if (scale.HasValue && (!float.IsFinite(scale.Value.x) || !float.IsFinite(scale.Value.y) || scale.Value.x <= 0f || scale.Value.y <= 0f)) return;

            drawScaleOverride = scale;
            OnDrawOverrideChanged();
        }

        protected virtual void OnDrawOverrideChanged()
        {
        }

        bool HasLiveAnimator()
        {
            return hostRecord != null && !hostRecord.IsDisposed && UnityData.IsInMainThread;
        }

        public override void Initialize(CompProperties properties)
        {
            base.Initialize(properties);
            SpineSkeletonDef skeleton = BaseProps.skeleton;
            state.activeSkeletonDef = skeleton;
            state.skeletonExplicitlyCleared = false;
            // 隐式变体推迟到宿主就绪后首次绑定时选定，避免 Pawn 在 InitializeComps 阶段按空性别/年龄/基因锁死错误变体。
            state.ResetStateFromDef(state.activeSkeletonDef, null);
        }

        public override void PostExposeData()
        {
            if (ReferenceEquals(SkeletonSaveContainer.FindPrimary(parent), this))
            {
                SkeletonSaveContainer.ExposeForHost(parent);
            }

            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                using (SkeletonCommitGuard.Enter(ref commitSerial, ref isReleasing))
                {
                    ReleaseInstance(true);
                }

                initFailed = false;
                wasLoadedFromSave = true;
                state.AfterLoad(BaseProps.skeleton);
                state.ResolveLoadedVariant(ActiveSkeletonDef, parent, loadedFromSave);
                EnsureVariantSelected(ActiveSkeletonDef);
                OnChannelPostLoad(loadedFromSave);
            }
        }

        protected virtual bool ShouldSaveChannel(SkeletonSaveContext context)
        {
            SkeletonStateSerializer serializer = Serializer;
            return serializer != null && serializer.ShouldSave(context);
        }

        protected virtual void ExposeChannelState(SkeletonSaveContext context)
        {
            Serializer?.Expose(context);
        }

        // 在当前通道的 <li> 作用域内读写子类扩展字段，自动按通道隔离 CrossRefHandler 跨引用。
        protected virtual void ExposeExtraData()
        {
        }

        // 无论本通道是否被稀疏省略，读档 PostLoadInit 阶段都会无条件触发。
        protected virtual void OnChannelPostLoad(bool hadSavedEntry)
        {
        }

        protected virtual void PostSkeletonSetup(SkeletonAnimatorBase animator, SpineSkeletonDef def, string variantId, bool restoredFromSave)
        {
        }

        // 场景切换释放瞬态图形资源前的通知钩子，供子类清理自持的材质、句柄或缓存引用。
        protected virtual void OnSceneChanged()
        {
        }

        public override void PostDestroy(DestroyMode mode, Map previousMap)
        {
            using (SkeletonCommitGuard.Enter(ref commitSerial, ref isReleasing))
            {
                ReleaseInstance(true);
            }
            state.completedHandlers = null;
            state.eventHandlers = null;
            state.eventDataHandlers = null;
            state.poseModifier = null;
            base.PostDestroy(mode, previousMap);
        }

        public override void PostDeSpawn(Map map, DestroyMode mode)
        {
            using (SkeletonCommitGuard.Enter(ref commitSerial, ref isReleasing))
            {
                if (Animator != null)
                {
                    state.SaveFromAnimator(Animator);
                }
                ReleaseInstance(true);
            }
            base.PostDeSpawn(map, mode);
        }

        // 直接读取原版实体销毁与死亡状态，原版复活复位后无需手工翻回标记即可全路径恢复。
        internal bool IsDestroyed => parent == null || parent.Destroyed || (parent is Pawn { Dead: true });

        internal void ReleaseForMapRemoved()
        {
            using (SkeletonCommitGuard.Enter(ref commitSerial, ref isReleasing))
            {
                ReleaseInstance(true);
            }
        }

        void ISceneResettable.ReleaseForSceneChange()
        {
            using (SkeletonCommitGuard.Enter(ref commitSerial, ref isReleasing))
            {
                try
                {
                    OnSceneChanged();
                }
                finally
                {
                    ReleaseInstance(true);
                }
            }
        }

        public bool GetEffectiveFlipX(Rot4 facing)
        {
            return GetEffectiveFlipX(facing, true);
        }

        internal bool GetEffectiveFlipX(Rot4 facing, bool useHorizontalMemory)
        {
            SpineSkeletonDef def = ActiveSkeletonDef;
            HorizontalFlipMode mode = def != null
                ? def.ResolveFlipMode(state.activeVariantId)
                : HorizontalFlipMode.None;
            return GetEffectiveFlipX(mode, facing, useHorizontalMemory);
        }

        internal bool GetEffectiveFlipX(HorizontalFlipMode mode, Rot4 facing, bool useHorizontalMemory)
        {
            bool lastWest = useHorizontalMemory && state.lastHorizontalWest;
            return SkeletonHostUtil.GetEffectiveFlipX(mode, facing, FlipX, lastWest);
        }

        internal virtual bool ResolveAnchorFlipX()
        {
            return GetEffectiveFlipX(parent != null ? parent.Rotation : Rot4.South, true);
        }

        // 纯查询：仅返回已存活的控制器实例，不触发懒创建或磁盘解码。
        internal bool TryGetController(out ISkeletonController controller)
        {
            controller = HasLiveAnimator() ? this : null;
            return controller != null;
        }

        // 按需创建并返回控制器实例。
        internal bool TryEnsureController(out ISkeletonController controller)
        {
            controller = EnsureAnimator() == null ? null : this;
            return controller != null;
        }

        public bool TrySetSkeleton(SpineSkeletonDef skeleton)
        {
            return TrySetSkeleton(skeleton, null);
        }

        public bool TrySetSkeleton(SpineSkeletonDef skeleton, string variantId)
        {
            if (!UnityData.IsInMainThread || IsDestroyed || isReleasing || detachDepth > 0 || skeleton == null || !HasValidHost) return false;

            string skeletonChannel = skeleton.ResolveChannel();
            if (skeletonChannel != Channel)
            {
                Log.Warning($"[SpriteEvo] Cannot assign SpineSkeletonDef '{skeleton.defName}' (channel '{skeletonChannel}') to channel '{Channel}'.");
                return false;
            }

            if (!skeleton.TryResolveTargetVariantId(variantId, parent, out string targetVariantId)) return false;

            if (!IsPrimaryOwnerForChannel())
            {
                Log.ErrorOnce(
                    $"[SpriteEvo] Duplicate channel '{Channel}' on Thing {parent.ThingID}; channel is already owned by the first component.",
                    Gen.HashCombine(parent.thingIDNumber, Channel.GetHashCode()));
                return false;
            }

            if (!state.skeletonExplicitlyCleared &&
                ReferenceEquals(ActiveSkeletonDef, skeleton) &&
                state.activeVariantId == targetVariantId &&
                hostRecord != null &&
                !hostRecord.IsDisposed && hostRecord.Handle.IsActive)
            {
                return true;
            }

            int expectedCommitSerial = commitSerial;
            int generation = EvoRuntime.Hosts.SceneGeneration;
            if (!TryCreateCandidate(skeleton, targetVariantId, out SkeletonHostRecord nextModel)) return false;

            if (commitSerial != expectedCommitSerial || generation != EvoRuntime.Hosts.SceneGeneration || IsDestroyed || isReleasing)
            {
                nextModel.Dispose();
                return false;
            }

            try
            {
                ReleaseInstance(false);
            }
            catch
            {
                nextModel.Dispose();
                throw;
            }
            if (commitSerial != expectedCommitSerial || generation != EvoRuntime.Hosts.SceneGeneration || IsDestroyed || isReleasing)
            {
                nextModel.Dispose();
                return false;
            }

            int committedSerial = ++commitSerial;
            hostRecord = nextModel;
            state.activeSkeletonDef = skeleton;
            state.skeletonExplicitlyCleared = false;
            state.savedTracks = null;
            initFailed = false;
            ResetHostDrawState();
            state.ResetStateFromDef(skeleton, targetVariantId);
            state.initialVariantResolved = true;
            if (!CommitAndBindRecord(nextModel, skeleton, targetVariantId, committedSerial, false)) return false;

            if (commitSerial != committedSerial || !ReferenceEquals(hostRecord, nextModel)) return false;

            RefreshHostGraphics();
            return true;
        }

        public bool TrySetVariant(string variantId)
        {
            return TrySetVariant(variantId, true);
        }

        public bool TrySetVariant(string variantId, bool preserveTracks)
        {
            if (!UnityData.IsInMainThread || IsDestroyed || isReleasing || detachDepth > 0 || !HasValidHost || string.IsNullOrEmpty(variantId)) return false;

            SpineSkeletonDef def = ActiveSkeletonDef;
            if (def == null || def.ResolveVariant(variantId) == null) return false;

            if (state.activeVariantId == variantId && hostRecord != null && !hostRecord.IsDisposed) return hostRecord.Handle.IsActive;

            if (hostRecord == null || hostRecord.IsDisposed)
            {
                state.ApplyVariantBeforeCreate(def, variantId, preserveTracks);
                initFailed = false;
                OnVariantChanged(false);
                return true;
            }

            // 首次绑定回调期间句柄尚未激活，拒绝变体热换以免中断后续行为绑定与句柄激活。
            if (!hostRecord.Handle.IsActive) return false;

            return TrySwapAnimatorInPlace(def, variantId, preserveTracks, true);
        }

        bool TrySwapAnimatorInPlace(SpineSkeletonDef def, string targetVariantId, bool preserveTracks, bool notifyVariantChanged)
        {
            if (hostRecord == null || hostRecord.IsDisposed || !hostRecord.Handle.IsActive) return false;

            int swapSerial = ++commitSerial;
            if (!EvoRuntime.Hosts.TryCreateAnimator(def, targetVariantId, false, out SkeletonAnimatorBase nextAnimator)) return false;

            if (commitSerial != swapSerial || IsDestroyed || isReleasing || hostRecord == null || hostRecord.IsDisposed)
            {
                nextAnimator.Dispose();
                return false;
            }

            string previousVariantId = state.activeVariantId;
            SkeletonAnimatorBase previousAnimator = hostRecord.Animator;
            bool committed = false;
            try
            {
                SkeletonCompState.VariantAppearance prepared = new(state, previousAnimator);
                PrepareVariantAnimator(previousAnimator, nextAnimator, def, targetVariantId, prepared);
                if (previousAnimator != null)
                {
                    nextAnimator.SetPhysicsWind(previousAnimator.PhysicsWind);
                    nextAnimator.SetPhysicsGravity(previousAnimator.PhysicsGravity);
                    nextAnimator.SetPhysicsMixScale(previousAnimator.PhysicsMixScale);
                }
                if (preserveTracks)
                {
                    SkeletonCompState.MigrateTracks(previousAnimator, nextAnimator, def, targetVariantId);
                }

                string animation = nextAnimator.CurrentAnimation;
                bool loop = nextAnimator.CurrentLoop;
                if (commitSerial != swapSerial || !ReferenceEquals(hostRecord?.Animator, previousAnimator) || IsDestroyed || isReleasing) return false;

                if (previousAnimator != null)
                {
                    previousAnimator.AnimationCompleted -= Notify_AnimationCompleted;
                    previousAnimator.AnimationEvent -= Notify_AnimationEvent;
                    previousAnimator.AnimationEventData -= Notify_AnimationEventData;
                }

                nextAnimator.AnimationCompleted += Notify_AnimationCompleted;
                nextAnimator.AnimationEvent += Notify_AnimationEvent;
                nextAnimator.AnimationEventData += Notify_AnimationEventData;

                hostRecord.SwapAnimator(nextAnimator, targetVariantId);
                prepared.ApplyTo(state);
                state.activeVariantId = targetVariantId;
                state.initialVariantResolved = true;
                state.activeAnimation = animation;
                state.activeLoop = loop;
                lastMotionMap = def.physics != null && def.physics.worldMotion && parent.Spawned ? parent.Map : null;
                committed = true;
            }
            finally
            {
                if (!committed)
                {
                    nextAnimator.AnimationCompleted -= Notify_AnimationCompleted;
                    nextAnimator.AnimationEvent -= Notify_AnimationEvent;
                    nextAnimator.AnimationEventData -= Notify_AnimationEventData;
                    nextAnimator.Dispose();
                }
            }
            try
            {
                OnVariantChanged(true);
            }
            finally
            {
                DisposePreviousAnimator(previousAnimator);
            }
            SkeletonControllerExtensions.CancelUnmigratedWaitersForController(this);
            PostSkeletonSetup(nextAnimator, def, targetVariantId, false);
            if (commitSerial != swapSerial || IsDestroyed || isReleasing || hostRecord == null || hostRecord.IsDisposed) return false;
            if (notifyVariantChanged)
            {
                behaviorRunner?.NotifyVariantChanged(previousVariantId, targetVariantId);
            }
            return commitSerial == swapSerial && !IsDestroyed;
        }

        internal void RefreshForLiveDefEdit(bool structural)
        {
            if (!UnityData.IsInMainThread || IsDestroyed || isReleasing || detachDepth > 0 || !HasValidHost) return;

            SpineSkeletonDef def = ActiveSkeletonDef;
            if (def == null) return;

            if (structural && hostRecord != null && !hostRecord.IsDisposed && hostRecord.Handle.IsActive)
            {
                if (TrySwapAnimatorInPlace(def, state.activeVariantId, true, false))
                {
                    return;
                }
            }

            OnLiveDefRenderRefresh();
        }

        internal virtual void OnLiveDefRenderRefresh()
        {
        }

        // 卸载当前通道的骨骼实例并标记为显式清空（写入存档，读档后不会回退至 Def 默认骨骼）；若只想停播动画请使用 ClearTrack。
        public bool ClearSkeleton()
        {
            if (!UnityData.IsInMainThread || IsDestroyed || isReleasing || detachDepth > 0) return false;

            return RemoveSkeleton(true);
        }

        // 恢复通道到 ThingDef 中配置的默认骨骼（若 Def 未配置默认骨骼则卸载当前骨骼且不留显式清空标记）。
        public bool ResetSkeletonToDef()
        {
            if (!UnityData.IsInMainThread || IsDestroyed || isReleasing || detachDepth > 0) return false;

            if (BaseProps.skeleton != null)
            {
                return TrySetSkeleton(BaseProps.skeleton, null);
            }

            return RemoveSkeleton(false);
        }

        bool RemoveSkeleton(bool explicitlyCleared)
        {
            int serial = ++commitSerial;
            state.savedTracks = null;
            initFailed = false;
            ResetHostDrawState();
            state.activeSkeletonDef = null;
            state.activeVariantId = null;
            state.skeletonExplicitlyCleared = explicitlyCleared;
            state.ResetStateFromDef(null);
            ReleaseInstance(true);
            if (commitSerial != serial) return false;

            RefreshHostGraphics();
            return true;
        }

        public bool SetAnimation(string animationName, bool loop)
        {
            return SetAnimation(0, animationName, loop);
        }

        public bool SetAnimation(int track, string animationName, bool loop)
        {
            if (!state.SetAnimation(track, animationName, loop)) return false;
            OnTrackChanged(track);
            return true;
        }

        public bool SetAnimation(int track, string animationName, bool loop, float mixDuration)
        {
            if (!state.SetAnimation(track, animationName, loop, mixDuration)) return false;
            OnTrackChanged(track);
            return true;
        }

        public bool AddAnimation(int track, string animationName, bool loop, float delay)
        {
            if (!state.AddAnimation(track, animationName, loop, delay)) return false;
            OnTrackChanged(track);
            return true;
        }

        public bool AddAnimation(int track, string animationName, bool loop, float delay, float mixDuration)
        {
            if (!state.AddAnimation(track, animationName, loop, delay, mixDuration)) return false;
            OnTrackChanged(track);
            return true;
        }

        public bool SetEmptyAnimation(int track, float mixDuration)
        {
            if (!state.SetEmptyAnimation(track, mixDuration)) return false;
            OnTrackChanged(track);
            return true;
        }

        public bool AddEmptyAnimation(int track, float mixDuration, float delay)
        {
            if (!state.AddEmptyAnimation(track, mixDuration, delay)) return false;
            OnTrackChanged(track);
            return true;
        }

        public string GetAnimation(int track)
        {
            return state.GetAnimation(track, HasLiveAnimator() ? hostRecord.Animator : null);
        }

        public bool GetLoop(int track)
        {
            return state.GetLoop(track, HasLiveAnimator() ? hostRecord.Animator : null);
        }

        // 以下骨架结构与骨骼姿态查询在动画器尚未创建时会按需加载资产；零加载查询请使用 SkeletonUtil.HasSkeleton / TryGetSkeleton。
        public bool HasAnimation(string animationName)
        {
            return state.HasAnimation(animationName);
        }

        public bool HasSkin(string skinName)
        {
            return state.HasSkin(skinName);
        }

        public bool HasSlot(string slotName)
        {
            return state.HasSlot(slotName);
        }

        public bool HasAttachment(string slotName, string attachmentName)
        {
            return state.HasAttachment(slotName, attachmentName);
        }

        public bool TryGetAnimationDuration(string animationName, out float duration)
        {
            return state.TryGetAnimationDuration(animationName, out duration);
        }

        public bool TryGetEventTime(string animationName, string eventName, out float time)
        {
            return state.TryGetEventTime(animationName, eventName, out time);
        }

        public bool SetTrackTimeScale(int track, float timeScale)
        {
            if (!state.SetTrackTimeScale(track, timeScale)) return false;
            OnTrackChanged(track);
            return true;
        }

        public bool SetTrackTime(int track, float trackTime)
        {
            if (!state.SetTrackTime(track, trackTime)) return false;
            OnTrackChanged(track);
            return true;
        }

        public bool TryGetTrackTime(int track, out float trackTime)
        {
            return state.TryGetTrackTime(track, Animator, out trackTime);
        }

        public bool SetTrackAlpha(int track, float alpha)
        {
            if (!state.SetTrackAlpha(track, alpha)) return false;
            OnTrackChanged(track);
            return true;
        }

        public bool ClearTrack(int track)
        {
            if (!state.ClearTrack(track)) return false;
            OnTrackChanged(track);
            return true;
        }

        public bool TryGetBoneLocalPosition(string boneName, out Vector2 position)
        {
            return state.TryGetBoneLocalPosition(boneName, out position);
        }

        /// <summary>查询指定骨骼在骨架局部空间中的位置、旋转、缩放与二维仿射变换。</summary>
        public bool TryGetBoneLocalTransform(string boneName, out SkeletonBoneTransform transform)
        {
            return state.TryGetBoneLocalTransform(boneName, out transform);
        }

        public void SetPoseModifier(Action<ISkeletonPoseContext> modifier)
        {
            state.SetPoseModifier(modifier, Animator);
        }

        public void InvalidatePose()
        {
            state.InvalidatePose(Animator);
        }

        // 获取当前骨骼局部空间到地图世界空间的变换矩阵（动画器未就绪时按需初始化）。
        public virtual bool TryGetWorldMatrix(out Matrix4x4 worldMatrix)
        {
            worldMatrix = Matrix4x4.identity;
            if (!UnityData.IsInMainThread || IsDestroyed || !HasValidHost || !parent.Spawned) return false;

            EnsureAnimator();
            SkeletonHostRecord record = hostRecord;
            if (IsStaleRecord(record)) return false;

            return TryGetHostMatrix(out worldMatrix) && !IsStaleRecord(record);
        }

        public bool TryGetBoneWorldPosition(string boneName, out Vector3 worldPosition)
        {
            worldPosition = Vector3.zero;
            if (!TryGetBoneWorldTransform(boneName, out SkeletonBoneWorldTransform worldTransform))
            {
                return false;
            }

            worldPosition = worldTransform.Position;
            return true;
        }

        /// <summary>获取指定骨骼在地图三维世界空间中的完整姿态（含位置、绕 Y 轴角度、轴向缩放、镜像状态与局部到世界矩阵；动画器未就绪时按需初始化）。</summary>
        public bool TryGetBoneWorldTransform(string boneName, out SkeletonBoneWorldTransform worldTransform)
        {
            worldTransform = default;
            if (!UnityData.IsInMainThread || IsDestroyed || !HasValidHost || !parent.Spawned || string.IsNullOrEmpty(boneName)) return false;

            EnsureAnimator();
            SkeletonHostRecord record = hostRecord;
            if (IsStaleRecord(record)) return false;

            if (!TryGetHostMatrixAndFacing(out Matrix4x4 hostMatrix, out Rot4 renderFacing) ||
                IsStaleRecord(record) ||
                !record.Animator.TryGetBoneLocalTransform(SkeletonHostUtil.ToSkeletonFacing(renderFacing), boneName, out SkeletonBoneTransform boneLocal) ||
                IsStaleRecord(record))
            {
                return false;
            }

            SkeletonBoneWorldTransform resolved = SkeletonBoneWorldTransform.FromHostMatrix(in boneLocal, in hostMatrix);
            if (!resolved.IsFinite) return false;

            worldTransform = resolved;
            return true;
        }

        internal virtual bool TryGetHostMatrixAndFacing(out Matrix4x4 worldMatrix, out Rot4 renderFacing)
        {
            renderFacing = parent != null ? parent.Rotation : Rot4.South;
            return TryGetHostMatrix(out worldMatrix);
        }

        internal bool IsStaleRecord(SkeletonHostRecord record)
        {
            return record == null || !ReferenceEquals(hostRecord, record) || record.IsDisposed || IsDestroyed;
        }

        internal bool IsStaleCommit(int expectedCommitSerial, SkeletonHostRecord targetModel)
        {
            return commitSerial != expectedCommitSerial ||
                !ReferenceEquals(hostRecord, targetModel) ||
                targetModel.IsDisposed ||
                IsDestroyed ||
                isReleasing;
        }

        public bool TriggerAction(string actionId)
        {
            return TriggerAction(new SkeletonAction(actionId));
        }

        public bool TriggerAction(in SkeletonAction action)
        {
            if (!UnityData.IsInMainThread || EnsureAnimator() == null || behaviorRunner == null) return false;

            return behaviorRunner.TriggerAction(in action);
        }

        public bool SetSkin(string skinName)
        {
            if (!state.SetSkin(skinName)) return false;
            OnAppearanceChanged();
            return true;
        }

        public bool SetOverlaySkin(string layerKey, string skinName)
        {
            return SetOverlaySkin(layerKey, skinName, 0);
        }

        public bool SetOverlaySkin(string layerKey, string skinName, int order)
        {
            if (!state.SetOverlaySkin(layerKey, skinName, order)) return false;
            OnAppearanceChanged();
            return true;
        }

        public bool ClearOverlaySkin(string layerKey)
        {
            if (!state.ClearOverlaySkin(layerKey)) return false;
            OnAppearanceChanged();
            return true;
        }

        public string GetOverlaySkin(string layerKey)
        {
            return HasLiveAnimator() ? hostRecord.Animator.GetOverlaySkin(layerKey) : state.GetOverlaySkin(layerKey);
        }

        public void GetOverlaySkinLayers(List<OverlaySkinLayer> results)
        {
            if (HasLiveAnimator())
            {
                hostRecord.Animator.GetOverlaySkinLayers(results);
                return;
            }
            state.GetOverlaySkinLayers(results);
        }

        public bool SetAttachment(string slotName, string attachmentName)
        {
            if (!state.SetAttachment(slotName, attachmentName)) return false;
            OnAppearanceChanged();
            return true;
        }

        public bool SetSlotColor(string slotName, Color color)
        {
            if (!state.SetSlotColor(slotName, color)) return false;
            OnAppearanceChanged();
            return true;
        }

        public bool ClearSlotColor(string slotName)
        {
            if (!state.ClearSlotColor(slotName)) return false;
            OnAppearanceChanged();
            return true;
        }

        public bool SetTimeScale(float value)
        {
            return state.SetTimeScale(value);
        }

        public bool SetColor(Color value)
        {
            if (!state.SetColor(value)) return false;
            OnAppearanceChanged();
            return true;
        }

        public bool SetFlipX(bool value)
        {
            if (!state.SetFlipX(value)) return false;
            OnFlipChanged();
            return true;
        }

        public bool SetMapEffect(SkeletonRenderEffect effect)
        {
            return state.SetMapEffect(effect);
        }

        public void ClearMapEffect()
        {
            state.ClearMapEffect();
        }

        public float PhysicsWind => Animator != null && !Animator.IsDisposed ? Animator.PhysicsWind : 0f;

        public float PhysicsGravity => Animator != null && !Animator.IsDisposed ? Animator.PhysicsGravity : 0f;

        public float PhysicsMixScale => Animator != null && !Animator.IsDisposed ? Animator.PhysicsMixScale : 1f;

        public void PhysicsTranslate(Vector2 delta)
        {
            if (UnityData.IsInMainThread)
            {
                EnsureAnimator()?.PhysicsTranslate(delta);
            }
        }

        public void PhysicsRotate(Vector2 center, float degrees)
        {
            if (UnityData.IsInMainThread)
            {
                EnsureAnimator()?.PhysicsRotate(center, degrees);
            }
        }

        public void ResetPhysics()
        {
            if (UnityData.IsInMainThread)
            {
                EnsureAnimator()?.ResetPhysics();
            }
        }

        public void SetPhysicsWind(float windOffset)
        {
            if (UnityData.IsInMainThread)
            {
                EnsureAnimator()?.SetPhysicsWind(windOffset);
            }
        }

        public void SetPhysicsGravity(float gravityOffset)
        {
            if (UnityData.IsInMainThread)
            {
                EnsureAnimator()?.SetPhysicsGravity(gravityOffset);
            }
        }

        public void SetPhysicsMixScale(float mixScale)
        {
            if (UnityData.IsInMainThread)
            {
                EnsureAnimator()?.SetPhysicsMixScale(mixScale);
            }
        }

        protected virtual void OnTrackChanged(int track)
        {
        }

        protected virtual void OnAppearanceChanged()
        {
        }

        protected virtual void OnFlipChanged()
        {
            OnAppearanceChanged();
        }

        internal SkeletonAnimatorBase EnsureAnimator()
        {
            if (hostRecord != null || initFailed || IsDestroyed || isReleasing || detachDepth > 0 || !UnityData.IsInMainThread)
            {
                return Animator;
            }

            SpineSkeletonDef def = ActiveSkeletonDef;
            if (def == null) return null;

            if (!HasValidHost)
            {
                initFailed = true;
                return null;
            }

            if (!IsPrimaryOwnerForChannel())
            {
                Log.ErrorOnce(
                    $"[SpriteEvo] Duplicate channel '{Channel}' on Thing {parent.ThingID}; channel is already owned by the first component.",
                    Gen.HashCombine(parent.thingIDNumber, Channel.GetHashCode()));
                initFailed = true;
                return null;
            }

            int expectedCommitSerial = commitSerial;
            int generation = EvoRuntime.Hosts.SceneGeneration;
            string variantId = EnsureVariantSelected(def);
            if (!TryCreateCandidate(def, variantId, out SkeletonHostRecord nextModel))
            {
                if (commitSerial == expectedCommitSerial && generation == EvoRuntime.Hosts.SceneGeneration) initFailed = true;
                return null;
            }

            if (commitSerial != expectedCommitSerial || generation != EvoRuntime.Hosts.SceneGeneration || IsDestroyed || isReleasing)
            {
                nextModel.Dispose();
                return null;
            }

            int committedSerial = ++commitSerial;
            hostRecord = nextModel;
            if (!CommitAndBindRecord(nextModel, def, variantId, committedSerial, true)) return null;
            return Animator;
        }

        bool CommitAndBindRecord(SkeletonHostRecord nextModel, SpineSkeletonDef def, string variantId, int committedSerial, bool unregisterOnFailure)
        {
            bool bound = false;
            try
            {
                if (IsStaleCommit(committedSerial, nextModel) || !CommitRecord(nextModel)) return false;
                BindCreatedRecord(nextModel, def, variantId, committedSerial);
                bound = !IsStaleCommit(committedSerial, nextModel) && nextModel.Handle.IsActive;
                return bound;
            }
            finally
            {
                if (!bound && ReferenceEquals(hostRecord, nextModel))
                {
                    initFailed = true;
                    ReleaseInstance(unregisterOnFailure);
                }
            }
        }

        internal string EnsureVariantSelected(SpineSkeletonDef def)
        {
            if (def == null)
            {
                state.activeVariantId = null;
                state.initialVariantResolved = false;
                return null;
            }

            if (!def.HasVariants)
            {
                state.activeVariantId = null;
                state.initialVariantResolved = true;
                return null;
            }

            // Pawn 仍在 PawnGenerator 构建中时性别/年龄/基因尚未完整，不提前锁死隐式变体。
            if (!state.initialVariantResolved &&
                string.IsNullOrEmpty(state.activeVariantId) &&
                parent is Pawn pawn &&
                PawnGenerator.IsBeingGenerated(pawn))
            {
                return null;
            }

            if (state.initialVariantResolved && string.IsNullOrEmpty(state.activeVariantId))
            {
                return null;
            }

            string previousVariantId = state.activeVariantId;
            string selectedId = def.EnsureVariantSelected(ref state.activeVariantId, parent);
            state.initialVariantResolved = true;
            if (selectedId != previousVariantId && hostRecord == null)
            {
                state.ApplyVariantBeforeCreate(def, selectedId, true);
            }
            return selectedId;
        }

        internal void Notify_AnimationCompleted(int track, string animationName)
        {
            int serial = commitSerial;
            Action<int, string> handlers = state.completedHandlers;
            behaviorRunner?.NotifyAnimationCompleted(track, animationName);
            if (commitSerial != serial || IsDestroyed || isReleasing) return;

            SafeEventDispatch.Invoke(
                handlers,
                nameof(CompSkeletonBase),
                track,
                animationName,
                (Self: this, Serial: serial),
                static state => !state.Self.IsDestroyed && !state.Self.isReleasing && state.Self.commitSerial == state.Serial);
        }

        internal void Notify_AnimationEvent(int track, string eventName)
        {
            if (IsDestroyed || isReleasing) return;

            int serial = commitSerial;
            SafeEventDispatch.Invoke(
                state.eventHandlers,
                nameof(CompSkeletonBase),
                track,
                eventName,
                (Self: this, Serial: serial),
                static state => !state.Self.IsDestroyed && !state.Self.isReleasing && state.Self.commitSerial == state.Serial);
        }

        internal void Notify_AnimationEventData(SkeletonEventData eventData)
        {
            int serial = commitSerial;
            Action<SkeletonEventData> handlers = state.eventDataHandlers;
            behaviorRunner?.NotifyAnimationEvent(in eventData);
            if (commitSerial != serial || IsDestroyed || isReleasing) return;

            SafeEventDispatch.Invoke(
                handlers,
                nameof(CompSkeletonBase),
                in eventData,
                (Self: this, Serial: serial),
                static state => !state.Self.IsDestroyed && !state.Self.isReleasing && state.Self.commitSerial == state.Serial);
        }

        internal void DetachBehaviorsAndEvents(BehaviorRunner runner, SkeletonHostRecord currentModel)
        {
            detachDepth++;
            try
            {
                try
                {
                    currentModel?.Handle.MarkDisposed();
                }
                finally
                {
                    if (currentModel != null)
                    {
                        currentModel.Animator.AnimationCompleted -= Notify_AnimationCompleted;
                        currentModel.Animator.AnimationEvent -= Notify_AnimationEvent;
                        currentModel.Animator.AnimationEventData -= Notify_AnimationEventData;
                    }
                    try
                    {
                        SkeletonControllerExtensions.CancelWaitersForController(this);
                    }
                    finally
                    {
                        runner?.Detach();
                    }
                }
            }
            finally
            {
                detachDepth--;
            }
        }

        private protected void FinalizeCreatedRecord(
            SkeletonHostRecord targetModel,
            SpineSkeletonDef def,
            string variantId,
            int expectedCommitSerial,
            bool restoredFromSave,
            SkeletonHostKind hostKind,
            Pawn pawn,
            Rot4 initialFacing)
        {
            PostSkeletonSetup(targetModel.Animator, def, variantId, restoredFromSave);
            if (IsStaleCommit(expectedCommitSerial, targetModel)) return;

            targetModel.Animator.AnimationCompleted += Notify_AnimationCompleted;
            targetModel.Animator.AnimationEvent += Notify_AnimationEvent;
            targetModel.Animator.AnimationEventData += Notify_AnimationEventData;
            BehaviorRunner candidateRunner = BehaviorRunner.TryCreate(
                new BehaviorContext(this, def, variantId, hostKind, pawn, parent, Channel, restoredFromSave, initialFacing),
                def.behaviors);
            if (IsStaleCommit(expectedCommitSerial, targetModel)) return;

            behaviorRunner = candidateRunner;
            candidateRunner?.Attach();
            if (!IsStaleCommit(expectedCommitSerial, targetModel))
            {
                targetModel.ActivateHandle();
            }
        }

        internal abstract bool TryGetHostMatrix(out Matrix4x4 worldMatrix);

        internal abstract bool HasValidHost { get; }

        internal abstract bool IsPrimaryOwnerForChannel();

        internal abstract bool TryCreateCandidate(SpineSkeletonDef def, string variantId, out SkeletonHostRecord record);

        internal abstract bool CommitRecord(SkeletonHostRecord record);

        internal abstract void BindCreatedRecord(SkeletonHostRecord targetModel, SpineSkeletonDef def, string variantId, int expectedCommitSerial);

        internal abstract void PrepareVariantAnimator(SkeletonAnimatorBase previousAnimator, SkeletonAnimatorBase nextAnimator, SpineSkeletonDef def, string variantId, SkeletonCompState.VariantAppearance prepared);

        internal abstract void ReleaseInstance(bool unregister);

        internal abstract void ResetHostDrawState();

        protected virtual void RefreshHostGraphics()
        {
        }

        internal virtual void DisposePreviousAnimator(SkeletonAnimatorBase previousAnimator)
        {
            previousAnimator?.Dispose();
        }

        protected virtual void OnVariantChanged(bool animatorSwapped)
        {
        }
    }
}
