# SpriteEvo Shaders

Waylith GLSL shader mapping (`Main/1.7/Defs/EvoShaders.xml`).
PMA is the default (no suffix); Straight Alpha variants use the `Straight` suffix.

## 1. Map Base Blend Modes

- **Spine/Skeleton (PMA)** -> `Transparent.vert.glsl` + `Transparent.frag.glsl`
  - Blend: `One / OneMinusSrcAlpha` | Def: `SpriteEvo_Skeleton` | C#: `SkeletonShaders.Normal`
- **Spine/Skeleton (_STRAIGHT_ALPHA_INPUT)** -> `Transparent.vert.glsl` + `Transparent.frag.glsl`
  - Blend: `Alpha` | Def: `SpriteEvo_SkeletonStraight` | C#: `SkeletonShaders.NormalStraight`
- **Spine/Blend Modes/Skeleton PMA Additive** -> `Transparent.vert.glsl` + `Transparent.frag.glsl`
  - Blend: `One / One` | Def: `SpriteEvo_SkeletonAdditive` | C#: `SkeletonShaders.Additive`
- **Spine/Blend Modes/Skeleton Additive (Straight)** -> `Transparent.vert.glsl` + `Transparent.frag.glsl`
  - Blend: `Additive` | Def: `SpriteEvo_SkeletonAdditiveStraight` | C#: `SkeletonShaders.AdditiveStraight`
- **Spine/Blend Modes/Skeleton PMA Multiply** -> `Transparent.vert.glsl` + `Transparent.frag.glsl`
  - Blend: `DstColor / OneMinusSrcAlpha` | Def: `SpriteEvo_SkeletonMultiply` | C#: `SkeletonShaders.Multiply`
- **Spine/Blend Modes/Skeleton Multiply (Straight)** -> `Transparent.vert.glsl` + `SpriteEvo/SkeletonPremultiply.frag.glsl`
  - Blend: `DstColor / OneMinusSrcAlpha` | Def: `SpriteEvo_SkeletonMultiplyStraight` | C#: `SkeletonShaders.MultiplyStraight`
- **Spine/Blend Modes/Skeleton PMA Screen** -> `Transparent.vert.glsl` + `Transparent.frag.glsl`
  - Blend: `One / OneMinusSrcColor` | Def: `SpriteEvo_SkeletonScreen` | C#: `SkeletonShaders.Screen`
- **Spine/Blend Modes/Skeleton Screen (Straight)** -> `Transparent.vert.glsl` + `SpriteEvo/SkeletonPremultiply.frag.glsl`
  - Blend: `One / OneMinusSrcColor` | Def: `SpriteEvo_SkeletonScreenStraight` | C#: `SkeletonShaders.ScreenStraight`

## 2. Map Fill & Outline

- **Spine/Skeleton Fill (PMA)** -> `Transparent.vert.glsl` + `SpriteEvo/SkeletonFill.frag.glsl`
  - Blend: `One / OneMinusSrcAlpha` | Def: `SpriteEvo_SkeletonFill` | C#: `SkeletonShaders.Fill`
- **Spine/Skeleton Fill (_STRAIGHT_ALPHA_INPUT)** -> `Transparent.vert.glsl` + `SpriteEvo/SkeletonFillStraight.frag.glsl`
  - Blend: `Alpha` | Def: `SpriteEvo_SkeletonFillStraight` | C#: `SkeletonShaders.FillStraight`
- **Spine/Outline/Skeleton** -> `Transparent.vert.glsl` + `SpriteEvo/SkeletonOutline.frag.glsl`
  - Blend: `Alpha` | Def: `SpriteEvo_SkeletonOutline` | C#: `SkeletonShaders.Outline`
- **Spine/Outline/Only** -> `Transparent.vert.glsl` + `SpriteEvo/SkeletonOutlineOnly.frag.glsl`
  - Blend: `Alpha` | Def: `SpriteEvo_SkeletonOutlineOnly` | C#: `SkeletonShaders.OutlineOnly`

## 3. Map Tint Black

Dark color is passed per-vertex via `TexCoord1`.

- **Spine/Skeleton Tint Black (PMA)** -> `SpriteEvo/SkeletonTintBlack.vert.glsl` + `SpriteEvo/SkeletonTintBlack.frag.glsl`
  - Blend: `One / OneMinusSrcAlpha` | Def: `SpriteEvo_SkeletonTintBlack` | C#: `SkeletonShaders.TintBlack`
- **Spine/Skeleton Tint Black (Straight)** -> `SpriteEvo/SkeletonTintBlack.vert.glsl` + `SpriteEvo/SkeletonTintBlackStraight.frag.glsl`
  - Blend: `Alpha` | Def: `SpriteEvo_SkeletonTintBlackStraight` | C#: `SkeletonShaders.TintBlackStraight`
- **Spine/Skeleton Tint Black (PMA + Additive)** -> `SpriteEvo/SkeletonTintBlack.vert.glsl` + `SpriteEvo/SkeletonTintBlack.frag.glsl`
  - Blend: `One / One` | Def: `SpriteEvo_SkeletonTintBlackAdditive` | C#: `SkeletonShaders.TintBlackAdditive`
- **Spine/Skeleton Tint Black (Straight + Additive)** -> `SpriteEvo/SkeletonTintBlack.vert.glsl` + `SpriteEvo/SkeletonTintBlackStraight.frag.glsl`
  - Blend: `Additive` | Def: `SpriteEvo_SkeletonTintBlackAdditiveStraight` | C#: `SkeletonShaders.TintBlackAdditiveStraight`
- **Spine/Skeleton Tint Black (PMA + Multiply)** -> `SpriteEvo/SkeletonTintBlack.vert.glsl` + `SpriteEvo/SkeletonTintBlack.frag.glsl`
  - Blend: `DstColor / OneMinusSrcAlpha` | Def: `SpriteEvo_SkeletonTintBlackMultiply` | C#: `SkeletonShaders.TintBlackMultiply`
- **Spine/Skeleton Tint Black (Straight + Multiply)** -> `SpriteEvo/SkeletonTintBlack.vert.glsl` + `SpriteEvo/SkeletonTintBlackStraightPremultiply.frag.glsl`
  - Blend: `DstColor / OneMinusSrcAlpha` | Def: `SpriteEvo_SkeletonTintBlackMultiplyStraight` | C#: `SkeletonShaders.TintBlackMultiplyStraight`
- **Spine/Skeleton Tint Black (PMA + Screen)** -> `SpriteEvo/SkeletonTintBlack.vert.glsl` + `SpriteEvo/SkeletonTintBlack.frag.glsl`
  - Blend: `One / OneMinusSrcColor` | Def: `SpriteEvo_SkeletonTintBlackScreen` | C#: `SkeletonShaders.TintBlackScreen`
- **Spine/Skeleton Tint Black (Straight + Screen)** -> `SpriteEvo/SkeletonTintBlack.vert.glsl` + `SpriteEvo/SkeletonTintBlackStraightPremultiply.frag.glsl`
  - Blend: `One / OneMinusSrcColor` | Def: `SpriteEvo_SkeletonTintBlackScreenStraight` | C#: `SkeletonShaders.TintBlackScreenStraight`

## 4. Depth Mask & Front-to-Back Depth Cutout

Waylith / RimWorld extension.

- **DepthWrite Only (Depth Mask)** -> `Transparent.vert.glsl` + `SpriteEvo/SkeletonDepthMask.frag.glsl`
  - State: `colorWrite=false, depthWrite=true` | Def: `SpriteEvo_SkeletonDepthMask` | C#: `SkeletonShaders.DepthMask`
- **DepthCutout Normal (PMA)** -> `Transparent.vert.glsl` + `SpriteEvo/SkeletonDepthCutout.frag.glsl`
  - State: `One / OneMinusSrcAlpha, depthWrite=true` | Def: `SpriteEvo_SkeletonDepthCutout` | C#: `SkeletonShaders.DepthCutout`
- **DepthCutout Normal (Straight)** -> `Transparent.vert.glsl` + `SpriteEvo/SkeletonDepthCutout.frag.glsl`
  - State: `Alpha, depthWrite=true` | Def: `SpriteEvo_SkeletonDepthCutoutStraight` | C#: `SkeletonShaders.DepthCutoutStraight`
- **DepthCutout Additive (PMA)** -> `Transparent.vert.glsl` + `SpriteEvo/SkeletonDepthCutout.frag.glsl`
  - State: `One / One, depthWrite=false` | Def: `SpriteEvo_SkeletonDepthCutoutAdditive` | C#: `SkeletonShaders.DepthCutoutAdditive`
- **DepthCutout Additive (Straight)** -> `Transparent.vert.glsl` + `SpriteEvo/SkeletonDepthCutout.frag.glsl`
  - State: `Additive, depthWrite=false` | Def: `SpriteEvo_SkeletonDepthCutoutAdditiveStraight` | C#: `SkeletonShaders.DepthCutoutAdditiveStraight`
- **DepthCutout Multiply (PMA)** -> `Transparent.vert.glsl` + `SpriteEvo/SkeletonDepthCutout.frag.glsl`
  - State: `DstColor / OneMinusSrcAlpha, depthWrite=false` | Def: `SpriteEvo_SkeletonDepthCutoutMultiply` | C#: `SkeletonShaders.DepthCutoutMultiply`
- **DepthCutout Multiply (Straight)** -> `Transparent.vert.glsl` + `SpriteEvo/SkeletonDepthCutoutPremultiply.frag.glsl`
  - State: `DstColor / OneMinusSrcAlpha, depthWrite=false` | Def: `SpriteEvo_SkeletonDepthCutoutMultiplyStraight` | C#: `SkeletonShaders.DepthCutoutMultiplyStraight`
- **DepthCutout Screen (PMA)** -> `Transparent.vert.glsl` + `SpriteEvo/SkeletonDepthCutout.frag.glsl`
  - State: `One / OneMinusSrcColor, depthWrite=false` | Def: `SpriteEvo_SkeletonDepthCutoutScreen` | C#: `SkeletonShaders.DepthCutoutScreen`
- **DepthCutout Screen (Straight)** -> `Transparent.vert.glsl` + `SpriteEvo/SkeletonDepthCutoutPremultiply.frag.glsl`
  - State: `One / OneMinusSrcColor, depthWrite=false` | Def: `SpriteEvo_SkeletonDepthCutoutScreenStraight` | C#: `SkeletonShaders.DepthCutoutScreenStraight`

## 5. Native UI / IMGUI (SkeletonGraphic)

Loaded directly by `WaylithGraphicBridge`.

- **Spine/SkeletonGraphic (+ TintBlack / Grayscale)** -> `SpriteEvo/SkeletonGraphic.vert.glsl` + `SpriteEvo/SkeletonGraphic.frag.glsl`
- **Spine/SkeletonGraphic (Straight Multiply / Screen)** -> `SpriteEvo/SkeletonGraphic.vert.glsl` + `SpriteEvo/SkeletonGraphicPremultiply.frag.glsl`
