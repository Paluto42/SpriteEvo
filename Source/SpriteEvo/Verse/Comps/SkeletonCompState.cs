using SpriteEvo.Runtime;
using SpriteEvo.Serialization;
using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace SpriteEvo
{
    internal partial class SkeletonCompState
    {
        internal Action<int, string> completedHandlers;
        internal Action<int, string> eventHandlers;
        internal Action<SkeletonEventData> eventDataHandlers;
        internal Action<ISkeletonPoseContext> poseModifier;

        internal bool loadedVariantExplicit;
        internal bool loadedSkinExplicit;
        internal bool loadedAnimationExplicit;
        internal bool initialVariantResolved;
        internal bool skinExplicitlySet;
        internal bool timeScaleExplicitlySet;
        internal bool skeletonExplicitlyCleared;
        internal SpineSkeletonDef activeSkeletonDef;
        internal string activeVariantId;
        internal string activeSkin;
        internal string activeAnimation;
        internal bool activeLoop = true;
        internal float activeTimeScale = 1f;
        internal bool activeFlipX;
        internal bool lastHorizontalWest;

        internal List<SavedOverlaySkin> activeOverlaySkins;
        internal Dictionary<string, string> activeAttachments;
        internal List<SavedExternalAttachment> activeExternalAttachments;
        internal Dictionary<string, Color> activeSlotColors;
        internal List<TrackState> savedTracks;

        internal Color activeColor = Color.white;
        internal SkeletonRenderEffect activeMapEffect;

        readonly Func<SkeletonAnimatorBase> ensureAnimator;

        internal SkeletonCompState(Func<SkeletonAnimatorBase> ensureAnimator)
        {
            this.ensureAnimator = ensureAnimator;
        }

        internal bool SetAnimation(int track, string animationName, bool loop)
        {
            if (!UnityData.IsInMainThread || track < 0 || string.IsNullOrEmpty(animationName)) return false;

            SkeletonAnimatorBase animator = ensureAnimator();
            if (animator == null || !animator.SetAnimation(track, animationName, loop)) return false;

            if (track == 0)
            {
                activeAnimation = animationName;
                activeLoop = loop;
            }

            return true;
        }

        internal bool SetAnimation(int track, string animationName, bool loop, float mixDuration)
        {
            if (!UnityData.IsInMainThread || track < 0 || string.IsNullOrEmpty(animationName) || !float.IsFinite(mixDuration) || mixDuration < 0f) return false;

            SkeletonAnimatorBase animator = ensureAnimator();
            if (animator == null || !animator.SetAnimation(track, animationName, loop, mixDuration)) return false;

            if (track == 0)
            {
                activeAnimation = animationName;
                activeLoop = loop;
            }

            return true;
        }

        internal bool AddAnimation(int track, string animationName, bool loop, float delay)
        {
            if (!UnityData.IsInMainThread || track < 0 || string.IsNullOrEmpty(animationName) || !float.IsFinite(delay)) return false;

            SkeletonAnimatorBase animator = ensureAnimator();
            return animator != null && animator.AddAnimation(track, animationName, loop, delay);
        }

        internal bool AddAnimation(int track, string animationName, bool loop, float delay, float mixDuration)
        {
            if (!UnityData.IsInMainThread || track < 0 || string.IsNullOrEmpty(animationName) || !float.IsFinite(delay) || !float.IsFinite(mixDuration) || mixDuration < 0f) return false;

            SkeletonAnimatorBase animator = ensureAnimator();
            return animator != null && animator.AddAnimation(track, animationName, loop, delay, mixDuration);
        }

        internal bool SetEmptyAnimation(int track, float mixDuration)
        {
            if (!UnityData.IsInMainThread || track < 0 || !float.IsFinite(mixDuration) || mixDuration < 0f) return false;

            SkeletonAnimatorBase animator = ensureAnimator();
            if (animator == null || !animator.SetEmptyAnimation(track, mixDuration)) return false;

            if (track == 0)
            {
                activeAnimation = null;
                activeLoop = false;
            }

            return true;
        }

        internal bool AddEmptyAnimation(int track, float mixDuration, float delay)
        {
            if (!UnityData.IsInMainThread || track < 0 || !float.IsFinite(mixDuration) || mixDuration < 0f || !float.IsFinite(delay)) return false;

            SkeletonAnimatorBase animator = ensureAnimator();
            return animator != null && animator.AddEmptyAnimation(track, mixDuration, delay);
        }

        internal string GetAnimation(int track, SkeletonAnimatorBase liveAnimator)
        {
            if (!UnityData.IsInMainThread || track < 0) return null;

            if (liveAnimator != null && !liveAnimator.IsDisposed) return liveAnimator.GetAnimation(track);
            if (skeletonExplicitlyCleared || activeSkeletonDef == null) return null;

            if (TryFindSavedCurrentEntry(track, out TrackEntry saved)) return saved.animation;

            return track == 0 ? activeAnimation : null;
        }

        internal bool GetLoop(int track, SkeletonAnimatorBase liveAnimator)
        {
            if (!UnityData.IsInMainThread || track < 0) return false;

            if (liveAnimator != null && !liveAnimator.IsDisposed) return liveAnimator.GetLoop(track);
            if (skeletonExplicitlyCleared || activeSkeletonDef == null) return false;

            if (TryFindSavedCurrentEntry(track, out TrackEntry saved)) return saved.loop;

            return track == 0 && activeLoop;
        }

        internal bool TryFindSavedCurrentEntry(int track, out TrackEntry current)
        {
            return TryFindSavedCurrentEntry(savedTracks, track, out current);
        }

        internal static bool TryFindSavedCurrentEntry(List<TrackState> tracks, int track, out TrackEntry current)
        {
            current = null;
            if (tracks == null) return false;

            for (int index = 0; index < tracks.Count; index++)
            {
                TrackState state = tracks[index];
                if (state == null || state.track != track || state.entries == null) continue;

                for (int entryIndex = 0; entryIndex < state.entries.Count; entryIndex++)
                {
                    TrackEntry entry = state.entries[entryIndex];
                    if (entry != null && entry.part == TrackPart.Current)
                    {
                        current = entry;
                        return true;
                    }
                }
            }
            return false;
        }

        internal bool HasAnimation(string animationName)
        {
            if (!UnityData.IsInMainThread || string.IsNullOrEmpty(animationName)) return false;

            SkeletonAnimatorBase animator = ensureAnimator();
            return animator != null && animator.HasAnimation(animationName);
        }

        internal bool HasSkin(string skinName)
        {
            if (!UnityData.IsInMainThread || string.IsNullOrEmpty(skinName)) return false;

            SkeletonAnimatorBase animator = ensureAnimator();
            return animator != null && animator.HasSkin(skinName);
        }

        internal bool HasSlot(string slotName)
        {
            if (!UnityData.IsInMainThread || string.IsNullOrEmpty(slotName)) return false;

            SkeletonAnimatorBase animator = ensureAnimator();
            return animator != null && animator.HasSlot(slotName);
        }

        internal bool HasAttachment(string slotName, string attachmentName)
        {
            if (!UnityData.IsInMainThread || string.IsNullOrEmpty(slotName) || string.IsNullOrEmpty(attachmentName)) return false;

            SkeletonAnimatorBase animator = ensureAnimator();
            return animator != null && animator.HasAttachment(slotName, attachmentName);
        }

        internal bool TryGetAnimationDuration(string animationName, out float duration)
        {
            duration = 0f;
            if (!UnityData.IsInMainThread || string.IsNullOrEmpty(animationName)) return false;

            SkeletonAnimatorBase animator = ensureAnimator();
            return animator != null && animator.TryGetAnimationDuration(animationName, out duration);
        }

        internal bool TryGetEventTime(string animationName, string eventName, out float time)
        {
            time = 0f;
            if (!UnityData.IsInMainThread || string.IsNullOrEmpty(animationName) || string.IsNullOrEmpty(eventName)) return false;

            SkeletonAnimatorBase animator = ensureAnimator();
            return animator != null && animator.TryGetEventTime(animationName, eventName, out time);
        }

        internal bool SetTrackTimeScale(int track, float timeScale)
        {
            if (!UnityData.IsInMainThread || track < 0 || !float.IsFinite(timeScale) || timeScale < 0f) return false;

            SkeletonAnimatorBase animator = ensureAnimator();
            return animator != null && animator.SetTrackTimeScale(track, timeScale);
        }

        internal bool SetTrackTime(int track, float trackTime)
        {
            if (!UnityData.IsInMainThread || track < 0 || !float.IsFinite(trackTime) || trackTime < 0f) return false;

            SkeletonAnimatorBase animator = ensureAnimator();
            return animator != null && animator.SetTrackTime(track, trackTime);
        }

        internal bool TryGetTrackTime(int track, SkeletonAnimatorBase liveAnimator, out float trackTime)
        {
            trackTime = 0f;
            if (!UnityData.IsInMainThread || track < 0) return false;

            if (liveAnimator != null && !liveAnimator.IsDisposed) return liveAnimator.TryGetTrackTime(track, out trackTime);
            if (skeletonExplicitlyCleared || activeSkeletonDef == null) return false;

            if (TryFindSavedCurrentEntry(track, out TrackEntry saved))
            {
                trackTime = saved.trackTime;
                return true;
            }
            return false;
        }

        internal void SetPoseModifier(Action<ISkeletonPoseContext> modifier, SkeletonAnimatorBase liveAnimator)
        {
            if (!UnityData.IsInMainThread) return;

            poseModifier = modifier;
            if (liveAnimator != null && !liveAnimator.IsDisposed)
            {
                liveAnimator.SetPoseModifier(modifier);
            }
        }

        internal void InvalidatePose(SkeletonAnimatorBase liveAnimator)
        {
            if (!UnityData.IsInMainThread) return;

            if (liveAnimator != null && !liveAnimator.IsDisposed)
            {
                liveAnimator.InvalidatePose();
            }
        }

        internal bool SetTrackAlpha(int track, float alpha)
        {
            if (!UnityData.IsInMainThread || track < 0 || !float.IsFinite(alpha) || alpha < 0f || alpha > 1f) return false;

            SkeletonAnimatorBase animator = ensureAnimator();
            return animator != null && animator.SetTrackAlpha(track, alpha);
        }

        internal bool ClearTrack(int track)
        {
            if (!UnityData.IsInMainThread || track < 0) return false;

            SkeletonAnimatorBase animator = ensureAnimator();
            if (animator == null || !animator.ClearTrack(track)) return false;

            if (track == 0)
            {
                activeAnimation = null;
                activeLoop = false;
            }

            return true;
        }

        internal bool TryGetBoneLocalPosition(string boneName, out Vector2 position)
        {
            position = Vector2.zero;
            if (!UnityData.IsInMainThread || string.IsNullOrEmpty(boneName)) return false;

            SkeletonAnimatorBase animator = ensureAnimator();
            return animator != null && animator.TryGetBoneLocalPosition(boneName, out position);
        }

        internal bool TryGetBoneLocalTransform(string boneName, out SkeletonBoneTransform transform)
        {
            transform = default;
            if (!UnityData.IsInMainThread || string.IsNullOrEmpty(boneName)) return false;

            SkeletonAnimatorBase animator = ensureAnimator();
            return animator != null && animator.TryGetBoneLocalTransform(boneName, out transform);
        }

        internal bool SetSkin(string skinName)
        {
            if (!UnityData.IsInMainThread || string.IsNullOrEmpty(skinName)) return false;

            SkeletonAnimatorBase animator = ensureAnimator();
            if (animator == null || !animator.SetSkin(skinName)) return false;

            activeSkin = skinName;
            skinExplicitlySet = true;
            return true;
        }

        internal bool SetOverlaySkin(string layerKey, string skinName, int order)
        {
            if (!UnityData.IsInMainThread || string.IsNullOrEmpty(layerKey)) return false;

            if (string.IsNullOrEmpty(skinName)) return ClearOverlaySkin(layerKey);

            SkeletonAnimatorBase animator = ensureAnimator();
            if (animator == null || !animator.SetOverlaySkin(layerKey, skinName, order)) return false;

            if (animator.LiveAppearance == null)
            {
                UpsertSavedOverlaySkin(layerKey, skinName, order);
            }
            return true;
        }

        internal bool ClearOverlaySkin(string layerKey)
        {
            if (!UnityData.IsInMainThread || string.IsNullOrEmpty(layerKey)) return false;

            SkeletonAnimatorBase animator = ensureAnimator();
            if (animator == null || !animator.ClearOverlaySkin(layerKey)) return false;

            if (animator.LiveAppearance == null)
            {
                RemoveSavedOverlaySkin(layerKey);
            }
            return true;
        }

        internal string GetOverlaySkin(string layerKey)
        {
            if (string.IsNullOrEmpty(layerKey) || activeOverlaySkins == null) return null;

            for (int index = 0; index < activeOverlaySkins.Count; index++)
            {
                SavedOverlaySkin entry = activeOverlaySkins[index];
                if (entry != null && entry.key == layerKey)
                {
                    return entry.skin;
                }
            }
            return null;
        }

        internal void GetOverlaySkinLayers(List<OverlaySkinLayer> results)
        {
            if (results == null) return;

            results.Clear();
            if (activeOverlaySkins == null) return;

            for (int index = 0; index < activeOverlaySkins.Count; index++)
            {
                SavedOverlaySkin entry = activeOverlaySkins[index];
                if (entry != null && !string.IsNullOrEmpty(entry.key) && !string.IsNullOrEmpty(entry.skin))
                {
                    results.Add(new OverlaySkinLayer(entry.key, entry.skin, entry.order));
                }
            }
        }

        internal bool SetAttachment(string slotName, string attachmentName)
        {
            if (!UnityData.IsInMainThread || string.IsNullOrEmpty(slotName)) return false;

            SkeletonAnimatorBase animator = ensureAnimator();
            if (animator == null || !animator.SetAttachment(slotName, attachmentName)) return false;

            RemoveSavedExternalAttachment(slotName);
            if (animator.LiveAppearance == null)
            {
                (activeAttachments ??= [])[slotName] = attachmentName;
            }
            return true;
        }

        internal bool SetSlotColor(string slotName, Color color)
        {
            if (!UnityData.IsInMainThread || string.IsNullOrEmpty(slotName) || !SkeletonHostUtil.IsFiniteColor(color)) return false;

            SkeletonAnimatorBase animator = ensureAnimator();
            if (animator == null || !animator.SetSlotColor(slotName, color)) return false;

            if (animator.LiveAppearance == null)
            {
                (activeSlotColors ??= [])[slotName] = color;
            }
            return true;
        }

        internal bool ClearSlotColor(string slotName)
        {
            if (!UnityData.IsInMainThread || string.IsNullOrEmpty(slotName)) return false;

            SkeletonAnimatorBase animator = ensureAnimator();
            if (animator == null || !animator.ClearSlotColor(slotName)) return false;

            if (animator.LiveAppearance == null)
            {
                activeSlotColors?.Remove(slotName);
            }
            return true;
        }

        internal bool SetTimeScale(float value)
        {
            if (!UnityData.IsInMainThread || !float.IsFinite(value) || value < 0f) return false;

            SkeletonAnimatorBase animator = ensureAnimator();
            if (animator == null || !animator.SetTimeScale(value)) return false;

            activeTimeScale = value;
            timeScaleExplicitlySet = true;
            return true;
        }

        internal bool SetColor(Color value)
        {
            if (!UnityData.IsInMainThread || !SkeletonHostUtil.IsFiniteColor(value)) return false;

            SkeletonAnimatorBase animator = ensureAnimator();
            if (animator == null || !animator.SetColor(value)) return false;

            activeColor = value;
            return true;
        }

        internal bool SetFlipX(bool value)
        {
            if (!UnityData.IsInMainThread) return false;

            SkeletonAnimatorBase animator = ensureAnimator();
            if (animator == null || !animator.SetFlipX(value)) return false;

            activeFlipX = value;
            return true;
        }

        internal bool SetMapEffect(SkeletonRenderEffect effect)
        {
            if (!UnityData.IsInMainThread) return false;

            activeMapEffect = effect;
            return true;
        }

        internal void ClearMapEffect()
        {
            if (!UnityData.IsInMainThread) return;

            activeMapEffect = SkeletonRenderEffect.None;
        }

        internal void ResetLoadTracking()
        {
            loadedVariantExplicit = false;
            loadedSkinExplicit = false;
            loadedAnimationExplicit = false;
            initialVariantResolved = false;
            skinExplicitlySet = false;
            timeScaleExplicitlySet = false;
        }

        internal void ResolveLoadedVariant(SpineSkeletonDef def, Thing parent, bool hadSavedEntry)
        {
            if (def == null)
            {
                initialVariantResolved = false;
                return;
            }
            if (hadSavedEntry && (loadedVariantExplicit || !def.HasVariants))
            {
                initialVariantResolved = true;
                return;
            }

            // 此时 Pawn 的性别、基因和年龄均已读入，才能确定隐式变体。
            string resolvedVariantId = def.HasVariants ? def.SelectInitialVariant(parent)?.id : null;
            if (!hadSavedEntry)
            {
                ResetStateFromDef(def, resolvedVariantId);
                initialVariantResolved = true;
                return;
            }

            initialVariantResolved = true;
            if (resolvedVariantId == activeVariantId) return;
            activeVariantId = resolvedVariantId;
            SkeletonDefaults resolvedDefaults = SkeletonDefaults.ForVariant(def, resolvedVariantId);
            if (!loadedSkinExplicit) activeSkin = resolvedDefaults.Skin;
            if (!loadedAnimationExplicit)
            {
                activeAnimation = resolvedDefaults.Animation;
                activeLoop = resolvedDefaults.Loop;
            }
            if (!timeScaleExplicitlySet) activeTimeScale = resolvedDefaults.TimeScale;
        }

        internal void AfterLoad(SpineSkeletonDef fallbackDef)
        {
            activeSkeletonDef = skeletonExplicitlyCleared ? null : activeSkeletonDef ?? fallbackDef;
            if (activeSkeletonDef == null)
            {
                activeVariantId = null;
            }
            if (!float.IsFinite(activeTimeScale) || activeTimeScale < 0f) activeTimeScale = 1f;
            if (!SkeletonHostUtil.IsFiniteColor(activeColor))
            {
                activeColor = Color.white;
            }
        }

        internal void ResetStateFromDef(SpineSkeletonDef def)
        {
            ResetStateFromDef(def, null);
        }

        internal void ResetStateFromDef(SpineSkeletonDef def, string variantId)
        {
            ResetLoadTracking();
            SkeletonDefaults defaults = SkeletonDefaults.ForVariant(def, variantId);
            activeVariantId = defaults.VariantId;
            activeSkin = defaults.Skin;
            activeOverlaySkins?.Clear();
            activeAnimation = defaults.Animation;
            activeLoop = defaults.Loop;
            activeTimeScale = defaults.TimeScale;
            activeFlipX = false;
            lastHorizontalWest = false;
            activeColor = Color.white;
            activeAttachments?.Clear();
            activeExternalAttachments?.Clear();
            activeSlotColors?.Clear();
            savedTracks = null;
            activeMapEffect = SkeletonRenderEffect.None;
        }

        // 首次创建动画器前切换变体时，同步刷新未显式覆写的默认外观，并在 preserveTracks=false 时清除待恢复轨道。
        internal void ApplyVariantBeforeCreate(SpineSkeletonDef def, string variantId, bool preserveTracks)
        {
            activeVariantId = variantId;
            initialVariantResolved = true;
            SkeletonDefaults defaults = SkeletonDefaults.ForVariant(def, variantId);
            if (!skinExplicitlySet)
            {
                activeSkin = defaults.Skin;
            }
            if (!timeScaleExplicitlySet)
            {
                activeTimeScale = defaults.TimeScale;
            }
            if (!preserveTracks)
            {
                savedTracks = null;
                activeAnimation = defaults.Animation;
                activeLoop = defaults.Loop;
            }
            else if (savedTracks == null && !loadedAnimationExplicit)
            {
                activeAnimation = defaults.Animation;
                activeLoop = defaults.Loop;
            }
        }

        internal class VariantAppearance
        {
            internal string skin;
            internal bool skinExplicitlySet;
            internal float timeScale;
            internal bool timeScaleExplicitlySet;
            internal Color color;
            internal bool flipX;
            internal bool lastHorizontalWest;
            internal bool targetOwnsLiveAppearance;
            internal List<SavedOverlaySkin> rejectedLayers;
            internal List<KeyValuePair<string, string>> rejectedAttachments;
            internal List<SavedExternalAttachment> rejectedExternal;
            internal List<KeyValuePair<string, Color>> rejectedColors;

            internal VariantAppearance(SkeletonCompState state, SkeletonAnimatorBase previousAnimator)
            {
                SkeletonAppearanceState live = previousAnimator?.LiveAppearance;
                skin = previousAnimator != null && !previousAnimator.IsDisposed ? previousAnimator.CurrentSkin : state.activeSkin;
                skinExplicitlySet = live != null ? live.BaseSkinExplicit : state.skinExplicitlySet;
                timeScale = previousAnimator != null && !previousAnimator.IsDisposed ? previousAnimator.TimeScale : state.activeTimeScale;
                timeScaleExplicitlySet = live != null ? live.TimeScaleExplicit : state.timeScaleExplicitlySet;
                color = previousAnimator != null && !previousAnimator.IsDisposed ? previousAnimator.Color : state.activeColor;
                flipX = previousAnimator != null && !previousAnimator.IsDisposed ? previousAnimator.FlipX : state.activeFlipX;
                lastHorizontalWest = state.lastHorizontalWest;
            }

            internal void ApplyTo(SkeletonCompState state)
            {
                state.activeSkin = skin;
                state.skinExplicitlySet = skinExplicitlySet;
                state.activeTimeScale = timeScale;
                state.timeScaleExplicitlySet = timeScaleExplicitlySet;
                state.activeColor = color;
                state.activeFlipX = flipX;
                state.lastHorizontalWest = lastHorizontalWest;
                if (targetOwnsLiveAppearance)
                {
                    state.activeOverlaySkins?.Clear();
                    state.activeAttachments?.Clear();
                    state.activeSlotColors?.Clear();
                }
                else
                {
                    RemoveRejected(state.activeOverlaySkins, rejectedLayers);
                    RemoveRejected(state.activeAttachments, rejectedAttachments);
                    RemoveRejected(state.activeSlotColors, rejectedColors);
                }
                RemoveRejected(state.activeExternalAttachments, rejectedExternal);
            }

            static void RemoveRejected<T>(ICollection<T> original, List<T> rejected)
            {
                if (rejected == null || original == null) return;
                foreach (T item in rejected)
                {
                    original.Remove(item);
                }
            }
        }

        // 热切换变体时直接以当前活动动画器外观为基准按新模型骨骼拓扑过滤，仅迁移显式覆写的皮肤/倍速与兼容附件、槽位染色。
        internal void FilterAndApplyStateForVariant(
            SkeletonAnimatorBase previousAnimator,
            SkeletonAnimatorBase nextAnimator,
            VariantAppearance prepared)
        {
            if (nextAnimator == null) return;

            SkeletonAppearanceState sourceLive = previousAnimator != null && !previousAnimator.IsDisposed
                ? previousAnimator.LiveAppearance
                : null;
            prepared.targetOwnsLiveAppearance = nextAnimator.LiveAppearance != null;

            if (!prepared.skinExplicitlySet ||
                string.IsNullOrEmpty(prepared.skin) ||
                (nextAnimator.CurrentSkin != prepared.skin && !nextAnimator.SetSkin(prepared.skin)))
            {
                prepared.skin = nextAnimator.CurrentSkin;
                prepared.skinExplicitlySet = false;
            }

            if (sourceLive != null)
            {
                IReadOnlyList<OverlaySkinLayer> liveLayers = sourceLive.OverlaySkinLayers;
                for (int index = 0; index < liveLayers.Count; index++)
                {
                    OverlaySkinLayer layer = liveLayers[index];
                    if (!string.IsNullOrEmpty(layer.Key) && !string.IsNullOrEmpty(layer.Skin))
                    {
                        nextAnimator.SetOverlaySkin(layer.Key, layer.Skin, layer.Order);
                    }
                }
            }
            else if (previousAnimator != null && !previousAnimator.IsDisposed)
            {
                List<OverlaySkinLayer> liveLayers = [];
                previousAnimator.GetOverlaySkinLayers(liveLayers);
                for (int index = 0; index < liveLayers.Count; index++)
                {
                    OverlaySkinLayer layer = liveLayers[index];
                    if (!string.IsNullOrEmpty(layer.Key) && !string.IsNullOrEmpty(layer.Skin))
                    {
                        nextAnimator.SetOverlaySkin(layer.Key, layer.Skin, layer.Order);
                    }
                }
            }
            else if (activeOverlaySkins != null && activeOverlaySkins.Count > 0)
            {
                for (int index = activeOverlaySkins.Count - 1; index >= 0; index--)
                {
                    SavedOverlaySkin entry = activeOverlaySkins[index];
                    if (entry == null ||
                        string.IsNullOrEmpty(entry.key) ||
                        string.IsNullOrEmpty(entry.skin) ||
                        !nextAnimator.SetOverlaySkin(entry.key, entry.skin, entry.order))
                    {
                        (prepared.rejectedLayers ??= []).Add(entry);
                    }
                }
            }

            if (prepared.timeScaleExplicitlySet)
            {
                if (Math.Abs(nextAnimator.TimeScale - prepared.timeScale) > 0.0001f)
                {
                    nextAnimator.SetTimeScale(prepared.timeScale);
                }
            }
            else
            {
                prepared.timeScale = nextAnimator.TimeScale;
            }

            nextAnimator.SetFlipX(prepared.flipX);
            nextAnimator.SetColor(prepared.color);

            if (sourceLive != null)
            {
                foreach (KeyValuePair<string, string> pair in sourceLive.AttachmentOverrides)
                {
                    nextAnimator.SetAttachment(pair.Key, pair.Value);
                }
            }
            else if (activeAttachments != null && activeAttachments.Count > 0)
            {
                foreach (KeyValuePair<string, string> pair in activeAttachments)
                {
                    if (!nextAnimator.SetAttachment(pair.Key, pair.Value))
                    {
                        (prepared.rejectedAttachments ??= []).Add(pair);
                    }
                }
            }

            ApplySavedExternalAttachmentsForVariant(previousAnimator, nextAnimator, prepared);

            if (sourceLive != null)
            {
                foreach (KeyValuePair<string, Color?> pair in sourceLive.SlotColorOverrides)
                {
                    if (pair.Value.HasValue && SkeletonHostUtil.IsFiniteColor(pair.Value.Value))
                    {
                        nextAnimator.SetSlotColor(pair.Key, pair.Value.Value);
                    }
                }
            }
            else if (activeSlotColors != null && activeSlotColors.Count > 0)
            {
                foreach (KeyValuePair<string, Color> pair in activeSlotColors)
                {
                    if (!SkeletonHostUtil.IsFiniteColor(pair.Value) || !nextAnimator.SetSlotColor(pair.Key, pair.Value))
                    {
                        (prepared.rejectedColors ??= []).Add(pair);
                    }
                }
            }

            if (poseModifier != null)
            {
                nextAnimator.SetPoseModifier(poseModifier);
            }

            nextAnimator.SyncExplicitAppearanceFlags(prepared.skinExplicitlySet, prepared.timeScaleExplicitlySet);
        }

        internal static void MigrateTracks(SkeletonAnimatorBase source, SkeletonAnimatorBase target, SkeletonDefBase def, string variantId)
        {
            if (source == null || target == null) return;

            List<int> tracks = [];
            List<TrackEntry> readBuffer = [];
            List<TrackEntry> resolvedBuffer = [];
            bool primaryTrackRestored = false;
            source.GetActiveTrackIndices(tracks);
            for (int cursor = 0; cursor < tracks.Count; cursor++)
            {
                int track = tracks[cursor];
                readBuffer.Clear();
                resolvedBuffer.Clear();
                source.ReadTrack(track, readBuffer);
                if (readBuffer.Count == 0) continue;

                // 0 号主轨先选定目标面，确保后续 HasAnimation / TryGetAnimationDuration / RestoreTrack 命中同一面实例。
                if (track == 0)
                {
                    for (int index = 0; index < readBuffer.Count; index++)
                    {
                        TrackEntry candidate = readBuffer[index];
                        if (candidate != null && candidate.part == TrackPart.Current)
                        {
                            target.PreparePrimaryTrackFace(candidate.animation);
                            break;
                        }
                    }
                }

                bool hasCurrent = SkeletonAnimatorBase.NormalizeTrackEntries(
                    readBuffer,
                    resolvedBuffer,
                    null,
                    target.HasAnimation,
                    source.TryGetAnimationDuration,
                    target.TryGetAnimationDuration,
                    true,
                    out _);

                if (hasCurrent && target.RestoreTrack(track, resolvedBuffer, true) && track == 0)
                {
                    primaryTrackRestored = true;
                }
            }

            // 仅在 0 号主轨未成功迁移时才回退默认待机，不覆盖已恢复的显式空动画与后续排队动作。
            if (!primaryTrackRestored)
            {
                SkeletonDefaults defaults = SkeletonDefaults.ForVariant(def, variantId);
                target.SetAnimation(0, defaults.Animation, defaults.Loop);
            }
        }

        internal void ApplySavedState(
            SkeletonAnimatorBase animator,
            SpineSkeletonDef def,
            out bool restoredFromSave)
        {
            restoredFromSave = false;
            if (animator == null) return;

            if (!string.IsNullOrEmpty(activeSkin) &&
                animator.CurrentSkin != activeSkin)
            {
                animator.SetSkin(activeSkin);
            }

            if (activeOverlaySkins != null)
            {
                for (int index = 0; index < activeOverlaySkins.Count; index++)
                {
                    SavedOverlaySkin entry = activeOverlaySkins[index];
                    if (entry != null && !string.IsNullOrEmpty(entry.key) && !string.IsNullOrEmpty(entry.skin))
                    {
                        animator.SetOverlaySkin(entry.key, entry.skin, entry.order);
                    }
                }
            }

            if (Math.Abs(animator.TimeScale - activeTimeScale) > 0.0001f)
            {
                animator.SetTimeScale(activeTimeScale);
            }

            animator.SetFlipX(activeFlipX);
            animator.SetColor(activeColor);

            if (activeAttachments != null)
            {
                foreach (KeyValuePair<string, string> pair in activeAttachments)
                {
                    animator.SetAttachment(pair.Key, pair.Value);
                }
            }

            ApplySavedExternalAttachmentsOnLoad(animator);

            if (activeSlotColors != null)
            {
                foreach (KeyValuePair<string, Color> pair in activeSlotColors)
                {
                    if (SkeletonHostUtil.IsFiniteColor(pair.Value))
                    {
                        animator.SetSlotColor(pair.Key, pair.Value);
                    }
                }
            }

            if (poseModifier != null)
            {
                animator.SetPoseModifier(poseModifier);
            }

            animator.SyncExplicitAppearanceFlags(skinExplicitlySet, timeScaleExplicitlySet);
            if (animator.LiveAppearance != null)
            {
                // 活动期间外观交由动画器单份维护，避免与组件影子集合分裂；离场或存盘时按需回采。
                activeOverlaySkins?.Clear();
                activeAttachments?.Clear();
                activeSlotColors?.Clear();
            }

            bool trackZeroPresent = false;
            if (savedTracks != null)
            {
                string defName = def != null ? def.defName : "<unknown>";
                bool trackZeroRestored = false;
                for (int index = 0; index < savedTracks.Count; index++)
                {
                    TrackState track = savedTracks[index];
                    bool restored = track?.entries != null && track.entries.Count > 0 && animator.RestoreTrack(track.track, track.entries, true);
                    if (!restored)
                    {
                        Log.Warning($"[SpriteEvo] Failed to restore track {track?.track} on '{defName}'; verify animation names in skeleton.");
                    }

                    if (track != null && track.track == 0)
                    {
                        trackZeroPresent = true;
                        trackZeroRestored = restored;
                    }
                }

                if (trackZeroPresent && !trackZeroRestored)
                {
                    SkeletonDefaults defaults = SkeletonDefaults.ForVariant(def, activeVariantId);
                    animator.SetAnimation(0, defaults.Animation, defaults.Loop);
                }

                savedTracks = null;
                restoredFromSave = trackZeroPresent && trackZeroRestored;
            }

            if (trackZeroPresent) return;
            if (string.IsNullOrEmpty(activeAnimation))
            {
                animator.ClearTrack(0);
            }
            else if (animator.CurrentAnimation != activeAnimation || animator.CurrentLoop != activeLoop)
            {
                animator.SetAnimation(activeAnimation, activeLoop);
            }
        }

        // 无副作用读取当前所有活动轨道并剔除 MixingFrom，供存档与退场快照共用。
        internal static List<TrackState> CaptureTracksForSave(SkeletonAnimatorBase animator)
        {
            if (animator == null || animator.IsDisposed) return null;

            List<int> activeTracks = [];
            List<TrackEntry> readBuffer = [];
            List<TrackState> result = null;
            animator.GetActiveTrackIndices(activeTracks);

            for (int index = 0; index < activeTracks.Count; index++)
            {
                int trackIndex = activeTracks[index];
                if (trackIndex < 0) continue;

                animator.ReadTrack(trackIndex, readBuffer);
                if (readBuffer.Count == 0) continue;

                List<TrackEntry> kept = TrackState.KeepPersistableEntries(readBuffer);
                if (kept == null || kept.Count == 0) continue;

                result ??= [];
                result.Add(new TrackState { track = trackIndex, entries = kept });
            }

            return result;
        }

        internal void SaveFromAnimator(SkeletonAnimatorBase animator)
        {
            if (animator == null || animator.IsDisposed) return;

            activeAnimation = animator.CurrentAnimation;
            activeLoop = animator.CurrentLoop;
            savedTracks = CaptureTracksForSave(animator);
            CaptureAppearanceFromAnimator(animator);
        }

        internal void CaptureAppearanceFromAnimator(SkeletonAnimatorBase animator)
        {
            if (animator == null || animator.IsDisposed) return;

            activeSkin = animator.CurrentSkin;
            activeTimeScale = animator.TimeScale;
            activeColor = animator.Color;
            activeFlipX = animator.FlipX;

            SkeletonAppearanceState live = animator.LiveAppearance;
            if (live != null)
            {
                skinExplicitlySet = live.BaseSkinExplicit;
                timeScaleExplicitlySet = live.TimeScaleExplicit;

                activeOverlaySkins?.Clear();
                IReadOnlyList<OverlaySkinLayer> liveLayers = live.OverlaySkinLayers;
                for (int index = 0; index < liveLayers.Count; index++)
                {
                    OverlaySkinLayer layer = liveLayers[index];
                    if (!string.IsNullOrEmpty(layer.Key) && !string.IsNullOrEmpty(layer.Skin))
                    {
                        UpsertSavedOverlaySkin(layer.Key, layer.Skin, layer.Order);
                    }
                }

                activeAttachments?.Clear();
                foreach (KeyValuePair<string, string> pair in live.AttachmentOverrides)
                {
                    if (!string.IsNullOrEmpty(pair.Key))
                    {
                        (activeAttachments ??= [])[pair.Key] = pair.Value;
                    }
                }

                activeSlotColors?.Clear();
                foreach (KeyValuePair<string, Color?> pair in live.SlotColorOverrides)
                {
                    if (!string.IsNullOrEmpty(pair.Key) && pair.Value.HasValue && SkeletonHostUtil.IsFiniteColor(pair.Value.Value))
                    {
                        (activeSlotColors ??= [])[pair.Key] = pair.Value.Value;
                    }
                }

                PruneStaleSavedExternalAttachments(animator);
                return;
            }

            List<OverlaySkinLayer> fallbackLayers = [];
            animator.GetOverlaySkinLayers(fallbackLayers);
            activeOverlaySkins?.Clear();
            for (int index = 0; index < fallbackLayers.Count; index++)
            {
                OverlaySkinLayer layer = fallbackLayers[index];
                if (!string.IsNullOrEmpty(layer.Key) && !string.IsNullOrEmpty(layer.Skin))
                {
                    UpsertSavedOverlaySkin(layer.Key, layer.Skin, layer.Order);
                }
            }
        }

        internal void UpsertSavedOverlaySkin(string layerKey, string skinName, int order)
        {
            activeOverlaySkins ??= [];
            RemoveSavedOverlaySkin(layerKey);
            SavedOverlaySkin next = new() { key = layerKey, skin = skinName, order = order };
            int insertIndex = 0;
            while (insertIndex < activeOverlaySkins.Count &&
                SkeletonAppearanceState.CompareOverlayLayerOrder(activeOverlaySkins[insertIndex].order, activeOverlaySkins[insertIndex].key, order, layerKey) <= 0)
            {
                insertIndex++;
            }
            activeOverlaySkins.Insert(insertIndex, next);
        }

        void RemoveSavedOverlaySkin(string layerKey)
        {
            if (activeOverlaySkins == null) return;

            for (int index = activeOverlaySkins.Count - 1; index >= 0; index--)
            {
                SavedOverlaySkin entry = activeOverlaySkins[index];
                if (entry != null && entry.key == layerKey)
                {
                    activeOverlaySkins.RemoveAt(index);
                }
            }
        }
    }
}
