using SpriteEvo.Runtime;
using System;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Threading.Tasks;
using Verse;

namespace SpriteEvo.Assets
{
    public class AssetLoadService
    {
        readonly AssetPool assetPool;
        readonly SpineRuntimeAdapters adapterRegistry;
        readonly AssetPreloader preloader;

        public AssetLoadService(AssetPool assetPool, SpineRuntimeAdapters adapterRegistry)
        {
            this.assetPool = assetPool;
            this.adapterRegistry = adapterRegistry;
            preloader = new AssetPreloader(adapterRegistry);
        }

        public int LoadedAssetCount => assetPool.LoadedCount;

        public int ActiveAssetCount => assetPool.ActiveCount;

        public int IdleAssetCount => assetPool.IdleCount;

        public int MaxIdleAssets => assetPool.MaxIdleAssets;

        public int FailedAssetCount => assetPool.FailedCount;

        public void GetPreloaderCounts(out int queued, out int inFlight, out int readyUnclaimed)
        {
            preloader.GetCounts(out queued, out inFlight, out readyUnclaimed);
        }

        public void TrimIdleAssets()
        {
            assetPool.Trim();
        }

        internal int FailedClearGeneration => assetPool.FailedClearGeneration;

        internal bool IsMarkedFailed(SkeletonAssetSource source)
        {
            return source != null &&
                assetPool.TryGetPendingOrFailedState(source, out AssetLoadState state, out _) &&
                state == AssetLoadState.Failed;
        }

        internal void ClearFailedStatesForVersion(SpineRuntimeVersion version)
        {
            assetPool.ClearFailedStates(version);
        }

        internal void InvalidateAtlasTexturePreloads()
        {
            assetPool.ClearFailedStates(null);
            preloader.Clear();
        }

        public void SetMaxIdleAssets(int limit)
        {
            assetPool.MaxIdleAssets = limit;
        }

        public void Preload(SkeletonAssetSource source)
        {
            if (source == null) return;

            if (UnityData.IsInMainThread)
            {
                if (assetPool.TryGetReady(source, out _)) return;
                if (assetPool.TryGetPendingOrFailedState(source, out AssetLoadState state, out _) &&
                    (state == AssetLoadState.Loading || state == AssetLoadState.Failed))
                {
                    return;
                }
            }

            preloader.Enqueue(source);
        }

        public bool TryGetReady(SkeletonAssetSource source, out SkeletonDataAsset asset)
        {
            asset = null;
            return UnityData.IsInMainThread && source != null && assetPool.TryGetReady(source, out asset);
        }

        // 判断指定骨骼资产当前是否已加载到主线程资产池（不改变闲置淘汰顺序）。
        public bool IsLoaded(SkeletonAssetSource source)
        {
            return UnityData.IsInMainThread && source != null && assetPool.ContainsReady(source);
        }

        // 卸载未被引用的已加载资产，或清除预解码与失败缓存状态。
        public bool TryUnload(SkeletonAssetSource source)
        {
            if (!UnityData.IsInMainThread || source == null) return false;

            bool discarded = preloader.Discard(source);
            return assetPool.TryUnload(source) || discarded;
        }

        public bool TryAcquire(SkeletonAssetSource source, out SkeletonAssetLease lease)
        {
            lease = null;
            if (!TryLoad(source, out SkeletonDataAsset asset)) return false;

            lease = new SkeletonAssetLease(asset);
            return true;
        }

        internal bool TryLoad(SkeletonAssetSource source, out SkeletonDataAsset asset)
        {
            asset = null;
            if (source == null) return false;
            if (!UnityData.IsInMainThread)
            {
                Log.Error($"[SpriteEvo] Skeleton assets must be loaded on the main thread: {source.Id}.");
                return false;
            }
            if (assetPool.TryGetReady(source, out asset)) return true;
            if (assetPool.TryGetPendingOrFailedState(source, out AssetLoadState state, out _) &&
                (state == AssetLoadState.Loading || state == AssetLoadState.Failed))
            {
                return false;
            }

            preloader.TryClaim(source, out ISkeletonPreparedAsset prepared, out Task<AssetPreloadResult> inFlightWork);
            assetPool.MarkLoading(source);
            ISkeletonPreparedAsset claimedPrepared = null;
            ISkeletonBackendAsset backendAsset = null;
            bool committed = false;
            try
            {
                if (prepared != null)
                {
                    claimedPrepared = prepared;
                    backendAsset = claimedPrepared.FinalizeOnMainThread();
                }
                else if (inFlightWork != null)
                {
                    AssetPreloadResult result = inFlightWork.GetAwaiter().GetResult();
                    if (result.Error != null)
                    {
                        if (result.Error is OperationCanceledException)
                        {
                            // 后台任务因场景清理取消时不再回退同步磁盘解码。
                            assetPool.ClearLoadingState(source);
                            return false;
                        }
                        ExceptionDispatchInfo.Capture(result.Error).Throw();
                    }
                    else
                    {
                        claimedPrepared = result.Prepared;
                        backendAsset = claimedPrepared?.FinalizeOnMainThread();
                    }
                }

                if (backendAsset == null)
                {
                    if (!adapterRegistry.TryGet(source.RuntimeVersion, out ISpineRuntimeAdapter adapter))
                    {
                        throw new InvalidDataException($"No runtime adapter registered for {source.RuntimeVersion}.");
                    }
                    if (string.IsNullOrEmpty(source.AssetFolder) || string.IsNullOrEmpty(source.SkeletonFile))
                    {
                        throw new InvalidDataException("Missing assetFolder or skeletonFile.");
                    }

                    string skeletonFile = Path.Combine(source.AssetFolder, source.SkeletonFile);
                    if (!AssetPathResolver.TryResolve(source.RootDir, skeletonFile, out _, out string error))
                    {
                        throw new InvalidDataException(error);
                    }
                    backendAsset = adapter.Load(source);
                    if (backendAsset == null)
                    {
                        throw new InvalidDataException($"Runtime adapter '{adapter.GetType().Name}' returned null backend asset for '{source.Id}'.");
                    }
                }

                SkeletonDataAsset created = new(source, backendAsset);
                assetPool.MarkReady(source, created);
                committed = assetPool.IsPublished(source, created);
                if (!committed)
                {
                    throw new InvalidOperationException($"Failed to publish Spine asset '{source.Id}' into asset pool.");
                }
                asset = created;
                return true;
            }
            catch (Exception exception) when (IsRecoverableLoadException(exception))
            {
                if (!committed) assetPool.MarkFailed(source, exception.Message);
                Log.Error($"[SpriteEvo] Failed to load Spine asset '{source.Id}' ({source.RuntimeVersion}): {exception.Message}");
                return false;
            }
            catch (Exception exception)
            {
                if (!committed) assetPool.MarkFailed(source, exception.Message);
                throw;
            }
            finally
            {
                if (!committed && backendAsset != null)
                {
                    try
                    {
                        backendAsset.Dispose();
                    }
                    catch (Exception disposeException)
                    {
                        Log.Error($"[SpriteEvo] Failed to dispose uncommitted Spine backend asset '{source.Id}': {disposeException}");
                    }
                }
                if (claimedPrepared != null)
                {
                    try
                    {
                        claimedPrepared.Dispose();
                    }
                    catch (Exception disposeException)
                    {
                        Log.Error($"[SpriteEvo] Failed to dispose prepared Spine asset '{source.Id}': {disposeException}");
                    }
                }
            }
        }

        public void Clear()
        {
            if (!UnityData.IsInMainThread)
                throw new InvalidOperationException("Clearing the asset service requires the main thread.");
            preloader.Clear();
            assetPool.Clear();
        }

        internal void InvalidateForHotReload()
        {
            if (!UnityData.IsInMainThread) return;

            preloader.Clear();
            assetPool.InvalidateForHotReload();
        }

        static bool IsRecoverableLoadException(Exception exception)
        {
            return exception is InvalidDataException
                or IOException
                or UnauthorizedAccessException
                or InvalidOperationException
                or ArgumentException
                or NotSupportedException;
        }
    }
}
