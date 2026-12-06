using System;
using System.Collections.Generic;
using System.Threading;

namespace SpriteEvo.Threading
{
    // 内部等待列表与对象池无锁且非线程安全；所有注册与 Tick 必须在主线程调用。
    public sealed class EvoTaskLoop : IDisposable
    {
        enum WaitKind : byte
        {
            NextTick,
            Delay,
            DelayTicks,
            WaitUntil
        }

        sealed class WaitEntry
        {
            const int MaxPoolSize = 64;
            [ThreadStatic]
            static Stack<WaitEntry> pool;

            public WaitKind Kind;
            public TaskCompletion<bool> Source;
            public EvoTaskLoop OwnerLoop;
            public int OwnerThread;

            public CancellationToken Cancellation;
            public CancellationTokenRegistration Registration;
            public Exception Error;

            public double RemainingSeconds;
            public long RemainingTicks;
            public long EnqueueEpoch;
            public Func<bool> Predicate;
            public EvoTaskState State;
            public string TimerKey;

            public static WaitEntry Rent()
            {
                return pool is { Count: > 0 } ? pool.Pop() : new WaitEntry();
            }

            public void Recycle()
            {
                Registration.Dispose();
                Registration = default;
                OwnerLoop = null;
                Cancellation = default;
                Error = null;
                Source = default;
                OwnerThread = 0;
                RemainingSeconds = 0.0;
                RemainingTicks = 0L;
                EnqueueEpoch = 0L;
                Predicate = null;
                State = null;
                TimerKey = null;
                pool ??= new();
                if (pool.Count < MaxPoolSize)
                {
                    pool.Push(this);
                }
            }
        }

        [ThreadStatic]
        static Stack<List<WaitEntry>> batchPool;

        readonly int ownerThread = Environment.CurrentManagedThreadId;
        readonly List<WaitEntry> entries = [];
        CancellationTokenSource lifecycleCts;

        bool ticking;
        bool disposed;
        bool canceled;
        volatile bool stopRequested;
        int cancelPending;
        long currentEpoch;
        long activeTickEpoch;
        bool hasActiveTickEpoch;

        public CancellationToken LifetimeToken
        {
            get
            {
                EnsureOwnerThread();
                if (canceled || stopRequested) return lifecycleCts?.Token ?? new CancellationToken(true);

                lifecycleCts ??= new CancellationTokenSource();

                return lifecycleCts.Token;
            }
        }

        public int PendingCount
        {
            get
            {
                EnsureOwnerThread();
                return entries.Count;
            }
        }

        public EvoTask NextTick()
        {
            return NextTick(CancellationToken.None);
        }

        public EvoTask NextTick(CancellationToken cancellationToken)
        {
            EnsureOwnerThread();
            if (TryGetCanceled(cancellationToken, out EvoTask canceled)) return canceled;

            return Enqueue(WaitKind.NextTick, 0f, 0, null, null, null, cancellationToken);
        }

        public EvoTask Delay(float seconds)
        {
            return Delay(seconds, CancellationToken.None);
        }

        public EvoTask Delay(float seconds, CancellationToken cancellationToken)
        {
            EnsureOwnerThread();
            if (!float.IsFinite(seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
            if (TryGetCanceled(cancellationToken, out EvoTask canceled)) return canceled;

            if (seconds <= 0f) return EvoTask.CompletedTask;

            return Enqueue(WaitKind.Delay, seconds, 0, null, null, null, cancellationToken);
        }

        public EvoTask DelayTicks(int ticks)
        {
            return DelayTicks(ticks, CancellationToken.None);
        }

        public EvoTask DelayTicks(int ticks, CancellationToken cancellationToken)
        {
            return DelayTicks((long)ticks, cancellationToken);
        }

        internal EvoTask DelayTicks(long ticks, CancellationToken cancellationToken)
        {
            EnsureOwnerThread();
            if (TryGetCanceled(cancellationToken, out EvoTask canceledTask)) return canceledTask;

            if (ticks <= 0L) return EvoTask.CompletedTask;

            return Enqueue(WaitKind.DelayTicks, 0.0, ticks, null, null, null, cancellationToken);
        }

        public EvoTask Delay(EvoTaskState state, string timerKey, float defaultSeconds)
        {
            return Delay(state, timerKey, defaultSeconds, CancellationToken.None);
        }

        // 同一 timerKey 仅允许单个活跃等待者；取消在下次推进或暂停清理时交付。
        public EvoTask Delay(EvoTaskState state, string timerKey, float defaultSeconds, CancellationToken cancellationToken)
        {
            EnsureOwnerThread();
            ArgumentNullException.ThrowIfNull(state);
            ArgumentException.ThrowIfNullOrEmpty(timerKey);
            if (!float.IsFinite(defaultSeconds)) throw new ArgumentOutOfRangeException(nameof(defaultSeconds));
            if (TryGetCanceled(cancellationToken, out EvoTask canceledTask)) return canceledTask;

            for (int index = 0; index < entries.Count; index++)
            {
                WaitEntry existing = entries[index];
                if (!existing.Cancellation.IsCancellationRequested &&
                    ReferenceEquals(existing.State, state) &&
                    string.Equals(existing.TimerKey, timerKey, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException($"Timer key '{timerKey}' is already active on this EvoTaskState.");
                }
            }

            float remaining = state.GetRemaining(timerKey, defaultSeconds);
            if (!float.IsFinite(remaining) || remaining <= 0f)
            {
                state.ClearTimer(timerKey);
                return EvoTask.CompletedTask;
            }

            state.SetRemaining(timerKey, remaining);
            return Enqueue(WaitKind.Delay, remaining, 0L, null, state, timerKey, cancellationToken);
        }

        public EvoTask WaitUntil(Func<bool> predicate)
        {
            return WaitUntil(predicate, CancellationToken.None);
        }

        public EvoTask WaitUntil(Func<bool> predicate, CancellationToken cancellationToken)
        {
            EnsureOwnerThread();
            ArgumentNullException.ThrowIfNull(predicate);
            if (TryGetCanceled(cancellationToken, out EvoTask canceled)) return canceled;

            bool ready = predicate();
            if (TryGetCanceled(cancellationToken, out canceled)) return canceled;

            if (ready) return EvoTask.CompletedTask;

            return Enqueue(WaitKind.WaitUntil, 0f, 0, predicate, null, null, cancellationToken);
        }

        // 可在后台线程标记停用，阻断新注册与推进，由创建线程稍后完成 CancelAll / Dispose。
        internal void RequestStop()
        {
            stopRequested = true;
            MarkCancellationPending();
        }

        internal void MarkCancellationPending()
        {
            Interlocked.Exchange(ref cancelPending, 1);
        }

        // 在原版 Tick 开始时固定本 Tick 可推进的等待批次，防止同 Tick 内新挂的 NextTick / DelayTicks(1) 被当场恢复。
        internal void BeginTick()
        {
            EnsureOwnerThread();
            activeTickEpoch = currentEpoch;
            currentEpoch++;
            hasActiveTickEpoch = true;
        }

        // 游戏暂停时不推进游戏时钟，仅在主渲染帧交付后台取消并摘除已取消的等待项；无取消时跳过全表扫描。
        internal void PumpCancellations()
        {
            EnsureOwnerThread();
            if (ticking || entries.Count == 0) return;
            if (!canceled && !stopRequested && Interlocked.Exchange(ref cancelPending, 0) == 0) return;

            List<WaitEntry> ready = null;
            for (int index = entries.Count - 1; index >= 0; index--)
            {
                WaitEntry entry = entries[index];
                if (canceled || stopRequested || entry.Cancellation.IsCancellationRequested)
                {
                    ready ??= RentBatch();
                    ready.Add(entry);
                    entries.RemoveAt(index);
                }
            }
            if (ready == null) return;

            ready.Reverse();
            ticking = true;
            try
            {
                CancellationToken cancelToken = canceled || stopRequested ? LifetimeToken : default;
                FinishBatch(ready, cancelToken);
            }
            finally
            {
                ticking = false;
                ReturnBatch(ready);
            }
        }

        public void Tick(float deltaSeconds)
        {
            EnsureOwnerThread();
            bool useEpochFence = hasActiveTickEpoch;
            long maxEligibleEpoch = activeTickEpoch;
            hasActiveTickEpoch = false;

            if (ticking || canceled || stopRequested || entries.Count == 0 || !float.IsFinite(deltaSeconds) || deltaSeconds < 0f)
            {
                return;
            }

            // 只扫描本批次截止前已挂起的项，续体或同 Tick 内新加入的 Delay / NextTick 留在下一帧推进。
            List<WaitEntry> pending = RentBatch();
            List<WaitEntry> ready = RentBatch();
            ticking = true;
            pending.AddRange(entries);
            entries.Clear();
            try
            {
                double delta = deltaSeconds;
                foreach (WaitEntry entry in pending)
                {
                    if (canceled || stopRequested || entry.Cancellation.IsCancellationRequested)
                    {
                        ready.Add(entry);
                        continue;
                    }

                    if (useEpochFence && entry.EnqueueEpoch > maxEligibleEpoch)
                    {
                        entries.Add(entry);
                        continue;
                    }

                    bool finished;
                    try
                    {
                        switch (entry.Kind)
                        {
                            case WaitKind.Delay:
                                entry.RemainingSeconds -= delta;
                                finished = entry.RemainingSeconds <= 0.0;
                                if (!finished)
                                {
                                    entry.State?.SetRemaining(entry.TimerKey, (float)entry.RemainingSeconds);
                                }
                                break;
                            case WaitKind.DelayTicks:
                                entry.RemainingTicks--;
                                finished = entry.RemainingTicks <= 0L;
                                break;
                            case WaitKind.WaitUntil:
                                finished = entry.Predicate();
                                break;
                            default:
                                finished = true;
                                break;
                        }
                    }
                    catch (Exception exception)
                    {
                        entry.Error = exception;
                        finished = true;
                    }

                    if (finished || canceled || stopRequested || entry.Cancellation.IsCancellationRequested)
                    {
                        ready.Add(entry);
                    }
                    else
                    {
                        entries.Add(entry);
                    }
                }

                CancellationToken cancelToken = canceled || stopRequested ? LifetimeToken : default;
                FinishBatch(ready, cancelToken);
            }
            finally
            {
                ticking = false;
                ReturnBatch(ready);
                ReturnBatch(pending);
            }
        }

        void FinishBatch(List<WaitEntry> batch, CancellationToken batchCancelToken)
        {
            List<Exception> errors = null;
            foreach (WaitEntry entry in batch)
            {
                try
                {
                    Finish(entry, batchCancelToken);
                }
                catch (Exception exception)
                {
                    errors ??= [];
                    errors.Add(exception);
                }
            }
            if (errors != null)
            {
                throw new AggregateException(errors);
            }
        }

        void Finish(WaitEntry entry, CancellationToken batchCancelToken)
        {
            try
            {
                if (canceled || stopRequested || entry.Cancellation.IsCancellationRequested)
                {
                    CancellationToken token = (canceled || stopRequested)
                        ? (batchCancelToken.IsCancellationRequested ? batchCancelToken : LifetimeToken)
                        : entry.Cancellation;
                    entry.Source.TrySetCanceled(token);
                }
                else if (entry.Error != null)
                {
                    entry.Source.TrySetException(entry.Error);
                }
                else
                {
                    entry.State?.ClearTimer(entry.TimerKey);
                    entry.Source.TrySetResult(true);
                }
            }
            finally
            {
                entry.Recycle();
            }
        }

        public void CancelAll()
        {
            EnsureOwnerThread();
            if (canceled) return;

            canceled = true;
            stopRequested = true;
            Interlocked.Exchange(ref cancelPending, 0);
            AggregateException callbackError = null;
            try
            {
                lifecycleCts?.Cancel();
            }
            catch (AggregateException exception)
            {
                callbackError = exception;
            }

            // 固定本批取消令牌，避免首个续体重入 Dispose 后导致后续等待拿到不同的取消令牌。
            CancellationToken cancelToken = LifetimeToken;
            List<WaitEntry> pending = RentBatch();
            try
            {
                pending.AddRange(entries);
                entries.Clear();
                FinishBatch(pending, cancelToken);
            }
            finally
            {
                ReturnBatch(pending);
                EvoTask.ReportError(callbackError);
            }
        }

        public void Dispose()
        {
            EnsureOwnerThread();
            if (disposed) return;

            disposed = true;
            try
            {
                CancelAll();
            }
            finally
            {
                lifecycleCts?.Dispose();
                lifecycleCts = null;
            }
        }

        void EnsureOwnerThread()
        {
            if (Environment.CurrentManagedThreadId != ownerThread) throw new InvalidOperationException("EvoTaskLoop must be driven by its creating thread.");
        }

        bool TryGetCanceled(CancellationToken cancellationToken, out EvoTask canceledTask)
        {
            if (canceled || stopRequested)
            {
                canceledTask = EvoTask.FromCanceled(LifetimeToken);
                return true;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                canceledTask = EvoTask.FromCanceled(cancellationToken);
                return true;
            }

            canceledTask = default;
            return false;
        }

        EvoTask Enqueue(WaitKind kind, double remainingSeconds, long remainingTicks, Func<bool> predicate, EvoTaskState taskState, string timerKey, CancellationToken cancellationToken)
        {
            TaskCompletion<bool> source = TaskCompletion<bool>.Rent();
            WaitEntry entry = WaitEntry.Rent();
            entry.Kind = kind;
            entry.Source = source;
            entry.Cancellation = cancellationToken;
            entry.RemainingSeconds = remainingSeconds;
            entry.RemainingTicks = remainingTicks;
            entry.EnqueueEpoch = currentEpoch;
            entry.Predicate = predicate;
            entry.State = taskState;
            entry.TimerKey = timerKey;
            entries.Add(entry);

            if (cancellationToken.CanBeCanceled && cancellationToken != lifecycleCts?.Token)
            {
                entry.OwnerLoop = this;
                entry.OwnerThread = Environment.CurrentManagedThreadId;
                entry.Registration = cancellationToken.UnsafeRegister(static (state, token) =>
                {
                    WaitEntry waiting = (WaitEntry)state;
                    waiting.OwnerLoop?.MarkCancellationPending();
                    // 在宿主线程可以立即唤醒；来自其他线程的取消在下一次推进时交付。
                    if (Environment.CurrentManagedThreadId == waiting.OwnerThread)
                    {
                        waiting.Source.TrySetCanceled(token);
                    }
                }, entry);
            }
            return source.Task;
        }

        static List<WaitEntry> RentBatch()
        {
            if (batchPool is { Count: > 0 })
            {
                List<WaitEntry> list = batchPool.Pop();
                list.Clear();
                return list;
            }

            return new(4);
        }

        static void ReturnBatch(List<WaitEntry> list)
        {
            list.Clear();
            batchPool ??= new();
            if (batchPool.Count < 16)
            {
                batchPool.Push(list);
            }
        }
    }
}
