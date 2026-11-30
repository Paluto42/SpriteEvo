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
        bool attached;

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
            clone.attached = false;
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

        internal bool IsDetached => isDetached;

        internal BehaviorTaskHost TaskHost => taskHost;

        internal CancellationToken InternalDetachToken => DetachToken;

        internal bool TryBeginAttach()
        {
            if (attached) return false;
            attached = true;
            isDetached = false;
            return true;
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
            attached = false;
        }

        internal BehaviorTaskHost GetOrCreateTaskHost()
        {
            taskHost ??= new BehaviorTaskHost();
            return taskHost;
        }
    }
}
