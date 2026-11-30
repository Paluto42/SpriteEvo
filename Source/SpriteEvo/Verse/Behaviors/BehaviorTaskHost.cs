using SpriteEvo.Runtime;
using SpriteEvo.Threading;
using System;
using System.Collections.Generic;
using System.Threading;

namespace SpriteEvo.Behaviors
{
    // 行为脚本的主线程等待宿主；仅限宿主所在主线程调用。
    public class BehaviorTaskHost
    {
        class Waiter<T>
        {
            const int MaxPoolSize = 64;
            const int MaxBatchPoolSize = 16;
            static readonly Stack<Waiter<T>> pool = new();
            static readonly Stack<List<Waiter<T>>> batchPool = new();

            public int Track;
            public string Name;
            public int Generation;

            public CancellationToken Cancellation;
            public BehaviorTaskHost Host;
            public List<Waiter<T>> Waiters;
            public CancellationTokenRegistration Registration;
            public TaskCompletion<T> Source;

            public static Waiter<T> Rent()
            {
                return pool.Count > 0 ? pool.Pop() : new Waiter<T>();
            }

            public void Recycle()
            {
                Generation++;
                Track = 0;
                Name = null;
                Cancellation = default;
                Host = null;
                Waiters = null;
                Registration = default;
                Source = default;
                if (pool.Count < MaxPoolSize)
                {
                    pool.Push(this);
                }
            }

            public static List<Waiter<T>> RentBatch()
            {
                if (batchPool.Count > 0)
                {
                    List<Waiter<T>> list = batchPool.Pop();
                    list.Clear();
                    return list;
                }

                return new(4);
            }

            public static void ReturnBatch(List<Waiter<T>> list)
            {
                list.Clear();
                if (batchPool.Count < MaxBatchPoolSize)
                {
                    batchPool.Push(list);
                }
            }
        }

        readonly EvoTaskLoop loop = new();
        readonly int ownerThread = Environment.CurrentManagedThreadId;

        List<Waiter<bool>> completeWaiters;
        List<Waiter<SkeletonEventData>> eventWaiters;
        List<Waiter<SkeletonAction>> actionWaiters;

        int externalCancellationRequested;
        bool canceled;

        public CancellationToken DetachToken
        {
            get { return loop.LifetimeToken; }
        }

        public EvoTask NextTick(CancellationToken cancellationToken)
        {
            return loop.NextTick(cancellationToken);
        }

        public EvoTask Delay(float seconds, CancellationToken cancellationToken)
        {
            return loop.Delay(seconds, cancellationToken);
        }

        public EvoTask Delay(EvoTaskState state, string timerKey, float defaultSeconds, CancellationToken cancellationToken)
        {
            return loop.Delay(state, timerKey, defaultSeconds, cancellationToken);
        }

        public EvoTask WaitUntil(Func<bool> predicate, CancellationToken cancellationToken)
        {
            return loop.WaitUntil(predicate, cancellationToken);
        }

        public EvoTask WaitComplete(int track, string animationName, CancellationToken cancellationToken)
        {
            if (TryGetCanceled(cancellationToken, out CancellationToken token))
            {
                return EvoTask.FromCanceled(token);
            }

            ArgumentOutOfRangeException.ThrowIfNegative(track);
            return Add(ref completeWaiters, track, animationName, cancellationToken).Task;
        }

        public EvoTask<SkeletonEventData> WaitEvent(string eventName, CancellationToken cancellationToken)
        {
            return TryGetCanceled(cancellationToken, out CancellationToken token)
                ? EvoTask.FromCanceled<SkeletonEventData>(token)
                : Add(ref eventWaiters, 0, eventName, cancellationToken).ResultTask;
        }

        public EvoTask<SkeletonAction> WaitAction(string actionId, CancellationToken cancellationToken)
        {
            return TryGetCanceled(cancellationToken, out CancellationToken token)
                ? EvoTask.FromCanceled<SkeletonAction>(token)
                : Add(ref actionWaiters, 0, actionId, cancellationToken).ResultTask;
        }

        TaskCompletion<T> Add<T>(ref List<Waiter<T>> waiters, int track, string name, CancellationToken token)
        {
            TaskCompletion<T> completion = TaskCompletion<T>.Rent();
            Waiter<T> waiter = Waiter<T>.Rent();
            waiter.Track = track;
            waiter.Name = name;
            waiter.Cancellation = token;
            waiter.Source = completion;
            waiters ??= new(4);
            waiters.Add(waiter);
            if (token.CanBeCanceled && token != DetachToken)
            {
                waiter.Host = this;
                waiter.Waiters = waiters;
                int waiterGeneration = waiter.Generation;
                CancellationTokenRegistration registration = token.UnsafeRegister(static (state, canceledToken) =>
                {
                    Waiter<T> waiting = (Waiter<T>)state;
                    BehaviorTaskHost host = waiting.Host;
                    if (host == null) return;

                    if (Environment.CurrentManagedThreadId == host.ownerThread)
                    {
                        List<Waiter<T>> list = waiting.Waiters;
                        if (list != null && list.Remove(waiting))
                        {
                            waiting.Registration.Unregister();
                            TaskCompletion<T> target = waiting.Source;
                            waiting.Recycle();
                            target.TrySetCanceled(canceledToken);
                        }
                    }
                    else
                    {
                        Volatile.Write(ref host.externalCancellationRequested, 1);
                    }
                }, waiter);
                if (waiter.Generation == waiterGeneration)
                {
                    waiter.Registration = registration;
                }
                else
                {
                    registration.Dispose();
                }
            }
            return completion;
        }

        public void Tick(float deltaSeconds)
        {
            loop.Tick(deltaSeconds);
            if (Volatile.Read(ref externalCancellationRequested) == 0) return;
            Volatile.Write(ref externalCancellationRequested, 0);
            DispatchCanceled(null);
        }

        public void NotifyAnimationCompleted(int track, string animationName)
        {
            Dispatch(completeWaiters, true, track, animationName, true);
        }

        public void NotifyAnimationEvent(in SkeletonEventData eventData)
        {
            Dispatch(eventWaiters, true, 0, eventData.Name, eventData);
        }

        public bool NotifyAction(in SkeletonAction action)
        {
            return Dispatch(actionWaiters, true, 0, action.Id, action);
        }

        bool Dispatch<T>(List<Waiter<T>> waiters, bool notify, int track, string name, T value)
        {
            List<Exception> errors = null;
            bool handled = Dispatch(waiters, notify, track, name, value, ref errors);
            if (errors != null)
            {
                throw new AggregateException(errors);
            }
            return handled;
        }

        void DispatchCanceled(List<Exception> errors)
        {
            Dispatch(completeWaiters, false, 0, null, false, ref errors);
            Dispatch(eventWaiters, false, 0, null, default, ref errors);
            Dispatch(actionWaiters, false, 0, null, default, ref errors);
            if (errors != null)
            {
                throw new AggregateException(errors);
            }
        }

        bool Dispatch<T>(List<Waiter<T>> waiters, bool notify, int track, string name, T value, ref List<Exception> errors)
        {
            if (waiters == null || waiters.Count == 0) return false;

            List<Waiter<T>> ready = null;
            int keep = 0;
            for (int index = 0; index < waiters.Count; index++)
            {
                Waiter<T> waiter = waiters[index];
                if (canceled || waiter.Cancellation.IsCancellationRequested ||
                    (notify && waiter.Track == track && (waiter.Name == null || waiter.Name == name)))
                {
                    ready ??= Waiter<T>.RentBatch();
                    ready.Add(waiter);
                }
                else
                {
                    waiters[keep++] = waiter;
                }
            }
            if (ready == null) return false;

            waiters.RemoveRange(keep, waiters.Count - keep);
            bool handled = false;
            try
            {
                for (int index = 0; index < ready.Count; index++)
                {
                    Waiter<T> waiter = ready[index];
                    try
                    {
                        waiter.Registration.Dispose();
                        CancellationToken waiterToken = waiter.Cancellation;
                        TaskCompletion<T> target = waiter.Source;
                        waiter.Recycle();
                        if (TryGetCanceled(waiterToken, out CancellationToken token))
                        {
                            target.TrySetCanceled(token);
                        }
                        else
                        {
                            handled |= target.TrySetResult(value);
                        }
                    }
                    catch (Exception exception)
                    {
                        errors ??= [];
                        errors.Add(exception);
                    }
                }
            }
            finally
            {
                Waiter<T>.ReturnBatch(ready);
            }
            return handled;
        }

        public void CancelAll()
        {
            if (canceled) return;

            canceled = true;
            List<Exception> errors = null;
            try
            {
                loop.CancelAll();
            }
            catch (Exception exception)
            {
                errors = [exception];
            }
            DispatchCanceled(errors);
        }

        public void Dispose()
        {
            try
            {
                CancelAll();
            }
            finally
            {
                loop.Dispose();
            }
        }

        bool TryGetCanceled(CancellationToken cancellationToken, out CancellationToken canceledToken)
        {
            if (canceled)
            {
                canceledToken = loop.LifetimeToken;
                return true;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                canceledToken = cancellationToken;
                return true;
            }

            canceledToken = CancellationToken.None;
            return false;
        }
    }
}
