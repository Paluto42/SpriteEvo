using SpriteEvo.Assets;
using System.Collections.Generic;
using System.Threading;
using Verse;

namespace SpriteEvo.Runtime
{
    public class SpineRuntimeAdapterRegistry
    {
        readonly Lock gate = new();
        readonly Dictionary<SpineRuntimeVersion, ISpineRuntimeAdapter> adapters = [];

        public void Register(ISpineRuntimeAdapter adapter)
        {
            if (adapter != null && !TryRegister(adapter))
            {
                Log.Warning($"[SpriteEvo] Runtime adapter for {adapter.Version} is already registered; ignored '{adapter.GetType().FullName}'.");
            }
        }

        /// <summary>尝试注册运行时适配器；同版本已存在时拒绝覆盖并返回 false。</summary>
        public bool TryRegister(ISpineRuntimeAdapter adapter)
        {
            if (adapter == null) return false;

            // 加锁前读取外部属性，避免第三方实现持锁回调。
            SpineRuntimeVersion version = adapter.Version;
            lock (gate)
            {
                return adapters.TryAdd(version, adapter);
            }
        }

        public bool TryGet(SpineRuntimeVersion version, out ISpineRuntimeAdapter adapter)
        {
            lock (gate)
            {
                return adapters.TryGetValue(version, out adapter);
            }
        }
    }
}
