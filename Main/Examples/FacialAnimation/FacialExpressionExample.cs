// SpriteEvo 面部表情接入示例（参考源码，不参与 SpriteEvo.slnx 编译）。
// 依赖 SpriteEvo.Experimental.dll 中的 FacialTracks / FacialExpressionBehavior / FacialExpressionUtil。
// 注意：XML <behaviors> 与下方 RegisterGlobalBehavior 二选一，BehaviorRunner 不会对两者自动去重。
//
// 纯 XML 挂载片段（填入 SpineSkeletonDef 的 <behaviors>）：
//   <li Class="SpriteEvo.Experimental.FacialExpressionBehavior">
//     <blinkAnimation>Blink</blinkAnimation>
//     <happyAnimation>happy</happyAnimation>
//     <sadAnimation>sad</sadAnimation>
//     <rules>
//       <li>
//         <priority>100</priority>
//         <track>4</track>
//         <jobs><li>Ingest</li></jobs>
//         <standingOnly>true</standingOnly>
//         <animation>mouth_eat</animation>
//       </li>
//       <li>
//         <priority>200</priority>
//         <draftedOnly>true</draftedOnly>
//         <animation>angry</animation>
//       </li>
//       <li>
//         <priority>300</priority>
//         <skinLayerKey>blush</skinLayerKey>
//         <skinLayerOrder>20</skinLayerOrder>
//         <thoughts><li>Naked</li></thoughts>
//         <skin>face/blush</skin>
//       </li>
//     </rules>
//   </li>

using RimWorld;
using SpriteEvo;
using SpriteEvo.Experimental;
using Verse;

namespace MyMod.FacialExpression
{
    // 示例 A：按自家 Def 精准筛选并挂载自定义表情行为；异步任务由基类 OnAttach 启动。
    [StaticConstructorOnStartup]
    public static class CustomFacialBootstrap
    {
        const string TargetDefName = "MyMod_PawnSkeleton";

        static CustomFacialBootstrap()
        {
            SkeletonUtil.RegisterGlobalBehavior(static context =>
            {
                if (context.Pawn == null || context.Def?.defName != TargetDefName) return null;

                return new CustomFacialExpressionBehavior
                {
                    blinkAnimation = "Blink",
                    happySkin = "face/happy",
                    sadSkin = "face/sad",
                    angrySkin = "face/angry"
                };
            });
        }
    }

    // 示例 B：继承 FacialExpressionBehavior，仅覆写状态判定与眨眼许可条件。
    public class CustomFacialExpressionBehavior : FacialExpressionBehavior
    {
        protected override bool CanBlink(Pawn pawn)
        {
            if (!base.CanBlink(pawn)) return false;

            return !pawn.InMentalState;
        }

        protected override void ResolveDesiredFace(Pawn pawn, out string faceSkin, out string expressionAnim)
        {
            if (pawn.InMentalState && (!string.IsNullOrEmpty(angrySkin) || !string.IsNullOrEmpty(angryAnimation)))
            {
                faceSkin = angrySkin;
                expressionAnim = angryAnimation;
                return;
            }

            base.ResolveDesiredFace(pawn, out faceSkin, out expressionAnim);
        }
    }
}
