using System;
using System.Collections.Generic;
using Verse;

namespace SpriteEvo
{
    public class CompProperties_SkeletonPawn : CompProperties_SkeletonBase
    {
        public CompProperties_SkeletonPawn() : base(typeof(CompSkeletonPawn))
        {
        }

        protected override Type ExpectedCompType => typeof(CompSkeletonPawn);

        public override IEnumerable<string> ConfigErrors(ThingDef parentDef)
        {
            foreach (string error in base.ConfigErrors(parentDef))
            {
                yield return error;
            }

            if (parentDef != null && parentDef.race == null)
            {
                yield return $"{parentDef.defName}: {nameof(CompProperties_SkeletonPawn)} can only be attached to Pawn ThingDefs; use {nameof(CompProperties_SkeletonDirect)} for non-Pawn Things.";
            }
        }
    }
}
