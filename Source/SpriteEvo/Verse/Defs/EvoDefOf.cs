using RimWorld;
using Verse;

namespace SpriteEvo
{
    // SpriteEvo 内置常用 Def 引用。
    [DefOf]
    public static class EvoDefOf
    {
        public static ThingDef SpriteEvo_MoteSkeleton;
        public static ThingDef SpriteEvo_MoteSkeletonRealtime;

        public static SpineFacingRuleDef SpriteEvo_FacingSlotFSB;
        public static SpineFacingRuleDef SpriteEvo_FacingSlotNESW;
        public static SpineFacingRuleDef SpriteEvo_FacingAnimFSB;
        public static SpineFacingRuleDef SpriteEvo_FacingAnimNESW;

        static EvoDefOf()
        {
            DefOfHelper.EnsureInitializedInCtor(typeof(EvoDefOf));
        }
    }
}
