using SpriteEvo.Runtime;
using UnityEngine;
using Verse;

namespace SpriteEvo
{
    public class PawnRenderNodeProperties_Skeleton : PawnRenderNodeProperties
    {
        public Vector3 drawOffset;
        public FacingDrawOverrides facingDraw;
        public HorizontalFlipMode flipMode;
        public bool ignoreBodyRotation;
        public bool hasDrawScaleOverride;
        public bool hasDrawOffsetOverride;
    }
}
