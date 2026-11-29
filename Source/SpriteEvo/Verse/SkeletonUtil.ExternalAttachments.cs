using Verse;

namespace SpriteEvo
{
    public static partial class SkeletonUtil
    {
        /// <summary>从同版本外部 SpineAssetDef 借用附件覆盖实体主通道指定槽位（默认从默认皮肤或首个匹配皮肤查找）。</summary>
        public static bool SetSkeletonExternalAttachment(
            this Thing thing,
            string slotName,
            SpineAssetDef sourceAsset,
            string sourceSlot,
            string sourceAttachment)
        {
            return SetSkeletonExternalAttachment(thing, DefaultChannel, slotName, sourceAsset, null, sourceSlot, sourceAttachment);
        }

        /// <summary>从同版本外部 SpineAssetDef 指定皮肤借用附件覆盖实体主通道指定槽位。</summary>
        public static bool SetSkeletonExternalAttachment(
            this Thing thing,
            string slotName,
            SpineAssetDef sourceAsset,
            string sourceSkin,
            string sourceSlot,
            string sourceAttachment)
        {
            return SetSkeletonExternalAttachment(thing, DefaultChannel, slotName, sourceAsset, sourceSkin, sourceSlot, sourceAttachment);
        }

        /// <summary>从同版本外部 SpineAssetDef 借用附件覆盖实体指定通道的槽位，并自动管理存档与外部资产引用计数。</summary>
        public static bool SetSkeletonExternalAttachment(
            this Thing thing,
            string channel,
            string slotName,
            SpineAssetDef sourceAsset,
            string sourceSkin,
            string sourceSlot,
            string sourceAttachment)
        {
            CompSkeletonBase comp = GetSkeletonCompBase(thing, channel);
            return comp != null && comp.SetExternalAttachment(slotName, sourceAsset, sourceSkin, sourceSlot, sourceAttachment);
        }

        /// <summary>清除实体主通道指定槽位上的外部借用附件并恢复默认附件。</summary>
        public static bool ClearSkeletonExternalAttachment(this Thing thing, string slotName)
        {
            return ClearSkeletonExternalAttachment(thing, DefaultChannel, slotName);
        }

        /// <summary>清除实体指定通道指定槽位上的外部借用附件并恢复默认附件。</summary>
        public static bool ClearSkeletonExternalAttachment(this Thing thing, string channel, string slotName)
        {
            CompSkeletonBase comp = GetSkeletonCompBase(thing, channel);
            return comp != null && comp.ClearExternalAttachment(slotName);
        }
    }
}
