using SpriteEvo.Runtime;
using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

#if SPINE42
using Spine;
namespace Spine42.Waylith.Runtime;
#else
namespace Spine38.Waylith.Runtime;
#endif

internal partial class SkeletonRuntime : ISkeletonPoseContext
{
    struct SubtreeLocalPose
    {
        public Bone Bone;
        public float X;
        public float Y;
        public float Rotation;
        public float ScaleX;
        public float ScaleY;
        public float ShearX;
        public float ShearY;
    }

    Action<ISkeletonPoseContext> poseModifier;
    float[] poseVertices;
    List<SubtreeLocalPose> subtreePoses;

    public int InstanceId => instanceId;

    public void SetPoseModifier(Action<ISkeletonPoseContext> modifier)
    {
        if (disposed || ReferenceEquals(poseModifier, modifier)) return;

        poseModifier = modifier;
        posePending = true;
        poseModifierPending = false;
        geometryDirty = true;
    }

    public void InvalidatePose()
    {
        if (disposed) return;

        posePending = true;
        poseModifierPending = false;
        geometryDirty = true;
    }

    void InvokePoseModifier()
    {
        Action<ISkeletonPoseContext> modifier = poseModifier;
        if (modifier == null || disposed) return;

        try
        {
            modifier(this);
        }
        catch (Exception exception)
        {
            int key = Gen.HashCombine(
                (asset.Id ?? string.Empty).GetHashCode(),
                exception.GetType().FullName.GetHashCode());
            Log.ErrorOnce($"[SpriteEvo] Exception in pose modifier for '{asset.Id}': {exception}", key);
        }
    }

    public int FindBoneIndex(string boneName)
    {
        if (disposed || string.IsNullOrEmpty(boneName)) return -1;

        ExposedList<Bone> bones = skeleton.Bones;
        Bone[] items = bones.Items;
        int count = bones.Count;
        for (int index = 0; index < count; index++)
        {
            if (items[index].Data.Name == boneName) return index;
        }
        return -1;
    }

    public int FindSlotIndex(string slotName)
    {
        if (disposed || string.IsNullOrEmpty(slotName)) return -1;

        ExposedList<Slot> slots = skeleton.Slots;
        Slot[] items = slots.Items;
        int count = slots.Count;
        for (int index = 0; index < count; index++)
        {
            if (items[index].Data.Name == slotName) return index;
        }
        return -1;
    }

    public bool IsSlotAttachmentVisible(int slotIndex, float minAlpha)
    {
        if (disposed) return false;

        ExposedList<Slot> slots = skeleton.Slots;
        if ((uint)slotIndex >= (uint)slots.Count) return false;

        Slot slot = slots.Items[slotIndex];
        return slot.Bone.Active && slot.Attachment != null && slot.A > minAlpha;
    }

    public bool TryGetBone(int boneIndex, out SkeletonPoseBone bone)
    {
        bone = default;
        if (disposed) return false;

        ExposedList<Bone> bones = skeleton.Bones;
        if ((uint)boneIndex >= (uint)bones.Count) return false;

        Bone raw = bones.Items[boneIndex];
        if (!raw.Active) return false;

        bool mirrored = (((double)raw.A * raw.D) - ((double)raw.B * raw.C)) < 0.0;
        bone = new SkeletonPoseBone(
            boneIndex,
            new Vector2(raw.WorldX, raw.WorldY),
            raw.WorldRotationX,
            new Vector2(raw.WorldScaleX, raw.WorldScaleY),
            raw.Active,
            mirrored);
        return true;
    }

    public bool TryReadSlotEdge(int slotIndex, int frontVertexIndex, int backVertexIndex, out SkeletonSlotEdge edge)
    {
        edge = default;
        if (!TryComputeSlotWorldVertices(slotIndex, out float[] vertices, out int coordinateCount)) return false;

        int vertexCount = coordinateCount / 2;
        if ((uint)frontVertexIndex >= (uint)vertexCount || (uint)backVertexIndex >= (uint)vertexCount) return false;

        int frontOffset = frontVertexIndex * 2;
        int backOffset = backVertexIndex * 2;
        float dx = vertices[frontOffset] - vertices[backOffset];
        float dy = vertices[frontOffset + 1] - vertices[backOffset + 1];
        float length = (float)Math.Sqrt((dx * dx) + (dy * dy));
        if (!float.IsFinite(length) || length <= 0.000001f) return false;

        dx /= length;
        dy /= length;
        float tolerance = length * 0.0001f;
        if (!TryResolveFrontPoint(vertices, coordinateCount, dx, dy, tolerance, out Vector2 frontPoint, out float frontProjection))
        {
            return false;
        }

        edge = new SkeletonSlotEdge(new Vector2(dx, dy), length, frontPoint, frontProjection);
        return true;
    }

    public bool TryReadSlotFrontPoint(int slotIndex, Vector2 direction, float tolerance, out Vector2 frontPoint, out float frontProjection)
    {
        frontPoint = Vector2.zero;
        frontProjection = 0f;
        if (!float.IsFinite(direction.x) || !float.IsFinite(direction.y) || !float.IsFinite(tolerance) || tolerance < 0f)
        {
            return false;
        }

        float dirLen = (float)Math.Sqrt((direction.x * direction.x) + (direction.y * direction.y));
        if (dirLen <= 0.000001f) return false;

        if (!TryComputeSlotWorldVertices(slotIndex, out float[] vertices, out int coordinateCount)) return false;

        return TryResolveFrontPoint(
            vertices,
            coordinateCount,
            direction.x / dirLen,
            direction.y / dirLen,
            tolerance,
            out frontPoint,
            out frontProjection);
    }

    public bool SetBoneWorldRotation(int boneIndex, float worldRotationDegrees)
    {
        if (disposed || !float.IsFinite(worldRotationDegrees)) return false;

        ExposedList<Bone> bones = skeleton.Bones;
        if ((uint)boneIndex >= (uint)bones.Count) return false;

        Bone bone = bones.Items[boneIndex];
        if (!bone.Active) return false;

        return ApplyBoneWorldTransform(bone, false, Vector2.zero, worldRotationDegrees);
    }

    public bool SetBoneWorldPositionAndRotation(int boneIndex, Vector2 worldPosition, float worldRotationDegrees)
    {
        if (disposed ||
            !float.IsFinite(worldPosition.x) ||
            !float.IsFinite(worldPosition.y) ||
            !float.IsFinite(worldRotationDegrees))
        {
            return false;
        }

        ExposedList<Bone> bones = skeleton.Bones;
        if ((uint)boneIndex >= (uint)bones.Count) return false;

        Bone bone = bones.Items[boneIndex];
        if (!bone.Active) return false;

        return ApplyBoneWorldTransform(bone, true, worldPosition, worldRotationDegrees);
    }

    bool TryComputeSlotWorldVertices(int slotIndex, out float[] vertices, out int coordinateCount)
    {
        vertices = null;
        coordinateCount = 0;
        if (disposed) return false;

        ExposedList<Slot> slots = skeleton.Slots;
        if ((uint)slotIndex >= (uint)slots.Count) return false;

        Slot slot = slots.Items[slotIndex];
        if (!slot.Bone.Active || slot.Attachment == null || slot.A <= 0.001f) return false;

        if (slot.Attachment is MeshAttachment mesh)
        {
            coordinateCount = mesh.WorldVerticesLength;
            if (coordinateCount < 4) return false;

            EnsurePoseVertices(coordinateCount);
            mesh.ComputeWorldVertices(slot, 0, coordinateCount, poseVertices, 0, 2);
            vertices = poseVertices;
            return true;
        }

        if (slot.Attachment is RegionAttachment region)
        {
            coordinateCount = 8;
            EnsurePoseVertices(8);
#if SPINE42
            region.ComputeWorldVertices(slot, poseVertices, 0, 2);
#else
            region.ComputeWorldVertices(slot.Bone, poseVertices, 0, 2);
#endif
            vertices = poseVertices;
            return true;
        }

        return false;
    }

    void EnsurePoseVertices(int required)
    {
        if (poseVertices == null || poseVertices.Length < required)
        {
            int nextSize = poseVertices == null ? Math.Max(64, required) : Math.Max(required, poseVertices.Length * 2);
            poseVertices = new float[nextSize];
        }
    }

    static bool TryResolveFrontPoint(
        float[] vertices,
        int coordinateCount,
        float dx,
        float dy,
        float tolerance,
        out Vector2 frontPoint,
        out float frontProjection)
    {
        float maxProjection = float.MinValue;
        for (int index = 0; index < coordinateCount; index += 2)
        {
            float projection = (vertices[index] * dx) + (vertices[index + 1] * dy);
            if (projection > maxProjection) maxProjection = projection;
        }

        if (!float.IsFinite(maxProjection) || maxProjection == float.MinValue)
        {
            frontPoint = Vector2.zero;
            frontProjection = 0f;
            return false;
        }

        float sumX = 0f;
        float sumY = 0f;
        int count = 0;
        float threshold = maxProjection - tolerance;
        for (int index = 0; index < coordinateCount; index += 2)
        {
            float vx = vertices[index];
            float vy = vertices[index + 1];
            if ((vx * dx) + (vy * dy) >= threshold)
            {
                sumX += vx;
                sumY += vy;
                count++;
            }
        }

        if (count <= 0)
        {
            frontPoint = Vector2.zero;
            frontProjection = 0f;
            return false;
        }

        frontPoint = new Vector2(sumX / count, sumY / count);
        frontProjection = maxProjection;
        return true;
    }

    bool ApplyBoneWorldTransform(Bone root, bool overridePosition, Vector2 worldPosition, float worldRotationDegrees)
    {
        // 先抓取后代相对父骨的后约束本地姿态，避免父骨改写后丢掉子骨（如武器齿轮 IK）的已解算约束。
        subtreePoses ??= new List<SubtreeLocalPose>(16);
        subtreePoses.Clear();
        CollectDescendants(root, subtreePoses);

        ExtractLocalPose(root, out float localX, out float localY, out float _, out float scaleX, out float scaleY, out float shearX, out float shearY);

        if (overridePosition)
        {
            Bone parent = root.Parent;
            if (parent == null)
            {
                float sx = skeleton.ScaleX;
                float sy = skeleton.ScaleY;
                localX = Math.Abs(sx) > 0.000001f ? (worldPosition.x - skeleton.X) / sx : 0f;
                localY = Math.Abs(sy) > 0.000001f ? (worldPosition.y - skeleton.Y) / sy : 0f;
            }
            else
            {
                parent.WorldToLocal(worldPosition.x, worldPosition.y, out localX, out localY);
            }
        }

        float localRotation = SolveLocalRotation(root, worldRotationDegrees, scaleX, shearX);
        root.UpdateWorldTransform(localX, localY, localRotation, scaleX, scaleY, shearX, shearY);

        // 对 NoRotationOrReflection 或带切变的非标准继承模式补做一次角度校准，保证结果精准对齐目标角。
        float residual = WrapDegrees(worldRotationDegrees - root.WorldRotationX);
        if (Math.Abs(residual) > 0.001f && !IsNormalOrNoScale(root))
        {
            localRotation += residual;
            root.UpdateWorldTransform(localX, localY, localRotation, scaleX, scaleY, shearX, shearY);
        }

        for (int index = 0; index < subtreePoses.Count; index++)
        {
            SubtreeLocalPose child = subtreePoses[index];
            child.Bone.UpdateWorldTransform(
                child.X,
                child.Y,
                child.Rotation,
                child.ScaleX,
                child.ScaleY,
                child.ShearX,
                child.ShearY);
        }

        subtreePoses.Clear();
        return true;
    }

    static void CollectDescendants(Bone parent, List<SubtreeLocalPose> results)
    {
        ExposedList<Bone> children = parent.Children;
        Bone[] items = children.Items;
        int count = children.Count;
        for (int index = 0; index < count; index++)
        {
            Bone child = items[index];
            if (!child.Active) continue;

            ExtractLocalPose(child, out float x, out float y, out float rot, out float sx, out float sy, out float shx, out float shy);
            results.Add(new SubtreeLocalPose
            {
                Bone = child,
                X = x,
                Y = y,
                Rotation = rot,
                ScaleX = sx,
                ScaleY = sy,
                ShearX = shx,
                ShearY = shy
            });
            CollectDescendants(child, results);
        }
    }

    static bool IsNormalInheritance(Bone bone)
    {
#if SPINE42
        return bone.Inherit == Inherit.Normal;
#else
        return bone.Data.TransformMode == TransformMode.Normal;
#endif
    }

    static bool IsOnlyTranslation(Bone bone)
    {
#if SPINE42
        return bone.Inherit == Inherit.OnlyTranslation;
#else
        return bone.Data.TransformMode == TransformMode.OnlyTranslation;
#endif
    }

    static bool IsNormalOrNoScale(Bone bone)
    {
#if SPINE42
        Inherit mode = bone.Inherit;
        return mode == Inherit.Normal || mode == Inherit.NoScale || mode == Inherit.NoScaleOrReflection;
#else
        TransformMode mode = bone.Data.TransformMode;
        return mode == TransformMode.Normal || mode == TransformMode.NoScale || mode == TransformMode.NoScaleOrReflection;
#endif
    }

    static void ExtractLocalPose(
        Bone bone,
        out float x,
        out float y,
        out float rotation,
        out float scaleX,
        out float scaleY,
        out float shearX,
        out float shearY)
    {
        Bone parent = bone.Parent;
        if (parent != null && IsNormalInheritance(bone))
        {
            float pa = parent.A;
            float pb = parent.B;
            float pc = parent.C;
            float pd = parent.D;
            float det = (pa * pd) - (pb * pc);
            if (Math.Abs(det) > 0.00000001f)
            {
                float invDet = 1f / det;
                float dx = bone.WorldX - parent.WorldX;
                float dy = bone.WorldY - parent.WorldY;
                x = ((dx * pd) - (dy * pb)) * invDet;
                y = ((dy * pa) - (dx * pc)) * invDet;

                float ra = ((pd * bone.A) - (pb * bone.C)) * invDet;
                float rb = ((pd * bone.B) - (pb * bone.D)) * invDet;
                float rc = ((pa * bone.C) - (pc * bone.A)) * invDet;
                float rd = ((pa * bone.D) - (pc * bone.B)) * invDet;

                shearX = 0f;
                scaleX = (float)Math.Sqrt((ra * ra) + (rc * rc));
                if (scaleX > 0.0001f)
                {
                    float lenY = (float)Math.Sqrt((rb * rb) + (rd * rd));
                    rotation = (float)(Math.Atan2(rc, ra) * (180.0 / Math.PI));
                    if (lenY > 0.0001f)
                    {
                        float rdet = (ra * rd) - (rb * rc);
                        float dot = (ra * rb) + (rc * rd);
                        if (rdet >= 0f)
                        {
                            scaleY = lenY;
                            shearY = (float)(Math.Atan2(-dot, rdet) * (180.0 / Math.PI));
                        }
                        else
                        {
                            scaleY = -lenY;
                            shearY = (float)(Math.Atan2(dot, -rdet) * (180.0 / Math.PI));
                        }
                    }
                    else
                    {
                        scaleY = 0f;
                        shearY = 0f;
                    }
                }
                else
                {
                    scaleX = 0f;
                    scaleY = (float)Math.Sqrt((rb * rb) + (rd * rd));
                    shearY = 0f;
                    rotation = scaleY > 0.0001f
                        ? (float)(Math.Atan2(rd, rb) * (180.0 / Math.PI)) - 90f
                        : 0f;
                }
                return;
            }
        }

#if SPINE42
        x = bone.AX;
        y = bone.AY;
        rotation = bone.AppliedRotation;
        scaleX = bone.AScaleX;
        scaleY = bone.AScaleY;
        shearX = bone.AShearX;
        shearY = bone.AShearY;
#else
        x = bone.X;
        y = bone.Y;
        rotation = bone.Rotation;
        scaleX = bone.ScaleX;
        scaleY = bone.ScaleY;
        shearX = bone.ShearX;
        shearY = bone.ShearY;
#endif
    }

    float SolveLocalRotation(Bone bone, float worldRotationDegrees, float scaleX, float shearX)
    {
        float radians = worldRotationDegrees * (float)(Math.PI / 180.0);
        float wx = (float)Math.Cos(radians);
        float wy = (float)Math.Sin(radians);
        if (scaleX < 0f)
        {
            wx = -wx;
            wy = -wy;
        }

        Bone parent = bone.Parent;
        if (parent == null || IsOnlyTranslation(bone))
        {
            float sx = Math.Abs(skeleton.ScaleX) > 0.000001f ? skeleton.ScaleX : 1f;
            float sy = Math.Abs(skeleton.ScaleY) > 0.000001f ? skeleton.ScaleY : 1f;
            return (float)(Math.Atan2(wy / sy, wx / sx) * (180.0 / Math.PI)) - shearX;
        }

        if (IsNormalOrNoScale(bone))
        {
            float pa = parent.A;
            float pb = parent.B;
            float pc = parent.C;
            float pd = parent.D;
            float det = (pa * pd) - (pb * pc);
            if (Math.Abs(det) > 0.00000001f)
            {
                float invDet = 1f / det;
                float lx = ((pd * wx) - (pb * wy)) * invDet;
                float ly = ((pa * wy) - (pc * wx)) * invDet;
                return (float)(Math.Atan2(ly, lx) * (180.0 / Math.PI)) - shearX;
            }
        }

        return bone.Rotation + WrapDegrees(worldRotationDegrees - bone.WorldRotationX);
    }

    static float WrapDegrees(float degrees)
    {
        degrees %= 360f;
        if (degrees > 180f) degrees -= 360f;
        if (degrees < -180f) degrees += 360f;
        return degrees;
    }
}
