using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace SpriteEvo
{
    public class SubEffecterDef_Skeleton : SubEffecterDef
    {
        public SpineEffectDef effectDef;

        public string variantId;

        public string animationName;

        // 留空继承 effectDef.properties.loop；填写时覆写循环播放设置。
        public bool? loop;

        public string boneName;
        public string boneChannel = SkeletonUtil.DefaultChannel;

        // 留空继承 effectDef.followTargetFlip / followTargetRotation；填写时覆写对应行为。
        public bool? followTargetFlip;

        public bool? followTargetRotation;

        // false 响应单次 SubTrigger；true 在 SubEffectTick 按周期持续生成。
        public bool continuous;

        public SubEffecterDef_Skeleton()
        {
            subEffecterClass = typeof(SubEffecter_Skeleton);
        }
    }

    public class SubEffecter_Skeleton : SubEffecter
    {
        readonly List<Mote_Skeleton> activeMotes = [];
        int ticksUntilSpawn;
        int spawnedCount;

        public SubEffecter_Skeleton(SubEffecterDef subDef, Effecter parent) : base(subDef, parent)
        {
            ticksUntilSpawn = subDef != null ? subDef.initialDelayTicks : 0;
        }

        public override void SubTrigger(TargetInfo A, TargetInfo B, int overrideSpawnTick = -1, bool force = false)
        {
            if (def is not SubEffecterDef_Skeleton skeletonDef || skeletonDef.effectDef == null) return;

            if (!skeletonDef.continuous || skeletonDef.makeMoteOnSubtrigger)
            {
                SpawnBurst(skeletonDef, A, B);
            }
        }

        public override void SubEffectTick(TargetInfo A, TargetInfo B)
        {
            base.SubEffectTick(A, B);
            if (def is not SubEffecterDef_Skeleton skeletonDef || skeletonDef.effectDef == null || !skeletonDef.continuous)
            {
                return;
            }

            if (spawnedCount >= skeletonDef.maxMoteCount) return;

            ticksUntilSpawn--;
            if (ticksUntilSpawn <= 0)
            {
                SpawnBurst(skeletonDef, A, B);
                ticksUntilSpawn = skeletonDef.ticksBetweenMotes > 0 ? skeletonDef.ticksBetweenMotes : 1;
                spawnedCount++;
            }
        }

        public override void SubCleanup()
        {
            if (def != null && def.destroyMoteOnCleanup && activeMotes.Count > 0)
            {
                for (int index = 0; index < activeMotes.Count; index++)
                {
                    Mote_Skeleton mote = activeMotes[index];
                    if (mote != null && !mote.Destroyed)
                    {
                        mote.RequestFinish(true);
                    }
                }
            }

            activeMotes.Clear();
            base.SubCleanup();
        }

        void SpawnBurst(SubEffecterDef_Skeleton skeletonDef, TargetInfo A, TargetInfo B)
        {
            Map map = A.Map ?? B.Map;
            if (map == null) return;

            Vector3 origin = ResolveSpawnOrigin(skeletonDef, A, B);
            Vector3 sharedOffset = Vector3.zero;
            if (parent != null)
            {
                Rand.PushState(parent.GetHashCode());
                if (A.CenterVector3 != B.CenterVector3)
                {
                    sharedOffset += (B.CenterVector3 - A.CenterVector3).normalized * parent.def.offsetTowardsTarget.RandomInRange;
                }
                Vector3 radiusOffset = Gen.RandomHorizontalVector(parent.def.positionRadius);
                Rand.PopState();
                if (EffectiveDimensions.HasValue)
                {
                    radiusOffset += Gen.Random2DVector(EffectiveDimensions.Value);
                }
                sharedOffset += radiusOffset + parent.offset;
                origin += sharedOffset;
            }

            float parentScale = parent != null ? parent.scale : 1f;
            float baseAngle = ResolveBaseAngle(skeletonDef, A, B);
            Thing attachTarget = ResolveAttachTarget(skeletonDef, A, B);
            int burst = skeletonDef.burstCount.RandomInRange;
            if (burst <= 0) return;

            PruneDestroyedMotes();

            for (int index = 0; index < burst; index++)
            {
                Vector3 localOffset = ResolveInstanceOffset(skeletonDef, A, B, parentScale);
                Vector3 spawnPos = origin + localOffset;
                float resolvedAngle = skeletonDef.rotateTowardsTargetCenter
                    ? (spawnPos - B.CenterVector3).AngleFlat()
                    : baseAngle;
                float rotation = skeletonDef.rotation.RandomInRange + resolvedAngle;
                float scale = skeletonDef.scale.RandomInRange * parentScale;
                Vector3 attachOffset = attachTarget != null ? sharedOffset + localOffset : Vector3.zero;

                EffectSpawnOptions spawnOptions = new()
                {
                    WorldPosition = spawnPos,
                    Rotation = rotation,
                    Scale = scale,
                    Color = EffectiveColor,
                    Animation = skeletonDef.animationName,
                    Loop = skeletonDef.loop,
                    VariantId = skeletonDef.variantId,
                    AttachTarget = attachTarget,
                    BoneChannel = skeletonDef.boneChannel,
                    BoneName = skeletonDef.boneName,
                    AttachPoint = skeletonDef.attachPoint,
                    AttachOffset = attachOffset,
                    FollowFlip = skeletonDef.followTargetFlip,
                    FollowRotation = skeletonDef.followTargetRotation,
                    FlipX = false
                };
                Mote_Skeleton mote = Mote_Skeleton.CreateAndSpawn(skeletonDef.effectDef, map, in spawnOptions);

                if (mote != null)
                {
                    mote.rotationRate = skeletonDef.rotationRate.RandomInRange;
                    // 附着模式下高度偏移已由 AttachOffset.y 承载，避免同时写入 yOffset 导致高度叠加两次。
                    mote.yOffset = attachTarget != null ? 0f : sharedOffset.y + localOffset.y;
                    if (skeletonDef.destroyMoteOnCleanup)
                    {
                        activeMotes.Add(mote);
                    }
                }
            }
        }

        Vector3 ResolveSpawnOrigin(SubEffecterDef_Skeleton skeletonDef, TargetInfo A, TargetInfo B)
        {
            switch (EffectiveSpawnLocType)
            {
                case MoteSpawnLocType.OnSource:
                    return GetTargetPos(skeletonDef, A);
                case MoteSpawnLocType.OnTarget:
                    return GetTargetPos(skeletonDef, B);
                case MoteSpawnLocType.BetweenPositions:
                    {
                        Vector3 posA = A.HasThing ? A.Thing.DrawPos : A.Cell.ToVector3Shifted();
                        Vector3 posB = B.HasThing ? B.Thing.DrawPos : B.Cell.ToVector3Shifted();
                        if (A.HasThing && !A.Thing.Spawned) return posB;
                        if (B.HasThing && !B.Thing.Spawned) return posA;
                        return (posA * skeletonDef.positionLerpFactor) + (posB * (1f - skeletonDef.positionLerpFactor));
                    }
                case MoteSpawnLocType.RandomCellOnTarget:
                    return (!B.HasThing ? CellRect.CenteredOn(B.Cell, 0) : B.Thing.OccupiedRect()).RandomCell.ToVector3Shifted();
                case MoteSpawnLocType.BetweenTouchingCells:
                    return A.Cell.ToVector3Shifted() + ((B.Cell - A.Cell).ToVector3().normalized * 0.5f);
                default:
                    return GetTargetPos(skeletonDef, A.IsValid ? A : B);
            }
        }

        static Vector3 GetTargetPos(SubEffecterDef_Skeleton skeletonDef, TargetInfo target)
        {
            if (target.HasThing &&
                SkeletonUtil.TryResolveEffectAnchor(target.Thing, skeletonDef.boneChannel, skeletonDef.boneName, skeletonDef.attachPoint, out Vector3 anchor))
            {
                return anchor;
            }

            return target.HasThing ? target.Thing.DrawPos : target.CenterVector3;
        }

        float ResolveBaseAngle(SubEffecterDef_Skeleton skeletonDef, TargetInfo A, TargetInfo B)
        {
            if (skeletonDef.absoluteAngle) return 0f;
            if (skeletonDef.useTargetAInitialRotation && A.HasThing) return A.Thing.Rotation.AsAngle;
            if (skeletonDef.useTargetBInitialRotation && B.HasThing) return B.Thing.Rotation.AsAngle;
            return (B.Cell - A.Cell).AngleFlat;
        }

        Thing ResolveAttachTarget(SubEffecterDef_Skeleton skeletonDef, TargetInfo A, TargetInfo B)
        {
            if (!skeletonDef.attachToSpawnThing) return null;
            if (EffectiveSpawnLocType == MoteSpawnLocType.OnSource && A.HasThing) return A.Thing;
            if (EffectiveSpawnLocType == MoteSpawnLocType.OnTarget && B.HasThing) return B.Thing;
            return null;
        }

        Vector3 ResolveInstanceOffset(SubEffecterDef_Skeleton skeletonDef, TargetInfo A, TargetInfo B, float parentScale)
        {
            Vector3 offset = EffectiveOffset;
            if (skeletonDef.useTargetAInitialRotation && A.HasThing)
            {
                offset = offset.RotatedBy(A.Thing.Rotation);
            }
            else if (skeletonDef.useTargetBInitialRotation && B.HasThing)
            {
                offset = offset.RotatedBy(B.Thing.Rotation);
            }
            else if (skeletonDef.useTargetABodyAngle && A.HasThing && A.Thing is Pawn pawnA)
            {
                offset = offset.RotatedBy(pawnA.Drawer.renderer.BodyAngle(PawnRenderFlags.None));
            }
            else if (skeletonDef.useTargetBBodyAngle && B.HasThing && B.Thing is Pawn pawnB)
            {
                offset = offset.RotatedBy(pawnB.Drawer.renderer.BodyAngle(PawnRenderFlags.None));
            }

            if (!skeletonDef.perRotationOffsets.NullOrEmpty())
            {
                Thing rotThing = EffectiveSpawnLocType == MoteSpawnLocType.OnSource ? A.Thing : B.Thing;
                if (rotThing != null)
                {
                    int rotIndex = rotThing.Rotation.AsInt;
                    if ((uint)rotIndex < (uint)skeletonDef.perRotationOffsets.Count)
                    {
                        offset += skeletonDef.perRotationOffsets[rotIndex];
                    }
                }
            }

            offset *= parentScale;
            if (skeletonDef.positionRadius > 0f)
            {
                offset += Rand.InsideAnnulusVector3(skeletonDef.positionRadiusMin, skeletonDef.positionRadius) * parentScale;
            }
            return offset;
        }

        void PruneDestroyedMotes()
        {
            for (int index = activeMotes.Count - 1; index >= 0; index--)
            {
                Mote_Skeleton mote = activeMotes[index];
                if (mote == null || mote.Destroyed)
                {
                    activeMotes.RemoveAt(index);
                }
            }
        }
    }
}
