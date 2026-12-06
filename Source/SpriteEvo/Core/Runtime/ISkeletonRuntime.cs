using SpriteEvo.Assets;
using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace SpriteEvo.Runtime
{
    public enum SkeletonBlendMode : byte
    {
        Normal,
        Additive,
        Multiply,
        Screen
    }

    // 各列表属于当前实例，只在下一次 PrepareGeometry 前有效。
    public struct SkeletonDrawSegment
    {
        public readonly List<Vector2> Positions;
        public readonly List<Vector2> UVs;
        public readonly List<Color32> Colors;
        public readonly List<Color32> DarkColors;
        public readonly List<int> Indices;
        public readonly List<int> SlotOrders;
        public readonly Texture2D Texture;
        public readonly SkeletonBlendMode BlendMode;
        public readonly bool PremultipliedAlpha;
        public readonly bool HasDarkColor;

        public SkeletonDrawSegment(
            List<Vector2> positions,
            List<Vector2> uvs,
            List<Color32> colors,
            List<int> indices,
            List<int> slotOrders,
            Texture2D texture,
            SkeletonBlendMode blendMode,
            bool premultipliedAlpha)
            : this(positions, uvs, colors, null, indices, slotOrders, texture, blendMode, premultipliedAlpha, false)
        {
        }

        public SkeletonDrawSegment(
            List<Vector2> positions,
            List<Vector2> uvs,
            List<Color32> colors,
            List<Color32> darkColors,
            List<int> indices,
            List<int> slotOrders,
            Texture2D texture,
            SkeletonBlendMode blendMode,
            bool premultipliedAlpha,
            bool hasDarkColor)
        {
            Positions = positions;
            UVs = uvs;
            Colors = colors;
            DarkColors = darkColors;
            Indices = indices;
            SlotOrders = slotOrders;
            Texture = texture;
            BlendMode = blendMode;
            PremultipliedAlpha = premultipliedAlpha;
            HasDarkColor = hasDarkColor;
        }
    }

    public interface ISkeletonBackendAsset : IDisposable
    {
        Rect ReferenceBounds { get; }

        ISkeletonInstance CreateInstance(in SkeletonInstanceOptions options);

        SkeletonDataStats GetDataStats();

        bool HasAnimation(string name);

        bool TryGetAnimationDuration(string name, out float duration);

        bool TryGetEventTime(string animationName, string eventName, out float time);

        bool HasSkin(string name);

        bool HasSlot(string name);

        bool HasAttachment(string slotName, string attachmentName);

        void GetAnimations(List<SkeletonAnimationInfo> results);

        void GetAnimationEvents(string animationName, List<SkeletonAnimationEventKey> results);

        void GetAtlasPages(List<SkeletonAtlasPageInfo> results);

        void GetSkins(List<string> results);

        void GetSlots(List<SkeletonSlotMeta> results);

        void GetEvents(List<string> results);
    }

    public interface ISkeletonInstance : ISkeletonController, ISkeletonPhysicsController, IDisposable
    {
        int GeometryVersion { get; }

        int SegmentCount { get; }

        // 清空后按升序写入非空活动轨道号，不含空洞轨道。
        void GetActiveTrackIndices(List<int> trackIndices);

        void ReadTrack(int track, List<TrackEntry> entries);

        // 恢复期间屏蔽完成与事件帧回调。
        bool RestoreTrack(int track, List<TrackEntry> entries)
        {
            return RestoreTrack(track, entries, true);
        }

        bool RestoreTrack(int track, List<TrackEntry> entries, bool resetPhysics);

        // 供宿主传入派生叠加皮肤（如服装映射），位于基础皮肤之上、命名叠加层之下。
        void SetDerivedOverlaySkins(IReadOnlyList<string> skins);

        void NotifyWorldPosition(Vector2 position);

        void NotifyWorldTransform(Vector2 position, float rotationDegrees, Vector2 signedScale);

        void ResetWorldMotion();

        void Advance(float deltaSeconds);

        bool PrepareGeometry(SkeletonFacing? facing);

        bool PrepareGeometry(SkeletonFacing? facing, bool suppressPoseModifier)
        {
            return PrepareGeometry(facing);
        }

        SkeletonDrawSegment GetSegment(int index);

        SkeletonDataStats GetDataStats();

        void GetSkins(List<string> results);

        void GetDerivedOverlaySkins(List<string> results);

        void GetAnimations(List<SkeletonAnimationInfo> results);

        void GetAnimationEvents(string animationName, List<SkeletonAnimationEventKey> results);

        void GetAtlasPages(List<SkeletonAtlasPageInfo> results);

        void GetEvents(List<string> results);

        void GetConstraints(List<SkeletonConstraintInfo> results);

        void GetBones(List<SkeletonBoneInfo> results);

        void GetSlots(SkeletonFacing? facing, List<SkeletonSlotInfo> results);

        void GetSlotAttachments(string slotName, List<string> results);

        void GetSlotAttachmentInfos(string slotName, List<SkeletonAttachmentInfo> results);

        void ResetToSetupPose();
    }

    public interface ISkeletonPreparedAsset : IDisposable
    {
        ISkeletonBackendAsset FinalizeOnMainThread();
    }

    public interface ISpineRuntimeAdapter
    {
        SpineRuntimeVersion Version { get; }

        ISkeletonBackendAsset Load(SkeletonAssetSource source);

        Func<CancellationToken, ISkeletonPreparedAsset> CreatePrepareWork(SkeletonAssetSource source);
    }
}
