using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks.Sources;

namespace SpriteEvo.Threading
{
    public struct EvoTaskMethodBuilder
    {
        EvoTaskMethodBuilder<bool> inner;

        public static EvoTaskMethodBuilder Create()
        {
            return default;
        }

        public EvoTask Task => inner.Task.WithoutResult();

        public void Start<TStateMachine>(ref TStateMachine stateMachine) where TStateMachine : IAsyncStateMachine
        {
            inner.Start(ref stateMachine);
        }

        // 状态机副本由状态盒持有，此处有意为空操作。
        public void SetStateMachine(IAsyncStateMachine stateMachine)
        {
            inner.SetStateMachine(stateMachine);
        }

        public void SetResult()
        {
            inner.SetResult(true);
        }

        public void SetException(Exception exception)
        {
            inner.SetException(exception);
        }

        public void AwaitOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
            where TAwaiter : INotifyCompletion
            where TStateMachine : IAsyncStateMachine
        {
            inner.AwaitOnCompleted(ref awaiter, ref stateMachine);
        }

        public void AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
            where TAwaiter : ICriticalNotifyCompletion
            where TStateMachine : IAsyncStateMachine
        {
            inner.AwaitUnsafeOnCompleted(ref awaiter, ref stateMachine);
        }
    }

    public struct EvoTaskMethodBuilder<T>
    {
        IAsyncStateBox<T> box;
        IValueTaskSource<T> syncFaulted;
        T syncResult;

        public static EvoTaskMethodBuilder<T> Create()
        {
            return default;
        }

        public EvoTask<T> Task
        {
            get
            {
                if (box != null) return new EvoTask<T>(box, box.Token);

                if (syncFaulted != null) return new EvoTask<T>(syncFaulted, 0);

                return new EvoTask<T>(syncResult);
            }
        }

        public void Start<TStateMachine>(ref TStateMachine stateMachine)
            where TStateMachine : IAsyncStateMachine
        {
            stateMachine.MoveNext();
        }

        public void SetStateMachine(IAsyncStateMachine stateMachine)
        {
        }

        public void SetResult(T result)
        {
            if (box != null)
            {
                box.SetResult(result);
                return;
            }

            syncResult = result;
        }

        public void SetException(Exception exception)
        {
            if (box != null)
            {
                box.SetException(exception);
                return;
            }

            syncFaulted = new FaultedSource<T>(exception);
        }

        public void AwaitOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
            where TAwaiter : INotifyCompletion
            where TStateMachine : IAsyncStateMachine
        {
            Capture(ref stateMachine);

            awaiter.OnCompleted(box.MoveNextAction);
        }

        public void AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
            where TAwaiter : ICriticalNotifyCompletion
            where TStateMachine : IAsyncStateMachine
        {
            Capture(ref stateMachine);

            awaiter.UnsafeOnCompleted(box.MoveNextAction);
        }

        void Capture<TStateMachine>(ref TStateMachine stateMachine) where TStateMachine : IAsyncStateMachine
        {
            if (box == null)
            {
                AsyncStateBox<TStateMachine, T> rented = AsyncStateBox<TStateMachine, T>.Rent();
                // 必须先写入 builder 字段再拷贝状态机，避免恢复时副本内的 box 仍为 null。
                box = rented;
                rented.Capture(ref stateMachine);
            }
        }
    }

    internal interface IAsyncStateBox<T> : IValueTaskSource<T>, IValueTaskSource, ICancelSuppressibleSource
    {
        short Token { get; }
        Action MoveNextAction { get; }
        void SetResult(T result);
        void SetException(Exception exception);
    }

    internal class AsyncStateBox<TStateMachine, TResult> : IAsyncStateBox<TResult> where TStateMachine : IAsyncStateMachine
    {
        const int MaxPoolSize = 64;
        static readonly Stack<AsyncStateBox<TStateMachine, TResult>> pool = new();

        ManualResetValueTaskSourceCore<TResult> core;
        TStateMachine stateMachine;
        CancellationToken canceledToken;
        readonly Action moveNextAction;

        AsyncStateBox()
        {
            core.RunContinuationsAsynchronously = false;
            moveNextAction = RunMoveNext;
        }

        public short Token
        {
            get { return core.Version; }
        }

        public Action MoveNextAction
        {
            get { return moveNextAction; }
        }

        public static AsyncStateBox<TStateMachine, TResult> Rent()
        {
            AsyncStateBox<TStateMachine, TResult> instance = pool.Count > 0 ? pool.Pop() : new AsyncStateBox<TStateMachine, TResult>();
            instance.core.RunContinuationsAsynchronously = false;
            instance.canceledToken = default;
            return instance;
        }

        public void Capture(ref TStateMachine machine)
        {
            stateMachine = machine;
        }

        public void SetResult(TResult result)
        {
            core.SetResult(result);
        }

        public void SetException(Exception exception)
        {
            if (exception is OperationCanceledException canceled)
            {
                canceledToken = canceled.CancellationToken;
            }

            core.SetException(exception);
        }

        public ValueTaskSourceStatus GetStatus(short token)
        {
            return core.GetStatus(token);
        }

        public bool TryConsumeCanceled(short token, out CancellationToken outToken)
        {
            ValueTaskSourceStatus status = core.GetStatus(token);
            if (status == ValueTaskSourceStatus.Pending)
            {
                throw new InvalidOperationException("Task has not completed.");
            }
            if (status != ValueTaskSourceStatus.Canceled)
            {
                outToken = CancellationToken.None;
                return false;
            }

            outToken = canceledToken;
            Recycle();
            return true;
        }

        void IValueTaskSource.GetResult(short token)
        {
            GetResult(token);
        }

        public TResult GetResult(short token)
        {
            if (GetStatus(token) == ValueTaskSourceStatus.Pending)
            {
                throw new InvalidOperationException("Task has not completed.");
            }

            try
            {
                return core.GetResult(token);
            }
            finally
            {
                Recycle();
            }
        }

        void Recycle()
        {
            stateMachine = default;
            canceledToken = default;
            core.Reset();
            // 版本回绕后不再复用这个盒子，避免很早以前的 awaiter 再次命中。
            if (core.Version != 0 && pool.Count < MaxPoolSize)
            {
                pool.Push(this);
            }
        }

        public void OnCompleted(Action<object> continuation, object state, short token, ValueTaskSourceOnCompletedFlags flags)
        {
            core.OnCompleted(continuation, state, token, ValueTaskSourceOnCompletedFlags.None);
        }

        void RunMoveNext()
        {
            stateMachine.MoveNext();
        }
    }

    // 时钟与宿主等待器持有值类型代次句柄，迟到的完成通知不会误写到下一次复用。
    internal struct TaskCompletion<T>
    {
        class Box : IValueTaskSource<T>, IValueTaskSource, ICancelSuppressibleSource
        {
            const int MaxPoolSize = 64;
            [ThreadStatic]
            static Stack<Box> pool;
            public ManualResetValueTaskSourceCore<T> Core;
            public long Generation;
            public bool IsCanceled;
            public CancellationToken CanceledToken;

            public static Box Rent()
            {
                Box instance = pool is { Count: > 0 } ? pool.Pop() : new Box();
                instance.Core.RunContinuationsAsynchronously = false;
                instance.IsCanceled = false;
                instance.CanceledToken = default;
                return instance;
            }

            public ValueTaskSourceStatus GetStatus(short token)
            {
                ValueTaskSourceStatus status = Core.GetStatus(token);
                if (status == ValueTaskSourceStatus.Succeeded && IsCanceled) return ValueTaskSourceStatus.Canceled;
                return status;
            }

            public bool TryConsumeCanceled(short token, out CancellationToken outToken)
            {
                ValueTaskSourceStatus status = GetStatus(token);
                if (status == ValueTaskSourceStatus.Pending)
                {
                    throw new InvalidOperationException("Task has not completed.");
                }
                if (status != ValueTaskSourceStatus.Canceled)
                {
                    outToken = CancellationToken.None;
                    return false;
                }

                outToken = CanceledToken;
                Recycle();
                return true;
            }

            public T GetResult(short token)
            {
                if (GetStatus(token) == ValueTaskSourceStatus.Pending)
                {
                    throw new InvalidOperationException("Task has not completed.");
                }

                bool wasCanceled = IsCanceled;
                CancellationToken tokenCopy = CanceledToken;
                try
                {
                    T value = Core.GetResult(token);
                    if (wasCanceled)
                    {
                        throw tokenCopy.CanBeCanceled ? new OperationCanceledException(tokenCopy) : EvoTask.SharedCanceledException;
                    }
                    return value;
                }
                finally
                {
                    Recycle();
                }
            }

            void Recycle()
            {
                IsCanceled = false;
                CanceledToken = default;
                Core.Reset();
                Generation++;
                pool ??= new();
                if (Core.Version != 0 && pool.Count < MaxPoolSize)
                {
                    pool.Push(this);
                }
            }

            void IValueTaskSource.GetResult(short token) => GetResult(token);

            public void OnCompleted(Action<object> continuation, object state, short token, ValueTaskSourceOnCompletedFlags flags)
            {
                Core.OnCompleted(continuation, state, token, ValueTaskSourceOnCompletedFlags.None);
            }
        }

        readonly Box box;
        readonly long generation;

        TaskCompletion(Box box)
        {
            this.box = box;
            generation = box.Generation;
        }

        internal static TaskCompletion<T> Rent() => new(Box.Rent());
        internal short Token => unchecked((short)generation);
        internal EvoTask Task => new(box, Token);
        internal EvoTask<T> ResultTask => new(box, Token);

        internal bool TrySetResult(T value)
        {
            if (box == null || generation != box.Generation || box.GetStatus(Token) != ValueTaskSourceStatus.Pending) return false;
            box.Core.SetResult(value);
            return true;
        }

        internal bool TrySetCanceled(CancellationToken cancellationToken)
        {
            if (box == null || generation != box.Generation || box.GetStatus(Token) != ValueTaskSourceStatus.Pending) return false;
            box.IsCanceled = true;
            box.CanceledToken = cancellationToken;
            box.Core.SetResult(default);
            return true;
        }

        internal bool TrySetException(Exception exception)
        {
            if (box == null || generation != box.Generation || box.GetStatus(Token) != ValueTaskSourceStatus.Pending) return false;
            if (exception is OperationCanceledException canceled)
            {
                box.CanceledToken = canceled.CancellationToken;
            }
            box.Core.SetException(exception ?? new InvalidOperationException("EvoTask faulted without an exception instance."));
            return true;
        }

        Box GetBox(short token)
        {
            if (box == null || generation != box.Generation || token != Token)
            {
                throw new InvalidOperationException("Invalid task generation.");
            }
            return box;
        }

        internal ValueTaskSourceStatus GetStatus(short token) => GetBox(token).GetStatus(token);
        internal bool TryConsumeCanceled(short token, out CancellationToken canceledToken) => GetBox(token).TryConsumeCanceled(token, out canceledToken);
        internal T GetResult(short token) => GetBox(token).GetResult(token);
        internal void OnCompleted(Action<object> continuation, object state, short token, ValueTaskSourceOnCompletedFlags flags)
        {
            GetBox(token).OnCompleted(continuation, state, token, flags);
        }
    }

    /// <summary>主线程一次性异步完成源；每次创建仅允许完成和消费一次，禁止在后台线程直接调用。</summary>
    public class EvoTaskSource : IValueTaskSource, ICancelSuppressibleSource
    {
        readonly TaskCompletion<bool> completion = TaskCompletion<bool>.Rent();

        EvoTaskSource()
        {
        }

        public static EvoTaskSource Create() => new();

        public short Token => completion.Token;

        public EvoTask Task => new(this, Token);

        public bool TrySetResult() => completion.TrySetResult(true);

        public bool TrySetCanceled(CancellationToken cancellationToken) => completion.TrySetCanceled(cancellationToken);

        public bool TrySetException(Exception exception) => completion.TrySetException(exception);

        public ValueTaskSourceStatus GetStatus(short token) => completion.GetStatus(token);

        public void GetResult(short token) => completion.GetResult(token);

        bool ICancelSuppressibleSource.TryConsumeCanceled(short token, out CancellationToken canceledToken)
        {
            return completion.TryConsumeCanceled(token, out canceledToken);
        }

        public void OnCompleted(Action<object> continuation, object state, short token, ValueTaskSourceOnCompletedFlags flags)
        {
            completion.OnCompleted(continuation, state, token, flags);
        }
    }

    /// <summary>主线程带返回值的一次性异步完成源；每次创建仅允许完成和消费一次，禁止在后台线程直接调用。</summary>
    public class EvoTaskSource<T> : IValueTaskSource<T>, IValueTaskSource, ICancelSuppressibleSource
    {
        readonly TaskCompletion<T> completion = TaskCompletion<T>.Rent();

        EvoTaskSource()
        {
        }

        public static EvoTaskSource<T> Create() => new();

        public short Token => completion.Token;

        public EvoTask<T> Task => new(this, Token);

        public bool TrySetResult(T value) => completion.TrySetResult(value);

        public bool TrySetCanceled(CancellationToken cancellationToken) => completion.TrySetCanceled(cancellationToken);

        public bool TrySetException(Exception exception) => completion.TrySetException(exception);

        public ValueTaskSourceStatus GetStatus(short token) => completion.GetStatus(token);

        public T GetResult(short token) => completion.GetResult(token);

        void IValueTaskSource.GetResult(short token) => GetResult(token);

        bool ICancelSuppressibleSource.TryConsumeCanceled(short token, out CancellationToken canceledToken)
        {
            return completion.TryConsumeCanceled(token, out canceledToken);
        }

        public void OnCompleted(Action<object> continuation, object state, short token, ValueTaskSourceOnCompletedFlags flags)
        {
            completion.OnCompleted(continuation, state, token, flags);
        }
    }

    internal sealed class FixedAnyWaiter
    {
        const int MaxPoolSize = 32;
        static readonly Stack<FixedAnyWaiter> pool = new();
        static readonly Action<object> Branch0Callback = static state => ((FixedAnyWaiter)state).FinishBranch(0);
        static readonly Action<object> Branch1Callback = static state => ((FixedAnyWaiter)state).FinishBranch(1);
        static readonly Action<object> Branch2Callback = static state => ((FixedAnyWaiter)state).FinishBranch(2);

        TaskCompletion<int> completion;
        EvoTask task0;
        EvoTask task1;
        EvoTask task2;
        int remaining;
        bool settled;

        public static EvoTask<int> Start(EvoTask t0, EvoTask t1)
        {
            FixedAnyWaiter waiter = pool.Count > 0 ? pool.Pop() : new FixedAnyWaiter();
            return waiter.Run(2, t0, t1, default);
        }

        public static EvoTask<int> Start(EvoTask t0, EvoTask t1, EvoTask t2)
        {
            FixedAnyWaiter waiter = pool.Count > 0 ? pool.Pop() : new FixedAnyWaiter();
            return waiter.Run(3, t0, t1, t2);
        }

        EvoTask<int> Run(int count, EvoTask t0, EvoTask t1, EvoTask t2)
        {
            completion = TaskCompletion<int>.Rent();
            EvoTask<int> resultTask = completion.ResultTask;
            task0 = t0;
            task1 = t1;
            task2 = t2;
            remaining = count;
            settled = false;

            Attach(0, t0, Branch0Callback);
            Attach(1, t1, Branch1Callback);
            if (count == 3) Attach(2, t2, Branch2Callback);
            return resultTask;
        }

        void Attach(int index, EvoTask task, Action<object> callback)
        {
            if (task.IsCompleted)
            {
                FinishBranch(index);
                return;
            }

            task.OnCompletedRaw(callback, this);
        }

        void FinishBranch(int index)
        {
            EvoTask branch = index switch
            {
                0 => task0,
                1 => task1,
                _ => task2
            };
            if (index == 0) task0 = default;
            else if (index == 1) task1 = default;
            else task2 = default;

            // 胜出与落败分支都必须消费结果，确保底层状态盒归还到对象池。
            branch.ConsumeResult(out bool isCanceled, out CancellationToken canceledToken, out Exception failure);

            bool isWinner = !settled;
            if (isWinner) settled = true;

            TaskCompletion<int> target = completion;
            remaining--;
            if (remaining == 0)
            {
                completion = default;
                settled = false;
                if (pool.Count < MaxPoolSize)
                {
                    pool.Push(this);
                }
            }

            if (!isWinner)
            {
                if (failure != null) EvoTask.ReportError(failure);
                return;
            }

            if (isCanceled)
            {
                target.TrySetCanceled(canceledToken);
            }
            else if (failure != null)
            {
                target.TrySetException(failure);
            }
            else
            {
                target.TrySetResult(index);
            }
        }
    }

    internal sealed class FixedAllWaiter
    {
        const int MaxPoolSize = 32;
        static readonly Stack<FixedAllWaiter> pool = new();
        static readonly Action<object> Branch0Callback = static state => ((FixedAllWaiter)state).FinishBranch(0);
        static readonly Action<object> Branch1Callback = static state => ((FixedAllWaiter)state).FinishBranch(1);
        static readonly Action<object> Branch2Callback = static state => ((FixedAllWaiter)state).FinishBranch(2);

        TaskCompletion<bool> completion;
        EvoTask task0;
        EvoTask task1;
        EvoTask task2;
        int remaining;
        Exception firstException;
        bool hasCanceled;
        CancellationToken canceledToken;

        public static EvoTask Start(EvoTask t0, EvoTask t1)
        {
            FixedAllWaiter waiter = pool.Count > 0 ? pool.Pop() : new FixedAllWaiter();
            return waiter.Run(2, t0, t1, default);
        }

        public static EvoTask Start(EvoTask t0, EvoTask t1, EvoTask t2)
        {
            FixedAllWaiter waiter = pool.Count > 0 ? pool.Pop() : new FixedAllWaiter();
            return waiter.Run(3, t0, t1, t2);
        }

        EvoTask Run(int count, EvoTask t0, EvoTask t1, EvoTask t2)
        {
            completion = TaskCompletion<bool>.Rent();
            EvoTask resultTask = completion.Task;
            task0 = t0;
            task1 = t1;
            task2 = t2;
            remaining = count;
            firstException = null;
            hasCanceled = false;
            canceledToken = CancellationToken.None;

            Attach(0, t0, Branch0Callback);
            Attach(1, t1, Branch1Callback);
            if (count == 3) Attach(2, t2, Branch2Callback);
            return resultTask;
        }

        void Attach(int index, EvoTask task, Action<object> callback)
        {
            if (task.IsCompleted)
            {
                FinishBranch(index);
                return;
            }

            task.OnCompletedRaw(callback, this);
        }

        void FinishBranch(int index)
        {
            EvoTask branch = index switch
            {
                0 => task0,
                1 => task1,
                _ => task2
            };
            if (index == 0) task0 = default;
            else if (index == 1) task1 = default;
            else task2 = default;

            branch.ConsumeResult(out bool branchCanceled, out CancellationToken branchToken, out Exception failure);
            if (failure != null)
            {
                if (firstException == null)
                {
                    firstException = failure;
                }
                else
                {
                    firstException = new AggregateException(firstException, failure);
                }
            }
            else if (branchCanceled && !hasCanceled)
            {
                hasCanceled = true;
                canceledToken = branchToken;
            }

            remaining--;
            if (remaining > 0) return;

            TaskCompletion<bool> target = completion;
            Exception finalError = firstException;
            bool finalCanceled = hasCanceled;
            CancellationToken finalToken = canceledToken;

            completion = default;
            firstException = null;
            hasCanceled = false;
            canceledToken = CancellationToken.None;
            if (pool.Count < MaxPoolSize)
            {
                pool.Push(this);
            }

            if (finalError != null)
            {
                target.TrySetException(finalError);
            }
            else if (finalCanceled)
            {
                target.TrySetCanceled(finalToken);
            }
            else
            {
                target.TrySetResult(true);
            }
        }
    }

    internal class AnyBranchWaiter
    {
        readonly TaskCompletion<int> source;
        bool settled;

        public AnyBranchWaiter(EvoTask[] tasks)
        {
            source = TaskCompletion<int>.Rent();
            for (int index = 0; index < tasks.Length; index++)
            {
                int capturedIndex = index;
                EvoTask branch = tasks[index];
                if (branch.IsCompleted)
                {
                    OnBranchFinished(capturedIndex, branch);
                }
                else
                {
                    EvoTask.Awaiter awaiter = branch.GetAwaiter();
                    awaiter.UnsafeOnCompleted(() => OnBranchFinished(capturedIndex, branch));
                }
            }
        }

        public EvoTask<int> Task
        {
            get { return source.ResultTask; }
        }

        void OnBranchFinished(int index, EvoTask branch)
        {
            // 胜出与落败分支都必须消费结果，确保底层状态盒归还到对象池。
            branch.ConsumeResult(out bool isCanceled, out CancellationToken canceledToken, out Exception failure);

            if (settled)
            {
                if (failure != null) EvoTask.ReportError(failure);
                return;
            }

            settled = true;
            if (isCanceled)
            {
                source.TrySetCanceled(canceledToken);
            }
            else if (failure != null)
            {
                source.TrySetException(failure);
            }
            else
            {
                source.TrySetResult(index);
            }
        }
    }

    internal class AllBranchesWaiter
    {
        readonly TaskCompletion<bool> source;
        int remaining;
        Exception firstException;
        bool hasCanceled;
        CancellationToken canceledToken;

        public AllBranchesWaiter(EvoTask[] tasks)
        {
            source = TaskCompletion<bool>.Rent();
            remaining = tasks.Length;
            for (int index = 0; index < tasks.Length; index++)
            {
                EvoTask branch = tasks[index];
                if (branch.IsCompleted)
                {
                    OnBranchFinished(branch);
                }
                else
                {
                    EvoTask.Awaiter awaiter = branch.GetAwaiter();
                    awaiter.UnsafeOnCompleted(() => OnBranchFinished(branch));
                }
            }
        }

        public EvoTask Task
        {
            get { return source.Task; }
        }

        void OnBranchFinished(EvoTask branch)
        {
            branch.ConsumeResult(out bool branchCanceled, out CancellationToken branchToken, out Exception failure);
            if (failure != null)
            {
                if (firstException == null)
                {
                    firstException = failure;
                }
                else
                {
                    firstException = new AggregateException(firstException, failure);
                }
            }
            else if (branchCanceled && !hasCanceled)
            {
                hasCanceled = true;
                canceledToken = branchToken;
            }

            remaining--;
            if (remaining > 0) return;

            if (firstException != null)
            {
                source.TrySetException(firstException);
            }
            else if (hasCanceled)
            {
                source.TrySetCanceled(canceledToken);
            }
            else
            {
                source.TrySetResult(true);
            }
        }
    }
}
