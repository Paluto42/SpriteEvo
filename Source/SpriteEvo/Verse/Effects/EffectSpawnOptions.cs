using RimWorld;
using UnityEngine;
using Verse;

namespace SpriteEvo
{
    // 地图 Spine 特效生成参数结构体，用于替代多位置参数并支持覆写循环、变体与骨骼跟随。
    public struct EffectSpawnOptions
    {
        readonly bool initialized;

        // 三个负零仍是数值零，旧调用方可照常读字段；显式写入 Vector3.zero 会改为正零。
        public EffectSpawnOptions()
        {
            initialized = true;
            WorldPosition = new Vector3(-0f, -0f, -0f);
        }

        internal readonly bool HasWorldPosition
        {
            get
            {
                if (WorldPosition != Vector3.zero) return true;
                // default 和旧程序集的零初始化不调用构造函数，仍按未指定位置处理。
                return initialized && !(float.IsNegative(WorldPosition.x) && float.IsNegative(WorldPosition.y) && float.IsNegative(WorldPosition.z));
            }
        }

        // 初始世界坐标（当指定 AttachTarget 时若未手动设置，将自动解析目标位置）。
        public Vector3 WorldPosition;

        // 初始绕 Y 轴旋转角度（度）。
        public float Rotation;

        // 缩放倍率，小于等于 0 时按 1 处理。
        public float Scale;

        // 实例染色；留空（null）时回退为白色。
        public Color? Color;

        // 覆盖初始播放动画名；为空时沿用 SpineEffectDef 配置。
        public string Animation;

        // 覆盖是否循环播放；为空时沿用 SpineEffectDef.properties.loop。
        public bool? Loop;

        // 指定变体 ID；为空时由 Def 默认或 VariantWorker 选择。
        public string VariantId;

        // 跟随的宿主实体；为空时不跟随。
        public Thing AttachTarget;

        // 跟随骨骼所在通道名；为空时默认使用主通道。
        public string BoneChannel;

        // 跟随的骨骼名称；AttachTarget 为带骨骼的 Pawn 或 Thing 时生效。
        public string BoneName;

        // 无骨骼挂点时使用的原版 CompAttachPoints 挂点类型（默认 RootNone 表示跟随实体 DrawPos）。
        public AttachPointType AttachPoint;

        // 相对跟随目标或骨骼的偏移量。
        public Vector3 AttachOffset;

        // 是否跟随目标水平镜像；为空时继承 SpineEffectDef.followTargetFlip。
        public bool? FollowFlip;

        // 是否跟随目标旋转；为空时继承 SpineEffectDef.followTargetRotation。
        public bool? FollowRotation;

        // 初始显式水平镜像标志。
        public bool FlipX;

        // 创建带默认缩放与颜色的定点特效生成参数。
        public static EffectSpawnOptions At(Vector3 worldPosition)
        {
            return new EffectSpawnOptions
            {
                WorldPosition = worldPosition == Vector3.zero ? Vector3.zero : worldPosition,
                Scale = 1f,
                Color = UnityEngine.Color.white
            };
        }

        // 创建绑定到指定实体的特效生成参数。
        public static EffectSpawnOptions AttachedTo(Thing target, Vector3 offset)
        {
            return new EffectSpawnOptions
            {
                AttachTarget = target,
                AttachOffset = offset,
                Scale = 1f,
                Color = UnityEngine.Color.white
            };
        }
    }
}
