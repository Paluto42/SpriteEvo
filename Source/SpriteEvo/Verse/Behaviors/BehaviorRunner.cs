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

        const int MaxActionDepth = 8;

        static readonly List<Func<BehaviorContext, SkeletonBehavior>> globalProviders = [];

        readonly BehaviorContext context;
        readonly List<SkeletonBehavior> activeBehaviors;
        List<SkeletonBehavior> pendingBehaviors;
        RunnerState state;
        int actionDepth;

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
                Func<BehaviorContext, SkeletonBehavior>[] providersSnapshot = globalProviders.ToArray();
                for (int index = 0; index < providersSnapshot.Length; index++)
                {
                    Func<BehaviorContext, SkeletonBehavior> provider = providersSnapshot[index];
                    try
                    {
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
                    bool attachSucceeded = false;
                    try
                    {
                        behavior.InternalBeginAttach();
                        behavior.OnAttach(context);
                        attachSucceeded = true;
                    }
                    catch (Exception exception)
                    {
                        LogException("OnAttach", behavior, exception);
                    }

                    if (attachSucceeded && state == RunnerState.Attaching)
                    {
                        activeBehaviors.Add(behavior);
                    }
                    else
                    {
                        TryDetachBehavior(behavior);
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
                SkeletonBehavior behavior = activeBehaviors[index];
                try
                {
                    behavior.OnTick(context, deltaSeconds);
                    if (IsDispatchReady)
                    {
                        behavior.TaskHost?.Tick(deltaSeconds);
                    }
                }
                catch (Exception exception)
                {
                    LogException("OnTick", behavior, exception);
                }
            }
        }

        public void NotifyAnimationCompleted(int track, string animationName)
        {
            if (!IsDispatchReady) return;

            for (int index = 0; index < activeBehaviors.Count && IsDispatchReady; index++)
            {
                SkeletonBehavior behavior = activeBehaviors[index];
                try
                {
                    behavior.OnAnimationCompleted(context, track, animationName);
                    if (IsDispatchReady)
                    {
                        behavior.TaskHost?.NotifyAnimationCompleted(track, animationName);
                    }
                }
                catch (Exception exception)
                {
                    LogException("OnAnimationCompleted", behavior, exception);
                }
            }
        }

        public void NotifyAnimationEvent(in SkeletonEventData eventData)
        {
            if (!IsDispatchReady) return;

            for (int index = 0; index < activeBehaviors.Count && IsDispatchReady; index++)
            {
                SkeletonBehavior behavior = activeBehaviors[index];
                try
                {
                    behavior.OnAnimationEvent(context, in eventData);
                    if (IsDispatchReady)
                    {
                        behavior.TaskHost?.NotifyAnimationEvent(in eventData);
                    }
                }
                catch (Exception exception)
                {
                    LogException("OnAnimationEvent", behavior, exception);
                }
            }
        }

        public void NotifyFacingChanged(Rot4 facing)
        {
            if (!IsDispatchReady || context.Facing == facing) return;

            context.Facing = facing;
            for (int index = 0; index < activeBehaviors.Count && IsDispatchReady; index++)
            {
                SkeletonBehavior behavior = activeBehaviors[index];
                try
                {
                    behavior.OnFacingChanged(context, facing);
                }
                catch (Exception exception)
                {
                    LogException("OnFacingChanged", behavior, exception);
                }
            }
        }

        public void NotifyVariantChanged(string previousVariantId, string currentVariantId)
        {
            if (!IsDispatchReady) return;

            context.VariantId = currentVariantId;
            for (int index = 0; index < activeBehaviors.Count && IsDispatchReady; index++)
            {
                SkeletonBehavior behavior = activeBehaviors[index];
                try
                {
                    behavior.OnVariantChanged(context, previousVariantId, currentVariantId);
                }
                catch (Exception exception)
                {
                    LogException("OnVariantChanged", behavior, exception);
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
                    SkeletonBehavior behavior = activeBehaviors[index];
                    try
                    {
                        if (behavior.OnAction(context, in action))
                        {
                            handled = true;
                        }

                        if (IsDispatchReady && behavior.TaskHost != null && behavior.TaskHost.NotifyAction(in action))
                        {
                            handled = true;
                        }
                    }
                    catch (Exception exception)
                    {
                        LogException("OnAction", behavior, exception);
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
                TryDetachBehavior(activeBehaviors[index]);
            }

            activeBehaviors.Clear();
            pendingBehaviors = null;
            state = RunnerState.Detached;
        }

        void TryDetachBehavior(SkeletonBehavior behavior)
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
                behavior.OnDetach(context);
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
