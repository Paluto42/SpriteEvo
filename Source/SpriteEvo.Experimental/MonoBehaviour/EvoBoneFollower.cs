#if RIMWORLD_1_7
using global::RimUnity;

namespace SpriteEvo.Experimental.RimUnity;

public class EvoBoneFollower : MonoBehaviour
{
    [SerializeField] EvoSkeletonBehaviour source = null;
    [SerializeField] string boneName = "";
    [SerializeField] bool followRotation = true;
    [SerializeField] bool followScale = false;
    [SerializeField] Vector3 localOffset = Vector3.zero;

    void OnEnable()
    {
        if (source == null) source = GetComponentInParent<EvoSkeletonBehaviour>(true);
    }

    void LateUpdate()
    {
        if (source == null || !source.isActiveAndEnabled || source.transform == transform) return;
        if (!source.TryGetBoneMatrix(boneName, out Matrix4x4 world, out Vector3 scale)) return;
        // 直接乘骨骼仿射矩阵，镜像和斜切都能正确作用于偏移。
        transform.position = world.MultiplyPoint3x4(localOffset);
        if (followRotation) transform.rotation = EvoSkeletonBehaviour.BoneRotation(in world);
        if (followScale) transform.localScale = scale;
    }
}
#endif
