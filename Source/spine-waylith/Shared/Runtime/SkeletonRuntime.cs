using SpriteEvo.Assets;
using SpriteEvo.Rendering;
using SpriteEvo.Runtime;
using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;
using Verse;

#if SPINE42
using Spine;
using Spine42.Waylith.Assets;
using SpineTrackEntry = Spine.TrackEntry;
namespace Spine42.Waylith.Runtime;
#else
using Spine38.Waylith.Assets;
using SpineTrackEntry = Spine38.TrackEntry;
namespace Spine38.Waylith.Runtime;
#endif

internal partial class SkeletonRuntime : ISkeletonInstance
{
    static int nextInstanceId;

    readonly int instanceId = Interlocked.Increment(ref nextInstanceId);
    readonly SkeletonRuntimeAsset asset;
    readonly Skeleton skeleton;
    readonly AnimationState state;
    readonly SkeletonMeshBuilder builder;

    readonly List<string> derivedOverlaySkins = [];
    readonly List<OverlaySkinLayer> overlaySkinLayers = [];
    Dictionary<Slot, string> attachmentOverrides;
#if SPINE42
    readonly bool inheritWorldMotion;
    readonly Vector2 physicsPositionFactor;
    readonly float physicsRotationFactor;
    Vector2? lastWorldPosition;
    float? lastWorldRotation;
    float physicsWindOffset;
    float physicsGravityOffset;
    float physicsMixScale = 1f;
    bool pendingPhysicsReset;
    float[] savedPhysicsValues;
#endif
    string baseSkin;
    Color color = Color.white;
    bool flipX;

    int? lastFacing;
    bool posePending = true;
    bool poseModifierPending;
    bool lastPoseUsedModifier;
    bool geometryDirty = true;
    bool inApplyPose;
    bool disposed;

    public string CurrentSkin => baseSkin;
    public string CurrentAnimation => GetAnimation(0);
    public bool CurrentLoop => GetLoop(0);
    public float TimeScale { get; private set; }
    public Color Color => color;
    public bool FlipX => flipX;
#if SPINE42
    public float PhysicsWind => physicsWindOffset;
    public float PhysicsGravity => physicsGravityOffset;
    public float PhysicsMixScale => physicsMixScale;
#else
    public float PhysicsWind => 0f;
    public float PhysicsGravity => 0f;
    public float PhysicsMixScale => 1f;
#endif
    public int GeometryVersion { get; private set; }
    public int SegmentCount => builder.ActiveSegmentCount;

    public SkeletonRuntime(
        SkeletonRuntimeAsset asset,
        in SkeletonInstanceOptions options,
        byte[] visibleDirections)
    {
        if (asset == null)
        {
            throw new InvalidOperationException("Cannot create SkeletonRuntime without a loaded SkeletonRuntimeAsset.");
        }
        if (!float.IsFinite(options.TimeScale) || options.TimeScale < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(options));
        }

        this.asset = asset;
        skeleton = new Skeleton(asset.SkeletonData);
        state = new AnimationState(asset.AnimationStateData);
        state.Complete += Notify_AnimationCompleted;
        state.Event += Notify_AnimationEvent;
        builder = new SkeletonMeshBuilder(asset.SkeletonData, options.UseClipping, visibleDirections);
#if SPINE42
        inheritWorldMotion = options.WorldMotion;
        physicsPositionFactor = new Vector2(
            float.IsFinite(options.PhysicsPositionFactor.x) ? options.PhysicsPositionFactor.x : 1f,
            float.IsFinite(options.PhysicsPositionFactor.y) ? options.PhysicsPositionFactor.y : 1f);
        physicsRotationFactor = float.IsFinite(options.PhysicsRotationFactor) ? options.PhysicsRotationFactor : 1f;
#endif
        TimeScale = options.TimeScale;
        string label = !string.IsNullOrEmpty(options.DebugLabel) ? options.DebugLabel : asset.Id;
        string requestedSkin = options.Skin;
        if (!string.IsNullOrEmpty(requestedSkin) && skeleton.Data.FindSkin(requestedSkin) == null &&
            !(requestedSkin == "default" && skeleton.Data.DefaultSkin == null))
        {
            if (options.StrictValidation)
            {
                throw new InvalidOperationException($"Skin not found in Spine asset '{label}': {requestedSkin}.");
            }
            Log.WarningOnce(
                $"[SpriteEvo] Skin not found in Spine asset '{label}': {requestedSkin}; falling back to default skin.",
                Gen.HashCombine((label ?? string.Empty).GetHashCode(), requestedSkin.GetHashCode()));
            baseSkin = skeleton.Data.DefaultSkin?.Name;
        }
        else
        {
            baseSkin = requestedSkin;
        }

        ApplyAppearance();
        if (!string.IsNullOrEmpty(options.InitialAnimation) && !SetAnimation(options.InitialAnimation, options.Loop))
        {
            if (options.StrictValidation)
            {
                throw new InvalidOperationException($"Initial animation not found in Spine asset '{label}': {options.InitialAnimation}.");
            }
            Log.WarningOnce(
                $"[SpriteEvo] Initial animation not found in Spine asset '{label}': {options.InitialAnimation}; skipped.",
                Gen.HashCombine((label ?? string.Empty).GetHashCode(), options.InitialAnimation.GetHashCode()));
        }
    }

    public SkeletonDrawSegment GetSegment(int index)
    {
        SkeletonRenderSegment segment = builder.Segments[index];
        return new SkeletonDrawSegment(
            segment.Positions,
            segment.UVs,
            segment.Colors,
            segment.DarkColors,
            segment.Indices,
            segment.SlotOrders,
            segment.Texture,
            (SkeletonBlendMode)segment.BlendMode,
            segment.PremultipliedAlpha,
            segment.HasDarkColor);
    }

    public bool HasSkin(string skinName)
    {
        return !disposed && !string.IsNullOrEmpty(skinName) && skeleton.Data.FindSkin(skinName) != null;
    }

    public bool HasSlot(string slotName)
    {
        return !disposed && !string.IsNullOrEmpty(slotName) && skeleton.FindSlot(slotName) != null;
    }

    public bool HasAttachment(string slotName, string attachmentName)
    {
        if (disposed || string.IsNullOrEmpty(slotName) || string.IsNullOrEmpty(attachmentName)) return false;

        Slot slot = skeleton.FindSlot(slotName);
        return slot != null && skeleton.GetAttachment(slot.Data.Index, attachmentName) != null;
    }

    public bool SetAnimation(string animationName, bool loop)
    {
        return SetAnimation(0, animationName, loop);
    }

    public bool SetTimeScale(float value)
    {
        if (disposed || !float.IsFinite(value) || value < 0f) return false;
        TimeScale = value;
        return true;
    }

    // 运行期整体染色由地图 MaterialPropertyBlock 与 UI 绘制桥接统一乘算，避免每帧调色重传网格并保留雕像覆写语义。
    public bool SetColor(Color value)
    {
        if (disposed || !SkeletonColorMath.IsFinite(in value)) return false;
        color = value;
        return true;
    }

    public bool SetFlipX(bool value)
    {
        if (disposed) return false;
        flipX = value;
        return true;
    }

    public bool SetSkin(string skinName) => SetBaseSkin(skinName);

    public bool SetBaseSkin(string skinName)
    {
        if (disposed || string.IsNullOrEmpty(skinName) || skeleton.Data.FindSkin(skinName) == null)
        {
            return false;
        }
        if (baseSkin != skinName)
        {
            baseSkin = skinName;
            ApplyAppearance();
        }
        return true;
    }

    public bool SetOverlaySkin(string layerKey, string skinName)
    {
        return SetOverlaySkin(layerKey, skinName, 0);
    }

    public bool SetOverlaySkin(string layerKey, string skinName, int order)
    {
        if (disposed || string.IsNullOrEmpty(layerKey)) return false;

        if (string.IsNullOrEmpty(skinName)) return ClearOverlaySkin(layerKey);

        if (skeleton.Data.FindSkin(skinName) == null) return false;

        if (SkeletonAppearanceState.UpsertOverlayLayer(overlaySkinLayers, layerKey, skinName, order))
        {
            ApplyAppearance();
        }
        return true;
    }

    public bool ClearOverlaySkin(string layerKey)
    {
        if (disposed || string.IsNullOrEmpty(layerKey)) return false;

        if (SkeletonAppearanceState.RemoveOverlayLayer(overlaySkinLayers, layerKey))
        {
            ApplyAppearance();
        }
        return true;
    }

    public string GetOverlaySkin(string layerKey)
    {
        return disposed ? null : SkeletonAppearanceState.FindOverlaySkin(overlaySkinLayers, layerKey);
    }

    public void GetOverlaySkinLayers(List<OverlaySkinLayer> results)
    {
        if (results == null) return;
        if (disposed)
        {
            results.Clear();
            return;
        }
        SkeletonAppearanceState.CopyOverlayLayers(overlaySkinLayers, results);
    }

    public void SetDerivedOverlaySkins(IReadOnlyList<string> skins)
    {
        if (disposed) return;

        int incomingCount = skins == null ? 0 : skins.Count;
        int validIndex = 0;
        bool identical = true;
        for (int i = 0; i < incomingCount; i++)
        {
            string skinName = skins[i];
            if (string.IsNullOrEmpty(skinName)) continue;

            if (validIndex >= derivedOverlaySkins.Count || derivedOverlaySkins[validIndex] != skinName)
            {
                identical = false;
                break;
            }
            validIndex++;
        }
        if (identical && validIndex == derivedOverlaySkins.Count) return;

        derivedOverlaySkins.Clear();
        for (int i = 0; i < incomingCount; i++)
        {
            string skinName = skins[i];
            if (!string.IsNullOrEmpty(skinName))
            {
                derivedOverlaySkins.Add(skinName);
            }
        }
        ApplyAppearance();
    }

    public bool SetAttachment(string slotName, string attachmentName)
    {
        if (disposed || string.IsNullOrEmpty(slotName)) return false;
        Slot slot = skeleton.FindSlot(slotName);
        if (slot == null) return false;
        Attachment attachment = string.IsNullOrEmpty(attachmentName) ? null : skeleton.GetAttachment(slot.Data.Index, attachmentName);
        if (!string.IsNullOrEmpty(attachmentName) && attachment == null) return false;
        ReleaseExternalAttachmentForSlot(slot);
        attachmentOverrides ??= [];
        attachmentOverrides[slot] = attachmentName;
        if (!ReferenceEquals(slot.Attachment, attachment))
        {
            slot.Deform.Clear();
            slot.Attachment = attachment;
        }
        geometryDirty = true;
        return true;
    }

    public bool SetSlotColor(string slotName, Color colorValue)
    {
        if (disposed || !SkeletonColorMath.IsFinite(in colorValue)) return false;

        Color clamped = new(
            Mathf.Clamp01(colorValue.r),
            Mathf.Clamp01(colorValue.g),
            Mathf.Clamp01(colorValue.b),
            Mathf.Clamp01(colorValue.a));
        return SetSlotColor(slotName, (Color32)clamped);
    }

    internal bool SetSlotColor(string slotName, Color32 colorValue)
    {
        if (disposed || string.IsNullOrEmpty(slotName)) return false;
        Slot slot = skeleton.FindSlot(slotName);
        if (slot == null) return false;
        builder.SetSlotTint(slot.Data.Index, colorValue);
        geometryDirty = true;
        return true;
    }

    public bool ClearSlotColor(string slotName)
    {
        if (disposed || string.IsNullOrEmpty(slotName)) return false;
        Slot slot = skeleton.FindSlot(slotName);
        if (slot == null) return false;
        builder.ClearSlotTint(slot.Data.Index);
        geometryDirty = true;
        return true;
    }

    public void Advance(float deltaSeconds)
    {
        if (disposed || !float.IsFinite(deltaSeconds) || deltaSeconds <= 0f || TimeScale == 0f) return;
        float delta = deltaSeconds * TimeScale;
        bool updatePose = posePending || TracksCanChangePose();
#if SPINE42
        if (skeleton.PhysicsConstraints.Count > 0)
        {
            updatePose = true;
        }
#endif
        skeleton.Update(delta);
        state.Update(delta);
        if (updatePose)
        {
            // Advance 阶段推进轨道事件与物理约束，但将 poseModifier 延迟到渲染或显式骨骼查询时执行，避免同帧重复求解与击穿矩阵缓存。
            ApplyPose(false);
        }
    }

    // 首次采样只记录基准，不产生瞬时位移冲击。
    public void NotifyWorldPosition(Vector2 position)
    {
        NotifyWorldTransform(position, 0f, Vector2.one);
    }

    public void NotifyWorldTransform(Vector2 position, float rotationDegrees, Vector2 signedScale)
    {
#if SPINE42
        if (disposed ||
            !inheritWorldMotion ||
            !float.IsFinite(position.x) ||
            !float.IsFinite(position.y) ||
            !float.IsFinite(rotationDegrees) ||
            !float.IsFinite(signedScale.x) ||
            !float.IsFinite(signedScale.y))
        {
            return;
        }
        if (skeleton.PhysicsConstraints.Count == 0) return;
        if (lastWorldPosition.HasValue)
        {
            Vector2 worldDelta = position - lastWorldPosition.Value;
            if ((worldDelta.x != 0f || worldDelta.y != 0f) &&
                (physicsPositionFactor.x != 0f || physicsPositionFactor.y != 0f))
            {
                Vector2 localDelta = worldDelta;
                if (rotationDegrees != 0f)
                {
                    float rad = rotationDegrees * Mathf.Deg2Rad;
                    float cos = Mathf.Cos(rad);
                    float sin = Mathf.Sin(rad);
                    localDelta = new Vector2(
                        (worldDelta.x * cos) - (worldDelta.y * sin),
                        (worldDelta.x * sin) + (worldDelta.y * cos));
                }

                float invScaleX = Mathf.Abs(signedScale.x) > 0.0001f ? 1f / signedScale.x : 1f;
                float invScaleY = Mathf.Abs(signedScale.y) > 0.0001f ? 1f / signedScale.y : 1f;
                float tx = localDelta.x * invScaleX * physicsPositionFactor.x;
                float ty = localDelta.y * invScaleY * physicsPositionFactor.y;
                if (tx != 0f || ty != 0f)
                {
                    skeleton.PhysicsTranslate(tx, ty);
                    posePending = true;
                }
            }
        }
        if (lastWorldRotation.HasValue && physicsRotationFactor != 0f)
        {
            float deltaDeg = Mathf.DeltaAngle(lastWorldRotation.Value, rotationDegrees);
            if (Mathf.Abs(deltaDeg) > 0.0001f)
            {
                // RimWorld XZ 平面绕 +Y 正角为顺时针，对应未镜像 Spine CCW 角的负值；X 镜像时旋向反转。
                float spineDeg = (signedScale.x < 0f ? deltaDeg : -deltaDeg) * physicsRotationFactor;
                skeleton.PhysicsRotate(0f, 0f, spineDeg);
                posePending = true;
            }
        }
        lastWorldPosition = position;
        lastWorldRotation = rotationDegrees;
#endif
    }

    public void ResetWorldMotion()
    {
#if SPINE42
        lastWorldPosition = null;
        lastWorldRotation = null;
        ResetPhysics();
#endif
    }

    public void PhysicsTranslate(Vector2 delta)
    {
#if SPINE42
        if (disposed || skeleton.PhysicsConstraints.Count == 0 || !float.IsFinite(delta.x) || !float.IsFinite(delta.y)) return;
        if (delta.x == 0f && delta.y == 0f) return;

        skeleton.PhysicsTranslate(delta.x, delta.y);
        posePending = true;
#endif
    }

    public void PhysicsRotate(Vector2 center, float degrees)
    {
#if SPINE42
        if (disposed ||
            skeleton.PhysicsConstraints.Count == 0 ||
            !float.IsFinite(center.x) ||
            !float.IsFinite(center.y) ||
            !float.IsFinite(degrees) ||
            degrees == 0f)
        {
            return;
        }

        skeleton.PhysicsRotate(center.x, center.y, degrees);
        posePending = true;
#endif
    }

    public void ResetPhysics()
    {
#if SPINE42
        if (disposed || skeleton.PhysicsConstraints.Count == 0) return;

        pendingPhysicsReset = true;
        posePending = true;
#endif
    }

    public void SetPhysicsWind(float windOffset)
    {
#if SPINE42
        if (disposed || !float.IsFinite(windOffset)) return;
        if (physicsWindOffset == windOffset) return;

        physicsWindOffset = windOffset;
        if (skeleton.PhysicsConstraints.Count > 0)
        {
            posePending = true;
        }
#endif
    }

    public void SetPhysicsGravity(float gravityOffset)
    {
#if SPINE42
        if (disposed || !float.IsFinite(gravityOffset)) return;
        if (physicsGravityOffset == gravityOffset) return;

        physicsGravityOffset = gravityOffset;
        if (skeleton.PhysicsConstraints.Count > 0)
        {
            posePending = true;
        }
#endif
    }

    public void SetPhysicsMixScale(float mixScale)
    {
#if SPINE42
        if (disposed || !float.IsFinite(mixScale)) return;

        float clamped = Mathf.Clamp01(mixScale);
        if (physicsMixScale == clamped) return;

        physicsMixScale = clamped;
        if (skeleton.PhysicsConstraints.Count > 0)
        {
            posePending = true;
        }
#endif
    }

    public bool TryGetBoneLocalPosition(string boneName, out Vector2 position)
    {
        if (!TryGetBoneLocalTransform(boneName, out SkeletonBoneTransform transform))
        {
            position = Vector2.zero;
            return false;
        }

        position = transform.Position;
        return true;
    }

    public bool TryGetBoneLocalTransform(string boneName, out SkeletonBoneTransform transform)
    {
        transform = default;
        if (disposed || string.IsNullOrEmpty(boneName)) return false;
        Bone bone = skeleton.FindBone(boneName);
        if (bone == null) return false;
        if (inApplyPose)
        {
#if SPINE42
            skeleton.UpdateWorldTransform(Skeleton.Physics.Pose);
#else
            skeleton.UpdateWorldTransform();
#endif
        }
        else if (posePending)
        {
            state.Update(0f);
            ApplyPose(true);
        }
        else if (poseModifierPending)
        {
            poseModifierPending = false;
            if (poseModifier != null && !disposed)
            {
                InvokePoseModifier();
                lastPoseUsedModifier = true;
                geometryDirty = true;
            }
        }
        if (disposed || !bone.Active) return false;
        transform = new SkeletonBoneTransform(
            new Vector2(bone.WorldX, bone.WorldY),
            bone.WorldRotationX,
            new Vector2(bone.WorldScaleX, bone.WorldScaleY),
            bone.A,
            bone.B,
            bone.C,
            bone.D);
        return true;
    }

    public bool PrepareGeometry(SkeletonFacing? facing)
    {
        return PrepareGeometry(facing.HasValue ? (int)facing.Value : null, false);
    }

    public bool PrepareGeometry(SkeletonFacing? facing, bool suppressPoseModifier)
    {
        return PrepareGeometry(facing.HasValue ? (int)facing.Value : null, suppressPoseModifier);
    }

    bool PrepareGeometry(int? facing, bool suppressPoseModifier)
    {
        if (disposed) return false;
        if (suppressPoseModifier)
        {
            if (posePending || lastPoseUsedModifier)
            {
                state.Update(0f);
                ApplyPose(false);
                if (disposed) return false;
            }
        }
        else if (posePending)
        {
            // 设置另一条轨道后可能在同一时刻再次应用姿态。先用零秒更新各条轨道的事件游标，不重播上一帧的事件。
            state.Update(0f);
            ApplyPose(true);
            if (disposed) return false;
        }
        else if (poseModifierPending)
        {
            poseModifierPending = false;
            if (poseModifier != null && !disposed)
            {
                InvokePoseModifier();
                lastPoseUsedModifier = true;
                geometryDirty = true;
            }
        }
        if (!geometryDirty && lastFacing == facing) return false;
        builder.Build(skeleton, facing);
        lastFacing = facing;
        geometryDirty = false;
        GeometryVersion++;
        return true;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        SkeletonControllerExtensions.CancelWaitersForController(this);
        state.Complete -= Notify_AnimationCompleted;
        state.Event -= Notify_AnimationEvent;
        completedHandlers = null;
        eventHandlers = null;
        eventDataHandlers = null;
        poseModifier = null;
        poseModifierPending = false;
        lastPoseUsedModifier = false;
        subtreePoses?.Clear();
        state.ClearTracks();
        attachmentOverrides?.Clear();
        ClearAllExternalAttachments();
        derivedOverlaySkins.Clear();
        overlaySkinLayers.Clear();
    }

    bool TracksCanChangePose()
    {
        ExposedList<SpineTrackEntry> tracks = state.Tracks;
        for (int i = 0; i < tracks.Count; i++)
        {
            SpineTrackEntry track = tracks.Items[i];
            if (track != null && (track.Loop || track.Next != null || track.MixingFrom != null ||
                track.TrackTime <= track.AnimationEnd - track.AnimationStart))
            {
                return true;
            }
        }
        return false;
    }

    void ApplyPose(bool invokePoseModifier)
    {
        // 回调可以开始下一条轨道；先消去本次请求，让回调设置的新请求留到下次。
        posePending = false;
        poseModifierPending = false;
        inApplyPose = true;
        try
        {
            state.Apply(skeleton);
        }
        finally
        {
            inApplyPose = false;
        }
        if (disposed) return;
        if (attachmentOverrides != null)
        {
            foreach (KeyValuePair<Slot, string> entry in attachmentOverrides)
            {
                Attachment resolved = string.IsNullOrEmpty(entry.Value)
                    ? null
                    : skeleton.GetAttachment(entry.Key.Data.Index, entry.Value);
                if (!ReferenceEquals(entry.Key.Attachment, resolved))
                {
                    entry.Key.Deform.Clear();
                    entry.Key.Attachment = resolved;
                }
            }
        }
        if (externalAttachmentOverrides != null)
        {
            foreach (KeyValuePair<Slot, ExternalAttachmentEntry> entry in externalAttachmentOverrides)
            {
                if (!ReferenceEquals(entry.Key.Attachment, entry.Value.Attachment))
                {
                    entry.Key.Deform.Clear();
                    entry.Key.Attachment = entry.Value.Attachment;
                }
            }
        }
#if SPINE42
        UpdateWorldTransformWithPhysics();
#else
        skeleton.UpdateWorldTransform();
#endif
        if (poseModifier != null && !disposed)
        {
            if (invokePoseModifier)
            {
                InvokePoseModifier();
                lastPoseUsedModifier = true;
            }
            else
            {
                lastPoseUsedModifier = false;
                poseModifierPending = true;
            }
        }
        else
        {
            lastPoseUsedModifier = false;
        }
        geometryDirty = true;
    }

#if SPINE42
    void UpdateWorldTransformWithPhysics()
    {
        Skeleton.Physics physicsMode = pendingPhysicsReset ? Skeleton.Physics.Reset : Skeleton.Physics.Update;
        pendingPhysicsReset = false;

        ExposedList<PhysicsConstraint> constraints = skeleton.PhysicsConstraints;
        int count = constraints.Count;
        bool hasOverride = physicsWindOffset != 0f || physicsGravityOffset != 0f || physicsMixScale != 1f;
        if (count == 0 || !hasOverride)
        {
            skeleton.UpdateWorldTransform(physicsMode);
            return;
        }

        int required = count * 3;
        if (savedPhysicsValues == null || savedPhysicsValues.Length < required)
        {
            savedPhysicsValues = new float[required];
        }

        PhysicsConstraint[] items = constraints.Items;
        for (int i = 0; i < count; i++)
        {
            PhysicsConstraint c = items[i];
            int offset = i * 3;
            savedPhysicsValues[offset] = c.Wind;
            savedPhysicsValues[offset + 1] = c.Gravity;
            savedPhysicsValues[offset + 2] = c.Mix;
            c.Wind = savedPhysicsValues[offset] + physicsWindOffset;
            c.Gravity = savedPhysicsValues[offset + 1] + physicsGravityOffset;
            c.Mix = Mathf.Clamp01(savedPhysicsValues[offset + 2] * physicsMixScale);
        }

        try
        {
            skeleton.UpdateWorldTransform(physicsMode);
        }
        finally
        {
            for (int i = 0; i < count; i++)
            {
                PhysicsConstraint c = items[i];
                int offset = i * 3;
                c.Wind = savedPhysicsValues[offset];
                c.Gravity = savedPhysicsValues[offset + 1];
                c.Mix = savedPhysicsValues[offset + 2];
            }
        }
    }
#endif

    void ApplyAppearance()
    {
        Skin skin = string.IsNullOrEmpty(baseSkin) ? skeleton.Data.DefaultSkin : skeleton.Data.FindSkin(baseSkin);
        if (derivedOverlaySkins.Count > 0 || overlaySkinLayers.Count > 0)
        {
            Skin combined = new("SpriteEvo");
            if (skin != null)
            {
                combined.AddSkin(skin);
            }
            for (int i = 0; i < derivedOverlaySkins.Count; i++)
            {
                Skin overlaySkin = skeleton.Data.FindSkin(derivedOverlaySkins[i]);
                if (overlaySkin != null)
                {
                    combined.AddSkin(overlaySkin);
                }
            }
            for (int i = 0; i < overlaySkinLayers.Count; i++)
            {
                Skin layerSkin = skeleton.Data.FindSkin(overlaySkinLayers[i].Skin);
                if (layerSkin != null)
                {
                    combined.AddSkin(layerSkin);
                }
            }
            skin = combined;
        }
        skeleton.SetSkin(skin);
        skeleton.SetSlotsToSetupPose();
        posePending = true;
    }
}
