using SpriteEvo.Assets;
using SpriteEvo.Runtime;
using System;
using System.Threading;

#if SPINE42
using Spine42.Waylith.Assets;
namespace Spine42.Waylith.Runtime;

public class Spine42RuntimeAdapter : ISpineRuntimeAdapter
{
    public SpineRuntimeVersion Version => SpineRuntimeVersion.Spine42;
#else
using Spine38.Waylith.Assets;
namespace Spine38.Waylith.Runtime;

public class Spine38RuntimeAdapter : ISpineRuntimeAdapter
{
    public SpineRuntimeVersion Version => SpineRuntimeVersion.Spine38;
#endif

    public ISkeletonBackendAsset Load(SkeletonAssetSource source)
    {
        return SkeletonRuntimeAsset.Load(source);
    }

    public Func<CancellationToken, ISkeletonPreparedAsset> CreatePrepareWork(SkeletonAssetSource source)
    {
        return cancellationToken => SkeletonRuntimeAsset.Prepare(source, cancellationToken);
    }
}
