using System;
using System.Collections.Generic;
using UnityEngine;

namespace SpriteEvo.Runtime
{
    public partial class SkeletonAppearanceState
    {
        readonly List<string> derivedOverlaySkins = [];
        readonly List<OverlaySkinLayer> overlaySkinLayers = [];
        readonly List<OverlaySkinLayer> tmpTargetOverlayLayers = [];
        readonly Dictionary<string, string> attachmentOverrides = [];
        readonly Dictionary<string, Color?> slotColorOverrides = [];

        public string BaseSkin;
        public float TimeScale = 1f;
        public Color Color = Color.white;
        public bool FlipX;
        public int Version;
        internal bool BaseSkinExplicit;
        internal bool TimeScaleExplicit;

        public IReadOnlyList<string> DerivedOverlaySkins => derivedOverlaySkins;

        public IReadOnlyList<OverlaySkinLayer> OverlaySkinLayers => overlaySkinLayers;

        internal IReadOnlyDictionary<string, string> AttachmentOverrides => attachmentOverrides;

        internal IReadOnlyDictionary<string, Color?> SlotColorOverrides => slotColorOverrides;

        internal bool HasActiveSlotColors
        {
            get
            {
                foreach (KeyValuePair<string, Color?> pair in slotColorOverrides)
                {
                    if (pair.Value.HasValue) return true;
                }
                return false;
            }
        }

        public void InitializeFrom(ISkeletonInstance instance)
        {
            if (instance == null) return;

            BaseSkin = instance.CurrentSkin;
            instance.GetDerivedOverlaySkins(derivedOverlaySkins);
            instance.GetOverlaySkinLayers(overlaySkinLayers);
            TimeScale = instance.TimeScale;
            Color = instance.Color;
            FlipX = instance.FlipX;
            BaseSkinExplicit = false;
            TimeScaleExplicit = false;
        }

        public void SetDerivedOverlaySkins(IReadOnlyList<string> skins)
        {
            derivedOverlaySkins.Clear();
            if (skins != null)
            {
                for (int index = 0; index < skins.Count; index++)
                {
                    if (!string.IsNullOrEmpty(skins[index]))
                    {
                        derivedOverlaySkins.Add(skins[index]);
                    }
                }
            }
            Version++;
        }

        public bool SetOverlaySkin(string layerKey, string skinName, int order)
        {
            if (string.IsNullOrEmpty(layerKey)) return false;

            if (string.IsNullOrEmpty(skinName)) return ClearOverlaySkin(layerKey);

            if (!UpsertOverlayLayer(overlaySkinLayers, layerKey, skinName, order)) return true;

            Version++;
            return true;
        }

        public bool ClearOverlaySkin(string layerKey)
        {
            if (string.IsNullOrEmpty(layerKey)) return false;

            if (RemoveOverlayLayer(overlaySkinLayers, layerKey))
            {
                Version++;
            }
            return true;
        }

        public string GetOverlaySkin(string layerKey)
        {
            return FindOverlaySkin(overlaySkinLayers, layerKey);
        }

        public void GetOverlaySkinLayers(List<OverlaySkinLayer> results)
        {
            CopyOverlayLayers(overlaySkinLayers, results);
        }

        public void SetAttachment(string slotName, string attachmentName)
        {
            RemoveExternalAttachmentOverride(slotName);
            clearedExternalSlots?.Remove(slotName);
            attachmentOverrides[slotName] = attachmentName;
            Version++;
        }

        public void SetSlotColor(string slotName, Color color)
        {
            if (slotColorOverrides.TryGetValue(slotName, out Color? existing) &&
                existing.HasValue &&
                existing.Value.Equals(color))
            {
                return;
            }
            slotColorOverrides[slotName] = color;
            Version++;
        }

        public void ClearSlotColor(string slotName)
        {
            if (slotColorOverrides.TryGetValue(slotName, out Color? existing) && !existing.HasValue)
            {
                return;
            }
            slotColorOverrides[slotName] = null;
            Version++;
        }

        public void ApplyTo(ISkeletonInstance target)
        {
            ArgumentNullException.ThrowIfNull(target);

            if (!string.IsNullOrEmpty(BaseSkin) && !target.SetSkin(BaseSkin))
            {
                (target as IAppearanceResettableInstance)?.ResetBaseSkinToDefault();
            }
            target.SetDerivedOverlaySkins(derivedOverlaySkins);
            SyncOverlayLayersTo(target);
            target.SetTimeScale(TimeScale);
            target.SetColor(Color);
            target.SetFlipX(FlipX);

            foreach (KeyValuePair<string, string> pair in attachmentOverrides)
            {
                if (!target.SetAttachment(pair.Key, pair.Value))
                {
                    // 目标面不支持该附件时清掉该槽旧覆写（含旧普通/外借附件），回退资产默认附件。
                    target.ClearExternalAttachment(pair.Key);
                    (target as IAppearanceResettableInstance)?.ClearAttachmentOverride(pair.Key);
                }
            }

            ApplyExternalAttachmentsTo(target);

            foreach (KeyValuePair<string, Color?> pair in slotColorOverrides)
            {
                if (pair.Value.HasValue)
                {
                    target.SetSlotColor(pair.Key, pair.Value.Value);
                }
                else
                {
                    target.ClearSlotColor(pair.Key);
                }
            }
        }

        public void ClearAttachmentOverrides()
        {
            bool changed = false;
            if (attachmentOverrides.Count > 0)
            {
                attachmentOverrides.Clear();
                changed = true;
            }
            if (ClearAllExternalAttachmentOverrides())
            {
                changed = true;
            }
            if (changed)
            {
                Version++;
            }
        }

        public void Clear()
        {
            derivedOverlaySkins.Clear();
            overlaySkinLayers.Clear();
            attachmentOverrides.Clear();
            DisposeExternalAttachments();
            slotColorOverrides.Clear();
            BaseSkinExplicit = false;
            TimeScaleExplicit = false;
        }

        void SyncOverlayLayersTo(ISkeletonInstance target)
        {
            tmpTargetOverlayLayers.Clear();
            target.GetOverlaySkinLayers(tmpTargetOverlayLayers);
            for (int index = 0; index < tmpTargetOverlayLayers.Count; index++)
            {
                if (FindOverlayLayerIndex(overlaySkinLayers, tmpTargetOverlayLayers[index].Key) < 0)
                {
                    target.ClearOverlaySkin(tmpTargetOverlayLayers[index].Key);
                }
            }
            tmpTargetOverlayLayers.Clear();

            for (int index = 0; index < overlaySkinLayers.Count; index++)
            {
                OverlaySkinLayer layer = overlaySkinLayers[index];
                if (!target.SetOverlaySkin(layer.Key, layer.Skin, layer.Order))
                {
                    target.ClearOverlaySkin(layer.Key);
                }
            }
        }

        public static bool UpsertOverlayLayer(List<OverlaySkinLayer> layers, string layerKey, string skinName, int order)
        {
            int existingIndex = FindOverlayLayerIndex(layers, layerKey);
            if (existingIndex >= 0)
            {
                OverlaySkinLayer existing = layers[existingIndex];
                if (existing.Skin == skinName && existing.Order == order)
                {
                    return false;
                }
                layers.RemoveAt(existingIndex);
            }

            OverlaySkinLayer next = new(layerKey, skinName, order);
            int insertIndex = 0;
            while (insertIndex < layers.Count && CompareOverlayLayer(layers[insertIndex], in next) <= 0)
            {
                insertIndex++;
            }
            layers.Insert(insertIndex, next);
            return true;
        }

        public static bool RemoveOverlayLayer(List<OverlaySkinLayer> layers, string layerKey)
        {
            int index = FindOverlayLayerIndex(layers, layerKey);
            if (index < 0) return false;

            layers.RemoveAt(index);
            return true;
        }

        public static string FindOverlaySkin(List<OverlaySkinLayer> layers, string layerKey)
        {
            int index = FindOverlayLayerIndex(layers, layerKey);
            return index >= 0 ? layers[index].Skin : null;
        }

        public static void CopyOverlayLayers(List<OverlaySkinLayer> source, List<OverlaySkinLayer> destination)
        {
            if (destination == null) return;

            destination.Clear();
            destination.AddRange(source);
        }

        static int FindOverlayLayerIndex(List<OverlaySkinLayer> layers, string layerKey)
        {
            if (string.IsNullOrEmpty(layerKey)) return -1;

            for (int index = 0; index < layers.Count; index++)
            {
                if (layers[index].Key == layerKey) return index;
            }
            return -1;
        }

        public static int CompareOverlayLayerOrder(int leftOrder, string leftKey, int rightOrder, string rightKey)
        {
            int orderDiff = leftOrder.CompareTo(rightOrder);
            return orderDiff != 0 ? orderDiff : string.CompareOrdinal(leftKey, rightKey);
        }

        static int CompareOverlayLayer(in OverlaySkinLayer left, in OverlaySkinLayer right)
        {
            return CompareOverlayLayerOrder(left.Order, left.Key, right.Order, right.Key);
        }
    }
}
