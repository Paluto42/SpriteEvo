using Spine38.Waylith.Runtime;
using Spine42.Waylith.Runtime;
using SpriteEvo.Assets;
using SpriteEvo.Runtime;
using System;
using Verse;

namespace SpriteEvo
{
    internal static class EvoRuntime
    {
        static readonly SpineRuntimeAdapterRegistry adapterRegistry = CreateAdapterRegistry();

        static readonly AssetPool assetPool = new();
        internal static AssetLoadService Assets { get; } = new AssetLoadService(assetPool, adapterRegistry);

        internal static SkeletonHostService Hosts { get; } = new SkeletonHostService(Assets);

        internal static bool RegisterAdapter(ISpineRuntimeAdapter adapter)
        {
            if (!UnityData.IsInMainThread) throw new InvalidOperationException("RegisterRuntimeAdapter requires the main thread.");
            if (adapter == null) return false;

            SpineRuntimeVersion version = adapter.Version;
            if (!adapterRegistry.TryRegister(adapter)) return false;

            Assets.ClearFailedStatesForVersion(version);
            return true;
        }

        internal static bool HasRuntimeAdapter(SpineRuntimeVersion version)
        {
            return adapterRegistry.TryGet(version, out _);
        }

        static SpineRuntimeAdapterRegistry CreateAdapterRegistry()
        {
            SpineRuntimeAdapterRegistry registry = new();
            registry.Register(new Spine38RuntimeAdapter());
            registry.Register(new Spine42RuntimeAdapter());
            return registry;
        }
    }
}
