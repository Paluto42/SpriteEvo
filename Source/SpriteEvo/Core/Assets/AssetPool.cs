using SpriteEvo.Pooling;
using System;
using System.Collections.Generic;
using Verse;

namespace SpriteEvo.Assets
{
    public enum AssetLoadState : byte
    {
        Unloaded,
        Loading,
        Failed
    }

    public class AssetPool
    {
        readonly struct LoadStateEntry
        {
            public readonly AssetLoadState State;
            public readonly string Error;

            public LoadStateEntry(AssetLoadState state, string error)
            {
                State = state;
                Error = error;
            }
        }

        public const int DefaultMaxIdleAssets = 8;
        public const int MaxConfigurableIdleAssets = 64;

        readonly Dictionary<SkeletonAssetSource, LoadStateEntry> loadStates = [];
        readonly KeyedLruPool<SkeletonAssetSource, SkeletonDataAsset> assetPool;

        internal int FailedClearGeneration { get; private set; }

        public AssetPool()
        {
            assetPool = new KeyedLruPool<SkeletonAssetSource, SkeletonDataAsset>(DefaultMaxIdleAssets, static asset => asset.InUse, OnAssetEvicted);
        }

        public int ActiveCount => assetPool.ActiveCount;

        public int IdleCount => assetPool.IdleCount;

        public int LoadedCount => assetPool.ActiveCount + assetPool.IdleCount;

        public int FailedCount
        {
            get
            {
                int count = 0;
                foreach (LoadStateEntry entry in loadStates.Values)
                {
                    if (entry.State == AssetLoadState.Failed)
                    {
                        count++;
                    }
                }
                return count;
            }
        }

        public int MaxIdleAssets
        {
            get => assetPool.MaxIdle;
            set
            {
                EnsureMainThread();
                assetPool.MaxIdle = Math.Clamp(value, 0, MaxConfigurableIdleAssets);
            }
        }

        public bool ContainsReady(SkeletonAssetSource source)
        {
            return assetPool.TryPeek(source, out _);
        }

        public bool TryGetReady(SkeletonAssetSource source, out SkeletonDataAsset asset)
        {
            EnsureMainThread();
            return assetPool.TryGet(source, out asset);
        }

        public bool TryGetPendingOrFailedState(SkeletonAssetSource source, out AssetLoadState state, out string error)
        {
            if (source != null && loadStates.TryGetValue(source, out LoadStateEntry entry))
            {
                state = entry.State;
                error = entry.Error;
                return true;
            }

            state = AssetLoadState.Unloaded;
            error = null;
            return false;
        }

        public void Trim()
        {
            EnsureMainThread();
            assetPool.Trim();
        }

        // 卸载指定资产（仅当该资产已加载且当前无活跃实例引用时生效；若处于失败记录状态则同时清除失败标记）。
        public bool TryUnload(SkeletonAssetSource source)
        {
            if (!UnityData.IsInMainThread || source == null) return false;

            bool unloaded = assetPool.TryRemoveIfIdle(source);
            if (loadStates.TryGetValue(source, out LoadStateEntry entry) &&
                entry.State == AssetLoadState.Failed)
            {
                loadStates.Remove(source);
                FailedClearGeneration++;
                return true;
            }

            return unloaded;
        }

        public void Clear()
        {
            // 常驻画布可以跨场景，仅淘汰闲置资源并清空加载中/失败记录。
            EnsureMainThread();
            assetPool.Clear();
            if (loadStates.Count > 0)
            {
                loadStates.Clear();
                FailedClearGeneration++;
            }
        }

        internal void InvalidateForHotReload()
        {
            EnsureMainThread();
            assetPool.InvalidateAll();
            // 仍在活跃中的旧资产（常驻画布等）清空材质缓存，下次绘制自动绑定热重载后的新着色器。
            assetPool.ForEachValue(static remaining =>
            {
                try
                {
                    remaining.ClearMaterialCaches();
                }
                catch (Exception exception)
                {
                    Log.Error($"[SpriteEvo] Failed to clear material cache during hot reload on '{remaining?.Source?.Id}': {exception}");
                }
            });
            if (loadStates.Count > 0)
            {
                loadStates.Clear();
                FailedClearGeneration++;
            }
        }

        internal void NotifyInUse(SkeletonDataAsset asset)
        {
            if (asset != null)
            {
                assetPool.MarkActive(asset.Source, asset);
            }
        }

        internal void NotifyUnused(SkeletonDataAsset asset)
        {
            if (asset != null)
            {
                assetPool.MarkIdle(asset.Source, asset);
            }
        }

        internal void MarkLoading(SkeletonAssetSource source)
        {
            if (source != null)
            {
                loadStates[source] = new LoadStateEntry(AssetLoadState.Loading, null);
            }
        }

        internal void ClearLoadingState(SkeletonAssetSource source)
        {
            if (source != null &&
                loadStates.TryGetValue(source, out LoadStateEntry entry) &&
                entry.State == AssetLoadState.Loading)
            {
                loadStates.Remove(source);
            }
        }

        internal bool IsPublished(SkeletonAssetSource source, SkeletonDataAsset asset)
        {
            return source != null && asset != null && assetPool.TryPeek(source, out SkeletonDataAsset current) && ReferenceEquals(current, asset);
        }

        internal void MarkReady(SkeletonAssetSource source, SkeletonDataAsset asset)
        {
            if (source == null || asset == null) return;

            asset.Pool = this;
            loadStates.Remove(source);
            try
            {
                assetPool.Store(source, asset, asset.InUse);
            }
            catch (Exception exception)
            {
                // 旧资产淘汰释放异常与新资产发布隔离，避免新资产留在就绪表同时被调用方回滚销毁。
                Log.Error($"[SpriteEvo] Exception while evicting old Spine asset during Store('{source.Id}'): {exception}");
            }
        }

        internal void MarkFailed(SkeletonAssetSource source, string error)
        {
            if (source != null)
            {
                loadStates[source] = new LoadStateEntry(AssetLoadState.Failed, error);
            }
        }

        internal void ClearFailedStatesForVersion(SpineRuntimeVersion version)
        {
            if (!UnityData.IsInMainThread || loadStates.Count == 0) return;

            List<SkeletonAssetSource> removable = null;
            foreach (KeyValuePair<SkeletonAssetSource, LoadStateEntry> pair in loadStates)
            {
                if (pair.Value.State == AssetLoadState.Failed && pair.Key.RuntimeVersion == version)
                {
                    removable ??= [];
                    removable.Add(pair.Key);
                }
            }
            if (removable == null) return;

            for (int index = 0; index < removable.Count; index++)
            {
                loadStates.Remove(removable[index]);
            }
            FailedClearGeneration++;
        }

        static void EnsureMainThread()
        {
            if (!UnityData.IsInMainThread) throw new InvalidOperationException("Asset pool changes require the main thread.");
        }

        void OnAssetEvicted(SkeletonDataAsset asset)
        {
            try
            {
                asset.ReleaseResources();
            }
            catch (Exception exception)
            {
                Log.Error($"[SpriteEvo] Failed to release evicted Spine asset '{asset?.Source?.Id}': {exception}");
            }

            // 外部图集资产释放后，立即清理其余宿主资产上指向已销毁纹理的材质缓存，防止反复重载持续累积。
            assetPool.ForEachValue(static remaining =>
            {
                try
                {
                    remaining.PruneDestroyedTextureMaterials();
                }
                catch (Exception exception)
                {
                    Log.Error($"[SpriteEvo] Failed to prune destroyed texture materials on '{remaining?.Source?.Id}': {exception}");
                }
            });
        }
    }
}
