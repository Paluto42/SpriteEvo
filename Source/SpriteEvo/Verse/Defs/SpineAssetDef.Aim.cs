using SpriteEvo.Runtime;
using System.Collections.Generic;
using UnityEngine;

namespace SpriteEvo
{
    public class SpineAnchorSetting
    {
        public string id;
        public SkeletonFacingMask? facings;
        public string bone;
        public Vector2? localOffset;
        public Vector2? localDirection;
        public string slot;
        public string attachment;
        public int? frontVertexIndex;
        public int? backVertexIndex;
        public string tipSlot;
        public string tipAttachment;

        internal AnchorBinding Freeze()
        {
            return new(id, facings, bone, localOffset ?? Vector2.zero, localDirection ?? Vector2.right,
                slot, attachment, frontVertexIndex, backVertexIndex, tipSlot, tipAttachment);
        }
    }

    public class SpineAimArmSetting
    {
        public string upperBone;
        public string forearmBone;
        public string handBone;

        internal bool IsValid => !string.IsNullOrWhiteSpace(upperBone) && !string.IsNullOrWhiteSpace(forearmBone)
            && !string.IsNullOrWhiteSpace(handBone) && upperBone != forearmBone && upperBone != handBone && forearmBone != handBone;

        internal AimArmBinding Freeze()
        {
            return new(upperBone, forearmBone, handBone);
        }
    }

    public class SpineAimProfileSetting
    {
        public string id;
        public string anchor;
        public SkeletonFacingMask? facings;
        public string rotationBone;
        public float maxAimDeltaDegrees = 180f;
        public string chestBone;
        public float maxTorsoLeanDegrees;
        public float torsoLeanFactor;
        public SpineAimArmSetting primaryArm;
        public SpineAimArmSetting supportArm;

        internal AimProfileBinding Freeze()
        {
            return new(id, facings, anchor, rotationBone, maxAimDeltaDegrees, chestBone, maxTorsoLeanDegrees, torsoLeanFactor,
                primaryArm?.Freeze(), supportArm?.Freeze());
        }
    }

    public partial class SpineAssetDef
    {
        // 独立位用于区分省略掩码的默认项与显式 All。
        const SkeletonFacingMask DefaultEntry = (SkeletonFacingMask)16;

        public List<SpineAnchorSetting> anchors = [];
        public List<SpineAimProfileSetting> aimProfiles = [];

        SkeletonAimBindings FreezeAimBindings()
        {
            if ((anchors == null || anchors.Count == 0) && (aimProfiles == null || aimProfiles.Count == 0)) return null;

            List<AnchorBinding> frozenAnchors = [];
            List<AimProfileBinding> frozenProfiles = [];
            if (anchors != null)
            {
                foreach (SpineAnchorSetting anchor in anchors)
                {
                    if (anchor != null) frozenAnchors.Add(anchor.Freeze());
                }
            }
            if (aimProfiles != null)
            {
                foreach (SpineAimProfileSetting profile in aimProfiles)
                {
                    if (profile != null) frozenProfiles.Add(profile.Freeze());
                }
            }
            return frozenAnchors.Count == 0 && frozenProfiles.Count == 0 ? null : new([.. frozenAnchors], [.. frozenProfiles]);
        }

        IEnumerable<string> AimConfigErrors()
        {
            Dictionary<string, SkeletonFacingMask> anchorMasks = new();
            Dictionary<string, SkeletonFacingMask> profileMasks = new();
            if (anchors != null)
            {
                foreach (SpineAnchorSetting item in anchors)
                {
                    if (item == null || !RegisterMask(anchorMasks, item.id, item.facings))
                    {
                        yield return $"{defName}: invalid or overlapping anchor ID/facings: '{item?.id}'.";
                        continue;
                    }

                    bool hasBone = !string.IsNullOrWhiteSpace(item.bone);
                    bool hasSlot = !string.IsNullOrWhiteSpace(item.slot);
                    bool hasAttachment = !string.IsNullOrWhiteSpace(item.attachment);
                    bool hasVertices = item.frontVertexIndex.HasValue || item.backVertexIndex.HasValue;
                    bool hasTip = item.tipSlot != null || item.tipAttachment != null;
                    if (hasBone == hasSlot || hasSlot != hasAttachment ||
                        (!hasBone && (item.localOffset.HasValue || item.localDirection.HasValue)) ||
                        (hasBone && (hasVertices || hasTip)) ||
                        (hasVertices && (item.frontVertexIndex is null or < 0 || item.backVertexIndex is null or < 0 ||
                            item.frontVertexIndex == item.backVertexIndex)) ||
                        (hasTip && (!hasVertices || string.IsNullOrWhiteSpace(item.tipSlot) || string.IsNullOrWhiteSpace(item.tipAttachment))))
                    {
                        yield return $"{defName}: anchor '{item.id}' has incompatible bone, slot, attachment or vertex fields.";
                    }

                    if ((item.localOffset is Vector2 offset && !SkeletonAimSolver.IsFinite(offset)) ||
                        (item.localDirection is Vector2 direction && (!SkeletonAimSolver.IsFinite(direction) ||
                            !float.IsFinite(direction.sqrMagnitude) || direction.sqrMagnitude <= 1e-12f)))
                    {
                        yield return $"{defName}: anchor '{item.id}' needs a finite offset and a nonzero finite direction.";
                    }
                }
            }

            if (aimProfiles == null) yield break;
            foreach (SpineAimProfileSetting item in aimProfiles)
            {
                if (item == null || !RegisterMask(profileMasks, item.id, item.facings))
                {
                    yield return $"{defName}: invalid or overlapping aim profile ID/facings: '{item?.id}'.";
                    continue;
                }

                SkeletonFacingMask active = item.facings ?? SkeletonFacingMask.All;
                if (!item.facings.HasValue)
                {
                    foreach (SpineAimProfileSetting other in aimProfiles)
                    {
                        if (other != null && other.id == item.id && other.facings.HasValue) active &= ~other.facings.Value;
                    }
                }
                if (string.IsNullOrWhiteSpace(item.anchor) || !anchorMasks.TryGetValue(item.anchor, out SkeletonFacingMask covered) ||
                    ((covered & DefaultEntry) == 0 && (active & covered) != active))
                {
                    yield return $"{defName}: aim profile '{item.id}' references an anchor missing on one or more facings.";
                }

                if (string.IsNullOrWhiteSpace(item.rotationBone) ||
                    item.maxAimDeltaDegrees <= 0f || !InRange(item.maxAimDeltaDegrees, 180f) ||
                    !InRange(item.maxTorsoLeanDegrees, 90f) || !InRange(item.torsoLeanFactor, 1f) ||
                    (item.primaryArm != null && !item.primaryArm.IsValid) ||
                    (item.supportArm != null && (item.primaryArm == null || !item.supportArm.IsValid)) ||
                    (item.chestBone != null && (item.primaryArm == null || string.IsNullOrWhiteSpace(item.chestBone))) ||
                    (item.chestBone == null && (item.maxTorsoLeanDegrees != 0f || item.torsoLeanFactor != 0f)))
                {
                    yield return $"{defName}: aim profile '{item.id}' has an invalid rotation bone, arm chain or angle/lean limit.";
                }
            }
        }

        static bool RegisterMask(Dictionary<string, SkeletonFacingMask> masks, string id, SkeletonFacingMask? facings)
        {
            if (string.IsNullOrWhiteSpace(id) || (facings.HasValue &&
                (facings.Value == SkeletonFacingMask.None || (facings.Value & ~SkeletonFacingMask.All) != 0))) return false;

            SkeletonFacingMask mask = facings ?? DefaultEntry;
            masks.TryGetValue(id, out SkeletonFacingMask registered);
            if ((registered & mask) != 0) return false;
            masks[id] = registered | mask;
            return true;
        }

        static bool InRange(float value, float max)
        {
            return float.IsFinite(value) && value >= 0f && value <= max;
        }
    }
}
