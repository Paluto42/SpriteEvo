using System;
using System.Collections.Generic;
using System.Threading;
using Verse;

namespace SpriteEvo.Threading
{
    internal static class EvoTaskVerseRuntime
    {
        const double GameTicksPerSecond = 60.0;
        const float SecondsPerGameTick = 1f / 60f;

        static readonly Lock gameLoopLock = new();
        static readonly List<EvoTaskLoop> retiredGameLoops = [];
        static EvoTaskLoop gameTickLoop;
        static EvoTaskLoop realTimeLoop;
        static bool resettingGameLoop;

        internal static EvoTask DelayTicks(int ticks, CancellationToken cancellationToken)
        {
            EnsureMainThread();
            if (!CanRegisterGameTickWait()) return EvoTask.FromCanceled(cancellationToken);

            return GetOrCreateGameTickLoop().DelayTicks(ticks, cancellationToken);
        }

        internal static EvoTask DelayGameSeconds(float seconds, CancellationToken cancellationToken)
        {
            EnsureMainThread();
            if (!float.IsFinite(seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
            if (!CanRegisterGameTickWait()) return EvoTask.FromCanceled(cancellationToken);
            if (cancellationToken.IsCancellationRequested) return EvoTask.FromCanceled(cancellationToken);
            if (seconds <= 0f) return EvoTask.CompletedTask;

            double scaled = (double)seconds * GameTicksPerSecond;
            long ticks = scaled >= long.MaxValue
                ? long.MaxValue
                : Math.Max(1L, (long)Math.Round(scaled, MidpointRounding.AwayFromZero));
            return GetOrCreateGameTickLoop().DelayTicks(ticks, cancellationToken);
        }

        internal static EvoTask NextTick(CancellationToken cancellationToken)
        {
            EnsureMainThread();
            if (!CanRegisterGameTickWait()) return EvoTask.FromCanceled(cancellationToken);

            return GetOrCreateGameTickLoop().NextTick(cancellationToken);
        }

        internal static EvoTask WaitUntil(Func<bool> predicate, CancellationToken cancellationToken)
        {
            EnsureMainThread();
            if (!CanRegisterGameTickWait()) return EvoTask.FromCanceled(cancellationToken);

            return GetOrCreateGameTickLoop().WaitUntil(predicate, cancellationToken);
        }

        internal static EvoTask DelayRealSeconds(float seconds, CancellationToken cancellationToken)
        {
            EnsureMainThread();
            return GetOrCreateRealTimeLoop().Delay(seconds, cancellationToken);
        }

        internal static EvoTask NextFrame(CancellationToken cancellationToken)
        {
            EnsureMainThread();
            return GetOrCreateRealTimeLoop().NextTick(cancellationToken);
        }

        internal static void BeginGameTick()
        {
            DrainRetiredGameLoops();
            EvoTaskLoop loop;
            using (gameLoopLock.EnterScope())
            {
                loop = gameTickLoop;
            }
            loop?.BeginTick();
        }

        internal static void TickGame()
        {
            DrainRetiredGameLoops();
            EvoTaskLoop loop;
            using (gameLoopLock.EnterScope())
            {
                loop = gameTickLoop;
            }
            if (loop == null || loop.PendingCount == 0) return;

            try
            {
                loop.Tick(SecondsPerGameTick);
            }
            catch (Exception exception)
            {
                Log.Error($"[SpriteEvo] Exception during EvoTask game tick loop: {exception}");
            }
        }

        internal static void DrainGameTickMaintenance()
        {
            DrainRetiredGameLoops();
            EvoTaskLoop loop;
            using (gameLoopLock.EnterScope())
            {
                loop = gameTickLoop;
            }
            if (loop == null || loop.PendingCount == 0) return;

            try
            {
                loop.PumpCancellations();
            }
            catch (Exception exception)
            {
                Log.Error($"[SpriteEvo] Exception while draining EvoTask game cancellations: {exception}");
            }
        }

        internal static void TickRealTime(float deltaSeconds)
        {
            EvoTaskLoop loop = realTimeLoop;
            if (loop == null || loop.PendingCount == 0 || !float.IsFinite(deltaSeconds) || deltaSeconds < 0f)
            {
                return;
            }

            try
            {
                loop.Tick(deltaSeconds);
            }
            catch (Exception exception)
            {
                Log.Error($"[SpriteEvo] Exception during EvoTask real-time frame loop: {exception}");
            }
        }

        // ClearAllMapsAndWorld 可在异步加载线程调用：后台只停用并移入待回收队列，待主线程再安全取消并释放旧循环。
        internal static void ResetGameTick()
        {
            using (gameLoopLock.EnterScope())
            {
                if (gameTickLoop != null)
                {
                    gameTickLoop.RequestStop();
                    retiredGameLoops.Add(gameTickLoop);
                    gameTickLoop = null;
                }
            }

            if (UnityData.IsInMainThread)
            {
                DrainRetiredGameLoops();
            }
        }

        static bool CanRegisterGameTickWait()
        {
            DrainRetiredGameLoops();
            return !resettingGameLoop && Current.Game != null;
        }

        static void DrainRetiredGameLoops()
        {
            if (!UnityData.IsInMainThread || resettingGameLoop) return;

            List<EvoTaskLoop> toDispose = null;
            using (gameLoopLock.EnterScope())
            {
                if (retiredGameLoops.Count == 0) return;

                toDispose = [.. retiredGameLoops];
                retiredGameLoops.Clear();
            }

            resettingGameLoop = true;
            try
            {
                while (true)
                {
                    for (int index = 0; index < toDispose.Count; index++)
                    {
                        try
                        {
                            toDispose[index].Dispose();
                        }
                        catch (Exception exception)
                        {
                            Log.Error($"[SpriteEvo] Exception while resetting EvoTask game tick loop: {exception}");
                        }
                    }

                    using (gameLoopLock.EnterScope())
                    {
                        if (retiredGameLoops.Count == 0) break;

                        toDispose = [.. retiredGameLoops];
                        retiredGameLoops.Clear();
                    }
                }
            }
            finally
            {
                resettingGameLoop = false;
            }
        }

        static EvoTaskLoop GetOrCreateGameTickLoop()
        {
            using (gameLoopLock.EnterScope())
            {
                gameTickLoop ??= new EvoTaskLoop();
                return gameTickLoop;
            }
        }

        static EvoTaskLoop GetOrCreateRealTimeLoop()
        {
            realTimeLoop ??= new EvoTaskLoop();
            return realTimeLoop;
        }

        static void EnsureMainThread()
        {
            if (!UnityData.IsInMainThread)
            {
                throw new InvalidOperationException("EvoTask RimWorld loop waits must start on the main thread.");
            }
        }
    }

    public static class EvoTaskVerseExtensions
    {
        extension(EvoTask)
        {
            /// <summary>按游戏逻辑 Tick 精确等待指定 Tick 数；跟随游戏暂停与倍速，退档或切场景时自动取消。</summary>
            public static EvoTask DelayTicks(int ticks)
            {
                return EvoTaskVerseRuntime.DelayTicks(ticks, CancellationToken.None);
            }

            /// <summary>按游戏逻辑 Tick 精确等待指定 Tick 数，支持附加取消令牌；跟随游戏暂停与倍速，退档或切场景时自动取消。</summary>
            public static EvoTask DelayTicks(int ticks, CancellationToken cancellationToken)
            {
                return EvoTaskVerseRuntime.DelayTicks(ticks, cancellationToken);
            }

            /// <summary>按游戏逻辑时间（60 Tick = 1 游戏秒）等待指定秒数；跟随游戏暂停与倍速，退档或切场景时自动取消。</summary>
            public static EvoTask DelayGameSeconds(float seconds)
            {
                return EvoTaskVerseRuntime.DelayGameSeconds(seconds, CancellationToken.None);
            }

            /// <summary>按游戏逻辑时间等待指定秒数，支持附加取消令牌；跟随游戏暂停与倍速，退档或切场景时自动取消。</summary>
            public static EvoTask DelayGameSeconds(float seconds, CancellationToken cancellationToken)
            {
                return EvoTaskVerseRuntime.DelayGameSeconds(seconds, cancellationToken);
            }

            /// <summary>等待下一个游戏逻辑 Tick；跟随游戏暂停与倍速，退档或切场景时自动取消。</summary>
            public static EvoTask NextTick()
            {
                return EvoTaskVerseRuntime.NextTick(CancellationToken.None);
            }

            /// <summary>等待下一个游戏逻辑 Tick，支持附加取消令牌；跟随游戏暂停与倍速，退档或切场景时自动取消。</summary>
            public static EvoTask NextTick(CancellationToken cancellationToken)
            {
                return EvoTaskVerseRuntime.NextTick(cancellationToken);
            }

            /// <summary>按游戏逻辑 Tick 轮询等待条件返回 true；退档或切场景时自动取消。</summary>
            public static EvoTask WaitUntil(Func<bool> predicate)
            {
                return EvoTaskVerseRuntime.WaitUntil(predicate, CancellationToken.None);
            }

            /// <summary>按游戏逻辑 Tick 轮询等待条件返回 true，支持附加取消令牌；退档或切场景时自动取消。</summary>
            public static EvoTask WaitUntil(Func<bool> predicate, CancellationToken cancellationToken)
            {
                return EvoTaskVerseRuntime.WaitUntil(predicate, cancellationToken);
            }

            /// <summary>按真实渲染帧时间（unscaledDeltaTime）等待指定秒数；不受游戏暂停与倍速影响，适用于界面与菜单动效。</summary>
            public static EvoTask DelayRealSeconds(float seconds)
            {
                return EvoTaskVerseRuntime.DelayRealSeconds(seconds, CancellationToken.None);
            }

            /// <summary>按真实渲染帧时间等待指定秒数，支持附加取消令牌；不受游戏暂停与倍速影响，适用于界面与菜单动效。</summary>
            public static EvoTask DelayRealSeconds(float seconds, CancellationToken cancellationToken)
            {
                return EvoTaskVerseRuntime.DelayRealSeconds(seconds, cancellationToken);
            }

            /// <summary>等待下一次主渲染帧 Update；不受游戏暂停与倍速影响。</summary>
            public static EvoTask NextFrame()
            {
                return EvoTaskVerseRuntime.NextFrame(CancellationToken.None);
            }

            /// <summary>等待下一次主渲染帧 Update，支持附加取消令牌；不受游戏暂停与倍速影响。</summary>
            public static EvoTask NextFrame(CancellationToken cancellationToken)
            {
                return EvoTaskVerseRuntime.NextFrame(cancellationToken);
            }
        }
    }
}
