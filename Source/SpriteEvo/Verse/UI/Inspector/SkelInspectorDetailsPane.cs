using RimWorld;
using SpriteEvo.Assets;
using SpriteEvo.Runtime;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.Rendering;
using Verse;

namespace SpriteEvo.UI
{
    public enum SkeletonDetailsTab : byte
    {
        Data = 0,
        Runtime = 1,
        Inspect = 2,
        MeshRender = 3,
        Anim = 4
    }

    internal sealed class SkelInspectorDetailsPane
    {
        const float LabelWidth = 92f;

        readonly List<string> cachedSkins = [];
        readonly List<string> cachedDerivedOverlaySkins = [];
        readonly List<OverlaySkinLayer> cachedOverlayLayers = [];
        readonly List<SkeletonAttachmentInfo> cachedAttachmentInfos = [];
        readonly List<SkeletonAtlasPageInfo> cachedAtlasPages = [];
        readonly List<SkeletonConstraintInfo> cachedConstraints = [];
        readonly List<string> cachedEvents = [];

        SkeletonDetailsTab activeTab = SkeletonDetailsTab.Anim;
        Vector2 scrollPosition;
        float lastContentHeight = 500f;

        bool atlasExpanded = true;
        bool segmentsExpanded = true;
        bool mixesExpanded = true;
        bool constraintsExpanded;
        bool eventsExpanded;
        bool runtimeColorExpanded;
        bool slotTintExpanded;

        SkeletonDefBase bufferedDef;
        string baseLayerBuf = string.Empty;
        string drawSizeXBuf = string.Empty;
        string drawSizeYBuf = string.Empty;
        string drawOffsetXBuf = string.Empty;
        string drawOffsetYBuf = string.Empty;
        string drawOffsetZBuf = string.Empty;
        string slotDepthBuf = string.Empty;
        string renderQueueBuf = string.Empty;
        string depthCutoffBuf = string.Empty;

        public void ResetBuffers()
        {
            bufferedDef = null;
            scrollPosition = Vector2.zero;
        }

        public void SwitchToInspectTab()
        {
            activeTab = SkeletonDetailsTab.Inspect;
            scrollPosition = Vector2.zero;
        }

        public void Draw(Rect rect, SkelInspectorTarget target, SkelInspectorTreePane treePane, SkelInspectorPreviewPane previewPane,
            ISkeletonInstance preparedUiInstance, List<SkeletonBoneInfo> bones, List<SkeletonSlotInfo> slots)
        {
            SkelInspectorUi.DrawPanel(rect);
            Rect inner = rect.ContractedBy(6f);

            if (!target.IsValid)
            {
                Text.Font = GameFont.Tiny;
                SkelInspectorUi.DrawTruncatedLabel(
                    inner,
                    "Select an active instance or switch to Defs mode",
                    SkelInspectorUi.TextMuted,
                    TextAnchor.MiddleCenter);
                Text.Font = GameFont.Small;
                return;
            }

            bool hasMeshRender = target.Def?.meshRender != null;
            if (!hasMeshRender && activeTab == SkeletonDetailsTab.MeshRender)
            {
                activeTab = SkeletonDetailsTab.Anim;
            }

            float tabCount = hasMeshRender ? 5f : 4f;
            float tabW = (inner.width - ((tabCount - 1f) * 2f)) / tabCount;
            float tabY = inner.y;
            float tabX = inner.x;
            if (SkelInspectorUi.DrawTab(new Rect(tabX, tabY, tabW, 24f), "Anim", activeTab == SkeletonDetailsTab.Anim))
            {
                activeTab = SkeletonDetailsTab.Anim;
                scrollPosition = Vector2.zero;
            }
            tabX += tabW + 2f;
            if (SkelInspectorUi.DrawTab(new Rect(tabX, tabY, tabW, 24f), "Data", activeTab == SkeletonDetailsTab.Data))
            {
                activeTab = SkeletonDetailsTab.Data;
                scrollPosition = Vector2.zero;
            }
            tabX += tabW + 2f;
            if (SkelInspectorUi.DrawTab(new Rect(tabX, tabY, tabW, 24f), "Runtime", activeTab == SkeletonDetailsTab.Runtime))
            {
                activeTab = SkeletonDetailsTab.Runtime;
                scrollPosition = Vector2.zero;
            }
            tabX += tabW + 2f;
            string inspectTabTitle = treePane.SelectionKind switch
            {
                SkelSelectionKind.Bone => "Inspect·B",
                SkelSelectionKind.Slot => "Inspect·S",
                _ => "Inspect"
            };
            if (SkelInspectorUi.DrawTab(new Rect(tabX, tabY, tabW, 24f), inspectTabTitle, activeTab == SkeletonDetailsTab.Inspect))
            {
                activeTab = SkeletonDetailsTab.Inspect;
                scrollPosition = Vector2.zero;
            }
            if (hasMeshRender)
            {
                tabX += tabW + 2f;
                if (SkelInspectorUi.DrawTab(new Rect(tabX, tabY, tabW, 24f), "Render", activeTab == SkeletonDetailsTab.MeshRender))
                {
                    activeTab = SkeletonDetailsTab.MeshRender;
                    scrollPosition = Vector2.zero;
                }
            }

            Rect bodyRect = new(inner.x, tabY + 30f, inner.width, Mathf.Max(60f, inner.yMax - (tabY + 30f)));
            if (activeTab == SkeletonDetailsTab.Anim)
            {
                previewPane.DrawAnimationsTab(bodyRect, target);
                return;
            }

            Rect viewRect = new(0f, 0f, Mathf.Max(120f, bodyRect.width - 16f), Mathf.Max(bodyRect.height, lastContentHeight));
            Widgets.BeginScrollView(bodyRect, ref scrollPosition, viewRect);

            float y = 0f;
            float w = Mathf.Max(120f, viewRect.width - 2f);
            switch (activeTab)
            {
                case SkeletonDetailsTab.Data:
                    y = DrawDataTab(y, w, target, preparedUiInstance);
                    break;
                case SkeletonDetailsTab.Runtime:
                    y = DrawRuntimeTab(y, w, target);
                    break;
                case SkeletonDetailsTab.Inspect:
                    y = DrawInspectTab(y, w, target, treePane, preparedUiInstance, bones, slots);
                    break;
                case SkeletonDetailsTab.MeshRender:
                    if (hasMeshRender)
                    {
                        y = DrawMeshRenderTab(y, w, target);
                    }
                    break;
            }

            lastContentHeight = y + 12f;
            Widgets.EndScrollView();
        }

        float DrawDataTab(float y, float w, SkelInspectorTarget target, ISkeletonInstance preparedUiInstance)
        {
            SkeletonAnimatorBase animator = target.Animator;
            SkeletonDataStats stats = animator != null && !animator.IsDisposed ? animator.GetDataStats() : default;
            SpineAssetDef assetDef = target.ActiveAssetDef;
            SkeletonAssetSource source = animator?.Model?.ResolveAsset(animator.CurrentFacing) ?? assetDef?.ToSource();

            string runtimeText = target.RuntimeVersion.HasValue ? target.RuntimeVersion.Value.ToString() : "-";
            string badge = !string.IsNullOrEmpty(stats.SpineVersion) ? $"{runtimeText} · {stats.SpineVersion}" : runtimeText;
            y = SkelInspectorUi.DrawSectionHeader(0f, y, w, "SkeletonDataAsset", badge);

            if (target.Def != null)
            {
                SkelInspectorUi.DrawKeyValueRow(ref y, w, LabelWidth, "Def", target.Def.defName);
            }
            if (assetDef != null)
            {
                SkelInspectorUi.DrawKeyValueRow(ref y, w, LabelWidth, "AssetDef", assetDef.defName);
            }
            if (!string.IsNullOrEmpty(target.VariantId))
            {
                SkelInspectorUi.DrawKeyValueRow(ref y, w, LabelWidth, "Variant", target.VariantId);
            }
            string channel = string.IsNullOrEmpty(target.Channel) ? "-" : target.Channel;
            SkelInspectorUi.DrawKeyValueRow(ref y, w, LabelWidth, "Host", $"{target.HostKindLabel} · Channel: {channel}");

            if (source != null)
            {
                SkelInspectorUi.DrawKeyValueRow(ref y, w, LabelWidth, "Folder", source.AssetFolder);
                string formatTag = source.BinarySkeleton ? "Binary" : "JSON";
                SkelInspectorUi.DrawKeyValueRow(ref y, w, LabelWidth, "Skeleton", $"{source.SkeletonFile} ({formatTag})");
                SkelInspectorUi.DrawKeyValueRow(ref y, w, LabelWidth, "Atlas", source.AtlasFile);
                string alphaTag = source.StraightAlphaInput ? "Straight Alpha" : "Premultiplied (PMA)";
                SkelInspectorUi.DrawKeyValueRow(ref y, w, LabelWidth, "Import", $"Scale {source.Scale:0.####} · {alphaTag}");
            }

            if (animator != null && !animator.IsDisposed)
            {
                y += 4f;
                y = DrawCountsGrid(y, w, stats, preparedUiInstance != null ? preparedUiInstance.SegmentCount : animator.ActiveSegmentCount);

                // 图集页信息
                animator.GetAtlasPages(cachedAtlasPages);
                y += 6f;
                if (SkelInspectorUi.DrawFoldoutHeader(0f, ref y, w, "Atlas Pages", cachedAtlasPages.Count.ToString(), ref atlasExpanded))
                {
                    if (cachedAtlasPages.Count == 0)
                    {
                        DrawMutedRow(ref y, w, "No atlas pages loaded");
                    }
                    else
                    {
                        for (int index = 0; index < cachedAtlasPages.Count; index++)
                        {
                            SkeletonAtlasPageInfo page = cachedAtlasPages[index];
                            Rect row = new(0f, y, w, 20f);
                            Widgets.DrawBoxSolid(row, (index & 1) == 0 ? SkelInspectorUi.CardBg : SkelInspectorUi.WellBg);
                            SkelInspectorUi.DrawMicroBadge(
                                new Rect(w - 34f, y + 3f, 30f, 14f),
                                page.PremultipliedAlpha ? "PMA" : "STR",
                                page.PremultipliedAlpha ? SkelInspectorUi.SlotBadge : SkelInspectorUi.MeshBadge);
                            Text.Font = GameFont.Tiny;
                            SkelInspectorUi.DrawTruncatedLabel(
                                new Rect(6f, y, w - 110f, 20f),
                                page.Name,
                                SkelInspectorUi.TextPrimary,
                                TextAnchor.MiddleLeft);
                            SkelInspectorUi.DrawTruncatedLabel(
                                new Rect(w - 102f, y, 64f, 20f),
                                $"{page.Width}×{page.Height}",
                                SkelInspectorUi.TextSecondary,
                                TextAnchor.MiddleRight);
                            Text.Font = GameFont.Small;
                            y += 21f;
                        }
                    }
                }

                // 当前绘制分段（实时合批诊断）
                int segCount = preparedUiInstance != null ? preparedUiInstance.SegmentCount : 0;
                y += 4f;
                if (SkelInspectorUi.DrawFoldoutHeader(0f, ref y, w, "Draw Segments", $"{segCount} Batches", ref segmentsExpanded))
                {
                    if (segCount == 0)
                    {
                        DrawMutedRow(ref y, w, "No visible geometry segments");
                    }
                    else
                    {
                        for (int s = 0; s < segCount; s++)
                        {
                            SkeletonDrawSegment seg = preparedUiInstance.GetSegment(s);
                            Rect row = new(0f, y, w, 20f);
                            Widgets.DrawBoxSolid(row, (s & 1) == 0 ? SkelInspectorUi.CardBg : SkelInspectorUi.WellBg);
                            string texName = seg.Texture != null ? seg.Texture.name : "<None>";
                            int tris = seg.Indices.Count / 3;
                            int verts = seg.Positions.Count;
                            string blend = seg.BlendMode.ToString();
                            string pma = seg.PremultipliedAlpha ? "PMA" : "STR";

                            SkelInspectorUi.DrawMicroBadge(
                                new Rect(4f, y + 3f, 24f, 14f),
                                $"#{s}",
                                seg.BlendMode == SkeletonBlendMode.Normal ? SkelInspectorUi.ControlActiveBg : SkelInspectorUi.AccentWarn);
                            Text.Font = GameFont.Tiny;
                            SkelInspectorUi.DrawTruncatedLabel(
                                new Rect(32f, y, w - 126f, 20f),
                                $"{texName} · {blend} · {pma}",
                                SkelInspectorUi.TextPrimary,
                                TextAnchor.MiddleLeft);
                            SkelInspectorUi.DrawTruncatedLabel(
                                new Rect(w - 92f, y, 88f, 20f),
                                $"{tris}t / {verts}v",
                                SkelInspectorUi.TextSecondary,
                                TextAnchor.MiddleRight);
                            Text.Font = GameFont.Small;
                            y += 21f;
                        }
                    }
                }

                // 混合时长配置
                int customMixCount = source?.Mixes != null ? source.Mixes.Count : 0;
                y += 4f;
                if (SkelInspectorUi.DrawFoldoutHeader(0f, ref y, w, "Mix Settings", $"Default {(source != null ? source.DefaultMix : 0f):0.###}s · {customMixCount}", ref mixesExpanded))
                {
                    SkelInspectorUi.DrawKeyValueRow(ref y, w, LabelWidth, "Default Mix", $"{(source != null ? source.DefaultMix : 0f):0.###}s");
                    if (customMixCount > 0)
                    {
                        for (int index = 0; index < source.Mixes.Count; index++)
                        {
                            AnimationMix mix = source.Mixes[index];
                            Rect row = new(0f, y, w, 19f);
                            Widgets.DrawBoxSolid(row, (index & 1) == 0 ? SkelInspectorUi.CardBg : SkelInspectorUi.WellBg);
                            Text.Font = GameFont.Tiny;
                            SkelInspectorUi.DrawTruncatedLabel(new Rect(6f, y, w - 62f, 19f), $"{mix.FromAnimation} → {mix.ToAnimation}", SkelInspectorUi.TextPrimary, TextAnchor.MiddleLeft);
                            SkelInspectorUi.DrawTruncatedLabel(new Rect(w - 54f, y, 50f, 19f), $"{mix.Duration:0.###}s", SkelInspectorUi.TextSecondary, TextAnchor.MiddleRight);
                            Text.Font = GameFont.Small;
                            y += 20f;
                        }
                    }
                }

                // 约束只读列表（收起时仅展示 stats 计数，避免每帧构造约束说明字符串）
                int totalConstraints = stats.IkConstraintCount + stats.TransformConstraintCount + stats.PathConstraintCount + stats.PhysicsConstraintCount;
                y += 4f;
                if (SkelInspectorUi.DrawFoldoutHeader(0f, ref y, w, "Constraints", totalConstraints.ToString(), ref constraintsExpanded))
                {
                    animator.GetConstraints(cachedConstraints);
                    if (cachedConstraints.Count == 0)
                    {
                        DrawMutedRow(ref y, w, "No constraints defined");
                    }
                    else
                    {
                        for (int index = 0; index < cachedConstraints.Count; index++)
                        {
                            SkeletonConstraintInfo c = cachedConstraints[index];
                            Rect row = new(0f, y, w, 34f);
                            Widgets.DrawBoxSolid(row, (index & 1) == 0 ? SkelInspectorUi.CardBg : SkelInspectorUi.WellBg);
                            string code = FormatConstraintKind(c.Kind, out Color badgeColor);
                            SkelInspectorUi.DrawMicroBadge(new Rect(4f, y + 3f, 28f, 14f), code, badgeColor);
                            Text.Font = GameFont.Tiny;
                            string title = !string.IsNullOrEmpty(c.TargetName) ? $"{c.Name} → {c.TargetName}" : c.Name;
                            SkelInspectorUi.DrawTruncatedLabel(new Rect(36f, y + 1f, w - 40f, 16f), title, SkelInspectorUi.TextPrimary, TextAnchor.MiddleLeft);
                            SkelInspectorUi.DrawTruncatedLabel(new Rect(36f, y + 17f, w - 40f, 15f), c.Summary, SkelInspectorUi.TextSecondary, TextAnchor.MiddleLeft);
                            Text.Font = GameFont.Small;
                            y += 35f;
                        }
                    }
                }

                // 资产事件定义列表（收起时仅显示 stats 计数）
                y += 4f;
                if (SkelInspectorUi.DrawFoldoutHeader(0f, ref y, w, "Events", stats.EventCount.ToString(), ref eventsExpanded))
                {
                    animator.GetEvents(cachedEvents);
                    if (cachedEvents.Count == 0)
                    {
                        DrawMutedRow(ref y, w, "No events defined in SkeletonData");
                    }
                    else
                    {
                        for (int index = 0; index < cachedEvents.Count; index++)
                        {
                            Rect row = new(0f, y, w, 19f);
                            Widgets.DrawBoxSolid(row, (index & 1) == 0 ? SkelInspectorUi.CardBg : SkelInspectorUi.WellBg);
                            SkelInspectorUi.DrawMicroBadge(new Rect(4f, y + 3f, 22f, 13f), "EV", SkelInspectorUi.AccentEvent);
                            Text.Font = GameFont.Tiny;
                            SkelInspectorUi.DrawTruncatedLabel(new Rect(30f, y, w - 34f, 19f), cachedEvents[index], SkelInspectorUi.TextPrimary, TextAnchor.MiddleLeft);
                            Text.Font = GameFont.Small;
                            y += 20f;
                        }
                    }
                }
            }

            return y;
        }

        static float DrawCountsGrid(float y, float w, in SkeletonDataStats stats, int segments)
        {
            Rect card = new(0f, y, w, 58f);
            SkelInspectorUi.DrawCard(card);
            float colW = (w - 12f) / 3f;
            float r1 = y + 4f;
            float r2 = y + 22f;
            float r3 = y + 40f;
            DrawStatCell(new Rect(6f, r1, colW, 16f), "Bones", stats.BoneCount.ToString());
            DrawStatCell(new Rect(6f + colW, r1, colW, 16f), "Slots", stats.SlotCount.ToString());
            DrawStatCell(new Rect(6f + (colW * 2f), r1, colW, 16f), "Skins", stats.SkinCount.ToString());

            DrawStatCell(new Rect(6f, r2, colW, 16f), "Anims", stats.AnimationCount.ToString());
            DrawStatCell(new Rect(6f + colW, r2, colW, 16f), "Events", stats.EventCount.ToString());
            DrawStatCell(new Rect(6f + (colW * 2f), r2, colW, 16f), "Segments", segments.ToString());

            DrawStatCell(new Rect(6f, r3, colW, 16f), "IK / Trn", $"{stats.IkConstraintCount} / {stats.TransformConstraintCount}");
            DrawStatCell(new Rect(6f + colW, r3, colW, 16f), "Path", stats.PathConstraintCount.ToString());
            DrawStatCell(new Rect(6f + (colW * 2f), r3, colW, 16f), "Physics", stats.PhysicsConstraintCount.ToString());
            return y + 60f;
        }

        static void DrawStatCell(Rect rect, string label, string value)
        {
            Text.Font = GameFont.Tiny;
            float valW = Mathf.Min(48f, rect.width * 0.45f);
            SkelInspectorUi.DrawTruncatedLabel(new Rect(rect.x, rect.y, rect.width - valW - 2f, rect.height), label, SkelInspectorUi.TextSecondary, TextAnchor.MiddleLeft);
            SkelInspectorUi.DrawTruncatedLabel(new Rect(rect.xMax - valW - 4f, rect.y, valW, rect.height), value, SkelInspectorUi.TextPrimary, TextAnchor.MiddleRight);
            Text.Font = GameFont.Small;
        }

        float DrawRuntimeTab(float y, float w, SkelInspectorTarget target)
        {
            SkeletonAnimatorBase animator = target.Animator;
            ISkeletonController controller = target.Controller;
            if (animator == null || animator.IsDisposed || controller == null)
            {
                DrawMutedRow(ref y, w, "No active animator");
                return y;
            }

            float valX = LabelWidth + 6f;
            float valW = Mathf.Max(60f, w - valX);
            animator.GetSkins(cachedSkins);
            animator.GetDerivedOverlaySkins(cachedDerivedOverlaySkins);
            controller.GetOverlaySkinLayers(cachedOverlayLayers);

            y = SkelInspectorUi.DrawSectionHeader(0f, y, w, "Appearance & Skins", $"{cachedSkins.Count} Skins");

            if (target.CanSwitchVariant)
            {
                SkeletonDefBase def = target.Def;
                string variantLabel = string.IsNullOrEmpty(target.VariantId) ? "<Base Asset>" : target.VariantId;
                SkelInspectorUi.DrawFieldLabel(new Rect(4f, y, LabelWidth, 22f), "Variant");
                if (SkelInspectorUi.DrawDropdownButton(new Rect(valX, y, valW, 22f), variantLabel, true))
                {
                    List<FloatMenuOption> options = [];
                    if (target.IsDefPreview && def.asset != null)
                    {
                        options.Add(new FloatMenuOption("<Base Asset>", () => target.TryAssignVariant(null)));
                    }
                    options.Add(new FloatMenuOption("<Auto Initial>", () => target.TryAssignAutoVariant()));
                    for (int index = 0; index < def.variants.Count; index++)
                    {
                        SkeletonModelVariant variant = def.variants[index];
                        if (variant == null || string.IsNullOrEmpty(variant.id)) continue;

                        string variantId = variant.id;
                        options.Add(new FloatMenuOption(variantId, () => target.TryAssignVariant(variantId)));
                    }
                    if (options.Count > 0)
                    {
                        Find.WindowStack.Add(new FloatMenu(options));
                    }
                }
                y += 26f;
            }

            // 基础皮肤
            SkelInspectorUi.DrawFieldLabel(new Rect(4f, y, LabelWidth, 22f), "Base Skin");
            if (SkelInspectorUi.DrawDropdownButton(new Rect(valX, y, valW, 22f), controller.CurrentSkin ?? "default", cachedSkins.Count > 0))
            {
                List<FloatMenuOption> options = [];
                for (int index = 0; index < cachedSkins.Count; index++)
                {
                    string skinName = cachedSkins[index];
                    options.Add(new FloatMenuOption(skinName, () => controller.SetSkin(skinName)));
                }
                Find.WindowStack.Add(new FloatMenu(options));
            }
            y += 26f;

            // 键控叠加皮肤层
            SkelInspectorUi.DrawFieldLabel(new Rect(4f, y, LabelWidth, 22f), "Overlay Skins");
            if (SkelInspectorUi.DrawDropdownButton(new Rect(valX, y, valW, 22f), $"+ Add Layer ({cachedOverlayLayers.Count})", cachedSkins.Count > 0))
            {
                string nextKey = ResolveNextOverlayLayerKey(cachedOverlayLayers);
                List<FloatMenuOption> options = [];
                for (int index = 0; index < cachedSkins.Count; index++)
                {
                    string skinName = cachedSkins[index];
                    options.Add(new FloatMenuOption(skinName, () => controller.SetOverlaySkin(nextKey, skinName)));
                }
                Find.WindowStack.Add(new FloatMenu(options));
            }
            y += 25f;

            for (int layerIndex = 0; layerIndex < cachedOverlayLayers.Count; layerIndex++)
            {
                OverlaySkinLayer layer = cachedOverlayLayers[layerIndex];
                string layerKey = layer.Key;
                int layerOrder = layer.Order;
                SkelInspectorUi.DrawFieldLabel(new Rect(14f, y, LabelWidth - 10f, 20f), $"{layerKey} ({layerOrder})");
                float removeW = 22f;
                float pickerW = Mathf.Max(40f, valW - removeW - 4f);
                if (SkelInspectorUi.DrawDropdownButton(new Rect(valX, y, pickerW, 20f), layer.Skin, cachedSkins.Count > 0))
                {
                    List<FloatMenuOption> options = [];
                    for (int index = 0; index < cachedSkins.Count; index++)
                    {
                        string skinName = cachedSkins[index];
                        options.Add(new FloatMenuOption(skinName, () => controller.SetOverlaySkin(layerKey, skinName, layerOrder)));
                    }
                    Find.WindowStack.Add(new FloatMenu(options));
                }
                if (SkelInspectorUi.DrawFlatButton(new Rect(w - removeW, y, removeW, 20f), "×", false, true))
                {
                    controller.ClearOverlaySkin(layerKey);
                }
                y += 23f;
            }

            if (cachedDerivedOverlaySkins.Count > 0)
            {
                SkelInspectorUi.DrawKeyValueRow(ref y, w, LabelWidth, "Derived Skins", string.Join(", ", cachedDerivedOverlaySkins));
            }

            y += 6f;
            y = SkelInspectorUi.DrawSectionHeader(0f, y, w, "Transform & Playback", "Live");

            // 播放倍速
            float speed = controller.TimeScale;
            SkelInspectorUi.DrawFieldLabel(new Rect(4f, y, LabelWidth, 20f), $"TimeScale {speed:0.00}");
            float resetBtnW = 42f;
            float nextSpeed = SkelInspectorUi.DrawNativeSlider(new Rect(valX, y, Mathf.Max(40f, valW - resetBtnW - 6f), 20f), speed, 0f, 3f);
            if (Mathf.Abs(nextSpeed - speed) > 0.001f)
            {
                controller.SetTimeScale(nextSpeed);
            }
            if (SkelInspectorUi.DrawFlatButton(new Rect(w - resetBtnW, y, resetBtnW, 20f), "1.0x", false, true))
            {
                controller.SetTimeScale(1f);
            }
            y += 25f;

            // 水平翻转
            bool flipX = controller.FlipX;
            bool nextFlipX = flipX;
            SkelInspectorUi.DrawFieldLabel(new Rect(4f, y, LabelWidth, 20f), "FlipX");
            SkelInspectorUi.DrawCompactToggle(new Rect(valX, y, 90f, 20f), nextFlipX ? "Enabled" : "Disabled", ref nextFlipX);
            if (nextFlipX != flipX)
            {
                controller.SetFlipX(nextFlipX);
            }
            y += 25f;

            // 可折叠整体染色编辑器
            Color wholeColor = controller.Color;
            SkelInspectorUi.DrawFieldLabel(new Rect(4f, y, LabelWidth, 20f), "Tint Color");
            Widgets.DrawBoxSolidWithOutline(new Rect(valX, y + 2f, 36f, 16f), wholeColor, SkelInspectorUi.ControlBorder);
            Color32 c32 = wholeColor;
            Text.Font = GameFont.Tiny;
            SkelInspectorUi.DrawTruncatedLabel(
                new Rect(valX + 42f, y, Mathf.Max(40f, valW - 140f), 20f),
                $"#{c32.r:X2}{c32.g:X2}{c32.b:X2}{c32.a:X2}",
                SkelInspectorUi.TextSecondary,
                TextAnchor.MiddleLeft);
            Text.Font = GameFont.Small;

            float editW = 44f;
            float resetW = 48f;
            if (SkelInspectorUi.DrawFlatButton(new Rect(w - resetW - editW - 4f, y, editW, 20f), runtimeColorExpanded ? "Hide" : "Edit", runtimeColorExpanded, true))
            {
                runtimeColorExpanded = !runtimeColorExpanded;
            }
            if (SkelInspectorUi.DrawFlatButton(new Rect(w - resetW, y, resetW, 20f), "Reset", false, true))
            {
                controller.SetColor(Color.white);
            }
            y += 24f;

            if (runtimeColorExpanded && DrawCompactRgbaSliders(ref y, w, ref wholeColor))
            {
                controller.SetColor(wholeColor);
            }

            return y;
        }

        float DrawInspectTab(
            float y,
            float w,
            SkelInspectorTarget target,
            SkelInspectorTreePane treePane,
            ISkeletonInstance preparedUiInstance,
            List<SkeletonBoneInfo> bones,
            List<SkeletonSlotInfo> slots)
        {
            if (treePane.SelectionKind == SkelSelectionKind.Bone &&
                (uint)treePane.SelectedBoneIndex < (uint)bones.Count)
            {
                return DrawBoneInspect(y, w, target, treePane, bones, slots, bones[treePane.SelectedBoneIndex]);
            }

            if (treePane.SelectionKind == SkelSelectionKind.Slot &&
                TryFindSlot(slots, treePane.SelectedSlotName, out SkeletonSlotInfo selectedSlot))
            {
                return DrawSlotInspect(y, w, target, treePane, preparedUiInstance, bones, selectedSlot);
            }

            DrawMutedRow(ref y, w, "Select a bone or slot in the left panel to inspect details.");
            return y;
        }

        float DrawBoneInspect(
            float y,
            float w,
            SkelInspectorTarget target,
            SkelInspectorTreePane treePane,
            List<SkeletonBoneInfo> bones,
            List<SkeletonSlotInfo> slots,
            in SkeletonBoneInfo bone)
        {
            y = SkelInspectorUi.DrawSectionHeader(0f, y, w, "Bone", $"#{bone.Index} · {(bone.Active ? "Active" : "Inactive")}");

            float valX = LabelWidth + 6f;
            float copyW = 46f;
            SkelInspectorUi.DrawFieldLabel(new Rect(4f, y, LabelWidth, 21f), "Name");
            Text.Font = GameFont.Tiny;
            SkelInspectorUi.DrawTruncatedLabel(new Rect(valX, y, w - valX - copyW - 4f, 21f), bone.Name, SkelInspectorUi.TextPrimary, TextAnchor.MiddleLeft);
            Text.Font = GameFont.Small;
            if (SkelInspectorUi.DrawFlatButton(new Rect(w - copyW, y + 1f, copyW, 19f), "Copy", false, true))
            {
                GUIUtility.systemCopyBuffer = bone.Name;
                Messages.Message($"Copied bone: {bone.Name}", MessageTypeDefOf.TaskCompletion, false);
            }
            y += 23f;

            if (bone.ParentIndex >= 0 && bone.ParentIndex < bones.Count)
            {
                SkelInspectorUi.DrawFieldLabel(new Rect(4f, y, LabelWidth, 21f), "Parent");
                if (SkelInspectorUi.DrawFlatButton(new Rect(valX, y, w - valX, 20f), bones[bone.ParentIndex].Name, false, true))
                {
                    treePane.SelectBone(bone.ParentIndex, bones);
                }
                y += 24f;
            }

            SkelInspectorUi.DrawKeyValueRow(ref y, w, LabelWidth, "Length", $"{bone.Length:0.###}");
            SkelInspectorUi.DrawKeyValueRow(ref y, w, LabelWidth, "Local Pos", $"({bone.LocalPosition.x:0.###}, {bone.LocalPosition.y:0.###})   Rot: {bone.LocalRotation:0.##}°");
            SkelInspectorUi.DrawKeyValueRow(ref y, w, LabelWidth, "Local Scale", $"({bone.LocalScale.x:0.###}, {bone.LocalScale.y:0.###})");
            SkelInspectorUi.DrawKeyValueRow(ref y, w, LabelWidth, "Local Shear", $"({bone.LocalShear.x:0.##}°, {bone.LocalShear.y:0.##}°)");
            SkelInspectorUi.DrawKeyValueRow(ref y, w, LabelWidth, "LocalToWorld", $"[{bone.A:0.##}, {bone.B:0.##}] / [{bone.C:0.##}, {bone.D:0.##}]");
            SkelInspectorUi.DrawKeyValueRow(ref y, w, LabelWidth, "Spine World", $"({bone.WorldPosition.x:0.###}, {bone.WorldPosition.y:0.###})");

            if (target.TryResolveBoneMapWorldPos(bone.Name, out Vector3 mapWorld))
            {
                SkelInspectorUi.DrawFieldLabel(new Rect(4f, y, LabelWidth, 21f), "Map World");
                Text.Font = GameFont.Tiny;
                SkelInspectorUi.DrawTruncatedLabel(
                    new Rect(valX, y, w - valX - copyW - 4f, 21f),
                    $"({mapWorld.x:0.##}, {mapWorld.y:0.##}, {mapWorld.z:0.##})",
                    SkelInspectorUi.TextPrimary,
                    TextAnchor.MiddleLeft);
                Text.Font = GameFont.Small;
                if (SkelInspectorUi.DrawFlatButton(new Rect(w - copyW, y + 1f, copyW, 19f), "Copy", false, true))
                {
                    CultureInfo inv = CultureInfo.InvariantCulture;
                    GUIUtility.systemCopyBuffer = $"({mapWorld.x.ToString("0.###", inv)}, {mapWorld.y.ToString("0.###", inv)}, {mapWorld.z.ToString("0.###", inv)})";
                    Messages.Message("Copied Map World XYZ", MessageTypeDefOf.TaskCompletion, false);
                }
                y += 23f;
            }

            int shownSlots = 0;
            for (int index = 0; index < slots.Count; index++)
            {
                if (slots[index].BoneIndex != bone.Index) continue;

                if (shownSlots == 0)
                {
                    y += 6f;
                    y = SkelInspectorUi.DrawSectionHeader(0f, y, w, "Mounted Slots", string.Empty);
                }

                string slotName = slots[index].Name;
                string att = slots[index].CurrentAttachment;
                string label = string.IsNullOrEmpty(att)
                    ? $"{slotName} (<Empty>)"
                    : (att == slotName ? slotName : $"{slotName} → {att}");
                if (SkelInspectorUi.DrawFlatButton(new Rect(0f, y, w, 20f), label, false, true))
                {
                    treePane.SelectSlot(slotName);
                }
                y += 22f;
                shownSlots++;
            }

            return y;
        }

        float DrawSlotInspect(
            float y,
            float w,
            SkelInspectorTarget target,
            SkelInspectorTreePane treePane,
            ISkeletonInstance preparedUiInstance,
            List<SkeletonBoneInfo> bones,
            in SkeletonSlotInfo slot)
        {
            y = SkelInspectorUi.DrawSectionHeader(0f, y, w, "Slot", $"#{slot.Index} · Order #{slot.DrawOrder}");

            float valX = LabelWidth + 6f;
            float copyW = 46f;
            SkelInspectorUi.DrawFieldLabel(new Rect(4f, y, LabelWidth, 21f), "Name");
            Text.Font = GameFont.Tiny;
            SkelInspectorUi.DrawTruncatedLabel(new Rect(valX, y, w - valX - copyW - 4f, 21f), slot.Name, SkelInspectorUi.TextPrimary, TextAnchor.MiddleLeft);
            Text.Font = GameFont.Small;
            if (SkelInspectorUi.DrawFlatButton(new Rect(w - copyW, y + 1f, copyW, 19f), "Copy", false, true))
            {
                GUIUtility.systemCopyBuffer = slot.Name;
                Messages.Message($"Copied slot: {slot.Name}", MessageTypeDefOf.TaskCompletion, false);
            }
            y += 23f;

            string visLabel = slot.VisibleInFacing ? "Visible" : "Hidden (Facing)";
            SkelInspectorUi.DrawKeyValueRow(ref y, w, LabelWidth, "BlendMode", $"{slot.BlendMode} · {visLabel}");

            if (slot.BoneIndex >= 0 && slot.BoneIndex < bones.Count)
            {
                SkelInspectorUi.DrawFieldLabel(new Rect(4f, y, LabelWidth, 21f), "Bone");
                if (SkelInspectorUi.DrawFlatButton(new Rect(valX, y, w - valX, 20f), bones[slot.BoneIndex].Name, false, true))
                {
                    treePane.SelectBone(slot.BoneIndex, bones);
                }
                y += 24f;
            }

            // 可折叠插槽染色覆盖
            ISkeletonController controller = target.Controller;
            Color tint = slot.TintOverride;
            SkelInspectorUi.DrawFieldLabel(new Rect(4f, y, LabelWidth, 20f), "Tint Override");
            Widgets.DrawBoxSolidWithOutline(new Rect(valX, y + 2f, 36f, 16f), tint, SkelInspectorUi.ControlBorder);
            float editW = 44f;
            float resetW = 48f;
            if (SkelInspectorUi.DrawFlatButton(new Rect(w - resetW - editW - 4f, y, editW, 20f), slotTintExpanded ? "Hide" : "Edit", slotTintExpanded, true))
            {
                slotTintExpanded = !slotTintExpanded;
            }
            if (SkelInspectorUi.DrawFlatButton(new Rect(w - resetW, y, resetW, 20f), "Reset", false, true))
            {
                controller.ClearSlotColor(slot.Name);
            }
            y += 24f;

            if (slotTintExpanded && DrawCompactRgbaSliders(ref y, w, ref tint))
            {
                controller.SetSlotColor(slot.Name, tint);
            }

            // 附件内联单选列表（与槽位读取同一个预览实例，按后端实际附件引用判定选中态）
            if (preparedUiInstance != null)
            {
                preparedUiInstance.GetSlotAttachmentInfos(slot.Name, cachedAttachmentInfos);
            }
            else
            {
                SkeletonAnimatorBase animator = target.Animator;
                if (animator != null && !animator.IsDisposed)
                {
                    animator.GetSlotAttachmentInfos(slot.Name, cachedAttachmentInfos);
                }
                else
                {
                    cachedAttachmentInfos.Clear();
                }
            }
            y += 6f;
            y = SkelInspectorUi.DrawSectionHeader(0f, y, w, "Attachments", $"{cachedAttachmentInfos.Count} Available");

            float setupW = 90f;
            if (SkelInspectorUi.DrawFlatButton(new Rect(0f, y, setupW, 20f), "Reset Setup", false, true))
            {
                controller.SetAttachment(slot.Name, slot.SetupAttachment);
            }
            if (SkelInspectorUi.DrawFlatButton(new Rect(setupW + 4f, y, 76f, 20f), "Clear Slot", false, true))
            {
                controller.SetAttachment(slot.Name, null);
            }
            y += 24f;

            for (int index = 0; index < cachedAttachmentInfos.Count; index++)
            {
                SkeletonAttachmentInfo att = cachedAttachmentInfos[index];
                bool active = att.IsActive;
                Rect row = new(0f, y, w, 21f);
                Widgets.DrawBoxSolid(row, active ? SkelInspectorUi.RowSelectedBg : ((index & 1) == 0 ? SkelInspectorUi.CardBg : SkelInspectorUi.WellBg));

                Rect check = new(4f, y + 4f, 13f, 13f);
                Widgets.DrawBoxSolid(check, active ? SkelInspectorUi.ControlActiveBg : SkelInspectorUi.ControlBg);
                if (active) Widgets.DrawBoxSolid(check.ContractedBy(3f), Color.white);

                Text.Font = GameFont.Tiny;
                SkelInspectorUi.DrawTruncatedLabel(new Rect(22f, y, w - 64f, 21f), att.Name, active ? Color.white : SkelInspectorUi.TextPrimary, TextAnchor.MiddleLeft);
                SkelInspectorUi.DrawTruncatedLabel(new Rect(w - 40f, y, 36f, 21f), att.Kind.ToString(), SkelInspectorUi.TextSecondary, TextAnchor.MiddleRight);
                Text.Font = GameFont.Small;

                if (Widgets.ButtonInvisible(row))
                {
                    controller.SetAttachment(slot.Name, active ? null : att.Name);
                }
                y += 22f;
            }

            return y;
        }

        float DrawMeshRenderTab(float y, float w, SkelInspectorTarget target)
        {
            SkeletonDefBase def = target.Def;
            MeshRenderProperties meshRender = def.meshRender;
            PawnRenderProperties pawnRender = (def as SpineSkeletonDef)?.pawnRender;
            SkeletonPhysicsProperties physics = def.physics;
            EnsureMeshRenderBuffers(def, meshRender, pawnRender);

            y = SkelInspectorUi.DrawSectionHeader(0f, y, w, "MeshRender · Live Def Edit", def.defName);
            Rect liveBannerRect = new(0f, y, w, 20f);
            Widgets.DrawBoxSolid(
                liveBannerRect,
                new Color(SkelInspectorUi.AccentWarn.r, SkelInspectorUi.AccentWarn.g, SkelInspectorUi.AccentWarn.b, 0.35f));
            Text.Font = GameFont.Tiny;
            SkelInspectorUi.DrawTruncatedLabel(
                new Rect(liveBannerRect.x + 6f, liveBannerRect.y, liveBannerRect.width - 12f, liveBannerRect.height),
                "Live Def Edit: edits apply globally to all active instances of this Def",
                SkelInspectorUi.TextPrimary,
                TextAnchor.MiddleLeft);
            Text.Font = GameFont.Small;
            y += 24f;

            float valX = LabelWidth + 6f;
            float avail = Mathf.Max(80f, w - valX);
            bool changed = false;

            if (pawnRender != null)
            {
                changed |= DrawSteppedFloatRow(ref y, avail, valX, "baseLayer", ref pawnRender.baseLayer, ref baseLayerBuf, 1f, float.NegativeInfinity);
            }
            changed |= DrawVector2Row(ref y, avail, valX, "drawSize", ref meshRender.drawSize, ref drawSizeXBuf, ref drawSizeYBuf, 0.001f);
            changed |= DrawVector3Row(ref y, avail, valX, "drawOffset", ref meshRender.drawOffset, ref drawOffsetXBuf, ref drawOffsetYBuf, ref drawOffsetZBuf);
            changed |= DrawSteppedFloatRow(ref y, avail, valX, "slotDepth", ref meshRender.slotDepth, ref slotDepthBuf, 0.0005f, 0f);

            // 朝向可见性规则选择（属实例构建参数，变更后失效模型缓存）
            SkelInspectorUi.DrawFieldLabel(new Rect(4f, y, LabelWidth, 21f), "facingRule");
            string ruleLabel = meshRender.facingRule != null ? meshRender.facingRule.defName : "<None>";
            if (SkelInspectorUi.DrawDropdownButton(new Rect(valX, y, avail, 21f), ruleLabel, true))
            {
                List<FloatMenuOption> options = [new FloatMenuOption("<None>", () => { meshRender.facingRule = null; target.RefreshAfterStructuralRenderEdit(); })];
                List<SpineFacingRuleDef> rules = DefDatabase<SpineFacingRuleDef>.AllDefsListForReading;
                for (int i = 0; i < rules.Count; i++)
                {
                    SpineFacingRuleDef candidate = rules[i];
                    if (candidate == null) continue;
                    options.Add(new FloatMenuOption(candidate.defName, () => { meshRender.facingRule = candidate; target.RefreshAfterStructuralRenderEdit(); }));
                }
                Find.WindowStack.Add(new FloatMenu(options));
            }
            y += 25f;

            // 水平翻转模式选择
            SkelInspectorUi.DrawFieldLabel(new Rect(4f, y, LabelWidth, 21f), "flipMode");
            string flipLabel = meshRender.flipMode.HasValue ? meshRender.flipMode.Value.ToString() : $"Auto ({meshRender.ResolveFlipMode()})";
            if (SkelInspectorUi.DrawDropdownButton(new Rect(valX, y, avail, 21f), flipLabel, true))
            {
                List<FloatMenuOption> options =
                [
                    new FloatMenuOption("Auto", () => { meshRender.flipMode = null; target.RefreshAfterMeshRenderEdit(); }),
                    new FloatMenuOption("None", () => { meshRender.flipMode = HorizontalFlipMode.None; target.RefreshAfterMeshRenderEdit(); }),
                    new FloatMenuOption("WestOnly", () => { meshRender.flipMode = HorizontalFlipMode.WestOnly; target.RefreshAfterMeshRenderEdit(); }),
                    new FloatMenuOption("EastOnly", () => { meshRender.flipMode = HorizontalFlipMode.EastOnly; target.RefreshAfterMeshRenderEdit(); }),
                    new FloatMenuOption("KeepHorizontal", () => { meshRender.flipMode = HorizontalFlipMode.KeepHorizontal; target.RefreshAfterMeshRenderEdit(); })
                ];
                Find.WindowStack.Add(new FloatMenu(options));
            }
            y += 25f;

            // 跳过原版渲染节点位掩码（仅 SpineSkeletonDef 生效）
            if (pawnRender != null)
            {
                SkelInspectorUi.DrawFieldLabel(new Rect(4f, y, LabelWidth, 21f), "skipNodes");
                if (SkelInspectorUi.DrawDropdownButton(new Rect(valX, y, avail, 21f), pawnRender.skipNodes.ToString(), true))
                {
                    OpenSkipNodesMenu(target, pawnRender);
                }
                y += 25f;
            }

            // 渲染队列输入与预设
            SkelInspectorUi.DrawFieldLabel(new Rect(4f, y, LabelWidth, 21f), "renderQueue");
            float queueInputW = 58f;
            Rect queueRect = new(valX, y, queueInputW, 21f);
            Text.Font = GameFont.Tiny;
            string nextQueueText = Widgets.TextField(queueRect, renderQueueBuf);
            if (string.IsNullOrEmpty(nextQueueText))
            {
                SkelInspectorUi.DrawTruncatedLabel(new Rect(queueRect.x + 5f, queueRect.y, queueRect.width - 8f, queueRect.height), "Auto", SkelInspectorUi.TextMuted, TextAnchor.MiddleLeft);
            }
            Text.Font = GameFont.Small;
            if (nextQueueText != renderQueueBuf)
            {
                renderQueueBuf = nextQueueText;
                if (string.IsNullOrWhiteSpace(renderQueueBuf))
                {
                    meshRender.renderQueue = null;
                    changed = true;
                }
                else if (int.TryParse(renderQueueBuf, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedQueue) &&
                    parsedQueue >= 1000 &&
                    parsedQueue <= 5000)
                {
                    meshRender.renderQueue = parsedQueue;
                    changed = true;
                }
            }
            float presetX = queueRect.xMax + 5f;
            if (SkelInspectorUi.DrawDropdownButton(new Rect(presetX, y, Mathf.Max(50f, w - presetX), 21f), FormatRenderQueueLabel(meshRender.renderQueue), true))
            {
                OpenRenderQueuePresetMenu(target, meshRender);
            }
            y += 25f;

            // 深度写入分段开关
            SkelInspectorUi.DrawFieldLabel(new Rect(4f, y, LabelWidth, 21f), "writeDepth");
            Rect wdGroup = new(valX, y, avail, 21f);
            SkelInspectorUi.DrawWell(wdGroup);
            float segW = (avail - 2f) / 3f;
            string autoLabel = target.DefaultWriteDepth ? "Auto (On)" : "Auto (Off)";
            if (SkelInspectorUi.DrawSegmentButton(new Rect(valX + 1f, y + 1f, segW, 19f), autoLabel, !meshRender.writeDepth.HasValue, true))
            {
                meshRender.writeDepth = null;
                changed = true;
            }
            if (SkelInspectorUi.DrawSegmentButton(new Rect(valX + 1f + segW, y + 1f, segW, 19f), "On", meshRender.writeDepth == true, true))
            {
                meshRender.writeDepth = true;
                changed = true;
            }
            if (SkelInspectorUi.DrawSegmentButton(new Rect(valX + 1f + (segW * 2f), y + 1f, segW, 19f), "Off", meshRender.writeDepth == false, true))
            {
                meshRender.writeDepth = false;
                changed = true;
            }
            y += 25f;

            // 深度裁剪 Alpha 阈值
            SkelInspectorUi.DrawFieldLabel(new Rect(4f, y, LabelWidth, 21f), "depthCutoff");
            float cutoffBoxW = 48f;
            float cutoffSliderW = Mathf.Max(40f, avail - cutoffBoxW - 6f);
            float nextCutoff = SkelInspectorUi.DrawNativeSlider(new Rect(valX, y, cutoffSliderW, 21f), meshRender.depthAlphaCutoff, 0.01f, 0.95f);
            if (Mathf.Abs(nextCutoff - meshRender.depthAlphaCutoff) > 0.001f)
            {
                meshRender.depthAlphaCutoff = nextCutoff;
                depthCutoffBuf = nextCutoff.ToString("0.00", CultureInfo.InvariantCulture);
                changed = true;
            }
            Text.Font = GameFont.Tiny;
            string nextCutoffText = Widgets.TextField(new Rect(w - cutoffBoxW, y, cutoffBoxW, 21f), depthCutoffBuf);
            Text.Font = GameFont.Small;
            if (nextCutoffText != depthCutoffBuf)
            {
                depthCutoffBuf = nextCutoffText;
                if (float.TryParse(depthCutoffBuf, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsedCutoff) &&
                    float.IsFinite(parsedCutoff) &&
                    parsedCutoff >= 0.01f &&
                    parsedCutoff <= 0.95f)
                {
                    meshRender.depthAlphaCutoff = parsedCutoff;
                    changed = true;
                }
            }
            y += 25f;

            // 渲染标志位行（Clipping / WorldMot 属实例构建参数，IgnRot 属渲染参数）
            bool structuralChanged = false;
            float flagW = avail / 3f;
            SkelInspectorUi.DrawFieldLabel(new Rect(4f, y, LabelWidth, 20f), "Flags");
            if (SkelInspectorUi.DrawCompactToggle(new Rect(valX, y, flagW, 20f), "Clipping", ref meshRender.useClipping)) structuralChanged = true;
            if (physics != null && SkelInspectorUi.DrawCompactToggle(new Rect(valX + flagW, y, flagW, 20f), "WorldMot", ref physics.worldMotion)) structuralChanged = true;
            if (SkelInspectorUi.DrawCompactToggle(new Rect(valX + (flagW * 2f), y, flagW, 20f), "IgnRot", ref meshRender.ignoreBodyRotation)) changed = true;
            y += 28f;

            if (structuralChanged)
            {
                target.RefreshAfterStructuralRenderEdit();
            }
            else if (changed)
            {
                target.RefreshAfterMeshRenderEdit();
            }

            float halfW = (w - 4f) * 0.5f;
            if (SkelInspectorUi.DrawFlatButton(new Rect(0f, y, halfW, 24f), "Refresh All", false, true))
            {
                target.RefreshAfterMeshRenderEdit();
            }
            if (SkelInspectorUi.DrawFlatButton(new Rect(halfW + 4f, y, halfW, 24f), "Copy Render XML", false, true))
            {
                GUIUtility.systemCopyBuffer = target.BuildMeshRenderXml();
                Messages.Message($"Copied render XML for {def.defName}", MessageTypeDefOf.TaskCompletion, false);
            }
            y += 28f;
            return y;
        }

        void EnsureMeshRenderBuffers(SkeletonDefBase def, MeshRenderProperties meshRender, PawnRenderProperties pawnRender)
        {
            if (ReferenceEquals(bufferedDef, def)) return;

            bufferedDef = def;
            CultureInfo inv = CultureInfo.InvariantCulture;
            baseLayerBuf = (pawnRender != null ? pawnRender.baseLayer : 0f).ToString("0.###", inv);
            drawSizeXBuf = meshRender.drawSize.x.ToString("0.####", inv);
            drawSizeYBuf = meshRender.drawSize.y.ToString("0.####", inv);
            drawOffsetXBuf = meshRender.drawOffset.x.ToString("0.####", inv);
            drawOffsetYBuf = meshRender.drawOffset.y.ToString("0.####", inv);
            drawOffsetZBuf = meshRender.drawOffset.z.ToString("0.####", inv);
            slotDepthBuf = meshRender.slotDepth.ToString("0.#####", inv);
            renderQueueBuf = meshRender.renderQueue.HasValue ? meshRender.renderQueue.Value.ToString(inv) : string.Empty;
            depthCutoffBuf = meshRender.depthAlphaCutoff.ToString("0.00", inv);
        }

        static bool DrawSteppedFloatRow(
            ref float y,
            float avail,
            float valX,
            string label,
            ref float value,
            ref string buffer,
            float step,
            float minValue)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            bool changed = false;

            SkelInspectorUi.DrawFieldLabel(new Rect(4f, y, LabelWidth, 21f), label);
            float btnW = 22f;
            float boxW = Mathf.Max(44f, avail - (btnW * 2f) - 6f);
            Rect minusRect = new(valX, y, btnW, 21f);
            Rect fieldRect = new(minusRect.xMax + 3f, y, boxW, 21f);
            Rect plusRect = new(fieldRect.xMax + 3f, y, btnW, 21f);

            if (SkelInspectorUi.DrawFlatButton(minusRect, "-", false, true))
            {
                value = Mathf.Max(minValue, value - step);
                buffer = value.ToString("0.#####", inv);
                changed = true;
            }

            Text.Font = GameFont.Tiny;
            string nextText = Widgets.TextField(fieldRect, buffer ?? string.Empty);
            Text.Font = GameFont.Small;
            if (nextText != buffer)
            {
                buffer = nextText;
                if (float.TryParse(buffer, NumberStyles.Float, inv, out float parsed) && float.IsFinite(parsed) && parsed >= minValue)
                {
                    value = parsed;
                    changed = true;
                }
            }

            if (SkelInspectorUi.DrawFlatButton(plusRect, "+", false, true))
            {
                value = Mathf.Max(minValue, value + step);
                buffer = value.ToString("0.#####", inv);
                changed = true;
            }

            y += 24f;
            return changed;
        }

        static bool DrawVector2Row(
            ref float y,
            float avail,
            float valX,
            string label,
            ref Vector2 value,
            ref string xBuf,
            ref string yBuf,
            float minValue)
        {
            SkelInspectorUi.DrawFieldLabel(new Rect(4f, y, LabelWidth, 21f), label);
            float partW = (avail - 6f) * 0.5f;
            bool changed = false;
            changed |= DrawAxisField(new Rect(valX, y, partW, 21f), "X", ref value.x, ref xBuf, minValue);
            changed |= DrawAxisField(new Rect(valX + partW + 6f, y, partW, 21f), "Y", ref value.y, ref yBuf, minValue);
            y += 24f;
            return changed;
        }

        static bool DrawVector3Row(
            ref float y,
            float avail,
            float valX,
            string label,
            ref Vector3 value,
            ref string xBuf,
            ref string yBuf,
            ref string zBuf)
        {
            SkelInspectorUi.DrawFieldLabel(new Rect(4f, y, LabelWidth, 21f), label);
            float partW = (avail - 10f) / 3f;
            bool changed = false;
            changed |= DrawAxisField(new Rect(valX, y, partW, 21f), "X", ref value.x, ref xBuf, float.NegativeInfinity);
            changed |= DrawAxisField(new Rect(valX + partW + 5f, y, partW, 21f), "Y", ref value.y, ref yBuf, float.NegativeInfinity);
            changed |= DrawAxisField(new Rect(valX + ((partW + 5f) * 2f), y, partW, 21f), "Z", ref value.z, ref zBuf, float.NegativeInfinity);
            y += 24f;
            return changed;
        }

        static bool DrawAxisField(Rect rect, string axis, ref float value, ref string buffer, float minValue)
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            SkelInspectorUi.DrawFieldLabel(new Rect(rect.x, rect.y, 12f, rect.height), axis);
            Text.Font = GameFont.Tiny;
            string next = Widgets.TextField(new Rect(rect.x + 13f, rect.y, Mathf.Max(20f, rect.width - 13f), rect.height), buffer ?? string.Empty);
            Text.Font = GameFont.Small;
            if (next != buffer)
            {
                buffer = next;
                if (float.TryParse(buffer, NumberStyles.Float, inv, out float parsed) && float.IsFinite(parsed) && parsed >= minValue)
                {
                    value = parsed;
                    return true;
                }
            }
            return false;
        }

        static bool DrawCompactRgbaSliders(ref float y, float w, ref Color color)
        {
            float halfW = (w - 8f) * 0.5f;
            bool changed = false;
            changed |= DrawCompactChannel(new Rect(4f, y, halfW, 18f), "R", ref color.r);
            changed |= DrawCompactChannel(new Rect(halfW + 8f, y, halfW, 18f), "G", ref color.g);
            y += 19f;
            changed |= DrawCompactChannel(new Rect(4f, y, halfW, 18f), "B", ref color.b);
            changed |= DrawCompactChannel(new Rect(halfW + 8f, y, halfW, 18f), "A", ref color.a);
            y += 22f;
            return changed;
        }

        static bool DrawCompactChannel(Rect rect, string label, ref float channel)
        {
            SkelInspectorUi.DrawFieldLabel(new Rect(rect.x, rect.y, 44f, rect.height), $"{label} {channel:0.00}");
            float next = SkelInspectorUi.DrawNativeSlider(new Rect(rect.x + 46f, rect.y, Mathf.Max(20f, rect.width - 48f), rect.height), channel, 0f, 1f);
            if (Mathf.Abs(next - channel) > 0.001f)
            {
                channel = next;
                return true;
            }
            return false;
        }

        static void OpenSkipNodesMenu(SkelInspectorTarget target, PawnRenderProperties pawnRender)
        {
            RenderNodeSkipFlags[] allFlags =
            [
                RenderNodeSkipFlags.AllVanilla,
                RenderNodeSkipFlags.Body,
                RenderNodeSkipFlags.Head,
                RenderNodeSkipFlags.HeadBase,
                RenderNodeSkipFlags.Beard,
                RenderNodeSkipFlags.HeadTattoo,
                RenderNodeSkipFlags.Hair,
                RenderNodeSkipFlags.Apparel,
                RenderNodeSkipFlags.AnimalBody,
                RenderNodeSkipFlags.Carried,
                RenderNodeSkipFlags.Overlays
            ];

            List<FloatMenuOption> options =
            [
                new FloatMenuOption("None (Clear All)", () => { pawnRender.skipNodes = RenderNodeSkipFlags.None; target.RefreshAfterMeshRenderEdit(); })
            ];
            for (int i = 0; i < allFlags.Length; i++)
            {
                RenderNodeSkipFlags flag = allFlags[i];
                bool has = (pawnRender.skipNodes & flag) != 0;
                options.Add(new FloatMenuOption($"{(has ? "[✓] " : "[ ] ")}{flag}", () =>
                {
                    pawnRender.skipNodes = has ? (pawnRender.skipNodes & ~flag) : (pawnRender.skipNodes | flag);
                    target.RefreshAfterMeshRenderEdit();
                }));
            }
            Find.WindowStack.Add(new FloatMenu(options));
        }

        void OpenRenderQueuePresetMenu(SkelInspectorTarget target, MeshRenderProperties meshRender)
        {
            int defaultQueue = ShaderDatabase.Cutout != null ? ShaderDatabase.Cutout.renderQueue : 2900;
            List<FloatMenuOption> options =
            [
                new FloatMenuOption($"Auto (Default {defaultQueue})", () => ApplyRenderQueuePreset(target, meshRender, null))
            ];
            AddRenderQueueOption(options, target, meshRender, "Geometry", (int)RenderQueue.Geometry);
            AddShaderRenderQueueOption(options, target, meshRender, "Cutout", ShaderDatabase.Cutout);
            AddRenderQueueOption(options, target, meshRender, "DamageOverlay", MapMaterialRenderQueues.DamageOverlay);
            AddRenderQueueOption(options, target, meshRender, "Blueprint", MapMaterialRenderQueues.Blueprint);
            AddRenderQueueOption(options, target, meshRender, "Transparent / Gas", (int)RenderQueue.Transparent);
            AddShaderRenderQueueOption(options, target, meshRender, "TransparentPostLight", ShaderDatabase.TransparentPostLight);
            AddShaderRenderQueueOption(options, target, meshRender, "MoteGlow", ShaderDatabase.MoteGlow);
            AddRenderQueueOption(options, target, meshRender, "Tornado", MapMaterialRenderQueues.Tornado);
            AddRenderQueueOption(options, target, meshRender, "OrbitalBeam", MapMaterialRenderQueues.OrbitalBeam);
            AddRenderQueueOption(options, target, meshRender, "Overlay", (int)RenderQueue.Overlay);
            Find.WindowStack.Add(new FloatMenu(options));
        }

        void AddShaderRenderQueueOption(List<FloatMenuOption> options, SkelInspectorTarget target, MeshRenderProperties meshRender, string name, Shader shader)
        {
            if (shader == null) return;
            AddRenderQueueOption(options, target, meshRender, name, shader.renderQueue);
        }

        void AddRenderQueueOption(List<FloatMenuOption> options, SkelInspectorTarget target, MeshRenderProperties meshRender, string name, int queue)
        {
            options.Add(new FloatMenuOption($"{name} ({queue})", () => ApplyRenderQueuePreset(target, meshRender, queue)));
        }

        void ApplyRenderQueuePreset(SkelInspectorTarget target, MeshRenderProperties meshRender, int? queue)
        {
            meshRender.renderQueue = queue;
            renderQueueBuf = queue.HasValue ? queue.Value.ToString(CultureInfo.InvariantCulture) : string.Empty;
            target.RefreshAfterMeshRenderEdit();
        }

        static string FormatRenderQueueLabel(int? queue)
        {
            if (!queue.HasValue)
            {
                int defaultQueue = ShaderDatabase.Cutout != null ? ShaderDatabase.Cutout.renderQueue : 2900;
                return $"Auto ({defaultQueue})";
            }

            int value = queue.Value;
            if (value == (int)RenderQueue.Geometry) return "Geometry";
            if (ShaderDatabase.Cutout != null && value == ShaderDatabase.Cutout.renderQueue) return "Cutout";
            if (value == MapMaterialRenderQueues.DamageOverlay) return "DamageOverlay";
            if (value == MapMaterialRenderQueues.Blueprint) return "Blueprint";
            if (value == (int)RenderQueue.Transparent) return "Transparent";
            if (ShaderDatabase.TransparentPostLight != null && value == ShaderDatabase.TransparentPostLight.renderQueue) return "TransparentPostLight";
            if (ShaderDatabase.MoteGlow != null && value == ShaderDatabase.MoteGlow.renderQueue) return "MoteGlow";
            if (value == MapMaterialRenderQueues.Tornado) return "Tornado";
            if (value == MapMaterialRenderQueues.OrbitalBeam) return "OrbitalBeam";
            if (value == (int)RenderQueue.Overlay) return "Overlay";
            return "Custom";
        }

        static string FormatConstraintKind(SkeletonConstraintKind kind, out Color color)
        {
            switch (kind)
            {
                case SkeletonConstraintKind.Ik:
                    color = SkelInspectorUi.AccentWarn;
                    return "IK";
                case SkeletonConstraintKind.Transform:
                    color = SkelInspectorUi.SlotBadge;
                    return "TRN";
                case SkeletonConstraintKind.Path:
                    color = SkelInspectorUi.SkinBadge;
                    return "PTH";
                case SkeletonConstraintKind.Physics:
                    color = SkelInspectorUi.PhysicsBadge;
                    return "PHY";
                default:
                    color = SkelInspectorUi.SlotEmptyBadge;
                    return "CON";
            }
        }

        static void DrawMutedRow(ref float y, float w, string text)
        {
            Text.Font = GameFont.Tiny;
            SkelInspectorUi.DrawTruncatedLabel(new Rect(6f, y, w - 10f, 20f), text, SkelInspectorUi.TextMuted, TextAnchor.MiddleLeft);
            Text.Font = GameFont.Small;
            y += 22f;
        }

        static string ResolveNextOverlayLayerKey(List<OverlaySkinLayer> existing)
        {
            for (int number = 1; number < 1000; number++)
            {
                string candidate = $"layer_{number}";
                bool used = false;
                for (int index = 0; index < existing.Count; index++)
                {
                    if (existing[index].Key == candidate)
                    {
                        used = true;
                        break;
                    }
                }
                if (!used) return candidate;
            }
            return "layer";
        }

        static bool TryFindSlot(List<SkeletonSlotInfo> slots, string slotName, out SkeletonSlotInfo result)
        {
            if (!string.IsNullOrEmpty(slotName))
            {
                for (int index = 0; index < slots.Count; index++)
                {
                    if (slots[index].Name == slotName)
                    {
                        result = slots[index];
                        return true;
                    }
                }
            }
            result = default;
            return false;
        }
    }
}
