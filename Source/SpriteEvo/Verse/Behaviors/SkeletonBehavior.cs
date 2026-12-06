using SpriteEvo.Runtime;
using SpriteEvo.Threading;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using Verse;

namespace SpriteEvo.Behaviors
{
    public abstract class SkeletonBehavior
    {
        static readonly MethodInfo baseOnGameTickMethod = typeof(SkeletonBehavior).GetMethod(
            nameof(OnGameTick),
            BindingFlags.Instance | BindingFlags.Public,
            null,
            [typeof(BehaviorContext)],
            null);
        static readonly ConcurrentDictionary<Type, bool> gameTickOverrideCache = new();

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

        /// <summary>随宿主视觉更新步进触发（地图宿主按 PostTickVisuals 帧聚合步进，特效按 Mote.TimeInterval 步进，UI 按渲染帧步进）；ctx.NextTick / ctx.Delay 跟随本节奏。</summary>
        public virtual void OnTick(BehaviorContext ctx, float deltaSeconds)
        {
        }

        /// <summary>每个游戏逻辑 Tick 末尾触发（仅对已落地且未挂起/未销毁的地图宿主且子类覆写时调度，严格按 1:1 游戏逻辑 Tick 执行，与 EvoTaskVerse 一致；UI 视图不触发，未覆写零额外开销）。</summary>
        public virtual void OnGameTick(BehaviorContext ctx)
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

        internal bool OverridesGameTick
        {
            get
            {
                Type type = GetType();
                if (type == typeof(SkeletonBehavior)) return false;

                return gameTickOverrideCache.GetOrAdd(type, static behaviorType =>
                {
                    MethodInfo method = behaviorType.GetMethod(
                        nameof(OnGameTick),
                        BindingFlags.Instance | BindingFlags.Public,
                        null,
                        [typeof(BehaviorContext)],
                        null);
                    return method != null && method.GetBaseDefinition() == baseOnGameTickMethod && method.DeclaringType != typeof(SkeletonBehavior);
                });
            }
        }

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
