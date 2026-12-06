using SpriteEvo.Runtime;
using SpriteEvo.Serialization;
using System;
using System.Collections.Generic;
using Verse;

namespace SpriteEvo
{
    public abstract class CompProperties_SkeletonBase : CompProperties
    {
        public SpineSkeletonDef skeleton;

        // 留空时继承 skeleton.channel，均未填写时回退至默认主通道 "body"。
        public string channel;

        // 可选单通道状态序列化器类型；默认留空不启用框架骨骼状态存档，如需框架稀疏 XML 存档可显式设为 SpriteEvo.Serialization.SkeletonStateSerializer 或自定义子类。
        // 更推荐在 SkeletonBehavior 中定义完善的状态机以重建骨骼状态，而不是走存档恢复，除非确实有完整保存骨骼状态与轨道进度的需求。
        public Type serializerClass;

        protected CompProperties_SkeletonBase(Type compClass) : base(compClass)
        {
        }

        protected abstract Type ExpectedCompType { get; }

        // 解析该组件的最终通道名：组件显式配置的 channel 优先于 skeleton.channel，均为空时回退至默认主通道；覆写必须保持纯函数语义。
        public virtual string ResolveChannel()
        {
            if (!string.IsNullOrWhiteSpace(channel)) return channel.Trim();
            if (skeleton != null && !string.IsNullOrWhiteSpace(skeleton.channel)) return skeleton.channel.Trim();

            return SkeletonUtil.DefaultChannel;
        }

        public override IEnumerable<string> ConfigErrors(ThingDef parentDef)
        {
            foreach (string error in base.ConfigErrors(parentDef))
            {
                yield return error;
            }

            if (parentDef == null) yield break;

            string typeName = GetType().Name;
            Type expectedCompType = ExpectedCompType;
            if (compClass == null ||
                compClass.IsAbstract ||
                compClass.ContainsGenericParameters ||
                !expectedCompType.IsAssignableFrom(compClass) ||
                compClass.GetConstructor(Type.EmptyTypes) == null)
            {
                yield return $"{parentDef.defName}: {typeName} compClass '{compClass?.FullName ?? "null"}' must be a non-abstract, non-generic subclass of {expectedCompType.Name} with a public parameterless constructor.";
            }

            if (channel != null && string.IsNullOrWhiteSpace(channel))
            {
                yield return $"{parentDef.defName}: {typeName} channel cannot be empty or whitespace.";
            }

            if (serializerClass != null && !SkeletonTypeResolver.IsInstantiable<SkeletonStateSerializer>(serializerClass))
            {
                yield return $"{parentDef.defName}: {typeName} serializerClass '{serializerClass.FullName}' must inherit from {nameof(SkeletonStateSerializer)} with a public parameterless constructor.";
            }

            if (skeleton != null && !string.IsNullOrWhiteSpace(channel))
            {
                string trimmedChannel = channel.Trim();
                string skeletonChannel = skeleton.ResolveChannel();
                if (trimmedChannel != skeletonChannel)
                {
                    yield return $"{parentDef.defName}: {typeName} channel '{trimmedChannel}' conflicts with skeleton '{skeleton.defName}' channel '{skeletonChannel}'.";
                }
            }

            if (parentDef.comps == null) yield break;

            string resolvedChannel = ResolveChannel();
            for (int index = 0; index < parentDef.comps.Count; index++)
            {
                if (ReferenceEquals(parentDef.comps[index], this)) yield break;

                if (parentDef.comps[index] is CompProperties_SkeletonBase other &&
                    other.ExpectedCompType == expectedCompType &&
                    other.ResolveChannel() == resolvedChannel &&
                    (skeleton != null) == (other.skeleton != null))
                {
                    // 允许空占位通道（如继承自 Human 的默认 body 占位）与显式指定默认骨骼的组件共存。
                    yield return $"{parentDef.defName}: duplicate {typeName} channel '{resolvedChannel}'; only the first component saves channel state and extra save data.";
                    yield break;
                }
            }
        }
    }
}
