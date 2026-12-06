using SpriteEvo;
using SpriteEvo.Assets;
using SpriteEvo.Runtime;
using System;
using System.Threading;
using Verse;

#if SPINE42
using Spine42.Waylith.Assets;
namespace Spine42.Waylith.Runtime;

// 由后端程序集在主线程启动阶段主动向 SpriteEvo 注册，保持主程序集对具体 Spine 版本零编译依赖。
[StaticConstructorOnStartup]
internal static class Spine42RuntimeBootstrap
{
    static Spine42RuntimeBootstrap()
    {
        SkeletonUtil.RegisterRuntimeAdapter(new Spine42RuntimeAdapter());
    }
}

public class Spine42RuntimeAdapter : ISpineRuntimeAdapter
{
    public SpineRuntimeVersion Version => SpineRuntimeVersion.Spine42;
#else
using Spine38.Waylith.Assets;
namespace Spine38.Waylith.Runtime;

// 由后端程序集在主线程启动阶段主动向 SpriteEvo 注册，保持主程序集对具体 Spine 版本零编译依赖。
[StaticConstructorOnStartup]
internal static class Spine38RuntimeBootstrap
{
    static Spine38RuntimeBootstrap()
    {
        SkeletonUtil.RegisterRuntimeAdapter(new Spine38RuntimeAdapter());
    }
}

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
