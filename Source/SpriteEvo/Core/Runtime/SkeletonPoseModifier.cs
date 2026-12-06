using UnityEngine;

namespace SpriteEvo.Runtime
{
    /// <summary>单根骨骼在骨架局部二维空间中的当前姿态，供后处理姿态回调读取。</summary>
    public readonly struct SkeletonPoseBone
    {
        public int Index { get; }

        public Vector2 Position { get; }

        /// <summary>骨骼局部 +X 轴在骨架二维平面中的逆时针旋转角（度）。</summary>
        public float Rotation { get; }

        public Vector2 Scale { get; }

        public bool Active { get; }

        public bool Mirrored { get; }

        public SkeletonPoseBone(int index, Vector2 position, float rotation, Vector2 scale, bool active, bool mirrored)
        {
            Index = index;
            Position = position;
            Rotation = rotation;
            Scale = scale;
            Active = active;
            Mirrored = mirrored;
        }
    }

    /// <summary>槽位可见附件沿指定顶点边读取到的局部方向与最前沿点。</summary>
    public readonly struct SkeletonSlotEdge
    {
        public Vector2 Direction { get; }

        public float EdgeLength { get; }

        public Vector2 FrontPoint { get; }

        public float FrontProjection { get; }

        public SkeletonSlotEdge(Vector2 direction, float edgeLength, Vector2 frontPoint, float frontProjection)
        {
            Direction = direction;
            EdgeLength = edgeLength;
            FrontPoint = frontPoint;
            FrontProjection = frontProjection;
        }
    }

    /// <summary>骨骼单帧基础姿态与约束解算完成、几何构建前的后处理回调上下文。</summary>
    public interface ISkeletonPoseContext
    {
        /// <summary>当前底层骨骼实例的唯一标识，供调用方按实例缓存骨骼与槽位索引。</summary>
        int InstanceId { get; }

        /// <summary>按名称查找骨骼索引；未找到时返回 -1。</summary>
        int FindBoneIndex(string boneName);

        /// <summary>按名称查找槽位索引；未找到时返回 -1。</summary>
        int FindSlotIndex(string slotName);

        /// <summary>判断指定槽位当前是否挂有可见附件且槽位透明度大于阈值。</summary>
        bool IsSlotAttachmentVisible(int slotIndex, float minAlpha);

        /// <summary>读取指定索引骨骼当前的骨架局部姿态。</summary>
        bool TryGetBone(int boneIndex, out SkeletonPoseBone bone);

        /// <summary>读取可见附件（Region 或 Mesh）由 <paramref name="backVertexIndex"/> 指向 <paramref name="frontVertexIndex"/> 的方向，以及该方向上最前沿顶点的平均位置。</summary>
        bool TryReadSlotEdge(int slotIndex, int frontVertexIndex, int backVertexIndex, out SkeletonSlotEdge edge);

        /// <summary>沿给定骨架局部方向投影槽位可见附件的全部顶点，返回最前沿顶点的平均位置及最大投影值。</summary>
        bool TryReadSlotFrontPoint(int slotIndex, Vector2 direction, float tolerance, out Vector2 frontPoint, out float frontProjection);

        /// <summary>将指定骨骼的世界旋转调整到目标角度（度），并递归刷新其全部后代骨骼的世界变换，不改写原始动画关键帧本地值。</summary>
        bool SetBoneWorldRotation(int boneIndex, float worldRotationDegrees);

        /// <summary>将指定骨骼的世界位置与世界旋转调整到目标值，并递归刷新其全部后代骨骼的世界变换，不改写原始动画关键帧本地值。</summary>
        bool SetBoneWorldPositionAndRotation(int boneIndex, Vector2 worldPosition, float worldRotationDegrees);
    }
}
