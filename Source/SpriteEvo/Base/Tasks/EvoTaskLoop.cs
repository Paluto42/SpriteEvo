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
            public int OwnerThread;

            public CancellationToken Cancellation;
            public CancellationTokenRegistration Registration;
            public Exception Error;

            public float RemainingSeconds;
            public int RemainingTicks;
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
                Cancellation = default;
                Error = null;
                Source = default;
                OwnerThread = 0;
                RemainingSeconds = 0f;
                RemainingTicks = 0;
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

        public CancellationToken LifetimeToken
        {
            get
            {
                EnsureOwnerThread();
                if (canceled) return lifecycleCts?.Token ?? new CancellationToken(true);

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
            EnsureOwnerThread();
            if (TryGetCanceled(cancellationToken, out EvoTask canceled)) return canceled;

            if (ticks <= 0) return EvoTask.CompletedTask;

            return Enqueue(WaitKind.DelayTicks, 0f, ticks, null, null, null, cancellationToken);
        }

        public EvoTask Delay(EvoTaskState state, string timerKey, float defaultSeconds)
        {
            return Delay(state, timerKey, defaultSeconds, CancellationToken.None);
        }

        // 同一 timerKey 仅允许单个等待者；取消在下次 Tick 时交付。
        public EvoTask Delay(EvoTaskState state, string timerKey, float defaultSeconds, CancellationToken cancellationToken)
        {
            EnsureOwnerThread();
            ArgumentNullException.ThrowIfNull(state);
            ArgumentException.ThrowIfNullOrEmpty(timerKey);
            if (!float.IsFinite(defaultSeconds)) throw new ArgumentOutOfRangeException(nameof(defaultSeconds));
            if (TryGetCanceled(cancellationToken, out EvoTask canceled)) return canceled;

            float remaining = state.GetRemaining(timerKey, defaultSeconds);
            if (!float.IsFinite(remaining) || remaining <= 0f)
            {
                state.ClearTimer(timerKey);
                return EvoTask.CompletedTask;
            }

            state.SetRemaining(timerKey, remaining);
            return Enqueue(WaitKind.Delay, remaining, 0, null, state, timerKey, cancellationToken);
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

        public void Tick(float deltaSeconds)
        {
            EnsureOwnerThread();
            if (ticking || canceled || entries.Count == 0 || !float.IsFinite(deltaSeconds) || deltaSeconds < 0f)
            {
                return;
            }

            // 只扫描本帧开始前已挂起的项，续体中新加入的 Delay / NextTick 留在下一帧推进，避免同帧重入死循环。
            List<WaitEntry> pending = RentBatch();
            List<WaitEntry> ready = RentBatch();
            ticking = true;
            pending.AddRange(entries);
            entries.Clear();
            try
            {
                foreach (WaitEntry entry in pending)
                {
                    bool finished = canceled || entry.Cancellation.IsCancellationRequested;
                    if (!finished)
                    {
                        try
                        {
                            switch (entry.Kind)
                            {
                                case WaitKind.Delay:
                                    entry.RemainingSeconds -= deltaSeconds;
                                    finished = entry.RemainingSeconds <= 0f;
                                    if (!finished)
                                    {
                                        entry.State?.SetRemaining(entry.TimerKey, entry.RemainingSeconds);
                                    }
                                    break;
                                case WaitKind.DelayTicks:
                                    entry.RemainingTicks--;
                                    finished = entry.RemainingTicks <= 0;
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
                    }

                    if (finished || canceled || entry.Cancellation.IsCancellationRequested)
                    {
                        ready.Add(entry);
                    }
                    else
                    {
                        entries.Add(entry);
                    }
                }

                FinishBatch(ready);
            }
            finally
            {
                ticking = false;
                ReturnBatch(ready);
                ReturnBatch(pending);
            }
        }

        void FinishBatch(List<WaitEntry> batch)
        {
            List<Exception> errors = null;
            foreach (WaitEntry entry in batch)
            {
                try
                {
                    Finish(entry);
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

        void Finish(WaitEntry entry)
        {
            try
            {
                if (canceled || entry.Cancellation.IsCancellationRequested)
                {
                    entry.Source.TrySetCanceled(canceled ? LifetimeToken : entry.Cancellation);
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
            AggregateException callbackError = null;
            try
            {
                lifecycleCts?.Cancel();
            }
            catch (AggregateException exception)
            {
                callbackError = exception;
            }

            List<WaitEntry> pending = RentBatch();
            try
            {
                pending.AddRange(entries);
                entries.Clear();
                FinishBatch(pending);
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
            if (canceled)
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

        EvoTask Enqueue(WaitKind kind, float remainingSeconds, int remainingTicks, Func<bool> predicate, EvoTaskState taskState, string timerKey, CancellationToken cancellationToken)
        {
            TaskCompletion<bool> source = TaskCompletion<bool>.Rent();
            WaitEntry entry = WaitEntry.Rent();
            entry.Kind = kind;
            entry.Source = source;
            entry.Cancellation = cancellationToken;
            entry.RemainingSeconds = remainingSeconds;
            entry.RemainingTicks = remainingTicks;
            entry.Predicate = predicate;
            entry.State = taskState;
            entry.TimerKey = timerKey;
            entries.Add(entry);

            if (cancellationToken.CanBeCanceled && cancellationToken != lifecycleCts?.Token)
            {
                entry.OwnerThread = Environment.CurrentManagedThreadId;
                entry.Registration = cancellationToken.UnsafeRegister(static (state, token) =>
                {
                    WaitEntry waiting = (WaitEntry)state;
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
