using SpriteEvo.Runtime;
using System;
using System.Collections.Generic;
using SavedTrackEntry = SpriteEvo.Runtime.TrackEntry;

#if SPINE42
using Spine;
using SpineTrackEntry = Spine.TrackEntry;
namespace Spine42.Waylith.Runtime;
#else
using SpineTrackEntry = Spine38.TrackEntry;
namespace Spine38.Waylith.Runtime;
#endif

internal partial class SkeletonRuntime
{
    readonly struct PendingTrackRestore
    {
        public readonly int Track;
        public readonly List<SavedTrackEntry> Entries;
        public readonly bool ResetPhysics;

        public PendingTrackRestore(int track, List<SavedTrackEntry> entries, bool resetPhysics)
        {
            Track = track;
            Entries = entries;
            ResetPhysics = resetPhysics;
        }
    }

    bool restoringTrack;
    int nativeEventDispatchDepth;
    List<PendingTrackRestore> pendingTrackRestores;
    Action<int, string> completedHandlers;
    Action<int, string> eventHandlers;
    Action<SkeletonEventData> eventDataHandlers;

    public void GetActiveTrackIndices(List<int> trackIndices)
    {
        if (trackIndices == null) return;

        trackIndices.Clear();
        if (disposed) return;

        int count = state.Tracks.Count;
        for (int index = 0; index < count; index++)
        {
            if (state.Tracks.Items[index] != null)
            {
                trackIndices.Add(index);
            }
        }
    }

    public bool CanFastSyncTrackTimes()
    {
        if (disposed || (pendingTrackRestores != null && pendingTrackRestores.Count > 0)) return false;

        int count = state.Tracks.Count;
        for (int index = 0; index < count; index++)
        {
            SpineTrackEntry entry = state.Tracks.Items[index];
            if (entry == null) continue;
            if (entry.MixingFrom != null || entry.Next != null) return false;
            if (AnimationName(entry) == null) return false;
        }
        return true;
    }

    public event Action<int, string> AnimationCompleted
    {
        add => completedHandlers += value;
        remove => completedHandlers -= value;
    }

    public event Action<int, string> AnimationEvent
    {
        add => eventHandlers += value;
        remove => eventHandlers -= value;
    }

    public event Action<SkeletonEventData> AnimationEventData
    {
        add => eventDataHandlers += value;
        remove => eventDataHandlers -= value;
    }

    public bool HasAnimation(string name)
    {
        return !disposed && !string.IsNullOrEmpty(name) && skeleton.Data.FindAnimation(name) != null;
    }

    public bool TryGetAnimationDuration(string name, out float duration)
    {
        duration = 0f;
        if (disposed || string.IsNullOrEmpty(name)) return false;
        Animation animation = skeleton.Data.FindAnimation(name);
        if (animation == null) return false;
        duration = animation.Duration;
        return true;
    }

    public bool TryGetEventTime(string animationName, string eventName, out float time)
    {
        time = 0f;
        return !disposed && asset.TryGetEventTime(animationName, eventName, out time);
    }

    public bool SetTrackTimeScale(int track, float timeScale)
    {
        if (disposed || track < 0 || !float.IsFinite(timeScale) || timeScale < 0f)
        {
            return false;
        }
        SpineTrackEntry current = state.GetCurrent(track);
        if (current == null) return false;
        current.TimeScale = timeScale;
        return true;
    }

    public bool SetTrackTime(int track, float trackTime)
    {
        if (disposed || track < 0 || !float.IsFinite(trackTime) || trackTime < 0f)
        {
            return false;
        }
        SpineTrackEntry current = state.GetCurrent(track);
        if (current == null) return false;
        current.TrackTime = trackTime;
        current.AnimationLast = trackTime > 0f ? current.AnimationTime : -1f;
        posePending = true;
        return true;
    }

    public bool TryGetTrackTime(int track, out float trackTime)
    {
        trackTime = 0f;
        if (disposed || track < 0) return false;
        SpineTrackEntry current = state.GetCurrent(track);
        if (current == null) return false;
        trackTime = current.TrackTime;
        return true;
    }

    public bool SetTrackAlpha(int track, float alpha)
    {
        if (disposed || track < 0 || !float.IsFinite(alpha) || alpha < 0f || alpha > 1f)
        {
            return false;
        }
        SpineTrackEntry current = state.GetCurrent(track);
        if (current == null) return false;
        current.Alpha = alpha;
        posePending = true;
        return true;
    }

    public bool ClearTrack(int track)
    {
        if (disposed || track < 0) return false;
        CancelPendingRestore(track);
        state.ClearTrack(track);
        posePending = true;
        return true;
    }

    public string GetAnimation(int track)
    {
        return !disposed && track >= 0 ? AnimationName(state.GetCurrent(track)) : null;
    }

    public bool GetLoop(int track)
    {
        return !disposed && track >= 0 && state.GetCurrent(track)?.Loop == true;
    }

    public bool SetAnimation(int track, string name, bool loop)
    {
        return TryApplyAnimation(track, name, loop, null);
    }

    public bool SetAnimation(int track, string name, bool loop, float mixDuration)
    {
        if (!float.IsFinite(mixDuration) || mixDuration < 0f) return false;

        return TryApplyAnimation(track, name, loop, mixDuration);
    }

    public bool AddAnimation(int track, string name, bool loop, float delay)
    {
        return TryQueueAnimation(track, name, loop, delay, null);
    }

    public bool AddAnimation(int track, string name, bool loop, float delay, float mixDuration)
    {
        if (!float.IsFinite(mixDuration) || mixDuration < 0f) return false;

        return TryQueueAnimation(track, name, loop, delay, mixDuration);
    }

    bool TryApplyAnimation(int track, string name, bool loop, float? mixDuration)
    {
        if (disposed || track < 0 || string.IsNullOrEmpty(name)) return false;

        Animation animation = skeleton.Data.FindAnimation(name);
        if (animation == null) return false;

        CancelPendingRestore(track);
        SpineTrackEntry entry = state.SetAnimation(track, animation, loop);
        if (mixDuration.HasValue)
        {
            entry.MixDuration = mixDuration.Value;
        }
        posePending = true;
        return true;
    }

    bool TryQueueAnimation(int track, string name, bool loop, float delay, float? mixDuration)
    {
        if (disposed || track < 0 || string.IsNullOrEmpty(name) || !float.IsFinite(delay))
        {
            return false;
        }

        Animation animation = skeleton.Data.FindAnimation(name);
        if (animation == null) return false;

#if SPINE42
        SpineTrackEntry entry = state.AddAnimation(track, animation, loop, delay);
        if (mixDuration.HasValue)
        {
            // AddAnimation 在 delay <= 0 时已按默认混合算好起播点，显式指定 mixDuration 需一并重算 delay。
            entry.SetMixDuration(mixDuration.Value, delay);
        }
#else
        SpineTrackEntry previous = null;
        if (mixDuration.HasValue && delay <= 0f)
        {
            previous = state.GetCurrent(track);
            if (previous != null)
            {
                while (previous.Next != null)
                {
                    previous = previous.Next;
                }
            }
        }

        SpineTrackEntry entry = state.AddAnimation(track, animation, loop, delay);
        if (mixDuration.HasValue)
        {
            entry.MixDuration = mixDuration.Value;
            if (delay <= 0f)
            {
                if (previous != null)
                {
                    float duration = previous.AnimationEnd - previous.AnimationStart;
                    float trackComplete = duration != 0f
                        ? (previous.Loop
                            ? duration * (1 + (int)(previous.TrackTime / duration))
                            : Math.Max(duration, previous.TrackTime))
                        : previous.TrackTime;
                    // 与 Spine 4.2 SetMixDuration 保持一致：将非正延迟钳制到 >= 0，避免 3.8 多带一段起播进度。
                    entry.Delay = Math.Max(0f, delay + trackComplete - mixDuration.Value);
                }
                else
                {
                    entry.Delay = 0f;
                }
            }
        }
#endif
        posePending = true;
        return true;
    }

    public bool SetEmptyAnimation(int track, float mixDuration)
    {
        if (disposed || track < 0 || !float.IsFinite(mixDuration) || mixDuration < 0f)
        {
            return false;
        }
        CancelPendingRestore(track);
        state.SetEmptyAnimation(track, mixDuration);
        posePending = true;
        return true;
    }

    public bool AddEmptyAnimation(int track, float mixDuration, float delay)
    {
        if (disposed || track < 0 || !float.IsFinite(mixDuration) || mixDuration < 0f || !float.IsFinite(delay))
        {
            return false;
        }
        state.AddEmptyAnimation(track, mixDuration, delay);
        posePending = true;
        return true;
    }

    public void ReadTrack(int track, List<SavedTrackEntry> entries)
    {
        if (entries == null) return;

        entries.Clear();
        if (disposed || track < 0) return;
        SpineTrackEntry current = state.GetCurrent(track);
        if (current == null) return;
        for (SpineTrackEntry from = current.MixingFrom; from != null; from = from.MixingFrom)
        {
            entries.Add(ReadEntry(from, TrackPart.MixingFrom));
        }
        entries.Reverse();
        entries.Add(ReadEntry(current, TrackPart.Current));
        for (SpineTrackEntry queued = current.Next; queued != null; queued = queued.Next)
        {
            entries.Add(ReadEntry(queued, TrackPart.Queued));
        }
    }

    public bool RestoreTrack(int track, List<SavedTrackEntry> entries)
    {
        return RestoreTrack(track, entries, true);
    }

    public bool RestoreTrack(int track, List<SavedTrackEntry> entries, bool resetPhysics)
    {
        if (disposed || track < 0 || entries == null || !HasRestorableTrack(entries)) return false;

        // 在原生事件排空期间延迟同实例轨道恢复，避免在 Spine Drain 运行时往同一队列追排 Complete 引发死循环。
        if (applyPoseDepth > 0 || nativeEventDispatchDepth > 0)
        {
            List<SavedTrackEntry> snapshot = new(entries.Count);
            for (int index = 0; index < entries.Count; index++)
            {
                if (entries[index] != null)
                {
                    snapshot.Add(entries[index].Clone());
                }
            }
            QueuePendingRestore(track, snapshot, resetPhysics);
            return true;
        }

        CancelPendingRestore(track);
        return ExecuteRestoreTrackImmediate(track, entries, resetPhysics);
    }

    bool ExecuteRestoreTrackImmediate(int track, List<SavedTrackEntry> entries, bool resetPhysics)
    {
        if (disposed || track < 0 || entries == null || !HasRestorableTrack(entries)) return false;

        restoringTrack = true;
        try
        {
            state.ClearTrack(track);
            bool anyQueuedStopped = false;
            for (int i = 0; i < entries.Count; i++)
            {
                SavedTrackEntry saved = entries[i];
                if (!IsValidEntry(saved)) continue;
                if (saved.part == TrackPart.Queued && anyQueuedStopped) break;

                Animation animation = null;
                if (saved.animation != null)
                {
                    animation = skeleton.Data.FindAnimation(saved.animation);
                    if (animation == null)
                    {
                        if (saved.part == TrackPart.Queued) anyQueuedStopped = true;
                        continue;
                    }
                }

                SpineTrackEntry entry;
                if (saved.part == TrackPart.Queued)
                {
                    // 队列中保存的是已经折算好的开始时间；先传入正延时，再还原绝对值，不重复扣混合时长。
                    entry = animation == null
                        ? state.AddEmptyAnimation(track, saved.mixDuration, 1f)
                        : state.AddAnimation(track, animation, saved.loop, 1f);
                }
                else
                {
                    entry = animation == null
                        ? state.SetEmptyAnimation(track, saved.mixDuration)
                        : state.SetAnimation(track, animation, saved.loop);
                }
                entry.TrackTime = saved.trackTime;
                entry.Delay = saved.delay;
                entry.MixDuration = saved.mixDuration;
                entry.MixTime = saved.mixTime;
                entry.TimeScale = saved.timeScale;
                entry.Alpha = saved.alpha;
                if (saved.part == TrackPart.MixingFrom)
                {
                    entry.AnimationLast = entry.AnimationTime;
                    // 已播过的淡出条目必须先应用一次；否则原生 SetAnimation 会把它当作未播放条目直接丢弃。
                    state.Apply(skeleton);
                }
                else if (saved.part == TrackPart.Current)
                {
                    // 仅对已播过正时长的条目同步事件游标；trackTime == 0 的未首次采样条目保留 -1，避免丢掉时间 0 事件。
                    entry.AnimationLast = saved.trackTime > 0f ? entry.AnimationTime : -1f;
                }
            }
#if SPINE42
            if (resetPhysics) pendingPhysicsReset = true;
#endif
            posePending = true;
            return true;
        }
        finally
        {
            restoringTrack = false;
        }
    }

    void QueuePendingRestore(int track, List<SavedTrackEntry> snapshot, bool resetPhysics)
    {
        pendingTrackRestores ??= [];
        for (int index = 0; index < pendingTrackRestores.Count; index++)
        {
            if (pendingTrackRestores[index].Track == track)
            {
                pendingTrackRestores[index] = new PendingTrackRestore(track, snapshot, resetPhysics || pendingTrackRestores[index].ResetPhysics);
                return;
            }
        }
        pendingTrackRestores.Add(new PendingTrackRestore(track, snapshot, resetPhysics));
    }

    void CancelPendingRestore(int track)
    {
        if (pendingTrackRestores == null || pendingTrackRestores.Count == 0) return;

        for (int index = pendingTrackRestores.Count - 1; index >= 0; index--)
        {
            if (pendingTrackRestores[index].Track == track)
            {
                pendingTrackRestores.RemoveAt(index);
            }
        }
    }

    bool FlushPendingTrackRestores()
    {
        if (pendingTrackRestores == null || pendingTrackRestores.Count == 0) return false;

        List<PendingTrackRestore> batch = pendingTrackRestores;
        pendingTrackRestores = null;
        bool anyRestored = false;
        for (int index = 0; index < batch.Count; index++)
        {
            if (disposed) break;

            PendingTrackRestore item = batch[index];
            if (ExecuteRestoreTrackImmediate(item.Track, item.Entries, item.ResetPhysics))
            {
                anyRestored = true;
            }
        }
        return anyRestored;
    }

    // 仅同步已采样轨道的事件游标以防重复触发旧事件，不再调用 state.Update(0f) 误推进暂停态排队动画。
    void SyncAppliedTrackCursors()
    {
        ExposedList<SpineTrackEntry> tracks = state.Tracks;
        for (int index = 0; index < tracks.Count; index++)
        {
            for (SpineTrackEntry entry = tracks.Items[index]; entry != null; entry = entry.MixingFrom)
            {
                if (entry.AnimationLast >= 0f)
                {
                    entry.AnimationLast = entry.AnimationTime;
                }
            }
        }
    }

    SavedTrackEntry ReadEntry(SpineTrackEntry entry, TrackPart part)
    {
        return new SavedTrackEntry
        {
            part = part,
            animation = AnimationName(entry),
            loop = entry.Loop,
            trackTime = entry.TrackTime,
            delay = entry.Delay,
            mixDuration = entry.MixDuration,
            mixTime = entry.MixTime,
            timeScale = entry.TimeScale,
            alpha = entry.Alpha
        };
    }

    string AnimationName(SpineTrackEntry entry)
    {
        if (entry == null) return null;
        string name = entry.Animation.Name;
        if (name == "<empty>" && !ReferenceEquals(skeleton.Data.FindAnimation(name), entry.Animation))
        {
            return null;
        }
        return name;
    }

    static bool IsValidEntry(SavedTrackEntry entry)
    {
        if (entry == null ||
            !float.IsFinite(entry.trackTime) || entry.trackTime < 0f || !float.IsFinite(entry.delay) ||
            !float.IsFinite(entry.mixDuration) || entry.mixDuration < 0f || !float.IsFinite(entry.mixTime) || entry.mixTime < 0f ||
            !float.IsFinite(entry.timeScale) || entry.timeScale < 0f ||
            !float.IsFinite(entry.alpha) || entry.alpha < 0f || entry.alpha > 1f)
        {
            return false;
        }
        return entry.animation == null || entry.animation.Length > 0;
    }

    bool HasRestorableTrack(List<SavedTrackEntry> entries)
    {
        if (entries.Count == 0) return true;

        bool hasCurrent = false;
        for (int i = 0; i < entries.Count; i++)
        {
            SavedTrackEntry entry = entries[i];
            if (entry == null) continue;

            switch (entry.part)
            {
                case TrackPart.Current when !hasCurrent:
                    if (!IsValidEntry(entry)) return false;
                    if (entry.animation != null && skeleton.Data.FindAnimation(entry.animation) == null) return false;
                    hasCurrent = true;
                    break;
                case TrackPart.MixingFrom when !hasCurrent:
                case TrackPart.Queued when hasCurrent:
                    break;
                default:
                    return false;
            }
        }
        return hasCurrent;
    }

    void Notify_AnimationCompleted(SpineTrackEntry entry)
    {
        if (restoringTrack || disposed) return;

        int trackIndex = entry.TrackIndex;
        string animationName = AnimationName(entry);
        nativeEventDispatchDepth++;
        try
        {
            SafeEventDispatch.Invoke(completedHandlers, nameof(SkeletonRuntime), trackIndex, animationName, this, static self => !self.disposed);
        }
        finally
        {
            nativeEventDispatchDepth--;
        }
    }

    void Notify_AnimationEvent(SpineTrackEntry entry, Event animationEvent)
    {
        if (restoringTrack || disposed) return;

        // 在进入首个用户回调前先完整快照事件载荷与带载荷订阅者，避免名字事件回调中切换活动面导致同帧带载荷事件漏发。
        int trackIndex = entry.TrackIndex;
        string eventName = animationEvent.Data.Name;
        SkeletonEventData data = new(trackIndex, eventName, animationEvent.Int, animationEvent.Float, animationEvent.String);
        Action<int, string> nameHandlers = eventHandlers;
        Action<SkeletonEventData> dataHandlers = eventDataHandlers;
        nativeEventDispatchDepth++;
        try
        {
            SafeEventDispatch.Invoke(nameHandlers, nameof(SkeletonRuntime), trackIndex, eventName, this, static self => !self.disposed);
            if (!disposed)
            {
                SafeEventDispatch.Invoke(dataHandlers, nameof(SkeletonRuntime), in data, this, static self => !self.disposed);
            }
        }
        finally
        {
            nativeEventDispatchDepth--;
        }
    }
}
