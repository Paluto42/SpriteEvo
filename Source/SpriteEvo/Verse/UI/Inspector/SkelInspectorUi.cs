using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace SpriteEvo.UI
{
    internal static class SkelInspectorUi
    {
        readonly struct TruncationKey : IEquatable<TruncationKey>
        {
            public readonly string Text;
            public readonly int WidthBucket;
            public readonly GameFont Font;

            public TruncationKey(string text, int widthBucket, GameFont font)
            {
                Text = text;
                WidthBucket = widthBucket;
                Font = font;
            }

            public bool Equals(TruncationKey other) =>
                WidthBucket == other.WidthBucket &&
                Font == other.Font &&
                string.Equals(Text, other.Text, StringComparison.Ordinal);

            public override bool Equals(object obj) => obj is TruncationKey other && Equals(other);

            public override int GetHashCode() => HashCode.Combine(Text, WidthBucket, Font);
        }

        const int MaxTruncationCacheEntries = 512;
        static readonly Dictionary<TruncationKey, string> truncationCache = new(128);
        public static readonly Color PanelBg = new(0.165f, 0.169f, 0.173f, 1f);
        public static readonly Color PanelBorder = new(1f, 1f, 1f, 0.16f);
        public static readonly Color CardBg = new(1f, 1f, 1f, 0.045f);
        public static readonly Color WellBg = new(0f, 0f, 0f, 0.24f);
        public static readonly Color HeaderBg = new(1f, 1f, 1f, 0.08f);
        public static readonly Color HeaderHoverBg = new(1f, 1f, 1f, 0.13f);
        public static readonly Color DividerColor = new(1f, 1f, 1f, 0.10f);

        public static readonly Color ControlBg = new(1f, 1f, 1f, 0.09f);
        public static readonly Color ControlHoverBg = new(1f, 1f, 1f, 0.16f);
        public static readonly Color ControlActiveBg = new(1f, 1f, 1f, 0.24f);
        public static readonly Color ControlActiveBorder = new(1f, 1f, 1f, 0.36f);
        public static readonly Color ControlDisabledBg = new(1f, 1f, 1f, 0.03f);
        public static readonly Color ControlBorder = new(1f, 1f, 1f, 0.16f);

        public static readonly Color TextPrimary = new(0.94f, 0.94f, 0.94f, 1f);
        public static readonly Color TextSecondary = new(0.74f, 0.75f, 0.76f, 1f);
        public static readonly Color TextMuted = new(0.56f, 0.58f, 0.60f, 1f);

        public static readonly Color AccentBlue = new(0.86f, 0.87f, 0.89f, 1f);
        public static readonly Color AccentPlay = new(0.36f, 0.37f, 0.39f, 1f);
        public static readonly Color AccentEvent = new(0.78f, 0.68f, 0.38f, 1f);
        public static readonly Color AccentWarn = new(0.46f, 0.36f, 0.22f, 1f);

        public static readonly Color BoneBadge = new(0.28f, 0.31f, 0.34f, 1f);
        public static readonly Color SlotBadge = new(0.26f, 0.33f, 0.29f, 1f);
        public static readonly Color SlotEmptyBadge = new(0.23f, 0.24f, 0.25f, 0.90f);
        public static readonly Color SkinBadge = new(0.32f, 0.28f, 0.34f, 1f);
        public static readonly Color MeshBadge = new(0.28f, 0.30f, 0.33f, 1f);
        public static readonly Color ClipBadge = new(0.36f, 0.28f, 0.26f, 1f);
        public static readonly Color PhysicsBadge = new(0.29f, 0.30f, 0.34f, 1f);

        public static readonly Color RowSelectedBg = new(1f, 1f, 1f, 0.16f);
        public static readonly Color RowHoverBg = new(1f, 1f, 1f, 0.07f);
        public static readonly Color RowStripeBg = new(1f, 1f, 1f, 0.03f);
        public static readonly Color SegmentHeaderBg = new(1f, 1f, 1f, 0.09f);

        public static void DrawPanel(Rect rect)
        {
            Widgets.DrawMenuSection(rect);
        }

        public static void DrawCard(Rect rect)
        {
            Widgets.DrawBoxSolid(rect, CardBg);
        }

        public static void DrawWell(Rect rect)
        {
            Widgets.DrawBoxSolid(rect, WellBg);
        }

        public static float DrawSectionHeader(float x, float y, float width, string title, string rightBadge)
        {
            const float height = 24f;
            Rect rect = new(x, y, width, height);
            Widgets.DrawBoxSolid(rect, HeaderBg);

            float badgeWidth = string.IsNullOrEmpty(rightBadge) ? 0f : Mathf.Min(170f, width * 0.48f);
            Text.Font = GameFont.Small;
            DrawTruncatedLabel(new Rect(rect.x + 8f, rect.y, rect.width - badgeWidth - 14f, rect.height), title, Color.white, TextAnchor.MiddleLeft);

            if (!string.IsNullOrEmpty(rightBadge))
            {
                Text.Font = GameFont.Tiny;
                DrawTruncatedLabel(new Rect(rect.xMax - badgeWidth - 6f, rect.y, badgeWidth, rect.height), rightBadge, TextSecondary, TextAnchor.MiddleRight);
                Text.Font = GameFont.Small;
            }

            return y + height + 4f;
        }

        public static bool DrawFoldoutHeader(float x, ref float y, float width, string title, string rightBadge, ref bool expanded)
        {
            const float height = 24f;
            Rect rect = new(x, y, width, height);
            bool hovered = Mouse.IsOver(rect);
            Widgets.DrawBoxSolid(rect, hovered ? HeaderHoverBg : HeaderBg);

            float badgeWidth = string.IsNullOrEmpty(rightBadge) ? 0f : Mathf.Min(150f, width * 0.44f);
            Text.Font = GameFont.Tiny;
            Text.Anchor = TextAnchor.MiddleCenter;
            GUI.color = TextSecondary;
            Widgets.Label(new Rect(rect.x + 3f, rect.y, 14f, rect.height), expanded ? "▾" : "▸");

            Text.Font = GameFont.Small;
            DrawTruncatedLabel(new Rect(rect.x + 18f, rect.y, rect.width - badgeWidth - 24f, rect.height), title, Color.white, TextAnchor.MiddleLeft);

            if (!string.IsNullOrEmpty(rightBadge))
            {
                Text.Font = GameFont.Tiny;
                DrawTruncatedLabel(new Rect(rect.xMax - badgeWidth - 6f, rect.y, badgeWidth, rect.height), rightBadge, TextSecondary, TextAnchor.MiddleRight);
            }

            GUI.color = Color.white;
            Text.Anchor = TextAnchor.UpperLeft;
            Text.Font = GameFont.Small;

            if (Widgets.ButtonInvisible(rect))
            {
                expanded = !expanded;
            }

            y += height + 4f;
            return expanded;
        }

        public static bool DrawTab(Rect rect, string label, bool selected)
        {
            bool hovered = Mouse.IsOver(rect);
            Color bg = selected ? HeaderBg : (hovered ? CardBg : WellBg);
            Widgets.DrawBoxSolid(rect, bg);
            if (selected)
            {
                Widgets.DrawBoxSolid(new Rect(rect.x, rect.yMax - 2f, rect.width, 2f), AccentBlue);
            }

            Text.Font = GameFont.Tiny;
            DrawTruncatedLabel(rect.ContractedBy(3f, 0f), label, selected ? Color.white : TextSecondary, TextAnchor.MiddleCenter);
            Text.Font = GameFont.Small;
            return Widgets.ButtonInvisible(rect);
        }

        public static bool DrawSegmentButton(Rect rect, string label, bool selected, bool enabled)
        {
            bool hovered = enabled && Mouse.IsOver(rect);
            Color bg = !enabled
                ? ControlDisabledBg
                : (selected ? ControlActiveBg : (hovered ? ControlHoverBg : Color.clear));
            if (bg.a > 0.001f)
            {
                Widgets.DrawBoxSolid(rect, bg);
            }

            Text.Font = GameFont.Tiny;
            DrawTruncatedLabel(rect.ContractedBy(2f, 0f), label, !enabled ? TextMuted : (selected ? Color.white : TextSecondary), TextAnchor.MiddleCenter);
            Text.Font = GameFont.Small;
            return enabled && Widgets.ButtonInvisible(rect);
        }

        public static bool DrawFlatButton(Rect rect, string label, bool active, bool enabled)
        {
            bool hovered = enabled && Mouse.IsOver(rect);
            Color bg = !enabled
                ? ControlDisabledBg
                : (active ? ControlActiveBg : (hovered ? ControlHoverBg : ControlBg));
            Color border = active && enabled ? ControlActiveBorder : ControlBorder;
            Widgets.DrawBoxSolidWithOutline(rect, bg, border);

            Text.Font = GameFont.Tiny;
            DrawTruncatedLabel(rect.ContractedBy(3f, 0f), label, !enabled ? TextMuted : (active ? Color.white : TextPrimary), TextAnchor.MiddleCenter);
            Text.Font = GameFont.Small;
            return enabled && Widgets.ButtonInvisible(rect);
        }

        public static bool DrawFlatIconButton(Rect rect, Texture2D icon, string label, bool active, bool enabled)
        {
            bool hovered = enabled && Mouse.IsOver(rect);
            Color bg = !enabled
                ? ControlDisabledBg
                : (active ? ControlActiveBg : (hovered ? ControlHoverBg : ControlBg));
            Color border = active && enabled ? ControlActiveBorder : ControlBorder;
            Widgets.DrawBoxSolidWithOutline(rect, bg, border);

            Color contentColor = !enabled ? TextMuted : (active ? Color.white : TextPrimary);
            bool hasIcon = icon != null;
            bool hasLabel = !string.IsNullOrEmpty(label);

            Text.Font = GameFont.Tiny;
            if (hasIcon && (!hasLabel || rect.width < 52f))
            {
                float iconSize = Mathf.Min(14f, rect.height - 6f);
                Rect iconRect = new(rect.center.x - (iconSize * 0.5f), rect.center.y - (iconSize * 0.5f), iconSize, iconSize);
                Color prevColor = GUI.color;
                GUI.color = contentColor;
                GUI.DrawTexture(iconRect, icon, ScaleMode.ScaleToFit);
                GUI.color = prevColor;
            }
            else if (hasIcon && hasLabel)
            {
                const float iconSize = 13f;
                const float gap = 4f;
                float textW = Mathf.Min(Text.CalcSize(label).x + 2f, Mathf.Max(0f, rect.width - iconSize - gap - 8f));
                float totalW = iconSize + gap + textW;
                float startX = rect.center.x - (totalW * 0.5f);
                Rect iconRect = new(startX, rect.center.y - (iconSize * 0.5f), iconSize, iconSize);
                Color prevColor = GUI.color;
                GUI.color = contentColor;
                GUI.DrawTexture(iconRect, icon, ScaleMode.ScaleToFit);
                GUI.color = prevColor;
                DrawTruncatedLabel(new Rect(iconRect.xMax + gap, rect.y, textW, rect.height), label, contentColor, TextAnchor.MiddleLeft);
            }
            else if (hasLabel)
            {
                DrawTruncatedLabel(rect.ContractedBy(3f, 0f), label, contentColor, TextAnchor.MiddleCenter);
            }

            Text.Font = GameFont.Small;
            return enabled && Widgets.ButtonInvisible(rect);
        }

        public static bool DrawDropdownButton(Rect rect, string valueText, bool enabled)
        {
            bool hovered = enabled && Mouse.IsOver(rect);
            Widgets.DrawBoxSolidWithOutline(rect, !enabled ? ControlDisabledBg : (hovered ? ControlHoverBg : ControlBg), ControlBorder);

            Text.Font = GameFont.Tiny;
            DrawTruncatedLabel(
                new Rect(rect.x + 6f, rect.y, Mathf.Max(8f, rect.width - 20f), rect.height),
                valueText,
                enabled ? TextPrimary : TextMuted,
                TextAnchor.MiddleLeft);

            Text.Anchor = TextAnchor.MiddleCenter;
            GUI.color = enabled ? TextSecondary : TextMuted;
            Widgets.Label(new Rect(rect.xMax - 15f, rect.y, 13f, rect.height), "▾");
            GUI.color = Color.white;
            Text.Anchor = TextAnchor.UpperLeft;
            Text.Font = GameFont.Small;
            return enabled && Widgets.ButtonInvisible(rect);
        }

        public static bool DrawCompactToggle(Rect rect, string label, ref bool value)
        {
            bool hovered = Mouse.IsOver(rect);
            Rect boxRect = new(rect.x, rect.y + ((rect.height - 13f) * 0.5f), 13f, 13f);
            Widgets.DrawBoxSolid(boxRect, value ? ControlActiveBg : (hovered ? ControlHoverBg : ControlBg));

            if (value)
            {
                Widgets.DrawBoxSolid(boxRect.ContractedBy(3f), Color.white);
            }

            if (!string.IsNullOrEmpty(label))
            {
                Text.Font = GameFont.Tiny;
                DrawTruncatedLabel(
                    new Rect(boxRect.xMax + 5f, rect.y, Mathf.Max(8f, rect.xMax - boxRect.xMax - 5f), rect.height),
                    label,
                    value ? TextPrimary : TextSecondary,
                    TextAnchor.MiddleLeft);
                Text.Font = GameFont.Small;
            }

            if (Widgets.ButtonInvisible(rect))
            {
                value = !value;
                return true;
            }
            return false;
        }

        public static void DrawMicroBadge(Rect rect, string code, Color bg)
        {
            Widgets.DrawBoxSolid(rect, bg);
            Text.Font = GameFont.Tiny;
            Text.Anchor = TextAnchor.MiddleCenter;
            GUI.color = Color.white;
            bool prevWrap = Text.WordWrap;
            Text.WordWrap = false;
            Widgets.Label(rect, code);
            Text.WordWrap = prevWrap;
            GUI.color = Color.white;
            Text.Anchor = TextAnchor.UpperLeft;
            Text.Font = GameFont.Small;
        }

        public static float DrawNativeSlider(Rect rect, float value, float min, float max)
        {
            return Widgets.HorizontalSlider(rect, value, min, max, true);
        }

        public static void DrawKeyValueRow(ref float y, float width, float labelWidth, string label, string value)
        {
            float valX = labelWidth + 6f;
            float valW = Mathf.Max(20f, width - valX - 2f);
            Text.Font = GameFont.Tiny;
            bool prevWrap = Text.WordWrap;
            Text.WordWrap = true;
            string safeValue = value ?? string.Empty;
            float rowHeight = Mathf.Max(18f, Text.CalcHeight(safeValue, valW) + 2f);

            Text.Anchor = TextAnchor.UpperLeft;
            GUI.color = TextSecondary;
            Widgets.Label(new Rect(4f, y + 1f, labelWidth, 18f), label);
            GUI.color = TextPrimary;
            Widgets.Label(new Rect(valX, y + 1f, valW, rowHeight), safeValue);

            Text.WordWrap = prevWrap;
            GUI.color = Color.white;
            Text.Anchor = TextAnchor.UpperLeft;
            Text.Font = GameFont.Small;
            y += rowHeight;
        }

        public static void DrawFieldLabel(Rect rect, string label)
        {
            Text.Font = GameFont.Tiny;
            DrawTruncatedLabel(rect, label, TextSecondary, TextAnchor.MiddleLeft);
            Text.Font = GameFont.Small;
        }

        public static void DrawTruncatedLabel(Rect rect, string text, Color color, TextAnchor anchor)
        {
            if (rect.width <= 1f || rect.height <= 1f) return;

            bool prevWrap = Text.WordWrap;
            Text.WordWrap = false;
            Text.Anchor = anchor;
            GUI.color = color;
            string fitted = FitTextWithEllipsis(text ?? string.Empty, rect.width);
            Widgets.Label(rect, fitted);
            Text.WordWrap = prevWrap;
            Text.Anchor = TextAnchor.UpperLeft;
            GUI.color = Color.white;
        }

        public static string FitTextWithEllipsis(string text, float maxWidth)
        {
            if (string.IsNullOrEmpty(text) || maxWidth <= 8f) return string.Empty;

            int widthBucket = Mathf.FloorToInt(maxWidth);
            TruncationKey cacheKey = new(text, widthBucket, Text.Font);
            if (truncationCache.TryGetValue(cacheKey, out string cached)) return cached;

            string result;
            if (Text.CalcSize(text).x <= maxWidth)
            {
                result = text;
            }
            else
            {
                const string ellipsis = "…";
                float ellipsisWidth = Text.CalcSize(ellipsis).x;
                float targetWidth = maxWidth - ellipsisWidth;
                if (targetWidth <= 2f)
                {
                    result = ellipsis;
                }
                else
                {
                    int low = 0;
                    int high = text.Length;
                    while (low < high)
                    {
                        int mid = (low + high + 1) / 2;
                        if (Text.CalcSize(text.Substring(0, mid)).x <= targetWidth)
                        {
                            low = mid;
                        }
                        else
                        {
                            high = mid - 1;
                        }
                    }

                    result = low > 0 ? text.Substring(0, low) + ellipsis : ellipsis;
                }
            }

            if (truncationCache.Count >= MaxTruncationCacheEntries)
            {
                truncationCache.Clear();
            }
            truncationCache[cacheKey] = result;
            return result;
        }

        public static void ClearTextCache()
        {
            truncationCache.Clear();
        }
    }
}
