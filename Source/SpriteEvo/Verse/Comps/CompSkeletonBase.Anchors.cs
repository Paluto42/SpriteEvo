using SpriteEvo.Runtime;
using UnityEngine;
using Verse;

namespace SpriteEvo
{
    public abstract partial class CompSkeletonBase
    {
        public bool TryGetAnchorWorld(string anchorId, out Vector3 position, out Vector3 forward)
        {
            position = default;
            forward = default;
            if (!UnityData.IsInMainThread || IsDestroyed || !HasValidHost || !parent.Spawned || string.IsNullOrWhiteSpace(anchorId)) return false;

            EnsureAnimator();
            SkeletonHostRecord record = hostRecord;
            if (IsStaleRecord(record) || !TryGetHostMatrixAndFacing(out Matrix4x4 matrix, out Rot4 facing) || IsStaleRecord(record) ||
                !record.Animator.TryGetAnchor(SkeletonHostUtil.ToSkeletonFacing(facing), aimTargets, in matrix, anchorId,
                    out Vector2 localPosition, out Vector2 localForward) || IsStaleRecord(record)) return false;

            Vector3 worldPosition = matrix.MultiplyPoint3x4(new Vector3(localPosition.x, 0f, localPosition.y));
            Vector3 worldForward = matrix.MultiplyVector(new Vector3(localForward.x, 0f, localForward.y));
            float length = worldForward.magnitude;
            if (!float.IsFinite(worldPosition.x) || !float.IsFinite(worldPosition.y) || !float.IsFinite(worldPosition.z) ||
                !float.IsFinite(length) || length <= 0.000001f) return false;

            position = worldPosition;
            forward = worldForward / length;
            return true;
        }
    }
}
