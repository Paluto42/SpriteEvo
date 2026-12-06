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
            clearedExternalSlots?.Remove(slotName);
            attachmentOverrides.Remove(slotName);
            Version++;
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
                    // 当前面无法应用新外借附件时，须清理该槽残留的旧外借附件并释放旧资产引用，恢复默认附件。
                    target.ClearExternalAttachment(pair.Key);
                }
            }
        }

        bool RemoveExternalAttachmentOverride(string slotName)
        {
            if (string.IsNullOrEmpty(slotName) ||
                externalAttachmentOverrides == null ||
                !externalAttachmentOverrides.Remove(slotName, out ExternalAttachmentEntry old))
            {
                return false;
            }

            old.Lease.Dispose();
            return true;
        }

        bool ClearAllExternalAttachmentOverrides()
        {
            if (externalAttachmentOverrides == null || externalAttachmentOverrides.Count == 0) return false;

            clearedExternalSlots ??= [];
            foreach (KeyValuePair<string, ExternalAttachmentEntry> pair in externalAttachmentOverrides)
            {
                clearedExternalSlots.Add(pair.Key);
                pair.Value.Lease.Dispose();
            }
            externalAttachmentOverrides.Clear();
            return true;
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
            clearedExternalSlots?.Clear();
        }
    }
}
