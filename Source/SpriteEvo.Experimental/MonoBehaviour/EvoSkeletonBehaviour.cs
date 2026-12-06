#if RIMWORLD_1_7
using System;
using System.Collections.Generic;
using global::RimUnity;
using SpriteEvo.Rendering;
using SpriteEvo.Runtime;
using Verse;
using CoreColor = UnityEngine.Color;
using CoreColor32 = UnityEngine.Color32;
using CoreMatrix4x4 = UnityEngine.Matrix4x4;
using CoreTexture2D = UnityEngine.Texture2D;
using CoreVector2 = UnityEngine.Vector2;

namespace SpriteEvo.Experimental.RimUnity;

public enum EvoRimUnityRenderMode
{
    DirectWaylith,
    RimUnityMeshRenderer
}

public class EvoSkeletonBehaviour : MonoBehaviour
{
    [SerializeField] string skeletonDefName = "";
    [SerializeField] string variantId = "";
    [SerializeField] SkeletonFacing facing = SkeletonFacing.South;
    [SerializeField] EvoRimUnityRenderMode renderMode = EvoRimUnityRenderMode.DirectWaylith;
    [SerializeField] bool syncRimWorldTime = true;
    [SerializeField] float maxSlotDepthSpan = 0.03f;
    [SerializeField] Shader shadowCaster = null;

    readonly List<Vector3> positions = new();
    readonly List<Vector2> uvs = new();
    readonly List<Color32> colors = new();
    readonly List<Vector4> darkColors = new();
    readonly List<int> indices = new();
    readonly Dictionary<(CoreTexture2D, SkeletonBlendMode, bool, bool), Material> materials = new();
    List<(CoreTexture2D, SkeletonBlendMode, bool, bool)> staleMaterialKeys;
    Material[] slots = Array.Empty<Material>();
    bool[] slotPremultiplied = Array.Empty<bool>();
    int uploadedSubmeshCount;
    Mesh mesh;
    MeshFilter filter;
    MeshRenderer meshRenderer;
    SkeletonAnimatorBase animator;
    ISkeletonInstance uploadedInstance;
    int uploadedVersion;
    bool ownsFilter;
    bool ownsRenderer;
    bool hasSavedShadowCastingMode;
    global::RimUnity.Rendering.ShadowCastingMode savedShadowCastingMode;
    bool destroyed;
    bool lastHorizontalWest;
    bool uploadedFlip;
    CoreColor uploadedTint;

    public ISkeletonController Controller => animator;

    public EvoRimUnityRenderMode RenderMode
    {
        get => renderMode;
        set
        {
            if (renderMode == value) return;
            DetachMesh();
            renderMode = value;
        }
    }

    void OnEnable()
    {
        if (animator != null || string.IsNullOrEmpty(skeletonDefName)) return;
        SkeletonDefBase def = DefDatabase<SpineSkeletonDef>.GetNamedSilentFail(skeletonDefName);
        if (def == null) def = DefDatabase<SpineEffectDef>.GetNamedSilentFail(skeletonDefName);
        if (!TrySetSkeleton(def, variantId))
        {
            Log.Warning($"[SpriteEvo] 无法载入世界骨架 {skeletonDefName}，变体 {variantId}。");
        }
    }

    public bool TrySetSkeleton(SkeletonDefBase def, string variantId)
    {
        if (destroyed || !SkeletonUtil.TryCreateAnimator(def, variantId, out SkeletonAnimatorBase next)) return false;
        DetachMesh();
        lastHorizontalWest = false;
        SkeletonAnimatorBase previous = animator;
        animator = next;
        if (previous != null) previous.Dispose();
        ClearMaterials();
        return true;
    }

    void Update()
    {
        SkeletonAnimatorBase current = animator;
        if (current == null || current.IsDisposed) return;
        current.NotifyFacingChanged(facing);
        SkeletonHostUtil.UpdateHorizontalFacing(current.Model.ResolveFlipMode(), new Rot4((int)facing), ref lastHorizontalWest);
        float delta = Time.deltaTime;
        if (syncRimWorldTime)
        {
            // Find.TickManager 直接读取 Current.Game.tickManager，菜单中可能还没有 Game。
            TickManager ticks = Current.Game == null ? null : Find.TickManager;
            delta = ticks == null || ticks.Paused ? 0f : ticks.TicksThisFrame / 60f;
        }
        if (delta > 0f) current.Advance(delta);
        if (current != animator || current.IsDisposed || !isActiveAndEnabled) return;

        if (renderMode == EvoRimUnityRenderMode.RimUnityMeshRenderer)
        {
            UpdateMesh(current);
            return;
        }

        DetachMesh();
        SkeletonRenderEffect effect = default;
        SkeletonMapMeshes meshes = current.PrepareMeshes(facing, maxSlotDepthSpan, effect);
        if (current != animator || current.IsDisposed || !isActiveAndEnabled) return;
        Matrix4x4 world = transform.localToWorldMatrix;
        if (ShouldFlip(current)) world *= Matrix4x4.Scale(new Vector3(-1f, 1f, 1f));
        CoreMatrix4x4 matrix = ToCoreMatrix(world);
        CoreColor tint = current.Color;
        SkeletonDraw.Submit(current, meshes, in matrix, in tint, in effect, gameObject.layer);
    }

    bool ShouldFlip(SkeletonAnimatorBase current) => SkeletonHostUtil.GetEffectiveFlipX(
        current.Model.ResolveFlipMode(), new Rot4((int)facing), current.FlipX, lastHorizontalWest);

    static CoreMatrix4x4 ToCoreMatrix(Matrix4x4 source)
    {
        // 两端的一维索引顺序不同，按行列字段复制，不转置。
        return new CoreMatrix4x4
        {
            m00 = source.m00, m01 = source.m01, m02 = source.m02, m03 = source.m03,
            m10 = source.m10, m11 = source.m11, m12 = source.m12, m13 = source.m13,
            m20 = source.m20, m21 = source.m21, m22 = source.m22, m23 = source.m23,
            m30 = source.m30, m31 = source.m31, m32 = source.m32, m33 = source.m33
        };
    }

    void UpdateMesh(SkeletonAnimatorBase current)
    {
        ISkeletonInstance instance = current.PrepareGraphicInstance(facing);
        if (current != animator || current.IsDisposed || !isActiveAndEnabled) return;
        if (instance == null)
        {
            DetachMesh();
            return;
        }

        if (mesh == null)
        {
            filter = GetComponent<MeshFilter>();
            meshRenderer = GetComponent<MeshRenderer>();
            if ((filter == null && meshRenderer != null) || (filter != null && filter.sharedMesh != null)
                || (meshRenderer != null && meshRenderer.sharedMaterials.Length > 0))
            {
                Log.Error("[SpriteEvo] 世界骨架需要专用节点；请移除已有网格和材质，已有 MeshRenderer 须配有 MeshFilter。");
                enabled = false;
                return;
            }
            ownsFilter = filter == null;
            ownsRenderer = meshRenderer == null;
            if (ownsFilter) filter = gameObject.AddComponent<MeshFilter>();
            if (ownsRenderer)
            {
                meshRenderer = gameObject.AddComponent<MeshRenderer>();
                if (shadowCaster != null)
                {
                    meshRenderer.shadowCastingMode = global::RimUnity.Rendering.ShadowCastingMode.On;
                }
            }
            else if (shadowCaster != null && meshRenderer.shadowCastingMode == global::RimUnity.Rendering.ShadowCastingMode.Off)
            {
                savedShadowCastingMode = meshRenderer.shadowCastingMode;
                hasSavedShadowCastingMode = true;
                meshRenderer.shadowCastingMode = global::RimUnity.Rendering.ShadowCastingMode.On;
            }
            mesh = new Mesh { indexFormat = IndexFormat.UInt32 };
            mesh.MarkDynamic();
        }

        if (current.Model.MeshRender.WriteDepth)
        {
            string modelId = current.Model.Id ?? skeletonDefName ?? nameof(EvoSkeletonBehaviour);
            Log.WarningOnce(
                $"[SpriteEvo] EvoSkeletonBehaviour('{modelId}') 在 RimUnityMeshRenderer 模式下不支持 writeDepth / depthAlphaCutoff 独立深度遮罩提交；需要一致遮挡请改用 DirectWaylith 模式。",
                modelId.GetHashCode() ^ 0x41a8c21);
        }

        bool flip = ShouldFlip(current);
        bool geometryChanged = uploadedInstance != instance || uploadedVersion != instance.GeometryVersion || uploadedFlip != flip;
        if (geometryChanged)
        {
            WriteMesh(instance, current, flip);
            uploadedFlip = flip;
            uploadedInstance = instance;
            uploadedVersion = instance.GeometryVersion;
            filter.sharedMesh = mesh;
            meshRenderer.sharedMaterials = slots;
        }
        CoreColor tint = current.Model.MeshRender.SkeletonColor ?? CoreColor.white;
        tint *= current.Color;
        if (!geometryChanged && tint.Equals(uploadedTint)) return;
        uploadedTint = tint;
        CoreColor premultiplied = SkeletonColorMath.Premultiply(in tint);
        for (int i = 0; i < uploadedSubmeshCount; i++)
        {
            Material slotMaterial = slots[i];
            if (slotMaterial == null) continue;
            CoreColor color = slotPremultiplied[i] ? premultiplied : tint;
            slotMaterial.color = new Color(color.r, color.g, color.b, color.a);
        }
    }

    void WriteMesh(ISkeletonInstance instance, SkeletonAnimatorBase current, bool flip)
    {
        int count = instance.SegmentCount;
        if (slots.Length < count) Array.Resize(ref slots, count);
        if (slotPremultiplied.Length < count) Array.Resize(ref slotPremultiplied, count);
        Array.Clear(slots, 0, slots.Length);
        Array.Clear(slotPremultiplied, 0, slotPremultiplied.Length);
        positions.Clear();
        uvs.Clear();
        colors.Clear();
        darkColors.Clear();
        float depth = current.Model.MeshRender.SlotDepth;
        float limit = maxSlotDepthSpan;
        if (current.Model.MeshRender.WriteDepth && (current.Model.MeshRender.RenderQueue ?? 2900) > 2500)
        {
            limit = limit > 0f ? Math.Min(limit, 0.03f) : 0.03f;
        }
        if (limit > 0f)
        {
            int highest = 0;
            for (int i = 0; i < count; i++)
            {
                List<int> slotOrders = instance.GetSegment(i).SlotOrders;
                if (slotOrders == null) continue;

                for (int orderIndex = 0; orderIndex < slotOrders.Count; orderIndex++)
                {
                    if (slotOrders[orderIndex] > highest) highest = slotOrders[orderIndex];
                }
            }
            if (highest > 0) depth = Math.Min(depth, limit / highest);
        }

        int submeshIndex = 0;
        for (int i = 0; i < count; i++)
        {
            SkeletonDrawSegment segment = instance.GetSegment(i);
            int segVertexCount = segment.Positions != null ? segment.Positions.Count : 0;
            if (segment.Texture == null ||
                segVertexCount == 0 ||
                segment.Indices == null ||
                segment.Indices.Count < 3 ||
                segment.UVs == null || segment.UVs.Count < segVertexCount ||
                segment.Colors == null || segment.Colors.Count < segVertexCount ||
                segment.SlotOrders == null || segment.SlotOrders.Count < segVertexCount)
            {
                continue;
            }

            bool hasDark = segment.HasDarkColor && segment.DarkColors != null && segment.DarkColors.Count >= segVertexCount;
            int start = positions.Count;
            for (int v = 0; v < segVertexCount; v++)
            {
                CoreVector2 p = segment.Positions[v];
                CoreVector2 uv = segment.UVs[v];
                CoreColor32 c = segment.Colors[v];
                CoreColor32 dark = hasDark ? segment.DarkColors[v] : default;
                positions.Add(new Vector3(flip ? -p.x : p.x, depth * segment.SlotOrders[v], p.y));
                uvs.Add(new Vector2(uv.x, uv.y));
                colors.Add(new Color32(c.r, c.g, c.b, c.a));
                darkColors.Add(new Vector4(dark.r, dark.g, dark.b, dark.a) / 255f);
            }
            indices.Clear();
            int usableIndices = segment.Indices.Count - (segment.Indices.Count % 3);
            for (int idx = 0; idx < usableIndices; idx += 3)
            {
                int i0 = segment.Indices[idx];
                int i1 = segment.Indices[idx + 1];
                int i2 = segment.Indices[idx + 2];
                if ((uint)i0 >= (uint)segVertexCount || (uint)i1 >= (uint)segVertexCount || (uint)i2 >= (uint)segVertexCount) continue;
                indices.Add(start + i0);
                indices.Add(start + i1);
                indices.Add(start + i2);
            }
            if (indices.Count == 0) continue;
            mesh.SetTriangles(indices, submeshIndex, false);
            (CoreTexture2D, SkeletonBlendMode, bool, bool) key = (segment.Texture, segment.BlendMode, segment.PremultipliedAlpha, segment.HasDarkColor);
            if (!materials.TryGetValue(key, out Material material))
            {
                PruneDestroyedTextureMaterials();
                Texture2D page = Texture2D.FromNative(segment.Texture.CoreTexture);
                Shader shader = EvoSkeletonWorldShaders.Get(segment.BlendMode, segment.PremultipliedAlpha, segment.HasDarkColor);
                material = new Material(shader) { mainTexture = page, shadowCaster = shadowCaster };
                if (current.Model.MeshRender.RenderQueue is int queue) material.renderQueue = queue;
                materials.Add(key, material);
            }
            slots[submeshIndex] = material;
            slotPremultiplied[submeshIndex] = segment.PremultipliedAlpha;
            submeshIndex++;
        }
        uploadedSubmeshCount = submeshIndex;
        mesh.subMeshCount = submeshIndex;
        mesh.SetVertices(positions);
        mesh.SetUVs(0, uvs);
        mesh.SetColors(colors);
        mesh.SetUVs(1, darkColors);
        mesh.RecalculateBounds();
    }

    internal bool TryGetBoneMatrix(string boneName, out Matrix4x4 world, out Vector3 localScale)
    {
        world = default;
        localScale = default;
        SkeletonAnimatorBase current = animator;
        if (current == null || !current.TryGetBoneLocalTransform(facing, boneName, out SkeletonBoneTransform bone)) return false;
        if (current != animator || current.IsDisposed) return false;
        Matrix4x4 local = Matrix4x4.identity;
        local.m00 = bone.A;
        local.m02 = bone.B;
        local.m20 = bone.C;
        local.m22 = bone.D;
        local.m03 = bone.Position.x;
        local.m23 = bone.Position.y;
        Matrix4x4 host = transform.localToWorldMatrix;
        bool flip = ShouldFlip(current);
        if (flip) host *= Matrix4x4.Scale(new Vector3(-1f, 1f, 1f));
        world = host * local;
        localScale = new Vector3(bone.Scale.x, 1f, (bone.Mirrored ^ flip) ? -bone.Scale.y : bone.Scale.y);
        return true;
    }

    public bool TryGetBoneWorldPose(string boneName, out Vector3 worldPosition, out Quaternion worldRotation, out Vector3 localScale)
    {
        worldPosition = default;
        worldRotation = Quaternion.identity;
        if (!TryGetBoneMatrix(boneName, out Matrix4x4 world, out localScale)) return false;
        worldPosition = world.MultiplyPoint3x4(Vector3.zero);
        worldRotation = BoneRotation(in world);
        return true;
    }

    internal static Quaternion BoneRotation(in Matrix4x4 matrix)
    {
        Vector3 right = matrix.MultiplyVector(Vector3.right);
        Vector3 up = Vector3.Cross(matrix.MultiplyVector(Vector3.forward), right);
        if (matrix.determinant < 0f) up = -up;
        Vector3 forward = Vector3.Cross(right, up);
        if (forward.sqrMagnitude < 1e-10f || up.sqrMagnitude < 1e-10f) return Quaternion.identity;
        return Quaternion.LookRotation(forward, up);
    }

    void DetachMesh()
    {
        if (mesh != null && filter != null && filter.sharedMesh == mesh) filter.sharedMesh = null;
        if (!ownsRenderer && hasSavedShadowCastingMode && meshRenderer != null)
        {
            meshRenderer.shadowCastingMode = savedShadowCastingMode;
            hasSavedShadowCastingMode = false;
        }
        uploadedInstance = null;
        uploadedSubmeshCount = 0;
    }

    void OnDisable() => DetachMesh();

    void PruneDestroyedTextureMaterials()
    {
        if (materials.Count == 0) return;

        staleMaterialKeys?.Clear();
        foreach (KeyValuePair<(CoreTexture2D, SkeletonBlendMode, bool, bool), Material> entry in materials)
        {
            if (entry.Key.Item1 == null || entry.Value == null)
            {
                staleMaterialKeys ??= new(4);
                staleMaterialKeys.Add(entry.Key);
            }
        }
        if (staleMaterialKeys == null || staleMaterialKeys.Count == 0) return;

        for (int index = 0; index < staleMaterialKeys.Count; index++)
        {
            (CoreTexture2D, SkeletonBlendMode, bool, bool) staleKey = staleMaterialKeys[index];
            if (materials.Remove(staleKey, out Material staleMaterial) && staleMaterial != null)
            {
                Destroy(staleMaterial);
            }
        }
        staleMaterialKeys.Clear();
    }

    void ClearMaterials()
    {
        if (meshRenderer != null && ReferenceEquals(meshRenderer.sharedMaterials, slots))
        {
            meshRenderer.sharedMaterials = Array.Empty<Material>();
        }
        Array.Clear(slots);
        foreach (Material material in materials.Values)
        {
            if (material != null) Destroy(material);
        }
        materials.Clear();
    }

    void OnDestroy()
    {
        if (destroyed) return;
        destroyed = true;
        DetachMesh();
        ClearMaterials();
        if (mesh != null) Destroy(mesh);
        mesh = null;
        if (ownsRenderer && meshRenderer != null) Destroy(meshRenderer);
        if (ownsFilter && filter != null) Destroy(filter);
        meshRenderer = null;
        filter = null;
        if (animator != null) animator.Dispose();
        animator = null;
    }
}
#endif
