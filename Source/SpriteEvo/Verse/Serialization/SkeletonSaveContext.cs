using SpriteEvo.Runtime;
using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace SpriteEvo.Serialization
{
    public class SkeletonSaveContext
    {
        readonly CompSkeletonBase owner;
        SkeletonFollowState loadedFollow;
        bool tracksCaptured;
        List<TrackState> persistableTracks;

        internal SkeletonSaveContext(CompSkeletonBase owner)
        {
            this.owner = owner;
        }

        public ThingWithComps Parent => owner.parent;

        public string Channel => owner.Channel;

        public SpineSkeletonDef DefaultDef => owner.BaseProps.skeleton;

        public SpineSkeletonDef ActiveDef => owner.state.skeletonExplicitlyCleared ? null : owner.state.activeSkeletonDef;

        public bool IsCleared => owner.state.skeletonExplicitlyCleared;

        public bool HasFollow => owner.FollowState != null && !owner.FollowState.IsEmpty && (owner.FollowState.target == null || !owner.FollowState.target.Destroyed);

        internal SkeletonCompState State => owner.state;

        public SkeletonFollowState Follow => owner.FollowState;

        public string CurrentVariantId => State.activeVariantId;

        public string CurrentSkin => GetAliveAnimator() is SkeletonAnimatorBase animator ? animator.CurrentSkin : State.activeSkin;

        public string CurrentAnimation => GetAliveAnimator() is SkeletonAnimatorBase animator ? animator.CurrentAnimation : State.activeAnimation;

        public bool CurrentLoop => GetAliveAnimator() is SkeletonAnimatorBase animator ? animator.CurrentLoop : State.activeLoop;

        public float CurrentTimeScale => GetAliveAnimator() is SkeletonAnimatorBase animator ? animator.TimeScale : State.activeTimeScale;

        public bool CurrentFlipX => GetAliveAnimator() is SkeletonAnimatorBase animator ? animator.FlipX : State.activeFlipX;

        public Color CurrentColor => GetAliveAnimator() is SkeletonAnimatorBase animator ? animator.Color : State.activeColor;

        public SkeletonRenderEffect CurrentMapEffect => State.activeMapEffect;

        internal bool IsSkinExplicit => GetAliveAnimator()?.LiveAppearance is SkeletonAppearanceState live ? live.BaseSkinExplicit : State.skinExplicitlySet;

        internal bool IsTimeScaleExplicit => GetAliveAnimator()?.LiveAppearance is SkeletonAppearanceState live ? live.TimeScaleExplicit : State.timeScaleExplicitlySet;

        public bool HasOverlaySkins
        {
            get
            {
                SkeletonAnimatorBase animator = GetAliveAnimator();
                if (animator != null)
                {
                    if (animator.LiveAppearance is SkeletonAppearanceState live) return live.OverlaySkinLayers.Count > 0;

                    List<OverlaySkinLayer> layers = [];
                    animator.GetOverlaySkinLayers(layers);
                    return layers.Count > 0;
                }
                return State.activeOverlaySkins is { Count: > 0 };
            }
        }

        public bool HasAttachments
        {
            get
            {
                if (GetAliveAnimator()?.LiveAppearance is SkeletonAppearanceState live)
                {
                    return live.AttachmentOverrides.Count > 0;
                }
                return State.activeAttachments is { Count: > 0 };
            }
        }

        public bool HasExternalAttachments
        {
            get
            {
                List<SavedExternalAttachment> externals = State.activeExternalAttachments;
                if (externals == null || externals.Count == 0) return false;

                SkeletonAnimatorBase animator = GetAliveAnimator();
                for (int index = 0; index < externals.Count; index++)
                {
                    SavedExternalAttachment entry = externals[index];
                    if (entry != null && State.IsSavedExternalAttachmentLive(animator, entry.slot))
                    {
                        return true;
                    }
                }
                return false;
            }
        }

        public bool HasSlotColors
        {
            get
            {
                if (GetAliveAnimator()?.LiveAppearance is SkeletonAppearanceState live)
                {
                    return live.HasActiveSlotColors;
                }
                return State.activeSlotColors is { Count: > 0 };
            }
        }

        public void SetIdentity(SpineSkeletonDef skeletonDef, bool cleared)
        {
            SkeletonCompState state = State;
            state.skeletonExplicitlyCleared = cleared;
            state.activeSkeletonDef = cleared ? null : (skeletonDef ?? DefaultDef);
            if (state.activeSkeletonDef == null) state.activeVariantId = null;
        }

        public bool HasPersistableTracks(in SkeletonDefaults defaults)
        {
            return GetPersistableTracks(in defaults) != null;
        }

        public SkeletonDefaults ResolveInitialDefaults()
        {
            return new SkeletonDefaults(ActiveDef, Parent);
        }

        public SkeletonDefaults ResolveDefaults()
        {
            return new SkeletonDefaults(ActiveDef, Parent, owner.state.activeVariantId);
        }

        public SkeletonDefaults ResolveDefaults(string variantId)
        {
            return new SkeletonDefaults(ActiveDef, Parent, variantId);
        }

        // 读写通道身份（显式清空标记与动态换骨 Def 覆写）；调用方在读档计算默认值前应先执行此方法。
        public void ExposeIdentity()
        {
            SkeletonCompState state = owner.state;
            Scribe_Values.Look(ref state.skeletonExplicitlyCleared, "cleared", false, false);

            if (Scribe.mode == LoadSaveMode.Saving)
            {
                if (state.skeletonExplicitlyCleared) return;

                SpineSkeletonDef diffDef = ReferenceEquals(state.activeSkeletonDef, DefaultDef)
                    ? null
                    : state.activeSkeletonDef;
                if (diffDef != null)
                {
                    Scribe_Defs.Look(ref diffDef, "def");
                }
                return;
            }

            if (Scribe.mode == LoadSaveMode.LoadingVars)
            {
                SpineSkeletonDef loadedDef = null;
                if (Scribe.loader.curXmlParent != null && Scribe.loader.curXmlParent["def"] != null)
                {
                    Scribe_Defs.Look(ref loadedDef, "def");
                }

                SetIdentity(loadedDef, state.skeletonExplicitlyCleared);
            }
        }

        // 通过原生 Scribe_Deep 读写道具跟随数据，保留 RimWorld CrossRefHandler 对跟随目标 Thing 的跨引用解析。
        public void ExposeFollow()
        {
            SkeletonFollowState follow = owner.FollowState;
            if (follow == null) return;

            if (Scribe.mode == LoadSaveMode.Saving)
            {
                if (!follow.IsEmpty && (follow.target == null || !follow.target.Destroyed))
                {
                    Scribe_Deep.Look(ref follow, "follow");
                }
                return;
            }
            if (Scribe.mode == LoadSaveMode.LoadingVars)
            {
                if (Scribe.loader.curXmlParent != null && Scribe.loader.curXmlParent["follow"] != null)
                {
                    Scribe_Deep.Look(ref loadedFollow, "follow");
                    if (loadedFollow != null)
                    {
                        owner.AdoptLoadedFollow(loadedFollow);
                    }
                }
                else
                {
                    follow.Clear();
                }
            }
        }

        internal List<SavedOverlaySkin> BuildSavedOverlaySkinsForScribe()
        {
            SkeletonAnimatorBase animator = GetAliveAnimator();
            if (animator != null)
            {
                List<SavedOverlaySkin> result = null;
                if (animator.LiveAppearance is SkeletonAppearanceState live)
                {
                    IReadOnlyList<OverlaySkinLayer> layers = live.OverlaySkinLayers;
                    if (layers.Count == 0) return null;

                    result = new List<SavedOverlaySkin>(layers.Count);
                    for (int index = 0; index < layers.Count; index++)
                    {
                        OverlaySkinLayer layer = layers[index];
                        if (!string.IsNullOrEmpty(layer.Key) && !string.IsNullOrEmpty(layer.Skin))
                        {
                            result.Add(new SavedOverlaySkin { key = layer.Key, skin = layer.Skin, order = layer.Order });
                        }
                    }
                    return result.Count > 0 ? result : null;
                }

                List<OverlaySkinLayer> fallback = [];
                animator.GetOverlaySkinLayers(fallback);
                if (fallback.Count == 0) return null;

                result = new List<SavedOverlaySkin>(fallback.Count);
                for (int index = 0; index < fallback.Count; index++)
                {
                    OverlaySkinLayer layer = fallback[index];
                    if (!string.IsNullOrEmpty(layer.Key) && !string.IsNullOrEmpty(layer.Skin))
                    {
                        result.Add(new SavedOverlaySkin { key = layer.Key, skin = layer.Skin, order = layer.Order });
                    }
                }
                return result.Count > 0 ? result : null;
            }

            return State.activeOverlaySkins is { Count: > 0 } ? State.activeOverlaySkins : null;
        }

        internal Dictionary<string, string> BuildAttachmentsForSave()
        {
            if (GetAliveAnimator()?.LiveAppearance is SkeletonAppearanceState live)
            {
                if (live.AttachmentOverrides.Count == 0) return null;

                Dictionary<string, string> copy = new(live.AttachmentOverrides.Count);
                foreach (KeyValuePair<string, string> pair in live.AttachmentOverrides)
                {
                    copy[pair.Key] = pair.Value;
                }
                return copy;
            }

            return State.activeAttachments is { Count: > 0 }
                ? new Dictionary<string, string>(State.activeAttachments)
                : null;
        }

        internal List<SavedExternalAttachment> BuildSavedExternalAttachmentsForScribe()
        {
            List<SavedExternalAttachment> source = State.activeExternalAttachments;
            if (source == null || source.Count == 0) return null;

            SkeletonAnimatorBase animator = GetAliveAnimator();
            List<SavedExternalAttachment> result = null;
            for (int index = 0; index < source.Count; index++)
            {
                SavedExternalAttachment entry = source[index];
                if (entry == null || !State.IsSavedExternalAttachmentLive(animator, entry.slot)) continue;

                (result ??= []).Add(entry);
            }
            return result;
        }

        internal Dictionary<string, Color> BuildSlotColorsForSave()
        {
            if (GetAliveAnimator()?.LiveAppearance is SkeletonAppearanceState live)
            {
                Dictionary<string, Color> copy = null;
                foreach (KeyValuePair<string, Color?> pair in live.SlotColorOverrides)
                {
                    if (pair.Value.HasValue && SkeletonHostUtil.IsFiniteColor(pair.Value.Value))
                    {
                        (copy ??= [])[pair.Key] = pair.Value.Value;
                    }
                }
                return copy;
            }

            return State.activeSlotColors is { Count: > 0 }
                ? new Dictionary<string, Color>(State.activeSlotColors)
                : null;
        }

        // 无副作用抽取当前通道纯状态数据（不触发动画器创建，不修改运行态字段，轨道自动剔除 MixingFrom 与退化待机项）。
        public SkeletonSaveData CaptureSaveData()
        {
            SkeletonCompState state = owner.state;
            SkeletonDefaults defaults = ResolveDefaults();
            SkeletonAnimatorBase animator = GetAliveAnimator();

            List<OverlaySkinLayer> overlays = null;
            if (animator != null)
            {
                List<OverlaySkinLayer> liveLayers = [];
                animator.GetOverlaySkinLayers(liveLayers);
                if (liveLayers.Count > 0)
                {
                    overlays = liveLayers;
                }
            }
            else if (state.activeOverlaySkins != null && state.activeOverlaySkins.Count > 0)
            {
                overlays = new List<OverlaySkinLayer>(state.activeOverlaySkins.Count);
                for (int index = 0; index < state.activeOverlaySkins.Count; index++)
                {
                    SavedOverlaySkin entry = state.activeOverlaySkins[index];
                    if (entry != null && !string.IsNullOrEmpty(entry.key) && !string.IsNullOrEmpty(entry.skin))
                    {
                        overlays.Add(new OverlaySkinLayer(entry.key, entry.skin, entry.order));
                    }
                }
                if (overlays.Count == 0) overlays = null;
            }

            List<ExternalAttachmentSaveData> externals = null;
            List<SavedExternalAttachment> liveExternals = BuildSavedExternalAttachmentsForScribe();
            if (liveExternals != null && liveExternals.Count > 0)
            {
                externals = new List<ExternalAttachmentSaveData>(liveExternals.Count);
                for (int index = 0; index < liveExternals.Count; index++)
                {
                    SavedExternalAttachment entry = liveExternals[index];
                    if (entry == null ||
                        string.IsNullOrEmpty(entry.slot) ||
                        entry.asset == null ||
                        string.IsNullOrEmpty(entry.sourceSlot) ||
                        string.IsNullOrEmpty(entry.sourceAttachment))
                    {
                        continue;
                    }

                    externals.Add(new ExternalAttachmentSaveData
                    {
                        slot = entry.slot,
                        assetDefName = entry.asset.defName,
                        sourceSkin = entry.sourceSkin,
                        sourceSlot = entry.sourceSlot,
                        sourceAttachment = entry.sourceAttachment
                    });
                }
                if (externals.Count == 0) externals = null;
            }

            List<TrackState> tracks = CloneTracks(GetPersistableTracks(in defaults));
            SkeletonRenderEffect persistableEffect = state.activeMapEffect.Enabled && !state.activeMapEffect.Transient
                ? state.activeMapEffect : SkeletonRenderEffect.None;
            string currentAnimation = CurrentAnimation;
            bool currentLoop = CurrentLoop;
            bool variantExplicit = state.initialVariantResolved || !string.IsNullOrEmpty(state.activeVariantId);
            bool animationExplicit = state.loadedAnimationExplicit ||
                currentAnimation != defaults.Animation ||
                currentLoop != defaults.Loop ||
                tracks != null;

            return new SkeletonSaveData
            {
                variant = state.activeVariantId,
                skin = CurrentSkin,
                overlaySkins = overlays,
                animation = currentAnimation,
                loop = currentLoop,
                timeScale = CurrentTimeScale,
                flipX = CurrentFlipX,
                lastHorizontalWest = state.lastHorizontalWest,
                color = CurrentColor,
                attachments = BuildAttachmentsForSave(),
                externalAttachments = externals,
                slotColors = BuildSlotColorsForSave(),
                tracks = tracks,
                mapEffect = persistableEffect,
                variantExplicit = variantExplicit,
                skinExplicit = IsSkinExplicit,
                animationExplicit = animationExplicit,
                timeScaleExplicit = IsTimeScaleExplicit
            };
        }

        // 将自定义序列化器解码出的纯状态数据回填至组件，延迟至骨骼实例就绪后静默应用。
        public void ApplyLoadedData(SkeletonSaveData data)
        {
            if (data == null || (Scribe.mode != LoadSaveMode.Inactive && Scribe.mode != LoadSaveMode.LoadingVars)) return;

            SkeletonCompState state = owner.state;
            tracksCaptured = false;
            persistableTracks = null;
            SkeletonDefaults defaults = SkeletonDefaults.ForVariant(ActiveDef, data.variant);
            float resolvedTimeScale = float.IsFinite(data.timeScale) && data.timeScale >= 0f ? data.timeScale : 1f;
            bool variantExplicit = data.variantExplicit ?? !string.IsNullOrEmpty(data.variant);
            bool skinExplicit = data.skinExplicit ?? (!string.IsNullOrEmpty(data.skin) && data.skin != defaults.Skin);
            bool animationExplicit = data.animationExplicit ?? (data.animation != defaults.Animation || data.loop != defaults.Loop || (data.tracks != null && data.tracks.Count > 0));
            bool timeScaleExplicit = data.timeScaleExplicit ?? Math.Abs(resolvedTimeScale - defaults.TimeScale) > 0.0001f;

            state.loadedVariantExplicit = variantExplicit;
            state.initialVariantResolved = variantExplicit;
            state.loadedSkinExplicit = skinExplicit;
            state.loadedAnimationExplicit = animationExplicit;
            state.skinExplicitlySet = skinExplicit;
            state.timeScaleExplicitlySet = timeScaleExplicit;
            state.activeVariantId = data.variant;
            state.activeSkin = data.skin;
            state.activeAnimation = data.animation;
            state.activeLoop = data.loop;
            state.activeTimeScale = resolvedTimeScale;
            state.activeFlipX = data.flipX;
            state.lastHorizontalWest = data.lastHorizontalWest;
            state.activeColor = SkeletonHostUtil.IsFiniteColor(data.color) ? data.color : Color.white;

            state.activeOverlaySkins?.Clear();
            if (data.overlaySkins != null)
            {
                for (int index = 0; index < data.overlaySkins.Count; index++)
                {
                    OverlaySkinLayer layer = data.overlaySkins[index];
                    if (string.IsNullOrEmpty(layer.Key) || string.IsNullOrEmpty(layer.Skin)) continue;

                    state.UpsertSavedOverlaySkin(layer.Key, layer.Skin, layer.Order);
                }
            }

            state.activeAttachments?.Clear();
            if (data.attachments != null && data.attachments.Count > 0)
            {
                foreach (KeyValuePair<string, string> pair in data.attachments)
                {
                    if (!string.IsNullOrEmpty(pair.Key))
                    {
                        (state.activeAttachments ??= [])[pair.Key] = pair.Value;
                    }
                }
            }

            state.activeExternalAttachments?.Clear();
            if (data.externalAttachments != null)
            {
                for (int index = 0; index < data.externalAttachments.Count; index++)
                {
                    ExternalAttachmentSaveData ext = data.externalAttachments[index];
                    if (string.IsNullOrEmpty(ext.slot) ||
                        string.IsNullOrEmpty(ext.assetDefName) ||
                        string.IsNullOrEmpty(ext.sourceSlot) ||
                        string.IsNullOrEmpty(ext.sourceAttachment))
                    {
                        continue;
                    }

                    SpineAssetDef assetDef = DefDatabase<SpineAssetDef>.GetNamedSilentFail(ext.assetDefName);
                    if (assetDef == null) continue;

                    state.UpsertSavedExternalAttachment(ext.slot, assetDef, ext.sourceSkin, ext.sourceSlot, ext.sourceAttachment);
                }
            }

            state.activeSlotColors?.Clear();
            if (data.slotColors != null && data.slotColors.Count > 0)
            {
                foreach (KeyValuePair<string, Color> pair in data.slotColors)
                {
                    if (!string.IsNullOrEmpty(pair.Key) && SkeletonHostUtil.IsFiniteColor(pair.Value))
                    {
                        (state.activeSlotColors ??= [])[pair.Key] = pair.Value;
                    }
                }
            }

            state.savedTracks = CloneTracks(data.tracks);
            state.activeMapEffect = data.mapEffect.Enabled && !data.mapEffect.Transient
                ? data.mapEffect
                : SkeletonRenderEffect.None;
        }

        static List<TrackState> CloneTracks(List<TrackState> source)
        {
            if (source == null || source.Count == 0) return null;

            List<TrackState> result = new(source.Count);
            foreach (TrackState track in source)
            {
                if (track == null) continue;
                List<TrackEntry> entries = null;
                if (track.entries != null)
                {
                    entries = new List<TrackEntry>(track.entries.Count);
                    foreach (TrackEntry entry in track.entries)
                    {
                        entries.Add(entry?.Clone());
                    }
                }
                result.Add(new TrackState { track = track.track, entries = entries });
            }
            return result;
        }

        public static bool IsTrivialTracks(List<TrackState> tracks, in SkeletonDefaults defaults)
        {
            if (tracks == null || tracks.Count == 0) return true;
            if (tracks.Count != 1) return false;

            TrackState only = tracks[0];
            if (only == null || only.track != 0 || only.entries == null || only.entries.Count != 1) return false;

            TrackEntry current = only.entries[0];
            if (current == null || current.part != TrackPart.Current) return false;

            return current.animation == defaults.Animation &&
                current.loop == defaults.Loop &&
                (current.loop || current.trackTime <= 0.0001f) &&
                Math.Abs(current.timeScale - 1f) < 0.0001f &&
                Math.Abs(current.alpha - 1f) < 0.0001f &&
                Math.Abs(current.delay) < 0.0001f;
        }

        public static ShaderDef FindShaderDef(Shader shader)
        {
            if (shader == null) return null;

            List<ShaderDef> allDefs = DefDatabase<ShaderDef>.AllDefsListForReading;
            for (int index = 0; index < allDefs.Count; index++)
            {
                ShaderDef candidate = allDefs[index];
                if (candidate != null && candidate.Shader == shader) return candidate;
            }

            return null;
        }

        internal SkeletonAnimatorBase GetAliveAnimator()
        {
            SkeletonAnimatorBase animator = owner.Animator;
            return animator != null && !animator.IsDisposed ? animator : null;
        }

        internal List<TrackState> GetPersistableTracks(in SkeletonDefaults defaults)
        {
            if (!tracksCaptured)
            {
                SkeletonAnimatorBase animator = GetAliveAnimator();
                persistableTracks = animator != null
                    ? SkeletonCompState.CaptureTracksForSave(animator)
                    : FilterSavedTracksForPersistence(State.savedTracks);
                tracksCaptured = true;
            }
            return IsTrivialTracks(persistableTracks, in defaults) ? null : persistableTracks;
        }

        static List<TrackState> FilterSavedTracksForPersistence(List<TrackState> source)
        {
            if (source == null || source.Count == 0) return null;

            List<TrackState> result = null;
            for (int index = 0; index < source.Count; index++)
            {
                TrackState track = source[index];
                if (track == null) continue;

                List<TrackEntry> kept = TrackState.KeepPersistableEntries(track.entries);
                if (kept == null || kept.Count == 0) continue;

                result ??= [];
                result.Add(new TrackState { track = track.track, entries = kept });
            }

            return result;
        }
    }
}
