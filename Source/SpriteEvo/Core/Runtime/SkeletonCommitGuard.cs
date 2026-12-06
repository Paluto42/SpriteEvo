using System;

namespace SpriteEvo.Runtime
{
    // 递增提交版本号并在作用域内标记释放中状态，退出时恢复原值，避免嵌套释放时误清标记。
    internal readonly ref struct SkeletonCommitGuard : IDisposable
    {
        readonly ref bool releasingFlag;
        readonly bool previousReleasing;

        SkeletonCommitGuard(ref int commitSerial, ref bool isReleasing)
        {
            commitSerial++;
            releasingFlag = ref isReleasing;
            previousReleasing = isReleasing;
            isReleasing = true;
        }

        public static SkeletonCommitGuard Enter(ref int commitSerial, ref bool isReleasing)
        {
            return new SkeletonCommitGuard(ref commitSerial, ref isReleasing);
        }

        public void Dispose()
        {
            releasingFlag = previousReleasing;
        }
    }
}
