using SpriteEvo.Assets;
using SpriteEvo.Behaviors;
using SpriteEvo.Runtime;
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
        public string VariantId { get; private set; }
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
            VariantId = variantId;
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
            VariantId = nextVariantId;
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

        readonly AssetLoadService assetLoadService;
        readonly Dictionary<EntityChannelKey<Pawn>, SkeletonHostRecord> pawnRecords = new(new ChannelComparer<Pawn>());
        readonly Dictionary<EntityChannelKey<Thing>, SkeletonHostRecord> thingRecords = new(new ChannelComparer<Thing>());
        readonly ConditionalWeakTable<Pawn, CompSkeletonPawn[]> pawnComps = [];
        readonly HashSet<ISceneResettable> sceneResettables = new(ReferenceEqualityComparer.Instance);
        readonly HashSet<SkeletonHandle> activeUiHandles = new(ReferenceEqualityComparer.Instance);
        readonly HashSet<SkeletonHandle> activeEffectHandles = new(ReferenceEqualityComparer.Instance);

        int sceneGeneration;
        bool isClearing;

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

        public bool TryGetComps(Pawn pawn, out ReadOnlySpan<CompSkeletonPawn> comps)
        {
            bool found = pawnComps.TryGetValue(pawn, out CompSkeletonPawn[] registered);
            comps = registered;
            return found;
        }

        public bool IsPawnChannelOwnedByOther(Pawn pawn, string channel, CompSkeletonPawn owner)
        {
            return IsChannelOwnedByOther(pawnRecords, pawn, channel, owner, static record => record.PawnOwner, "Pawn");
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

        public bool IsThingChannelOwnedByOther(Thing thing, string channel, CompSkeletonDirect owner)
        {
            return IsChannelOwnedByOther(thingRecords, thing, channel, owner, static record => record.DirectOwner, "Thing");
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
            if (!ReferenceEquals(owner.parent, entity) || owner.Channel != channel)
            {
                throw new ArgumentException("The component does not belong to the requested entity and channel.", nameof(owner));
            }
            if (isClearing) return false;

            int generation = sceneGeneration;
            bool strict = !def.HasVariants;
            if (IsChannelOwnedByOther(table, entity, channel, owner, ownerSelector, entityKind) ||
                !TryCreateAnimator(def, variantId, strict, out SkeletonAnimatorBase animator))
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

            return SkeletonAnimatorBase.TryCreate(def.ToModel(variantId, strictValidation), assetLoadService, out animator);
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
