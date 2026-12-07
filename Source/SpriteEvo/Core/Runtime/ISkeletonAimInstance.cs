using System;
using System.Collections.Generic;
using UnityEngine;

namespace SpriteEvo.Runtime
{
    internal interface ISkeletonAimInstance
    {
        void SetAimBindings(SkeletonAimBindings bindings);
        void SetAimInput(SkeletonFacing facing, SkeletonFacing? slotFacing, SkeletonAimTargets targets, in Matrix4x4 matrix);
        bool TryGetAnchor(string id, out Vector2 position, out Vector2 direction);
    }

    internal interface ISkeletonAimPose : ISkeletonPoseContext
    {
        int GetParentBone(int bone);
        bool AnchorReadsSubtree(in ResolvedAnchor anchor, SkeletonFacing? slotFacing, int root);
        bool TryReadAnchor(in ResolvedAnchor anchor, SkeletonFacing? slotFacing, out Vector2 position, out Vector2 direction);
        bool ApplyAim(ReadOnlySpan<AimBoneWrite> writes);
    }

    internal readonly record struct ResolvedAnchor(AnchorBinding Binding, int Bone, int Slot, int TipSlot);
    internal readonly record struct AimBoneWrite(int Bone, Vector2 Position, float Angle, bool Move);
    internal readonly record struct SkeletonAimTarget(Vector3 World, float Weight);

    internal sealed class SkeletonAimTargets
    {
        readonly Dictionary<string, SkeletonAimTarget> targets = new();

        internal int Version { get; private set; }
        internal int Count => targets.Count;

        internal bool TryGet(string id, out SkeletonAimTarget target)
        {
            return targets.TryGetValue(id, out target);
        }

        internal void Set(string id, SkeletonAimTarget target)
        {
            if (targets.TryGetValue(id, out SkeletonAimTarget old) && old == target) return;
            targets[id] = target;
            Version++;
        }

        internal void Clear(string id)
        {
            if (targets.Remove(id)) Version++;
        }
    }
}
