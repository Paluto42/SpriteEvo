using RimWorld;
using Verse;

namespace SpriteEvo.UI
{
    public class MainButtonWorker_SkeletonInspector : MainButtonWorker
    {
        public override bool Visible => base.Visible && (Prefs.DevMode || EvoMod.ShowInspectorButton);

        public override void Activate()
        {
            Window_SkeletonInspector.Toggle();
        }
    }
}
