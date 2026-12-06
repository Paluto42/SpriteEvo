using SpriteEvo.Threading;
using System;
using System.Collections.Generic;
using System.Threading;
using Verse;

namespace SpriteEvo.Runtime
{
    internal interface IAnimationWaitTarget
    {
        bool CanWaitForAnimation { get; }
        string NormalizeAnimationName(string animationName);
    }

    public static class SkeletonControllerExtensions
    {
        static readonly object pendingCancelGate = new();
        static readonly Queue<AnimationCompleteWaiter> pendingCrossThreadCancels = new();
        static readonly Dictionary<ISkeletonController, List<AnimationCompleteWaiter>> activeWaitersByController = new(ReferenceEqualityComparer.Instance);
        static readonly Stack<List<AnimationCompleteWaiter>> waiterListPool = new();
        static int pendingCancelCount;

        // 判断动画器实例是否非空且尚未释放。
        public static bool IsUsable(this SkeletonAnimatorBase animator)
        {
            return animator != null && !animator.IsDisposed;
        }

        // 等待控制器 0 号轨道上指定动画播放完成；若 animationName 为空则等待 0 号轨道任意动画完成。
        public static EvoTask WaitAnimationComplete(this ISkeletonController controller, string animationName)
        {
            return WaitAnimationComplete(controller, 0, animationName, CancellationToken.None);
        }

        // 等待控制器指定轨道上的动画播放完成；必须在主线程发起，后台取消请求会在主线程排空并交付续体。
        public static EvoTask WaitAnimationComplete(this ISkeletonController controller, int track, string animationName, CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested) return EvoTask.FromCanceled(cancellationToken);
            ArgumentOutOfRangeException.ThrowIfNegative(track);
            if (controller == null) return EvoTask.FromCanceled();
            if (!UnityData.IsInMainThread)
            {
                throw new InvalidOperationException("WaitAnimationComplete must start on the main thread.");
            }
            if (controller is IAnimationWaitTarget { CanWaitForAnimation: false }) return EvoTask.FromCanceled();

            AnimationCompleteWaiter waiter = new(controller, track, NormalizeForController(controller, animationName), cancellationToken);
            return waiter.Task;
        }

        // 变体热换后取消在新骨架对应轨道上已不存在的动画等待，避免挂死或被后续同名重播误唤醒。
        internal static void CancelUnmigratedWaitersForController(ISkeletonController controller)
        {
            if (controller == null || !activeWaitersByController.TryGetValue(controller, out List<AnimationCompleteWaiter> waiters) || waiters.Count == 0)
            {
                return;
            }

            List<AnimationCompleteWaiter> stale = null;
            for (int index = 0; index < waiters.Count; index++)
            {
                AnimationCompleteWaiter waiter = waiters[index];
                string current = controller.GetAnimation(waiter.TargetTrack);
                if (string.IsNullOrEmpty(current) ||
                    (!string.IsNullOrEmpty(waiter.TargetAnimation) && current != waiter.TargetAnimation && !controller.HasAnimation(waiter.TargetAnimation)))
                {
                    (stale ??= []).Add(waiter);
                }
            }
            if (stale == null) return;

            for (int index = 0; index < stale.Count; index++)
            {
                stale[index].TryCancelOnMainThread(CancellationToken.None);
            }
        }

        static string NormalizeForController(ISkeletonController controller, string animationName)
        {
            if (string.IsNullOrEmpty(animationName)) return animationName;

            return controller is IAnimationWaitTarget target
                ? target.NormalizeAnimationName(animationName)
                : animationName;
        }

        // 在主线程排空来自后台线程的取消请求，避免将续体和无锁任务池拉到后台线程执行。
        internal static void DrainPendingCancellations()
        {
            if (!UnityData.IsInMainThread || Volatile.Read(ref pendingCancelCount) == 0) return;

            while (true)
            {
                AnimationCompleteWaiter waiter;
                lock (pendingCancelGate)
                {
                    if (pendingCrossThreadCancels.Count == 0)
                    {
                        Volatile.Write(ref pendingCancelCount, 0);
                        return;
                    }

                    waiter = pendingCrossThreadCancels.Dequeue();
                    Volatile.Write(ref pendingCancelCount, pendingCrossThreadCancels.Count);
                }

                waiter.TryCancelOnMainThread(CancellationToken.None);
            }
        }

        // 宿主销毁或释放控制器前在主线程取消所有挂起的动画完成等待，防止任务永久保持 Pending。
        internal static void CancelWaitersForController(ISkeletonController controller)
        {
            if (controller == null || !activeWaitersByController.Remove(controller, out List<AnimationCompleteWaiter> waiters))
            {
                return;
            }

            try
            {
                List<Exception> errors = null;
                for (int index = 0; index < waiters.Count; index++)
                {
                    try
                    {
                        waiters[index].TryCancelOnMainThread(CancellationToken.None);
                    }
                    catch (Exception exception)
                    {
                        (errors ??= []).Add(exception);
                    }
                }
                if (errors != null) throw new AggregateException(errors);
            }
            finally
            {
                ReturnWaiterList(waiters);
            }
        }

        static void RegisterWaiter(ISkeletonController controller, AnimationCompleteWaiter waiter)
        {
            if (!activeWaitersByController.TryGetValue(controller, out List<AnimationCompleteWaiter> waiters))
            {
                waiters = RentWaiterList();
                activeWaitersByController[controller] = waiters;
            }
            waiters.Add(waiter);
        }

        static void UnregisterWaiter(ISkeletonController controller, AnimationCompleteWaiter waiter)
        {
            if (!activeWaitersByController.TryGetValue(controller, out List<AnimationCompleteWaiter> waiters)) return;

            waiters.Remove(waiter);
            if (waiters.Count == 0)
            {
                activeWaitersByController.Remove(controller);
                ReturnWaiterList(waiters);
            }
        }

        static List<AnimationCompleteWaiter> RentWaiterList()
        {
            if (waiterListPool.Count > 0)
            {
                List<AnimationCompleteWaiter> list = waiterListPool.Pop();
                list.Clear();
                return list;
            }

            return new(2);
        }

        static void ReturnWaiterList(List<AnimationCompleteWaiter> list)
        {
            list.Clear();
            if (waiterListPool.Count < 16)
            {
                waiterListPool.Push(list);
            }
        }

        static void EnqueueCrossThreadCancel(AnimationCompleteWaiter waiter)
        {
            lock (pendingCancelGate)
            {
                pendingCrossThreadCancels.Enqueue(waiter);
                Volatile.Write(ref pendingCancelCount, pendingCrossThreadCancels.Count);
            }
        }

        sealed class AnimationCompleteWaiter
        {
            readonly ISkeletonController controller;
            readonly int targetTrack;
            readonly string targetAnimation;
            readonly TaskCompletion<bool> completion = TaskCompletion<bool>.Rent();
            readonly CancellationToken cancellationToken;
            CancellationTokenRegistration registration;
            int settled;
            int cancelRequested;

            public int TargetTrack => targetTrack;

            public string TargetAnimation => targetAnimation;

            public EvoTask Task => completion.Task;

            public AnimationCompleteWaiter(ISkeletonController controller, int track, string animationName, CancellationToken cancellationToken)
            {
                this.controller = controller;
                targetTrack = track;
                targetAnimation = animationName;
                this.cancellationToken = cancellationToken;
                RegisterWaiter(controller, this);
                controller.AnimationCompleted += OnAnimationCompleted;
                if (cancellationToken.CanBeCanceled)
                {
                    CancellationTokenRegistration reg = cancellationToken.UnsafeRegister(
                        static state => ((AnimationCompleteWaiter)state).OnTokenCanceled(),
                        this);
                    if (Volatile.Read(ref settled) == 0)
                    {
                        registration = reg;
                    }
                    else
                    {
                        reg.Dispose();
                    }
                }
            }

            void OnAnimationCompleted(int track, string animationName)
            {
                if (track != targetTrack) return;
                if (!string.IsNullOrEmpty(targetAnimation) && animationName != targetAnimation)
                {
                    return;
                }
                if (Interlocked.Exchange(ref settled, 1) != 0) return;

                CleanupOnMainThread(false);
                if (Volatile.Read(ref cancelRequested) != 0 || cancellationToken.IsCancellationRequested)
                {
                    completion.TrySetCanceled(cancellationToken);
                }
                else
                {
                    completion.TrySetResult(true);
                }
            }

            void OnTokenCanceled()
            {
                if (UnityData.IsInMainThread)
                {
                    if (Interlocked.Exchange(ref settled, 1) != 0) return;

                    CleanupOnMainThread(true);
                    completion.TrySetCanceled(cancellationToken);
                    return;
                }

                if (Volatile.Read(ref settled) != 0) return;
                if (Interlocked.Exchange(ref cancelRequested, 1) != 0) return;

                EnqueueCrossThreadCancel(this);
            }

            internal void TryCancelOnMainThread(CancellationToken fallbackToken)
            {
                if (Interlocked.Exchange(ref settled, 1) != 0) return;

                CleanupOnMainThread(false);
                CancellationToken token = cancellationToken.IsCancellationRequested ? cancellationToken : fallbackToken;
                completion.TrySetCanceled(token);
            }

            void CleanupOnMainThread(bool fromCallback)
            {
                controller.AnimationCompleted -= OnAnimationCompleted;
                UnregisterWaiter(controller, this);
                if (fromCallback)
                {
                    registration.Unregister();
                }
                else
                {
                    registration.Dispose();
                }
                registration = default;
            }
        }

        public static bool SetAnimationIfChanged(this ISkeletonController controller, string animationName, bool loop)
        {
            return SetAnimationIfChanged(controller, 0, animationName, loop);
        }

        public static bool SetAnimationIfChanged(this ISkeletonController controller, int track, string animationName, bool loop)
        {
            if (controller == null || track < 0 || string.IsNullOrEmpty(animationName)) return false;

            string normalized = NormalizeForController(controller, animationName);
            if (controller.GetAnimation(track) == normalized &&
                controller.GetLoop(track) == loop)
            {
                return true;
            }

            return controller.SetAnimation(track, animationName, loop);
        }

        public static bool SetAnimationIfChanged(this ISkeletonController controller, int track, string animationName, bool loop, float mixDuration)
        {
            if (controller == null || track < 0 || string.IsNullOrEmpty(animationName) || !float.IsFinite(mixDuration) || mixDuration < 0f)
            {
                return false;
            }

            string normalized = NormalizeForController(controller, animationName);
            if (controller.GetAnimation(track) == normalized &&
                controller.GetLoop(track) == loop)
            {
                return true;
            }

            return controller.SetAnimation(track, animationName, loop, mixDuration);
        }

        public static bool PlayAnimationInFixedTime(this ISkeletonController controller, string animationName, float targetDuration)
        {
            return PlayAnimationInFixedTime(controller, 0, animationName, false, targetDuration);
        }

        public static bool PlayAnimationInFixedTime(this ISkeletonController controller, int track, string animationName, bool loop, float targetDuration)
        {
            if (controller == null || track < 0 || string.IsNullOrEmpty(animationName) || !float.IsFinite(targetDuration) || targetDuration <= 0f)
            {
                return false;
            }

            if (!TryGetFixedTimeScale(controller, animationName, targetDuration, out float scale)) return false;
            return controller.SetAnimation(track, animationName, loop) && controller.SetTrackTimeScale(track, scale);
        }

        public static bool PlayAnimationInFixedTime(this ISkeletonController controller, int track, string animationName, bool loop, float targetDuration, float mixDuration)
        {
            if (controller == null ||
                track < 0 ||
                string.IsNullOrEmpty(animationName) ||
                !float.IsFinite(targetDuration) ||
                targetDuration <= 0f ||
                !float.IsFinite(mixDuration) ||
                mixDuration < 0f)
            {
                return false;
            }

            if (!TryGetFixedTimeScale(controller, animationName, targetDuration, out float scale)) return false;
            return controller.SetAnimation(track, animationName, loop, mixDuration) && controller.SetTrackTimeScale(track, scale);
        }

        static bool TryGetFixedTimeScale(ISkeletonController controller, string animationName, float targetDuration, out float scale)
        {
            scale = 0f;
            float globalScale = controller.TimeScale;
            // 按传给 Advance 的外部时长折算轨道倍速；全局暂停（TimeScale <= 0）时无法按时播完。
            if (!float.IsFinite(globalScale) || globalScale <= 0f) return false;
            if (!controller.TryGetAnimationDuration(animationName, out float duration) || duration <= 0f) return false;

            scale = duration / (targetDuration * globalScale);
            return float.IsFinite(scale) && scale > 0f;
        }
    }
}
