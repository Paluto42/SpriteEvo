using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace SpriteEvo
{
    public class CompProperties_SkeletonDirect : CompProperties_SkeletonBase
    {
        public Vector3 drawOffset = Vector3.zero;
        // 留空时继承宿主 ThingDef.altitudeLayer，避免建筑等宿主被迫绘制在 Pawn 层。
        public AltitudeLayer? altitudeLayer;
        public float altitudeOffset;

        // 默认 false，与 Pawn/UI 路径保持一致；仅单面旋转对象需随宿主 Rot4 绕 Y 轴旋转时显式设为 true。
        public bool followParentRotation;

        public CompProperties_SkeletonDirect() : base(typeof(CompSkeletonDirect))
        {
        }

        protected override Type ExpectedCompType => typeof(CompSkeletonDirect);

        public override IEnumerable<string> ConfigErrors(ThingDef parentDef)
        {
            foreach (string error in base.ConfigErrors(parentDef))
            {
                yield return error;
            }

            if (parentDef == null) yield break;

            if (parentDef.race != null)
            {
                yield return $"{parentDef.defName}: {nameof(CompProperties_SkeletonDirect)} is for non-Pawn ThingDefs; use {nameof(CompProperties_SkeletonPawn)} for Pawns.";
            }

            if (!float.IsFinite(drawOffset.x) || !float.IsFinite(drawOffset.y) || !float.IsFinite(drawOffset.z))
            {
                yield return $"{parentDef.defName}: {nameof(CompProperties_SkeletonDirect)} drawOffset must be finite.";
            }

            if (!float.IsFinite(altitudeOffset))
            {
                yield return $"{parentDef.defName}: {nameof(CompProperties_SkeletonDirect)} altitudeOffset must be finite.";
            }

            if (parentDef.category == ThingCategory.Ethereal && parentDef.tickerType != TickerType.Normal)
            {
                yield return $"{parentDef.defName}: ethereal {nameof(CompProperties_SkeletonDirect)} requires tickerType=Normal to keep follow position synced off-screen.";
            }

            if (parentDef.drawerType is DrawerType.MapMeshOnly or DrawerType.None)
            {
                yield return $"{parentDef.defName}: {nameof(CompProperties_SkeletonDirect)} requires DrawerType.RealtimeOnly or DrawerType.MapMeshAndRealtime.";
            }
        }
    }
}
