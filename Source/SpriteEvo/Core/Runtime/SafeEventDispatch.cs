using System;
using Verse;

namespace SpriteEvo.Runtime
{
    internal static class SafeEventDispatch
    {
        public static void Invoke(Action<int, string> handlers, string source, int track, string name)
        {
            Invoke<object>(handlers, source, track, name, null, null);
        }

        public static void Invoke<TState>(
            Action<int, string> handlers,
            string source,
            int track,
            string name,
            TState state,
            Func<TState, bool> shouldContinue)
        {
            if (handlers == null) return;

            foreach (Action<int, string> handler in Delegate.EnumerateInvocationList(handlers))
            {
                if (shouldContinue != null && !shouldContinue(state)) return;

                try
                {
                    handler(track, name);
                }
                catch (Exception exception)
                {
                    int key = Gen.HashCombine(
                        source.GetHashCode(),
                        Gen.HashCombine((name ?? string.Empty).GetHashCode(), exception.GetType().FullName.GetHashCode()));
                    Log.ErrorOnce($"[SpriteEvo] Exception in {source} subscriber for '{name ?? "<empty>"}': {exception}", key);
                }
            }
        }

        public static void Invoke(Action<SkeletonEventData> handlers, string source, in SkeletonEventData eventData)
        {
            Invoke<object>(handlers, source, in eventData, null, null);
        }

        public static void Invoke<TState>(
            Action<SkeletonEventData> handlers,
            string source,
            in SkeletonEventData eventData,
            TState state,
            Func<TState, bool> shouldContinue)
        {
            if (handlers == null) return;

            foreach (Action<SkeletonEventData> handler in Delegate.EnumerateInvocationList(handlers))
            {
                if (shouldContinue != null && !shouldContinue(state)) return;

                try
                {
                    handler(eventData);
                }
                catch (Exception exception)
                {
                    int key = Gen.HashCombine(
                        source.GetHashCode(),
                        Gen.HashCombine((eventData.Name ?? string.Empty).GetHashCode(), exception.GetType().FullName.GetHashCode()));
                    Log.ErrorOnce($"[SpriteEvo] Exception in {source} subscriber for event '{eventData.Name ?? "<null>"}': {exception}", key);
                }
            }
        }
    }
}
