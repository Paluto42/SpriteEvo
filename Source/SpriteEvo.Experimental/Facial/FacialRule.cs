using RimWorld;
using SpriteEvo.Api;
using System.Collections.Generic;
using Verse;

namespace SpriteEvo.Experimental
{
    // 按角色状态条件竞争目标轨道或叠加皮肤层的面部规则。
    [PublicApi("1.0.0-rc.1", ApiStability.Experimental)]
    public class FacialRule
    {
        public int priority;

        // 小于 0 时沿用宿主 expressionTrack。
        public int track = -1;
        public string animation;
        public bool loop = true;

        // 留空或 int.MinValue 时沿用宿主 skinLayerKey / skinLayerOrder。
        public string skinLayerKey;
        public int skinLayerOrder = int.MinValue;
        public string skin;

        public List<string> jobs;
        public List<string> thoughts;
        public float moodMin;
        public float moodMax = 1f;
        public float painMin;
        public float painMax = 1f;
        public float maxConsciousness = 1f;
        public bool standingOnly;
        public bool draftedOnly;
        public bool mentalStateOnly;
        public bool sleepingOnly;
        public bool downedOnly;
        public bool deadOnly;
        public bool aliveOnly = true;

        public virtual bool NeedsThoughts => thoughts != null && thoughts.Count > 0;

        public virtual bool NeedsConsciousness => maxConsciousness < 0.9999f;

        public virtual bool Matches(Pawn pawn, string currentJobName, bool isStanding, float mood, float pain, float consciousness, List<Thought> activeThoughts)
        {
            if (deadOnly)
            {
                if (!pawn.Dead) return false;
            }
            else if (aliveOnly && pawn.Dead)
            {
                return false;
            }

            if (standingOnly && !isStanding) return false;
            if (draftedOnly && !pawn.Drafted) return false;
            if (mentalStateOnly && !pawn.InMentalState) return false;
            if (sleepingOnly && pawn.Awake()) return false;
            if (downedOnly && !pawn.Downed) return false;
            if (mood < moodMin || mood > moodMax) return false;
            if (pain < painMin || pain > painMax) return false;
            if (NeedsConsciousness && consciousness > maxConsciousness) return false;

            if (jobs != null && jobs.Count > 0 && !ContainsName(jobs, currentJobName))
            {
                return false;
            }

            if (NeedsThoughts && !HasAnyMatchingThought(thoughts, activeThoughts))
            {
                return false;
            }

            return true;
        }

        static bool ContainsName(List<string> list, string value)
        {
            if (string.IsNullOrEmpty(value)) return false;

            for (int index = 0; index < list.Count; index++)
            {
                if (list[index] == value) return true;
            }
            return false;
        }

        static bool HasAnyMatchingThought(List<string> targetDefs, List<Thought> activeThoughts)
        {
            if (activeThoughts == null || activeThoughts.Count == 0) return false;

            for (int thoughtIndex = 0; thoughtIndex < activeThoughts.Count; thoughtIndex++)
            {
                ThoughtDef def = activeThoughts[thoughtIndex]?.def;
                if (def != null && ContainsName(targetDefs, def.defName)) return true;
            }
            return false;
        }

        internal IEnumerable<string> ConfigErrors(string prefix, int index, int blinkTrack, int reactionTrack)
        {
            if (track >= 0 && (track < FacialExpressionBehavior.MinManagedTrack || track > FacialExpressionBehavior.MaxManagedTrack))
            {
                yield return $"{prefix}: rules[{index}].track must be -1 or in [{FacialExpressionBehavior.MinManagedTrack}, {FacialExpressionBehavior.MaxManagedTrack}].";
            }
            if (track >= 0 && (track == blinkTrack || track == reactionTrack))
            {
                yield return $"{prefix}: rules[{index}].track ({track}) conflicts with blinkTrack ({blinkTrack}) or reactionTrack ({reactionTrack}).";
            }
            if (moodMin > moodMax) yield return $"{prefix}: rules[{index}].moodMin must be <= moodMax.";
            if (painMin > painMax) yield return $"{prefix}: rules[{index}].painMin must be <= painMax.";
            if (!float.IsFinite(maxConsciousness) || maxConsciousness < 0f) yield return $"{prefix}: rules[{index}].maxConsciousness must be >= 0.";
            if (string.IsNullOrEmpty(animation) && string.IsNullOrEmpty(skin))
            {
                yield return $"{prefix}: rules[{index}] must specify at least one of animation or skin.";
            }
        }
    }
}
