using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks.Sources;

namespace SpriteEvo.Threading
{
    internal interface ICancelSuppressibleSource
    {
        bool TryConsumeCanceled(short token, out CancellationToken canceledToken);
    }

    /// <summary>
    /// 仅限主线程使用的协作式异步任务；挂起实例仅可消费一次。
    /// </summary>
    /// <remarks>
    /// 底层状态盒与等待器对象池均无锁且非线程安全；请勿在 <c>async EvoTask</c> 方法内直接
    /// <c>await</c> 会切换到后台线程池恢复的 <see cref="System.Threading.Tasks.Task"/>（如
    /// <c>Task.Run</c> 或 <c>ConfigureAwait(false)</c>），否则后续状态机恢复与引擎调用会在后台线程竞态。
    /// </remarks>
    [AsyncMethodBuilder(typeof(EvoTaskMethodBuilder))]
    public struct EvoTask
    {
        internal static readonly OperationCanceledException SharedCanceledException = new();

        readonly IValueTaskSource source;
        readonly short token;

        public static event Action<Exception> ErrorHandler;

        public static EvoTask CompletedTask
        {
            get { return default; }
        }

        public EvoTask(IValueTaskSource source, short token)
        {
            this.source = source;
            this.token = token;
        }

        public ValueTaskSourceStatus Status
        {
            get
            {
                if (source == null) return ValueTaskSourceStatus.Succeeded;

                return source.GetStatus(token);
            }
        }

        internal bool IsCompleted
        {
            get { return source == null || source.GetStatus(token) != ValueTaskSourceStatus.Pending; }
        }

        internal bool IsDefaultCompleted
        {
            get { return source == null; }
        }

        public Awaiter GetAwaiter()
        {
            return new Awaiter(this);
        }

        /// <summary>等待任务完成并将取消转为返回 <see langword="true"/>，不抛出 <see cref="OperationCanceledException"/>；非取消异常仍正常抛出。</summary>
        public SuppressCancellationAwaitable SuppressCancellationThrow()
        {
            return new SuppressCancellationAwaitable(this);
        }

        // 忽略取消（不抛异常），非取消异常转交 ErrorHandler。
        public void Forget()
        {
            Forget(null);
        }

        public void Forget(Action<Exception> onError)
        {
            if (source == null) return;

            if (source.GetStatus(token) != ValueTaskSourceStatus.Pending)
            {
                FinishSourceDetached(source, token, onError);
                return;
            }

            DetachedContinuation.Attach(source, token, onError);
        }

        public static EvoTask FromCanceled()
        {
            return new EvoTask(FaultedSource<bool>.SharedCanceled, 0);
        }

        public static EvoTask FromCanceled(CancellationToken cancellationToken)
        {
            if (!cancellationToken.CanBeCanceled) return FromCanceled();

            return new EvoTask(new FaultedSource<bool>(cancellationToken), 0);
        }

        public static EvoTask FromException(Exception exception)
        {
            return new EvoTask(new FaultedSource<bool>(exception), 0);
        }

        public static EvoTask<T> FromResult<T>(T value)
        {
            return new EvoTask<T>(value);
        }

        public static EvoTask<T> FromCanceled<T>()
        {
            return new EvoTask<T>(FaultedSource<T>.SharedCanceled, 0);
        }

        public static EvoTask<T> FromCanceled<T>(CancellationToken cancellationToken)
        {
            if (!cancellationToken.CanBeCanceled) return FromCanceled<T>();

            return new EvoTask<T>(new FaultedSource<T>(cancellationToken), 0);
        }

        public static EvoTask<T> FromException<T>(Exception exception)
        {
            return new EvoTask<T>(new FaultedSource<T>(exception), 0);
        }

        /// <summary>等待两个任务中的首个完成项并返回其下标（0 或 1），不取消另一任务；无数组分配。</summary>
        public static EvoTask<int> WhenAny(EvoTask task0, EvoTask task1)
        {
            return FixedAnyWaiter.Start(task0, task1);
        }

        /// <summary>等待三个任务中的首个完成项并返回其下标（0、1 或 2），不取消其余任务；无数组分配。</summary>
        public static EvoTask<int> WhenAny(EvoTask task0, EvoTask task1, EvoTask task2)
        {
            return FixedAnyWaiter.Start(task0, task1, task2);
        }

        /// <summary>等待任务数组中的首个完成项并返回其下标，不取消其余任务。</summary>
        public static EvoTask<int> WhenAny(params EvoTask[] tasks)
        {
            if (tasks == null || tasks.Length == 0)
            {
                return FromException<int>(new ArgumentException("WhenAny requires at least one task.", nameof(tasks)));
            }

            if (tasks.Length == 2) return FixedAnyWaiter.Start(tasks[0], tasks[1]);
            if (tasks.Length == 3) return FixedAnyWaiter.Start(tasks[0], tasks[1], tasks[2]);

            return new AnyBranchWaiter(tasks).Task;
        }

        /// <summary>等待两个任务全部完成；无数组分配。</summary>
        public static EvoTask WhenAll(EvoTask task0, EvoTask task1)
        {
            if (task0.IsDefaultCompleted && task1.IsDefaultCompleted) return CompletedTask;

            return FixedAllWaiter.Start(task0, task1);
        }

        /// <summary>等待三个任务全部完成；无数组分配。</summary>
        public static EvoTask WhenAll(EvoTask task0, EvoTask task1, EvoTask task2)
        {
            if (task0.IsDefaultCompleted && task1.IsDefaultCompleted && task2.IsDefaultCompleted) return CompletedTask;

            return FixedAllWaiter.Start(task0, task1, task2);
        }

        /// <summary>等待任务数组全部完成。</summary>
        public static EvoTask WhenAll(params EvoTask[] tasks)
        {
            if (tasks == null || tasks.Length == 0) return CompletedTask;
            if (tasks.Length == 1) return tasks[0];
            if (tasks.Length == 2) return WhenAll(tasks[0], tasks[1]);
            if (tasks.Length == 3) return WhenAll(tasks[0], tasks[1], tasks[2]);

            return new AllBranchesWaiter(tasks).Task;
        }

        internal void OnCompletedRaw(Action<object> continuation, object state)
        {
            if (source == null)
            {
                continuation(state);
                return;
            }

            source.OnCompleted(continuation, state, token, ValueTaskSourceOnCompletedFlags.None);
        }

        internal void ConsumeResult(out bool isCanceled, out CancellationToken canceledToken, out Exception failure)
        {
            isCanceled = false;
            canceledToken = CancellationToken.None;
            failure = null;
            if (source == null) return;

            if (source is ICancelSuppressibleSource suppressible &&
                suppressible.TryConsumeCanceled(token, out canceledToken))
            {
                isCanceled = true;
                return;
            }

            try
            {
                source.GetResult(token);
            }
            catch (OperationCanceledException canceled)
            {
                isCanceled = true;
                canceledToken = canceled.CancellationToken;
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        }

        internal static void ReportError(Exception exception)
        {
            if (exception is null or OperationCanceledException) return;

            ErrorHandler?.Invoke(exception);
        }

        internal static void FinishSourceDetached(IValueTaskSource source, short token, Action<Exception> onError)
        {
            if (source is ICancelSuppressibleSource suppressible && suppressible.TryConsumeCanceled(token, out _))
            {
                return;
            }

            try
            {
                source.GetResult(token);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception)
            {
                DispatchDetachedError(exception, onError);
            }
        }

        internal static void DispatchDetachedError(Exception exception, Action<Exception> onError)
        {
            if (onError != null)
            {
                onError(exception);
            }
            else
            {
                ReportError(exception);
            }
        }

        sealed class DetachedContinuation
        {
            const int MaxPoolSize = 64;
            static readonly Stack<DetachedContinuation> pool = new();
            static readonly Action<object> InvokeCallback = Invoke;

            IValueTaskSource source;
            short token;
            Action<Exception> onError;

            public static void Attach(IValueTaskSource source, short token, Action<Exception> onError)
            {
                DetachedContinuation state = pool.Count > 0 ? pool.Pop() : new DetachedContinuation();
                state.source = source;
                state.token = token;
                state.onError = onError;
                source.OnCompleted(InvokeCallback, state, token, ValueTaskSourceOnCompletedFlags.None);
            }

            static void Invoke(object raw)
            {
                DetachedContinuation state = (DetachedContinuation)raw;
                IValueTaskSource targetSource = state.source;
                short targetToken = state.token;
                Action<Exception> handler = state.onError;
                state.source = null;
                state.token = 0;
                state.onError = null;
                if (pool.Count < MaxPoolSize)
                {
                    pool.Push(state);
                }

                FinishSourceDetached(targetSource, targetToken, handler);
            }
        }

        public readonly struct SuppressCancellationAwaitable
        {
            readonly EvoTask task;

            internal SuppressCancellationAwaitable(EvoTask task)
            {
                this.task = task;
            }

            public SuppressCancellationAwaiter GetAwaiter()
            {
                return new SuppressCancellationAwaiter(task);
            }
        }

        public struct SuppressCancellationAwaiter : ICriticalNotifyCompletion
        {
            readonly EvoTask task;

            internal SuppressCancellationAwaiter(EvoTask task)
            {
                this.task = task;
            }

            public bool IsCompleted
            {
                get { return task.Status != ValueTaskSourceStatus.Pending; }
            }

            public bool GetResult()
            {
                if (task.source == null) return false;

                if (task.source is ICancelSuppressibleSource suppressible &&
                    suppressible.TryConsumeCanceled(task.token, out _))
                {
                    return true;
                }

                try
                {
                    task.source.GetResult(task.token);
                    return false;
                }
                catch (OperationCanceledException)
                {
                    return true;
                }
            }

            public void OnCompleted(Action continuation)
            {
                UnsafeOnCompleted(continuation);
            }

            public void UnsafeOnCompleted(Action continuation)
            {
                if (task.source == null)
                {
                    continuation();
                    return;
                }

                task.source.OnCompleted(Awaiter.InvokeAction, continuation, task.token, ValueTaskSourceOnCompletedFlags.None);
            }
        }

        public struct Awaiter : ICriticalNotifyCompletion
        {
            internal static readonly Action<object> InvokeAction = static state => ((Action)state)();

            readonly EvoTask task;

            internal Awaiter(EvoTask task)
            {
                this.task = task;
            }

            public bool IsCompleted
            {
                get { return task.Status != ValueTaskSourceStatus.Pending; }
            }

            public void GetResult()
            {
                if (task.source != null)
                {
                    task.source.GetResult(task.token);
                }
            }

            public void OnCompleted(Action continuation)
            {
                UnsafeOnCompleted(continuation);
            }

            public void UnsafeOnCompleted(Action continuation)
            {
                if (task.source == null)
                {
                    continuation();
                    return;
                }

                task.source.OnCompleted(InvokeAction, continuation, task.token, ValueTaskSourceOnCompletedFlags.None);
            }
        }
    }

    /// <summary>
    /// 仅限主线程使用的带返回值协作式异步任务；挂起实例仅可消费一次。
    /// </summary>
    /// <remarks>
    /// 底层对象池无锁且非线程安全；请勿在 <c>async EvoTask&lt;T&gt;</c> 内直接 <c>await</c> 会切到后台线程恢复的
    /// <see cref="System.Threading.Tasks.Task"/>。
    /// </remarks>
    [AsyncMethodBuilder(typeof(EvoTaskMethodBuilder<>))]
    public struct EvoTask<T>
    {
        readonly IValueTaskSource<T> source;
        readonly T result;
        readonly short token;

        public EvoTask(T result)
        {
            source = null;
            this.result = result;
            token = 0;
        }

        public EvoTask(IValueTaskSource<T> source, short token)
        {
            this.source = source;
            result = default;
            this.token = token;
        }

        public ValueTaskSourceStatus Status
        {
            get
            {
                if (source == null) return ValueTaskSourceStatus.Succeeded;

                return source.GetStatus(token);
            }
        }

        public EvoTask WithoutResult()
        {
            if (source == null) return EvoTask.CompletedTask;

            return new EvoTask(source as IValueTaskSource ?? new ResultIgnoringAdapter(source), token);
        }

        public Awaiter GetAwaiter()
        {
            return new Awaiter(this);
        }

        /// <summary>等待任务完成并将取消转为返回 <c>(true, default)</c>，不抛出 <see cref="OperationCanceledException"/>；非取消异常仍正常抛出。</summary>
        public SuppressCancellationAwaitable SuppressCancellationThrow()
        {
            return new SuppressCancellationAwaitable(this);
        }

        public void Forget()
        {
            Forget(null);
        }

        public void Forget(Action<Exception> onError)
        {
            if (source == null) return;

            if (source is IValueTaskSource nonGeneric)
            {
                new EvoTask(nonGeneric, token).Forget(onError);
                return;
            }

            if (source.GetStatus(token) != ValueTaskSourceStatus.Pending)
            {
                FinishTypedSourceDetached(source, token, onError);
                return;
            }

            TypedDetachedContinuation.Attach(source, token, onError);
        }

        static void FinishTypedSourceDetached(IValueTaskSource<T> source, short token, Action<Exception> onError)
        {
            if (source is ICancelSuppressibleSource suppressible && suppressible.TryConsumeCanceled(token, out _))
            {
                return;
            }

            try
            {
                source.GetResult(token);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception)
            {
                EvoTask.DispatchDetachedError(exception, onError);
            }
        }

        sealed class TypedDetachedContinuation
        {
            const int MaxPoolSize = 32;
            static readonly Stack<TypedDetachedContinuation> pool = new();
            static readonly Action<object> InvokeCallback = Invoke;

            IValueTaskSource<T> source;
            short token;
            Action<Exception> onError;

            public static void Attach(IValueTaskSource<T> source, short token, Action<Exception> onError)
            {
                TypedDetachedContinuation state = pool.Count > 0 ? pool.Pop() : new TypedDetachedContinuation();
                state.source = source;
                state.token = token;
                state.onError = onError;
                source.OnCompleted(InvokeCallback, state, token, ValueTaskSourceOnCompletedFlags.None);
            }

            static void Invoke(object raw)
            {
                TypedDetachedContinuation state = (TypedDetachedContinuation)raw;
                IValueTaskSource<T> targetSource = state.source;
                short targetToken = state.token;
                Action<Exception> handler = state.onError;
                state.source = null;
                state.token = 0;
                state.onError = null;
                if (pool.Count < MaxPoolSize)
                {
                    pool.Push(state);
                }

                FinishTypedSourceDetached(targetSource, targetToken, handler);
            }
        }

        class ResultIgnoringAdapter : IValueTaskSource, ICancelSuppressibleSource
        {
            readonly IValueTaskSource<T> inner;

            public ResultIgnoringAdapter(IValueTaskSource<T> inner)
            {
                this.inner = inner;
            }

            public ValueTaskSourceStatus GetStatus(short token)
            {
                return inner.GetStatus(token);
            }

            public void GetResult(short token)
            {
                inner.GetResult(token);
            }

            public bool TryConsumeCanceled(short token, out CancellationToken canceledToken)
            {
                if (inner is ICancelSuppressibleSource suppressible)
                {
                    return suppressible.TryConsumeCanceled(token, out canceledToken);
                }

                canceledToken = CancellationToken.None;
                return false;
            }

            public void OnCompleted(Action<object> continuation, object state, short token, ValueTaskSourceOnCompletedFlags flags)
            {
                inner.OnCompleted(continuation, state, token, flags);
            }
        }

        public readonly struct SuppressCancellationAwaitable
        {
            readonly EvoTask<T> task;

            internal SuppressCancellationAwaitable(EvoTask<T> task)
            {
                this.task = task;
            }

            public SuppressCancellationAwaiter GetAwaiter()
            {
                return new SuppressCancellationAwaiter(task);
            }
        }

        public struct SuppressCancellationAwaiter : ICriticalNotifyCompletion
        {
            readonly EvoTask<T> task;

            internal SuppressCancellationAwaiter(EvoTask<T> task)
            {
                this.task = task;
            }

            public bool IsCompleted
            {
                get { return task.Status != ValueTaskSourceStatus.Pending; }
            }

            public (bool IsCanceled, T Result) GetResult()
            {
                if (task.source == null) return (false, task.result);

                if (task.source is ICancelSuppressibleSource suppressible &&
                    suppressible.TryConsumeCanceled(task.token, out _))
                {
                    return (true, default);
                }

                try
                {
                    return (false, task.source.GetResult(task.token));
                }
                catch (OperationCanceledException)
                {
                    return (true, default);
                }
            }

            public void OnCompleted(Action continuation)
            {
                UnsafeOnCompleted(continuation);
            }

            public void UnsafeOnCompleted(Action continuation)
            {
                if (task.source == null)
                {
                    continuation();
                    return;
                }

                task.source.OnCompleted(EvoTask.Awaiter.InvokeAction, continuation, task.token, ValueTaskSourceOnCompletedFlags.None);
            }
        }

        public struct Awaiter : ICriticalNotifyCompletion
        {
            readonly EvoTask<T> task;

            internal Awaiter(EvoTask<T> task)
            {
                this.task = task;
            }

            public bool IsCompleted
            {
                get { return task.Status != ValueTaskSourceStatus.Pending; }
            }

            public T GetResult()
            {
                if (task.source == null) return task.result;

                return task.source.GetResult(task.token);
            }

            public void OnCompleted(Action continuation)
            {
                UnsafeOnCompleted(continuation);
            }

            public void UnsafeOnCompleted(Action continuation)
            {
                if (task.source == null)
                {
                    continuation();
                    return;
                }

                task.source.OnCompleted(EvoTask.Awaiter.InvokeAction, continuation, task.token, ValueTaskSourceOnCompletedFlags.None);
            }
        }
    }

    internal class FaultedSource<T> : IValueTaskSource<T>, IValueTaskSource, ICancelSuppressibleSource
    {
        public static readonly FaultedSource<T> SharedCanceled = new(CancellationToken.None);

        readonly ExceptionDispatchInfo exceptionInfo;
        readonly CancellationToken canceledToken;
        readonly ValueTaskSourceStatus status;

        public FaultedSource(CancellationToken cancellationToken)
        {
            exceptionInfo = null;
            canceledToken = cancellationToken;
            status = ValueTaskSourceStatus.Canceled;
        }

        public FaultedSource(Exception exception)
        {
            Exception actual = exception ?? new InvalidOperationException("EvoTask faulted without an exception instance.");
            exceptionInfo = ExceptionDispatchInfo.Capture(actual);
            if (actual is OperationCanceledException canceled)
            {
                canceledToken = canceled.CancellationToken;
                status = ValueTaskSourceStatus.Canceled;
            }
            else
            {
                canceledToken = CancellationToken.None;
                status = ValueTaskSourceStatus.Faulted;
            }
        }

        public ValueTaskSourceStatus GetStatus(short token)
        {
            return status;
        }

        public bool TryConsumeCanceled(short token, out CancellationToken outToken)
        {
            if (status != ValueTaskSourceStatus.Canceled)
            {
                outToken = CancellationToken.None;
                return false;
            }

            outToken = canceledToken;
            return true;
        }

        void IValueTaskSource.GetResult(short token)
        {
            ThrowFailure();
        }

        public T GetResult(short token)
        {
            ThrowFailure();
            return default;
        }

        void ThrowFailure()
        {
            if (exceptionInfo != null)
            {
                exceptionInfo.Throw();
            }

            throw canceledToken.CanBeCanceled ? new OperationCanceledException(canceledToken) : EvoTask.SharedCanceledException;
        }

        public void OnCompleted(Action<object> continuation, object state, short token, ValueTaskSourceOnCompletedFlags flags)
        {
            continuation(state);
        }
    }
}
