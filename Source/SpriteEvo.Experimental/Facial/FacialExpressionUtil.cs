using SpriteEvo.Api;
using SpriteEvo.Runtime;
using Verse;

namespace SpriteEvo.Experimental
{
    // 面部叠加皮肤层与反应动作的 Pawn 快捷扩展。
    [PublicApi("1.0.0-rc.1", ApiStability.Experimental)]
    public static class FacialExpressionUtil
    {
        public const string DefaultSkinLayerKey = "SpriteEvo:face";
        public const int DefaultSkinLayerOrder = 10;

        public const string ActionBlink = "face:blink";
        public const string ActionShock = "face:shock";
        public const string ActionReaction = "face:reaction";

        public static bool SetFacialSkin(this Pawn pawn, string skinName)
        {
            return pawn.SetSkeletonOverlaySkin(DefaultSkinLayerKey, skinName, DefaultSkinLayerOrder);
        }

        public static bool SetFacialSkin(this Pawn pawn, string layerKey, string skinName, int order)
        {
            return pawn.SetSkeletonOverlaySkin(layerKey, skinName, order);
        }

        public static bool ClearFacialSkin(this Pawn pawn)
        {
            return pawn.ClearSkeletonOverlaySkin(DefaultSkinLayerKey);
        }

        public static bool ClearFacialSkin(this Pawn pawn, string layerKey)
        {
            return pawn.ClearSkeletonOverlaySkin(layerKey);
        }

        public static bool TriggerFacialReaction(this Pawn pawn, string reactionActionId)
        {
            return pawn.TriggerSkeletonAction(reactionActionId);
        }

        public static bool TriggerFacialReactionAnimation(this Pawn pawn, string animationName)
        {
            if (string.IsNullOrEmpty(animationName)) return false;

            return pawn.TriggerSkeletonAction(new SkeletonAction(ActionReaction, animationName));
        }
    }
}
