using SpriteEvo.Assets;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace SpriteEvo.Runtime
{
    public readonly struct OverlaySkinLayer
    {
        public string Key { get; }

        public string Skin { get; }

        public int Order { get; }

        public OverlaySkinLayer(string key, string skin, int order)
        {
            Key = key;
            Skin = skin;
            Order = order;
        }
    }

    /// <summary>单根骨骼在骨架局部二维空间中的位置、旋转、缩放与仿射基向量。</summary>
    public readonly struct SkeletonBoneTransform
    {
        public Vector2 Position { get; }

        /// <summary>骨骼局部 X 轴在骨架二维平面中的逆时针旋转角（度）。</summary>
        public float Rotation { get; }

        /// <summary>骨骼局部 X / Y 轴缩放模长（镜像状态见 <see cref="Mirrored"/>）。</summary>
        public Vector2 Scale { get; }

        public float A { get; }

        public float B { get; }

        public float C { get; }

        public float D { get; }

        /// <summary>骨骼二维仿射矩阵行列式小于零时为 true。</summary>
        public bool Mirrored => (((double)A * D) - ((double)B * C)) < 0.0;

        public SkeletonBoneTransform(Vector2 position, float rotation, Vector2 scale, float a, float b, float c, float d)
        {
            Position = position;
            Rotation = rotation;
            Scale = scale;
            A = a;
            B = b;
            C = c;
            D = d;
        }

        /// <summary>构造从骨骼局部平面到骨架局部 XZ 三维空间的仿射变换矩阵。</summary>
        public Matrix4x4 ToSkeletonMatrix()
        {
            Matrix4x4 matrix = Matrix4x4.identity;
            matrix.m00 = A;
            matrix.m02 = B;
            matrix.m03 = Position.x;
            matrix.m20 = C;
            matrix.m22 = D;
            matrix.m23 = Position.y;
            return matrix;
        }
    }

    /// <summary>单根骨骼换算到地图三维世界空间后的完整姿态（位置、绕 Y 轴角度、缩放、镜像标记与局部到世界矩阵）。</summary>
    public readonly struct SkeletonBoneWorldTransform
    {
        public Vector3 Position { get; }

        /// <summary>骨骼 +X 轴在地图 XZ 平面内对应 <c>Quaternion.AngleAxis(Rotation, Vector3.up)</c> 的绕 Y 轴角度（度）。</summary>
        public float Rotation { get; }

        public Vector2 Scale { get; }

        public bool Mirrored { get; }

        public Matrix4x4 LocalToWorld { get; }

        public SkeletonBoneWorldTransform(Vector3 position, float rotation, Vector2 scale, bool mirrored, in Matrix4x4 localToWorld)
        {
            Position = position;
            Rotation = rotation;
            Scale = scale;
            Mirrored = mirrored;
            LocalToWorld = localToWorld;
        }

        /// <summary>将骨架局部骨骼变换与宿主地图矩阵合成为三维世界骨骼姿态。</summary>
        public static SkeletonBoneWorldTransform FromHostMatrix(in SkeletonBoneTransform boneLocal, in Matrix4x4 hostLocalToWorld)
        {
            Matrix4x4 worldMatrix = hostLocalToWorld * boneLocal.ToSkeletonMatrix();
            Vector3 position = worldMatrix.MultiplyPoint3x4(Vector3.zero);
            Vector3 axisX = worldMatrix.MultiplyVector(Vector3.right);
            Vector3 axisZ = worldMatrix.MultiplyVector(Vector3.forward);
            double scaleX = double.Hypot(axisX.x, axisX.z);
            double scaleY = double.Hypot(axisZ.x, axisZ.z);
            float rotation = scaleX > 0.0 ? (float)(Math.Atan2(-(double)axisX.z, axisX.x) * (180.0 / Math.PI)) : 0f;
            bool mirrored = (((double)axisX.x * axisZ.z) - ((double)axisX.z * axisZ.x)) < 0.0;
            return new SkeletonBoneWorldTransform(position, rotation, new Vector2((float)scaleX, (float)scaleY), mirrored, in worldMatrix);
        }

        internal bool IsFinite =>
            float.IsFinite(Position.x) && float.IsFinite(Position.y) && float.IsFinite(Position.z) &&
            float.IsFinite(Rotation) &&
            float.IsFinite(Scale.x) && float.IsFinite(Scale.y);
    }

    public interface ISkeletonController
    {
        string CurrentSkin { get; }

        string CurrentAnimation { get; }

        bool CurrentLoop { get; }

        float TimeScale { get; }

        Color Color { get; }

        bool FlipX { get; }

        event Action<int, string> AnimationCompleted;

        event Action<int, string> AnimationEvent;

        event Action<SkeletonEventData> AnimationEventData;

        // 动画查询与播放接口对空名称或不存在的动画均直接返回 false，调用方无需预先判空。
        bool SetAnimation(string animationName, bool loop);

        bool SetAnimation(int track, string animationName, bool loop);

        bool SetAnimation(int track, string animationName, bool loop, float mixDuration);

        bool AddAnimation(int track, string animationName, bool loop, float delay);

        bool AddAnimation(int track, string animationName, bool loop, float delay, float mixDuration);

        bool SetEmptyAnimation(int track, float mixDuration);

        bool AddEmptyAnimation(int track, float mixDuration, float delay);

        string GetAnimation(int track);

        bool GetLoop(int track);

        bool HasAnimation(string animationName);

        bool HasSkin(string skinName);

        bool HasSlot(string slotName);

        bool HasAttachment(string slotName, string attachmentName);

        bool TryGetAnimationDuration(string animationName, out float duration);

        /// <summary>查询指定动画中首个同名关键帧事件的时间（秒）。</summary>
        bool TryGetEventTime(string animationName, string eventName, out float time);

        bool SetTrackTimeScale(int track, float timeScale);

        /// <summary>设置指定轨道当前播放条目的轨道时间（秒）。</summary>
        bool SetTrackTime(int track, float trackTime);

        /// <summary>查询指定轨道当前播放条目的轨道时间（秒）。</summary>
        bool TryGetTrackTime(int track, out float trackTime);

        bool SetTrackAlpha(int track, float alpha);

        bool ClearTrack(int track);

        // Spine 4.2 事件回调期间物理尚未最终步进，回调内坐标未必等于本帧最终绘制坐标。
        bool TryGetBoneLocalPosition(string boneName, out Vector2 position);

        /// <summary>查询指定骨骼在骨架局部空间中的完整姿态（位置、旋转、缩放与二维仿射矩阵）。</summary>
        bool TryGetBoneLocalTransform(string boneName, out SkeletonBoneTransform transform);

        /// <summary>注册单帧基础姿态解算完成后的自定义姿态回调（仅作用于当前实例；传入 null 清除）。</summary>
        void SetPoseModifier(Action<ISkeletonPoseContext> modifier);

        /// <summary>标记当前骨骼姿态为脏，强制在下次几何构建或骨骼查询前重新解算基础姿态与后处理回调。</summary>
        void InvalidatePose();

        bool TriggerAction(string actionId) => false;

        bool TriggerAction(in SkeletonAction action) => false;

        bool SetSkin(string skinName);

        bool SetOverlaySkin(string layerKey, string skinName);

        bool SetOverlaySkin(string layerKey, string skinName, int order);

        bool ClearOverlaySkin(string layerKey);

        string GetOverlaySkin(string layerKey);

        void GetOverlaySkinLayers(List<OverlaySkinLayer> results);

        bool SetAttachment(string slotName, string attachmentName);

        /// <summary>从同版本外部骨骼资产借用指定附件（支持 RegionAttachment 与同骨架骨名兼容的 MeshAttachment）覆盖到目标槽位，并自动持有来源资产引用直至清除或释放。</summary>
        bool SetExternalAttachment(string slotName, SkeletonDataAsset sourceAsset, string sourceSkin, string sourceSlot, string sourceAttachment);

        /// <summary>清除目标槽位上的外部借用附件，释放来源资产引用并恢复当前骨骼默认附件。</summary>
        bool ClearExternalAttachment(string slotName);

        bool SetSlotColor(string slotName, Color color);

        bool ClearSlotColor(string slotName);

        bool SetTimeScale(float value);

        bool SetColor(Color color);

        bool SetFlipX(bool flipX);
    }
}
