using RimWorld;
using SpriteEvo.Api;
using SpriteEvo.Behaviors;
using SpriteEvo.Runtime;
using SpriteEvo.Threading;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace SpriteEvo.Experimental
{
    // 根据心情、疼痛、睡眠、眨眼与条件规则驱动多轨面部表情与叠加皮肤层。
    [PublicApi("0.1.0", ApiStability.Experimental)]
    public class FacialExpressionBehavior : SkeletonBehavior
    {
        readonly struct TrackTarget
        {
            public readonly string Animation;
            public readonly bool Loop;
            public readonly int Priority;

            public TrackTarget(string animation, bool loop, int priority)
            {
                Animation = animation;
                Loop = loop;
                Priority = priority;
            }
        }

        readonly struct SkinTarget
        {
            public readonly string Skin;
            public readonly int Order;
            public readonly int Priority;

            public SkinTarget(string skin, int order, int priority)
            {
                Skin = skin;
                Order = order;
                Priority = priority;
            }
        }
        public int expressionTrack = FacialTracks.Expression;
        public int blinkTrack = FacialTracks.Blink;
        public int reactionTrack = FacialTracks.Reaction;
        public bool expressionUpdatesPortrait = true;

        public string skinLayerKey = FacialExpressionUtil.DefaultSkinLayerKey;
        public int skinLayerOrder = FacialExpressionUtil.DefaultSkinLayerOrder;

        public float moodPollInterval = 0.5f;
        public float thoughtPollInterval = 1.0f;
        public float trackMixDuration = 0.15f;

        public string blinkAnimation;
        public float blinkIntervalMin = 2.5f;
        public float blinkIntervalMax = 5.5f;
        public float blinkMixDuration = 0.05f;
        public float blinkHoldDuration = 0.033f;  // 0 秒单帧姿态眨眼动画的闭眼保持时长。

        public float happyMoodThreshold = 0.75f;
        public float sadMoodThreshold = 0.25f;
        public float angryMoodThreshold = -1f;    // 小于 0 时关闭独立愤怒档位。
        public float painThreshold = 0.5f;

        public string neutralAnimation;
        public string happyAnimation;
        public string sadAnimation;
        public string angryAnimation;
        public string painAnimation;
        public string sleepAnimation;
        public string shockReactionAnimation;

        public string neutralSkin;
        public string happySkin;
        public string sadSkin;
        public string angrySkin;
        public string painSkin;
        public string sleepSkin;

        public List<FacialRule> rules;

        Dictionary<int, TrackTarget> appliedTracks;
        Dictionary<int, TrackTarget> desiredTracks;
        Dictionary<string, SkinTarget> appliedSkinLayers;
        Dictionary<string, SkinTarget> desiredSkinLayers;
        List<int> tmpTrackKeys;
        List<string> tmpSkinKeys;
        List<OverlaySkinLayer> tmpOverlayLayers;
        List<Thought> tmpThoughts;

        bool hasThoughtRules;
        bool hasConsciousnessRules;
        float secondsSinceThoughtRefresh;
        bool reactionPlaying;

        public override void OnAttach(BehaviorContext ctx)
        {
            if (ctx == null || ctx.Controller == null) return;

            // XML 模板实例通过 MemberwiseClone 创建，必须在 OnAttach 分配独立集合避免跨 Pawn 共享。
            appliedTracks = new(2);
            desiredTracks = new(2);
            appliedSkinLayers = new(2);
            desiredSkinLayers = new(2);
            tmpTrackKeys = new(4);
            tmpSkinKeys = new(4);
            tmpOverlayLayers = new(4);
            tmpThoughts = new(16);

            ScanRuleCapabilities();
            secondsSinceThoughtRefresh = thoughtPollInterval;
            reactionPlaying = false;

            if (expressionUpdatesPortrait && ctx.Pawn != null)
            {
                string channel = !string.IsNullOrEmpty(ctx.Channel)
                    ? ctx.Channel
                    : ctx.Def is SpineSkeletonDef skeletonDef
                        ? skeletonDef.ResolveChannel()
                        : SkeletonUtil.DefaultChannel;
                CompSkeletonPawn pawnComp = ctx.Pawn.GetSkeletonComp(channel);
                pawnComp?.SetTrackUpdatesPortrait(expressionTrack, true);
            }

            if (ctx.IsRestoredFromSave)
            {
                SeedRestoredState(ctx.Controller);
            }

            if (float.IsFinite(moodPollInterval) && moodPollInterval > 0f)
            {
                RunMoodLoop(ctx).Forget();
            }
            else
            {
                UpdateMoodVisual(ctx, false);
            }

            if (!string.IsNullOrEmpty(blinkAnimation) &&
                float.IsFinite(blinkIntervalMin) && blinkIntervalMin > 0f &&
                float.IsFinite(blinkIntervalMax))
            {
                RunBlinkLoop(ctx).Forget();
            }
        }

        public override void OnVariantChanged(BehaviorContext ctx, string previousVariantId, string currentVariantId)
        {
            if (ctx == null || ctx.Controller == null) return;

            appliedTracks?.Clear();
            appliedSkinLayers?.Clear();
            UpdateMoodVisual(ctx, true);
        }

        public override bool OnAction(BehaviorContext ctx, in SkeletonAction action)
        {
            if (ctx == null || ctx.Controller == null || string.IsNullOrEmpty(action.Id)) return false;

            if (action.Id == FacialExpressionUtil.ActionBlink)
            {
                if (string.IsNullOrEmpty(blinkAnimation) || !ctx.Controller.HasAnimation(blinkAnimation)) return false;

                PlayBlinkAsync(ctx).Forget();
                return true;
            }

            if (action.Id == FacialExpressionUtil.ActionShock)
            {
                if (string.IsNullOrEmpty(shockReactionAnimation) || !ctx.Controller.HasAnimation(shockReactionAnimation)) return false;

                PlayReactionAsync(ctx, shockReactionAnimation).Forget();
                return true;
            }

            if (action.Id == FacialExpressionUtil.ActionReaction)
            {
                if (string.IsNullOrEmpty(action.Payload) || !ctx.Controller.HasAnimation(action.Payload)) return false;

                PlayReactionAsync(ctx, action.Payload).Forget();
                return true;
            }

            return false;
        }

        protected virtual bool CanBlink(Pawn pawn)
        {
            return pawn != null && !pawn.Dead && pawn.Awake();
        }

        protected virtual void ResolveDesiredFace(Pawn pawn, out string faceSkin, out string expressionAnim)
        {
            if (pawn.Dead || !pawn.Awake())
            {
                faceSkin = sleepSkin;
                expressionAnim = sleepAnimation;
                return;
            }

            float pain = pawn.health?.hediffSet?.PainTotal ?? 0f;
            if (pawn.Downed || (painThreshold > 0f && pain >= painThreshold))
            {
                faceSkin = painSkin;
                expressionAnim = painAnimation;
                return;
            }

            float mood = pawn.needs?.mood != null ? pawn.needs.mood.CurLevelPercentage : 0.5f;
            if (angryMoodThreshold >= 0f && mood <= angryMoodThreshold)
            {
                faceSkin = angrySkin;
                expressionAnim = angryAnimation;
                return;
            }

            if (mood >= happyMoodThreshold)
            {
                faceSkin = happySkin;
                expressionAnim = happyAnimation;
                return;
            }

            if (mood <= sadMoodThreshold)
            {
                faceSkin = sadSkin;
                expressionAnim = sadAnimation;
                return;
            }

            faceSkin = neutralSkin;
            expressionAnim = neutralAnimation;
        }

        void ScanRuleCapabilities()
        {
            hasThoughtRules = false;
            hasConsciousnessRules = false;
            if (rules == null) return;

            for (int index = 0; index < rules.Count; index++)
            {
                FacialRule rule = rules[index];
                if (rule == null) continue;

                if (rule.NeedsThoughts) hasThoughtRules = true;
                if (rule.NeedsConsciousness) hasConsciousnessRules = true;
            }
        }

        void SeedRestoredState(ISkeletonController controller)
        {
            tmpOverlayLayers.Clear();
            controller.GetOverlaySkinLayers(tmpOverlayLayers);

            SeedRestoredTrack(controller, expressionTrack);
            SeedRestoredSkinLayer(skinLayerKey);

            if (rules == null) return;

            for (int index = 0; index < rules.Count; index++)
            {
                FacialRule rule = rules[index];
                if (rule == null) continue;

                if (!string.IsNullOrEmpty(rule.animation))
                {
                    int targetTrack = rule.track >= 0 ? rule.track : expressionTrack;
                    SeedRestoredTrack(controller, targetTrack);
                }

                if (!string.IsNullOrEmpty(rule.skin))
                {
                    string targetLayer = !string.IsNullOrEmpty(rule.skinLayerKey) ? rule.skinLayerKey : skinLayerKey;
                    SeedRestoredSkinLayer(targetLayer);
                }
            }
        }

        void SeedRestoredTrack(ISkeletonController controller, int track)
        {
            if (track < 0 || appliedTracks.ContainsKey(track)) return;

            string activeAnim = controller.GetAnimation(track);
            if (!string.IsNullOrEmpty(activeAnim))
            {
                appliedTracks[track] = new TrackTarget(activeAnim, controller.GetLoop(track), 0);
            }
        }

        void SeedRestoredSkinLayer(string layerKey)
        {
            if (string.IsNullOrEmpty(layerKey) || appliedSkinLayers.ContainsKey(layerKey)) return;

            for (int index = 0; index < tmpOverlayLayers.Count; index++)
            {
                OverlaySkinLayer layer = tmpOverlayLayers[index];
                if (layer.Key == layerKey && !string.IsNullOrEmpty(layer.Skin))
                {
                    appliedSkinLayers[layerKey] = new SkinTarget(layer.Skin, layer.Order, 0);
                    return;
                }
            }
        }

        async EvoTask RunMoodLoop(BehaviorContext ctx)
        {
            while (!DetachToken.IsCancellationRequested)
            {
                UpdateMoodVisual(ctx, false);
                await Delay(moodPollInterval);
                secondsSinceThoughtRefresh += moodPollInterval;
            }
        }

        async EvoTask RunBlinkLoop(BehaviorContext ctx)
        {
            while (!DetachToken.IsCancellationRequested)
            {
                float waitSeconds = blinkIntervalMax > blinkIntervalMin
                    ? Rand.Range(blinkIntervalMin, blinkIntervalMax)
                    : blinkIntervalMin;
                await Delay(waitSeconds);
                if (DetachToken.IsCancellationRequested) break;

                if (reactionPlaying || !CanBlink(ctx.Pawn)) continue;
                if (string.IsNullOrEmpty(blinkAnimation) || !ctx.Controller.HasAnimation(blinkAnimation)) continue;

                await PlayBlinkAsync(ctx);
            }
        }

        async EvoTask PlayBlinkAsync(BehaviorContext ctx)
        {
            ISkeletonController controller = ctx.Controller;
            if (controller == null || string.IsNullOrEmpty(blinkAnimation)) return;

            float mix = Mathf.Max(0f, blinkMixDuration);
            // 0 秒单帧姿态动画不会自然播完，通过显式混合入轨与延迟淡出保证闭眼可见。
            if (controller.TryGetAnimationDuration(blinkAnimation, out float duration) && duration <= 0.0001f)
            {
                float hold = Mathf.Max(0f, blinkHoldDuration);
                controller.SetEmptyAnimation(blinkTrack, 0f);
                controller.AddAnimation(blinkTrack, blinkAnimation, false, mix, mix);
                controller.AddEmptyAnimation(blinkTrack, mix, mix + hold);
                await Delay((mix * 2f) + hold);
                return;
            }

            controller.SetAnimation(blinkTrack, blinkAnimation, false, mix);
            await WaitComplete(blinkTrack, blinkAnimation);
            if (!DetachToken.IsCancellationRequested)
            {
                controller.SetEmptyAnimation(blinkTrack, mix);
            }
        }

        async EvoTask PlayReactionAsync(BehaviorContext ctx, string animationName)
        {
            reactionPlaying = true;
            try
            {
                float mix = Mathf.Max(0f, trackMixDuration);
                ctx.Controller.SetAnimation(reactionTrack, animationName, false, mix);
                await WaitComplete(reactionTrack, animationName);
                if (!DetachToken.IsCancellationRequested)
                {
                    ctx.Controller.SetEmptyAnimation(reactionTrack, mix);
                }
            }
            finally
            {
                reactionPlaying = false;
            }
        }

        void UpdateMoodVisual(BehaviorContext ctx, bool forceThoughtRefresh)
        {
            Pawn pawn = ctx.Pawn;
            ISkeletonController controller = ctx.Controller;
            if (pawn == null || controller == null) return;

            desiredTracks.Clear();
            desiredSkinLayers.Clear();

            ResolveDesiredFace(pawn, out string baseSkin, out string baseAnim);
            ConsiderTrackCandidate(controller, expressionTrack, baseAnim, true, int.MinValue);
            ConsiderSkinCandidate(controller, skinLayerKey, skinLayerOrder, baseSkin, int.MinValue);

            if (rules != null && rules.Count > 0)
            {
                EvaluateRules(pawn, controller, forceThoughtRefresh);
            }

            ApplyDesiredSkins(controller);
            ApplyDesiredTracks(controller);
        }

        void EvaluateRules(Pawn pawn, ISkeletonController controller, bool forceThoughtRefresh)
        {
            string currentJobName = pawn.CurJobDef != null ? pawn.CurJobDef.defName : string.Empty;
            bool isStanding = pawn.Spawned && (pawn.pather == null || !pawn.pather.Moving);
            float mood = pawn.needs?.mood != null ? Mathf.Clamp01(pawn.needs.mood.CurLevelPercentage) : 0.5f;
            float pain = Mathf.Clamp01(pawn.health?.hediffSet?.PainTotal ?? 0f);
            float consciousness = hasConsciousnessRules && pawn.health?.capacities != null
                ? pawn.health.capacities.GetLevel(PawnCapacityDefOf.Consciousness)
                : 1f;

            if (hasThoughtRules && (forceThoughtRefresh || secondsSinceThoughtRefresh >= thoughtPollInterval))
            {
                secondsSinceThoughtRefresh = 0f;
                tmpThoughts.Clear();
                pawn.needs?.mood?.thoughts?.GetAllMoodThoughts(tmpThoughts);
            }

            for (int index = 0; index < rules.Count; index++)
            {
                FacialRule rule = rules[index];
                if (rule == null) continue;
                if (!rule.Matches(pawn, currentJobName, isStanding, mood, pain, consciousness, tmpThoughts)) continue;

                if (!string.IsNullOrEmpty(rule.animation))
                {
                    int targetTrack = rule.track >= 0 ? rule.track : expressionTrack;
                    ConsiderTrackCandidate(controller, targetTrack, rule.animation, rule.loop, rule.priority);
                }

                if (!string.IsNullOrEmpty(rule.skin))
                {
                    string targetLayer = !string.IsNullOrEmpty(rule.skinLayerKey) ? rule.skinLayerKey : skinLayerKey;
                    int targetOrder = rule.skinLayerOrder != int.MinValue ? rule.skinLayerOrder : skinLayerOrder;
                    ConsiderSkinCandidate(controller, targetLayer, targetOrder, rule.skin, rule.priority);
                }
            }
        }

        void ConsiderTrackCandidate(ISkeletonController controller, int track, string animationName, bool loop, int priority)
        {
            if (track < 0 || string.IsNullOrEmpty(animationName)) return;
            if (!controller.HasAnimation(animationName)) return;
            if (desiredTracks.TryGetValue(track, out TrackTarget existing) && priority < existing.Priority) return;

            desiredTracks[track] = new TrackTarget(animationName, loop, priority);
        }

        void ConsiderSkinCandidate(ISkeletonController controller, string layerKey, int order, string skinName, int priority)
        {
            if (string.IsNullOrEmpty(layerKey) || string.IsNullOrEmpty(skinName)) return;
            if (!controller.HasSkin(skinName)) return;
            if (desiredSkinLayers.TryGetValue(layerKey, out SkinTarget existing) && priority < existing.Priority) return;

            desiredSkinLayers[layerKey] = new SkinTarget(skinName, order, priority);
        }

        void ApplyDesiredSkins(ISkeletonController controller)
        {
            tmpSkinKeys.Clear();
            foreach (KeyValuePair<string, SkinTarget> pair in appliedSkinLayers)
            {
                if (!desiredSkinLayers.ContainsKey(pair.Key))
                {
                    tmpSkinKeys.Add(pair.Key);
                }
            }

            for (int index = 0; index < tmpSkinKeys.Count; index++)
            {
                string obsoleteLayer = tmpSkinKeys[index];
                controller.ClearOverlaySkin(obsoleteLayer);
                appliedSkinLayers.Remove(obsoleteLayer);
            }

            foreach (KeyValuePair<string, SkinTarget> desired in desiredSkinLayers)
            {
                string layerKey = desired.Key;
                SkinTarget target = desired.Value;
                if (appliedSkinLayers.TryGetValue(layerKey, out SkinTarget current) &&
                    current.Skin == target.Skin &&
                    current.Order == target.Order)
                {
                    continue;
                }

                if (controller.SetOverlaySkin(layerKey, target.Skin, target.Order))
                {
                    appliedSkinLayers[layerKey] = target;
                }
            }
        }

        void ApplyDesiredTracks(ISkeletonController controller)
        {
            float mix = Mathf.Max(0f, trackMixDuration);

            tmpTrackKeys.Clear();
            foreach (KeyValuePair<int, TrackTarget> pair in appliedTracks)
            {
                if (!desiredTracks.ContainsKey(pair.Key))
                {
                    tmpTrackKeys.Add(pair.Key);
                }
            }

            for (int index = 0; index < tmpTrackKeys.Count; index++)
            {
                int obsoleteTrack = tmpTrackKeys[index];
                controller.SetEmptyAnimation(obsoleteTrack, mix);
                appliedTracks.Remove(obsoleteTrack);
            }

            foreach (KeyValuePair<int, TrackTarget> desired in desiredTracks)
            {
                int track = desired.Key;
                TrackTarget target = desired.Value;
                if (appliedTracks.TryGetValue(track, out TrackTarget current) &&
                    current.Animation == target.Animation &&
                    current.Loop == target.Loop)
                {
                    continue;
                }

                if (controller.SetAnimation(track, target.Animation, target.Loop, mix))
                {
                    appliedTracks[track] = target;
                }
            }
        }

        public override IEnumerable<string> ConfigErrors(SkeletonDefBase parentDef)
        {
            string prefix = parentDef != null ? parentDef.defName : nameof(FacialExpressionBehavior);
            if (expressionTrack < 0) yield return $"{prefix}: expressionTrack must be >= 0.";
            if (blinkTrack < 0) yield return $"{prefix}: blinkTrack must be >= 0.";
            if (reactionTrack < 0) yield return $"{prefix}: reactionTrack must be >= 0.";
            if (!float.IsFinite(moodPollInterval) || moodPollInterval <= 0f) yield return $"{prefix}: moodPollInterval must be > 0.";
            if (!float.IsFinite(thoughtPollInterval) || thoughtPollInterval <= 0f) yield return $"{prefix}: thoughtPollInterval must be > 0.";
            if (!float.IsFinite(trackMixDuration) || trackMixDuration < 0f) yield return $"{prefix}: trackMixDuration must be >= 0.";
            if (!float.IsFinite(blinkIntervalMin) || blinkIntervalMin <= 0f) yield return $"{prefix}: blinkIntervalMin must be > 0.";
            if (!float.IsFinite(blinkIntervalMax) || blinkIntervalMax < blinkIntervalMin) yield return $"{prefix}: blinkIntervalMax must be >= blinkIntervalMin.";
            if (!float.IsFinite(blinkMixDuration) || blinkMixDuration < 0f) yield return $"{prefix}: blinkMixDuration must be >= 0.";
            if (!float.IsFinite(blinkHoldDuration) || blinkHoldDuration < 0f) yield return $"{prefix}: blinkHoldDuration must be >= 0.";

            if (rules == null) yield break;

            for (int index = 0; index < rules.Count; index++)
            {
                FacialRule rule = rules[index];
                if (rule == null) continue;

                foreach (string error in rule.ConfigErrors(prefix, index))
                {
                    yield return error;
                }
            }
        }
    }
}
