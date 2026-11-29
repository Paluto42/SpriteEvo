using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using Verse;

namespace SpriteEvo
{
    internal static class PawnDrawCommitScope
    {
        class CommitState
        {
            public int Depth;
            public bool PendingGraphicsDirty;
            public bool PendingRenderTreeDirty;
            public List<IDisposable> DeferredDisposals;
            public readonly List<(PawnRenderNode_Skeleton Node, Material Material, Color PreviousColor, int CommitDepth)> DrawNowColorStack = [];
        }

        static readonly ConditionalWeakTable<Pawn, CommitState> commitStates = [];
        static readonly Dictionary<Material, (Color BaseColor, int ActiveCount)> drawNowMaterialBaseColors = new(ReferenceEqualityComparer.Instance);

        internal static int Begin(Pawn pawn)
        {
            if (pawn == null) return 0;

            CommitState state = commitStates.GetOrCreateValue(pawn);
            state.Depth++;
            return state.DrawNowColorStack.Count;
        }

        internal static Color GetMaterialBaseColor(Material material)
        {
            if (material == null) return Color.white;

            if (drawNowMaterialBaseColors.TryGetValue(material, out (Color BaseColor, int ActiveCount) entry))
            {
                return entry.BaseColor;
            }
            return material.color;
        }

        internal static void PushMaterialColor(Pawn pawn, PawnRenderNode_Skeleton node, Material material, Color tint)
        {
            if (pawn == null || node == null || material == null) return;

            Color previousColor = material.color;
            if (drawNowMaterialBaseColors.TryGetValue(material, out (Color BaseColor, int ActiveCount) entry))
            {
                drawNowMaterialBaseColors[material] = (entry.BaseColor, entry.ActiveCount + 1);
            }
            else
            {
                drawNowMaterialBaseColors.Add(material, (previousColor, 1));
            }

            CommitState state = commitStates.GetOrCreateValue(pawn);
            state.DrawNowColorStack.Add((node, material, previousColor, state.Depth));
            material.color = tint;
        }

        internal static void PopMaterialColor(Pawn pawn, PawnRenderNode_Skeleton node)
        {
            if (pawn == null || node == null || !commitStates.TryGetValue(pawn, out CommitState state) || state.DrawNowColorStack.Count == 0)
            {
                return;
            }

            int lastIndex = state.DrawNowColorStack.Count - 1;
            (PawnRenderNode_Skeleton topNode, Material material, Color previousColor, int commitDepth) = state.DrawNowColorStack[lastIndex];
            if (!ReferenceEquals(topNode, node) || commitDepth != state.Depth) return;

            state.DrawNowColorStack.RemoveAt(lastIndex);
            Color restoredColor = ReleaseMaterialBaseColor(material, previousColor);
            if (material != null)
            {
                material.color = restoredColor;
            }
        }

        internal static void End(Pawn pawn, int savedColorStackCount)
        {
            if (pawn == null || !commitStates.TryGetValue(pawn, out CommitState state)) return;

            while (state.DrawNowColorStack.Count > savedColorStackCount)
            {
                int lastIndex = state.DrawNowColorStack.Count - 1;
                (PawnRenderNode_Skeleton _, Material material, Color previousColor, int _) = state.DrawNowColorStack[lastIndex];
                state.DrawNowColorStack.RemoveAt(lastIndex);
                Color restoredColor = ReleaseMaterialBaseColor(material, previousColor);
                if (material != null)
                {
                    material.color = restoredColor;
                }
            }

            if (state.Depth > 0)
            {
                state.Depth--;
            }

            if (state.Depth != 0) return;

            bool graphicsDirty = state.PendingGraphicsDirty;
            bool treeDirty = state.PendingRenderTreeDirty;
            state.PendingGraphicsDirty = false;
            state.PendingRenderTreeDirty = false;
            List<IDisposable> disposals = state.DeferredDisposals;
            state.DeferredDisposals = null;
            DisposeResources(disposals);
            if (pawn.Destroyed) return;

            if (graphicsDirty)
            {
                pawn.Drawer?.renderer?.SetAllGraphicsDirty();
            }
            else if (treeDirty)
            {
                pawn.Drawer?.renderer?.renderTree?.SetDirty();
            }
        }

        internal static void DeferDispose(Pawn pawn, IDisposable resource)
        {
            if (resource == null) return;

            if (pawn != null && commitStates.TryGetValue(pawn, out CommitState state) && state.Depth > 0)
            {
                state.DeferredDisposals ??= [];
                state.DeferredDisposals.Add(resource);
                return;
            }

            resource.Dispose();
        }

        internal static void RequestPawnRenderTreeDirty(Pawn pawn)
        {
            if (pawn == null || pawn.Destroyed) return;

            if (commitStates.TryGetValue(pawn, out CommitState state) && state.Depth > 0)
            {
                state.PendingRenderTreeDirty = true;
                return;
            }

            pawn.Drawer?.renderer?.renderTree?.SetDirty();
        }

        internal static void RequestPawnGraphicsRefresh(Pawn pawn)
        {
            if (pawn == null || pawn.Destroyed) return;

            if (commitStates.TryGetValue(pawn, out CommitState state) && state.Depth > 0)
            {
                state.PendingGraphicsDirty = true;
                return;
            }

            pawn.Drawer?.renderer?.SetAllGraphicsDirty();
        }

        internal static void Clear()
        {
            List<IDisposable> disposals = null;
            foreach (KeyValuePair<Pawn, CommitState> entry in commitStates)
            {
                List<IDisposable> pending = entry.Value.DeferredDisposals;
                if (pending == null) continue;

                disposals ??= [];
                disposals.AddRange(pending);
            }
            commitStates.Clear();
            foreach (KeyValuePair<Material, (Color BaseColor, int ActiveCount)> entry in drawNowMaterialBaseColors)
            {
                if (entry.Key != null)
                {
                    entry.Key.color = entry.Value.BaseColor;
                }
            }
            drawNowMaterialBaseColors.Clear();
            DisposeResources(disposals);
        }

        static void DisposeResources(List<IDisposable> disposals)
        {
            if (disposals == null) return;

            try
            {
                foreach (IDisposable resource in disposals)
                {
                    try
                    {
                        resource.Dispose();
                    }
                    catch (Exception exception)
                    {
                        Log.Error($"[SpriteEvo] Failed to dispose a deferred pawn draw resource: {exception}");
                    }
                }
            }
            finally
            {
                disposals.Clear();
            }
        }

        static Color ReleaseMaterialBaseColor(Material material, Color previousColor)
        {
            if (material == null || !drawNowMaterialBaseColors.TryGetValue(material, out (Color BaseColor, int ActiveCount) entry))
            {
                return previousColor;
            }

            if (entry.ActiveCount <= 1)
            {
                drawNowMaterialBaseColors.Remove(material);
                return entry.BaseColor;
            }

            drawNowMaterialBaseColors[material] = (entry.BaseColor, entry.ActiveCount - 1);
            return previousColor;
        }
    }
}
