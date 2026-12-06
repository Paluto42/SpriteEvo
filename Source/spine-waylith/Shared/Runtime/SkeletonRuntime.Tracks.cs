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
    bool restoringTrack;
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
            if (delay <= 0f && previous != null)
            {
                float duration = previous.AnimationEnd - previous.AnimationStart;
                if (duration != 0f)
                {
                    float baseDelay = previous.Loop
                        ? delay + (duration * (1 + (int)(previous.TrackTime / duration)))
                        : delay + Math.Max(duration, previous.TrackTime);
                    // 对齐 Spine 3.8 原生 AddAnimation：不clamp到 0，保留Neg值供 Update 计算起始进度。
                    entry.Delay = baseDelay - mixDuration.Value;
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
        restoringTrack = true;
        try
        {
            state.ClearTrack(track);
            for (int i = 0; i < entries.Count; i++)
            {
                SavedTrackEntry saved = entries[i];
                if (!IsValidEntry(saved)) continue;
                // 仅在存在真实动画定义或显式空动画时恢复；缺失的混合/排队条目按项跳过，避免单条改名连坐整轨。
                Animation animation = null;
                if (saved.animation != null)
                {
                    animation = skeleton.Data.FindAnimation(saved.animation);
                    if (animation == null) continue;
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
                if (saved.part != TrackPart.Queued)
                {
                    entry.AnimationLast = entry.AnimationTime;
                    // 已播过的淡出条目必须先应用一次；否则原生 SetAnimation 会把它当作未播放条目直接丢弃。
                    state.Apply(skeleton);
                }
            }
            // 同步内部 animationLast 与轨道时钟，并在 Spine 4.2 恢复轨道时重置物理约束速度以避免首帧突跳。
            state.Update(0f);
            state.Apply(skeleton);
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

        SafeEventDispatch.Invoke(completedHandlers, nameof(SkeletonRuntime), entry.TrackIndex, AnimationName(entry));
    }

    void Notify_AnimationEvent(SpineTrackEntry entry, Event animationEvent)
    {
        if (restoringTrack || disposed) return;

        int trackIndex = entry.TrackIndex;
        string eventName = animationEvent.Data.Name;
        SafeEventDispatch.Invoke(eventHandlers, nameof(SkeletonRuntime), trackIndex, eventName);
        SkeletonEventData data = new(trackIndex, eventName, animationEvent.Int, animationEvent.Float, animationEvent.String);
        SafeEventDispatch.Invoke(eventDataHandlers, nameof(SkeletonRuntime), in data);
    }
}
