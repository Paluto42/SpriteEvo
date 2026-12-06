using SpriteEvo.Assets;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace SpriteEvo.Runtime
{
    public readonly struct SkeletonInstanceOptions
    {
        public string Skin { get; }
        public string InitialAnimation { get; }
        public bool Loop { get; }
        public float TimeScale { get; }
        public bool UseClipping { get; }
        public bool WorldMotion { get; }
        public Vector2 PhysicsPositionFactor { get; }
        public float PhysicsRotationFactor { get; }
        public SkeletonFacingRule FacingRule { get; }
        public IReadOnlyList<SlotTint> SlotTints { get; }
        public bool StrictValidation { get; }
        public string DebugLabel { get; }

        public SkeletonInstanceOptions(
            string skin,
            string initialAnimation,
            bool loop,
            float timeScale,
            bool useClipping,
            bool worldMotion,
            SkeletonFacingRule facingRule,
            IReadOnlyList<SlotTint> slotTints,
            bool strictValidation,
            string debugLabel)
            : this(
                skin,
                initialAnimation,
                loop,
                timeScale,
                useClipping,
                worldMotion,
                Vector2.one,
                1f,
                facingRule,
                slotTints,
                strictValidation,
                debugLabel)
        {
        }

        public SkeletonInstanceOptions(
            string skin,
            string initialAnimation,
            bool loop,
            float timeScale,
            bool useClipping,
            bool worldMotion,
            Vector2 physicsPositionFactor,
            float physicsRotationFactor,
            SkeletonFacingRule facingRule,
            IReadOnlyList<SlotTint> slotTints,
            bool strictValidation,
            string debugLabel)
        {
            Skin = skin;
            InitialAnimation = initialAnimation;
            Loop = loop;
            TimeScale = timeScale;
            UseClipping = useClipping;
            WorldMotion = worldMotion;
            PhysicsPositionFactor = physicsPositionFactor;
            PhysicsRotationFactor = physicsRotationFactor;
            FacingRule = facingRule;
            SlotTints = slotTints;
            StrictValidation = strictValidation;
            DebugLabel = debugLabel;
        }

        public SkeletonInstanceOptions WithInitialAnimation(bool applyInitialAnimation)
        {
            return WithOptions(applyInitialAnimation, StrictValidation);
        }

        internal SkeletonInstanceOptions WithOptions(bool applyInitialAnimation, bool strictValidation)
        {
            return new SkeletonInstanceOptions(
                Skin,
                applyInitialAnimation ? InitialAnimation : null,
                Loop,
                TimeScale,
                UseClipping,
                WorldMotion,
                PhysicsPositionFactor,
                PhysicsRotationFactor,
                FacingRule,
                SlotTints,
                strictValidation,
                DebugLabel);
        }
    }

    public readonly struct SkeletonMeshRenderOptions
    {
        public Color32? SkeletonColor { get; }
        public float SlotDepth { get; }
        public int? RenderQueue { get; }
        public bool WriteDepth { get; }
        public float DepthAlphaCutoff { get; }
        public HorizontalFlipMode? FlipMode { get; }

        public SkeletonMeshRenderOptions(
            Color32? skeletonColor,
            float slotDepth,
            int? renderQueue,
            bool writeDepth,
            float depthAlphaCutoff,
            HorizontalFlipMode? flipMode)
        {
            SkeletonColor = skeletonColor;
            SlotDepth = slotDepth;
            RenderQueue = renderQueue;
            WriteDepth = writeDepth;
            DepthAlphaCutoff = depthAlphaCutoff;
            FlipMode = flipMode;
        }
    }

    public readonly struct SkeletonGraphicOptions
    {
        public Vector2 Center { get; }
        public float ViewHeight { get; }
        public GraphicFitMode FitMode { get; }
        public float AutoBoundsPadding { get; }
        public Vector2 Scale { get; }

        public SkeletonGraphicOptions(
            Vector2 center,
            float viewHeight,
            GraphicFitMode fitMode,
            float autoBoundsPadding,
            Vector2 scale)
        {
            Center = center;
            ViewHeight = viewHeight;
            FitMode = fitMode;
            AutoBoundsPadding = autoBoundsPadding;
            Scale = scale;
        }
    }

    public class SkeletonModel
    {
        readonly SkeletonAssetSource[] facingAssets;

        public string Id { get; }
        public SkeletonAssetSource PrimaryAsset { get; }
        public IReadOnlyList<SkeletonAssetSource> FacingAssets => facingAssets;
        public Type AnimatorClass { get; }
        public SkeletonFacingRule FacingRule { get; }
        public SkeletonInstanceOptions Instance { get; }
        public SkeletonMeshRenderOptions MeshRender { get; private set; }
        public SkeletonGraphicOptions Graphic { get; }

        public SkeletonModel(
            string id,
            SkeletonAssetSource primaryAsset,
            SkeletonAssetSource[] facingAssets,
            Type animatorClass,
            SkeletonFacingRule facingRule,
            in SkeletonInstanceOptions instance,
            in SkeletonMeshRenderOptions meshRender,
            in SkeletonGraphicOptions graphic)
        {
            Id = id;
            PrimaryAsset = primaryAsset;
            this.facingAssets = facingAssets;
            AnimatorClass = animatorClass;
            FacingRule = facingRule;
            Instance = instance;
            MeshRender = meshRender;
            Graphic = graphic;
        }

        public bool HasMultiFaceAssets
        {
            get
            {
                if (facingAssets == null || facingAssets.Length == 0) return false;

                for (int index = 0; index < facingAssets.Length; index++)
                {
                    if (facingAssets[index] != null) return true;
                }

                return false;
            }
        }

        public SkeletonAssetSource ResolveAsset(SkeletonFacing facing)
        {
            int index = (int)facing;
            if (facingAssets != null && (uint)index < (uint)facingAssets.Length && facingAssets[index] != null)
            {
                return facingAssets[index];
            }

            return PrimaryAsset;
        }

        public HorizontalFlipMode ResolveFlipMode()
        {
            if (MeshRender.FlipMode.HasValue) return MeshRender.FlipMode.Value;

            if (FacingRule != null) return FacingRule.DefaultFlipMode;

            return HorizontalFlipMode.None;
        }

        // 供检视器运行期热调 meshRender 后同步渲染参数，不触发资产重建。
        public void UpdateMeshRender(in SkeletonMeshRenderOptions meshRender)
        {
            MeshRender = meshRender;
        }
    }
}
