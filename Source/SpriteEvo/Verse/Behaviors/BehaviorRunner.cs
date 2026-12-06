using SpriteEvo.Runtime;
using System;
using System.Collections.Generic;
using Verse;

namespace SpriteEvo.Behaviors
{
    public class BehaviorRunner
    {
        public enum RunnerState : byte
        {
            Pending,
            Attaching,
            Attached,
            Detaching,
            Detached
        }

        readonly struct BehaviorEntry
        {
            public readonly SkeletonBehavior Behavior;
            public readonly BehaviorContext Context;

            public BehaviorEntry(SkeletonBehavior behavior, BehaviorContext context)
            {
                Behavior = behavior;
                Context = context;
            }
        }

        const int MaxActionDepth = 8;

        static readonly List<Func<BehaviorContext, SkeletonBehavior>> globalProviders = [];

        readonly BehaviorContext context;
        readonly List<BehaviorEntry> activeBehaviors;
        List<SkeletonBehavior> pendingBehaviors;
        RunnerState state;
        int actionDepth;
        int facingGeneration;
        int variantGeneration;

        internal static bool HasGlobalProviders => globalProviders.Count > 0;

        internal static void RegisterGlobalProvider(Func<BehaviorContext, SkeletonBehavior> provider)
        {
            if (provider != null && !globalProviders.Contains(provider))
            {
                globalProviders.Add(provider);
            }
        }

        internal static void UnregisterGlobalProvider(Func<BehaviorContext, SkeletonBehavior> provider)
        {
            if (provider != null)
            {
                globalProviders.Remove(provider);
            }
        }

        public static BehaviorRunner TryCreate(BehaviorContext ctx, IReadOnlyList<SkeletonBehavior> templates)
        {
            bool hasTemplates = templates != null && templates.Count > 0;
            if (!hasTemplates && globalProviders.Count == 0) return null;

            BehaviorRunner runner = new(ctx, templates);
            return runner.pendingBehaviors.Count > 0 ? runner : null;
        }

        bool IsDispatchReady
        {
            get
            {
                return state is RunnerState.Attaching or RunnerState.Attached;
            }
        }

        internal BehaviorRunner(BehaviorContext ctx, IReadOnlyList<SkeletonBehavior> templates)
        {
            this.context = ctx;
            int templateCount = templates == null ? 0 : templates.Count;
            int totalCapacity = templateCount + globalProviders.Count;
            pendingBehaviors = new(totalCapacity);
            activeBehaviors = new(totalCapacity);
            for (int index = 0; index < templateCount; index++)
            {
                SkeletonBehavior template = templates[index];
                if (template == null) continue;

                try
                {
                    SkeletonBehavior instance = template.CreateInstance();
                    if (instance != null)
                    {
                        pendingBehaviors.Add(instance);
                    }
                }
                catch (Exception exception)
                {
                    LogException("CreateInstance", template, exception);
                }
            }

            if (globalProviders.Count > 0)
            {
                Func<BehaviorContext, SkeletonBehavior>[] providersCopy = globalProviders.ToArray();
                for (int index = 0; index < providersCopy.Length; index++)
                {
                    Func<BehaviorContext, SkeletonBehavior> provider = providersCopy[index];
                    try
                    {
                        // 此时尚未绑定行为；异步任务须在 OnAttach 中启动。
                        SkeletonBehavior injected = provider(ctx);
                        if (injected != null)
                        {
                            pendingBehaviors.Add(injected);
                        }
                    }
                    catch (Exception exception)
                    {
                        string providerName = provider.Method.DeclaringType?.FullName ?? "<unknown>";
                        int key = Gen.HashCombine(providerName.GetHashCode(), provider.Method.Name.GetHashCode());
                        Log.ErrorOnce($"[SpriteEvo] Exception in global behavior provider '{providerName}.{provider.Method.Name}': {exception}", key);
                    }
                }
            }
        }

        public void Attach()
        {
            if (state != RunnerState.Pending) return;

            state = RunnerState.Attaching;
            List<SkeletonBehavior> pending = pendingBehaviors;
            pendingBehaviors = null;
            if (pending != null)
            {
                for (int index = 0; index < pending.Count; index++)
                {
                    if (state != RunnerState.Attaching) break;

                    SkeletonBehavior behavior = pending[index];
                    if (!behavior.TryBeginAttach())
                    {
                        Log.Error($"[SpriteEvo] Behavior '{behavior.GetType().FullName}' is already attached; the factory must return a separate instance.");
                        continue;
                    }
                    BehaviorContext behaviorContext = context.Bind(behavior);
                    bool attachSucceeded = false;
                    try
                    {
                        behavior.OnAttach(behaviorContext);
                        attachSucceeded = true;
                    }
                    catch (Exception exception)
                    {
                        LogException("OnAttach", behavior, exception);
                    }

                    if (attachSucceeded && state == RunnerState.Attaching)
                    {
                        activeBehaviors.Add(new BehaviorEntry(behavior, behaviorContext));
                    }
                    else
                    {
                        TryDetachBehavior(behavior, behaviorContext);
                    }
                }
            }

            if (state == RunnerState.Attaching)
            {
                state = RunnerState.Attached;
            }
        }

        public void Tick(float deltaSeconds)
        {
            if (!IsDispatchReady || !float.IsFinite(deltaSeconds) || deltaSeconds < 0f) return;

            for (int index = 0; index < activeBehaviors.Count && IsDispatchReady; index++)
            {
                BehaviorEntry entry = activeBehaviors[index];
                try
                {
                    // 先推进既定等待，再执行 OnTick；避免 OnTick 内登记的 NextTick 在同一次更新里提前醒来。
                    entry.Behavior.TaskHost?.Tick(deltaSeconds);
                    if (IsDispatchReady)
                    {
                        entry.Behavior.OnTick(entry.Context, deltaSeconds);
                    }
                }
                catch (Exception exception)
                {
                    LogException("OnTick", entry.Behavior, exception);
                }
            }
        }

        public void NotifyAnimationCompleted(int track, string animationName)
        {
            if (!IsDispatchReady) return;

            for (int index = 0; index < activeBehaviors.Count && IsDispatchReady; index++)
            {
                BehaviorEntry entry = activeBehaviors[index];
                try
                {
                    entry.Behavior.OnAnimationCompleted(entry.Context, track, animationName);
                }
                catch (Exception exception)
                {
                    LogException("OnAnimationCompleted", entry.Behavior, exception);
                }
                try
                {
                    if (IsDispatchReady)
                    {
                        entry.Behavior.TaskHost?.NotifyAnimationCompleted(track, animationName);
                    }
                }
                catch (Exception exception)
                {
                    LogException("TaskHost.NotifyAnimationCompleted", entry.Behavior, exception);
                }
            }
        }

        public void NotifyAnimationEvent(in SkeletonEventData eventData)
        {
            if (!IsDispatchReady) return;

            for (int index = 0; index < activeBehaviors.Count && IsDispatchReady; index++)
            {
                BehaviorEntry entry = activeBehaviors[index];
                try
                {
                    entry.Behavior.OnAnimationEvent(entry.Context, in eventData);
                }
                catch (Exception exception)
                {
                    LogException("OnAnimationEvent", entry.Behavior, exception);
                }
                try
                {
                    if (IsDispatchReady)
                    {
                        entry.Behavior.TaskHost?.NotifyAnimationEvent(in eventData);
                    }
                }
                catch (Exception exception)
                {
                    LogException("TaskHost.NotifyAnimationEvent", entry.Behavior, exception);
                }
            }
        }

        public void NotifyFacingChanged(Rot4 facing)
        {
            if (!IsDispatchReady || context.Facing == facing) return;

            int generation = ++facingGeneration;
            context.Facing = facing;
            for (int index = 0; index < activeBehaviors.Count; index++)
            {
                activeBehaviors[index].Context.Facing = facing;
            }
            for (int index = 0; index < activeBehaviors.Count && IsDispatchReady && facingGeneration == generation; index++)
            {
                BehaviorEntry entry = activeBehaviors[index];
                try
                {
                    entry.Behavior.OnFacingChanged(entry.Context, facing);
                }
                catch (Exception exception)
                {
                    LogException("OnFacingChanged", entry.Behavior, exception);
                }
            }
        }

        public void NotifyVariantChanged(string previousVariantId, string currentVariantId)
        {
            if (!IsDispatchReady) return;

            int generation = ++variantGeneration;
            context.VariantId = currentVariantId;
            // 先同步全部上下文再逐项回调；若某个回调内同步切到更新的变体，外层代数失效即刻停止广播旧值。
            for (int index = 0; index < activeBehaviors.Count; index++)
            {
                activeBehaviors[index].Context.VariantId = currentVariantId;
            }
            for (int index = 0; index < activeBehaviors.Count && IsDispatchReady && variantGeneration == generation; index++)
            {
                BehaviorEntry entry = activeBehaviors[index];
                try
                {
                    entry.Behavior.OnVariantChanged(entry.Context, previousVariantId, currentVariantId);
                }
                catch (Exception exception)
                {
                    LogException("OnVariantChanged", entry.Behavior, exception);
                }
            }
        }

        public bool TriggerAction(in SkeletonAction action)
        {
            if (!IsDispatchReady || string.IsNullOrEmpty(action.Id)) return false;

            if (actionDepth >= MaxActionDepth)
            {
                string defName = context.Def != null ? context.Def.defName : "<unknown>";
                Log.ErrorOnce(
                    $"[SpriteEvo] TriggerAction('{action.Id}') on '{defName}' exceeded maximum recursion depth ({MaxActionDepth}); dispatch aborted.",
                    Gen.HashCombine(defName.GetHashCode(), action.Id.GetHashCode()));
                return false;
            }

            bool handled = false;
            actionDepth++;
            try
            {
                for (int index = 0; index < activeBehaviors.Count && IsDispatchReady; index++)
                {
                    BehaviorEntry entry = activeBehaviors[index];
                    try
                    {
                        if (entry.Behavior.OnAction(entry.Context, in action))
                        {
                            handled = true;
                        }
                    }
                    catch (Exception exception)
                    {
                        LogException("OnAction", entry.Behavior, exception);
                    }
                    try
                    {
                        if (IsDispatchReady && entry.Behavior.TaskHost != null && entry.Behavior.TaskHost.NotifyAction(in action))
                        {
                            handled = true;
                        }
                    }
                    catch (Exception exception)
                    {
                        LogException("TaskHost.NotifyAction", entry.Behavior, exception);
                    }
                }
            }
            finally
            {
                actionDepth--;
            }

            return handled;
        }

        public void Detach()
        {
            if (state is RunnerState.Detaching or RunnerState.Detached) return;

            state = RunnerState.Detaching;
            for (int index = activeBehaviors.Count - 1; index >= 0; index--)
            {
                BehaviorEntry entry = activeBehaviors[index];
                TryDetachBehavior(entry.Behavior, entry.Context);
            }

            activeBehaviors.Clear();
            pendingBehaviors = null;
            state = RunnerState.Detached;
        }

        void TryDetachBehavior(SkeletonBehavior behavior, BehaviorContext behaviorContext)
        {
            try
            {
                behavior.InternalCancelTasks();
            }
            catch (Exception exception)
            {
                LogException("CancelTasks", behavior, exception);
            }
            try
            {
                behavior.OnDetach(behaviorContext);
            }
            catch (Exception exception)
            {
                LogException("OnDetach", behavior, exception);
            }
            finally
            {
                behavior.InternalDisposeTasks();
            }
        }

        void LogException(string stage, SkeletonBehavior behavior, Exception exception)
        {
            string defName = context.Def != null ? context.Def.defName : "<unknown>";
            string behaviorName = behavior != null ? behavior.GetType().FullName : "<null>";
            int key = Gen.HashCombine(defName.GetHashCode(), Gen.HashCombine(behaviorName.GetHashCode(), stage.GetHashCode()));
            Log.ErrorOnce($"[SpriteEvo] Exception in behavior '{behaviorName}' during {stage} on '{defName}': {exception}", key);
        }
    }
}
