<p>
  <img alt="SpriteEvo" src="Docs/Assets/SpriteEvo_Logo_Dark.svg#gh-dark-mode-only" width="340">
  <img alt="SpriteEvo" src="Docs/Assets/SpriteEvo_Logo_Light.svg#gh-light-mode-only" width="340">
</p>

[简体中文](README.md) | [English](README.en.md)

[![RimWorld 1.7](https://img.shields.io/badge/RimWorld-1.7-brightgreen)](https://rimworldgame.com/) [![.NET 10](https://img.shields.io/badge/.NET-10.0-purple)](https://dotnet.microsoft.com/) [![Spine 3.8 / 4.2](https://img.shields.io/badge/Spine-3.8%20%7C%204.2-orange)](https://esotericsoftware.com/) [![Harmony 3.0](https://img.shields.io/badge/Harmony-3.0-red)](https://github.com/pardeike/Harmony)

SpriteEvo (动画革命) 是面向 RimWorld 玩家与模组作者的 Spine 2D 骨骼动画运行时解决方案，可直接加载 Spine 导出资产并用于角色、地图对象、特效与 UI 界面。
本项目适合在 RimWorld 中有以下开发需求的作者：
- 有重度 Spine 资产使用需求、多版本 Spine 资产共存管理需求
- 需要在 IMGUI界面 或 3D空间 中绘制、显示美观的 Spine 模型
- 想要直接使用 Spine 模型代替 静态角色贴图 和 帧动画表现、视觉特效等演出
- 需要给 Spine 模型添加描边、受击效果、防叠色淡出或其他自定义Shader效果
- 想用异步脚本写复杂动画状态机与时序流程，而不是手写繁冗的 Tick 步进方法
- 需要在游戏里直接预览模型、试播多轨动画、实时调整偏移
- 有骨骼动态换装、更换槽位附件、染色或跨 Mod 扩展外观需求
- 有跨资产借用贴图与蒙皮网格附件（Attachment）需求

## 特性

- 直接读取 Spine 导出的骨骼数据与纹理图集，通过 Waylith 后端原生渲染。
- 同时内置 Spine 3.8 与 4.2 两套运行时，有统一的 C# 接口、XML Def 与存档格式，可混用两个版本的资产（仅支持 `3.8.x` 与 `4.2.x` 导出格式，暂不支持 `4.0` / `4.1`）。
- 支持四类挂靠对象：角色（CompSkeletonPawn）、非角色地图对象直接绘制（CompSkeletonDirect）、地图特效（Mote_Skeleton / SubEffecter_Skeleton）和 UI 视图（SkeletonGraphic，可直接画在 RimWorld IMGUI 里，也可通过 `SubmitGeometry<T>` 输出网格给外部 UI 框架）。
- 目前已支持三种多朝向方案（槽位/骨骼过滤、基于方向前缀约定的动画切换、以朝向区分的多个独立模型）与单 Def 多模型变体（variants）。
- 同时支持多层皮肤叠加、穿装备联动换肤、槽位染色、跨资产借用附件、局部替换并隐藏对应原版渲染节点（`PawnRenderProperties` 直接继承原版 `PawnRenderNodeProperties`，`<pawnRender>` 原生支持 `visibleFacing`、`subworkerClasses` 等节点字段），以及可选的状态存档恢复（默认关闭，交由动画状态机重建）。
- 内置主线程异步任务 `EvoTask`（游戏时间线严格按 1:1 逻辑 Tick 同步暂停与倍速，另提供现实时间线）用于取代协程，以及可自由挂载与全局注入的 `SkeletonBehavior` 脚本（`OnTick` / `ctx.NextTick` / `ctx.Delay` 跟随宿主视觉步进；需要严格 1:1 逐游戏 Tick 时按需覆写 `OnGameTick`，未覆写零额外开销）。
- 自带游戏内骨骼检视器，可跟随选中实体或浏览全部模型 Def，实时试播轨道动画、查看骨骼与槽位层级、切换皮肤附件、`Live Def Edit` 热调渲染参数（同步刷新同 Def 全部活跃实例并支持导出 XML），并查看各阶段的渲染耗时。
- 对资产使用与管理做了优化，在后台线程解析骨骼并解码图集，在主线程中按需上传到显存；支持配置闲置缓存上限、切换场景时自动释放相关非托管资源。

## 说明
> 本项目为早期 [SpriteEvo - WIP]（1.5 / 1.6）的 1.7 重构版本，无法向下兼容。

### 为什么是双运行时设计（Spine 3.8 与 4.2）

SpriteEvo 同时内置 Spine 3.8 与 4.2 两套原生运行时，而不是通过转换工具将 3.8 资产统一升级到 4.2：

- **底层求解算法存在结构性差异**：相比 Spine 3.8，Spine 4.x 在骨骼变换矩阵与继承模式（尤其是负缩放、非均匀缩放与斜切分解）、贝塞尔曲线时间轴插值、约束求解以及 4.2 物理系统上均有底层算法变更。
- **简单的资产转换无法得到等价表现**：脱离原始 Spine 工程仅对 `.skel` / `.json` 做格式转换，容易导致缓动曲线偏移、形变异常或混合过渡走样；对大量存量 3.8 美术资产而言，使用原版 3.8 运行时直接驱动才能保持一致的动态效果。
- **上层接口完全统一**：两套运行库仅隔离在后端适配层之后，游戏逻辑、XML Def 与存档格式保持版本无关；只需在 `SpineAssetDef` 中按实际导出版本声明 `runtimeVersion`（默认 `Spine42`，3.8 资产填 `Spine38`），即可混用两个版本的资产。

### 从原生Unity管线迁移到 Waylith 运行时已知的兼容问题

- RimWorld 1.7 换到 Waylith 后，不再自带 Unity 的 UGUI（`Canvas`、`EventSystem`、`IPointerClickHandler`）和副相机 `RenderTexture` 渲染，底层输入目前也没有手柄等外设支持。
- SpriteEvo 的 `SkeletonGraphic` 直接在 Waylith IMGUI 里绘制网格，不需要再消耗性能捕获 `RenderTexture`。
- 从 Unity UGUI系统 迁移过来、离不开 `Canvas` 和 `IPointerClickHandler` 的，现阶段需要配合 RimUnity 这种兼容层 通过 `SubmitGeometry<T>` 接入使用。UI 交互这块只能等 Waylith 后续完善，目前没有事件系统。原生 IMGUI 界面请在对应的 `Rect` 上自己用 `Event.current` 判断点击，再去调 `TriggerAction` 或播动画。

## 快速开始

### 安装

安装并启用前置 Mod [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077)（`brrainz.harmony`），再通过 Steam 创意工坊或 [Releases](https://github.com/Paluto42/SpriteEvo/releases) 获取并启用本模组，加载顺序置于 `Harmony` 与 `RimWorld` 之后。

游戏内可在 `选项 -> 模组设置 -> SpriteEvo` 调节闲置骨骼资产缓存上限（默认 `8`，`0` 为引用归零即释放）、后台自动预热开关（默认开启）与骨骼检视器底部栏入口开关。

### Mod 接入

1. 在 `About/About.xml` 中将 `Paluto22.SpriteEvo` 设为前置依赖并排在其后加载。
2. 编写 C# 扩展时从发行包（Releases 或创意工坊目录）的 `1.7/Assemblies/` 中引用 `SpriteEvo.dll`（如需使用面部表情等试验性辅助组件，可额外引用 `SpriteEvo.Experimental.dll`；勿随下游 Mod 重复分发），并按常规 RimWorld 1.7 Mod 项目引用游戏目录下的 `Assembly-CSharp.dll` 与 `UnityStubs.dll`（调用 `SkeletonDraw` 或底层图形接口时一并引用 `Waylith.dll`）。
3. 在 XML 中使用完整类名声明资源与预设（`<SpriteEvo.SpineAssetDef>`、`<SpriteEvo.SpineSkeletonDef>`、`<SpriteEvo.SpineEffectDef>`），并在目标 `ThingDef` 的 `<comps>` 中挂载 `SpriteEvo.CompProperties_SkeletonPawn` 或 `CompProperties_SkeletonDirect`。可参考 [Main/Examples](Main/Examples/) 里的示例模板或 [使用指南第 6 节](Docs/Usage.md#6-快速接入示例)。
4. 外部逻辑触发一次性动画、外观、特效或向行为发送事件时，直接通过 `SkeletonUtil` 调用；持续的动画状态机与定时异步流程则继承 `SkeletonBehavior` 挂入 Def 的 `<behaviors>`（或用 `RegisterGlobalBehavior` 全局按条件注入），完整多轨状态机与表情示例见 [使用指南第 6.2 节](Docs/Usage.md#62-c-控制与-skeletonbehavior) 与 [FacialExpressionExample.cs](Main/Examples/FacialAnimation/FacialExpressionExample.cs)：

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

// 全局注入状态机 / 行为，不匹配返回 null 跳过
SkeletonUtil.RegisterGlobalBehavior(static ctx =>
    ctx.Controller.HasAnimation("blink") ? new PawnMoodBlinkBehavior() : null);
```

> **注意**
> - `SpineAssetDef.runtimeVersion` 默认为 `Spine42`，Spine 3.8 导出资产须显式填 `Spine38`。
> - `SpineAssetDef` 按 `LoadFolders` 降序以同目录整套资源（`.skel` / `.json` + `.atlas` + `.png`）原子覆盖，不跨目录逐文件混拼。
> - 自定义 `SkeletonBehavior` 经 `MemberwiseClone()` 浅拷贝实例化，运行态可变集合字段须在 `OnAttach` 中初始化。

## 文档

- [接入示例（Main/Examples）](Main/Examples/) — 角色（`PawnExample.xml`）、非角色直画对象（`DirectExample.xml`）、特效（`EffectExample.xml`）模板，以及动态表情纯 C# 示例（`FacialAnimation/FacialExpressionExample.cs`）
- [使用与接入指南](Docs/Usage.md) — 四类使用场景、多朝向配置、多轨与外观叠加、常用 API、XML 与 `SkeletonBehavior` 示例
- [Spine 美术制作与导出规范](Docs/ArtExportGuide.md) — 坐标缩放、多朝向命名、皮肤与表情动画约定及导出检查清单
- [内置多朝向规则](Main/1.7/Defs/EvoFacingRules.xml) — `FSB` / `NESW` 槽位过滤与动画名前缀预设
- [内置特效载体](Main/1.7/Defs/EvoEffects.xml) · [内置 Waylith 着色器定义](Main/1.7/Defs/EvoShaders.xml)

## 许可与反馈

作者：Paluto22（GitHub：[Paluto42](https://github.com/Paluto42/SpriteEvo)） · [提交 Issue](https://github.com/Paluto42/SpriteEvo/issues)

本项目原创代码采用 [CC BY-NC-SA 4.0](LICENSE) 许可。仅将 `Paluto22.SpriteEvo` 声明为外部前置依赖的独立 Mod 不受本许可的 NC/SA 限制，可自由选择各自的协议方式。
内含的 Spine 3.8 / 4.2 运行库及其嵌入组件仍受各自独立许可约束，不适用 CC BY-NC-SA 4.0，详见 [第三方版权声明](Main/3rdParty/NOTICE.md)。
