using System;
using System.Collections.Generic;

namespace SpriteEvo.Pooling
{
    public class KeyedLruPool<TKey, TValue> where TValue : class
    {
        readonly Func<TValue, bool> isInUse;
        readonly Action<TValue> onEvict;
        readonly Dictionary<TKey, TValue> entries = [];
        readonly LinkedList<TKey> idleOrder = new();
        readonly Dictionary<TKey, LinkedListNode<TKey>> idleNodes = [];
        readonly Dictionary<TKey, HashSet<TValue>> replaced = [];
        int maxIdle;

        public KeyedLruPool(int maxIdle, Func<TValue, bool> isInUse, Action<TValue> onEvict)
        {
            this.maxIdle = Math.Max(0, maxIdle);
            this.isInUse = isInUse;
            this.onEvict = onEvict;
        }

        public int ActiveCount
        {
            get { return entries.Count - idleNodes.Count; }
        }

        public int IdleCount
        {
            get { return idleNodes.Count; }
        }

        public int MaxIdle
        {
            get { return maxIdle; }
            set
            {
                int clamped = Math.Max(0, value);
                if (maxIdle == clamped) return;

                maxIdle = clamped;
                Trim();
            }
        }

        public bool TryPeek(TKey key, out TValue value)
        {
            value = null;
            return key != null && entries.TryGetValue(key, out value);
        }

        public bool TryGet(TKey key, out TValue value)
        {
            value = null;
            if (key == null || !entries.TryGetValue(key, out TValue found)) return false;

            if (idleNodes.TryGetValue(key, out LinkedListNode<TKey> node))
            {
                idleOrder.Remove(node);
                idleOrder.AddLast(node);
            }

            value = found;
            return true;
        }

        public void Store(TKey key, TValue value, bool active)
        {
            if (key == null || value == null) return;

            RemoveReplaced(key, value);
            List<TValue> evictedBatch = null;
            if (entries.TryGetValue(key, out TValue previous) && !ReferenceEquals(previous, value))
            {
                bool inUse = IsEntryInUse(key, previous);
                RemoveIdleNode(key);
                if (inUse)
                {
                    if (!replaced.TryGetValue(key, out HashSet<TValue> retired))
                    {
                        retired = new(ReferenceEqualityComparer.Instance);
                        replaced.Add(key, retired);
                    }
                    retired.Add(previous);
                }
                else
                {
                    evictedBatch ??= [];
                    evictedBatch.Add(previous);
                }
            }
            entries[key] = value;

            bool effectiveActive = active || (isInUse != null && isInUse(value));
            if (effectiveActive)
            {
                RemoveIdleNode(key);
            }
            else
            {
                TouchIdle(key);
                // 刚加载完成的句柄可能马上被调用方 Retain，不在此处自淘汰；待归还闲置或缩容时释放。
                CollectTrimEvictions(key, true, ref evictedBatch);
            }

            InvokeEvictions(evictedBatch);
        }

        public void MarkActive(TKey key, TValue value)
        {
            if (key == null || value == null) return;

            if (entries.TryGetValue(key, out TValue current) && ReferenceEquals(current, value))
            {
                RemoveIdleNode(key);
            }
        }

        public void MarkIdle(TKey key, TValue value)
        {
            if (key == null || value == null) throw new InvalidOperationException("A null key or value cannot be returned to the pool.");

            if (!entries.TryGetValue(key, out TValue current) || !ReferenceEquals(current, value))
            {
                if (!replaced.TryGetValue(key, out HashSet<TValue> retired) || !retired.Contains(value))
                {
                    throw new InvalidOperationException($"Value does not belong to pool key '{key}'.");
                }
                if (isInUse != null && isInUse(value)) return;

                RemoveReplaced(key, value);
                onEvict?.Invoke(value);
                return;
            }

            // 实际仍被占用时不写入闲置链表，确保主动卸载与容量淘汰遵循同一套活跃检查。
            if (isInUse != null && isInUse(value))
            {
                RemoveIdleNode(key);
                return;
            }

            TouchIdle(key);
            Trim();
        }

        public void Trim()
        {
            List<TValue> evictedBatch = null;
            CollectTrimEvictions(default, false, ref evictedBatch);
            InvokeEvictions(evictedBatch);
        }

        // 热重载 Def / 着色器时令全部池中条目失效：闲置项立即淘汰，活跃项转入 retired 待最后一个引用归还后自动释放。
        public void InvalidateAll()
        {
            List<TValue> evictedBatch = null;
            List<KeyValuePair<TKey, TValue>> snapshot = [.. entries];
            entries.Clear();
            idleOrder.Clear();
            idleNodes.Clear();

            for (int index = 0; index < snapshot.Count; index++)
            {
                TKey key = snapshot[index].Key;
                TValue value = snapshot[index].Value;
                if (isInUse != null && isInUse(value))
                {
                    if (!replaced.TryGetValue(key, out HashSet<TValue> retired))
                    {
                        retired = new(ReferenceEqualityComparer.Instance);
                        replaced.Add(key, retired);
                    }
                    retired.Add(value);
                }
                else
                {
                    evictedBatch ??= [];
                    evictedBatch.Add(value);
                }
            }

            InvokeEvictions(evictedBatch);
        }

        public void ForEachValue(Action<TValue> visitor)
        {
            if (visitor == null) return;

            foreach (TValue value in entries.Values)
            {
                visitor(value);
            }
            foreach (HashSet<TValue> retired in replaced.Values)
            {
                foreach (TValue value in retired)
                {
                    visitor(value);
                }
            }
        }

        // 若指定键存在且当前未被占用，则立即移出池并触发淘汰回调。
        public bool TryRemoveIfIdle(TKey key)
        {
            if (key == null || !entries.TryGetValue(key, out TValue current)) return false;
            if (IsEntryInUse(key, current)) return false;

            RemoveIdleNode(key);
            entries.Remove(key);
            onEvict?.Invoke(current);
            return true;
        }

        public void Clear()
        {
            List<TKey> removable = null;
            foreach (KeyValuePair<TKey, TValue> pair in entries)
            {
                if (IsEntryInUse(pair.Key, pair.Value)) continue;

                removable ??= [];
                removable.Add(pair.Key);
            }
            if (removable == null) return;

            List<TValue> evictedBatch = null;
            for (int index = 0; index < removable.Count; index++)
            {
                TKey key = removable[index];
                if (!entries.TryGetValue(key, out TValue current) || IsEntryInUse(key, current)) continue;

                RemoveIdleNode(key);
                entries.Remove(key);
                evictedBatch ??= [];
                evictedBatch.Add(current);
            }

            InvokeEvictions(evictedBatch);
        }

        bool IsEntryInUse(TKey key, TValue value)
        {
            return isInUse != null ? isInUse(value) : !idleNodes.ContainsKey(key);
        }

        void CollectTrimEvictions(TKey protectedKey, bool hasProtectedKey, ref List<TValue> evictedBatch)
        {
            while (idleOrder.Count > maxIdle)
            {
                LinkedListNode<TKey> candidate = idleOrder.First;
                if (hasProtectedKey && candidate != null && EqualityComparer<TKey>.Default.Equals(candidate.Value, protectedKey))
                {
                    candidate = candidate.Next;
                }
                if (candidate == null) break;

                TKey candidateKey = candidate.Value;
                idleOrder.Remove(candidate);
                idleNodes.Remove(candidateKey);
                if (!entries.TryGetValue(candidateKey, out TValue value)) continue;
                if (isInUse != null && isInUse(value)) continue;

                entries.Remove(candidateKey);
                evictedBatch ??= [];
                evictedBatch.Add(value);
            }
        }

        void InvokeEvictions(List<TValue> evictedBatch)
        {
            if (evictedBatch == null || onEvict == null) return;

            List<Exception> errors = null;
            for (int index = 0; index < evictedBatch.Count; index++)
            {
                try
                {
                    onEvict(evictedBatch[index]);
                }
                catch (Exception exception)
                {
                    errors ??= [];
                    errors.Add(exception);
                }
            }

            if (errors == null) return;
            if (errors.Count == 1) throw errors[0];
            throw new AggregateException(errors);
        }

        bool RemoveReplaced(TKey key, TValue value)
        {
            if (!replaced.TryGetValue(key, out HashSet<TValue> retired) || !retired.Remove(value)) return false;
            if (retired.Count == 0) replaced.Remove(key);
            return true;
        }

        void TouchIdle(TKey key)
        {
            if (idleNodes.TryGetValue(key, out LinkedListNode<TKey> existing))
            {
                idleOrder.Remove(existing);
                idleOrder.AddLast(existing);
            }
            else
            {
                LinkedListNode<TKey> node = idleOrder.AddLast(key);
                idleNodes.Add(key, node);
            }
        }

        void RemoveIdleNode(TKey key)
        {
            if (idleNodes.Remove(key, out LinkedListNode<TKey> node))
            {
                idleOrder.Remove(node);
            }
        }
    }
}
