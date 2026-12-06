#if !RIMWORLD_1_7
// 制作端按组件类名拆分脚本；若更改完整类型名，在游戏侧首次加载前用 RimUnity.Assets.TypeResolver.Register 登记映射。
// 这些字段只由制作端序列化，不由空壳脚本读取。
#pragma warning disable CS0414
using UnityEngine;
using SpriteEvo.Runtime;

namespace SpriteEvo.Runtime
{
    public enum GraphicFitMode : byte
    {
        Default = 0,
        AutoBounds = 1
    }

    public enum SkeletonFacing : byte
    {
        North = 0,
        East = 1,
        South = 2,
        West = 3
    }
}

namespace SpriteEvo.Experimental.RimUnity
{
    public enum EvoRimUnityRenderMode
    {
        DirectWaylith,
        RimUnityMeshRenderer
    }

    // 仅导出桥接自身字段；不要继承 Unity MaskableGraphic，否则导出的 m_Color/m_Maskable 等字段在 RimUnity MeshGraphic 反序列化时会报错。
    [RequireComponent(typeof(RectTransform))]
    public class EvoSkeletonGraphic : MonoBehaviour
    {
        [SerializeField] string skeletonDefName = "";
        [SerializeField] string variantId = "";
        [SerializeField] GraphicFitMode fitMode = GraphicFitMode.Default;
        [SerializeField] bool clipToRect = false;
        [SerializeField] float autoBoundsPadding = -1f;
        [SerializeField] Vector2 contentOffset = Vector2.zero;
        [SerializeField] float contentScale = 1f;
        [SerializeField] bool autoAdvance = true;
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
    }

    public class EvoBoneFollower : MonoBehaviour
    {
        [SerializeField] EvoSkeletonBehaviour source = null;
        [SerializeField] string boneName = "";
        [SerializeField] bool followRotation = true;
        [SerializeField] bool followScale = false;
        [SerializeField] Vector3 localOffset = Vector3.zero;
    }
}
#pragma warning restore CS0414
#endif
