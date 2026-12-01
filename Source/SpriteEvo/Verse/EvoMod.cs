using SpriteEvo.Assets;
using SpriteEvo.Threading;
using System;
using System.Threading;
using UnityEngine;
using Verse;

namespace SpriteEvo
{
    public class EvoSettings : ModSettings
    {
        int mainThreadApplyQueued;

        public int maxIdleAssets = AssetPool.DefaultMaxIdleAssets;

        public bool autoPreload = true;

        public bool showInspectorButton;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref maxIdleAssets, "maxIdleAssets", AssetPool.DefaultMaxIdleAssets, false);
            Scribe_Values.Look(ref autoPreload, "autoPreload", true, false);
            Scribe_Values.Look(ref showInspectorButton, "showInspectorButton", false, false);
            if (Scribe.mode is LoadSaveMode.LoadingVars or LoadSaveMode.PostLoadInit)
            {
                Apply();
            }
        }

        internal void Apply()
        {
            maxIdleAssets = Math.Clamp(maxIdleAssets, 0, AssetPool.MaxConfigurableIdleAssets);
            if (UnityData.IsInMainThread)
            {
                EvoRuntime.Assets.SetMaxIdleAssets(maxIdleAssets);
                return;
            }

            // Mod 构造与设置读档运行在 LongEvent 加载线程，资产池上限修改需切回主线程执行。
            if (Interlocked.CompareExchange(ref mainThreadApplyQueued, 1, 0) == 0)
            {
                LongEventHandler.ExecuteWhenFinished(ApplyPendingOnMainThread);
            }
        }

        void ApplyPendingOnMainThread()
        {
            Interlocked.Exchange(ref mainThreadApplyQueued, 0);
            Apply();
        }
    }

    public class EvoMod : Mod
    {
        static bool taskErrorHooked;

        public static EvoSettings Settings { get; private set; }

        internal static bool AutoPreloadEnabled => Settings == null || Settings.autoPreload;

        internal static bool ShowInspectorButton => Settings != null && Settings.showInspectorButton;

        public EvoMod(ModContentPack content) : base(content)
        {
            if (!taskErrorHooked)
            {
                taskErrorHooked = true;
                EvoTask.ErrorHandler += LogTaskError;
            }

            Settings = GetSettings<EvoSettings>();
            Settings.Apply();
        }

        public override string SettingsCategory()
        {
            return "SpriteEvo";
        }

        public override void DoSettingsWindowContents(Rect inRect)
        {
            Listing_Standard listing = new();
            listing.Begin(inRect);

            listing.Label("SpriteEvo_MaxIdleAssetsLabel".Translate(Settings.maxIdleAssets));
            int nextMaxIdle = Mathf.RoundToInt(listing.Slider(Settings.maxIdleAssets, 0f, AssetPool.MaxConfigurableIdleAssets));
            if (nextMaxIdle != Settings.maxIdleAssets)
            {
                Settings.maxIdleAssets = nextMaxIdle;
                Settings.Apply();
            }

            listing.Gap();
            listing.CheckboxLabeled(
                "SpriteEvo_AutoPreloadLabel".Translate(),
                ref Settings.autoPreload,
                "SpriteEvo_AutoPreloadTooltip".Translate());

            listing.Gap();
            listing.CheckboxLabeled(
                "SpriteEvo_ShowInspectorButtonLabel".Translate(),
                ref Settings.showInspectorButton,
                "SpriteEvo_ShowInspectorButtonTooltip".Translate());

            listing.End();
        }

        public override void WriteSettings()
        {
            Settings.Apply();
            base.WriteSettings();
        }

        static void LogTaskError(Exception exception)
        {
            int key = HashCode.Combine("SpriteEvo.EvoTask", exception.GetType(), exception.Message);
            Log.ErrorOnce($"[SpriteEvo] Unhandled exception in EvoTask: {exception}", key);
        }
    }
}
