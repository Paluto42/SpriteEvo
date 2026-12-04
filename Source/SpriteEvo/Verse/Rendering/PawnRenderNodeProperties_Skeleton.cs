using SpriteEvo.Runtime;
using UnityEngine;
using Verse;

namespace SpriteEvo
{
    public class PawnRenderNodeProperties_Skeleton : PawnRenderNodeProperties
    {
        public Vector3 drawOffset;
        public Vector3 portraitOffset;
        public bool? portraitFlipX;
        public Vector3 bedOffset;
        public Rot4? bedFacing;
        public bool? ignoreBedRotation;
        public float bedAngle;
        public bool? bedFlipX;
        public BedDrawOverrides bedDraw;
        public bool hideInCoveredBed;
        public FacingDrawOverrides facingDraw;
        public HorizontalFlipMode flipMode;
        public bool ignoreBodyRotation;
        public bool hasDrawScaleOverride;
        public bool hasDrawOffsetOverride;
    }
}
