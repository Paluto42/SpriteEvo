using System.Collections.Generic;
using Verse;

namespace SpriteEvo.Runtime
{
    public enum TrackPart
    {
        MixingFrom,
        Current,
        Queued
    }

    // 读写 Scribe 时才创建，动画帧中不生成这些记录。
    public class TrackState : IExposable
    {
        public int track;
        public List<TrackEntry> entries = [];

        public void ExposeData()
        {
            Scribe_Values.Look(ref track, "track", 0, false);
            Scribe_Collections.Look(ref entries, "entries", LookMode.Deep);
            if ((Scribe.mode == LoadSaveMode.LoadingVars || Scribe.mode == LoadSaveMode.PostLoadInit) && entries == null)
            {
                entries = [];
            }
        }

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

    public class TrackEntry : IExposable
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

        public void ExposeData()
        {
            Scribe_Values.Look(ref part, "part", TrackPart.Current, false);
            Scribe_Values.Look(ref animation, "animation", null, false);
            Scribe_Values.Look(ref loop, "loop", false, false);
            Scribe_Values.Look(ref trackTime, "trackTime", 0f, false);
            Scribe_Values.Look(ref delay, "delay", 0f, false);
            Scribe_Values.Look(ref mixDuration, "mixDuration", 0f, false);
            Scribe_Values.Look(ref mixTime, "mixTime", 0f, false);
            Scribe_Values.Look(ref timeScale, "timeScale", 1f, false);
            Scribe_Values.Look(ref alpha, "alpha", 1f, false);
        }
    }
}
