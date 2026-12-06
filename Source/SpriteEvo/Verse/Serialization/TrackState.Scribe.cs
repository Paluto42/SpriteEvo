using Verse;

namespace SpriteEvo.Runtime
{
    public partial class TrackState : IExposable
    {
        public void ExposeData()
        {
            Scribe_Values.Look(ref track, "track", 0, false);
            Scribe_Collections.Look(ref entries, "entries", LookMode.Deep);
            if ((Scribe.mode == LoadSaveMode.LoadingVars || Scribe.mode == LoadSaveMode.PostLoadInit) && entries == null)
            {
                entries = [];
            }
        }
    }

    public partial class TrackEntry : IExposable
    {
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
