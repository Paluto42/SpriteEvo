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
        static readonly List<BehaviorRunner> activeGameTickRunners = [];
        static readonly List<BehaviorRunner> gameTickScratch = [];
        static bool dispatchingGameTick;

        readonly BehaviorContext context;
        readonly List<BehaviorEntry> activeBehaviors;
        List<BehaviorEntry> gameTickBehaviors;
        List<SkeletonBehavior> pendingBehaviors;
        RunnerState state;
        int gameTickRegistryIndex = -1;
        int actionDepth;
        int facingGeneration;
        int variantGeneration;

        internal static int ActiveGameTickRunnerCount => activeGameTickRunners.Count;

        internal static void ClearActiveGameTickRunners()
        {
            for (int index = 0; index < activeGameTickRunners.Count; index++)
            {
                activeGameTickRunners[index].gameTickRegistryIndex = -1;
            }
            activeGameTickRunners.Clear();
            if (!dispatchingGameTick)
            {
                gameTickScratch.Clear();
            }
        }

        internal static void DispatchGameTick()
        {
            if (activeGameTickRunners.Count == 0) return;

            if (dispatchingGameTick)
            {
                // 防御重入：嵌套触发时使用独立快照，避免篡改外层复用的遍历缓冲。
                List<BehaviorRunner> nestedSnapshot = [.. activeGameTickRunners];
                for (int index = 0; index < nestedSnapshot.Count; index++)
                {
                    nestedSnapshot[index].GameTick();
                }
                return;
            }

            dispatchingGameTick = true;
            gameTickScratch.Clear();
            gameTickScratch.AddRange(activeGameTickRunners);
            try
            {
                for (int index = 0; index < gameTickScratch.Count; index++)
                {
                    gameTickScratch[index].GameTick();
                }
            }
            finally
            {
                gameTickScratch.Clear();
                dispatchingGameTick = false;
            }
        }

        static bool IsMapHostKind(SkeletonHostKind hostKind)
        {
            return hostKind is SkeletonHostKind.MapPawn or SkeletonHostKind.MapThing or SkeletonHostKind.MapEffect;
        }

        static void RegisterGameTickRunner(BehaviorRunner runner)
        {
            if (runner.gameTickRegistryIndex >= 0) return;

            runner.gameTickRegistryIndex = activeGameTickRunners.Count;
            activeGameTickRunners.Add(runner);
        }

        static void UnregisterGameTickRunner(BehaviorRunner runner)
        {
            int index = runner.gameTickRegistryIndex;
            if (index < 0) return;

            int lastIndex = activeGameTickRunners.Count - 1;
            if (index != lastIndex)
            {
                BehaviorRunner swapped = activeGameTickRunners[lastIndex];
                activeGameTickRunners[index] = swapped;
                swapped.gameTickRegistryIndex = index;
            }
            activeGameTickRunners.RemoveAt(lastIndex);
            runner.gameTickRegistryIndex = -1;
        }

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
            bool canReceiveGameTick = IsMapHostKind(context.HostKind);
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
                        BehaviorEntry entry = new(behavior, behaviorContext);
                        activeBehaviors.Add(entry);
                        if (canReceiveGameTick && behavior.OverridesGameTick)
                        {
                            gameTickBehaviors ??= [];
                            gameTickBehaviors.Add(entry);
                        }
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
                if (gameTickBehaviors != null && gameTickBehaviors.Count > 0)
                {
                    RegisterGameTickRunner(this);
                }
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

            // 固定本次事件所属的变体代数；若任意行为在回调内切换变体，立即中止旧骨架事件向后续行为或新等待传播。
            int expectedVariant = variantGeneration;
            for (int index = 0; index < activeBehaviors.Count && IsDispatchReady && variantGeneration == expectedVariant; index++)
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
                    if (IsDispatchReady && variantGeneration == expectedVariant)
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

            int expectedVariant = variantGeneration;
            for (int index = 0; index < activeBehaviors.Count && IsDispatchReady && variantGeneration == expectedVariant; index++)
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
                    if (IsDispatchReady && variantGeneration == expectedVariant)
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
            // 同宿主行为共享一份宿主上下文数据，此处更新后所有行为即时读到新变体；若回调内同步切到更新变体则立即停止广播旧值。
            context.VariantId = currentVariantId;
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

        void GameTick()
        {
            if (!IsDispatchReady || gameTickBehaviors == null || gameTickBehaviors.Count == 0 || !IsHostEligibleForGameTick())
            {
                return;
            }

            // 固定本次逻辑 Tick 所属的变体代数；若回调内切变体、离图或销毁宿主，立即中止后续行为分发。
            int expectedVariant = variantGeneration;
            for (int index = 0; index < gameTickBehaviors.Count && IsDispatchReady && variantGeneration == expectedVariant; index++)
            {
                if (index > 0 && !IsHostEligibleForGameTick()) break;

                BehaviorEntry entry = gameTickBehaviors[index];
                try
                {
                    entry.Behavior.OnGameTick(entry.Context);
                }
                catch (Exception exception)
                {
                    LogException("OnGameTick", entry.Behavior, exception);
                }
            }
        }

        bool IsHostEligibleForGameTick()
        {
            if (context.Controller is CompSkeletonBase comp)
            {
                if (comp.IsDestroyed || comp.isReleasing || !ReferenceEquals(comp.behaviorRunner, this)) return false;
            }
            else if (context.Controller is Mote_Skeleton mote)
            {
                if (mote.IsReleased) return false;
            }

            switch (context.HostKind)
            {
                case SkeletonHostKind.MapPawn:
                    Pawn pawn = context.Pawn ?? context.Thing as Pawn;
                    return pawn != null && pawn.Spawned && !pawn.Suspended && !pawn.Destroyed && !pawn.Dead;

                case SkeletonHostKind.MapThing:
                case SkeletonHostKind.MapEffect:
                    Thing thing = context.Thing;
                    return thing != null && thing.Spawned && !thing.Suspended && !thing.Destroyed;

                default:
                    return false;
            }
        }

        public void Detach()
        {
            if (state is RunnerState.Detaching or RunnerState.Detached) return;

            state = RunnerState.Detaching;
            UnregisterGameTickRunner(this);
            for (int index = activeBehaviors.Count - 1; index >= 0; index--)
            {
                BehaviorEntry entry = activeBehaviors[index];
                TryDetachBehavior(entry.Behavior, entry.Context);
            }

            activeBehaviors.Clear();
            gameTickBehaviors?.Clear();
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
