using System;
using UnityEngine;

namespace SpriteEvo.Runtime
{
    internal readonly record struct AnchorBinding(string Id, SkeletonFacingMask? Facings, string Bone, Vector2 Offset,
        Vector2 Direction, string Slot, string Attachment, int? FrontVertex, int? BackVertex, string TipSlot, string TipAttachment);

    internal readonly record struct AimArmBinding(string Upper, string Forearm, string Hand);

    internal readonly record struct AimProfileBinding(string Id, SkeletonFacingMask? Facings, string Anchor, string RotationBone,
        float MaxDelta, string ChestBone, float MaxLean, float LeanFactor, AimArmBinding? Primary, AimArmBinding? Support);

    internal sealed class SkeletonAimBindings
    {
        readonly AnchorBinding[] anchors;
        readonly AimProfileBinding[] profiles;

        internal SkeletonAimBindings(AnchorBinding[] anchors, AimProfileBinding[] profiles)
        {
            this.anchors = anchors;
            this.profiles = profiles;
        }

        internal ReadOnlySpan<AnchorBinding> Anchors => anchors;
        internal ReadOnlySpan<AimProfileBinding> Profiles => profiles;

        internal bool Matches(SkeletonAimBindings other)
        {
            return other != null && Anchors.SequenceEqual(other.Anchors) && Profiles.SequenceEqual(other.Profiles);
        }

        internal static bool Includes(SkeletonFacingMask? mask, SkeletonFacing facing)
        {
            return !mask.HasValue || ((int)mask.Value & (1 << (int)facing)) != 0;
        }
    }
}
