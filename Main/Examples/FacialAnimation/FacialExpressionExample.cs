// ============================================================================
// SpriteEvo 面部表情接入示例（参考源码，不参与 SpriteEvo.slnx 编译）
// ============================================================================
// 说明：
// 1. SpriteEvo.Experimental.dll 在 SpriteEvo.Experimental 命名空间中提供试验性示范实现：
//      - FacialTracks：通用分层轨号默认常量（Body=0, Overlay=1, Expression=2, Blink=3, Mouth=4, Reaction=5）
//      - FacialExpressionBehavior：纯显式挂载（opt-in）的面部表情行为，所有动画名/皮肤名/轨号/阈值均可在 XML 覆写
//      - FacialExpressionUtil：面部叠加皮肤层与反应动作扩展方法
// 2. 纯 XML 模组无需编写 C#，直接在 SpineSkeletonDef 的 <behaviors> 中挂载即可，
//    并可选配 <rules> 按 Job、Thought、征召、精神崩溃、意识、疼痛等条件按优先级叠加到不同轨或皮肤层：
//      <behaviors>
//        <li Class="SpriteEvo.Experimental.FacialExpressionBehavior">
//          <blinkAnimation>Blink</blinkAnimation>
//          <happyAnimation>happy</happyAnimation>
//          <sadAnimation>sad</sadAnimation>
//          <rules>
//            <li>
//              <priority>100</priority>
//              <track>4</track>
//              <jobs><li>Ingest</li></jobs>
//              <standingOnly>true</standingOnly>
//              <animation>mouth_eat</animation>
//            </li>
//            <li>
//              <priority>200</priority>
//              <draftedOnly>true</draftedOnly>
//              <animation>angry</animation>
//            </li>
//            <li>
//              <priority>300</priority>
//              <skinLayerKey>blush</skinLayerKey>
//              <skinLayerOrder>20</skinLayerOrder>
//              <thoughts><li>Naked</li></thoughts>
//              <skin>face/blush</skin>
//            </li>
//          </rules>
//        </li>
//      </behaviors>
// 3. 下方代码演示两种 C# 进阶用法：
//      - 用法 A：通过 RegisterGlobalBehavior 为符合条件的骨架按需全局挂载（SpriteEvo 默认不启用全局注入）
//      - 用法 B：继承 FacialExpressionBehavior，仅覆写 ResolveDesiredFace / CanBlink 接入自定义玩法状态
// ============================================================================

using RimWorld;
using SpriteEvo;
using SpriteEvo.Experimental;
using Verse;

namespace MyMod.FacialExpression
{
    // 示例 A：全局工厂只筛选和创建行为，异步任务在行为的 OnAttach 中启动。
    // 仅对存在对应眨眼动画或表情皮肤的 Pawn 生效，避免干扰其他模组骨架。
    [StaticConstructorOnStartup]
    public static class CustomFacialBootstrap
    {
        static CustomFacialBootstrap()
        {
            SkeletonUtil.RegisterGlobalBehavior(static context =>
            {
                if (context.Pawn == null) return null;

                bool supportsFace = context.Controller.HasAnimation("Blink") ||
                    context.Controller.HasSkin("face/happy") ||
                    context.Controller.HasSkin("face/sad");
                if (!supportsFace) return null;

                return new CustomFacialExpressionBehavior
                {
                    blinkAnimation = "Blink",
                    happySkin = "face/happy",
                    sadSkin = "face/sad"
                };
            });
        }
    }

    /// <summary>
    /// 示例 B：继承内置试验性 FacialExpressionBehavior，仅覆写状态判定与眨眼许可条件。
    /// 轨号复用 FacialTracks，肖像节流、读档恢复、0 秒单帧眨眼与反应淡出均自动复用基类实现。
    /// </summary>
    public class CustomFacialExpressionBehavior : FacialExpressionBehavior
    {
        protected override bool CanBlink(Pawn pawn)
        {
            if (!base.CanBlink(pawn)) return false;

            return !pawn.InMentalState;
        }

        protected override void ResolveDesiredFace(Pawn pawn, out string faceSkin, out string expressionAnim)
        {
            if (pawn.InMentalState)
            {
                faceSkin = angrySkin;
                expressionAnim = angryAnimation;
                return;
            }

            base.ResolveDesiredFace(pawn, out faceSkin, out expressionAnim);
        }
    }
}
