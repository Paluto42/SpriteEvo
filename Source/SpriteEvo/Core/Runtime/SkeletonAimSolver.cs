using System;
using UnityEngine;

namespace SpriteEvo.Runtime
{
    internal sealed class SkeletonAimSolver
    {
        const float Epsilon = 0.00001f;
        const int MaxWrites = 8;

        readonly record struct ArmIndices(int Upper, int Forearm, int Hand);
        readonly record struct ArmPose(SkeletonPoseBone Upper, SkeletonPoseBone Forearm, SkeletonPoseBone Hand, float First, float Second)
        {
            internal float MinReach => Math.Abs(First - Second);
            internal float MaxReach => First + Second;
        }

        struct Profile
        {
            internal AimProfileBinding Binding;
            internal int Rotation;
            internal int Chest;
            internal ArmIndices Primary;
            internal ArmIndices Support;
            internal float PrimaryBend;
            internal float SupportBend;
        }

        struct Plan
        {
            internal int Anchor;
            internal int Count;
            internal bool Valid;
            internal bool Committed;
        }

        readonly ResolvedAnchor[] anchors;
        readonly Profile[] profiles;
        readonly Plan[] plans;
        readonly AimBoneWrite[] writes;

        internal SkeletonAimSolver(SkeletonAimBindings bindings, ISkeletonAimPose pose)
        {
            anchors = new ResolvedAnchor[bindings.Anchors.Length];
            for (int i = 0; i < anchors.Length; i++)
            {
                AnchorBinding anchor = bindings.Anchors[i];
                anchors[i] = new(anchor, pose.FindBoneIndex(anchor.Bone), pose.FindSlotIndex(anchor.Slot), pose.FindSlotIndex(anchor.TipSlot));
            }

            profiles = new Profile[bindings.Profiles.Length];
            plans = new Plan[profiles.Length];
            writes = new AimBoneWrite[profiles.Length * MaxWrites];
            for (int i = 0; i < profiles.Length; i++)
            {
                AimProfileBinding profile = bindings.Profiles[i];
                profiles[i] = new()
                {
                    Binding = profile,
                    Rotation = pose.FindBoneIndex(profile.RotationBone),
                    Chest = pose.FindBoneIndex(profile.ChestBone),
                    Primary = ResolveArm(pose, profile.Primary),
                    Support = ResolveArm(pose, profile.Support)
                };
            }
        }

        static ArmIndices ResolveArm(ISkeletonAimPose pose, AimArmBinding? binding)
        {
            if (binding is not AimArmBinding arm) return new(-1, -1, -1);
            return new(pose.FindBoneIndex(arm.Upper), pose.FindBoneIndex(arm.Forearm), pose.FindBoneIndex(arm.Hand));
        }

        int FindAnchor(string id, SkeletonFacing facing)
        {
            int fallback = -1;
            for (int i = 0; i < anchors.Length; i++)
            {
                AnchorBinding binding = anchors[i].Binding;
                if (binding.Id != id || !SkeletonAimBindings.Includes(binding.Facings, facing)) continue;
                if (binding.Facings.HasValue) return i;
                fallback = i;
            }
            return fallback;
        }

        internal bool TryRead(ISkeletonAimPose pose, string id, SkeletonFacing facing, SkeletonFacing? slotFacing,
            out Vector2 position, out Vector2 direction)
        {
            position = default;
            direction = default;
            int index = FindAnchor(id, facing);
            return index >= 0 && pose.TryReadAnchor(in anchors[index], slotFacing, out position, out direction);
        }

        internal void Apply(ISkeletonAimPose pose, SkeletonFacing facing, SkeletonFacing? slotFacing, SkeletonAimTargets targets,
            in Matrix4x4 worldToLocal)
        {
            // 所有候选先从未改写的姿态取样；冲突时后面的配置不能改变前面已使用的输入。
            for (int i = 0; i < profiles.Length; i++)
            {
                plans[i] = default;
                ref Profile profile = ref profiles[i];
                AimProfileBinding binding = profile.Binding;
                if (!SkeletonAimBindings.Includes(binding.Facings, facing) ||
                    (!binding.Facings.HasValue && HasFacingOverride(binding.Id, facing)) ||
                    !targets.TryGet(binding.Id, out SkeletonAimTarget input)) continue;

                int anchor = FindAnchor(binding.Anchor, facing);
                if (anchor < 0 || !pose.TryReadAnchor(in anchors[anchor], slotFacing, out Vector2 muzzle, out Vector2 forward) ||
                    !pose.TryGetBone(profile.Rotation, out SkeletonPoseBone weapon)) continue;

                Vector3 local = worldToLocal.MultiplyPoint3x4(input.World);
                Vector2 target = new(local.x, local.z);
                if (!IsFinite(target)) continue;

                Span<AimBoneWrite> plan = writes.AsSpan(i * MaxWrites, MaxWrites);
                plans[i].Anchor = anchor;
                int count = BuildPlan(pose, ref profile, in weapon, muzzle, forward, target, input.Weight, plan);
                plans[i].Valid = count >= 0;
                plans[i].Count = Math.Max(0, count);
            }

            for (int i = 0; i < plans.Length; i++)
            {
                ref Plan plan = ref plans[i];
                if (!plan.Valid) continue;
                ReadOnlySpan<AimBoneWrite> current = writes.AsSpan(i * MaxWrites, plan.Count);
                bool conflict = false;
                for (int j = 0; j < i; j++)
                {
                    if (!plans[j].Committed) continue;
                    ReadOnlySpan<AimBoneWrite> previous = writes.AsSpan(j * MaxWrites, plans[j].Count);
                    if (Touches(pose, previous, ref profiles[i], in anchors[plan.Anchor], slotFacing) ||
                        Touches(pose, current, ref profiles[j], in anchors[plans[j].Anchor], slotFacing))
                    {
                        conflict = true;
                        break;
                    }
                }

                // 查询不缓存计划中的枪口；提交完成后从实际骨架和附件重新读取。
                if (!conflict && (current.IsEmpty || pose.ApplyAim(current))) plan.Committed = true;
            }
        }

        bool HasFacingOverride(string id, SkeletonFacing facing)
        {
            foreach (ref Profile profile in profiles.AsSpan())
            {
                AimProfileBinding binding = profile.Binding;
                if (binding.Id == id && binding.Facings.HasValue && SkeletonAimBindings.Includes(binding.Facings, facing)) return true;
            }
            return false;
        }

        static bool Touches(ISkeletonAimPose pose, ReadOnlySpan<AimBoneWrite> source, ref Profile target,
            in ResolvedAnchor anchor, SkeletonFacing? slotFacing)
        {
            foreach (ref readonly AimBoneWrite write in source)
            {
                int root = write.Bone;
                if (IsUnder(pose, target.Rotation, root) || IsUnder(pose, target.Chest, root) ||
                    TouchesArm(pose, target.Primary, root) || TouchesArm(pose, target.Support, root) ||
                    pose.AnchorReadsSubtree(in anchor, slotFacing, root)) return true;
            }
            return false;
        }

        static bool TouchesArm(ISkeletonAimPose pose, ArmIndices arm, int root)
        {
            return IsUnder(pose, arm.Upper, root) || IsUnder(pose, arm.Forearm, root) || IsUnder(pose, arm.Hand, root);
        }

        internal static bool IsUnder(ISkeletonAimPose pose, int bone, int root)
        {
            for (int current = bone; current >= 0; current = pose.GetParentBone(current))
            {
                if (current == root) return true;
            }
            return false;
        }

        static int BuildPlan(ISkeletonAimPose pose, ref Profile profile, in SkeletonPoseBone weapon, Vector2 muzzle, Vector2 forward,
            Vector2 target, float weight, Span<AimBoneWrite> plan)
        {
            AimProfileBinding binding = profile.Binding;
            if (!float.IsFinite(binding.MaxDelta) || binding.MaxDelta <= 0f || binding.MaxDelta > 180f ||
                !float.IsFinite(binding.MaxLean) || binding.MaxLean < 0f || !float.IsFinite(binding.LeanFactor)) return -1;

            if (!binding.Primary.HasValue)
            {
                if (!TryRayDelta(weapon.Position, muzzle, forward, target, out float rotation)) return 0;
                rotation = Math.Clamp(rotation, -binding.MaxDelta, binding.MaxDelta) * weight;
                if (Math.Abs(rotation) < Epsilon) return 0;
                plan[0] = new(weapon.Index, default, weapon.Rotation + rotation, false);
                return 1;
            }

            if (!TryArm(pose, profile.Primary, ref profile.PrimaryBend, out ArmPose primary) ||
                TouchesArm(pose, profile.Primary, weapon.Index)) return -1;

            SkeletonPoseBone chest = default;
            bool hasChest = binding.ChestBone != null;
            if (hasChest && (!pose.TryGetBone(profile.Chest, out chest) || IsUnder(pose, chest.Index, weapon.Index) ||
                !IsUnder(pose, primary.Upper.Index, chest.Index) || primary.Upper.Index == chest.Index)) return -1;

            bool hasSupport = TryArm(pose, profile.Support, ref profile.SupportBend, out ArmPose support) &&
                !TouchesArm(pose, profile.Support, weapon.Index) &&
                !TouchesArm(pose, profile.Support, primary.Upper.Index) && !TouchesArm(pose, profile.Primary, support.Upper.Index);
            if (!TryRayDelta(primary.Hand.Position, muzzle, forward, target, out float delta)) return 0;

            Vector2 wrist = primary.Hand.Position;
            Vector2 shoulder = primary.Upper.Position;
            Vector2 otherShoulder = support.Upper.Position;
            Vector2 otherGrip = default;
            float lean = 0f;
            bool useSupport = false;
            float wanted = delta;
            for (int i = 0; i < 12; i++)
            {
                delta = Math.Clamp(wanted, -binding.MaxDelta, binding.MaxDelta) * weight;
                lean = hasChest ? Math.Clamp(delta * binding.LeanFactor, -binding.MaxLean, binding.MaxLean) : 0f;
                shoulder = RotateAround(primary.Upper.Position, chest.Position, lean);
                wrist = RotateAround(primary.Hand.Position, chest.Position, lean);
                otherShoulder = hasChest && hasSupport && IsUnder(pose, support.Upper.Index, chest.Index)
                    ? RotateAround(support.Upper.Position, chest.Position, lean)
                    : support.Upper.Position;
                otherGrip = Rotate(support.Hand.Position - primary.Hand.Position, delta);
                useSupport = hasSupport && TrySharedGrip(wrist, shoulder, in primary, otherShoulder - otherGrip, in support, out wrist);

                // 倾身和副手都可能挪动主握位；用新握位重算枪口射线，而不是重新转一遍骨架。
                Vector2 translatedMuzzle = muzzle + wrist - primary.Hand.Position;
                if (!TryRayDelta(wrist, translatedMuzzle, forward, target, out float next)) break;
                float difference = WrapDegrees(next - wanted);
                if (Math.Abs(difference) < 0.005f) break;
                wanted = WrapDegrees(wanted + (difference * 0.5f));
            }

            if (Math.Abs(delta) < Epsilon) return 0;
            int count = 0;
            if (hasChest && Math.Abs(lean) >= Epsilon) plan[count++] = new(chest.Index, default, chest.Rotation + lean, false);
            if (!WriteArm(in primary, shoulder, wrist, delta, profile.PrimaryBend, plan[count..])) return -1;
            count += 3;
            if (useSupport && WriteArm(in support, otherShoulder, wrist + otherGrip, delta, profile.SupportBend, plan[count..]))
            {
                count += 3;
            }
            Vector2 position = wrist + Rotate(weapon.Position - primary.Hand.Position, delta);
            plan[count++] = new(weapon.Index, position, weapon.Rotation + delta, true);
            return count;
        }

        static bool TryArm(ISkeletonAimPose pose, ArmIndices indices, ref float stableBend, out ArmPose arm)
        {
            arm = default;
            if (indices.Upper < 0 || indices.Forearm == indices.Upper || indices.Hand == indices.Forearm ||
                !IsUnder(pose, indices.Forearm, indices.Upper) || !IsUnder(pose, indices.Hand, indices.Forearm) ||
                !pose.TryGetBone(indices.Upper, out SkeletonPoseBone upper) ||
                !pose.TryGetBone(indices.Forearm, out SkeletonPoseBone forearm) ||
                !pose.TryGetBone(indices.Hand, out SkeletonPoseBone hand)) return false;

            Vector2 a = forearm.Position - upper.Position;
            Vector2 b = hand.Position - forearm.Position;
            float first = a.magnitude;
            float second = b.magnitude;
            if (!float.IsFinite(first) || !float.IsFinite(second) || first <= Epsilon || second <= Epsilon) return false;

            stableBend = ResolveBend(a, b, stableBend);
            arm = new(upper, forearm, hand, first, second);
            return true;
        }

        internal static float ResolveBend(Vector2 upper, Vector2 forearm, float previous)
        {
            float cross = Cross(upper, forearm);
            return Math.Abs(cross) > upper.magnitude * forearm.magnitude * 0.002f
                ? Math.Sign(cross)
                : previous == 0f ? 1f : previous;
        }

        static bool WriteArm(in ArmPose arm, Vector2 shoulder, Vector2 wrist, float delta, float bend, Span<AimBoneWrite> plan)
        {
            Vector2 toWrist = wrist - shoulder;
            float distance = toWrist.magnitude;
            if (!WithinReach(distance, in arm)) return false;
            Vector2 direction = distance > Epsilon ? toWrist / distance : (arm.Forearm.Position - arm.Upper.Position) / arm.First;
            float projection = distance > Epsilon
                ? ((distance * distance) + (arm.First * arm.First) - (arm.Second * arm.Second)) / (2f * distance)
                : arm.First;
            float height = MathF.Sqrt(Math.Max(0f, (arm.First * arm.First) - (projection * projection)));
            Vector2 elbow = shoulder + (direction * projection) - (Perpendicular(direction) * (height * bend));
            float upperAngle = arm.Upper.Rotation + WrapDegrees(Angle(elbow - shoulder) - Angle(arm.Forearm.Position - arm.Upper.Position));
            float forearmAngle = arm.Forearm.Rotation + WrapDegrees(Angle(wrist - elbow) - Angle(arm.Hand.Position - arm.Forearm.Position));
            plan[0] = new(arm.Upper.Index, shoulder, upperAngle, true);
            plan[1] = new(arm.Forearm.Index, elbow, forearmAngle, true);
            plan[2] = new(arm.Hand.Index, wrist, arm.Hand.Rotation + delta, true);
            return true;
        }

        static bool TrySharedGrip(Vector2 preferred, Vector2 a, in ArmPose primary, Vector2 b, in ArmPose support, out Vector2 grip)
        {
            grip = preferred;
            if (WithinReach((grip - b).magnitude, in support) && WithinReach((grip - a).magnitude, in primary)) return true;

            // 两个可达区域都是圆环。最近公共点在某段圆弧上，或在两条边界圆的交点上。
            float best = float.PositiveInfinity;
            Span<float> radiiA = stackalloc float[] { primary.MinReach, primary.MaxReach };
            Span<float> radiiB = stackalloc float[] { support.MinReach, support.MaxReach };
            foreach (float ra in radiiA)
            {
                ConsiderGrip(ProjectCircle(preferred, a, ra), preferred, a, in primary, b, in support, ref grip, ref best);
            }
            foreach (float rb in radiiB)
            {
                ConsiderGrip(ProjectCircle(preferred, b, rb), preferred, a, in primary, b, in support, ref grip, ref best);
            }

            Vector2 separation = b - a;
            float distance = separation.magnitude;
            if (distance <= Epsilon) return float.IsFinite(best);

            Vector2 axis = separation / distance;
            foreach (float ra in radiiA)
            {
                foreach (float rb in radiiB)
                {
                    if (distance > ra + rb || distance < Math.Abs(ra - rb)) continue;
                    float along = ((ra * ra) - (rb * rb) + (distance * distance)) / (2f * distance);
                    Vector2 middle = a + (axis * along);
                    Vector2 side = Perpendicular(axis) * MathF.Sqrt(Math.Max(0f, (ra * ra) - (along * along)));
                    ConsiderGrip(middle + side, preferred, a, in primary, b, in support, ref grip, ref best);
                    ConsiderGrip(middle - side, preferred, a, in primary, b, in support, ref grip, ref best);
                }
            }
            return float.IsFinite(best);
        }

        static void ConsiderGrip(Vector2 candidate, Vector2 preferred, Vector2 a, in ArmPose primary, Vector2 b, in ArmPose support,
            ref Vector2 grip, ref float best)
        {
            float error = (candidate - preferred).sqrMagnitude;
            if (error >= best || !WithinReach((candidate - a).magnitude, in primary) || !WithinReach((candidate - b).magnitude, in support)) return;
            best = error;
            grip = candidate;
        }

        static Vector2 ProjectCircle(Vector2 point, Vector2 center, float radius)
        {
            Vector2 offset = point - center;
            float length = offset.magnitude;
            return center + (length > Epsilon ? offset * (radius / length) : new Vector2(radius, 0f));
        }

        static bool WithinReach(float distance, in ArmPose arm)
        {
            return distance >= arm.MinReach - Epsilon && distance <= arm.MaxReach + Epsilon;
        }

        internal static bool TryRayDelta(Vector2 pivot, Vector2 muzzle, Vector2 forward, Vector2 target, out float delta)
        {
            delta = 0f;
            Vector2 toTarget = target - pivot;
            Vector2 fromPivot = muzzle - pivot;
            float radiusSquared = toTarget.sqrMagnitude;
            float sideways = Cross(forward, fromPivot);
            float along = Vector2.Dot(forward, fromPivot);
            float discriminant = radiusSquared - (sideways * sideways);
            if (!(radiusSquared > Epsilon * Epsilon) || !(discriminant >= 0f)) return false;

            // 在枪口坐标系中，目标与枪口的横向距离相同；只取枪口前方的交点。
            float hitAlong = MathF.Sqrt(discriminant);
            if (hitAlong < along - Epsilon) return false;
            Vector2 hit = (forward * hitAlong) + (Perpendicular(forward) * sideways);
            delta = WrapDegrees(Angle(toTarget) - Angle(hit));
            return float.IsFinite(delta);
        }

        internal static bool IsFinite(Vector2 value) => float.IsFinite(value.x) && float.IsFinite(value.y);

        static Vector2 RotateAround(Vector2 point, Vector2 pivot, float degrees)
        {
            return pivot + Rotate(point - pivot, degrees);
        }

        static Vector2 Rotate(Vector2 point, float degrees)
        {
            (float sin, float cos) = MathF.SinCos(degrees * (MathF.PI / 180f));
            return new((point.x * cos) - (point.y * sin), (point.x * sin) + (point.y * cos));
        }

        static Vector2 Perpendicular(Vector2 value) => new(-value.y, value.x);

        static float Cross(Vector2 a, Vector2 b) => (a.x * b.y) - (a.y * b.x);

        static float Angle(Vector2 direction) => MathF.Atan2(direction.y, direction.x) * (180f / MathF.PI);

        static float WrapDegrees(float degrees)
        {
            return MathF.IEEERemainder(degrees, 360f);
        }
    }
}
