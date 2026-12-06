using SpriteEvo.Assets;
using SpriteEvo.Behaviors;
using SpriteEvo.Runtime;
using SpriteEvo.UI;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Verse;

namespace SpriteEvo
{
    internal interface ISceneResettable
    {
        void ReleaseForSceneChange();
    }

    internal class SkeletonHostRecord : IDisposable
    {
        bool disposed;

        internal int SceneGeneration { get; }
        public CompSkeletonPawn PawnOwner { get; }
        public CompSkeletonDirect DirectOwner { get; }
        public SpineSkeletonDef Def { get; }
        public string VariantId => Handle?.VariantId;
        public SkeletonAnimatorBase Animator { get; private set; }
        public SkeletonHandle Handle { get; }
        public bool IsDisposed => disposed || Animator == null || Animator.IsDisposed;

        public SkeletonHostRecord(
            CompSkeletonPawn pawnOwner,
            CompSkeletonDirect directOwner,
            SpineSkeletonDef def,
            string variantId,
            SkeletonAnimatorBase animator,
            int sceneGeneration,
            string channel)
        {
            SceneGeneration = sceneGeneration;
            PawnOwner = pawnOwner;
            DirectOwner = directOwner;
            Def = def;
            Animator = animator;

            SkeletonHostKind hostKind = pawnOwner != null ? SkeletonHostKind.MapPawn : SkeletonHostKind.MapThing;
            Pawn pawn = pawnOwner?.parent as Pawn;
            Thing thing = pawnOwner != null ? pawnOwner.parent : directOwner?.parent;
            ISkeletonController controller = pawnOwner != null ? pawnOwner : directOwner;
            Handle = new SkeletonHandle(hostKind, def, variantId, channel, pawn, thing, controller);
        }

        internal SkeletonAnimatorBase SwapAnimator(SkeletonAnimatorBase nextAnimator, string nextVariantId)
        {
            SkeletonAnimatorBase previous = Animator;
            Animator = nextAnimator;
            Handle.VariantId = nextVariantId;
            return previous;
        }

        internal void ActivateHandle()
        {
            if (!disposed)
            {
                Handle.MarkActive();
            }
        }

        public void Dispose()
        {
            if (disposed) return;

            disposed = true;
            try
            {
                Handle.MarkDisposed();
            }
            finally
            {
                Animator?.Dispose();
            }
        }
    }

    internal class SkeletonHostService
    {
        readonly struct EntityChannelKey<T> where T : class
        {
            public readonly T Entity;
            public readonly string Channel;

            public EntityChannelKey(T entity, string channel)
            {
                Entity = entity;
                Channel = channel;
            }
        }

        sealed class MapHostBucket
        {
            public readonly List<CompSkeletonPawn> Pawns = [];
            public readonly List<CompSkeletonDirect> Directs = [];

            public bool IsEmpty => Pawns.Count == 0 && Directs.Count == 0;
        }

        readonly AssetLoadService assetLoadService;
        readonly Dictionary<EntityChannelKey<Pawn>, SkeletonHostRecord> pawnRecords = new(new ChannelComparer<Pawn>());
        readonly Dictionary<EntityChannelKey<Thing>, SkeletonHostRecord> thingRecords = new(new ChannelComparer<Thing>());
        readonly Dictionary<Map, MapHostBucket> mapBuckets = new(ReferenceEqualityComparer.Instance);
        readonly Dictionary<Map, List<CompSkeletonBase>> pendingMapRemovals = new(ReferenceEqualityComparer.Instance);
        readonly List<CompSkeletonPawn> tickPawnScratch = [];
        readonly List<CompSkeletonDirect> tickDirectScratch = [];
        readonly ConditionalWeakTable<Pawn, CompSkeletonPawn[]> pawnComps = [];
        readonly HashSet<ISceneResettable> sceneResettables = new(ReferenceEqualityComparer.Instance);
        readonly HashSet<SkeletonHandle> activeUiHandles = new(ReferenceEqualityComparer.Instance);
        readonly HashSet<SkeletonHandle> activeEffectHandles = new(ReferenceEqualityComparer.Instance);

        int sceneGeneration;
        bool isClearing;
        bool processingMapTicks;

        class ChannelComparer<T> : IEqualityComparer<EntityChannelKey<T>> where T : class
        {
            public bool Equals(EntityChannelKey<T> x, EntityChannelKey<T> y)
            {
                return ReferenceEquals(x.Entity, y.Entity) && x.Channel == y.Channel;
            }

            public int GetHashCode(EntityChannelKey<T> key)
            {
                return HashCode.Combine(RuntimeHelpers.GetHashCode(key.Entity), key.Channel);
            }
        }

        internal int SceneGeneration => sceneGeneration;
        internal bool IsClearing => isClearing;
        internal int ActivePawnCount => pawnRecords.Count;
        internal int ActiveDirectCount => thingRecords.Count;
        internal int ActiveGraphicCount => activeUiHandles.Count;
        internal int ActiveEffectCount => activeEffectHandles.Count;

        internal SkeletonHostService(AssetLoadService assetLoadService)
        {
            this.assetLoadService = assetLoadService;
        }

        public void RegisterSceneResettable(ISceneResettable resettable)
        {
            if (!isClearing && resettable != null)
            {
                sceneResettables.Add(resettable);
            }
        }

        public void UnregisterSceneResettable(ISceneResettable resettable)
        {
            if (resettable != null)
            {
                sceneResettables.Remove(resettable);
            }
        }

        public void Register(Pawn pawn, CompSkeletonPawn comp)
        {
            if (isClearing || pawn == null || comp == null) return;

            if (!pawnComps.TryGetValue(pawn, out CompSkeletonPawn[] comps))
            {
                pawnComps.Add(pawn, [comp]);
            }
            else if (Array.IndexOf(comps, comp) < 0)
            {
                pawnComps.AddOrUpdate(pawn, [.. comps, comp]);
            }
            RegisterSceneResettable(comp);
        }

        public void Unregister(Pawn pawn, CompSkeletonPawn comp)
        {
            UnregisterSceneResettable(comp);
            if (!pawnComps.TryGetValue(pawn, out CompSkeletonPawn[] comps)) return;
            int index = Array.IndexOf(comps, comp);
            if (index < 0) return;
            if (comps.Length == 1)
            {
                pawnComps.Remove(pawn);
                return;
            }

            CompSkeletonPawn[] remaining = new CompSkeletonPawn[comps.Length - 1];
            Array.Copy(comps, remaining, index);
            Array.Copy(comps, index + 1, remaining, index, remaining.Length - index);
            pawnComps.AddOrUpdate(pawn, remaining);
        }

        public void RegisterMapPawn(Map map, CompSkeletonPawn comp)
        {
            if (isClearing || map == null || comp == null) return;

            if (!mapBuckets.TryGetValue(map, out MapHostBucket bucket))
            {
                bucket = new MapHostBucket();
                mapBuckets.Add(map, bucket);
            }
            if (!bucket.Pawns.Contains(comp))
            {
                bucket.Pawns.Add(comp);
            }
        }

        public void UnregisterMapPawn(Map map, CompSkeletonPawn comp)
        {
            if (map == null || comp == null || !mapBuckets.TryGetValue(map, out MapHostBucket bucket)) return;

            bucket.Pawns.Remove(comp);
            if (bucket.IsEmpty)
            {
                mapBuckets.Remove(map);
            }
        }

        public void RegisterMapDirect(Map map, CompSkeletonDirect comp)
        {
            if (isClearing || map == null || comp == null) return;

            if (!mapBuckets.TryGetValue(map, out MapHostBucket bucket))
            {
                bucket = new MapHostBucket();
                mapBuckets.Add(map, bucket);
            }
            if (!bucket.Directs.Contains(comp))
            {
                bucket.Directs.Add(comp);
            }
        }

        public void UnregisterMapDirect(Map map, CompSkeletonDirect comp)
        {
            if (map == null || comp == null || !mapBuckets.TryGetValue(map, out MapHostBucket bucket)) return;

            bucket.Directs.Remove(comp);
            if (bucket.IsEmpty)
            {
                mapBuckets.Remove(map);
            }
        }

        // 按本帧逻辑 Tick 推进该地图上活跃的骨骼行为与轨道，不以相机视野矩形裁剪逻辑时钟。
        public void ProcessMapLogicalTicks(Map map, int ticksPassed)
        {
            if (isClearing || ticksPassed <= 0 || map == null || !mapBuckets.TryGetValue(map, out MapHostBucket bucket) || bucket.IsEmpty)
            {
                return;
            }

            List<CompSkeletonPawn> pawns;
            List<CompSkeletonDirect> directs;
            bool ownsScratch = !processingMapTicks;
            if (ownsScratch)
            {
                processingMapTicks = true;
                tickPawnScratch.Clear();
                tickDirectScratch.Clear();
                tickPawnScratch.AddRange(bucket.Pawns);
                tickDirectScratch.AddRange(bucket.Directs);
                pawns = tickPawnScratch;
                directs = tickDirectScratch;
            }
            else
            {
                pawns = [.. bucket.Pawns];
                directs = [.. bucket.Directs];
            }

            try
            {
                for (int index = 0; index < pawns.Count; index++)
                {
                    CompSkeletonPawn comp = pawns[index];
                    if (comp.IsDestroyed || comp.parent is not Pawn { Spawned: true, Suspended: false } pawn || !ReferenceEquals(pawn.Map, map))
                    {
                        continue;
                    }
                    try
                    {
                        comp.ProcessMapLogicalTicks(ticksPassed);
                    }
                    catch (Exception exception)
                    {
                        Log.Error($"[SpriteEvo] Exception while ticking Pawn skeleton '{pawn.ThingID}': {exception}");
                    }
                }

                for (int index = 0; index < directs.Count; index++)
                {
                    CompSkeletonDirect comp = directs[index];
                    if (comp.IsDestroyed || comp.parent is not { Spawned: true, Suspended: false } thing || !ReferenceEquals(thing.Map, map))
                    {
                        continue;
                    }
                    try
                    {
                        comp.ProcessMapLogicalTicks(ticksPassed);
                    }
                    catch (Exception exception)
                    {
                        Log.Error($"[SpriteEvo] Exception while ticking direct skeleton '{thing.ThingID}': {exception}");
                    }
                }
            }
            finally
            {
                if (ownsScratch)
                {
                    tickPawnScratch.Clear();
                    tickDirectScratch.Clear();
                    processingMapTicks = false;
                }
            }
        }

        // 在 MapDeiniter 清空地图引用前收集该地图上的已登记宿主，待 Deinit 完成后回收未走 DeSpawn 的直画与残留实例。
        public void PrepareMapRemoval(Map map)
        {
            if (isClearing || map == null) return;

            HashSet<CompSkeletonBase> snapshot = null;
            if (mapBuckets.TryGetValue(map, out MapHostBucket bucket))
            {
                for (int index = 0; index < bucket.Directs.Count; index++)
                {
                    snapshot ??= new HashSet<CompSkeletonBase>(ReferenceEqualityComparer.Instance);
                    snapshot.Add(bucket.Directs[index]);
                }
                for (int index = 0; index < bucket.Pawns.Count; index++)
                {
                    snapshot ??= new HashSet<CompSkeletonBase>(ReferenceEqualityComparer.Instance);
                    snapshot.Add(bucket.Pawns[index]);
                }
            }

            foreach (KeyValuePair<EntityChannelKey<Thing>, SkeletonHostRecord> pair in thingRecords)
            {
                if (ReferenceEquals(pair.Key.Entity?.Map, map) && pair.Value.DirectOwner != null)
                {
                    snapshot ??= new HashSet<CompSkeletonBase>(ReferenceEqualityComparer.Instance);
                    snapshot.Add(pair.Value.DirectOwner);
                }
            }

            foreach (KeyValuePair<EntityChannelKey<Pawn>, SkeletonHostRecord> pair in pawnRecords)
            {
                if (ReferenceEquals(pair.Key.Entity?.Map, map) && pair.Value.PawnOwner != null)
                {
                    snapshot ??= new HashSet<CompSkeletonBase>(ReferenceEqualityComparer.Instance);
                    snapshot.Add(pair.Value.PawnOwner);
                }
            }

            if (snapshot != null)
            {
                pendingMapRemovals[map] = [.. snapshot];
            }
        }

        public void FinishMapRemoval(Map map)
        {
            if (map == null) return;

            mapBuckets.Remove(map);
            if (!pendingMapRemovals.Remove(map, out List<CompSkeletonBase> hosts)) return;

            for (int index = 0; index < hosts.Count; index++)
            {
                CompSkeletonBase comp = hosts[index];
                if (comp == null || comp.IsDestroyed) continue;
                // 若角色已在 Deinit 期间被转移到其他地图并重新落地，则跳过。
                if (comp.parent != null && comp.parent.Spawned && !ReferenceEquals(comp.parent.Map, map)) continue;

                try
                {
                    comp.ReleaseForMapRemoved();
                }
                catch (Exception exception)
                {
                    Log.Error($"[SpriteEvo] Failed to release skeleton host on map removal: {exception}");
                }
            }
        }

        public bool TryGetComps(Pawn pawn, out ReadOnlySpan<CompSkeletonPawn> comps)
        {
            bool found = pawnComps.TryGetValue(pawn, out CompSkeletonPawn[] registered);
            comps = registered;
            return found;
        }

        public bool TryCreatePawnCandidate(Pawn pawn, CompSkeletonPawn owner, SpineSkeletonDef def, string variantId, out SkeletonHostRecord record)
        {
            ArgumentNullException.ThrowIfNull(pawn);
            return TryCreateCandidate(pawnRecords, pawn, owner, def, variantId, static entry => entry.PawnOwner, "Pawn", out record);
        }

        public bool CommitPawnRecord(Pawn pawn, string channel, CompSkeletonPawn owner, SkeletonHostRecord record)
        {
            if (owner == null || !ReferenceEquals(owner, record?.PawnOwner) || !ReferenceEquals(owner.parent, pawn) || owner.Channel != channel)
            {
                throw new ArgumentException("Candidate does not match the component or its channel.", nameof(record));
            }
            return CommitRecord(pawnRecords, pawn, channel, record, owner);
        }

        public bool TryCreateThingCandidate(Thing thing, CompSkeletonDirect owner, SpineSkeletonDef def, string variantId, out SkeletonHostRecord record)
        {
            ArgumentNullException.ThrowIfNull(thing);
            return TryCreateCandidate(thingRecords, thing, owner, def, variantId, static entry => entry.DirectOwner, "Thing", out record);
        }

        bool TryCreateCandidate<TEntity, TOwner>(
            Dictionary<EntityChannelKey<TEntity>, SkeletonHostRecord> table,
            TEntity entity,
            TOwner owner,
            SpineSkeletonDef def,
            string variantId,
            Func<SkeletonHostRecord, TOwner> ownerSelector,
            string entityKind,
            out SkeletonHostRecord record)
            where TEntity : Thing
            where TOwner : CompSkeletonBase
        {
            record = null;
            ArgumentNullException.ThrowIfNull(owner);
            ArgumentNullException.ThrowIfNull(def);
            string channel = def.ResolveChannel();
            if (!ReferenceEquals(owner.parent, entity))
            {
                throw new ArgumentException("The component does not belong to the requested entity.", nameof(owner));
            }
            if (owner.Channel != channel)
            {
                Log.ErrorOnce(
                    $"[SpriteEvo] SpineSkeletonDef '{def.defName}' (channel '{channel}') does not match component channel '{owner.Channel}' on {entityKind} {entity.ThingID}.",
                    Gen.HashCombine(def.GetHashCode(), owner.Channel.GetHashCode()));
                return false;
            }
            if (isClearing) return false;

            int generation = sceneGeneration;
            if (IsChannelOwnedByOther(table, entity, channel, owner, ownerSelector, entityKind) ||
                !TryCreateAnimator(def, variantId, true, out SkeletonAnimatorBase animator))
            {
                return false;
            }

            try
            {
                if (owner.Channel != channel || !ReferenceEquals(owner.parent, entity) || generation != sceneGeneration) return false;
                record = new SkeletonHostRecord(owner as CompSkeletonPawn, owner as CompSkeletonDirect, def, variantId, animator, generation, channel);
                return true;
            }
            finally
            {
                if (record == null) animator.Dispose();
            }
        }

        public bool CommitThingRecord(Thing thing, string channel, CompSkeletonDirect owner, SkeletonHostRecord record)
        {
            if (owner == null || !ReferenceEquals(owner, record?.DirectOwner) || !ReferenceEquals(owner.parent, thing) || owner.Channel != channel)
            {
                throw new ArgumentException("Candidate does not match the component or its channel.", nameof(record));
            }
            return CommitRecord(thingRecords, thing, channel, record, owner);
        }

        public void ReleaseThingRecord(Thing thing, string channel, SkeletonHostRecord record)
        {
            ReleaseRecord(thingRecords, thing, channel, record);
        }

        internal bool TryCreateAnimator(SkeletonDefBase def, string variantId, bool strictValidation, out SkeletonAnimatorBase animator)
        {
            animator = null;
            if (isClearing || def == null) return false;
            if (def.HasVariants && def.asset == null && string.IsNullOrEmpty(variantId)) return false;

            return SkeletonAnimatorBase.TryCreate(def.ToModel(variantId), assetLoadService, strictValidation, out animator);
        }

        internal void RegisterEffectHandle(SkeletonHandle handle)
        {
            if (handle != null && handle.IsActive)
            {
                activeEffectHandles.Add(handle);
            }
        }

        internal void UnregisterEffectHandle(SkeletonHandle handle)
        {
            if (handle != null)
            {
                activeEffectHandles.Remove(handle);
            }
        }

        internal void RegisterGraphicHandle(SkeletonHandle handle)
        {
            if (handle != null && handle.IsActive)
            {
                activeUiHandles.Add(handle);
            }
        }

        internal void UnregisterGraphicHandle(SkeletonHandle handle)
        {
            if (handle != null)
            {
                activeUiHandles.Remove(handle);
            }
        }

        public void GetActiveHandles(List<SkeletonHandle> results)
        {
            if (!UnityData.IsInMainThread) throw new InvalidOperationException("GetActiveHandles requires the main thread.");
            if (results == null) return;

            results.Clear();

            CollectHandles(pawnRecords, results);
            CollectHandles(thingRecords, results);
            foreach (SkeletonHandle handle in activeUiHandles)
            {
                if (handle.IsActive)
                {
                    results.Add(handle);
                }
            }
            foreach (SkeletonHandle handle in activeEffectHandles)
            {
                if (handle.IsActive)
                {
                    results.Add(handle);
                }
            }
        }

        public bool TryGetPawnController(Pawn pawn, string channel, out ISkeletonController controller)
        {
            controller = null;
            if (!UnityData.IsInMainThread || pawn == null || string.IsNullOrEmpty(channel) ||
                !pawnRecords.TryGetValue(new EntityChannelKey<Pawn>(pawn, channel), out SkeletonHostRecord record))
            {
                return false;
            }
            controller = record.PawnOwner;
            return controller != null;
        }

        public void ReleasePawnRecord(Pawn pawn, string channel, SkeletonHostRecord record)
        {
            ReleaseRecord(pawnRecords, pawn, channel, record);
        }

        internal void RefreshHostsForDef(SkeletonDefBase def, bool structural)
        {
            if (!UnityData.IsInMainThread || isClearing || def == null) return;

            HashSet<CompSkeletonPawn> matchedPawns = null;
            foreach (SkeletonHostRecord record in pawnRecords.Values)
            {
                if (!record.IsDisposed && ReferenceEquals(record.Def, def) && record.PawnOwner != null)
                {
                    matchedPawns ??= new(ReferenceEqualityComparer.Instance);
                    matchedPawns.Add(record.PawnOwner);
                }
            }
            foreach (MapHostBucket bucket in mapBuckets.Values)
            {
                for (int index = 0; index < bucket.Pawns.Count; index++)
                {
                    CompSkeletonPawn pawnComp = bucket.Pawns[index];
                    if (pawnComp != null && ReferenceEquals(pawnComp.ActiveSkeletonDef, def))
                    {
                        matchedPawns ??= new(ReferenceEqualityComparer.Instance);
                        matchedPawns.Add(pawnComp);
                    }
                }
            }
            if (matchedPawns != null)
            {
                foreach (CompSkeletonPawn pawnComp in matchedPawns)
                {
                    pawnComp.RefreshForLiveDefEdit(structural);
                }
            }

            HashSet<CompSkeletonDirect> matchedDirects = null;
            foreach (SkeletonHostRecord record in thingRecords.Values)
            {
                if (!record.IsDisposed && ReferenceEquals(record.Def, def) && record.DirectOwner != null)
                {
                    matchedDirects ??= new(ReferenceEqualityComparer.Instance);
                    matchedDirects.Add(record.DirectOwner);
                }
            }
            foreach (MapHostBucket bucket in mapBuckets.Values)
            {
                for (int index = 0; index < bucket.Directs.Count; index++)
                {
                    CompSkeletonDirect directComp = bucket.Directs[index];
                    if (directComp != null && ReferenceEquals(directComp.ActiveSkeletonDef, def))
                    {
                        matchedDirects ??= new(ReferenceEqualityComparer.Instance);
                        matchedDirects.Add(directComp);
                    }
                }
            }
            if (matchedDirects != null)
            {
                foreach (CompSkeletonDirect directComp in matchedDirects)
                {
                    directComp.RefreshForLiveDefEdit(structural);
                }
            }

            List<SkeletonGraphic> matchedGraphics = null;
            foreach (SkeletonHandle handle in activeUiHandles)
            {
                if (handle.IsActive && ReferenceEquals(handle.Def, def) && handle.RawTarget is SkeletonGraphic graphic)
                {
                    matchedGraphics ??= [];
                    matchedGraphics.Add(graphic);
                }
            }
            if (matchedGraphics != null)
            {
                for (int index = 0; index < matchedGraphics.Count; index++)
                {
                    matchedGraphics[index].RefreshForLiveDefEdit(structural);
                }
            }

            List<Mote_Skeleton> matchedEffects = null;
            foreach (SkeletonHandle handle in activeEffectHandles)
            {
                if (handle.IsActive && ReferenceEquals(handle.Def, def) && handle.RawTarget is Mote_Skeleton mote)
                {
                    matchedEffects ??= [];
                    matchedEffects.Add(mote);
                }
            }
            if (matchedEffects != null)
            {
                for (int index = 0; index < matchedEffects.Count; index++)
                {
                    matchedEffects[index].RefreshForLiveDefEdit(structural);
                }
            }
        }

        public void Clear()
        {
            if (isClearing) return;

            isClearing = true;
            sceneGeneration++;
            try
            {
                if (sceneResettables.Count > 0)
                {
                    List<ISceneResettable> hosts = [.. sceneResettables];
                    sceneResettables.Clear();
                    for (int index = 0; index < hosts.Count; index++)
                    {
                        try
                        {
                            hosts[index].ReleaseForSceneChange();
                        }
                        catch (Exception exception)
                        {
                            Log.Error($"[SpriteEvo] Failed to release scene-resettable host on scene change: {exception}");
                        }
                    }
                }

                DisposeAllRecords(pawnRecords);
                DisposeAllRecords(thingRecords);
                BehaviorRunner.ClearActiveGameTickRunners();
                mapBuckets.Clear();
                pendingMapRemovals.Clear();
                pawnComps.Clear();
                PawnDrawCommitScope.Clear();
                activeUiHandles.RemoveWhere(static handle => !handle.IsActive);
                activeEffectHandles.RemoveWhere(static handle => !handle.IsActive);
            }
            finally
            {
                isClearing = false;
            }
        }

        bool IsChannelOwnedByOther<TEntity, TOwner>(
            Dictionary<EntityChannelKey<TEntity>, SkeletonHostRecord> table,
            TEntity entity,
            string channel,
            TOwner owner,
            Func<SkeletonHostRecord, TOwner> ownerSelector,
            string entityKind)
            where TEntity : Thing
            where TOwner : class
        {
            if (entity == null || owner == null || string.IsNullOrEmpty(channel)) return false;

            if (table.TryGetValue(new EntityChannelKey<TEntity>(entity, channel), out SkeletonHostRecord existing) && !ReferenceEquals(ownerSelector(existing), owner))
            {
                Log.ErrorOnce(
                    $"[SpriteEvo] Channel '{channel}' on {entityKind} {entity.ThingID} is already occupied by '{existing.Def?.defName ?? "<unknown>"}'.",
                    Gen.HashCombine(entity.thingIDNumber, channel.GetHashCode()));
                return true;
            }

            return false;
        }

        bool CommitRecord<TEntity>(
            Dictionary<EntityChannelKey<TEntity>, SkeletonHostRecord> table,
            TEntity entity,
            string channel,
            SkeletonHostRecord record,
            ISceneResettable resettableOwner)
            where TEntity : class
        {
            if (entity == null || string.IsNullOrEmpty(channel) || record.Handle.Channel != channel ||
                record.Def?.ResolveChannel() != channel || !ReferenceEquals(record.Handle.Thing, entity))
            {
                throw new ArgumentException("Candidate does not match the registered entity and channel.", nameof(record));
            }
            if (isClearing || record.SceneGeneration != sceneGeneration || record.IsDisposed || !table.TryAdd(new EntityChannelKey<TEntity>(entity, channel), record)) return false;

            RegisterSceneResettable(resettableOwner);
            return true;
        }

        static void ReleaseRecord<TEntity>(
            Dictionary<EntityChannelKey<TEntity>, SkeletonHostRecord> table,
            TEntity entity,
            string channel,
            SkeletonHostRecord record)
            where TEntity : class
        {
            if (entity == null || string.IsNullOrEmpty(channel))
            {
                record?.Dispose();
                return;
            }

            EntityChannelKey<TEntity> key = new(entity, channel);
            if (table.TryGetValue(key, out SkeletonHostRecord current) && ReferenceEquals(current, record))
            {
                table.Remove(key);
                current.Dispose();
            }
            else if (record != null && !ReferenceEquals(current, record))
            {
                record.Dispose();
            }
        }

        static void CollectHandles<TEntity>(
            Dictionary<EntityChannelKey<TEntity>, SkeletonHostRecord> table,
            List<SkeletonHandle> results)
            where TEntity : class
        {
            foreach (SkeletonHostRecord record in table.Values)
            {
                if (!record.IsDisposed && record.Handle.IsActive)
                {
                    results.Add(record.Handle);
                }
            }
        }

        static void DisposeAllRecords<TEntity>(Dictionary<EntityChannelKey<TEntity>, SkeletonHostRecord> table)
            where TEntity : class
        {
            if (table.Count == 0) return;

            List<SkeletonHostRecord> leftovers = [.. table.Values];
            table.Clear();
            for (int index = 0; index < leftovers.Count; index++)
            {
                leftovers[index].Dispose();
            }
        }
    }
}
