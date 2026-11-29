using SpriteEvo.Assets;
using SpriteEvo.Runtime;
using System.Collections.Generic;

namespace SpriteEvo.UI
{
    public partial class SkeletonGraphic
    {
        readonly struct ExplicitExternalAttachment
        {
            public readonly SkeletonAssetLease Lease;
            public readonly string SourceSkin;
            public readonly string SourceSlot;
            public readonly string SourceAttachment;

            public ExplicitExternalAttachment(SkeletonAssetLease lease, string sourceSkin, string sourceSlot, string sourceAttachment)
            {
                Lease = lease;
                SourceSkin = sourceSkin;
                SourceSlot = sourceSlot;
                SourceAttachment = sourceAttachment;
            }
        }

        Dictionary<string, ExplicitExternalAttachment> explicitExternalAttachments;

        public bool SetExternalAttachment(
            string slotName,
            SkeletonDataAsset sourceAsset,
            string sourceSkin,
            string sourceSlot,
            string sourceAttachment)
        {
            if (!CanControlMainThread || !animator.SetExternalAttachment(slotName, sourceAsset, sourceSkin, sourceSlot, sourceAttachment))
            {
                return false;
            }

            SkeletonAssetLease lease = new(sourceAsset);
            explicitExternalAttachments ??= [];
            if (explicitExternalAttachments.TryGetValue(slotName, out ExplicitExternalAttachment old))
            {
                old.Lease.Dispose();
            }
            explicitExternalAttachments[slotName] = new ExplicitExternalAttachment(lease, sourceSkin, sourceSlot, sourceAttachment);
            explicitAttachments?.Remove(slotName);
            hasAutoBounds = false;
            return true;
        }

        /// <summary>从同版本外部 SpineAssetDef 借用附件覆盖 UI 骨骼指定槽位。</summary>
        public bool SetExternalAttachment(
            string slotName,
            SpineAssetDef sourceAssetDef,
            string sourceSkin,
            string sourceSlot,
            string sourceAttachment)
        {
            if (!CanControlMainThread || sourceAssetDef == null) return false;
            if (!EvoRuntime.Assets.TryAcquire(sourceAssetDef.ToSource(), out SkeletonAssetLease tempLease)) return false;

            using (tempLease)
            {
                return SetExternalAttachment(slotName, tempLease.Asset, sourceSkin, sourceSlot, sourceAttachment);
            }
        }

        public bool ClearExternalAttachment(string slotName)
        {
            if (!CanControlMainThread || !animator.ClearExternalAttachment(slotName)) return false;
            RemoveExplicitExternalAttachment(slotName);
            hasAutoBounds = false;
            return true;
        }

        internal void ResetToSetupPose()
        {
            if (!CanControlMainThread) return;

            animator.ResetToSetupPose();
            explicitAttachments?.Clear();
            ClearExplicitExternalAttachments();
            hasAutoBounds = false;
        }

        void ReplayExplicitExternalAttachments(SkeletonAnimatorBase targetAnimator)
        {
            if (explicitExternalAttachments == null || explicitExternalAttachments.Count == 0) return;

            List<string> staleSlots = null;
            foreach (KeyValuePair<string, ExplicitExternalAttachment> pair in explicitExternalAttachments)
            {
                SkeletonDataAsset srcAsset = pair.Value.Lease.Asset;
                if (srcAsset == null ||
                    srcAsset.IsDisposed ||
                    !targetAnimator.SetExternalAttachment(pair.Key, srcAsset, pair.Value.SourceSkin, pair.Value.SourceSlot, pair.Value.SourceAttachment))
                {
                    staleSlots ??= [];
                    staleSlots.Add(pair.Key);
                }
            }
            if (staleSlots == null) return;

            for (int index = 0; index < staleSlots.Count; index++)
            {
                RemoveExplicitExternalAttachment(staleSlots[index]);
            }
        }

        void RemoveExplicitExternalAttachment(string slotName)
        {
            if (string.IsNullOrEmpty(slotName) ||
                explicitExternalAttachments == null ||
                !explicitExternalAttachments.Remove(slotName, out ExplicitExternalAttachment old))
            {
                return;
            }

            old.Lease.Dispose();
        }

        void ClearExplicitExternalAttachments()
        {
            if (explicitExternalAttachments == null || explicitExternalAttachments.Count == 0) return;

            foreach (KeyValuePair<string, ExplicitExternalAttachment> pair in explicitExternalAttachments)
            {
                pair.Value.Lease.Dispose();
            }
            explicitExternalAttachments.Clear();
        }
    }
}
