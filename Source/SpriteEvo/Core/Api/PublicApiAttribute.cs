using System;

namespace SpriteEvo.Api
{
    public enum ApiStability : byte
    {
        Experimental,
        Stable
    }

    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Interface | AttributeTargets.Struct |
        AttributeTargets.Enum | AttributeTargets.Delegate | AttributeTargets.Field |
        AttributeTargets.Method | AttributeTargets.Property | AttributeTargets.Event,
        Inherited = false, AllowMultiple = false)]
    public class PublicApiAttribute : Attribute
    {
        public string Since { get; }

        public ApiStability Stability { get; }

        public PublicApiAttribute(string since, ApiStability stability)
        {
            Since = since;
            Stability = stability;
        }
    }
}
