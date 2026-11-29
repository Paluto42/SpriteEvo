#if RIMWORLD_1_7
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using global::RimUnity;
using global::RimUnity.UI;
using SpriteEvo.Runtime;
using SpriteEvo.UI;
using Verse;
using CoreColor32 = UnityEngine.Color32;
using CoreGuiVertex = UnityStubs.Gui.GuiVertex;
using CoreRect = UnityEngine.Rect;
using CoreVector2 = UnityEngine.Vector2;
using CoreTexture2D = UnityEngine.Texture2D;

namespace SpriteEvo.Experimental.RimUnity
{
    public class EvoSkeletonGraphic : MeshGraphic
    {
        static readonly SubmitGraphicSegment<(EvoSkeletonGraphic Graphic, UiMeshWriter Output)> submitSegmentCallback = SubmitSegment;

        readonly SkeletonGraphic view = SkeletonGraphic.CreateExternal();
        readonly List<GuiVertex> vertices = new List<GuiVertex>();
        readonly Material[] materials = new Material[8];
        readonly List<Material>[] darkMaterialPools = new List<Material>[8];
        readonly int[] darkMaterialPoolUsed = new int[8];
        Canvas canvas;
        bool isReleasing;
        bool warnedNonOverlayCanvas;

        [SerializeField] string skeletonDefName = "";
        [SerializeField] string variantId = "";
        [SerializeField] GraphicFitMode fitMode = GraphicFitMode.Default;
        [SerializeField] bool clipToRect = false;
        [SerializeField] float autoBoundsPadding = -1f;
        [SerializeField] Vector2 contentOffset = Vector2.zero;
        [SerializeField] float contentScale = 1f;
        [SerializeField] bool autoAdvance = true;

        public ISkeletonController Controller => view.Controller;

        void Awake()
        {
            view.AutoAdvance = false;
            view.FitMode = fitMode;
            view.ClipToRect = clipToRect;
            view.AutoBoundsPadding = autoBoundsPadding;
            view.ContentOffset = new CoreVector2(contentOffset.x, contentOffset.y);
            view.ContentScale = contentScale;
        }

        void OnEnable()
        {
            canvas = GetComponentInParent<Canvas>(false);
            if (view.HasSkeleton || string.IsNullOrEmpty(skeletonDefName)) return;
            if (!view.TrySetSkeleton(skeletonDefName, null, variantId))
            {
                Log.Warning($"[SpriteEvo] 无法载入画布骨架 {skeletonDefName}，变体 {variantId}。");
            }
        }

        void Update()
        {
            if (autoAdvance) Advance(Time.deltaTime);
        }

        public bool Advance(float deltaSeconds) => !isReleasing && view.Advance(deltaSeconds);

        public bool TrySetSkeleton(string defName, Pawn pawn, string variantId)
            => !isReleasing && view.TrySetSkeleton(defName, pawn, variantId);

        public bool TrySetSkeleton(SpineSkeletonDef def, Pawn pawn, string variantId)
            => !isReleasing && view.TrySetSkeleton(def, pawn, variantId);

        public bool TrySetVariant(string variantId) => !isReleasing && view.TrySetVariant(variantId);

        public void Notify_ApparelChanged() => view.Notify_ApparelChanged();

        public bool TriggerAction(string actionId) => !isReleasing && view.TriggerAction(actionId);

        public bool TriggerAction(in SkeletonAction action) => !isReleasing && view.TriggerAction(in action);

        public void ResetAutoBoundsCache() => view.ResetAutoBoundsCache();

        protected override void Release()
        {
            if (isReleasing) return;
            isReleasing = true;
            try
            {
                view.Dispose();
                vertices.Clear();
                canvas = null;
                for (int index = 0; index < materials.Length; index++)
                {
                    if (materials[index] != null)
                    {
                        global::RimUnity.Object.Destroy(materials[index]);
                        materials[index] = null;
                    }
                    List<Material> pool = darkMaterialPools[index];
                    if (pool != null)
                    {
                        for (int poolIndex = 0; poolIndex < pool.Count; poolIndex++)
                        {
                            if (pool[poolIndex] != null)
                            {
                                global::RimUnity.Object.Destroy(pool[poolIndex]);
                            }
                        }
                        pool.Clear();
                        darkMaterialPools[index] = null;
                    }
                    darkMaterialPoolUsed[index] = 0;
                }
            }
            finally
            {
                base.Release();
            }
        }

        protected override void PopulateMesh(UiMeshWriter output)
        {
            if (isReleasing || !view.HasSkeleton) return;

            Rect frame = rectTransform.rect;
            if (frame.width <= 0f || frame.height <= 0f) return;

            canvas = GetComponentInParent<Canvas>(false);
            Canvas rootCanvas = canvas != null ? canvas.rootCanvas : null;
            if (rootCanvas != null && rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay)
            {
                if (!warnedNonOverlayCanvas)
                {
                    warnedNonOverlayCanvas = true;
                    Log.Warning($"[SpriteEvo] EvoSkeletonGraphic 示例仅支持 ScreenSpaceOverlay 画布，当前为 {rootCanvas.renderMode}。");
                }
                return;
            }

            Array.Clear(darkMaterialPoolUsed, 0, darkMaterialPoolUsed.Length);
            float ppu = canvas != null ? canvas.referencePixelsPerUnit : 100f;
            CoreRect unityFrame = new CoreRect(frame.x, frame.y, frame.width, frame.height);
            view.SubmitGeometry(unityFrame, ppu, (this, output), submitSegmentCallback);
        }

        static void SubmitSegment(
            (EvoSkeletonGraphic Graphic, UiMeshWriter Output) state,
            ReadOnlySpan<CoreGuiVertex> triangles,
            CoreTexture2D atlas,
            SkeletonBlendMode blend,
            bool pma,
            CoreColor32 darkColor)
        {
            EvoSkeletonGraphic graphic = state.Graphic;
            if (graphic.isReleasing || triangles.IsEmpty || atlas == null) return;

            List<GuiVertex> buffer = graphic.vertices;
            buffer.Clear();
            buffer.EnsureCapacity(triangles.Length);
            for (int index = 0; index < triangles.Length; index++)
            {
                CoreGuiVertex src = triangles[index];
                buffer.Add(new GuiVertex
                {
                    position = new Vector2(src.position.x, src.position.y),
                    uv = new Vector2(src.uv.x, src.uv.y),
                    color = (Color)new Color32(src.color.r, src.color.g, src.color.b, src.color.a)
                });
            }

            int key = ((int)blend * 2) + (pma ? 1 : 0);
            Material material;
            if (darkColor.r != 0 || darkColor.g != 0 || darkColor.b != 0)
            {
                List<Material> pool = graphic.darkMaterialPools[key];
                if (pool == null)
                {
                    pool = new List<Material>();
                    graphic.darkMaterialPools[key] = pool;
                }

                int usedIndex = graphic.darkMaterialPoolUsed[key]++;
                if (usedIndex < pool.Count)
                {
                    material = pool[usedIndex];
                }
                else
                {
                    material = new Material(EvoSkeletonGraphicShaders.Get(blend, pma));
                    pool.Add(material);
                }

                Color widgetTint = graphic.color;
                material.SetColor("_DarkColor", new Color(
                    (darkColor.r / 255f) * widgetTint.r,
                    (darkColor.g / 255f) * widgetTint.g,
                    (darkColor.b / 255f) * widgetTint.b,
                    1f));
            }
            else
            {
                material = graphic.materials[key];
                if (material == null)
                {
                    material = new Material(EvoSkeletonGraphicShaders.Get(blend, pma));
                    graphic.materials[key] = material;
                }
            }

            Texture2D texture = Texture2D.FromNative(atlas.CoreTexture);
            state.Output.Submit(CollectionsMarshal.AsSpan(buffer), texture, material, pma);
            buffer.Clear();
        }
    }
}
#endif
