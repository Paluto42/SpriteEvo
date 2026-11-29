using RimWorld;
using Verse;

namespace SpriteEvo.UI
{
    public class MainButtonWorker_SkelInspector : MainButtonWorker
    {
        public override bool Visible => base.Visible && (Prefs.DevMode || EvoMod.ShowInspectorButton);

        public override void Activate()
        {
            Window_SkelInspector.Toggle();
        }
    }
}
