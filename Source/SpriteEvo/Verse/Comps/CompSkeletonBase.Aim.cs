using SpriteEvo.Runtime;
using UnityEngine;
using Verse;

namespace SpriteEvo
{
    public abstract partial class CompSkeletonBase
    {
        SkeletonAimTargets aimTargets;

        internal SkeletonAimTargets AimTargets => aimTargets;

        internal void ClearAimTargetsOnRelease()
        {
            aimTargets = null;
        }

        public bool SetAimTarget(string profileId, Vector3 targetWorld, float weight)
        {
            if (!UnityData.IsInMainThread || IsDestroyed || string.IsNullOrWhiteSpace(profileId) ||
                !float.IsFinite(targetWorld.x) || !float.IsFinite(targetWorld.y) || !float.IsFinite(targetWorld.z) ||
                !float.IsFinite(weight) || weight < 0f || weight > 1f) return false;

            if (weight == 0f)
            {
                aimTargets?.Clear(profileId);
                return true;
            }

            aimTargets ??= new();
            aimTargets.Set(profileId, new SkeletonAimTarget(targetWorld, weight));
            return true;
        }

        public void ClearAimTarget(string profileId)
        {
            if (!UnityData.IsInMainThread || string.IsNullOrEmpty(profileId)) return;
            aimTargets?.Clear(profileId);
        }
    }
}
