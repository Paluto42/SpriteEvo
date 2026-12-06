using System.Collections.Generic;
using Verse;

namespace SpriteEvo.Behaviors
{
    // 基础动画循环播放，并按固定完成次数穿插列表中的动作。
    public class CarouselBehavior : SkeletonBehavior
    {
        public string baseAnimation;
        public List<string> animations;
        // 每完成多少次基础动画后穿插播放一次列表动画。
        public int interval = 2;
        public bool random;
        public int track;

        int baseCompleted;
        int nextInsertIndex;
        bool playingInsert;
        string activeInsert;
        bool active;

        public override IEnumerable<string> ConfigErrors(SkeletonDefBase parentDef)
        {
            if (string.IsNullOrEmpty(baseAnimation))
            {
                yield return $"{parentDef.defName}: CarouselBehavior requires a non-empty baseAnimation.";
            }

            if (interval < 1)
            {
                yield return $"{parentDef.defName}: CarouselBehavior.interval must be at least 1.";
            }

            if (track < 0)
            {
                yield return $"{parentDef.defName}: CarouselBehavior.track cannot be negative.";
            }

            if (animations == null) yield break;

            for (int index = 0; index < animations.Count; index++)
            {
                if (string.IsNullOrEmpty(animations[index]))
                {
                    yield return $"{parentDef.defName}: CarouselBehavior.animations[{index}] cannot be null or empty.";
                }
            }
        }

        public override void OnAttach(BehaviorContext ctx)
        {
            baseCompleted = 0;
            nextInsertIndex = 0;
            playingInsert = false;
            activeInsert = null;
            active = false;

            if (ctx == null || !ctx.Controller.HasAnimation(baseAnimation))
            {
                string defName = ctx != null && ctx.Def != null ? ctx.Def.defName : "<unknown>";
                int hash = ctx != null && ctx.Def != null ? ctx.Def.shortHash : 0;
                Log.ErrorOnce($"[SpriteEvo] Animation not found for carousel baseAnimation '{baseAnimation}' on '{defName}'.", hash ^ 0x241b091);
                return;
            }

            string current = ctx.Controller.GetAnimation(track);
            if (string.IsNullOrEmpty(current))
            {
                ctx.Controller.SetAnimation(track, baseAnimation, true);
            }
            else if (current != baseAnimation && animations != null && animations.Contains(current))
            {
                playingInsert = true;
                activeInsert = current;
            }

            active = true;
        }

        public override void OnAnimationCompleted(BehaviorContext ctx, int completedTrack, string animationName)
        {
            if (!active || ctx == null || completedTrack != track || string.IsNullOrEmpty(animationName)) return;

            if (playingInsert)
            {
                if (animationName == activeInsert)
                {
                    playingInsert = false;
                    activeInsert = null;
                    baseCompleted = 0;
                    if (ctx.Controller.GetAnimation(track) == animationName)
                    {
                        ctx.Controller.SetAnimation(track, baseAnimation, true);
                    }
                    return;
                }

                // 外部打断插播并恢复基础动画时清掉旧插播标志，继续正常计数轮播。
                if (animationName != baseAnimation || ctx.Controller.GetAnimation(track) != baseAnimation) return;

                playingInsert = false;
                activeInsert = null;
            }

            if (animationName != baseAnimation || ctx.Controller.GetAnimation(track) != baseAnimation) return;
            if (animations == null || animations.Count == 0 || interval < 1) return;

            baseCompleted++;
            if (baseCompleted < interval) return;

            baseCompleted = 0;
            string next = SelectNextInsertAnimation(ctx);
            if (string.IsNullOrEmpty(next)) return;
            if (!ctx.Controller.SetAnimation(track, next, false)) return;

            playingInsert = true;
            activeInsert = next;
            ctx.Controller.AddAnimation(track, baseAnimation, true, 0f);
        }

        public override void OnVariantChanged(BehaviorContext ctx, string previousVariantId, string currentVariantId)
        {
            playingInsert = false;
            activeInsert = null;
            baseCompleted = 0;
            active = ctx != null && ctx.Controller.HasAnimation(baseAnimation);
            if (!active) return;

            string current = ctx.Controller.GetAnimation(track);
            if (!string.IsNullOrEmpty(current) && current != baseAnimation && animations != null && animations.Contains(current))
            {
                playingInsert = true;
                activeInsert = current;
            }
        }

        public override void OnDetach(BehaviorContext ctx)
        {
            active = false;
            playingInsert = false;
            activeInsert = null;
            baseCompleted = 0;
        }

        // 选取下一次要穿插播放的动画名；自动跳过骨架中不存在的条目。
        protected virtual string SelectNextInsertAnimation(BehaviorContext ctx)
        {
            if (ctx == null || animations == null || animations.Count == 0) return null;

            int count = animations.Count;
            if (random)
            {
                int start = Rand.Range(0, count);
                for (int offset = 0; offset < count; offset++)
                {
                    string candidate = animations[(start + offset) % count];
                    if (ctx.Controller.HasAnimation(candidate)) return candidate;
                }
                return null;
            }

            for (int attempt = 0; attempt < count; attempt++)
            {
                int index = nextInsertIndex % count;
                nextInsertIndex = (index + 1) % count;
                string candidate = animations[index];
                if (ctx.Controller.HasAnimation(candidate)) return candidate;
            }
            return null;
        }
    }
}
