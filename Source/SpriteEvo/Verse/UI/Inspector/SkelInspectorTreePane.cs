using SpriteEvo.Runtime;
using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace SpriteEvo.UI
{
    internal enum SkelTreeViewMode : byte
    {
        Hierarchy = 0,
        Slots = 1,
        DrawOrder = 2
    }

    internal enum SkelSelectionKind : byte
    {
        None = 0,
        Bone = 1,
        Slot = 2
    }

    internal sealed class SkelInspectorTreePane
    {
        const float RowHeight = 22f;
        const float IndentStep = 13f;

        enum RowKind : byte
        {
            Bone = 0,
            Slot = 1,
            Attachment = 2,
            SegmentHeader = 3
        }

        struct TreeRow
        {
            public RowKind Kind;
            public int Index;
            public int Depth;
            public bool HasChildren;
            public SkeletonAttachmentInfo Attachment;
            public string HeaderText;
            public Color HeaderAccent;
        }

        readonly HashSet<int> collapsedBones = [];
        readonly List<List<int>> boneChildren = [];
        readonly List<List<int>> boneSlots = [];
        readonly List<bool> boneVisibleBySearch = [];
        readonly List<bool> slotVisibleBySearch = [];
        readonly List<TreeRow> visibleRows = [];
        readonly List<SkeletonAttachmentInfo> tmpAttachmentInfos = [];
        readonly Dictionary<int, int> drawOrderToSegment = [];

        SkelTreeViewMode viewMode = SkelTreeViewMode.Hierarchy;
        string searchText = string.Empty;
        bool includeSlotsInHierarchy = true;
        bool showAttachmentsInSlots = true;
        bool onlyVisibleInDrawOrder;
        bool selectionChangedFlag;
        Vector2 scrollPosition;

        public SkelSelectionKind SelectionKind { get; private set; }
        public int SelectedBoneIndex { get; private set; } = -1;
        public string SelectedSlotName { get; private set; }

        public bool ConsumeSelectionChanged()
        {
            if (!selectionChangedFlag) return false;

            selectionChangedFlag = false;
            return true;
        }

        public void ResetSelection()
        {
            SelectionKind = SkelSelectionKind.None;
            SelectedBoneIndex = -1;
            SelectedSlotName = null;
            selectionChangedFlag = false;
            collapsedBones.Clear();
            scrollPosition = Vector2.zero;
        }

        public void SelectBone(int boneIndex, List<SkeletonBoneInfo> bones)
        {
            if ((uint)boneIndex >= (uint)bones.Count) return;

            SelectionKind = SkelSelectionKind.Bone;
            SelectedBoneIndex = boneIndex;
            SelectedSlotName = null;
            selectionChangedFlag = true;
            viewMode = SkelTreeViewMode.Hierarchy;

            int parent = bones[boneIndex].ParentIndex;
            int guard = 0;
            while (parent >= 0 && parent < bones.Count && guard < bones.Count)
            {
                collapsedBones.Remove(parent);
                parent = bones[parent].ParentIndex;
                guard++;
            }
        }

        public void SelectSlot(string slotName)
        {
            if (string.IsNullOrEmpty(slotName)) return;

            SelectionKind = SkelSelectionKind.Slot;
            SelectedSlotName = slotName;
            SelectedBoneIndex = -1;
            selectionChangedFlag = true;
        }

        public void Draw(
            Rect rect,
            SkelInspectorTarget target,
            ISkeletonInstance preparedUiInstance,
            List<SkeletonBoneInfo> bones,
            List<SkeletonSlotInfo> slots)
        {
            SkelInspectorUi.DrawPanel(rect);
            Rect inner = rect.ContractedBy(6f);

            float y = inner.y;
            float tabW = (inner.width - 4f) / 3f;
            if (SkelInspectorUi.DrawTab(new Rect(inner.x, y, tabW, 24f), $"Hierarchy ({bones.Count})", viewMode == SkelTreeViewMode.Hierarchy))
            {
                viewMode = SkelTreeViewMode.Hierarchy;
                scrollPosition = Vector2.zero;
            }
            if (SkelInspectorUi.DrawTab(new Rect(inner.x + tabW + 2f, y, tabW, 24f), $"Slots ({slots.Count})", viewMode == SkelTreeViewMode.Slots))
            {
                viewMode = SkelTreeViewMode.Slots;
                scrollPosition = Vector2.zero;
            }
            int segCount = preparedUiInstance != null ? preparedUiInstance.SegmentCount : 0;
            string orderLabel = segCount > 0 ? $"Order ({segCount}s)" : $"Order ({slots.Count})";
            if (SkelInspectorUi.DrawTab(new Rect(inner.x + ((tabW + 2f) * 2f), y, tabW, 24f), orderLabel, viewMode == SkelTreeViewMode.DrawOrder))
            {
                viewMode = SkelTreeViewMode.DrawOrder;
                scrollPosition = Vector2.zero;
            }
            y += 28f;

            // 搜索框
            float clearBtnW = string.IsNullOrEmpty(searchText) ? 0f : 22f;
            Rect searchRect = new(inner.x, y, inner.width - (clearBtnW > 0f ? clearBtnW + 3f : 0f), 22f);
            Text.Font = GameFont.Tiny;
            searchText = Widgets.TextField(searchRect, searchText ?? string.Empty);
            if (string.IsNullOrEmpty(searchText))
            {
                SkelInspectorUi.DrawTruncatedLabel(
                    new Rect(searchRect.x + 6f, searchRect.y, searchRect.width - 10f, searchRect.height),
                    "Filter bones, slots, attachments...",
                    SkelInspectorUi.TextMuted,
                    TextAnchor.MiddleLeft);
            }
            else if (SkelInspectorUi.DrawFlatButton(new Rect(searchRect.xMax + 3f, y, clearBtnW, 22f), "×", false, true))
            {
                searchText = string.Empty;
            }
            Text.Font = GameFont.Small;
            y += 26f;

            // 视图模式子工具栏
            SkeletonAnimatorBase animator = target.Animator;
            ISkeletonController controller = target.Controller;
            if (viewMode == SkelTreeViewMode.Hierarchy)
            {
                Rect expandRect = new(inner.x, y, 54f, 20f);
                Rect collapseRect = new(expandRect.xMax + 4f, y, 58f, 20f);
                Rect showSlotsRect = new(collapseRect.xMax + 8f, y, Mathf.Max(60f, inner.xMax - (collapseRect.xMax + 8f)), 20f);
                if (SkelInspectorUi.DrawFlatButton(expandRect, "Expand", false, true))
                {
                    collapsedBones.Clear();
                }
                if (SkelInspectorUi.DrawFlatButton(collapseRect, "Collapse", false, true))
                {
                    for (int index = 0; index < bones.Count; index++)
                    {
                        collapsedBones.Add(index);
                    }
                }
                SkelInspectorUi.DrawCompactToggle(showSlotsRect, "Show Slots", ref includeSlotsInHierarchy);
            }
            else if (viewMode == SkelTreeViewMode.Slots)
            {
                float resetW = 74f;
                SkelInspectorUi.DrawCompactToggle(new Rect(inner.x, y, inner.width - resetW - 4f, 20f), "Show Attachments", ref showAttachmentsInSlots);
                if (SkelInspectorUi.DrawFlatButton(new Rect(inner.xMax - resetW, y, resetW, 20f), "Setup Pose", false, animator != null && !animator.IsDisposed))
                {
                    target.TryResetToSetupPose();
                }
            }
            else
            {
                SkelInspectorUi.DrawCompactToggle(new Rect(inner.x, y, inner.width, 20f), "Visible Slots Only", ref onlyVisibleInDrawOrder);
            }
            y += 24f;

            Widgets.DrawBoxSolid(new Rect(inner.x, y, inner.width, 1f), SkelInspectorUi.DividerColor);
            y += 4f;

            Rect listRect = new(inner.x, y, inner.width, Mathf.Max(20f, inner.yMax - y));
            if (bones.Count == 0 && slots.Count == 0)
            {
                Text.Font = GameFont.Tiny;
                SkelInspectorUi.DrawTruncatedLabel(listRect, "No skeleton data", SkelInspectorUi.TextMuted, TextAnchor.MiddleCenter);
                Text.Font = GameFont.Small;
                return;
            }

            if (viewMode == SkelTreeViewMode.Hierarchy)
            {
                BuildHierarchyRows(bones, slots);
            }
            else if (viewMode == SkelTreeViewMode.Slots)
            {
                BuildSlotsTabRows(preparedUiInstance, animator, slots);
            }
            else
            {
                BuildDrawOrderRows(preparedUiInstance, slots);
            }

            float contentHeight = Mathf.Max(listRect.height, visibleRows.Count * RowHeight);
            Rect viewRect = new(0f, 0f, Mathf.Max(40f, listRect.width - 16f), contentHeight);
            Widgets.BeginScrollView(listRect, ref scrollPosition, viewRect);

            int firstRow = Mathf.Max(0, Mathf.FloorToInt(scrollPosition.y / RowHeight));
            int lastRow = Mathf.Min(visibleRows.Count - 1, Mathf.CeilToInt((scrollPosition.y + listRect.height) / RowHeight));
            for (int rowIndex = firstRow; rowIndex <= lastRow; rowIndex++)
            {
                TreeRow row = visibleRows[rowIndex];
                Rect rowRect = new(0f, rowIndex * RowHeight, viewRect.width, RowHeight);
                switch (row.Kind)
                {
                    case RowKind.Bone:
                        DrawBoneRow(rowRect, row, bones[row.Index]);
                        break;
                    case RowKind.Slot:
                        DrawSlotRow(rowRect, row, slots[row.Index]);
                        break;
                    case RowKind.Attachment:
                        DrawAttachmentRow(rowRect, row, slots[row.Index], controller);
                        break;
                    case RowKind.SegmentHeader:
                        DrawSegmentHeaderRow(rowRect, row);
                        break;
                }
            }

            Widgets.EndScrollView();
        }

        void DrawBoneRow(Rect rowRect, in TreeRow row, in SkeletonBoneInfo bone)
        {
            bool selected = SelectionKind == SkelSelectionKind.Bone && SelectedBoneIndex == bone.Index;
            if (selected)
            {
                Widgets.DrawBoxSolid(rowRect, SkelInspectorUi.RowSelectedBg);
                Widgets.DrawBoxSolid(new Rect(rowRect.x, rowRect.y, 2f, rowRect.height), SkelInspectorUi.AccentBlue);
            }
            else if (Mouse.IsOver(rowRect))
            {
                Widgets.DrawBoxSolid(rowRect, SkelInspectorUi.RowHoverBg);
            }

            DrawIndentGuides(rowRect, row.Depth);

            float x = 2f + (row.Depth * IndentStep);
            Rect foldRect = new(x, rowRect.y, 14f, rowRect.height);
            if (row.HasChildren)
            {
                bool collapsed = collapsedBones.Contains(bone.Index);
                Text.Font = GameFont.Tiny;
                Text.Anchor = TextAnchor.MiddleCenter;
                GUI.color = SkelInspectorUi.TextSecondary;
                Widgets.Label(foldRect, collapsed ? "▸" : "▾");
                GUI.color = Color.white;
                Text.Anchor = TextAnchor.UpperLeft;
                Text.Font = GameFont.Small;
                if (Widgets.ButtonInvisible(foldRect))
                {
                    if (collapsed) collapsedBones.Remove(bone.Index);
                    else collapsedBones.Add(bone.Index);
                }
            }

            float badgeX = x + 15f;
            SkelInspectorUi.DrawMicroBadge(
                new Rect(badgeX, rowRect.y + 4f, 14f, 14f),
                "B",
                bone.Active ? SkelInspectorUi.BoneBadge : SkelInspectorUi.SlotEmptyBadge);

            Rect labelRect = new(badgeX + 18f, rowRect.y, Mathf.Max(20f, rowRect.xMax - (badgeX + 20f)), rowRect.height);
            Text.Font = GameFont.Tiny;
            SkelInspectorUi.DrawTruncatedLabel(
                labelRect,
                bone.Name,
                bone.Active ? SkelInspectorUi.TextPrimary : SkelInspectorUi.TextMuted,
                TextAnchor.MiddleLeft);
            Text.Font = GameFont.Small;

            if (Mouse.IsOver(rowRect))
            {
                TooltipHandler.TipRegion(
                    rowRect,
                    $"Bone #{bone.Index}: {bone.Name}\nState: {(bone.Active ? "Active" : "Inactive")} · Length: {bone.Length:0.##}\nWorld: ({bone.WorldPosition.x:0.##}, {bone.WorldPosition.y:0.##})");
            }

            if (Widgets.ButtonInvisible(labelRect))
            {
                SelectionKind = SkelSelectionKind.Bone;
                SelectedBoneIndex = bone.Index;
                SelectedSlotName = null;
                selectionChangedFlag = true;
            }
        }

        void DrawSlotRow(Rect rowRect, in TreeRow row, in SkeletonSlotInfo slot)
        {
            bool selected = SelectionKind == SkelSelectionKind.Slot && SelectedSlotName == slot.Name;
            if (selected)
            {
                Widgets.DrawBoxSolid(rowRect, SkelInspectorUi.RowSelectedBg);
                Widgets.DrawBoxSolid(new Rect(rowRect.x, rowRect.y, 2f, rowRect.height), SkelInspectorUi.AccentBlue);
            }
            else if (Mouse.IsOver(rowRect))
            {
                Widgets.DrawBoxSolid(rowRect, SkelInspectorUi.RowHoverBg);
            }

            DrawIndentGuides(rowRect, row.Depth);

            float x = viewMode == SkelTreeViewMode.Hierarchy ? 2f + (row.Depth * IndentStep) + 15f : 4f;
            bool visible = slot.BoneActive && slot.VisibleInFacing;
            bool hasAttachment = !string.IsNullOrEmpty(slot.CurrentAttachment);

            SkelInspectorUi.DrawMicroBadge(
                new Rect(x, rowRect.y + 4f, 14f, 14f),
                "S",
                !visible ? SkelInspectorUi.SlotEmptyBadge : (hasAttachment ? SkelInspectorUi.SlotBadge : SkelInspectorUi.SlotEmptyBadge));
            float textX = x + 18f;

            // Slots 页签内联显示槽位色彩块
            float rightReserve = 4f;
            if (viewMode == SkelTreeViewMode.Slots)
            {
                Rect swatchRect = new(rowRect.xMax - 16f, rowRect.y + 5f, 12f, 12f);
                Widgets.DrawBoxSolidWithOutline(swatchRect, slot.SlotColor * (Color)slot.TintOverride, SkelInspectorUi.ControlBorder);
                rightReserve = 20f;
            }
            else if (slot.BlendMode != SkeletonBlendMode.Normal)
            {
                string blendCode = FormatBlendBadge(slot.BlendMode);
                SkelInspectorUi.DrawMicroBadge(new Rect(rowRect.xMax - 30f, rowRect.y + 4f, 26f, 14f), blendCode, SkelInspectorUi.AccentWarn);
                rightReserve = 34f;
            }

            string orderPrefix = viewMode == SkelTreeViewMode.DrawOrder ? $"#{slot.DrawOrder:D2} " : string.Empty;
            string attachmentSuffix = hasAttachment && slot.CurrentAttachment != slot.Name
                ? $" → {slot.CurrentAttachment}"
                : string.Empty;
            string hiddenTag = slot.VisibleInFacing ? string.Empty : " [Hidden]";

            Color textColor = !visible
                ? SkelInspectorUi.TextMuted
                : (hasAttachment ? SkelInspectorUi.TextPrimary : SkelInspectorUi.TextSecondary);

            Rect labelRect = new(textX, rowRect.y, Mathf.Max(20f, rowRect.xMax - textX - rightReserve), rowRect.height);
            Text.Font = GameFont.Tiny;
            SkelInspectorUi.DrawTruncatedLabel(labelRect, orderPrefix + slot.Name + hiddenTag + attachmentSuffix, textColor, TextAnchor.MiddleLeft);
            Text.Font = GameFont.Small;

            if (Mouse.IsOver(rowRect))
            {
                string attInfo = hasAttachment ? slot.CurrentAttachment : "<Empty>";
                TooltipHandler.TipRegion(
                    rowRect,
                    $"Slot #{slot.Index} (DrawOrder #{slot.DrawOrder})\nName: {slot.Name}\nAttachment: {attInfo}\nBlendMode: {slot.BlendMode} · {(visible ? "Visible" : "Hidden")}");
            }

            if (Widgets.ButtonInvisible(rowRect))
            {
                SelectionKind = SkelSelectionKind.Slot;
                SelectedSlotName = slot.Name;
                SelectedBoneIndex = -1;
                selectionChangedFlag = true;
            }
        }

        void DrawAttachmentRow(Rect rowRect, in TreeRow row, in SkeletonSlotInfo slot, ISkeletonController controller)
        {
            if (Mouse.IsOver(rowRect))
            {
                Widgets.DrawBoxSolid(rowRect, SkelInspectorUi.RowHoverBg);
            }

            bool isActive = row.Attachment.IsActive;
            float x = 22f;
            Rect checkRect = new(x, rowRect.y + 4f, 13f, 13f);
            Widgets.DrawBoxSolid(checkRect, isActive ? SkelInspectorUi.ControlActiveBg : SkelInspectorUi.ControlBg);
            if (isActive)
            {
                Widgets.DrawBoxSolid(checkRect.ContractedBy(3f), Color.white);
            }

            float rightX = rowRect.xMax - 4f;
            string kindCode = FormatAttachmentKind(row.Attachment.Kind, out Color kindColor);
            float kindW = 28f;
            SkelInspectorUi.DrawMicroBadge(new Rect(rightX - kindW, rowRect.y + 4f, kindW, 14f), kindCode, kindColor);
            rightX -= kindW + 3f;

            if (row.Attachment.FromSkin)
            {
                float skinW = 30f;
                SkelInspectorUi.DrawMicroBadge(new Rect(rightX - skinW, rowRect.y + 4f, skinW, 14f), "SKN", SkelInspectorUi.SkinBadge);
                rightX -= skinW + 3f;
            }

            Rect labelRect = new(checkRect.xMax + 5f, rowRect.y, Mathf.Max(20f, rightX - (checkRect.xMax + 6f)), rowRect.height);
            Text.Font = GameFont.Tiny;
            SkelInspectorUi.DrawTruncatedLabel(
                labelRect,
                row.Attachment.Name,
                isActive ? Color.white : SkelInspectorUi.TextSecondary,
                TextAnchor.MiddleLeft);
            Text.Font = GameFont.Small;

            if (Mouse.IsOver(rowRect))
            {
                TooltipHandler.TipRegion(rowRect,
                    $"Slot: {slot.Name}\nAttachment: {row.Attachment.Name}\nKind: {row.Attachment.Kind} · {(row.Attachment.FromSkin ? "From active skin" : "From default skin")}");
            }

            if (controller != null && Widgets.ButtonInvisible(rowRect))
            {
                controller.SetAttachment(slot.Name, isActive ? null : row.Attachment.Name);
            }
        }

        static void DrawSegmentHeaderRow(Rect rowRect, in TreeRow row)
        {
            Widgets.DrawBoxSolid(rowRect, SkelInspectorUi.SegmentHeaderBg);
            Widgets.DrawBoxSolid(new Rect(rowRect.x, rowRect.y, 3f, rowRect.height), row.HeaderAccent);
            Text.Font = GameFont.Tiny;
            SkelInspectorUi.DrawTruncatedLabel(
                new Rect(rowRect.x + 8f, rowRect.y, Mathf.Max(20f, rowRect.width - 12f), rowRect.height),
                row.HeaderText,
                SkelInspectorUi.TextPrimary,
                TextAnchor.MiddleLeft);
            Text.Font = GameFont.Small;
        }

        static void DrawIndentGuides(Rect rowRect, int depth)
        {
            if (depth <= 0) return;

            for (int level = 1; level <= depth; level++)
            {
                float gx = 2f + ((level - 1) * IndentStep) + 6f;
                Widgets.DrawBoxSolid(new Rect(gx, rowRect.y, 1f, rowRect.height), SkelInspectorUi.DividerColor);
            }
        }

        void BuildHierarchyRows(List<SkeletonBoneInfo> bones, List<SkeletonSlotInfo> slots)
        {
            visibleRows.Clear();
            int boneCount = bones.Count;
            EnsureBucketCount(boneChildren, boneCount);
            EnsureBucketCount(boneSlots, boneCount);
            for (int index = 0; index < boneCount; index++)
            {
                boneChildren[index].Clear();
                boneSlots[index].Clear();
            }

            for (int index = 0; index < boneCount; index++)
            {
                int parent = bones[index].ParentIndex;
                if (parent >= 0 && parent < boneCount && parent != index)
                {
                    boneChildren[parent].Add(index);
                }
            }

            if (includeSlotsInHierarchy)
            {
                for (int slotIndex = 0; slotIndex < slots.Count; slotIndex++)
                {
                    int ownerBone = slots[slotIndex].BoneIndex;
                    if (ownerBone >= 0 && ownerBone < boneCount)
                    {
                        boneSlots[ownerBone].Add(slotIndex);
                    }
                }
            }

            bool filtering = !string.IsNullOrWhiteSpace(searchText);
            string needle = filtering ? searchText.Trim() : string.Empty;

            boneVisibleBySearch.Clear();
            slotVisibleBySearch.Clear();
            if (filtering)
            {
                for (int index = 0; index < boneCount; index++)
                {
                    boneVisibleBySearch.Add(ContainsIgnoreCase(bones[index].Name, needle));
                }
                for (int slotIndex = 0; slotIndex < slots.Count; slotIndex++)
                {
                    SkeletonSlotInfo slot = slots[slotIndex];
                    bool matched = ContainsIgnoreCase(slot.Name, needle) || ContainsIgnoreCase(slot.CurrentAttachment, needle);
                    slotVisibleBySearch.Add(matched);
                    if (matched && includeSlotsInHierarchy && slot.BoneIndex >= 0 && slot.BoneIndex < boneCount)
                    {
                        boneVisibleBySearch[slot.BoneIndex] = true;
                    }
                }
                for (int index = boneCount - 1; index >= 0; index--)
                {
                    if (!boneVisibleBySearch[index]) continue;

                    int parent = bones[index].ParentIndex;
                    if (parent >= 0 && parent < boneCount)
                    {
                        boneVisibleBySearch[parent] = true;
                    }
                }
            }

            for (int index = 0; index < boneCount; index++)
            {
                int parent = bones[index].ParentIndex;
                if (parent < 0 || parent >= boneCount || parent == index)
                {
                    AppendBoneRecursive(index, 0, bones, filtering);
                }
            }
        }

        void AppendBoneRecursive(int boneIndex, int depth, List<SkeletonBoneInfo> bones, bool filtering)
        {
            if (filtering && !boneVisibleBySearch[boneIndex]) return;

            List<int> children = boneChildren[boneIndex];
            List<int> boundSlots = boneSlots[boneIndex];
            bool hasChildren = children.Count > 0 || (includeSlotsInHierarchy && boundSlots.Count > 0);
            visibleRows.Add(new TreeRow
            {
                Kind = RowKind.Bone,
                Index = boneIndex,
                Depth = depth,
                HasChildren = hasChildren
            });

            if (!filtering && collapsedBones.Contains(boneIndex)) return;

            if (includeSlotsInHierarchy)
            {
                for (int i = 0; i < boundSlots.Count; i++)
                {
                    int slotListIndex = boundSlots[i];
                    if (filtering && !slotVisibleBySearch[slotListIndex]) continue;

                    visibleRows.Add(new TreeRow
                    {
                        Kind = RowKind.Slot,
                        Index = slotListIndex,
                        Depth = depth + 1
                    });
                }
            }

            for (int i = 0; i < children.Count; i++)
            {
                AppendBoneRecursive(children[i], depth + 1, bones, filtering);
            }
        }

        void BuildSlotsTabRows(ISkeletonInstance preparedUiInstance, SkeletonAnimatorBase animator, List<SkeletonSlotInfo> slots)
        {
            visibleRows.Clear();
            bool filtering = !string.IsNullOrWhiteSpace(searchText);
            string needle = filtering ? searchText.Trim() : string.Empty;

            // 按槽位倒序（前景在上）展示，并支持展开每个槽位下的附件勾选框。
            for (int index = slots.Count - 1; index >= 0; index--)
            {
                SkeletonSlotInfo slot = slots[index];
                bool slotMatched = !filtering || ContainsIgnoreCase(slot.Name, needle) || ContainsIgnoreCase(slot.CurrentAttachment, needle);

                tmpAttachmentInfos.Clear();
                if (showAttachmentsInSlots)
                {
                    if (preparedUiInstance != null)
                    {
                        preparedUiInstance.GetSlotAttachmentInfos(slot.Name, tmpAttachmentInfos);
                    }
                    else if (animator != null && !animator.IsDisposed)
                    {
                        animator.GetSlotAttachmentInfos(slot.Name, tmpAttachmentInfos);
                    }
                }

                bool anyAttachmentMatched = false;
                if (filtering && !slotMatched)
                {
                    for (int a = 0; a < tmpAttachmentInfos.Count; a++)
                    {
                        if (ContainsIgnoreCase(tmpAttachmentInfos[a].Name, needle))
                        {
                            anyAttachmentMatched = true;
                            break;
                        }
                    }
                }

                if (!slotMatched && !anyAttachmentMatched) continue;

                visibleRows.Add(new TreeRow
                {
                    Kind = RowKind.Slot,
                    Index = index,
                    Depth = 0
                });

                if (!showAttachmentsInSlots) continue;

                for (int a = 0; a < tmpAttachmentInfos.Count; a++)
                {
                    SkeletonAttachmentInfo att = tmpAttachmentInfos[a];
                    if (filtering && !slotMatched && !ContainsIgnoreCase(att.Name, needle)) continue;

                    visibleRows.Add(new TreeRow
                    {
                        Kind = RowKind.Attachment,
                        Index = index,
                        Depth = 1,
                        Attachment = att
                    });
                }
            }
        }

        void BuildDrawOrderRows(ISkeletonInstance instance, List<SkeletonSlotInfo> slots)
        {
            visibleRows.Clear();
            drawOrderToSegment.Clear();

            if (instance != null)
            {
                int segCount = instance.SegmentCount;
                for (int segIndex = 0; segIndex < segCount; segIndex++)
                {
                    SkeletonDrawSegment seg = instance.GetSegment(segIndex);
                    if (seg.SlotOrders == null) continue;

                    for (int i = 0; i < seg.SlotOrders.Count; i++)
                    {
                        drawOrderToSegment[seg.SlotOrders[i]] = segIndex;
                    }
                }
            }

            bool filtering = !string.IsNullOrWhiteSpace(searchText);
            string needle = filtering ? searchText.Trim() : string.Empty;
            int lastSegmentIndex = -1;

            for (int index = 0; index < slots.Count; index++)
            {
                SkeletonSlotInfo slot = slots[index];
                if (onlyVisibleInDrawOrder && (!slot.VisibleInFacing || !slot.BoneActive)) continue;
                if (filtering && !ContainsIgnoreCase(slot.Name, needle) && !ContainsIgnoreCase(slot.CurrentAttachment, needle))
                {
                    continue;
                }

                if (instance != null && drawOrderToSegment.TryGetValue(slot.DrawOrder, out int segIndex) && segIndex != lastSegmentIndex)
                {
                    lastSegmentIndex = segIndex;
                    SkeletonDrawSegment seg = instance.GetSegment(segIndex);
                    string texName = seg.Texture != null ? seg.Texture.name : "<None>";
                    int tris = seg.Indices.Count / 3;
                    string alphaMode = seg.PremultipliedAlpha ? "PMA" : "STR";
                    visibleRows.Add(new TreeRow
                    {
                        Kind = RowKind.SegmentHeader,
                        HeaderText = $"Seg #{segIndex} · {texName} · {seg.BlendMode} · {alphaMode} · {tris} tris",
                        HeaderAccent = seg.BlendMode == SkeletonBlendMode.Normal ? SkelInspectorUi.AccentBlue : SkelInspectorUi.AccentWarn
                    });
                }

                visibleRows.Add(new TreeRow
                {
                    Kind = RowKind.Slot,
                    Index = index,
                    Depth = 0
                });
            }
        }

        static string FormatBlendBadge(SkeletonBlendMode mode)
        {
            return mode switch
            {
                SkeletonBlendMode.Additive => "ADD",
                SkeletonBlendMode.Multiply => "MUL",
                SkeletonBlendMode.Screen => "SCR",
                _ => "NRM"
            };
        }

        static string FormatAttachmentKind(SkeletonAttachmentKind kind, out Color badgeColor)
        {
            switch (kind)
            {
                case SkeletonAttachmentKind.Region:
                    badgeColor = SkelInspectorUi.SlotBadge;
                    return "REG";
                case SkeletonAttachmentKind.Mesh:
                    badgeColor = SkelInspectorUi.MeshBadge;
                    return "MSH";
                case SkeletonAttachmentKind.Clipping:
                    badgeColor = SkelInspectorUi.ClipBadge;
                    return "CLP";
                case SkeletonAttachmentKind.BoundingBox:
                    badgeColor = SkelInspectorUi.AccentWarn;
                    return "BOX";
                case SkeletonAttachmentKind.Path:
                    badgeColor = SkelInspectorUi.SkinBadge;
                    return "PTH";
                case SkeletonAttachmentKind.Point:
                    badgeColor = SkelInspectorUi.BoneBadge;
                    return "PNT";
                default:
                    badgeColor = SkelInspectorUi.SlotEmptyBadge;
                    return "ATT";
            }
        }

        static void EnsureBucketCount(List<List<int>> buckets, int count)
        {
            while (buckets.Count < count)
            {
                buckets.Add([]);
            }
        }

        static bool ContainsIgnoreCase(string source, string needle)
        {
            return !string.IsNullOrEmpty(source) && source.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
