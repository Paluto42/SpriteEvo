using SpriteEvo.Runtime;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Verse;

namespace SpriteEvo.Assets
{
    // 封装后台异常，避免未认领任务触发 UnobservedTaskException。
    public readonly struct AssetPreloadResult
    {
        public ISkeletonPreparedAsset Prepared { get; }

        public Exception Error { get; }

        public AssetPreloadResult(ISkeletonPreparedAsset prepared, Exception error)
        {
            Prepared = prepared;
            Error = error;
        }
    }

    public class AssetPreloader
    {
        const int MaxQueued = 32;
        const int MaxUnclaimedPrepared = 16;
        const long DefaultMaxUnclaimedBytes = 256L * 1024L * 1024L;

        static readonly int maxConcurrent = Math.Clamp(Environment.ProcessorCount / 2, 2, 4);

        class WorkState
        {
            public bool Claimed;
        }

        readonly struct InFlightEntry
        {
            public readonly Task<AssetPreloadResult> Work;
            public readonly WorkState State;

            public InFlightEntry(Task<AssetPreloadResult> work, WorkState state)
            {
                Work = work;
                State = state;
            }
        }

        readonly struct PreparedEntry
        {
            public readonly SkeletonAssetSource Source;
            public readonly AssetPreloadResult Result;
            public readonly long EstimatedBytes;

            public PreparedEntry(SkeletonAssetSource source, AssetPreloadResult result, long estimatedBytes)
            {
                Source = source;
                Result = result;
                EstimatedBytes = estimatedBytes;
            }
        }

        readonly SpineRuntimeAdapterRegistry adapterRegistry;
        readonly long maxUnclaimedBytes;
        readonly Lock gate = new();

        readonly LinkedList<SkeletonAssetSource> pendingQueue = new();
        readonly Dictionary<SkeletonAssetSource, LinkedListNode<SkeletonAssetSource>> pendingNodes = [];
        readonly Dictionary<SkeletonAssetSource, InFlightEntry> active = [];
        readonly LinkedList<PreparedEntry> readyList = new();
        readonly Dictionary<SkeletonAssetSource, LinkedListNode<PreparedEntry>> readyMap = [];

        CancellationTokenSource lifetime = new();
        int runningCount;
        long readyBytes;

        public AssetPreloader(SpineRuntimeAdapterRegistry adapterRegistry)
            : this(adapterRegistry, DefaultMaxUnclaimedBytes)
        {
        }

        internal AssetPreloader(SpineRuntimeAdapterRegistry adapterRegistry, long maxUnclaimedBytes)
        {
            this.adapterRegistry = adapterRegistry;
            this.maxUnclaimedBytes = maxUnclaimedBytes > 0L ? maxUnclaimedBytes : DefaultMaxUnclaimedBytes;
        }

        internal long ReadyUnclaimedBytes
        {
            get
            {
                lock (gate)
                {
                    return readyBytes;
                }
            }
        }

        /// <summary>线程安全地读取当前预解码排队、执行中与待认领数量。</summary>
        public void GetCounts(out int queued, out int inFlight, out int readyUnclaimed)
        {
            lock (gate)
            {
                queued = pendingNodes.Count;
                inFlight = runningCount;
                readyUnclaimed = readyList.Count;
            }
        }

        public bool Enqueue(SkeletonAssetSource spec)
        {
            if (spec == null || string.IsNullOrEmpty(spec.AssetFolder) || string.IsNullOrEmpty(spec.SkeletonFile))
            {
                return false;
            }
            if (!adapterRegistry.TryGet(spec.RuntimeVersion, out _)) return false;

            string skeletonFile = Path.Combine(spec.AssetFolder, spec.SkeletonFile);
            if (!AssetPathResolver.TryResolve(spec.RootDir, skeletonFile, out _, out _)) return false;

            lock (gate)
            {
                if (readyMap.TryGetValue(spec, out LinkedListNode<PreparedEntry> readyNode))
                {
                    if (!ReferenceEquals(readyNode, readyList.Last))
                    {
                        readyList.Remove(readyNode);
                        readyList.AddLast(readyNode);
                    }
                    return false;
                }

                if (active.ContainsKey(spec) || pendingNodes.ContainsKey(spec)) return false;

                while (pendingNodes.Count >= MaxQueued && pendingQueue.First != null)
                {
                    LinkedListNode<SkeletonAssetSource> dropped = pendingQueue.First;
                    pendingQueue.RemoveFirst();
                    pendingNodes.Remove(dropped.Value);
                }

                LinkedListNode<SkeletonAssetSource> node = pendingQueue.AddLast(spec);
                pendingNodes.Add(spec, node);
                PumpQueueLocked();
                return true;
            }
        }

        // 命中已完成或运行中直接认领；仍在排队时摘除避免重复解码。
        public bool TryClaim(SkeletonAssetSource spec, out ISkeletonPreparedAsset prepared, out Task<AssetPreloadResult> inFlightWork)
        {
            prepared = null;
            inFlightWork = null;
            if (spec == null) return false;

            lock (gate)
            {
                if (readyMap.Remove(spec, out LinkedListNode<PreparedEntry> readyNode))
                {
                    readyList.Remove(readyNode);
                    readyBytes -= readyNode.Value.EstimatedBytes;
                    prepared = readyNode.Value.Result.Prepared;
                    if (readyNode.Value.Result.Error != null) inFlightWork = Task.FromResult(readyNode.Value.Result);
                    return true;
                }

                if (active.Remove(spec, out InFlightEntry entry))
                {
                    entry.State.Claimed = true;
                    inFlightWork = entry.Work;
                    return true;
                }

                RemovePendingLocked(spec);
                return false;
            }
        }

        // 丢弃指定资产的待办、运行中或未认领预解码缓存；不标记 Claimed，让后台任务结束时自动释放。
        public bool Discard(SkeletonAssetSource spec)
        {
            if (spec == null) return false;

            ISkeletonPreparedAsset toDispose = null;
            bool removed = false;
            lock (gate)
            {
                if (readyMap.Remove(spec, out LinkedListNode<PreparedEntry> readyNode))
                {
                    readyList.Remove(readyNode);
                    readyBytes -= readyNode.Value.EstimatedBytes;
                    toDispose = readyNode.Value.Result.Prepared;
                    removed = true;
                }

                if (active.Remove(spec))
                {
                    removed = true;
                }

                if (RemovePendingLocked(spec))
                {
                    removed = true;
                }
            }

            toDispose?.Dispose();
            return removed;
        }

        // 取消旧场景排队与在途项，未认领的预解码缓冲随清理一并释放。
        public void Clear()
        {
            CancellationTokenSource oldLifetime;
            List<ISkeletonPreparedAsset> toDispose = null;
            lock (gate)
            {
                oldLifetime = lifetime;
                lifetime = new CancellationTokenSource();
                pendingQueue.Clear();
                pendingNodes.Clear();
                active.Clear();
                if (readyList.Count > 0)
                {
                    toDispose = new(readyList.Count);
                    for (LinkedListNode<PreparedEntry> node = readyList.First; node != null; node = node.Next)
                    {
                        if (node.Value.Result.Prepared != null)
                        {
                            toDispose.Add(node.Value.Result.Prepared);
                        }
                    }
                }
                readyList.Clear();
                readyMap.Clear();
                readyBytes = 0;
            }

            try
            {
                DisposePreparedList(toDispose);
            }
            finally
            {
                try
                {
                    oldLifetime.Cancel();
                }
                finally
                {
                    oldLifetime.Dispose();
                }
            }
        }

        bool RemovePendingLocked(SkeletonAssetSource spec)
        {
            if (!pendingNodes.Remove(spec, out LinkedListNode<SkeletonAssetSource> node)) return false;

            pendingQueue.Remove(node);
            return true;
        }

        void PumpQueueLocked()
        {
            while (runningCount < maxConcurrent && pendingQueue.First != null)
            {
                LinkedListNode<SkeletonAssetSource> head = pendingQueue.First;
                SkeletonAssetSource spec = head.Value;
                pendingQueue.RemoveFirst();
                if (!pendingNodes.Remove(spec)) continue;
                if (readyMap.ContainsKey(spec) || active.ContainsKey(spec)) continue;
                if (!adapterRegistry.TryGet(spec.RuntimeVersion, out ISpineRuntimeAdapter adapter)) continue;

                string skeletonFile = Path.Combine(spec.AssetFolder, spec.SkeletonFile);
                if (!AssetPathResolver.TryResolve(spec.RootDir, skeletonFile, out _, out _)) continue;

                CancellationToken token = lifetime.Token;
                WorkState workState = new();
                runningCount++;
                // 不在持锁期间调用第三方 CreatePrepareWork，且不向 Task.Run 传入 token 以免与 Clear 竞态。
                Task<AssetPreloadResult> work = Task.Run(() => RunPrepare(spec, adapter, token, workState));
                active[spec] = new InFlightEntry(work, workState);
            }
        }

        AssetPreloadResult RunPrepare(
            SkeletonAssetSource spec,
            ISpineRuntimeAdapter adapter,
            CancellationToken token,
            WorkState workState)
        {
            ISkeletonPreparedAsset prepared = null;
            Exception failure = null;
            try
            {
                token.ThrowIfCancellationRequested();
                Func<CancellationToken, ISkeletonPreparedAsset> prepareWork = adapter.CreatePrepareWork(spec);
                if (prepareWork != null)
                {
                    prepared = prepareWork(token);
                }
                token.ThrowIfCancellationRequested();
                return new AssetPreloadResult(prepared, null);
            }
            catch (Exception exception)
            {
                failure = exception;
                return new AssetPreloadResult(null, exception);
            }
            finally
            {
                OnWorkerFinished(spec, workState, prepared, failure);
            }
        }

        void OnWorkerFinished(
            SkeletonAssetSource spec,
            WorkState workState,
            ISkeletonPreparedAsset prepared,
            Exception failure)
        {
            List<ISkeletonPreparedAsset> toDispose = null;
            lock (gate)
            {
                if (runningCount > 0)
                {
                    runningCount--;
                }

                bool stillTracked = active.TryGetValue(spec, out InFlightEntry current) && ReferenceEquals(current.State, workState);
                if (stillTracked)
                {
                    active.Remove(spec);
                }

                if (failure != null)
                {
                    // RunPrepare 已向上游返回 null 资产，此处直接清理中断前产出的预解码对象。
                    if (prepared != null)
                    {
                        toDispose = [prepared];
                    }
                }
                if (!workState.Claimed)
                {
                    if (stillTracked && failure is not OperationCanceledException && (failure != null || prepared != null))
                    {
                        if (readyMap.TryGetValue(spec, out LinkedListNode<PreparedEntry> existing))
                        {
                            readyList.Remove(existing);
                            readyBytes -= existing.Value.EstimatedBytes;
                            if (existing.Value.Result.Prepared != null)
                            {
                                toDispose ??= [];
                                toDispose.Add(existing.Value.Result.Prepared);
                            }
                        }

                        ISkeletonPreparedAsset storedPrepared = failure == null ? prepared : null;
                        long estimatedBytes = MeasurePreparedBytes(storedPrepared);
                        AssetPreloadResult result = new(storedPrepared, failure);
                        LinkedListNode<PreparedEntry> node = readyList.AddLast(new PreparedEntry(spec, result, estimatedBytes));
                        readyMap[spec] = node;
                        readyBytes += estimatedBytes;
                        TrimUnclaimedLocked(ref toDispose);
                    }
                    else if (failure == null && prepared != null)
                    {
                        toDispose ??= [];
                        toDispose.Add(prepared);
                    }
                }

                PumpQueueLocked();
            }

            DisposePreparedList(toDispose);
        }

        void TrimUnclaimedLocked(ref List<ISkeletonPreparedAsset> evicted)
        {
            // 按个数与字节预算双上限淘汰最旧未认领项；超过字节上限时至少保留最新完成的一项，避免刚解码完立刻自淘汰。
            while (readyList.Count > MaxUnclaimedPrepared || (readyBytes > maxUnclaimedBytes && readyList.Count > 1))
            {
                LinkedListNode<PreparedEntry> oldest = readyList.First;
                if (oldest == null) break;

                readyList.RemoveFirst();
                readyMap.Remove(oldest.Value.Source);
                readyBytes -= oldest.Value.EstimatedBytes;
                if (oldest.Value.Result.Prepared != null)
                {
                    evicted ??= [];
                    evicted.Add(oldest.Value.Result.Prepared);
                }
            }
        }

        static long MeasurePreparedBytes(ISkeletonPreparedAsset prepared)
        {
            return prepared is ISizedPreparedAsset sized && sized.EstimatedBytes > 0L
                ? sized.EstimatedBytes
                : 0L;
        }

        static void DisposePreparedList(List<ISkeletonPreparedAsset> items)
        {
            if (items == null) return;

            for (int index = 0; index < items.Count; index++)
            {
                try
                {
                    items[index].Dispose();
                }
                catch (Exception exception)
                {
                    Log.Error($"[SpriteEvo] Failed to dispose prepared Spine asset during preloader cleanup: {exception}");
                }
            }
        }
    }
}
