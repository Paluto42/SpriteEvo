using SpriteEvo.Assets;
using System;
using System.Collections.Generic;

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
    readonly struct ExternalAttachmentEntry
    {
        public readonly Attachment Attachment;
        public readonly SkeletonAssetLease Lease;
        public readonly SkeletonDataAsset SourceAsset;
        public readonly string SourceSkin;
        public readonly string SourceSlot;
        public readonly string SourceAttachment;

        public ExternalAttachmentEntry(
            Attachment attachment,
            SkeletonAssetLease lease,
            SkeletonDataAsset sourceAsset,
            string sourceSkin,
            string sourceSlot,
            string sourceAttachment)
        {
            Attachment = attachment;
            Lease = lease;
            SourceAsset = sourceAsset;
            SourceSkin = sourceSkin;
            SourceSlot = sourceSlot;
            SourceAttachment = sourceAttachment;
        }

        public bool MatchesSource(SkeletonDataAsset sourceAsset, string sourceSkin, string sourceSlot, string sourceAttachment)
        {
            return ReferenceEquals(SourceAsset, sourceAsset) &&
                SourceSkin == sourceSkin &&
                SourceSlot == sourceSlot &&
                SourceAttachment == sourceAttachment;
        }
    }

    Dictionary<Slot, ExternalAttachmentEntry> externalAttachmentOverrides;

    public bool SetExternalAttachment(
        string slotName,
        SkeletonDataAsset sourceAsset,
        string sourceSkin,
        string sourceSlot,
        string sourceAttachment)
    {
        if (disposed ||
            string.IsNullOrEmpty(slotName) ||
            sourceAsset == null ||
            sourceAsset.IsDisposed ||
            string.IsNullOrEmpty(sourceSlot) ||
            string.IsNullOrEmpty(sourceAttachment))
        {
            return false;
        }

        // 仅允许同版本后端资产互借（Spine38 与 Spine42 各自匹配对应 SkeletonRuntimeAsset）。
        if (sourceAsset.BackendAsset is not SkeletonRuntimeAsset sourceRuntimeAsset || sourceRuntimeAsset.SkeletonData == null)
        {
            return false;
        }

        Slot targetSlot = skeleton.FindSlot(slotName);
        if (targetSlot == null) return false;

        // 来源未变时复用已克隆附件和资产引用，避免外层颜色/皮肤同步重复克隆带权重网格。
        if (externalAttachmentOverrides != null &&
            externalAttachmentOverrides.TryGetValue(targetSlot, out ExternalAttachmentEntry existing) &&
            existing.MatchesSource(sourceAsset, sourceSkin, sourceSlot, sourceAttachment))
        {
            attachmentOverrides?.Remove(targetSlot);
            if (!ReferenceEquals(targetSlot.Attachment, existing.Attachment))
            {
                targetSlot.Deform.Clear();
                targetSlot.Attachment = existing.Attachment;
                geometryDirty = true;
            }
            return true;
        }

        Attachment cloned = CloneCompatibleExternalAttachment(
            sourceRuntimeAsset.SkeletonData,
            sourceSkin,
            sourceSlot,
            sourceAttachment);
        if (cloned == null) return false;

        SkeletonAssetLease lease = new(sourceAsset);
        externalAttachmentOverrides ??= [];
        if (externalAttachmentOverrides.TryGetValue(targetSlot, out ExternalAttachmentEntry previous))
        {
            previous.Lease.Dispose();
        }
        externalAttachmentOverrides[targetSlot] = new ExternalAttachmentEntry(
            cloned,
            lease,
            sourceAsset,
            sourceSkin,
            sourceSlot,
            sourceAttachment);
        attachmentOverrides?.Remove(targetSlot);
        if (!ReferenceEquals(targetSlot.Attachment, cloned))
        {
            targetSlot.Deform.Clear();
            targetSlot.Attachment = cloned;
        }
        geometryDirty = true;
        return true;
    }

    public bool ClearExternalAttachment(string slotName)
    {
        if (disposed || string.IsNullOrEmpty(slotName)) return false;

        Slot slot = skeleton.FindSlot(slotName);
        if (slot == null) return false;

        if (!ReleaseExternalAttachmentForSlot(slot)) return true;

        Attachment defaultAttachment = string.IsNullOrEmpty(slot.Data.AttachmentName)
            ? null
            : skeleton.GetAttachment(slot.Data.Index, slot.Data.AttachmentName);
        slot.Deform.Clear();
        slot.Attachment = defaultAttachment;
        posePending = true;
        geometryDirty = true;
        return true;
    }

    bool ReleaseExternalAttachmentForSlot(Slot slot)
    {
        if (externalAttachmentOverrides == null || !externalAttachmentOverrides.Remove(slot, out ExternalAttachmentEntry old))
        {
            return false;
        }

        old.Lease.Dispose();
        return true;
    }

    internal void ClearAllExternalAttachments()
    {
        if (externalAttachmentOverrides == null || externalAttachmentOverrides.Count == 0) return;

        foreach (KeyValuePair<Slot, ExternalAttachmentEntry> pair in externalAttachmentOverrides)
        {
            pair.Value.Lease.Dispose();
        }
        externalAttachmentOverrides.Clear();
    }

    Attachment CloneCompatibleExternalAttachment(
        SkeletonData sourceData,
        string sourceSkinName,
        string sourceSlotName,
        string sourceAttachmentName)
    {
        SlotData sourceSlotData = sourceData.FindSlot(sourceSlotName);
        if (sourceSlotData == null) return null;

        Attachment sourceRaw = FindSourceAttachment(sourceData, sourceSkinName, sourceSlotData.Index, sourceAttachmentName);
        if (sourceRaw == null) return null;

        if (sourceRaw is RegionAttachment sourceRegion)
        {
            return CloneRegionAttachment(sourceRegion);
        }

        if (sourceRaw is MeshAttachment sourceMesh)
        {
            return CloneMeshAttachment(sourceMesh, sourceData);
        }

        return null;
    }

    static Attachment CloneRegionAttachment(RegionAttachment sourceRegion)
    {
#if SPINE42
        if (!HasRenderableRegionOrSequence(sourceRegion)) return null;

        RegionAttachment cloned = (RegionAttachment)sourceRegion.Copy();
        EnsureClonedSequenceRegion(cloned);
        return cloned.Region != null ? cloned : null;
#else
        if (sourceRegion.RendererObject == null) return null;

        return sourceRegion.Copy();
#endif
    }

    Attachment CloneMeshAttachment(MeshAttachment sourceMesh, SkeletonData sourceData)
    {
#if SPINE42
        if (!HasRenderableRegionOrSequence(sourceMesh)) return null;
#else
        if (sourceMesh.RendererObject == null) return null;
#endif
        if (sourceMesh.WorldVerticesLength < 0 ||
            (sourceMesh.WorldVerticesLength & 1) != 0 ||
            sourceMesh.Vertices == null ||
            sourceMesh.RegionUVs == null ||
            sourceMesh.Triangles == null)
        {
            return null;
        }

        int[] remappedBones = null;
        int[] sourceBones = sourceMesh.Bones;
        if (sourceBones != null)
        {
            remappedBones = RemapMeshBonesByName(sourceBones, sourceMesh.WorldVerticesLength, sourceMesh.Vertices.Length, sourceData, skeleton.Data);
            if (remappedBones == null) return null;
        }
        else if (sourceMesh.WorldVerticesLength > sourceMesh.Vertices.Length)
        {
            return null;
        }

#if SPINE42
        // Spine 4.2 非链接序列网格在首次绘制前 uvs 为 null，直接调用 Copy() 会抛空引用；需在独立副本上先完成初始化。
        MeshAttachment cloned = sourceMesh.ParentMesh == null && sourceMesh.UVs == null
            ? CloneUnrenderedSequenceMesh(sourceMesh, remappedBones)
            : (MeshAttachment)sourceMesh.Copy();
        if (remappedBones != null && cloned.Bones != remappedBones)
        {
            cloned.Bones = remappedBones;
        }
        // Spine 4.2 NewLinkedMesh 未复制 Sequence，副本上需手动保留并初始化 setup 帧。
        if (sourceMesh.Sequence != null && cloned.Sequence == null)
        {
            cloned.Sequence = new Sequence(sourceMesh.Sequence);
        }
        EnsureClonedSequenceRegion(cloned);
        if (cloned.Region == null || cloned.UVs == null) return null;
        cloned.TimelineAttachment = cloned;
#else
        MeshAttachment cloned = (MeshAttachment)sourceMesh.Copy();
        if (remappedBones != null)
        {
            cloned.Bones = remappedBones;
        }
        cloned.DeformAttachment = cloned;
#endif
        return cloned;
    }

#if SPINE42
    static MeshAttachment CloneUnrenderedSequenceMesh(MeshAttachment sourceMesh, int[] remappedBones)
    {
        MeshAttachment cloned = new(sourceMesh.Name)
        {
            Path = sourceMesh.Path,
            R = sourceMesh.R,
            G = sourceMesh.G,
            B = sourceMesh.B,
            A = sourceMesh.A,
            WorldVerticesLength = sourceMesh.WorldVerticesLength,
            Vertices = (float[])sourceMesh.Vertices.Clone(),
            Bones = remappedBones,
            RegionUVs = (float[])sourceMesh.RegionUVs.Clone(),
            Triangles = (int[])sourceMesh.Triangles.Clone(),
            HullLength = sourceMesh.HullLength,
            Sequence = sourceMesh.Sequence != null ? new Sequence(sourceMesh.Sequence) : null,
            Edges = sourceMesh.Edges != null ? (int[])sourceMesh.Edges.Clone() : null,
            Width = sourceMesh.Width,
            Height = sourceMesh.Height
        };
        if (sourceMesh.Region != null)
        {
            cloned.Region = sourceMesh.Region;
            cloned.UpdateRegion();
        }
        cloned.TimelineAttachment = cloned;
        return cloned;
    }
    static bool HasRenderableRegionOrSequence(IHasTextureRegion attachment)
    {
        if (attachment.Region != null) return true;

        return ResolveSequenceSetupRegion(attachment.Sequence) != null;
    }

    static TextureRegion ResolveSequenceSetupRegion(Sequence sequence)
    {
        if (sequence == null || sequence.Regions == null || sequence.Regions.Length == 0) return null;

        int setupIdx = Math.Clamp(sequence.SetupIndex, 0, sequence.Regions.Length - 1);
        if (sequence.Regions[setupIdx] != null) return sequence.Regions[setupIdx];

        for (int index = 0; index < sequence.Regions.Length; index++)
        {
            if (sequence.Regions[index] != null) return sequence.Regions[index];
        }
        return null;
    }

    static void EnsureClonedSequenceRegion(IHasTextureRegion cloned)
    {
        if (cloned.Region != null || cloned.Sequence == null) return;

        TextureRegion setupRegion = ResolveSequenceSetupRegion(cloned.Sequence);
        if (setupRegion != null)
        {
            cloned.Region = setupRegion;
            cloned.UpdateRegion();
        }
    }
#endif

    static Attachment FindSourceAttachment(SkeletonData sourceData, string sourceSkinName, int slotIndex, string attachmentName)
    {
        if (!string.IsNullOrEmpty(sourceSkinName))
        {
            Skin explicitSkin = sourceData.FindSkin(sourceSkinName);
            return explicitSkin?.GetAttachment(slotIndex, attachmentName);
        }

        if (sourceData.DefaultSkin != null)
        {
            Attachment fromDefault = sourceData.DefaultSkin.GetAttachment(slotIndex, attachmentName);
            if (fromDefault != null) return fromDefault;
        }

        ExposedList<Skin> skins = sourceData.Skins;
        for (int index = 0; index < skins.Count; index++)
        {
            Skin skin = skins.Items[index];
            if (skin == null || ReferenceEquals(skin, sourceData.DefaultSkin)) continue;

            Attachment found = skin.GetAttachment(slotIndex, attachmentName);
            if (found != null) return found;
        }

        return null;
    }

    static int[] RemapMeshBonesByName(
        int[] sourceBones,
        int worldVerticesLength,
        int verticesLength,
        SkeletonData sourceData,
        SkeletonData targetData)
    {
        int expectedVertexGroups = worldVerticesLength / 2;
        int[] remapped = new int[sourceBones.Length];
        ExposedList<BoneData> sourceBoneList = sourceData.Bones;
        int index = 0;
        int vertexGroups = 0;
        long totalInfluences = 0;
        while (index < sourceBones.Length)
        {
            int boneCount = sourceBones[index];
            int remainingAfterCount = sourceBones.Length - index - 1;
            if (boneCount < 0 || boneCount > remainingAfterCount) return null;

            remapped[index++] = boneCount;
            vertexGroups++;
            totalInfluences += boneCount;
            for (int boneOffset = 0; boneOffset < boneCount; boneOffset++)
            {
                int srcBoneIndex = sourceBones[index];
                if ((uint)srcBoneIndex >= (uint)sourceBoneList.Count) return null;

                BoneData targetBone = targetData.FindBone(sourceBoneList.Items[srcBoneIndex].Name);
                if (targetBone == null) return null;

                remapped[index++] = targetBone.Index;
            }
        }

        if (vertexGroups != expectedVertexGroups || totalInfluences * 3L > verticesLength) return null;

        return remapped;
    }
}
