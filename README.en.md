<p>
  <img alt="SpriteEvo" src="Docs/Assets/SpriteEvo_Logo_Dark.svg#gh-dark-mode-only" width="340">
  <img alt="SpriteEvo" src="Docs/Assets/SpriteEvo_Logo_Light.svg#gh-light-mode-only" width="340">
</p>

[简体中文](README.md) | [English](README.en.md)

[![RimWorld 1.7](https://img.shields.io/badge/RimWorld-1.7-brightgreen)](https://rimworldgame.com/) [![.NET 10](https://img.shields.io/badge/.NET-10.0-purple)](https://dotnet.microsoft.com/) [![Spine 3.8 / 4.2](https://img.shields.io/badge/Spine-3.8%20%7C%204.2-orange)](https://esotericsoftware.com/) [![Harmony 3.0](https://img.shields.io/badge/Harmony-3.0-red)](https://github.com/pardeike/Harmony)

SpriteEvo is a Spine 2D skeletal animation runtime solution for RimWorld players and modders. It loads standard Spine exported assets directly for pawns, map objects, effects, and UI.

This project is built for RimWorld mod authors who need:
- Heavy Spine asset usage and side-by-side management across multiple Spine versions
- Clean Spine rendering in IMGUI panels or 3D map space
- Direct replacement of static RimWorld pawn textures, frame-by-frame expressions, and visual effects with Spine models
- Outlines, hit-flash effects, anti-overlap fading, or custom shaders on Spine models
- Async scripts for complex animation state machines and sequences instead of writing verbose tick-stepping boilerplate
- Live in-game model previewing, multi-track animation testing, and real-time offset tuning
- Dynamic equipment/skin swapping, slot attachment replacement, tinting, or cross-mod visual extensions
- Cross-asset borrowing of region and weighted mesh attachments (`Attachment`)

## Features

- Loads exported Spine skeleton data and texture atlases directly and renders natively through the Waylith backend.
- Bundles both Spine 3.8 and 4.2 runtimes behind unified C# APIs, XML Defs, and save serialization, allowing both versions to be mixed freely (supports `3.8.x` and `4.2.x` exports only; `4.0` and `4.1` are not supported).
- Supports four attachment targets: pawns (`CompSkeletonPawn`), non-Pawn direct-drawn map objects (`CompSkeletonDirect`), map effects (`Mote_Skeleton` / `SubEffecter_Skeleton`), and UI views (`SkeletonGraphic`, with direct RimWorld IMGUI rendering and `SubmitGeometry<T>` mesh output for external UI frameworks).
- Currently supports three multi-facing setups (slot/bone filtering, direction-prefixed animation switching, and per-facing separate models) plus single-Def multi-model variants (`variants`).
- Supports layered skin stacking, apparel-driven skin switching, slot tinting, cross-asset attachment borrowing, partial replacement with matching vanilla render-node hiding (`PawnRenderProperties` inherits `PawnRenderNodeProperties`, so `<pawnRender>` natively supports fields like `visibleFacing` and `subworkerClasses`), and opt-in state save/load restoration (disabled by default so animation state machines rebuild cleanly on load).
- Includes main-thread `EvoTask` async tasks (with 1:1 game-tick waits synchronized with pause and speed plus real-time frame waits) as a coroutine replacement, along with attachable/injectable `SkeletonBehavior` scripts (`OnTick` / `ctx.NextTick` / `ctx.Delay` follow host visual stepping; override `OnGameTick` on demand for strict 1:1 game-tick execution with zero overhead when not overridden).
- Includes an in-game Skeleton Inspector to follow selected map entities or browse all loaded model Defs, test track animations, inspect bone and slot hierarchies, switch skins and attachments, tune render settings via `Live Def Edit` (synchronizing all active instances of the same Def with XML export), and monitor per-stage render timings.
- Optimized asset management with background-thread skeleton parsing and atlas decoding, on-demand main-thread GPU upload, configurable idle cache limits, and automatic release of unmanaged rendering resources on scene changes.

## Notes

> This project is a RimWorld 1.7 rewrite succeeding the earlier [SpriteEvo - WIP] (1.5 / 1.6) and is not backward-compatible.
### Why Dual Runtimes (Spine 3.8 and 4.2)

SpriteEvo bundles both the Spine 3.8 and 4.2 runtimes natively rather than converting 3.8 assets up to 4.2:

- **Structural differences in core evaluation**: Compared with Spine 3.8, Spine 4.x reworked core math and solvers, including bone transform inheritance (especially negative scale, non-uniform scale, and shear decomposition), Bezier curve timeline interpolation, constraint solving, and Spine 4.2 physics constraints.
- **Format conversion does not reproduce identical motion**: Converting exported `.skel` / `.json` files without re-authoring in the original Spine project often leads to easing drift, distorted transforms, or broken transitions. Running existing 3.8 assets on the native 3.8 runtime preserves their authored motion faithfully.
- **Unified upper layer**: Both runtimes sit behind the adapter layer while C# APIs, XML Defs, and save data remain version-agnostic. Declare `runtimeVersion` on `SpineAssetDef` to match the asset's export version (defaults to `Spine42`; set `Spine38` for 3.8 assets) to mix both versions cleanly.

### Known Compatibility Issues Migrating from Unity to Waylith

- After moving from Unity to Waylith in RimWorld 1.7, Unity's UGUI (`Canvas`, `EventSystem`, `IPointerClickHandler`) and auxiliary-camera `RenderTexture` rendering are no longer built in, and Waylith's input layer does not yet support controllers or similar peripherals.
- SpriteEvo's `SkeletonGraphic` draws Spine meshes directly in Waylith IMGUI without the overhead of capturing a `RenderTexture`.
- If you are migrating a Unity UGUI screen that relies on `Canvas` and `IPointerClickHandler`, pair SpriteEvo with a compatibility layer such as RimUnity via `SubmitGeometry<T>`. Native UI input handling still has to wait on Waylith itself—there is no built-in event system yet. In native IMGUI, check `Event.current` on your own `Rect` and call `TriggerAction` or animation playback methods directly.

## Quick Start

### Installation

Install and enable the dependency [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077) (`brrainz.harmony`), then install and enable this mod from the Steam Workshop or [Releases](https://github.com/Paluto42/SpriteEvo/releases), loaded after `Harmony` and `RimWorld`.

In-game, open `Options -> Mod Settings -> SpriteEvo` to adjust the idle skeleton asset cache limit (default `8`; `0` releases immediately once unreferenced), toggle background auto-preloading (enabled by default), or enable the Skeleton Inspector bottom-bar button.

### Mod Integration

1. Declare `Paluto22.SpriteEvo` as a dependency and load after it in `About/About.xml`.
2. For C# extensions, reference `SpriteEvo.dll` from `1.7/Assemblies/` in the release package (and optionally `SpriteEvo.Experimental.dll` for experimental helpers; do not redistribute them inside your mod), together with the game's `Assembly-CSharp.dll` and `UnityStubs.dll` (plus `Waylith.dll` if calling `SkeletonDraw` or low-level rendering APIs).
3. Declare assets and presets in XML using full type names (`<SpriteEvo.SpineAssetDef>`, `<SpriteEvo.SpineSkeletonDef>`, `<SpriteEvo.SpineEffectDef>`), and attach `SpriteEvo.CompProperties_SkeletonPawn` or `CompProperties_SkeletonDirect` in the target `ThingDef`'s `<comps>`. See [Main/Examples](Main/Examples/) for XML templates or [Usage Guide Section 6](Docs/Usage.md#6-快速接入示例) *(Chinese)*.
4. Use `SkeletonUtil` for one-shot playback, appearance changes, effects, or sending action triggers from external code. For continuous animation state machines and timed async flows, subclass `SkeletonBehavior` and attach it under `<behaviors>` on your Def (or inject globally via `RegisterGlobalBehavior`); see [Usage Guide Section 6.2](Docs/Usage.md#62-c-控制与-skeletonbehavior) *(Chinese)* and [FacialExpressionExample.cs](Main/Examples/FacialAnimation/FacialExpressionExample.cs) for complete multi-track state machine and expression examples:

```csharp
using SpriteEvo;

pawn.PlaySkeletonAnimation("Attack", false);
pawn.QueueSkeletonAnimation("Idle", true);
pawn.SetSkeletonOverlaySkin("MyMod:accessory", "cloak");
pawn.TriggerSkeletonAction("shock");

if (pawn.Spawned)
{
    Mote_Skeleton fx = SkeletonUtil.SpawnEffect("MyMod_SlashEffect", pawn.Map, pawn.DrawPos);
}

// Inject a state machine / behavior globally; return null to skip
SkeletonUtil.RegisterGlobalBehavior(static ctx =>
    ctx.Controller.HasAnimation("blink") ? new PawnMoodBlinkBehavior() : null);
```

> **Notes**
> - `SpineAssetDef.runtimeVersion` defaults to `Spine42`; Spine 3.8 assets must set `Spine38` explicitly.
> - `SpineAssetDef` resolves by descending `LoadFolders` priority and replaces the whole asset set (`.skel` / `.json` + `.atlas` + `.png`) atomically from a single folder rather than mixing files across folders.
> - Custom `SkeletonBehavior` instances are created via `MemberwiseClone()`, so mutable runtime collection fields must be initialized in `OnAttach`.

## Documentation

- [Integration Examples (Main/Examples)](Main/Examples/) — XML templates for pawns (`PawnExample.xml`), direct-drawn Things (`DirectExample.xml`), and effects (`EffectExample.xml`), plus a C# facial expression example (`FacialAnimation/FacialExpressionExample.cs`)
- [Usage & Integration Guide](Docs/Usage.md) *(Chinese)* — four target types, multi-facing config, multi-track & appearance layering, common APIs, and XML / `SkeletonBehavior` examples
- [Spine Art & Export Guide](Docs/ArtExportGuide.md) *(Chinese)* — coordinates & scaling, multi-facing naming, skin & expression conventions, and export checklist
- [Built-In Facing Rules](Main/1.7/Defs/EvoFacingRules.xml) — `FSB` / `NESW` slot-filtering and animation-prefix presets
- [Built-In Effect Motes](Main/1.7/Defs/EvoEffects.xml) · [Built-In Waylith Shaders](Main/1.7/Defs/EvoShaders.xml)

## License & Feedback

Author: Paluto22 (GitHub: [Paluto42](https://github.com/Paluto42/SpriteEvo)) · [Issues](https://github.com/Paluto42/SpriteEvo/issues)

Original SpriteEvo code is licensed under [CC BY-NC-SA 4.0](LICENSE). Independent RimWorld mods that merely declare `Paluto22.SpriteEvo` as an external dependency are not restricted by the NC/SA terms and may choose their own license or funding model. 
Bundled Spine 3.8 / 4.2 runtimes and their embedded components remain under their own licenses rather than CC BY-NC-SA 4.0; see [Third-Party Notices](Main/3rdParty/NOTICE.md).
