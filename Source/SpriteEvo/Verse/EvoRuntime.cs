using SpriteEvo.Assets;
using SpriteEvo.Runtime;
using System;
using Verse;

namespace SpriteEvo
{
    internal static class EvoRuntime
    {
        static readonly SpineRuntimeAdapters adapterRegistry = new();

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

        internal static bool RegisterAtlasTextureDecoder(string extension, AtlasTextureDecoder decoder)
        {
            if (!UnityData.IsInMainThread) throw new InvalidOperationException("RegisterAtlasTextureDecoder requires the main thread.");
            if (!AtlasTextureDecoders.TryRegister(extension, decoder)) return false;

            Assets.InvalidateAtlasTexturePreloads();
            return true;
        }
    }
}
