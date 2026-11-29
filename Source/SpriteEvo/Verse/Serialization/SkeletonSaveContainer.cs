using SpriteEvo.Runtime;
using System;
using System.Collections.Generic;
using Verse;

namespace SpriteEvo.Serialization
{
    internal class SavedOverlaySkin : IExposable
    {
        public string key;
        public string skin;
        public int order;

        public void ExposeData()
        {
            Scribe_Values.Look(ref key, "key", null, false);
            Scribe_Values.Look(ref skin, "skin", null, false);
            Scribe_Values.Look(ref order, "order", 0, false);
        }
    }

    internal class SavedExternalAttachment : IExposable
    {
        public string slot;
        public SpineAssetDef asset;
        public string sourceSkin;
        public string sourceSlot;
        public string sourceAttachment;

        public void ExposeData()
        {
            Scribe_Values.Look(ref slot, "slot", null, false);
            Scribe_Defs.Look(ref asset, "asset");
            Scribe_Values.Look(ref sourceSkin, "sourceSkin", null, false);
            Scribe_Values.Look(ref sourceSlot, "sourceSlot", null, false);
            Scribe_Values.Look(ref sourceAttachment, "sourceAttachment", null, false);
        }
    }

    // 按类型全局复用的序列化器实例缓存；自定义 SkeletonStateSerializer 必须保持无状态。
    internal static class SkeletonSerializerCache
    {
        static readonly SkeletonStateSerializer defaultSerializer = new();
        static readonly Dictionary<Type, SkeletonStateSerializer> cache = [];

        internal static SkeletonStateSerializer Get(Type serializerType)
        {
            if (serializerType == null) return null;
            if (serializerType == typeof(SkeletonStateSerializer)) return defaultSerializer;
            if (cache.TryGetValue(serializerType, out SkeletonStateSerializer cached)) return cached;

            SkeletonStateSerializer resolved = null;
            if (SkeletonTypeResolver.IsInstantiable<SkeletonStateSerializer>(serializerType))
            {
                try
                {
                    resolved = (SkeletonStateSerializer)Activator.CreateInstance(serializerType);
                }
                catch (Exception exception)
                {
                    Log.ErrorOnce(
                        $"[SpriteEvo] Failed to instantiate serializer '{serializerType.FullName}': {exception}",
                        serializerType.GetHashCode());
                }
            }
            else
            {
                Log.ErrorOnce(
                    $"[SpriteEvo] Invalid serializerClass '{serializerType.FullName}': must inherit from {nameof(SkeletonStateSerializer)} with a public parameterless constructor.",
                    serializerType.GetHashCode());
            }

            cache[serializerType] = resolved;
            return resolved;
        }
    }

    internal class SkeletonChannelSave : IExposable
    {
        readonly ThingWithComps parent;
        CompSkeletonBase owner;
        SkeletonSaveContext context;
        string channel;
        string formatId;
        bool formatMatched;

        internal SkeletonChannelSave(CompSkeletonBase owner, SkeletonSaveContext context)
        {
            this.owner = owner;
            this.context = context;
            parent = owner.parent;
            channel = owner.Channel;
            formatId = owner.ActiveSerializer?.FormatId;
            formatMatched = true;
        }

        public SkeletonChannelSave(ThingWithComps parent)
        {
            this.parent = parent;
        }

        internal string Channel => channel;

        public void ExposeData()
        {
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                Scribe_Values.Look(ref channel, "channel", null, false);
                Scribe_Values.Look(ref formatId, "fmt", null, false);
                owner.ExposeChannelEntryState(context);
                owner.ExposeChannelExtraData();
                return;
            }

            if (Scribe.mode == LoadSaveMode.LoadingVars)
            {
                Scribe_Values.Look(ref channel, "channel", null, false);
                Scribe_Values.Look(ref formatId, "fmt", null, false);

                owner = SkeletonSaveContainer.FindOwner(parent, channel);
                if (owner == null)
                {
                    Log.WarningOnce(
                        $"[SpriteEvo] No owner for saved channel '{channel}' on '{parent?.ThingID}'.",
                        HashCode.Combine(parent?.ThingID, channel));
                    return;
                }

                context = new SkeletonSaveContext(owner);
                SkeletonStateSerializer serializer = owner.ActiveSerializer;
                if (serializer != null)
                {
                    string expectedFormatId = serializer.FormatId;
                    formatMatched = formatId == expectedFormatId;
                    if (formatMatched)
                    {
                        owner.ExposeChannelEntryState(context);
                    }
                    else if (!serializer.TryMigrateFrom(formatId, context))
                    {
                        Log.WarningOnce(
                            $"[SpriteEvo] Channel '{channel}' serializer format mismatch (saved '{formatId ?? "default"}', expected '{expectedFormatId ?? "default"}'); resetting skeleton state to Def defaults.",
                            HashCode.Combine(channel, formatId, expectedFormatId));
                    }
                }
                else
                {
                    // 序列化器未启用时（默认关闭）：仅在无格式标记时允许子类覆写的 ExposeChannelState 执行（默认实现为空操作）；若存档携带非空格式标记则跳过并保持默认态。
                    formatMatched = formatId == null;
                    if (formatMatched)
                    {
                        owner.ExposeChannelEntryState(context);
                    }
                }

                // 即使骨骼主体未启用序列化器或因格式切换回退默认，仍独立恢复子类业务扩展字段。
                owner.ExposeChannelExtraData();
                owner.NotifyLoadedFromChannelEntry();
                return;
            }

            if (owner == null) return;

            if (Scribe.mode is LoadSaveMode.ResolvingCrossRefs or LoadSaveMode.PostLoadInit)
            {
                if (formatMatched)
                {
                    owner.ExposeChannelEntryState(context);
                }
                owner.ExposeChannelExtraData();
            }
        }
    }

    internal static class SkeletonSaveContainer
    {
        internal const string NodeName = "spriteEvo";

        internal static CompSkeletonBase FindPrimary(ThingWithComps parent)
        {
            List<ThingComp> comps = parent?.AllComps;
            if (comps == null) return null;

            for (int index = 0; index < comps.Count; index++)
            {
                if (comps[index] is CompSkeletonBase channel) return channel;
            }

            return null;
        }

        // 同通道存在多个组件时优先归属已配置默认骨骼的组件，避免继承自 Human 的子种族被内置空占位通道抢占。
        internal static T FindOwner<T>(ThingWithComps parent, string channel) where T : CompSkeletonBase
        {
            List<ThingComp> comps = parent?.AllComps;
            if (comps == null || string.IsNullOrEmpty(channel)) return null;

            T firstFallback = null;
            for (int index = 0; index < comps.Count; index++)
            {
                if (comps[index] is not T candidate || candidate.Channel != channel) continue;
                if (candidate.BaseProps.skeleton != null) return candidate;

                firstFallback ??= candidate;
            }

            return firstFallback;
        }

        internal static CompSkeletonBase FindOwner(ThingWithComps parent, string channel)
        {
            if (parent is Pawn)
            {
                return (CompSkeletonBase)FindOwner<CompSkeletonPawn>(parent, channel) ?? FindOwner<CompSkeletonDirect>(parent, channel);
            }

            return (CompSkeletonBase)FindOwner<CompSkeletonDirect>(parent, channel) ?? FindOwner<CompSkeletonPawn>(parent, channel);
        }

        internal static void ExposeForHost(ThingWithComps parent)
        {
            if (parent == null) return;

            if (Scribe.mode == LoadSaveMode.Saving)
            {
                WriteHostNode(parent);
                return;
            }

            if (Scribe.mode == LoadSaveMode.LoadingVars)
            {
                ReadHostNode(parent);
            }
        }

        static void WriteHostNode(ThingWithComps parent)
        {
            List<ThingComp> comps = parent.AllComps;
            if (comps == null) return;

            List<SkeletonChannelSave> entries = null;
            for (int index = 0; index < comps.Count; index++)
            {
                if (comps[index] is not CompSkeletonBase channel) continue;

                SkeletonFollowState follow = channel.FollowState;
                if (follow != null && follow.target != null && follow.target.Destroyed) follow.Clear();

                if (!channel.IsPrimaryOwnerForChannel()) continue;
                if (!channel.HasActivePersistence()) continue;
                SkeletonSaveContext context = new(channel);
                if (!channel.ShouldWriteSaveEntry(context)) continue;

                entries ??= [];
                entries.Add(new SkeletonChannelSave(channel, context));
            }

            if (entries == null || entries.Count == 0) return;

            if (entries.Count > 1)
            {
                entries.Sort(CompareChannelEntries);
            }

            if (!Scribe.EnterNode(NodeName)) return;

            try
            {
                Scribe_Collections.Look(ref entries, "channels", LookMode.Deep, parent);
            }
            finally
            {
                Scribe.ExitNode();
            }
        }

        static void ReadHostNode(ThingWithComps parent)
        {
            // 先清空同宿主全部通道的读档标志，避免兄弟组件在后续 PostExposeData 中互相覆盖状态。
            List<ThingComp> comps = parent.AllComps;
            if (comps != null)
            {
                for (int index = 0; index < comps.Count; index++)
                {
                    if (comps[index] is CompSkeletonBase channel)
                    {
                        channel.ResetLoadTracking();
                    }
                }
            }

            if (Scribe.loader.curXmlParent == null || Scribe.loader.curXmlParent[NodeName] == null) return;
            if (!Scribe.EnterNode(NodeName)) return;

            try
            {
                List<SkeletonChannelSave> loaded = null;
                Scribe_Collections.Look(ref loaded, "channels", LookMode.Deep, parent);
            }
            finally
            {
                Scribe.ExitNode();
            }
        }

        static int CompareChannelEntries(SkeletonChannelSave left, SkeletonChannelSave right)
        {
            return string.CompareOrdinal(left.Channel, right.Channel);
        }
    }
}
