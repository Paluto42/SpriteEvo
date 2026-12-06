using SpriteEvo.Runtime;
using SpriteEvo.Threading;
using System;
using System.Threading;
using Verse;

namespace SpriteEvo.Behaviors
{
    public enum SkeletonHostKind : byte
    {
        MapPawn,
        // 外部 UI 画布视图（CreateExternal），不随切换场景释放，由调用方显式 Dispose。
        ExternalGraphic,
        MapThing,
        // 内嵌 UI 视图（new SkeletonGraphic），随切换场景自动释放。
        Graphic,
        MapEffect
    }

    public class BehaviorContext
    {
        sealed class SharedHostData
        {
            public readonly ISkeletonController Controller;
            public readonly SkeletonDefBase Def;
            public readonly SkeletonHostKind HostKind;
            public readonly Pawn Pawn;
            public readonly Thing Thing;
            public readonly string Channel;
            public readonly bool IsRestoredFromSave;
            public readonly Action<bool> FinishCallback;
            public Rot4 Facing;
            public string VariantId;

            public SharedHostData(
                ISkeletonController controller,
                SkeletonDefBase def,
                string variantId,
                SkeletonHostKind hostKind,
                Pawn pawn,
                Thing thing,
                string channel,
                bool isRestoredFromSave,
                Rot4 facing,
                Action<bool> finishCallback)
            {
                Controller = controller;
                Def = def;
                VariantId = variantId;
                HostKind = hostKind;
                Pawn = pawn;
                Thing = thing ?? pawn;
                Channel = channel ?? (controller is CompSkeletonBase comp ? comp.Channel : null);
                IsRestoredFromSave = isRestoredFromSave;
                Facing = facing;
                FinishCallback = finishCallback;
            }
        }

        readonly SharedHostData shared;
        readonly SkeletonBehavior ownerBehavior;

        public ISkeletonController Controller => shared.Controller;
        public SkeletonDefBase Def => shared.Def;

        public SkeletonHostKind HostKind => shared.HostKind;

        public Pawn Pawn => shared.Pawn;
        public Thing Thing => shared.Thing;

        // 宿主骨骼通道标识（角色与直画骨骼组件为其 Channel，特效与 UI 视图为 null）。
        public string Channel => shared.Channel;

        // 0 号主轨已从组件记录恢复；普通退场后重建也可为真，磁盘读档请查组件的 WasLoadedFromSave。
        public bool IsRestoredFromSave => shared.IsRestoredFromSave;

        public Rot4 Facing
        {
            get => shared.Facing;
            internal set => shared.Facing = value;
        }

        public string VariantId
        {
            get => shared.VariantId;
            internal set => shared.VariantId = value;
        }

        /// <summary>当前行为实例的卸载取消令牌；行为脱离宿主前自动触发。</summary>
        public CancellationToken DetachToken
        {
            get
            {
                if (ownerBehavior == null) return CancellationToken.None;
                return ownerBehavior.InternalDetachToken;
            }
        }

        public void RequestFinish(bool withFadeOut)
        {
            shared.FinishCallback?.Invoke(withFadeOut);
        }

        /// <summary>等待当前骨骼宿主的下一次视觉更新步进（跟随 OnTick 节奏；严格 1:1 游戏逻辑 Tick 请使用 OnGameTick 或 EvoTaskVerse）。</summary>
        public EvoTask NextTick()
        {
            return NextTick(CancellationToken.None);
        }

        /// <summary>等待当前骨骼宿主的下一次视觉更新步进（跟随 OnTick 节奏；严格 1:1 游戏逻辑 Tick 请使用 OnGameTick 或 EvoTaskVerse），支持附加取消令牌。</summary>
        public EvoTask NextTick(CancellationToken cancellationToken)
        {
            if (TryGetUnavailableTask(cancellationToken, out EvoTask unavailable)) return unavailable;

            return ownerBehavior.GetOrCreateTaskHost().NextTick(cancellationToken);
        }

        /// <summary>按当前骨骼宿主的视觉更新推进时间等待指定秒数（跟随 OnTick 节奏；严格 1:1 游戏逻辑 Tick 请使用 EvoTaskVerse），自动跟随宿主生命周期取消。</summary>
        public EvoTask Delay(float seconds)
        {
            return Delay(seconds, CancellationToken.None);
        }

        /// <summary>按当前骨骼宿主的视觉更新推进时间等待指定秒数（跟随 OnTick 节奏；严格 1:1 游戏逻辑 Tick 请使用 EvoTaskVerse），支持附加取消令牌。</summary>
        public EvoTask Delay(float seconds, CancellationToken cancellationToken)
        {
            if (TryGetUnavailableTask(cancellationToken, out EvoTask unavailable)) return unavailable;

            return ownerBehavior.GetOrCreateTaskHost().Delay(seconds, cancellationToken);
        }

        /// <summary>按当前骨骼宿主的视觉更新推进时间延时等待（跟随 OnTick 节奏），并将剩余秒数实时写入状态对象。</summary>
        public EvoTask Delay(EvoTaskState state, string timerKey, float defaultSeconds)
        {
            return Delay(state, timerKey, defaultSeconds, CancellationToken.None);
        }

        /// <summary>按当前骨骼宿主的视觉更新推进时间延时等待（跟随 OnTick 节奏）并写入状态对象，支持附加取消令牌。</summary>
        public EvoTask Delay(EvoTaskState state, string timerKey, float defaultSeconds, CancellationToken cancellationToken)
        {
            if (TryGetUnavailableTask(cancellationToken, out EvoTask unavailable)) return unavailable;

            return ownerBehavior.GetOrCreateTaskHost().Delay(state, timerKey, defaultSeconds, cancellationToken);
        }

        /// <summary>等待当前骨骼指定轨道上任意动画播完。</summary>
        public EvoTask WaitComplete(int track)
        {
            return WaitComplete(track, null, CancellationToken.None);
        }

        /// <summary>等待当前骨骼指定轨道上任意动画播完，支持附加取消令牌。</summary>
        public EvoTask WaitComplete(int track, CancellationToken cancellationToken)
        {
            return WaitComplete(track, null, cancellationToken);
        }

        /// <summary>等待当前骨骼指定轨道上特定名称的动画播完。</summary>
        public EvoTask WaitComplete(int track, string animationName)
        {
            return WaitComplete(track, animationName, CancellationToken.None);
        }

        /// <summary>等待当前骨骼指定轨道上特定名称的动画播完，支持附加取消令牌。</summary>
        public EvoTask WaitComplete(int track, string animationName, CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested) return EvoTask.FromCanceled(cancellationToken);
            ArgumentOutOfRangeException.ThrowIfNegative(track);
            if (TryGetUnavailableTask(cancellationToken, out EvoTask unavailable)) return unavailable;

            return ownerBehavior.GetOrCreateTaskHost().WaitComplete(track, animationName, cancellationToken);
        }

        /// <summary>等待当前骨骼触发指定名称的动画事件帧。</summary>
        public EvoTask<SkeletonEventData> WaitEvent(string eventName)
        {
            return WaitEvent(eventName, CancellationToken.None);
        }

        /// <summary>等待当前骨骼触发指定名称的动画事件帧，支持附加取消令牌。</summary>
        public EvoTask<SkeletonEventData> WaitEvent(string eventName, CancellationToken cancellationToken)
        {
            if (TryGetUnavailableTask(cancellationToken, out EvoTask<SkeletonEventData> unavailable)) return unavailable;

            return ownerBehavior.GetOrCreateTaskHost().WaitEvent(eventName, cancellationToken);
        }

        /// <summary>等待当前骨骼收到指定标识的语义动作。</summary>
        public EvoTask<SkeletonAction> WaitAction(string actionId)
        {
            return WaitAction(actionId, CancellationToken.None);
        }

        /// <summary>等待当前骨骼收到指定标识的语义动作，支持附加取消令牌。</summary>
        public EvoTask<SkeletonAction> WaitAction(string actionId, CancellationToken cancellationToken)
        {
            if (TryGetUnavailableTask(cancellationToken, out EvoTask<SkeletonAction> unavailable)) return unavailable;

            return ownerBehavior.GetOrCreateTaskHost().WaitAction(actionId, cancellationToken);
        }

        /// <summary>按当前骨骼宿主的视觉更新步进轮询等待条件返回 true。</summary>
        public EvoTask WaitUntil(Func<bool> predicate)
        {
            return WaitUntil(predicate, CancellationToken.None);
        }

        /// <summary>按当前骨骼宿主的视觉更新步进轮询等待条件返回 true，支持附加取消令牌。</summary>
        public EvoTask WaitUntil(Func<bool> predicate, CancellationToken cancellationToken)
        {
            if (TryGetUnavailableTask(cancellationToken, out EvoTask unavailable)) return unavailable;

            return ownerBehavior.GetOrCreateTaskHost().WaitUntil(predicate, cancellationToken);
        }

        internal BehaviorContext Bind(SkeletonBehavior behavior)
        {
            return new BehaviorContext(shared, behavior);
        }

        bool TryGetUnavailableTask(CancellationToken cancellationToken, out EvoTask task)
        {
            if (ownerBehavior == null)
            {
                task = EvoTask.FromCanceled(cancellationToken);
                return true;
            }
            if (ownerBehavior.IsDetached)
            {
                task = EvoTask.FromCanceled(ownerBehavior.InternalDetachToken);
                return true;
            }
            task = default;
            return false;
        }

        bool TryGetUnavailableTask<T>(CancellationToken cancellationToken, out EvoTask<T> task)
        {
            if (ownerBehavior == null)
            {
                task = EvoTask.FromCanceled<T>(cancellationToken);
                return true;
            }
            if (ownerBehavior.IsDetached)
            {
                task = EvoTask.FromCanceled<T>(ownerBehavior.InternalDetachToken);
                return true;
            }
            task = default;
            return false;
        }

        public BehaviorContext(
            ISkeletonController controller,
            SkeletonDefBase def,
            SkeletonHostKind hostKind,
            Pawn pawn,
            Thing thing,
            bool isRestoredFromSave,
            Rot4 facing)
            : this(controller, def, null, hostKind, pawn, thing, null, isRestoredFromSave, facing, null)
        {
        }

        public BehaviorContext(
            ISkeletonController controller,
            SkeletonDefBase def,
            string variantId,
            SkeletonHostKind hostKind,
            Pawn pawn,
            Thing thing,
            bool isRestoredFromSave,
            Rot4 facing)
            : this(controller, def, variantId, hostKind, pawn, thing, null, isRestoredFromSave, facing, null)
        {
        }

        public BehaviorContext(
            ISkeletonController controller,
            SkeletonDefBase def,
            string variantId,
            SkeletonHostKind hostKind,
            Pawn pawn,
            Thing thing,
            string channel,
            bool isRestoredFromSave,
            Rot4 facing)
            : this(controller, def, variantId, hostKind, pawn, thing, channel, isRestoredFromSave, facing, null)
        {
        }

        BehaviorContext(SharedHostData shared, SkeletonBehavior ownerBehavior)
        {
            this.shared = shared;
            this.ownerBehavior = ownerBehavior;
        }

        internal BehaviorContext(
            ISkeletonController controller,
            SkeletonDefBase def,
            string variantId,
            SkeletonHostKind hostKind,
            Pawn pawn,
            Thing thing,
            string channel,
            bool isRestoredFromSave,
            Rot4 facing,
            Action<bool> finishCallback)
        {
            shared = new SharedHostData(controller, def, variantId, hostKind, pawn, thing, channel, isRestoredFromSave, facing, finishCallback);
        }
    }
}
