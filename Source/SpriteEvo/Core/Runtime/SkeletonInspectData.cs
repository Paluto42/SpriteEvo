using UnityEngine;

namespace SpriteEvo.Runtime
{
    public enum SkeletonAttachmentKind : byte
    {
        Unknown = 0,
        Region = 1,
        Mesh = 2,
        Clipping = 3,
        BoundingBox = 4,
        Path = 5,
        Point = 6
    }

    public enum SkeletonConstraintKind : byte
    {
        Ik = 0,
        Transform = 1,
        Path = 2,
        Physics = 3
    }

    public struct SkeletonBoneInfo
    {
        public int Index;
        public string Name;
        public int ParentIndex;
        public bool Active;
        public float Length;
        public Vector2 LocalPosition;
        public float LocalRotation;
        public Vector2 LocalScale;
        public Vector2 LocalShear;
        public Vector2 WorldPosition;
        public float A;
        public float B;
        public float C;
        public float D;
    }

    public struct SkeletonSlotInfo
    {
        public int Index;
        public int DrawOrder;
        public string Name;
        public int BoneIndex;
        public string CurrentAttachment;
        public string SetupAttachment;
        public SkeletonBlendMode BlendMode;
        public Color SlotColor;
        public Color32 TintOverride;
        public bool BoneActive;
        public bool VisibleInFacing;
    }

    public struct SkeletonAttachmentInfo
    {
        public string Name;
        public SkeletonAttachmentKind Kind;
        public bool FromSkin;
        public bool IsActive;
    }

    public struct SkeletonAnimationInfo
    {
        public string Name;
        public float Duration;
        public int TimelineCount;
    }

    public struct SkeletonAnimationEventKey
    {
        public float Time;
        public string Name;
    }

    public struct SkeletonAtlasPageInfo
    {
        public string Name;
        public int Width;
        public int Height;
        public bool PremultipliedAlpha;
    }

    public struct SkeletonConstraintInfo
    {
        public SkeletonConstraintKind Kind;
        public string Name;
        public string TargetName;
        public string Summary;
    }

    public struct SkeletonDataStats
    {
        public string SpineVersion;
        public int BoneCount;
        public int SlotCount;
        public int SkinCount;
        public int AnimationCount;
        public int EventCount;
        public int IkConstraintCount;
        public int TransformConstraintCount;
        public int PathConstraintCount;
        public int PhysicsConstraintCount;
    }
}
