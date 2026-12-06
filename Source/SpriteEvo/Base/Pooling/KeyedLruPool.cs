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
            TValue evicted = null;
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
                    evicted = previous;
                }
            }
            entries[key] = value;

            if (active)
            {
                RemoveIdleNode(key);
            }
            else
            {
                TouchIdle(key);
                // 刚加载完成的句柄可能马上被调用方 Retain，不在此处自淘汰；待归还闲置或缩容时释放。
                TrimInternal(key, true);
            }
            if (evicted != null) onEvict?.Invoke(evicted);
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
                if (!RemoveReplaced(key, value)) throw new InvalidOperationException($"Value does not belong to pool key '{key}'.");
                onEvict?.Invoke(value);

                return;
            }

            TouchIdle(key);
            Trim();
        }

        public void Trim()
        {
            TrimInternal(default, false);
        }

        public void ForEachValue(Action<TValue> visitor)
        {
            if (visitor == null || entries.Count == 0) return;

            foreach (TValue value in entries.Values)
            {
                visitor(value);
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
            List<TKey> removable = [];
            foreach (KeyValuePair<TKey, TValue> pair in entries)
            {
                if (IsEntryInUse(pair.Key, pair.Value)) continue;

                removable.Add(pair.Key);
            }

            for (int index = 0; index < removable.Count; index++)
            {
                TryRemoveIfIdle(removable[index]);
            }
        }

        bool IsEntryInUse(TKey key, TValue value)
        {
            return isInUse != null ? isInUse(value) : !idleNodes.ContainsKey(key);
        }

        void TrimInternal(TKey protectedKey, bool hasProtectedKey)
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
                if (entries.Remove(candidateKey, out TValue evicted) && onEvict != null)
                {
                    onEvict(evicted);
                }
            }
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
