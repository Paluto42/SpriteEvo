using SpriteEvo.Runtime;
using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace SpriteEvo.Serialization
{
    // 默认骨骼通道状态序列化器：基于相对 Def 默认值的稀疏 XML 落盘，支持下游继承并自定义格式。
    public class SkeletonStateSerializer
    {
        // 非 null 时会作为 <fmt> 写入通道节点，用于在切换自定义序列化器时防止格式错解。
        public virtual string FormatId => null;

        public virtual bool ShouldSave(SkeletonSaveContext context)
        {
            if (context.IsCleared || context.ActiveDef != context.DefaultDef || context.HasFollow) return true;

            SkeletonDefaults defaults = context.ResolveDefaults();
            if (context.CurrentVariantId != defaults.InitialVariantId || context.CurrentSkin != defaults.Skin) return true;
            if (context.CurrentAnimation != defaults.Animation || context.CurrentLoop != defaults.Loop) return true;
            if (Math.Abs(context.CurrentTimeScale - defaults.TimeScale) > 0.0001f) return true;
            if (context.CurrentFlipX || context.CurrentColor != Color.white) return true;
            if (context.HasOverlaySkins || context.HasAttachments || context.HasExternalAttachments || context.HasSlotColors) return true;
            SkeletonRenderEffect effect = context.CurrentMapEffect;
            if (effect.Enabled && !effect.Transient) return true;

            return context.HasPersistableTracks(in defaults);
        }

        public virtual void Expose(SkeletonSaveContext context)
        {
            SkeletonCompState state = context.State;
            context.ExposeIdentity();

            if (!state.skeletonExplicitlyCleared)
            {
                if (Scribe.mode == LoadSaveMode.Saving)
                {
                    WriteSparseState(context, state);
                }
                else if (Scribe.mode == LoadSaveMode.LoadingVars)
                {
                    ReadSparseState(context, state);
                }
            }

            context.ExposeFollow();
        }

        // 当存档节点中的 <fmt> 与当前 FormatId 不一致时调用；返回 false 表示放弃解析并安全回退至 Def 默认态。
        public virtual bool TryMigrateFrom(string savedFormatId, SkeletonSaveContext context)
        {
            return false;
        }

        static void WriteSparseState(SkeletonSaveContext context, SkeletonCompState state)
        {
            SkeletonDefaults defaults = context.ResolveDefaults();

            string variant = context.CurrentVariantId;
            string skin = context.CurrentSkin;
            string animation = context.CurrentAnimation;
            bool loop = context.CurrentLoop;
            float timeScale = context.CurrentTimeScale;
            bool flipX = context.CurrentFlipX;
            Color color = context.CurrentColor;
            List<TrackState> tracks = context.GetPersistableTracks(in defaults);
            bool hasTrackZeroCurrent = TryGetTrackZeroCurrent(tracks, out _);

            Scribe_Values.Look(ref variant, "variant", defaults.InitialVariantId, false);
            Scribe_Values.Look(ref skin, "skin", defaults.Skin, false);
            if (!hasTrackZeroCurrent)
            {
                // 仅当轨道数据未覆盖主轨时才写顶层 animation/loop，避免与 <tracks> 重复落盘。
                Scribe_Values.Look(ref animation, "animation", defaults.Animation, false);
                Scribe_Values.Look(ref loop, "loop", defaults.Loop, false);
            }
            Scribe_Values.Look(ref timeScale, "timeScale", defaults.TimeScale, false);
            Scribe_Values.Look(ref flipX, "flipX", false, false);
            Scribe_Values.Look(ref state.lastHorizontalWest, "west", false, false);
            Scribe_Values.Look(ref color, "color", Color.white, false);

            if (context.HasOverlaySkins)
            {
                List<SavedOverlaySkin> overlays = state.activeOverlaySkins;
                Scribe_Collections.Look(ref overlays, "overlaySkins", LookMode.Deep);
            }
            if (context.HasAttachments)
            {
                Dictionary<string, string> attachments = state.activeAttachments;
                Scribe_Collections.Look(ref attachments, "attachments", LookMode.Value, LookMode.Value);
            }
            if (context.HasExternalAttachments)
            {
                List<SavedExternalAttachment> externals = state.activeExternalAttachments;
                Scribe_Collections.Look(ref externals, "externalAttachments", LookMode.Deep);
            }
            if (context.HasSlotColors)
            {
                Dictionary<string, Color> slotColors = state.activeSlotColors;
                Scribe_Collections.Look(ref slotColors, "slotColors", LookMode.Value, LookMode.Value);
            }
            if (tracks != null && tracks.Count > 0)
            {
                Scribe_Collections.Look(ref tracks, "tracks", LookMode.Deep);
            }

            SkeletonRenderEffect effect = context.CurrentMapEffect;
            if (effect.Enabled && !effect.Transient)
            {
                ExposeMapEffectNode(ref effect);
            }
        }

        static void ReadSparseState(SkeletonSaveContext context, SkeletonCompState state)
        {
            state.loadedVariantExplicit = HasChildNode("variant");
            state.loadedSkinExplicit = HasChildNode("skin");
            state.loadedAnimationExplicit = HasChildNode("animation");
            state.skinExplicitlySet = state.loadedSkinExplicit;
            state.timeScaleExplicitlySet = HasChildNode("timeScale");
            SkeletonDefaults initialDefaults = context.ResolveInitialDefaults();
            Scribe_Values.Look(ref state.activeVariantId, "variant", initialDefaults.InitialVariantId, false);

            // 先读 variant 再按变体计算 skin/animation 基线，保证变体切换后省略字段也能精确还原。
            SkeletonDefaults defaults = context.ResolveDefaults(state.activeVariantId);
            Scribe_Values.Look(ref state.activeSkin, "skin", defaults.Skin, false);
            Scribe_Values.Look(ref state.activeAnimation, "animation", defaults.Animation, false);
            Scribe_Values.Look(ref state.activeLoop, "loop", defaults.Loop, false);
            Scribe_Values.Look(ref state.activeTimeScale, "timeScale", defaults.TimeScale, false);
            Scribe_Values.Look(ref state.activeFlipX, "flipX", false, false);
            Scribe_Values.Look(ref state.lastHorizontalWest, "west", false, false);
            Scribe_Values.Look(ref state.activeColor, "color", Color.white, false);

            List<SavedOverlaySkin> overlays = null;
            Scribe_Collections.Look(ref overlays, "overlaySkins", LookMode.Deep);
            state.activeOverlaySkins?.Clear();
            if (overlays != null)
            {
                for (int index = 0; index < overlays.Count; index++)
                {
                    SavedOverlaySkin layer = overlays[index];
                    if (layer == null || string.IsNullOrEmpty(layer.key) || string.IsNullOrEmpty(layer.skin)) continue;

                    state.UpsertSavedOverlaySkin(layer.key, layer.skin, layer.order);
                }
            }

            Scribe_Collections.Look(ref state.activeAttachments, "attachments", LookMode.Value, LookMode.Value);

            List<SavedExternalAttachment> loadedExternals = null;
            Scribe_Collections.Look(ref loadedExternals, "externalAttachments", LookMode.Deep);
            state.activeExternalAttachments?.Clear();
            if (loadedExternals != null)
            {
                for (int index = 0; index < loadedExternals.Count; index++)
                {
                    SavedExternalAttachment ext = loadedExternals[index];
                    if (ext == null ||
                        string.IsNullOrEmpty(ext.slot) ||
                        ext.asset == null ||
                        string.IsNullOrEmpty(ext.sourceSlot) ||
                        string.IsNullOrEmpty(ext.sourceAttachment))
                    {
                        continue;
                    }

                    state.UpsertSavedExternalAttachment(ext.slot, ext.asset, ext.sourceSkin, ext.sourceSlot, ext.sourceAttachment);
                }
            }

            Scribe_Collections.Look(ref state.activeSlotColors, "slotColors", LookMode.Value, LookMode.Value);

            Scribe_Collections.Look(ref state.savedTracks, "tracks", LookMode.Deep);
            if (TryGetTrackZeroCurrent(state.savedTracks, out TrackEntry trackZeroCurrent))
            {
                state.loadedAnimationExplicit = true;
                state.activeAnimation = trackZeroCurrent.animation;
                state.activeLoop = trackZeroCurrent.loop;
            }

            SkeletonRenderEffect loadedEffect = SkeletonRenderEffect.None;
            ExposeMapEffectNode(ref loadedEffect);
            state.activeMapEffect = loadedEffect;
        }

        static bool HasChildNode(string label)
        {
            return Scribe.loader.curXmlParent != null && Scribe.loader.curXmlParent[label] != null;
        }

        static bool TryGetTrackZeroCurrent(List<TrackState> tracks, out TrackEntry current)
        {
            current = null;
            if (tracks == null) return false;

            for (int index = 0; index < tracks.Count; index++)
            {
                TrackState track = tracks[index];
                if (track == null || track.track != 0 || track.entries == null) continue;

                for (int entryIndex = 0; entryIndex < track.entries.Count; entryIndex++)
                {
                    TrackEntry entry = track.entries[entryIndex];
                    if (entry != null && entry.part == TrackPart.Current)
                    {
                        current = entry;
                        return true;
                    }
                }
            }

            return false;
        }

        public static void ExposeMapEffectNode(ref SkeletonRenderEffect effect)
        {
            if (!Scribe.EnterNode("effect")) return;

            try
            {
                SkeletonRenderOrderMode renderOrder = SkeletonRenderOrderMode.Normal;
                float alphaCutoff = 0.25f;
                ShaderDef normalStraightShader = null;
                ShaderDef normalPremultipliedShader = null;
                ShaderDef nonNormalShader = null;
                Color fillColor = Color.white;
                float fillPhase = 0f;
                bool hasOutline = false;
                Color outlineColor = Color.white;
                float outlineWidth = 0f;
                float outlineAlphaCutoff = 0.15f;
                ShaderDef outlineShader = null;

                if (Scribe.mode == LoadSaveMode.Saving && effect.Enabled && !effect.Transient)
                {
                    renderOrder = effect.RenderOrder;
                    alphaCutoff = effect.AlphaCutoff;
                    normalStraightShader = SkeletonSaveContext.FindShaderDef(effect.NormalStraightShader);
                    normalPremultipliedShader = SkeletonSaveContext.FindShaderDef(effect.NormalPremultipliedShader);
                    nonNormalShader = SkeletonSaveContext.FindShaderDef(effect.NonNormalShader);
                    fillColor = effect.FillColor;
                    fillPhase = effect.FillPhase;
                    hasOutline = effect.HasOutline;
                    outlineColor = effect.OutlineColor;
                    outlineWidth = effect.OutlineWidth;
                    outlineAlphaCutoff = effect.OutlineAlphaCutoff;
                    outlineShader = SkeletonSaveContext.FindShaderDef(effect.OutlineShader);
                }

                Scribe_Values.Look(ref renderOrder, "order", SkeletonRenderOrderMode.Normal, false);
                Scribe_Values.Look(ref alphaCutoff, "cutoff", 0.25f, false);
                Scribe_Defs.Look(ref normalStraightShader, "normalStraightShader");
                Scribe_Defs.Look(ref normalPremultipliedShader, "normalPmaShader");
                Scribe_Defs.Look(ref nonNormalShader, "nonNormalShader");
                Scribe_Values.Look(ref fillColor, "fillColor", Color.white, false);
                Scribe_Values.Look(ref fillPhase, "fillPhase", 0f, false);
                Scribe_Values.Look(ref hasOutline, "hasOutline", false, false);
                Scribe_Values.Look(ref outlineColor, "outlineColor", Color.white, false);
                Scribe_Values.Look(ref outlineWidth, "outlineWidth", 0f, false);
                Scribe_Values.Look(ref outlineAlphaCutoff, "outlineCutoff", 0.15f, false);
                Scribe_Defs.Look(ref outlineShader, "outlineShader");

                if (Scribe.mode == LoadSaveMode.LoadingVars)
                {
                    effect = SkeletonRenderEffect.CreateFull(
                        renderOrder,
                        alphaCutoff,
                        normalStraightShader?.Shader,
                        normalPremultipliedShader?.Shader,
                        nonNormalShader?.Shader,
                        fillColor,
                        fillPhase,
                        hasOutline,
                        outlineColor,
                        outlineWidth,
                        outlineAlphaCutoff,
                        outlineShader?.Shader);
                }
            }
            finally
            {
                Scribe.ExitNode();
            }
        }
    }
}
