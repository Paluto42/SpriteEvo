using SpriteEvo.Runtime;
using System;
using Verse;

namespace SpriteEvo.Behaviors
{
    public enum SkeletonHostKind : byte
    {
        MapPawn,
        // 外部 UI 画布视图（CreateExternal），不随切换场景释放，由调用方显式 Dispose。
        ExternalGraphic,
        MapThing,
        // 内嵌 UI 视图（new SkeletonGraphic），随切换场景自动释放。
        Graphic,
        MapEffect
    }

    public class BehaviorContext
    {
        public ISkeletonController Controller { get; }
        public SkeletonDefBase Def { get; }

        public SkeletonHostKind HostKind { get; }

        public Pawn Pawn { get; }
        public Thing Thing { get; }

        // 宿主骨骼通道标识（角色与直画骨骼组件为其 Channel，特效与 UI 视图为 null）。
        public string Channel { get; }

        public bool IsRestoredFromSave { get; }

        public Rot4 Facing { get; internal set; }

        public string VariantId { get; internal set; }

        Action<bool> finishCallback;

        public void RequestFinish(bool withFadeOut)
        {
            finishCallback?.Invoke(withFadeOut);
        }

        public BehaviorContext(
            ISkeletonController controller,
            SkeletonDefBase def,
            SkeletonHostKind hostKind,
            Pawn pawn,
            Thing thing,
            bool isRestoredFromSave,
            Rot4 facing)
            : this(controller, def, null, hostKind, pawn, thing, null, isRestoredFromSave, facing, null)
        {
        }

        public BehaviorContext(
            ISkeletonController controller,
            SkeletonDefBase def,
            string variantId,
            SkeletonHostKind hostKind,
            Pawn pawn,
            Thing thing,
            bool isRestoredFromSave,
            Rot4 facing)
            : this(controller, def, variantId, hostKind, pawn, thing, null, isRestoredFromSave, facing, null)
        {
        }

        public BehaviorContext(
            ISkeletonController controller,
            SkeletonDefBase def,
            string variantId,
            SkeletonHostKind hostKind,
            Pawn pawn,
            Thing thing,
            string channel,
            bool isRestoredFromSave,
            Rot4 facing)
            : this(controller, def, variantId, hostKind, pawn, thing, channel, isRestoredFromSave, facing, null)
        {
        }

        internal BehaviorContext(
            ISkeletonController controller,
            SkeletonDefBase def,
            string variantId,
            SkeletonHostKind hostKind,
            Pawn pawn,
            Thing thing,
            string channel,
            bool isRestoredFromSave,
            Rot4 facing,
            Action<bool> finishCallback)
        {
            Controller = controller;
            Def = def;
            VariantId = variantId;
            HostKind = hostKind;
            Pawn = pawn;
            Thing = thing ?? pawn;
            Channel = channel ?? (controller is CompSkeletonBase comp ? comp.Channel : null);
            IsRestoredFromSave = isRestoredFromSave;
            Facing = facing;
            this.finishCallback = finishCallback;
        }
    }
}
