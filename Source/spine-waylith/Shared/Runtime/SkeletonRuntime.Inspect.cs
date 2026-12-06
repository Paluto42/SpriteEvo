using SpriteEvo.Runtime;
using System;
using System.Collections.Generic;
using UnityEngine;

#if SPINE42
using Spine;
using Spine42.Waylith.Assets;
namespace Spine42.Waylith.Runtime;
#else
using Spine38.Waylith.Assets;
namespace Spine38.Waylith.Runtime;
#endif

internal partial class SkeletonRuntime
{
    readonly List<Skin.SkinEntry> tmpSkinEntries = [];

    public SkeletonDataStats GetDataStats()
    {
        return disposed ? default : SkeletonRuntimeAsset.BuildDataStats(skeleton.Data);
    }

    public void GetSkins(List<string> results)
    {
        if (results == null) return;

        if (!disposed)
        {
            asset.GetSkins(results);
            return;
        }
        results.Clear();
    }

    public void GetDerivedOverlaySkins(List<string> results)
    {
        if (results == null) return;

        results.Clear();
        if (disposed) return;

        results.AddRange(derivedOverlaySkins);
    }

    public void GetAnimations(List<SkeletonAnimationInfo> results)
    {
        if (results == null) return;

        if (!disposed)
        {
            asset.GetAnimations(results);
            return;
        }
        results.Clear();
    }

    public void GetAnimationEvents(string animationName, List<SkeletonAnimationEventKey> results)
    {
        if (results == null) return;

        if (!disposed)
        {
            asset.GetAnimationEvents(animationName, results);
            return;
        }
        results.Clear();
    }

    public void GetAtlasPages(List<SkeletonAtlasPageInfo> results)
    {
        if (results == null) return;

        if (!disposed)
        {
            asset.GetAtlasPages(results);
            return;
        }
        results.Clear();
    }

    public void GetEvents(List<string> results)
    {
        if (results == null) return;

        if (!disposed)
        {
            asset.GetEvents(results);
            return;
        }
        results.Clear();
    }

    public void GetConstraints(List<SkeletonConstraintInfo> results)
    {
        if (results == null) return;

        results.Clear();
        if (disposed) return;

        ExposedList<IkConstraint> iks = skeleton.IkConstraints;
        for (int index = 0; index < iks.Count; index++)
        {
            IkConstraint c = iks.Items[index];
            results.Add(new SkeletonConstraintInfo
            {
                Kind = SkeletonConstraintKind.Ik,
                Name = c.Data.Name,
                TargetName = c.Data.Target?.Name,
                Summary = $"Mix {c.Mix:0.##} · {(c.BendDirection > 0 ? "CW" : "CCW")}"
            });
        }

        ExposedList<TransformConstraint> transforms = skeleton.TransformConstraints;
        for (int index = 0; index < transforms.Count; index++)
        {
            TransformConstraint c = transforms.Items[index];
#if SPINE42
            string summary = $"T({c.MixX:0.##},{c.MixY:0.##}) R({c.MixRotate:0.##}) S({c.MixScaleX:0.##},{c.MixScaleY:0.##})";
#else
            string summary = $"T({c.TranslateMix:0.##}) R({c.RotateMix:0.##}) S({c.ScaleMix:0.##}) Sh({c.ShearMix:0.##})";
#endif
            results.Add(new SkeletonConstraintInfo
            {
                Kind = SkeletonConstraintKind.Transform,
                Name = c.Data.Name,
                TargetName = c.Data.Target?.Name,
                Summary = summary
            });
        }

        ExposedList<PathConstraint> paths = skeleton.PathConstraints;
        for (int index = 0; index < paths.Count; index++)
        {
            PathConstraint c = paths.Items[index];
            results.Add(new SkeletonConstraintInfo
            {
                Kind = SkeletonConstraintKind.Path,
                Name = c.Data.Name,
                TargetName = c.Data.Target?.Name,
                Summary = $"Pos {c.Position:0.##} · Spc {c.Spacing:0.##}"
            });
        }

#if SPINE42
        ExposedList<PhysicsConstraint> physics = skeleton.PhysicsConstraints;
        for (int index = 0; index < physics.Count; index++)
        {
            PhysicsConstraint c = physics.Items[index];
            results.Add(new SkeletonConstraintInfo
            {
                Kind = SkeletonConstraintKind.Physics,
                Name = c.Data.Name,
                TargetName = c.Bone?.Data?.Name,
                Summary = $"Mix {c.Mix:0.##} · Str {c.Strength:0.##} · Damp {c.Damping:0.##} · Grav {c.Gravity:0.##}"
            });
        }
#endif
    }

    public void GetBones(List<SkeletonBoneInfo> results)
    {
        if (results == null) return;

        results.Clear();
        if (disposed) return;

        ExposedList<Bone> bones = skeleton.Bones;
        for (int index = 0; index < bones.Count; index++)
        {
            Bone bone = bones.Items[index];
            results.Add(new SkeletonBoneInfo
            {
                Index = bone.Data.Index,
                Name = bone.Data.Name,
                ParentIndex = bone.Data.Parent != null ? bone.Data.Parent.Index : -1,
                Active = bone.Active,
                Length = bone.Data.Length,
                LocalPosition = new Vector2(bone.X, bone.Y),
                LocalRotation = bone.Rotation,
                LocalScale = new Vector2(bone.ScaleX, bone.ScaleY),
                LocalShear = new Vector2(bone.ShearX, bone.ShearY),
                WorldPosition = new Vector2(bone.WorldX, bone.WorldY),
                A = bone.A,
                B = bone.B,
                C = bone.C,
                D = bone.D
            });
        }
    }

    public void GetSlots(SkeletonFacing? facing, List<SkeletonSlotInfo> results)
    {
        if (results == null) return;

        results.Clear();
        if (disposed) return;

        int? facingInt = facing.HasValue ? (int)facing.Value : null;
        ExposedList<Slot> order = skeleton.DrawOrder;
        for (int drawIndex = 0; drawIndex < order.Count; drawIndex++)
        {
            Slot slot = order.Items[drawIndex];
            int slotIndex = slot.Data.Index;
            results.Add(new SkeletonSlotInfo
            {
                Index = slotIndex,
                DrawOrder = drawIndex,
                Name = slot.Data.Name,
                BoneIndex = slot.Data.BoneData.Index,
                CurrentAttachment = slot.Attachment?.Name,
                SetupAttachment = slot.Data.AttachmentName,
                BlendMode = (SkeletonBlendMode)slot.Data.BlendMode,
                SlotColor = new Color(slot.R, slot.G, slot.B, slot.A),
                TintOverride = builder.GetSlotTint(slotIndex),
                BoneActive = slot.Bone.Active,
                VisibleInFacing = builder.IsSlotVisible(slotIndex, facingInt)
            });
        }
    }

    public void GetSlotAttachments(string slotName, List<string> results)
    {
        if (results == null) return;

        results.Clear();
        if (disposed || string.IsNullOrEmpty(slotName)) return;

        Slot slot = skeleton.FindSlot(slotName);
        if (slot == null) return;

        int slotIndex = slot.Data.Index;
        Skin activeSkin = skeleton.Skin;
        Skin defaultSkin = skeleton.Data.DefaultSkin;
        tmpSkinEntries.Clear();
        try
        {
            if (activeSkin != null)
            {
                activeSkin.GetAttachments(slotIndex, tmpSkinEntries);
            }
            if (defaultSkin != null && !ReferenceEquals(defaultSkin, activeSkin))
            {
                defaultSkin.GetAttachments(slotIndex, tmpSkinEntries);
            }

            for (int index = 0; index < tmpSkinEntries.Count; index++)
            {
                string entryName = tmpSkinEntries[index].Name;
                if (!string.IsNullOrEmpty(entryName) && !ContainsOrdinal(results, entryName))
                {
                    results.Add(entryName);
                }
            }
        }
        finally
        {
            tmpSkinEntries.Clear();
        }
    }

    public void GetSlotAttachmentInfos(string slotName, List<SkeletonAttachmentInfo> results)
    {
        if (results == null) return;

        results.Clear();
        if (disposed || string.IsNullOrEmpty(slotName)) return;

        Slot slot = skeleton.FindSlot(slotName);
        if (slot == null) return;

        int slotIndex = slot.Data.Index;
        Attachment currentAttachment = slot.Attachment;
        Skin activeSkin = skeleton.Skin;
        Skin defaultSkin = skeleton.Data.DefaultSkin;
        tmpSkinEntries.Clear();
        try
        {
            if (activeSkin != null && !ReferenceEquals(activeSkin, defaultSkin))
            {
                activeSkin.GetAttachments(slotIndex, tmpSkinEntries);
                AppendAttachmentInfos(tmpSkinEntries, true, currentAttachment, results);
                tmpSkinEntries.Clear();
            }
            if (defaultSkin != null)
            {
                defaultSkin.GetAttachments(slotIndex, tmpSkinEntries);
                AppendAttachmentInfos(tmpSkinEntries, false, currentAttachment, results);
            }
        }
        finally
        {
            tmpSkinEntries.Clear();
        }
    }

    static void AppendAttachmentInfos(List<Skin.SkinEntry> source, bool fromSkin, Attachment currentAttachment, List<SkeletonAttachmentInfo> results)
    {
        for (int index = 0; index < source.Count; index++)
        {
            Skin.SkinEntry entry = source[index];
            string entryName = entry.Name;
            if (string.IsNullOrEmpty(entryName) || ContainsAttachmentName(results, entryName)) continue;

            results.Add(new SkeletonAttachmentInfo
            {
                Name = entryName,
                Kind = ClassifyAttachment(entry.Attachment),
                FromSkin = fromSkin,
                IsActive = currentAttachment != null && ReferenceEquals(entry.Attachment, currentAttachment)
            });
        }
    }

    static bool ContainsAttachmentName(List<SkeletonAttachmentInfo> list, string value)
    {
        for (int index = 0; index < list.Count; index++)
        {
            if (list[index].Name == value) return true;
        }
        return false;
    }

    static SkeletonAttachmentKind ClassifyAttachment(Attachment attachment)
    {
        return attachment switch
        {
            RegionAttachment => SkeletonAttachmentKind.Region,
            MeshAttachment => SkeletonAttachmentKind.Mesh,
            ClippingAttachment => SkeletonAttachmentKind.Clipping,
            BoundingBoxAttachment => SkeletonAttachmentKind.BoundingBox,
            PathAttachment => SkeletonAttachmentKind.Path,
            PointAttachment => SkeletonAttachmentKind.Point,
            _ => SkeletonAttachmentKind.Unknown
        };
    }

    public void ResetToSetupPose()
    {
        if (disposed) return;

        attachmentOverrides?.Clear();
        ClearAllExternalAttachments();
        skeleton.SetToSetupPose();
#if SPINE42
        skeleton.UpdateWorldTransform(Skeleton.Physics.Reset);
#else
        skeleton.UpdateWorldTransform();
#endif
        posePending = false;
        geometryDirty = true;
    }

    static bool ContainsOrdinal(List<string> list, string value)
    {
        for (int index = 0; index < list.Count; index++)
        {
            if (list[index] == value) return true;
        }
        return false;
    }
}
