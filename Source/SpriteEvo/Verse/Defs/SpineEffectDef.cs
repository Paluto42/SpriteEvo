using System.Collections.Generic;
using Verse;

namespace SpriteEvo
{
    public class SpineEffectDef : SkeletonDefBase
    {
        public AltitudeLayer altitudeLayer = AltitudeLayer.MoteOverhead;

        public float altitudeOffset;

        public float fadeInTime;
        public float solidTime = -1f; // < 0 不按固定时长结束，交由播完或行为脚本主动结束。
        public float fadeOutTime;

        public bool destroyOnComplete = true; // 多段循环或 EvoTask 编排时设为 false。
        public bool destroyIfTargetLost = true;

        public bool followTargetFlip = true;
        public bool followTargetRotation;

        public bool realTime;

        public bool ignoreMoteSaturation; // 设为 true 时忽略原版 MoteCounter 250 上限，适用于关键特效。

        public bool antiOverlapFade;

        public float fadeAlphaCutoff = 0.25f;

        public float maxSlotDepthSpan = 0.025f; // 限制在单AltitudeLayer 0.0366 间隔内，防止多槽位穿层。

        public float yFightingOffsetScalar01 = 0.15f;

        public SoundDef soundOnSpawn;

        protected override bool DefaultWriteDepth => false;

        protected override bool DefaultLoop => false;

        public override IEnumerable<string> ConfigErrors()
        {
            foreach (string error in base.ConfigErrors())
            {
                yield return error;
            }

            if (!destroyOnComplete && solidTime < 0f && (behaviors == null || behaviors.Count == 0))
            {
                yield return $"{defName}: destroyOnComplete=false with solidTime<0 and no behaviors will never end; set solidTime or attach a behavior calling RequestFinish.";
            }
            if (destroyOnComplete && solidTime < 0f && ResolveLoop(null) && (behaviors == null || behaviors.Count == 0))
            {
                yield return $"{defName}: loop=true with destroyOnComplete=true and solidTime<0 ends the effect on the first completed loop; set destroyOnComplete=false to keep looping and configure a separate finish condition.";
            }

            if (!float.IsFinite(altitudeOffset))
            {
                yield return $"{defName}: altitudeOffset must be finite.";
            }
            if (!float.IsFinite(fadeInTime) || fadeInTime < 0f)
            {
                yield return $"{defName}: fadeInTime must be finite and non-negative.";
            }
            if (!float.IsFinite(solidTime))
            {
                yield return $"{defName}: solidTime must be finite.";
            }
            if (!float.IsFinite(fadeOutTime) || fadeOutTime < 0f)
            {
                yield return $"{defName}: fadeOutTime must be finite and non-negative.";
            }
            if (!float.IsFinite(fadeAlphaCutoff) || fadeAlphaCutoff <= 0f || fadeAlphaCutoff >= 1f)
            {
                yield return $"{defName}: fadeAlphaCutoff must be in (0, 1).";
            }
            if (!float.IsFinite(maxSlotDepthSpan) || maxSlotDepthSpan < 0f)
            {
                yield return $"{defName}: maxSlotDepthSpan must be finite and non-negative.";
            }
            if (!float.IsFinite(yFightingOffsetScalar01) || yFightingOffsetScalar01 < 0f || yFightingOffsetScalar01 > 1f)
            {
                yield return $"{defName}: yFightingOffsetScalar01 must be in [0, 1].";
            }
        }
    }
}
