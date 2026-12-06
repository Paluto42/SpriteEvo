using SpriteEvo.Runtime;
using UnityEngine;

namespace SpriteEvo
{
    public class PawnRenderNodeProperties_Skeleton : PawnRenderProperties
    {
        public Vector3 drawOffset;
        public FacingDrawOverrides facingDraw;
        public HorizontalFlipMode flipMode;
        public bool ignoreBodyRotation;
        public bool hasDrawScaleOverride;
        public bool hasDrawOffsetOverride;

        internal void CopyFromTemplate(PawnRenderProperties template)
        {
            if (template == null) return;

            nodeClass = template.nodeClass ?? typeof(PawnRenderNode_Skeleton);
            workerClass = template.workerClass ?? typeof(PawnRenderNodeWorker_Skeleton);
            subworkerClasses = template.subworkerClasses;
            tagDef = template.tagDef;
            parentTagDef = template.parentTagDef;
            children = template.children;
            texPath = template.texPath;
            texPaths = template.texPaths;
            texPathFemale = template.texPathFemale;
            texPathsFemale = template.texPathsFemale;
            bodyTypeGraphicPaths = template.bodyTypeGraphicPaths;
            texSeed = template.texSeed;
            useGraphic = false;
            skipFlag = template.skipFlag;
            rotDrawMode = template.rotDrawMode;
            pawnType = template.pawnType;
            linkedBodyPartsGroup = template.linkedBodyPartsGroup;
            color = template.color;
            colorRGBPostFactor = template.colorRGBPostFactor;
            useRottenColor = template.useRottenColor;
            useSkinShader = template.useSkinShader;
            shaderTypeDef = template.shaderTypeDef;
            colorType = template.colorType;
            baseLayer = template.baseLayer;
            drawData = template.drawData;
            oppositeFacingLayerWhenFlipped = template.oppositeFacingLayerWhenFlipped;
            overrideMeshSize = template.overrideMeshSize;
            anchorTag = template.anchorTag;
            side = template.side;
            narrowCrownHorizontalOffset = template.narrowCrownHorizontalOffset;
            visibleFacing = template.visibleFacing;
            flipGraphic = template.flipGraphic;
            overlayLayer = template.overlayLayer;
            overlayOverApparel = template.overlayOverApparel;

            skipNodes = template.skipNodes;
            portraitOffset = template.portraitOffset;
            portraitFlipX = template.portraitFlipX;
            bedOffset = template.bedOffset;
            bedFacing = template.bedFacing;
            ignoreBedRotation = template.ignoreBedRotation;
            bedAngle = template.bedAngle;
            bedFlipX = template.bedFlipX;
            bedDraw = template.bedDraw;
            hideInCoveredBed = template.hideInCoveredBed;
        }
    }
}
