using UnityEngine;

namespace SpriteEvo.Runtime
{
    // Spine 4.2 骨骼物理约束的运行时接口（Spine 3.8 下为空操作）。
    public interface ISkeletonPhysicsController
    {
        float PhysicsWind { get; }

        float PhysicsGravity { get; }

        float PhysicsMixScale { get; }

        void PhysicsTranslate(Vector2 delta);

        void PhysicsRotate(Vector2 center, float degrees);

        void ResetPhysics();

        void SetPhysicsWind(float windOffset);

        void SetPhysicsGravity(float gravityOffset);

        void SetPhysicsMixScale(float mixScale);
    }
}
