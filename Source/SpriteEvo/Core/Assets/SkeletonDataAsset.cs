using SpriteEvo.Rendering;
using SpriteEvo.Runtime;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace SpriteEvo.Assets
{
    public class SkeletonDataAsset
    {
        readonly struct MapMaterialKey : IEquatable<MapMaterialKey>
        {
            public readonly Texture2D Texture;
            public readonly SkeletonBlendMode BlendMode;
            public readonly bool PremultipliedAlpha;
            public readonly Color Tint;
            public readonly Shader Shader;
            public readonly int? RenderQueue;

            public MapMaterialKey(Texture2D texture, SkeletonBlendMode blendMode, bool premultipliedAlpha, Color tint, Shader shader, int? renderQueue)
            {
                Texture = texture;
                BlendMode = blendMode;
                PremultipliedAlpha = premultipliedAlpha;
                Tint = tint;
                Shader = shader;
                RenderQueue = renderQueue;
            }

            public bool Equals(MapMaterialKey other)
            {
                return ReferenceEquals(Texture, other.Texture)
                    && BlendMode == other.BlendMode
                    && PremultipliedAlpha == other.PremultipliedAlpha
                    && Tint.Equals(other.Tint)
                    && ReferenceEquals(Shader, other.Shader)
                    && RenderQueue == other.RenderQueue;
            }

            public override bool Equals(object obj) => obj is MapMaterialKey other && Equals(other);

            public override int GetHashCode()
            {
                // 纹理在销毁后 Unity 假空判等会翻转，必须使用稳定对象引用哈希确保字典可正确摘除旧材质。
                return HashCode.Combine(
                    RuntimeHelpers.GetHashCode(Texture),
                    BlendMode,
                    PremultipliedAlpha,
                    Tint,
                    RuntimeHelpers.GetHashCode(Shader),
                    RenderQueue);
            }
        }

        readonly struct DepthMaskMaterialKey : IEquatable<DepthMaskMaterialKey>
        {
            public readonly Texture2D Texture;
            public readonly Color Tint;
            public readonly int? RenderQueue;
            public readonly int CutoffBits;

            public DepthMaskMaterialKey(Texture2D texture, Color tint, int? renderQueue, int cutoffBits)
            {
                Texture = texture;
                Tint = tint;
                RenderQueue = renderQueue;
                CutoffBits = cutoffBits;
            }

            public bool Equals(DepthMaskMaterialKey other)
            {
                return ReferenceEquals(Texture, other.Texture)
                    && Tint.Equals(other.Tint)
                    && RenderQueue == other.RenderQueue
                    && CutoffBits == other.CutoffBits;
            }

            public override bool Equals(object obj) => obj is DepthMaskMaterialKey other && Equals(other);

            public override int GetHashCode()
            {
                return HashCode.Combine(
                    RuntimeHelpers.GetHashCode(Texture),
                    Tint,
                    RenderQueue,
                    CutoffBits);
            }
        }

        readonly struct OutlineMaterialKey : IEquatable<OutlineMaterialKey>
        {
            public readonly Texture2D Texture;
            public readonly Color Tint;
            public readonly Shader Shader;
            public readonly int? RenderQueue;

            public OutlineMaterialKey(Texture2D texture, Color tint, Shader shader, int? renderQueue)
            {
                Texture = texture;
                Tint = tint;
                Shader = shader;
                RenderQueue = renderQueue;
            }

            public bool Equals(OutlineMaterialKey other)
            {
                return ReferenceEquals(Texture, other.Texture)
                    && Tint.Equals(other.Tint)
                    && ReferenceEquals(Shader, other.Shader)
                    && RenderQueue == other.RenderQueue;
            }

            public override bool Equals(object obj) => obj is OutlineMaterialKey other && Equals(other);

            public override int GetHashCode()
            {
                return HashCode.Combine(
                    RuntimeHelpers.GetHashCode(Texture),
                    Tint,
                    RuntimeHelpers.GetHashCode(Shader),
                    RenderQueue);
            }
        }

        static readonly int AlphaCutoffPropertyId = Shader.PropertyToID("_AlphaCutoff");

        readonly Dictionary<MapMaterialKey, Material> mapMaterials = [];
        readonly Dictionary<DepthMaskMaterialKey, Material> depthMaskMaterials = [];
        readonly Dictionary<OutlineMaterialKey, Material> outlineMaterials = [];
        readonly HashSet<Material> premultipliedMaterials = [];
        readonly string debugFileStem;
        int instanceCount;

        internal AssetPool Pool { private get; set; }

        internal bool InUse => instanceCount != 0;

        public SkeletonAssetSource Source { get; }

        public SpineRuntimeVersion RuntimeVersion => Source.RuntimeVersion;

        public bool IsDisposed => BackendAsset == null;

        public Rect ReferenceBounds => BackendAsset != null ? BackendAsset.ReferenceBounds : Rect.zero;

        internal ISkeletonBackendAsset BackendAsset { get; private set; }

        internal SkeletonDataAsset(SkeletonAssetSource source, ISkeletonBackendAsset backendAsset)
        {
            Source = source;
            BackendAsset = backendAsset;
            debugFileStem = !string.IsNullOrEmpty(source?.SkeletonFile)
                ? Path.GetFileNameWithoutExtension(source.SkeletonFile)
                : "Skeleton";
        }

        public SkeletonDataStats GetDataStats()
        {
            return BackendAsset != null ? BackendAsset.GetDataStats() : default;
        }

        public bool HasAnimation(string name)
        {
            return BackendAsset != null && BackendAsset.HasAnimation(name);
        }

        public bool TryGetAnimationDuration(string name, out float duration)
        {
            if (BackendAsset == null)
            {
                duration = 0f;
                return false;
            }
            return BackendAsset.TryGetAnimationDuration(name, out duration);
        }

        public bool TryGetEventTime(string animationName, string eventName, out float time)
        {
            if (BackendAsset == null)
            {
                time = 0f;
                return false;
            }
            return BackendAsset.TryGetEventTime(animationName, eventName, out time);
        }

        public bool HasSkin(string name)
        {
            return BackendAsset != null && BackendAsset.HasSkin(name);
        }

        public bool HasSlot(string name)
        {
            return BackendAsset != null && BackendAsset.HasSlot(name);
        }

        public bool HasAttachment(string slotName, string attachmentName)
        {
            return BackendAsset != null && BackendAsset.HasAttachment(slotName, attachmentName);
        }

        public void GetAnimations(List<SkeletonAnimationInfo> results)
        {
            if (results == null) return;

            if (BackendAsset != null)
            {
                BackendAsset.GetAnimations(results);
                return;
            }

            results.Clear();
        }

        public void GetAnimationEvents(string animationName, List<SkeletonAnimationEventKey> results)
        {
            if (results == null) return;

            if (BackendAsset != null)
            {
                BackendAsset.GetAnimationEvents(animationName, results);
                return;
            }

            results.Clear();
        }

        public void GetAtlasPages(List<SkeletonAtlasPageInfo> results)
        {
            if (results == null) return;

            if (BackendAsset != null)
            {
                BackendAsset.GetAtlasPages(results);
                return;
            }

            results.Clear();
        }

        public void GetSkins(List<string> results)
        {
            if (results == null) return;

            if (BackendAsset != null)
            {
                BackendAsset.GetSkins(results);
                return;
            }

            results.Clear();
        }

        public void GetSlots(List<SkeletonSlotMeta> results)
        {
            if (results == null) return;

            if (BackendAsset != null)
            {
                BackendAsset.GetSlots(results);
                return;
            }

            results.Clear();
        }

        public void GetEvents(List<string> results)
        {
            if (results == null) return;

            if (BackendAsset != null)
            {
                BackendAsset.GetEvents(results);
                return;
            }

            results.Clear();
        }

        // 注意：tint 仅允许传入模型级基础颜色，严禁传入每个 Pawn 动态色以免材质字典无限增长；动态染色一律走 MaterialPropertyBlock。
        internal Material GetMapMaterial(SkeletonDrawSegment segment, Color tint, SkeletonRenderEffect effect, int? renderQueue)
        {
            Shader shader = ResolveCustomShader(segment, effect);
            if (shader == null)
            {
                bool frontToBackDepth = effect.Enabled && effect.RenderOrder == SkeletonRenderOrderMode.FrontToBackDepth;
                if (!frontToBackDepth && segment.BlendMode == SkeletonBlendMode.Normal && effect.Enabled && effect.FillPhase > 0f)
                {
                    shader = segment.PremultipliedAlpha ? SkeletonShaders.Fill : SkeletonShaders.FillStraight;
                }
                else if (!frontToBackDepth && segment.HasDarkColor)
                {
                    shader = SkeletonShaders.ResolveTintBlack(segment.BlendMode, segment.PremultipliedAlpha);
                }
                else
                {
                    shader = SkeletonShaders.Resolve(segment.BlendMode, segment.PremultipliedAlpha, frontToBackDepth);
                }
            }

            MapMaterialKey key = new(
                segment.Texture,
                segment.BlendMode,
                segment.PremultipliedAlpha,
                tint,
                shader,
                renderQueue);

            if (!mapMaterials.TryGetValue(key, out Material material))
            {
                PruneDestroyedTextureMaterials();
                material = CreateMaterial(segment.Texture, shader, "Shader", tint, renderQueue);
                mapMaterials.Add(key, material);
                if (segment.PremultipliedAlpha)
                {
                    premultipliedMaterials.Add(material);
                }
            }

            return material;
        }

        internal Material GetDepthMaskMaterial(SkeletonDrawSegment segment, Color tint, int? renderQueue, float clampedCutoff)
        {
            int cutoffBits = BitConverter.SingleToInt32Bits(clampedCutoff);
            DepthMaskMaterialKey key = new(segment.Texture, tint, renderQueue, cutoffBits);

            if (!depthMaskMaterials.TryGetValue(key, out Material material))
            {
                PruneDestroyedTextureMaterials();
                material = CreateMaterial(segment.Texture, SkeletonShaders.DepthMask, "SpriteEvo_SkeletonDepthMask", tint, renderQueue);
                material.SetFloat(AlphaCutoffPropertyId, clampedCutoff);
                depthMaskMaterials.Add(key, material);
            }

            return material;
        }

        internal Material GetOutlineMaterial(SkeletonDrawSegment segment, Color tint, Shader customOutlineShader, int? renderQueue)
        {
            Shader shader = customOutlineShader != null ? customOutlineShader : SkeletonShaders.Outline;
            OutlineMaterialKey key = new(segment.Texture, tint, shader, renderQueue);

            if (!outlineMaterials.TryGetValue(key, out Material material))
            {
                PruneDestroyedTextureMaterials();
                material = CreateMaterial(segment.Texture, shader, "SpriteEvo_SkeletonOutline", tint, renderQueue);
                outlineMaterials.Add(key, material);
            }

            return material;
        }

        internal void ClearMaterialCaches()
        {
            ReleaseMaterialDictionary(mapMaterials);
            ReleaseMaterialDictionary(depthMaskMaterials);
            ReleaseMaterialDictionary(outlineMaterials);
            premultipliedMaterials.Clear();
        }

        static void ReleaseMaterialDictionary<TKey>(Dictionary<TKey, Material> table)
        {
            if (table.Count == 0) return;

            foreach (Material mat in table.Values)
            {
                if (mat != null)
                {
                    ReleaseMaterial(mat);
                }
            }
            table.Clear();
        }

        internal void PruneDestroyedTextureMaterials()
        {
            PruneDeadTextureDictionary(mapMaterials, static key => key.Texture, premultipliedMaterials);
            PruneDeadTextureDictionary(depthMaskMaterials, static key => key.Texture, null);
            PruneDeadTextureDictionary(outlineMaterials, static key => key.Texture, null);
        }

        static void PruneDeadTextureDictionary<TKey>(
            Dictionary<TKey, Material> table,
            Func<TKey, Texture2D> textureSelector,
            HashSet<Material> pmaSet)
        {
            if (table.Count == 0) return;

            List<TKey> deadKeys = null;
            foreach (KeyValuePair<TKey, Material> pair in table)
            {
                if (textureSelector(pair.Key) == null)
                {
                    deadKeys ??= [];
                    deadKeys.Add(pair.Key);
                }
            }
            if (deadKeys == null) return;

            for (int index = 0; index < deadKeys.Count; index++)
            {
                if (table.Remove(deadKeys[index], out Material deadMat) && deadMat != null)
                {
                    pmaSet?.Remove(deadMat);
                    ReleaseMaterial(deadMat);
                }
            }
        }

        Material CreateMaterial(Texture2D texture, Shader shader, string fallbackShaderLabel, Color tint, int? renderQueue)
        {
            string shaderLabel = shader != null && !string.IsNullOrEmpty(shader.name) ? shader.name : fallbackShaderLabel;
            string namePrefix = texture != null && !string.IsNullOrEmpty(texture.name) ? texture.name : debugFileStem;
            Material material = new(shader)
            {
                name = namePrefix + "_" + shaderLabel,
                mainTexture = texture,
                color = tint
            };
            if (renderQueue.HasValue)
            {
                material.renderQueue = renderQueue.Value;
            }
            return material;
        }

        static Shader ResolveCustomShader(SkeletonDrawSegment segment, SkeletonRenderEffect effect)
        {
            if (!effect.Enabled) return null;

            if (segment.BlendMode == SkeletonBlendMode.Normal)
            {
                return segment.PremultipliedAlpha ? effect.NormalPremultipliedShader : effect.NormalStraightShader;
            }

            return effect.NonNormalShader;
        }

        internal bool IsPremultiplied(Material material) => premultipliedMaterials.Contains(material);

        internal void RetainInstance()
        {
            if (BackendAsset == null)
            {
                throw new ObjectDisposedException(nameof(SkeletonDataAsset));
            }
            if (instanceCount == 0 && Pool == null) throw new InvalidOperationException($"Asset '{Source.Id}' has no pool on first retain.");
            instanceCount++;
            if (instanceCount == 1)
            {
                Pool.NotifyInUse(this);
            }
        }

        internal void ReleaseInstance()
        {
            if (instanceCount == 0) throw new InvalidOperationException($"Asset '{Source.Id}' released without a reference.");
            if (instanceCount == 1 && Pool == null) throw new InvalidOperationException($"Asset '{Source.Id}' has no pool on last release.");
            if (--instanceCount == 0)
            {
                Pool.NotifyUnused(this);
            }
        }

        internal void ReleaseResources()
        {
            foreach (Material material in mapMaterials.Values)
            {
                ReleaseMaterial(material);
            }
            foreach (Material material in depthMaskMaterials.Values)
            {
                ReleaseMaterial(material);
            }
            foreach (Material material in outlineMaterials.Values)
            {
                ReleaseMaterial(material);
            }
            premultipliedMaterials.Clear();
            mapMaterials.Clear();
            depthMaskMaterials.Clear();
            outlineMaterials.Clear();
            BackendAsset?.Dispose();
            BackendAsset = null;
            Pool = null;
        }

        // RimWorld 1.7 的 UnityEngine.Material 未实现 IDisposable，销毁前需显式释放底层 Waylith 材质绑定。
        static void ReleaseMaterial(Material material)
        {
            if (material == null) return;
            material.engineMaterial?.Dispose();
            UnityEngine.Object.Destroy(material);
        }
    }

    // 借出期间保持共享 SkeletonDataAsset 的引用计数，防止闲置上限为 0 时被资源池立即释放。
    public class SkeletonAssetLease : IDisposable
    {
        SkeletonDataAsset asset;
        bool disposed;

        public SkeletonDataAsset Asset => disposed ? null : asset;

        public bool IsValid => !disposed && asset != null && !asset.IsDisposed;

        internal SkeletonAssetLease(SkeletonDataAsset asset)
        {
            asset.RetainInstance();
            this.asset = asset;
        }

        public void Dispose()
        {
            if (disposed) return;

            disposed = true;
            SkeletonDataAsset owned = asset;
            asset = null;
            owned?.ReleaseInstance();
        }
    }
}
