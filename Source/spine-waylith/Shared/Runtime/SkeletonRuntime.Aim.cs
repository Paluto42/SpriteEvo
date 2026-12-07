using SpriteEvo.Runtime;
using System;
using UnityEngine;

#if SPINE42
using Spine;
namespace Spine42.Waylith.Runtime;
#else
namespace Spine38.Waylith.Runtime;
#endif

internal partial class SkeletonRuntime : ISkeletonAimInstance, ISkeletonAimPose
{
    const float AnchorMinAlpha = 0.001f;
    SkeletonAimSolver aimSolver;
    SkeletonAimTargets aimTargets;
    SkeletonFacing aimFacing;
    SkeletonFacing? aimSlotFacing;
    Matrix4x4 aimMatrix;
    Matrix4x4 aimInverse;
    int aimVersion;
    bool aimInputDirty;

    void ISkeletonAimInstance.SetAimBindings(SkeletonAimBindings bindings)
    {
        if (bindings != null) aimSolver = new(bindings, this);
    }

    void ISkeletonAimInstance.SetAimInput(SkeletonFacing facing, SkeletonFacing? slotFacing, SkeletonAimTargets targets, in Matrix4x4 matrix)
    {
        if (aimSolver == null || applyPoseDepth != 0 || disposed) return;
        if (targets?.Count == 0) targets = null;
        int version = targets?.Version ?? 0;
        bool inputChanged = !ReferenceEquals(aimTargets, targets) || aimVersion != version ||
            (targets != null && (!aimMatrix.Equals(matrix) || facing != aimFacing || slotFacing != aimSlotFacing));
        aimFacing = facing;
        aimSlotFacing = slotFacing;
        if (!inputChanged) return;

        aimInputDirty = true;
        aimTargets = targets;
        aimVersion = version;
        aimMatrix = matrix;
        if (targets != null) aimInverse = matrix.inverse;
    }

    bool ISkeletonAimInstance.TryGetAnchor(string id, out Vector2 position, out Vector2 direction)
    {
        position = default;
        direction = default;
        if (aimSolver == null || !EnsurePose(false)) return false;
        return aimSolver.TryRead(this, id, aimFacing, aimSlotFacing, out position, out direction);
    }

    void ApplyAimTargets()
    {
        if (aimTargets == null || aimSolver == null || disposed) return;
        float determinant = (aimMatrix.m00 * aimMatrix.m22) - (aimMatrix.m02 * aimMatrix.m20);
        if (!float.IsFinite(determinant) || determinant == 0f) return;
        aimSolver.Apply(this, aimFacing, aimSlotFacing, aimTargets, in aimInverse);
    }

    int ISkeletonAimPose.GetParentBone(int bone)
    {
        return skeleton.Bones.Items[bone].Parent?.Data.Index ?? -1;
    }

    bool ISkeletonAimPose.AnchorReadsSubtree(in ResolvedAnchor anchor, SkeletonFacing? slotFacing, int root)
    {
        if (anchor.Bone >= 0) return SkeletonAimSolver.IsUnder(this, anchor.Bone, root);
        return SlotReadsSubtree(anchor.Slot, anchor.Binding.Attachment, slotFacing, root) ||
            SlotReadsSubtree(anchor.TipSlot, anchor.Binding.TipAttachment, slotFacing, root);
    }

    bool SlotReadsSubtree(int index, string name, SkeletonFacing? facing, int root)
    {
        if (!TryGetAnchorSlot(index, name, facing, out Slot slot)) return false;
        if (SkeletonAimSolver.IsUnder(this, slot.Bone.Data.Index, root)) return true;
        if (slot.Attachment is not MeshAttachment mesh || mesh.Bones == null) return false;

        int[] bones = mesh.Bones;
        for (int i = 0; i < bones.Length;)
        {
            int end = i + 1 + bones[i];
            for (i++; i < end; i++)
            {
                if (SkeletonAimSolver.IsUnder(this, bones[i], root)) return true;
            }
        }
        return false;
    }

    bool TryGetAnchorSlot(int index, string name, SkeletonFacing? facing, out Slot slot)
    {
        slot = null;
        if (string.IsNullOrEmpty(name) || !IsSlotAttachmentVisible(index, AnchorMinAlpha) ||
            !builder.IsSlotVisible(index, facing.HasValue ? (int)facing.Value : null)) return false;

        Slot active = skeleton.Slots.Items[index];
        if (!ReferenceEquals(active.Attachment, skeleton.GetAttachment(index, name))) return false;
        float alpha = (active.A * skeleton.A) * (builder.GetSlotTint(index).a / 255f);
        if (active.Attachment is MeshAttachment mesh) alpha *= mesh.A;
        if (active.Attachment is RegionAttachment region) alpha *= region.A;
        if (!(alpha > AnchorMinAlpha)) return false;
        slot = active;
        return true;
    }

    bool ISkeletonAimPose.TryReadAnchor(in ResolvedAnchor anchor, SkeletonFacing? slotFacing, out Vector2 position, out Vector2 direction)
    {
        position = default;
        direction = default;
        AnchorBinding binding = anchor.Binding;
        if (anchor.Bone >= 0)
        {
            Bone bone = skeleton.Bones.Items[anchor.Bone];
            if (!bone.Active) return false;
            position = new(bone.WorldX + (bone.A * binding.Offset.x) + (bone.B * binding.Offset.y),
                bone.WorldY + (bone.C * binding.Offset.x) + (bone.D * binding.Offset.y));
            direction = new((bone.A * binding.Direction.x) + (bone.B * binding.Direction.y),
                (bone.C * binding.Direction.x) + (bone.D * binding.Direction.y));
        }
        else
        {
            if (!TryGetAnchorSlot(anchor.Slot, binding.Attachment, slotFacing, out Slot slot)) return false;
            if (binding.FrontVertex is int front && binding.BackVertex is int back)
            {
                if (!TryReadSlotEdge(anchor.Slot, front, back, out SkeletonSlotEdge edge)) return false;
                position = edge.FrontPoint;
                direction = edge.Direction;
                if (TryGetAnchorSlot(anchor.TipSlot, binding.TipAttachment, slotFacing, out _) &&
                    TryReadSlotFrontPoint(anchor.TipSlot, direction, edge.EdgeLength * 0.0001f, out Vector2 tip, out float projection) &&
                    projection > edge.FrontProjection)
                {
                    position = tip;
                }
            }
            else
            {
                if (slot.Attachment is not PointAttachment point) return false;
                point.ComputeWorldPosition(slot.Bone, out float x, out float y);
                position = new(x, y);
                float radians = point.ComputeWorldRotation(slot.Bone) * (MathF.PI / 180f);
                (float sin, float cos) = MathF.SinCos(radians);
                direction = new(cos, sin);
            }
        }

        float length = direction.magnitude;
        if (!SkeletonAimSolver.IsFinite(position) || !float.IsFinite(length) || length <= 0.000001f) return false;
        direction /= length;
        return true;
    }

    bool ISkeletonAimPose.ApplyAim(ReadOnlySpan<AimBoneWrite> writes)
    {
        // 写入期间没有回调。先检查所有参数与骨骼，不能让无效的副手或武器写入留下半套姿态。
        foreach (ref readonly AimBoneWrite write in writes)
        {
            if (!TryGetBone(write.Bone, out _) || !float.IsFinite(write.Angle) ||
                (write.Move && !SkeletonAimSolver.IsFinite(write.Position))) return false;
            Bone parent = skeleton.Bones.Items[write.Bone].Parent;
            if (write.Move && parent != null && Math.Abs((parent.A * parent.D) - (parent.B * parent.C)) <= 1e-12f) return false;
        }

        foreach (ref readonly AimBoneWrite write in writes)
        {
            bool applied = write.Move
                ? SetBoneWorldPositionAndRotation(write.Bone, write.Position, write.Angle)
                : SetBoneWorldRotation(write.Bone, write.Angle);
            if (!applied) return false;
        }
        return true;
    }
}
