using System.Collections.Generic;

namespace SpriteEvo.Runtime
{
    public enum TrackPart
    {
        MixingFrom,
        Current,
        Queued
    }

    // 读写存档或迁移轨道时才创建，普通动画帧不产生这些对象；RimWorld Scribe 实现位于 Verse/Serialization/TrackState.Scribe.cs。
    public partial class TrackState
    {
        public int track;
        public List<TrackEntry> entries = [];

        internal static List<TrackEntry> KeepPersistableEntries(List<TrackEntry> source)
        {
            if (source == null || source.Count == 0) return null;

            List<TrackEntry> kept = null;
            for (int index = 0; index < source.Count; index++)
            {
                TrackEntry entry = source[index];
                if (entry == null || entry.part == TrackPart.MixingFrom) continue;

                kept ??= [];
                kept.Add(entry.CloneForSave());
            }

            return kept;
        }
    }

    public partial class TrackEntry
    {
        public TrackPart part;
        public string animation;
        public bool loop;
        public float trackTime;
        public float delay;
        public float mixDuration;
        public float mixTime;
        public float timeScale = 1f;
        public float alpha = 1f;

        internal TrackEntry Clone()
        {
            return new TrackEntry
            {
                part = part,
                animation = animation,
                loop = loop,
                trackTime = trackTime,
                delay = delay,
                mixDuration = mixDuration,
                mixTime = mixTime,
                timeScale = timeScale,
                alpha = alpha
            };
        }

        internal TrackEntry CloneForSave()
        {
            if (part != TrackPart.Current) return Clone();

            // 读档跨黑屏硬切，不保存旧混合过程，避免残留 MixDuration / MixTime 影响恢复。
            return new TrackEntry
            {
                part = TrackPart.Current,
                animation = animation,
                loop = loop,
                trackTime = trackTime,
                delay = delay,
                mixDuration = 0f,
                mixTime = 0f,
                timeScale = timeScale,
                alpha = alpha
            };
        }
    }
}
