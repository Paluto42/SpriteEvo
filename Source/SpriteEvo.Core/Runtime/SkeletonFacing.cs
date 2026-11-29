using System;
using UnityEngine;

namespace SpriteEvo.Runtime
{
    // 数值与 RimWorld Rot4 一致，可直接强转。
    public enum SkeletonFacing : byte
    {
        North = 0,
        East = 1,
        South = 2,
        West = 3
    }

    [Flags]
    public enum SkeletonFacingMask : byte
    {
        None = 0,
        North = 1 << (int)SkeletonFacing.North,
        East = 1 << (int)SkeletonFacing.East,
        South = 1 << (int)SkeletonFacing.South,
        West = 1 << (int)SkeletonFacing.West,
        Side = East | West,
        All = North | East | South | West
    }

    public enum HorizontalFlipMode : byte
    {
        None,
        WestOnly,
        EastOnly,
        // 朝西镜像、朝东恢复，南北保持上一次左右朝向。
        KeepHorizontal
    }

    public enum GraphicFitMode : byte
    {
        Default = 0,
        AutoBounds = 1
    }

    public struct SkeletonBoneMeta
    {
        public int Index;
        public string Name;
        public int ParentIndex;
    }

    public struct SkeletonSlotMeta
    {
        public int Index;
        public string Name;
        public int BoneIndex;
    }

    public readonly record struct SlotTint(string Slot, Color32 Color);

    public delegate byte[] SlotMaskResolver(ReadOnlySpan<SkeletonSlotMeta> slots, ReadOnlySpan<SkeletonBoneMeta> bones);

    public class FacingAnimPrefixes
    {
        public string North { get; }
        public string East { get; }
        public string South { get; }
        public string West { get; }

        public FacingAnimPrefixes(string north, string east, string south, string west)
        {
            North = north;
            East = east;
            South = south;
            West = west;
        }

        public bool HasAny
        {
            get
            {
                return !string.IsNullOrEmpty(North) ||
                    !string.IsNullOrEmpty(East) ||
                    !string.IsNullOrEmpty(South) ||
                    !string.IsNullOrEmpty(West);
            }
        }

        public string GetPrefix(SkeletonFacing facing)
        {
            return facing switch
            {
                SkeletonFacing.North => North,
                SkeletonFacing.East => East,
                SkeletonFacing.South => South,
                SkeletonFacing.West => West,
                _ => null
            };
        }

        public string StripKnownPrefix(string rawName)
        {
            if (string.IsNullOrEmpty(rawName)) return rawName;

            string longestPrefix = null;
            MatchLongestPrefix(rawName, South, ref longestPrefix);
            MatchLongestPrefix(rawName, North, ref longestPrefix);
            MatchLongestPrefix(rawName, East, ref longestPrefix);
            MatchLongestPrefix(rawName, West, ref longestPrefix);

            if (longestPrefix == null || rawName.Length <= longestPrefix.Length) return rawName;

            return rawName.Substring(longestPrefix.Length);
        }

        static void MatchLongestPrefix(string rawName, string candidate, ref string longest)
        {
            if (string.IsNullOrEmpty(candidate) || rawName.Length <= candidate.Length) return;

            if (rawName.StartsWith(candidate, StringComparison.Ordinal) &&
                (longest == null || candidate.Length > longest.Length))
            {
                longest = candidate;
            }
        }
    }

    public class SkeletonFacingRule
    {
        public HorizontalFlipMode DefaultFlipMode { get; }

        public FacingAnimPrefixes AnimPrefixes { get; }
        public SlotMaskResolver MaskResolver { get; }

        public bool UsesSlotFiltering => MaskResolver != null;
        public bool UsesAnimPrefixes => AnimPrefixes != null && AnimPrefixes.HasAny;

        public SkeletonFacingRule(
            HorizontalFlipMode defaultFlipMode,
            FacingAnimPrefixes animPrefixes,
            SlotMaskResolver maskResolver)
        {
            DefaultFlipMode = defaultFlipMode;
            AnimPrefixes = animPrefixes;
            MaskResolver = maskResolver;
        }

        public byte[] ResolveSlotMasks(ReadOnlySpan<SkeletonSlotMeta> slots, ReadOnlySpan<SkeletonBoneMeta> bones)
        {
            if (MaskResolver == null || slots.Length == 0) return null;

            return MaskResolver(slots, bones);
        }
    }
}
