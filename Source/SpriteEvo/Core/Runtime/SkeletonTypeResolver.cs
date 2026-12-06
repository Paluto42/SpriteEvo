using System;
using Verse;

namespace SpriteEvo.Runtime
{
    internal static class SkeletonTypeResolver
    {
        public static bool TryValidate<TBase>(Type candidate, out string reason) where TBase : class
        {
            if (candidate == null)
            {
                reason = null;
                return true;
            }

            if (candidate.ContainsGenericParameters)
            {
                reason = "cannot be an open generic type.";
                return false;
            }

            if (candidate.IsAbstract || !typeof(TBase).IsAssignableFrom(candidate))
            {
                reason = $"must be a non-abstract subclass of {typeof(TBase).Name}.";
                return false;
            }

            if (candidate.GetConstructor(Type.EmptyTypes) == null)
            {
                reason = "must have a public parameterless constructor.";
                return false;
            }

            reason = null;
            return true;
        }

        public static bool IsInstantiable<TBase>(Type candidate) where TBase : class
        {
            return candidate != null && TryValidate<TBase>(candidate, out _);
        }

        public static TBase Resolve<TBase>(Type declared, TBase fallback, string context) where TBase : class
        {
            if (declared == null) return fallback;

            if (!TryValidate<TBase>(declared, out string reason))
            {
                Log.ErrorOnce(
                    $"[SpriteEvo] {context}: type '{declared.FullName}' {reason} Falling back to {fallback?.GetType().Name ?? "<null>"}.",
                    Gen.HashCombine(context.GetHashCode(), declared.GetHashCode()));
                return fallback;
            }

            try
            {
                if (Activator.CreateInstance(declared) is TBase instance)
                {
                    return instance;
                }
            }
            catch (Exception exception)
            {
                Log.ErrorOnce(
                    $"[SpriteEvo] {context}: failed to create '{declared.FullName}': {exception}",
                    Gen.HashCombine(context.GetHashCode(), declared.GetHashCode()));
            }

            return fallback;
        }
    }
}
