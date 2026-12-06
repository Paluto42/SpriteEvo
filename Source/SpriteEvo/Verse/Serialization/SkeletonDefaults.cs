using Verse;

namespace SpriteEvo.Serialization
{
    public readonly struct SkeletonDefaults
    {
        public SpineSkeletonDef ActiveDef { get; }

        // 宿主初次生成时按筛选规则选出的默认变体 ID。
        public string InitialVariantId { get; }

        // 当前用于计算 Skin 与 Animation 基线的实际变体 ID。
        public string VariantId { get; }

        public string Skin { get; }

        public string Animation { get; }

        public bool Loop { get; }

        public float TimeScale { get; }

        public SkeletonDefaults(SpineSkeletonDef def, Thing parent)
            : this(def, ResolveInitialVariantId(def, parent))
        {
        }

        public SkeletonDefaults(SpineSkeletonDef def, Thing parent, string activeVariantId)
            : this(def, ResolveInitialVariantId(def, parent), activeVariantId)
        {
        }

        SkeletonDefaults(SkeletonDefBase def, string initialVariantId)
            : this(def, initialVariantId, initialVariantId)
        {
        }

        SkeletonDefaults(SkeletonDefBase def, string initialVariantId, string activeVariantId)
        {
            ActiveDef = def as SpineSkeletonDef;
            InitialVariantId = initialVariantId;

            SkeletonProperties props = def?.properties;
            SkeletonModelVariant variant = def?.ResolveVariant(activeVariantId);
            VariantId = variant != null ? variant.id : null;
            Skin = !string.IsNullOrEmpty(variant?.skin) ? variant.skin : props?.skin;
            Animation = !string.IsNullOrEmpty(variant?.idleAnimation) ? variant.idleAnimation : props?.idleAnimation;
            Loop = def != null ? def.ResolveLoop(activeVariantId) : (variant?.loop ?? props?.loop ?? true);
            TimeScale = variant?.timeScale ?? props?.timeScale ?? 1f;
        }

        internal static SkeletonDefaults ForVariant(SkeletonDefBase def, string variantId)
        {
            return new SkeletonDefaults(def, (string)null, variantId);
        }

        static string ResolveInitialVariantId(SpineSkeletonDef def, Thing parent)
        {
            if (def == null || !def.HasVariants || parent == null) return null;

            return def.SelectInitialVariant(parent)?.id;
        }
    }
}
