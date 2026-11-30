using System;
using System.Threading;
using Verse;

namespace SpriteEvo.Threading
{
    internal static class EvoTaskVerseRuntime
    {
        const float SecondsPerGameTick = 1f / 60f;

        static EvoTaskLoop gameTickLoop;
        static EvoTaskLoop realTimeLoop;

        internal static EvoTask DelayTicks(int ticks, CancellationToken cancellationToken)
        {
            EnsureMainThread();
            if (Current.Game == null) return EvoTask.FromCanceled(cancellationToken);

            return GetOrCreateGameTickLoop().DelayTicks(ticks, cancellationToken);
        }

        internal static EvoTask DelayGameSeconds(float seconds, CancellationToken cancellationToken)
        {
            EnsureMainThread();
            if (Current.Game == null) return EvoTask.FromCanceled(cancellationToken);

            return GetOrCreateGameTickLoop().Delay(seconds, cancellationToken);
        }

        internal static EvoTask NextTick(CancellationToken cancellationToken)
        {
            EnsureMainThread();
            if (Current.Game == null) return EvoTask.FromCanceled(cancellationToken);

            return GetOrCreateGameTickLoop().NextTick(cancellationToken);
        }

        internal static EvoTask WaitUntil(Func<bool> predicate, CancellationToken cancellationToken)
        {
            EnsureMainThread();
            if (Current.Game == null) return EvoTask.FromCanceled(cancellationToken);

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

        internal static void TickGame()
        {
            EvoTaskLoop loop = gameTickLoop;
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

        // 退出存档或切场景时主动取消并丢弃旧存档的游戏 Tick 循环，避免旧续体串入新档。
        internal static void ResetGameTick()
        {
            EvoTaskLoop previous = gameTickLoop;
            if (previous == null) return;

            gameTickLoop = null;
            try
            {
                previous.Dispose();
            }
            catch (Exception exception)
            {
                Log.Error($"[SpriteEvo] Exception while resetting EvoTask game tick loop: {exception}");
            }
        }

        static EvoTaskLoop GetOrCreateGameTickLoop()
        {
            gameTickLoop ??= new EvoTaskLoop();
            return gameTickLoop;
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
