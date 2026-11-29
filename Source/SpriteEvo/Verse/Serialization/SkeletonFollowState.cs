using UnityEngine;
using Verse;

namespace SpriteEvo
{
    public class SkeletonFollowState : IExposable
    {
        public Thing target;
        public string targetChannel;
        public string boneName;
        public Vector3 offset;
        public bool flip;

        public bool IsEmpty
        {
            get
            {
                return target == null
                    && string.IsNullOrEmpty(targetChannel) && string.IsNullOrEmpty(boneName)
                    && offset == Vector3.zero && !flip;
            }
        }

        public void ExposeData()
        {
            Scribe_References.Look(ref target, "target", false);
            Scribe_Values.Look(ref targetChannel, "channel", null, false);
            Scribe_Values.Look(ref boneName, "bone", null, false);
            Scribe_Values.Look(ref offset, "offset", default, false);
            Scribe_Values.Look(ref flip, "flip", false, false);
        }

        public void Clear()
        {
            target = null;
            targetChannel = null;
            boneName = null;
            offset = Vector3.zero;
            flip = false;
        }
    }
}
