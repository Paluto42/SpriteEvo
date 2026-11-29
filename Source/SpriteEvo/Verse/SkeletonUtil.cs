using RimWorld;
using SpriteEvo.Api;
using SpriteEvo.Assets;
using SpriteEvo.Behaviors;
using SpriteEvo.Runtime;
using SpriteEvo.Serialization;
using SpriteEvo.Threading;
using SpriteEvo.UI;
using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;
using Verse;

namespace SpriteEvo
{
    public static partial class SkeletonUtil
    {
        public const string DefaultChannel = "body";

        // 将 RimWorld 的 Rot4 朝向转换为 SpriteEvo.Core 使用的 SkeletonFacing。
        public static SkeletonFacing ToSkeletonFacing(this Rot4 facing)
        {
            return SkeletonHostUtil.ToSkeletonFacing(facing);
        }

        public static void RegisterGlobalBehavior(Func<BehaviorContext, SkeletonBehavior> provider)
        {
            BehaviorRunner.RegisterGlobalProvider(provider);
        }

        public static void UnregisterGlobalBehavior(Func<BehaviorContext, SkeletonBehavior> provider)
        {
            BehaviorRunner.UnregisterGlobalProvider(provider);
        }

        /// <summary>注册自定义或扩展版本的 Spine 运行时后端适配器。</summary>
        public static bool RegisterRuntimeAdapter(ISpineRuntimeAdapter adapter)
        {
            return EvoRuntime.RegisterAdapter(adapter);
        }

        /// <summary>查询指定 Spine 运行时版本是否已注册可用适配器。</summary>
        public static bool HasRuntimeAdapter(SpineRuntimeVersion version)
        {
            return EvoRuntime.HasRuntimeAdapter(version);
        }

        public static bool TryAcquireAsset(SpineAssetDef assetDef, out SkeletonAssetLease lease)
        {
            lease = null;
            if (assetDef == null) return false;

            return EvoRuntime.Assets.TryAcquire(assetDef.ToSource(), out lease);
        }

        /// <summary>基于共享资产池创建独立动画器（用于非 Thing 的自定义 3D 场景、星球对象或合批绘制；调用方负责释放）。</summary>
        public static bool TryCreateAnimator(SkeletonDefBase def, out SkeletonAnimatorBase animator)
        {
            return TryCreateAnimator(def, null, out animator);
        }

        /// <summary>基于共享资产池按指定变体创建独立动画器（调用方负责在不再使用时调用 Dispose）。</summary>
        public static bool TryCreateAnimator(SkeletonDefBase def, string variantId, out SkeletonAnimatorBase animator)
        {
            animator = null;
            if (!UnityData.IsInMainThread || def == null) return false;
            if (!def.TryResolveTargetVariantId(variantId, null, out string resolvedVariant)) return false;

            return EvoRuntime.Hosts.TryCreateAnimator(def, resolvedVariant, !def.HasVariants, out animator);
        }

        /// <summary>基于共享资产池从 SkeletonModel 创建独立动画器（调用方负责在不再使用时调用 Dispose）。</summary>
        public static bool TryCreateAnimator(SkeletonModel model, out SkeletonAnimatorBase animator)
        {
            animator = null;
            if (!UnityData.IsInMainThread || model == null || EvoRuntime.Hosts.IsClearing) return false;

            return SkeletonAnimatorBase.TryCreate(model, EvoRuntime.Assets, out animator);
        }

        // 查询指定 SpineAssetDef 当前是否已加载到资产池中。
        public static bool IsAssetLoaded(SpineAssetDef assetDef)
        {
            return assetDef != null && EvoRuntime.Assets.IsLoaded(assetDef.ToSource());
        }

        // 尝试卸载未被任何骨骼实例占用的已加载资产，或清理其失败缓存状态。
        public static bool UnloadAsset(SpineAssetDef assetDef)
        {
            return assetDef != null && EvoRuntime.Assets.TryUnload(assetDef.ToSource());
        }

        public static void Preload(SpineAssetDef assetDef)
        {
            if (assetDef != null)
            {
                EvoRuntime.Assets.Preload(assetDef.ToSource());
            }
        }

        public static void Preload(SpineSkeletonDef skeletonDef)
        {
            PreloadSkeletonDef(skeletonDef, null);
        }

        public static void Preload(SpineSkeletonDef skeletonDef, string variantId)
        {
            PreloadSkeletonDef(skeletonDef, variantId);
        }

        public static void Preload(SpineEffectDef effectDef)
        {
            PreloadSkeletonDef(effectDef, null);
        }

        public static void Preload(SpineEffectDef effectDef, string variantId)
        {
            PreloadSkeletonDef(effectDef, variantId);
        }

        public static void Preload(string defName)
        {
            if (string.IsNullOrEmpty(defName)) return;

            SpineSkeletonDef skeletonDef = DefDatabase<SpineSkeletonDef>.GetNamedSilentFail(defName);
            if (skeletonDef != null)
            {
                Preload(skeletonDef);
                return;
            }

            SpineEffectDef effectDef = DefDatabase<SpineEffectDef>.GetNamedSilentFail(defName);
            if (effectDef != null)
            {
                Preload(effectDef);
                return;
            }

            SpineAssetDef assetDef = DefDatabase<SpineAssetDef>.GetNamedSilentFail(defName);
            if (assetDef != null)
            {
                Preload(assetDef);
                return;
            }

            Log.WarningOnce(
                $"[SpriteEvo] Preload could not find SpineSkeletonDef, SpineEffectDef, or SpineAssetDef named '{defName}'.",
                Gen.HashCombine(0x51e09e, defName.GetHashCode()));
        }

        // 按完整参数结构体生成地图 Spine 特效（支持覆写循环、变体、骨骼跟随等全部选项）。
        public static Mote_Skeleton SpawnEffect(this SpineEffectDef effectDef, Map map, in EffectSpawnOptions options)
        {
            if (effectDef == null) return null;

            EffectSpawnOptions resolved = options;
            if (resolved.AttachTarget != null)
            {
                Thing target = resolved.AttachTarget;
                if (target.Destroyed || !target.Spawned) return null;
                map ??= target.Map;
                if (resolved.WorldPosition == Vector3.zero)
                {
                    Vector3 anchor = TryResolveEffectAnchor(target, resolved.BoneChannel, resolved.BoneName, resolved.AttachPoint, out Vector3 resolvedAnchor)
                        ? resolvedAnchor
                        : target.DrawPos;
                    resolved.WorldPosition = anchor + resolved.AttachOffset;
                }
            }

            return Mote_Skeleton.CreateAndSpawn(effectDef, map, in resolved);
        }

        public static Mote_Skeleton SpawnEffect(this SpineEffectDef effectDef, Map map, Vector3 worldPos)
        {
            return SpawnEffect(effectDef, map, worldPos, null, 0f, 1f, Color.white);
        }

        public static Mote_Skeleton SpawnEffect(this SpineEffectDef effectDef, Map map, Vector3 worldPos, float rotation, float scale, Color color)
        {
            return SpawnEffect(effectDef, map, worldPos, null, rotation, scale, color);
        }

        public static Mote_Skeleton SpawnEffect(this SpineEffectDef effectDef, Map map, Vector3 worldPos, string animationName, float rotation, float scale, Color color)
        {
            return SpawnEffect(effectDef, map, worldPos, animationName, rotation, scale, color, null);
        }

        public static Mote_Skeleton SpawnEffect(this SpineEffectDef effectDef, Map map, Vector3 worldPos, string animationName, float rotation, float scale, Color color, string variantId)
        {
            EffectSpawnOptions options = new()
            {
                WorldPosition = worldPos,
                Rotation = rotation,
                Scale = scale,
                Color = color,
                Animation = animationName,
                VariantId = variantId,
                FollowFlip = false,
                FollowRotation = false
            };
            return Mote_Skeleton.CreateAndSpawn(effectDef, map, in options);
        }

        public static Mote_Skeleton SpawnEffect(string effectDefName, Map map, Vector3 worldPos)
        {
            if (string.IsNullOrEmpty(effectDefName)) return null;

            SpineEffectDef effectDef = DefDatabase<SpineEffectDef>.GetNamedSilentFail(effectDefName);
            return SpawnEffect(effectDef, map, worldPos);
        }

        public static Mote_Skeleton SpawnEffectAttached(this SpineEffectDef effectDef, Thing target)
        {
            return SpawnEffectAttached(effectDef, target, Vector3.zero, 0f, 1f, Color.white);
        }

        public static Mote_Skeleton SpawnEffectAttached(this SpineEffectDef effectDef, Thing target, Vector3 offset, float rotation, float scale, Color color)
        {
            return SpawnEffectAttached(effectDef, target, offset, rotation, scale, color, null);
        }

        public static Mote_Skeleton SpawnEffectAttached(this SpineEffectDef effectDef, Thing target, Vector3 offset, float rotation, float scale, Color color, string variantId)
        {
            if (effectDef == null || target == null || target.Destroyed || !target.Spawned || target.Map == null)
            {
                return null;
            }

            EffectSpawnOptions options = new()
            {
                WorldPosition = target.DrawPos + offset,
                Rotation = rotation,
                Scale = scale,
                Color = color,
                VariantId = variantId,
                AttachTarget = target,
                AttachOffset = offset,
                FollowFlip = effectDef.followTargetFlip,
                FollowRotation = effectDef.followTargetRotation
            };
            return Mote_Skeleton.CreateAndSpawn(effectDef, target.Map, in options);
        }

        public static Mote_Skeleton SpawnEffectAttached(this SpineEffectDef effectDef, Thing target, string boneName, Vector3 offset, float rotation, float scale, Color color)
        {
            return SpawnEffectAttached(effectDef, target, DefaultChannel, boneName, offset, rotation, scale, color, null);
        }

        public static Mote_Skeleton SpawnEffectAttached(this SpineEffectDef effectDef, Thing target, string boneChannel, string boneName, Vector3 offset, float rotation, float scale, Color color, string variantId)
        {
            if (effectDef == null || target == null || target.Destroyed || !target.Spawned || target.Map == null)
            {
                return null;
            }

            string channel = !string.IsNullOrWhiteSpace(boneChannel) ? boneChannel.Trim() : DefaultChannel;
            Vector3 anchor = TryResolveEffectAnchor(target, channel, boneName, default, out Vector3 resolvedAnchor)
                ? resolvedAnchor
                : target.DrawPos;
            EffectSpawnOptions options = new()
            {
                WorldPosition = anchor + offset,
                Rotation = rotation,
                Scale = scale,
                Color = color,
                VariantId = variantId,
                AttachTarget = target,
                BoneChannel = channel,
                BoneName = boneName,
                AttachOffset = offset,
                FollowFlip = effectDef.followTargetFlip,
                FollowRotation = effectDef.followTargetRotation
            };
            return Mote_Skeleton.CreateAndSpawn(effectDef, target.Map, in options);
        }

        public static Mote_Skeleton SpawnEffectAttached(string effectDefName, Thing target)
        {
            if (string.IsNullOrEmpty(effectDefName)) return null;

            SpineEffectDef effectDef = DefDatabase<SpineEffectDef>.GetNamedSilentFail(effectDefName);
            return SpawnEffectAttached(effectDef, target);
        }

        // 按“骨骼挂点 -> 原版 AttachPoint -> Thing.DrawPos”的统一优先级解析特效生成锚点。
        public static bool TryResolveEffectAnchor(Thing target, string channel, string boneName, AttachPointType attachPoint, out Vector3 anchor)
        {
            return SkeletonHostUtil.TryResolveAnchor(target, null, channel, boneName, attachPoint, out anchor, out _, out _);
        }

        [PublicApi("0.1.0", ApiStability.Experimental)]
        public static void GetActiveHandles(List<SkeletonHandle> results)
        {
            EvoRuntime.Hosts.GetActiveHandles(results);
        }

        public static SkeletonGraphic CreateGraphic(this SpineSkeletonDef skeletonDef)
        {
            return CreateGraphic(skeletonDef, null, null);
        }

        public static SkeletonGraphic CreateGraphic(this SpineSkeletonDef skeletonDef, Pawn pawn)
        {
            return CreateGraphic(skeletonDef, pawn, null);
        }

        public static SkeletonGraphic CreateGraphic(this SpineSkeletonDef skeletonDef, Pawn pawn, string variantId)
        {
            if (skeletonDef == null) return null;

            SkeletonGraphic view = new();
            if (!view.TrySetSkeleton(skeletonDef, pawn, variantId))
            {
                view.Dispose();
                return null;
            }
            return view;
        }

        public static SkeletonGraphic CreateGraphic(string skeletonDefName)
        {
            return CreateGraphic(skeletonDefName, null, null);
        }

        public static SkeletonGraphic CreateGraphic(string skeletonDefName, Pawn pawn)
        {
            return CreateGraphic(skeletonDefName, pawn, null);
        }

        public static SkeletonGraphic CreateGraphic(string skeletonDefName, Pawn pawn, string variantId)
        {
            if (string.IsNullOrEmpty(skeletonDefName)) return null;

            SpineSkeletonDef skeletonDef = DefDatabase<SpineSkeletonDef>.GetNamedSilentFail(skeletonDefName);
            return CreateGraphic(skeletonDef, pawn, variantId);
        }

        // 纯查询：判断实体主通道是否配置了活动骨骼或已有存活骨骼控制器，不触发同步资产解码。
        public static bool HasSkeleton(this Thing thing)
        {
            return HasSkeleton(thing, DefaultChannel);
        }

        // 纯查询：判断实体指定通道是否配置了活动骨骼或已有存活骨骼控制器，不触发同步资产解码。
        public static bool HasSkeleton(this Thing thing, string channel)
        {
            if (!UnityData.IsInMainThread || thing == null || string.IsNullOrWhiteSpace(channel)) return false;

            string normalized = channel.Trim();
            CompSkeletonBase comp = GetSkeletonCompBase(thing, normalized);
            if (comp != null && comp.ActiveSkeletonDef != null) return true;

            return thing is Pawn pawn && EvoRuntime.Hosts.TryGetPawnController(pawn, normalized, out _);
        }

        public static CompSkeletonPawn GetSkeletonComp(this Pawn pawn)
        {
            return GetSkeletonComp(pawn, DefaultChannel);
        }

        public static CompSkeletonPawn GetSkeletonComp(this Pawn pawn, string channel)
        {
            if (!UnityData.IsInMainThread || pawn == null || string.IsNullOrWhiteSpace(channel)) return null;

            return SkeletonSaveContainer.FindOwner<CompSkeletonPawn>(pawn, channel.Trim());
        }

        public static CompSkeletonDirect GetSkeletonDirectComp(this Thing thing)
        {
            return GetSkeletonDirectComp(thing, DefaultChannel);
        }

        public static CompSkeletonDirect GetSkeletonDirectComp(this Thing thing, string channel)
        {
            if (!UnityData.IsInMainThread || thing is not ThingWithComps withComps || string.IsNullOrWhiteSpace(channel))
            {
                return null;
            }

            return SkeletonSaveContainer.FindOwner<CompSkeletonDirect>(withComps, channel.Trim());
        }

        // 获取实体主通道的骨骼组件基类（Pawn 优先返回 CompSkeletonPawn，普通实体优先返回 CompSkeletonDirect）。
        public static CompSkeletonBase GetSkeletonCompBase(this Thing thing)
        {
            return GetSkeletonCompBase(thing, DefaultChannel);
        }

        // 获取实体指定通道的骨骼组件基类（Pawn 优先返回 CompSkeletonPawn，普通实体优先返回 CompSkeletonDirect）。
        public static CompSkeletonBase GetSkeletonCompBase(this Thing thing, string channel)
        {
            if (!UnityData.IsInMainThread || thing is not ThingWithComps withComps || string.IsNullOrWhiteSpace(channel))
            {
                return null;
            }
            return SkeletonSaveContainer.FindOwner(withComps, channel.Trim());
        }

        // 纯查询：获取实体主通道已创建的骨骼控制器，不会触发同步磁盘加载或创建实例；如需按需创建请使用 TryEnsureSkeleton。
        public static bool TryGetSkeleton(this Thing thing, out ISkeletonController controller)
        {
            return TryGetSkeleton(thing, DefaultChannel, out controller);
        }

        // 纯查询：获取实体指定通道已创建的骨骼控制器，不会触发同步磁盘加载或创建实例；如需按需创建请使用 TryEnsureSkeleton。
        public static bool TryGetSkeleton(this Thing thing, string channel, out ISkeletonController controller)
        {
            controller = null;
            if (!UnityData.IsInMainThread || thing == null || string.IsNullOrWhiteSpace(channel)) return false;

            string normalized = channel.Trim();
            CompSkeletonBase comp = GetSkeletonCompBase(thing, normalized);
            if (comp != null && comp.TryGetController(out controller)) return true;

            return thing is Pawn pawn && EvoRuntime.Hosts.TryGetPawnController(pawn, normalized, out controller);
        }

        // 按需创建并获取实体主通道的骨骼控制器。
        public static bool TryEnsureSkeleton(this Thing thing, out ISkeletonController controller)
        {
            return TryEnsureSkeleton(thing, DefaultChannel, out controller);
        }

        // 按需创建并获取实体指定通道的骨骼控制器。
        public static bool TryEnsureSkeleton(this Thing thing, string channel, out ISkeletonController controller)
        {
            controller = null;
            if (!UnityData.IsInMainThread || thing == null || string.IsNullOrWhiteSpace(channel)) return false;

            string normalized = channel.Trim();
            CompSkeletonBase comp = GetSkeletonCompBase(thing, normalized);
            if (comp != null && comp.TryEnsureController(out controller)) return true;

            return thing is Pawn pawn && EvoRuntime.Hosts.TryGetPawnController(pawn, normalized, out controller);
        }

        public static bool PlaySkeletonAnimation(this Thing thing, string animationName, bool loop)
        {
            return PlaySkeletonAnimation(thing, DefaultChannel, 0, animationName, loop);
        }

        public static bool PlaySkeletonAnimation(this Thing thing, string channel, int track, string animationName, bool loop)
        {
            return TryEnsureSkeleton(thing, channel, out ISkeletonController controller)
                && controller.SetAnimation(track, animationName, loop);
        }

        public static bool QueueSkeletonAnimation(this Thing thing, string animationName, bool loop)
        {
            return QueueSkeletonAnimation(thing, DefaultChannel, 0, animationName, loop, 0f);
        }

        public static bool QueueSkeletonAnimation(this Thing thing, string animationName, bool loop, float delay)
        {
            return QueueSkeletonAnimation(thing, DefaultChannel, 0, animationName, loop, delay);
        }

        public static bool QueueSkeletonAnimation(this Thing thing, string channel, int track, string animationName, bool loop, float delay)
        {
            return TryEnsureSkeleton(thing, channel, out ISkeletonController controller)
                && controller.AddAnimation(track, animationName, loop, delay);
        }

        // 清除实体主通道指定轨道上的动画（仅停播动画，不卸载骨骼）。
        public static bool StopSkeletonAnimation(this Thing thing, int track)
        {
            return StopSkeletonAnimation(thing, DefaultChannel, track);
        }

        // 清除实体指定通道和轨道上的动画（仅停播动画，不卸载骨骼）。
        public static bool StopSkeletonAnimation(this Thing thing, string channel, int track)
        {
            return TryEnsureSkeleton(thing, channel, out ISkeletonController controller)
                && controller.ClearTrack(track);
        }

        // 获取实体主通道 0 号轨道当前动画名（不触发骨骼懒创建）。
        public static string GetSkeletonAnimation(this Thing thing)
        {
            return GetSkeletonAnimation(thing, DefaultChannel, 0);
        }

        // 获取实体指定通道和轨道当前动画名（不触发骨骼懒创建）。
        public static string GetSkeletonAnimation(this Thing thing, string channel, int track)
        {
            if (TryGetSkeleton(thing, channel, out ISkeletonController controller))
            {
                return controller.GetAnimation(track);
            }
            if (track == 0)
            {
                CompSkeletonBase comp = GetSkeletonCompBase(thing, channel);
                return comp != null && comp.ActiveSkeletonDef != null ? comp.CurrentAnimation : null;
            }
            return null;
        }

        // 等待实体指定通道和轨道上的动画播放完成。
        public static EvoTask WaitSkeletonAnimationComplete(this Thing thing, string channel, int track, string animationName, CancellationToken cancellationToken)
        {
            if (!TryEnsureSkeleton(thing, channel, out ISkeletonController controller)) return EvoTask.CompletedTask;

            return controller.WaitAnimationComplete(track, animationName, cancellationToken);
        }

        // 等待实体主通道 0 号轨道上指定动画播放完成。
        public static EvoTask WaitSkeletonAnimationComplete(this Thing thing, string animationName)
        {
            return WaitSkeletonAnimationComplete(thing, DefaultChannel, 0, animationName, CancellationToken.None);
        }

        public static bool TriggerSkeletonAction(this Thing thing, string actionId)
        {
            return TriggerSkeletonAction(thing, DefaultChannel, new SkeletonAction(actionId));
        }

        public static bool TriggerSkeletonAction(this Thing thing, string channel, string actionId)
        {
            return TriggerSkeletonAction(thing, channel, new SkeletonAction(actionId));
        }

        public static bool TriggerSkeletonAction(this Thing thing, in SkeletonAction action)
        {
            return TriggerSkeletonAction(thing, DefaultChannel, in action);
        }

        public static bool TriggerSkeletonAction(this Thing thing, string channel, in SkeletonAction action)
        {
            return TryEnsureSkeleton(thing, channel, out ISkeletonController controller)
                && controller.TriggerAction(in action);
        }

        public static bool SetSkeletonSkin(this Thing thing, string skinName)
        {
            return SetSkeletonSkin(thing, DefaultChannel, skinName);
        }

        public static bool SetSkeletonSkin(this Thing thing, string channel, string skinName)
        {
            return TryEnsureSkeleton(thing, channel, out ISkeletonController controller)
                && controller.SetSkin(skinName);
        }

        public static bool SetSkeletonOverlaySkin(this Thing thing, string layerKey, string skinName)
        {
            return SetSkeletonOverlaySkin(thing, DefaultChannel, layerKey, skinName, 0);
        }

        public static bool SetSkeletonOverlaySkin(this Thing thing, string layerKey, string skinName, int order)
        {
            return SetSkeletonOverlaySkin(thing, DefaultChannel, layerKey, skinName, order);
        }

        public static bool SetSkeletonOverlaySkin(this Thing thing, string channel, string layerKey, string skinName, int order)
        {
            return TryEnsureSkeleton(thing, channel, out ISkeletonController controller)
                && controller.SetOverlaySkin(layerKey, skinName, order);
        }

        public static bool ClearSkeletonOverlaySkin(this Thing thing, string layerKey)
        {
            return ClearSkeletonOverlaySkin(thing, DefaultChannel, layerKey);
        }

        public static bool ClearSkeletonOverlaySkin(this Thing thing, string channel, string layerKey)
        {
            return TryEnsureSkeleton(thing, channel, out ISkeletonController controller)
                && controller.ClearOverlaySkin(layerKey);
        }

        public static bool SetSkeletonSlotColor(this Thing thing, string slotName, Color color)
        {
            return SetSkeletonSlotColor(thing, DefaultChannel, slotName, color);
        }

        public static bool SetSkeletonSlotColor(this Thing thing, string channel, string slotName, Color color)
        {
            return TryEnsureSkeleton(thing, channel, out ISkeletonController controller)
                && controller.SetSlotColor(slotName, color);
        }

        public static bool ClearSkeletonSlotColor(this Thing thing, string slotName)
        {
            return ClearSkeletonSlotColor(thing, DefaultChannel, slotName);
        }

        public static bool ClearSkeletonSlotColor(this Thing thing, string channel, string slotName)
        {
            return TryEnsureSkeleton(thing, channel, out ISkeletonController controller)
                && controller.ClearSlotColor(slotName);
        }

        // 设置实体主通道骨骼的整体染色。
        public static bool SetSkeletonColor(this Thing thing, Color color)
        {
            return SetSkeletonColor(thing, DefaultChannel, color);
        }

        // 设置实体指定通道骨骼的整体染色。
        public static bool SetSkeletonColor(this Thing thing, string channel, Color color)
        {
            return TryEnsureSkeleton(thing, channel, out ISkeletonController controller)
                && controller.SetColor(color);
        }

        // 设置实体主通道骨骼的整体播放倍速。
        public static bool SetSkeletonTimeScale(this Thing thing, float timeScale)
        {
            return SetSkeletonTimeScale(thing, DefaultChannel, timeScale);
        }

        // 设置实体指定通道骨骼的整体播放倍速。
        public static bool SetSkeletonTimeScale(this Thing thing, string channel, float timeScale)
        {
            return TryEnsureSkeleton(thing, channel, out ISkeletonController controller)
                && controller.SetTimeScale(timeScale);
        }

        // 设置实体主通道骨骼指定槽位的附件（传 null 清空该槽位附件）。
        public static bool SetSkeletonAttachment(this Thing thing, string slotName, string attachmentName)
        {
            return SetSkeletonAttachment(thing, DefaultChannel, slotName, attachmentName);
        }

        // 设置实体指定通道骨骼的槽位附件（传 null 清空该槽位附件）。
        public static bool SetSkeletonAttachment(this Thing thing, string channel, string slotName, string attachmentName)
        {
            return TryEnsureSkeleton(thing, channel, out ISkeletonController controller)
                && controller.SetAttachment(slotName, attachmentName);
        }

        // 设置实体主通道骨骼的显式水平翻转开关。
        public static bool SetSkeletonFlipX(this Thing thing, bool flipX)
        {
            return SetSkeletonFlipX(thing, DefaultChannel, flipX);
        }

        // 设置实体指定通道骨骼的显式水平翻转开关。
        public static bool SetSkeletonFlipX(this Thing thing, string channel, bool flipX)
        {
            return TryEnsureSkeleton(thing, channel, out ISkeletonController controller)
                && controller.SetFlipX(flipX);
        }

        public static bool TrySetSkeleton(this Thing thing, SpineSkeletonDef skeleton)
        {
            return TrySetSkeleton(thing, skeleton, null, out _);
        }

        public static bool TrySetSkeleton(this Thing thing, SpineSkeletonDef skeleton, string variantId)
        {
            return TrySetSkeleton(thing, skeleton, variantId, out _);
        }

        public static bool TrySetSkeleton(this Thing thing, SpineSkeletonDef skeleton, out ISkeletonController controller)
        {
            return TrySetSkeleton(thing, skeleton, null, out controller);
        }

        public static bool TrySetSkeleton(this Thing thing, SpineSkeletonDef skeleton, string variantId, out ISkeletonController controller)
        {
            controller = null;
            if (!UnityData.IsInMainThread || thing == null || skeleton == null) return false;

            string channel = skeleton.ResolveChannel();
            CompSkeletonBase comp = GetSkeletonCompBase(thing, channel);
            if (comp == null)
            {
                string expectedProps = thing is Pawn ? nameof(CompProperties_SkeletonPawn) : nameof(CompProperties_SkeletonDirect);
                Log.WarningOnce(
                    $"[SpriteEvo] Cannot assign '{skeleton.defName}': ThingDef '{thing.def?.defName}' has no {expectedProps} for channel '{channel}'.",
                    HashCode.Combine(thing.def?.shortHash ?? 0, channel));
                return false;
            }
            if (!comp.TrySetSkeleton(skeleton, variantId)) return false;

            return comp.TryEnsureController(out controller);
        }

        public static bool TrySetSkeleton(this Thing thing, string skeletonDefName)
        {
            return TrySetSkeleton(thing, skeletonDefName, null);
        }

        public static bool TrySetSkeleton(this Thing thing, string skeletonDefName, string variantId)
        {
            if (thing == null || string.IsNullOrEmpty(skeletonDefName)) return false;

            SpineSkeletonDef skeleton = DefDatabase<SpineSkeletonDef>.GetNamedSilentFail(skeletonDefName);
            return skeleton != null && TrySetSkeleton(thing, skeleton, variantId, out _);
        }

        public static bool TrySetSkeletonVariant(this Thing thing, string variantId)
        {
            return TrySetSkeletonVariant(thing, DefaultChannel, variantId, true);
        }

        public static bool TrySetSkeletonVariant(this Thing thing, string channel, string variantId, bool preserveTracks)
        {
            CompSkeletonBase comp = GetSkeletonCompBase(thing, channel);
            return comp != null && comp.TrySetVariant(variantId, preserveTracks);
        }

        // 卸载实体主通道骨骼并写入显式清空状态；若只想停播动画请使用 StopSkeletonAnimation。
        public static bool ClearSkeleton(this Thing thing)
        {
            return ClearSkeleton(thing, DefaultChannel);
        }

        // 卸载实体指定通道骨骼并写入显式清空状态；若只想停播动画请使用 StopSkeletonAnimation。
        public static bool ClearSkeleton(this Thing thing, string channel)
        {
            CompSkeletonBase comp = GetSkeletonCompBase(thing, channel);
            return comp != null && comp.ClearSkeleton();
        }

        public static bool ResetSkeletonToDef(this Thing thing)
        {
            return ResetSkeletonToDef(thing, DefaultChannel);
        }

        public static bool ResetSkeletonToDef(this Thing thing, string channel)
        {
            CompSkeletonBase comp = GetSkeletonCompBase(thing, channel);
            return comp != null && comp.ResetSkeletonToDef();
        }

        public static bool TrySetSkeletonEffect(this Thing thing, SkeletonRenderEffect effect)
        {
            return TrySetSkeletonEffect(thing, DefaultChannel, effect);
        }

        public static bool TrySetSkeletonEffect(this Thing thing, string channel, SkeletonRenderEffect effect)
        {
            CompSkeletonBase comp = GetSkeletonCompBase(thing, channel);
            return comp != null && comp.SetMapEffect(effect);
        }

        public static bool ClearSkeletonEffect(this Thing thing)
        {
            return ClearSkeletonEffect(thing, DefaultChannel);
        }

        public static bool ClearSkeletonEffect(this Thing thing, string channel)
        {
            CompSkeletonBase comp = GetSkeletonCompBase(thing, channel);
            if (comp == null) return false;

            comp.ClearMapEffect();
            return true;
        }

        public static bool TryGetBoneWorldPos(this Thing thing, string boneName, out Vector3 worldPos)
        {
            return TryGetBoneWorldPos(thing, DefaultChannel, boneName, out worldPos);
        }

        public static bool TryGetBoneWorldPos(this Thing thing, string channel, string boneName, out Vector3 worldPos)
        {
            worldPos = Vector3.zero;
            if (string.IsNullOrEmpty(boneName)) return false;

            CompSkeletonBase comp = GetSkeletonCompBase(thing, channel);
            return comp != null && comp.TryGetBoneWorldPosition(boneName, out worldPos);
        }

        /// <summary>获取实体默认通道指定骨骼在地图三维世界空间中的完整姿态（含位置、旋转、缩放、镜像状态与局部到世界矩阵）。</summary>
        public static bool TryGetBoneWorldTransform(this Thing thing, string boneName, out SkeletonBoneWorldTransform worldTransform)
        {
            return TryGetBoneWorldTransform(thing, DefaultChannel, boneName, out worldTransform);
        }

        /// <summary>获取实体指定通道指定骨骼在地图三维世界空间中的完整姿态（含位置、旋转、缩放、镜像状态与局部到世界矩阵）。</summary>
        public static bool TryGetBoneWorldTransform(this Thing thing, string channel, string boneName, out SkeletonBoneWorldTransform worldTransform)
        {
            worldTransform = default;
            if (string.IsNullOrEmpty(boneName)) return false;

            CompSkeletonBase comp = GetSkeletonCompBase(thing, channel);
            return comp != null && comp.TryGetBoneWorldTransform(boneName, out worldTransform);
        }

        // 获取实体主通道骨骼局部空间到地图世界空间的变换矩阵，适用于批量换算多个挂点。
        public static bool TryGetBoneLocalToWorldMatrix(this Thing thing, out Matrix4x4 worldMatrix)
        {
            return TryGetBoneLocalToWorldMatrix(thing, DefaultChannel, out worldMatrix);
        }

        // 获取实体指定通道骨骼局部空间到地图世界空间的变换矩阵，适用于批量换算多个挂点。
        public static bool TryGetBoneLocalToWorldMatrix(this Thing thing, string channel, out Matrix4x4 worldMatrix)
        {
            CompSkeletonBase comp = GetSkeletonCompBase(thing, channel);
            if (comp != null) return comp.TryGetWorldMatrix(out worldMatrix);

            worldMatrix = Matrix4x4.identity;
            return false;
        }

        // 使用骨骼局部到世界矩阵将 2D 骨骼局部坐标换算为地图 3D 世界坐标。
        public static Vector3 BoneLocalToWorld(in Vector2 boneLocal, in Matrix4x4 localToWorld)
        {
            return localToWorld.MultiplyPoint3x4(new Vector3(boneLocal.x, 0f, boneLocal.y));
        }

        public static bool SetSkeletonFollow(this Thing thing, Thing target)
        {
            return SetSkeletonFollow(thing, DefaultChannel, target, Vector3.zero, true);
        }

        public static bool SetSkeletonFollow(this Thing thing, Thing target, Vector3 offset, bool followFlip)
        {
            return SetSkeletonFollow(thing, DefaultChannel, target, offset, followFlip);
        }

        public static bool SetSkeletonFollow(this Thing thing, string channel, Thing target, Vector3 offset, bool followFlip)
        {
            CompSkeletonDirect comp = GetSkeletonDirectComp(thing, channel);
            return comp != null && comp.SetFollowTarget(target, offset, followFlip);
        }

        public static bool SetSkeletonFollowBone(this Thing thing, Thing target, string boneName)
        {
            return SetSkeletonFollowBone(thing, DefaultChannel, target, DefaultChannel, boneName, Vector3.zero, true);
        }

        public static bool SetSkeletonFollowBone(this Thing thing, Thing target, string boneName, Vector3 offset, bool followFlip)
        {
            return SetSkeletonFollowBone(thing, DefaultChannel, target, DefaultChannel, boneName, offset, followFlip);
        }

        public static bool SetSkeletonFollowBone(this Thing thing, string channel, Thing target, string targetChannel, string boneName, Vector3 offset, bool followFlip)
        {
            CompSkeletonDirect comp = GetSkeletonDirectComp(thing, channel);
            return comp != null && comp.SetFollowBone(target, targetChannel, boneName, offset, followFlip);
        }

        public static void ClearSkeletonFollow(this Thing thing)
        {
            ClearSkeletonFollow(thing, DefaultChannel);
        }

        public static void ClearSkeletonFollow(this Thing thing, string channel)
        {
            CompSkeletonDirect comp = GetSkeletonDirectComp(thing, channel);
            if (comp != null)
            {
                comp.ClearFollowTarget();
            }
        }

        static void PreloadSkeletonDef(SkeletonDefBase def, string variantId)
        {
            if (def == null) return;

            SkeletonModelVariant variant = def.ResolveVariant(variantId);
            if (variant == null && def.asset == null && def.HasVariants)
            {
                variant = def.SelectInitialVariant(null);
            }

            SpineAssetDef primary = variant?.asset ?? def.asset;
            FacingAssetOverrides overrides = def.ResolveFacingOverrides(variant);
            Preload(primary);
            if (overrides == null) return;

            Preload(overrides.north);
            Preload(overrides.east);
            Preload(overrides.south);
            Preload(overrides.west);
        }
    }
}
