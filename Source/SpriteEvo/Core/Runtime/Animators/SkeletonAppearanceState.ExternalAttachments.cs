using SpriteEvo.Assets;
using System.Collections.Generic;

namespace SpriteEvo.Runtime
{
    public partial class SkeletonAppearanceState
    {
        readonly struct ExternalAttachmentEntry
        {
            public readonly SkeletonAssetLease Lease;
            public readonly string SourceSkin;
            public readonly string SourceSlot;
            public readonly string SourceAttachment;

            public ExternalAttachmentEntry(SkeletonAssetLease lease, string sourceSkin, string sourceSlot, string sourceAttachment)
            {
                Lease = lease;
                SourceSkin = sourceSkin;
                SourceSlot = sourceSlot;
                SourceAttachment = sourceAttachment;
            }
        }

        Dictionary<string, ExternalAttachmentEntry> externalAttachmentOverrides;
        HashSet<string> trackedExternalSlots;
        HashSet<string> clearedExternalSlots;

        public void SetExternalAttachment(
            string slotName,
            SkeletonDataAsset sourceAsset,
            string sourceSkin,
            string sourceSlot,
            string sourceAttachment)
        {
            if (string.IsNullOrEmpty(slotName) || sourceAsset == null || sourceAsset.IsDisposed) return;

            SkeletonAssetLease lease = new(sourceAsset);
            externalAttachmentOverrides ??= [];
            if (externalAttachmentOverrides.TryGetValue(slotName, out ExternalAttachmentEntry old))
            {
                old.Lease.Dispose();
            }
            externalAttachmentOverrides[slotName] = new ExternalAttachmentEntry(lease, sourceSkin, sourceSlot, sourceAttachment);
            trackedExternalSlots?.Remove(slotName);
            clearedExternalSlots?.Remove(slotName);
            attachmentOverrides.Remove(slotName);
            Version++;
        }

        // 供单资产动画器轻量记录外借槽位归属（底层实例已持有资产引用，不重复引用），确保与组件持久化元数据一致。
        internal void MarkExternalAttachmentSlot(string slotName)
        {
            if (string.IsNullOrEmpty(slotName)) return;

            (trackedExternalSlots ??= []).Add(slotName);
            clearedExternalSlots?.Remove(slotName);
            attachmentOverrides.Remove(slotName);
            Version++;
        }

        public bool HasExternalAttachmentOverride(string slotName)
        {
            if (string.IsNullOrEmpty(slotName)) return false;

            return (externalAttachmentOverrides != null && externalAttachmentOverrides.ContainsKey(slotName)) ||
                (trackedExternalSlots != null && trackedExternalSlots.Contains(slotName));
        }

        internal bool IsExternalAttachmentCleared(string slotName)
        {
            return !string.IsNullOrEmpty(slotName) &&
                clearedExternalSlots != null &&
                clearedExternalSlots.Contains(slotName);
        }

        public void ClearExternalAttachment(string slotName)
        {
            if (string.IsNullOrEmpty(slotName)) return;

            bool removed = RemoveExternalAttachmentOverride(slotName);
            clearedExternalSlots ??= [];
            if (clearedExternalSlots.Add(slotName) || removed)
            {
                Version++;
            }
        }

        void ApplyExternalAttachmentsTo(ISkeletonInstance target)
        {
            if (clearedExternalSlots != null)
            {
                foreach (string slotName in clearedExternalSlots)
                {
                    target.ClearExternalAttachment(slotName);
                }
            }

            if (externalAttachmentOverrides == null) return;

            foreach (KeyValuePair<string, ExternalAttachmentEntry> pair in externalAttachmentOverrides)
            {
                SkeletonDataAsset sourceAsset = pair.Value.Lease.Asset;
                if (sourceAsset == null ||
                    sourceAsset.IsDisposed ||
                    !target.SetExternalAttachment(pair.Key, sourceAsset, pair.Value.SourceSkin, pair.Value.SourceSlot, pair.Value.SourceAttachment))
                {
                    // 当前面无法应用新外借附件时，同时清掉旧外借附件与旧普通覆写并恢复默认附件。
                    target.ClearExternalAttachment(pair.Key);
                    (target as IAppearanceResettableInstance)?.ClearAttachmentOverride(pair.Key);
                }
            }
        }

        bool RemoveExternalAttachmentOverride(string slotName)
        {
            if (string.IsNullOrEmpty(slotName)) return false;

            bool removedTracked = trackedExternalSlots != null && trackedExternalSlots.Remove(slotName);
            if (externalAttachmentOverrides == null || !externalAttachmentOverrides.Remove(slotName, out ExternalAttachmentEntry old))
            {
                return removedTracked;
            }

            old.Lease.Dispose();
            return true;
        }

        bool ClearAllExternalAttachmentOverrides()
        {
            bool changed = false;
            if (externalAttachmentOverrides != null && externalAttachmentOverrides.Count > 0)
            {
                clearedExternalSlots ??= [];
                foreach (KeyValuePair<string, ExternalAttachmentEntry> pair in externalAttachmentOverrides)
                {
                    clearedExternalSlots.Add(pair.Key);
                    pair.Value.Lease.Dispose();
                }
                externalAttachmentOverrides.Clear();
                changed = true;
            }
            if (trackedExternalSlots != null && trackedExternalSlots.Count > 0)
            {
                clearedExternalSlots ??= [];
                foreach (string slotName in trackedExternalSlots)
                {
                    clearedExternalSlots.Add(slotName);
                }
                trackedExternalSlots.Clear();
                changed = true;
            }
            return changed;
        }

        void DisposeExternalAttachments()
        {
            if (externalAttachmentOverrides != null)
            {
                foreach (KeyValuePair<string, ExternalAttachmentEntry> pair in externalAttachmentOverrides)
                {
                    pair.Value.Lease.Dispose();
                }
                externalAttachmentOverrides.Clear();
            }
            trackedExternalSlots?.Clear();
            clearedExternalSlots?.Clear();
        }
    }
}
