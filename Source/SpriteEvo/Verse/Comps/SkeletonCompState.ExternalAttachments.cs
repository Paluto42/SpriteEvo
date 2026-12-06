using SpriteEvo.Assets;
using SpriteEvo.Runtime;
using SpriteEvo.Serialization;
using Verse;

namespace SpriteEvo
{
    internal partial class SkeletonCompState
    {
        internal bool SetExternalAttachment(
            string slotName,
            SkeletonDataAsset sourceAsset,
            string sourceSkin,
            string sourceSlot,
            string sourceAttachment)
        {
            if (!UnityData.IsInMainThread ||
                string.IsNullOrEmpty(slotName) ||
                sourceAsset == null ||
                sourceAsset.IsDisposed ||
                string.IsNullOrEmpty(sourceSlot) ||
                string.IsNullOrEmpty(sourceAttachment))
            {
                return false;
            }

            SkeletonAnimatorBase animator = ensureAnimator();
            if (animator == null || !animator.SetExternalAttachment(slotName, sourceAsset, sourceSkin, sourceSlot, sourceAttachment))
            {
                return false;
            }

            activeAttachments?.Remove(slotName);
            RemoveSavedExternalAttachment(slotName);
            return true;
        }

        internal bool SetExternalAttachment(
            string slotName,
            SpineAssetDef sourceAssetDef,
            string sourceSkin,
            string sourceSlot,
            string sourceAttachment)
        {
            if (!UnityData.IsInMainThread ||
                string.IsNullOrEmpty(slotName) ||
                sourceAssetDef == null ||
                string.IsNullOrEmpty(sourceSlot) ||
                string.IsNullOrEmpty(sourceAttachment))
            {
                return false;
            }

            // 先确保宿主动画器就绪，再临时持有来源资产引用，防止空闲缓存上限为 0 时在加载宿主途中淘汰来源。
            SkeletonAnimatorBase animator = ensureAnimator();
            if (animator == null) return false;
            if (!EvoRuntime.Assets.TryAcquire(sourceAssetDef.ToSource(), out SkeletonAssetLease tempLease)) return false;

            using (tempLease)
            {
                if (!animator.SetExternalAttachment(slotName, tempLease.Asset, sourceSkin, sourceSlot, sourceAttachment))
                {
                    return false;
                }
            }

            activeAttachments?.Remove(slotName);
            UpsertSavedExternalAttachment(slotName, sourceAssetDef, sourceSkin, sourceSlot, sourceAttachment);
            return true;
        }

        internal bool ClearExternalAttachment(string slotName)
        {
            if (!UnityData.IsInMainThread || string.IsNullOrEmpty(slotName)) return false;

            SkeletonAnimatorBase animator = ensureAnimator();
            if (animator == null || !animator.ClearExternalAttachment(slotName)) return false;

            RemoveSavedExternalAttachment(slotName);
            return true;
        }

        internal void ClearAttachmentOverridesForSetupPose()
        {
            activeAttachments?.Clear();
            activeExternalAttachments?.Clear();
        }

        internal bool IsSavedExternalAttachmentLive(SkeletonAnimatorBase animator, string slotName)
        {
            if (string.IsNullOrEmpty(slotName)) return false;

            SkeletonAppearanceState live = animator != null && !animator.IsDisposed ? animator.LiveAppearance : null;
            return live == null || live.HasExternalAttachmentOverride(slotName);
        }

        internal void PruneStaleSavedExternalAttachments(SkeletonAnimatorBase animator)
        {
            if (activeExternalAttachments == null || activeExternalAttachments.Count == 0) return;

            for (int index = activeExternalAttachments.Count - 1; index >= 0; index--)
            {
                SavedExternalAttachment entry = activeExternalAttachments[index];
                if (entry == null || !IsSavedExternalAttachmentLive(animator, entry.slot))
                {
                    activeExternalAttachments.RemoveAt(index);
                }
            }
        }

        void ApplySavedExternalAttachmentsForVariant(SkeletonAnimatorBase previousAnimator, SkeletonAnimatorBase nextAnimator, VariantAppearance prepared)
        {
            if (activeExternalAttachments == null || activeExternalAttachments.Count == 0) return;

            for (int index = activeExternalAttachments.Count - 1; index >= 0; index--)
            {
                SavedExternalAttachment entry = activeExternalAttachments[index];
                if (entry == null || !IsSavedExternalAttachmentLive(previousAnimator, entry.slot))
                {
                    (prepared.rejectedExternal ??= []).Add(entry);
                    continue;
                }

                bool applied = false;
                if (entry.asset != null)
                {
                    if (!EvoRuntime.Assets.TryAcquire(entry.asset.ToSource(), out SkeletonAssetLease tempLease)) continue;
                    using (tempLease)
                    {
                        applied = nextAnimator.SetExternalAttachment(entry.slot, tempLease.Asset, entry.sourceSkin, entry.sourceSlot, entry.sourceAttachment);
                    }
                }
                if (!applied)
                {
                    (prepared.rejectedExternal ??= []).Add(entry);
                }
            }
        }

        internal void ApplySavedExternalAttachmentsOnLoad(SkeletonAnimatorBase animator)
        {
            if (activeExternalAttachments == null || activeExternalAttachments.Count == 0) return;

            for (int index = 0; index < activeExternalAttachments.Count; index++)
            {
                SavedExternalAttachment entry = activeExternalAttachments[index];
                if (entry == null || entry.asset == null) continue;
                if (!EvoRuntime.Assets.TryAcquire(entry.asset.ToSource(), out SkeletonAssetLease tempLease)) continue;

                using (tempLease)
                {
                    animator.SetExternalAttachment(entry.slot, tempLease.Asset, entry.sourceSkin, entry.sourceSlot, entry.sourceAttachment);
                }
            }
        }

        internal void UpsertSavedExternalAttachment(
            string slotName,
            SpineAssetDef sourceAssetDef,
            string sourceSkin,
            string sourceSlot,
            string sourceAttachment)
        {
            RemoveSavedExternalAttachment(slotName);
            activeExternalAttachments ??= [];
            activeExternalAttachments.Add(new SavedExternalAttachment
            {
                slot = slotName,
                asset = sourceAssetDef,
                sourceSkin = sourceSkin,
                sourceSlot = sourceSlot,
                sourceAttachment = sourceAttachment
            });
        }

        internal void RemoveSavedExternalAttachment(string slotName)
        {
            if (activeExternalAttachments == null) return;

            for (int index = activeExternalAttachments.Count - 1; index >= 0; index--)
            {
                SavedExternalAttachment entry = activeExternalAttachments[index];
                if (entry == null || entry.slot == slotName)
                {
                    activeExternalAttachments.RemoveAt(index);
                }
            }
        }
    }
}
