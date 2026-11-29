using SpriteEvo.Runtime;
using SpriteEvo.Threading;
using System;
using System.Collections.Generic;
using System.Threading;
using Verse;

namespace SpriteEvo.Behaviors
{
    public abstract class SkeletonBehavior
    {
        BehaviorTaskHost taskHost;
        bool isDetached;

        protected CancellationToken DetachToken
        {
            get
            {
                if (isDetached) return new CancellationToken(true);
                return GetOrCreateTaskHost().DetachToken;
            }
        }

        // 默认使用浅拷贝，子类可变集合须在 OnAttach 初始化或覆写本方法。
        public virtual SkeletonBehavior CreateInstance()
        {
            SkeletonBehavior clone = (SkeletonBehavior)MemberwiseClone();
            clone.taskHost = null;
            clone.isDetached = false;
            return clone;
        }

        public virtual void OnAttach(BehaviorContext ctx)
        {
        }

        public virtual void OnTick(BehaviorContext ctx, float deltaSeconds)
        {
        }

        public virtual void OnAnimationCompleted(BehaviorContext ctx, int track, string animationName)
        {
        }

        public virtual void OnAnimationEvent(BehaviorContext ctx, in SkeletonEventData eventData)
        {
        }

        public virtual void OnFacingChanged(BehaviorContext ctx, Rot4 facing)
        {
        }

        public virtual void OnVariantChanged(BehaviorContext ctx, string previousVariantId, string currentVariantId)
        {
        }

        public virtual bool OnAction(BehaviorContext ctx, in SkeletonAction action)
        {
            return false;
        }

        public virtual void OnDetach(BehaviorContext ctx)
        {
        }

        public virtual IEnumerable<string> ConfigErrors(SkeletonDefBase parentDef)
        {
            yield break;
        }

        protected EvoTask NextTick()
        {
            return NextTick(CancellationToken.None);
        }

        protected EvoTask NextTick(CancellationToken cancellationToken)
        {
            if (isDetached) return EvoTask.FromCanceled(DetachToken);

            return GetOrCreateTaskHost().NextTick(cancellationToken);
        }

        protected EvoTask Delay(float seconds)
        {
            return Delay(seconds, CancellationToken.None);
        }

        protected EvoTask Delay(float seconds, CancellationToken cancellationToken)
        {
            if (isDetached) return EvoTask.FromCanceled(DetachToken);

            return GetOrCreateTaskHost().Delay(seconds, cancellationToken);
        }

        protected EvoTask Delay(EvoTaskState state, string timerKey, float defaultSeconds)
        {
            return Delay(state, timerKey, defaultSeconds, CancellationToken.None);
        }

        protected EvoTask Delay(EvoTaskState state, string timerKey, float defaultSeconds, CancellationToken cancellationToken)
        {
            if (isDetached) return EvoTask.FromCanceled(DetachToken);

            return GetOrCreateTaskHost().Delay(state, timerKey, defaultSeconds, cancellationToken);
        }

        protected EvoTask WaitComplete(int track)
        {
            return WaitComplete(track, null, CancellationToken.None);
        }

        protected EvoTask WaitComplete(int track, CancellationToken cancellationToken)
        {
            return WaitComplete(track, null, cancellationToken);
        }

        protected EvoTask WaitComplete(int track, string animationName)
        {
            return WaitComplete(track, animationName, CancellationToken.None);
        }

        protected EvoTask WaitComplete(int track, string animationName, CancellationToken cancellationToken)
        {
            if (isDetached) return EvoTask.FromCanceled(DetachToken);

            return GetOrCreateTaskHost().WaitComplete(track, animationName, cancellationToken);
        }

        protected EvoTask<SkeletonEventData> WaitEvent(string eventName)
        {
            return WaitEvent(eventName, CancellationToken.None);
        }

        protected EvoTask<SkeletonEventData> WaitEvent(string eventName, CancellationToken cancellationToken)
        {
            if (isDetached) return EvoTask.FromCanceled<SkeletonEventData>(DetachToken);

            return GetOrCreateTaskHost().WaitEvent(eventName, cancellationToken);
        }

        protected EvoTask<SkeletonAction> WaitAction(string actionId)
        {
            return WaitAction(actionId, CancellationToken.None);
        }

        protected EvoTask<SkeletonAction> WaitAction(string actionId, CancellationToken cancellationToken)
        {
            if (isDetached) return EvoTask.FromCanceled<SkeletonAction>(DetachToken);

            return GetOrCreateTaskHost().WaitAction(actionId, cancellationToken);
        }

        protected EvoTask WaitUntil(Func<bool> predicate)
        {
            return WaitUntil(predicate, CancellationToken.None);
        }

        protected EvoTask WaitUntil(Func<bool> predicate, CancellationToken cancellationToken)
        {
            if (isDetached) return EvoTask.FromCanceled(DetachToken);

            return GetOrCreateTaskHost().WaitUntil(predicate, cancellationToken);
        }

        internal BehaviorTaskHost TaskHost => taskHost;

        internal void InternalBeginAttach()
        {
            taskHost = null;
            isDetached = false;
        }

        internal void InternalCancelTasks()
        {
            isDetached = true;
            if (taskHost != null)
            {
                taskHost.CancelAll();
            }
        }

        internal void InternalDisposeTasks()
        {
            isDetached = true;
            if (taskHost != null)
            {
                taskHost.Dispose();
                taskHost = null;
            }
        }

        BehaviorTaskHost GetOrCreateTaskHost()
        {
            taskHost ??= new BehaviorTaskHost();
            return taskHost;
        }
    }
}
