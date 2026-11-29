using SpriteEvo.Assets;

namespace SpriteEvo
{
    public abstract partial class CompSkeletonBase
    {
        /// <summary>从同版本已加载外部骨骼资产借用附件覆盖目标槽位（不随存档持久化，需要持久化的请使用 SpineAssetDef 重载）。</summary>
        public bool SetExternalAttachment(
            string slotName,
            SkeletonDataAsset sourceAsset,
            string sourceSkin,
            string sourceSlot,
            string sourceAttachment)
        {
            if (!state.SetExternalAttachment(slotName, sourceAsset, sourceSkin, sourceSlot, sourceAttachment)) return false;
            OnAppearanceChanged();
            return true;
        }

        /// <summary>从同版本外部 SpineAssetDef 借用附件覆盖目标槽位，并自动参与稀疏存档与变体迁移。</summary>
        public bool SetExternalAttachment(
            string slotName,
            SpineAssetDef sourceAssetDef,
            string sourceSkin,
            string sourceSlot,
            string sourceAttachment)
        {
            if (!state.SetExternalAttachment(slotName, sourceAssetDef, sourceSkin, sourceSlot, sourceAttachment)) return false;
            OnAppearanceChanged();
            return true;
        }

        /// <summary>清除目标槽位上的外部借用附件并恢复当前骨骼默认附件。</summary>
        public bool ClearExternalAttachment(string slotName)
        {
            if (!state.ClearExternalAttachment(slotName)) return false;
            OnAppearanceChanged();
            return true;
        }

        // 供检视器重置活动宿主到 Setup Pose 时同步清理组件持久化附件覆写，防止显示状态与存档状态脱节。
        internal void ResetToSetupPose()
        {
            if (Animator == null || Animator.IsDisposed) return;

            Animator.ResetToSetupPose();
            state.ClearAttachmentOverridesForSetupPose();
            OnAppearanceChanged();
        }
    }
}
