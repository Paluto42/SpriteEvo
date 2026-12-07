# SpriteEvo 使用与接入指南

本指南适用于 RimWorld 1.7.5014 rev1195 版本。

面向 Mod 开发者，介绍 RimWorld 1.7 下 SpriteEvo 的接入方式、多朝向与变体、多轨外观、常用 API 及示例代码。美术导出约定见 [ArtExportGuide.md](./ArtExportGuide.md)，完整 XML/C# 模板见 [Main/Examples](../Main/Examples/)。

## 1. 引用与前置

- **Mod 前置**：在 `About/About.xml` 中将 `Paluto22.SpriteEvo` 设为依赖并排在其后加载。
- **C# 引用**：从发行包或创意工坊目录的 `1.7/Assemblies/` 引用 `SpriteEvo.dll`（需要面部表情等实验辅助组件时可额外引用 `SpriteEvo.Experimental.dll`，不要随下游 Mod 重复分发）。编译项目同时需引用游戏目录下的 `Assembly-CSharp.dll` 与 `UnityStubs.dll`（使用 `SkeletonDraw` 或底层渲染接口时补引 `Waylith.dll`）。
- **常用命名空间**：
  - `SpriteEvo`：组件、Def、`SkeletonUtil` 快捷入口
  - `SpriteEvo.Runtime`：运行时控制接口与渲染效果（`SkeletonRenderEffect`）
  - `SpriteEvo.UI`：`SkeletonGraphic` 视图
  - `SpriteEvo.Behaviors`：`SkeletonBehavior` 与 `BehaviorContext`
  - `SpriteEvo.Threading`：`EvoTask` 主线程异步任务
  - `SpriteEvo.Rendering` / `SpriteEvo.Assets`：地图绘制提交与资产查询
- **Spine 版本**：默认 Spine 4.2（`Spine42`），兼容 Spine 3.8（`Spine38`，须在 `SpineAssetDef` 中显式填写 `<runtimeVersion>Spine38</runtimeVersion>`）。仅支持 `3.8.x` 与 `4.2.x` 导出文件（`.skel` / `.json` + `.atlas` + `.png`）。

## 2. 四种使用场景

| 场景 | 组件 / 类型 | 对应 Def | 说明 |
| --- | --- | --- | --- |
| 角色（Pawn） | `CompSkeletonPawn` / `CompProperties_SkeletonPawn` | `SpineSkeletonDef` | 仅用于 Pawn；支持多通道叠加与服装联动换肤 |
| 非角色地图对象 | `CompSkeletonDirect` / `CompProperties_SkeletonDirect` | `SpineSkeletonDef` | 用于建筑、物品与 `Ethereal` 挂点；`drawerType` 须包含 `Realtime`，离屏跟随挂点需加 `tickerType=Normal` |
| 地图特效 | `Mote_Skeleton` / `SubEffecterDef_Skeleton` | `SpineEffectDef` | 瞬态技能与受击特效，支持淡入淡出、防叠色淡出，也可挂进原版 `EffecterDef` |
| UI 动态立绘 | `SkeletonGraphic` | `SpineSkeletonDef` | 原生 IMGUI 用 `Draw`，外部 UGUI / RimUnity 用 `SubmitGeometry<T>` |

**UI 视图说明**：

- 默认构造 `new SkeletonGraphic()` 会在切换场景时自动释放当前骨骼；通过 `SkeletonGraphic.CreateExternal()` 创建的外部画布视图不会随切场景释放，需由调用方在控件销毁时手动 `Dispose()`。
- 原生 IMGUI 需要逐段替换材质（如软遮罩）时用 `Draw<T>`；接入 RimUnity 等外部 UGUI 画布时用 `SubmitGeometry<T>` 同步消费局部顶点切片（不要在绘制回调里重入绘制或销毁纹理）。
- Waylith 原生 IMGUI 目前没有事件系统，点击交互直接在对应 `Rect` 用 `Event.current` 判断再调用 `TriggerAction` 或播放动画。
- 窗口打开时创建一次，绘制时复用，关闭时释放：

```csharp
SkeletonGraphic portrait;

public override void PostOpen()
{
    base.PostOpen();
    portrait = SkeletonUtil.CreateGraphic("MyMod_DemoPawnSkeleton");
}

public override void DoWindowContents(Rect inRect)
{
    portrait?.Draw(inRect);
}

public override void PostClose()
{
    portrait?.Dispose();
    portrait = null;
    base.PostClose();
}
```

## 3. 多朝向与多模型变体

按美术资源的切分方式选择对应的多朝向配置：

| 资源组织方式 | 配置方式 | 说明 |
| --- | --- | --- |
| 单 `.skel` 按槽位 / 骨骼分面 | `meshRender.facingRule` 选用 `SpriteEvo_FacingSlotFSB` 或 `SpriteEvo_FacingSlotNESW` | 按朝向过滤槽位；自定义规则可用 `matchBone` 按骨骼子树匹配 |
| 单 `.skel` 按动画名前缀分面 | `meshRender.facingRule` 选用 `SpriteEvo_FacingAnimFSB` 或 `SpriteEvo_FacingAnimNESW` | 代码统一传逻辑名（如 `Idle`），转向自动切前缀并续播 |
| 多 `.skel` 分朝向模型 | 在 `facingAssets` 中分别指定 `north` / `east` / `south` / `west` | 转向自动同步轨道进度、皮肤与外观 |

内置朝向规则见 [EvoFacingRules.xml](../Main/1.7/Defs/EvoFacingRules.xml)；有特殊逻辑时可通过 `SpineFacingRuleDef.workerClass` 或 `SkeletonDefBase.animatorClass` 扩展。

### 3.1 单 Def 多模型变体

同一份 `SpineSkeletonDef` 或 `SpineEffectDef` 需要按权重随机分配，或在运行期切换形态（如精英外观、阶段切换）时，可在 Def 中配置 `<variants>`：

- 每个变体（`SkeletonModelVariant`）以唯一 `id` 标识。未单独填写 `<asset>` 或 `<facingAssets>` 时继承顶层配置，其余外观、尺寸、朝向与 `apparelSkins` 等字段按需覆写。
- 默认使用 `SkeletonVariantWorker_Weighted` 按实体 ID 做确定性加权抽取；`weight = 0` 的变体不参与初始随机，仅供代码显式指定。筛选器 `<filter>` 默认匹配种族，需要按性别、年龄阶段、头型、异种或基因筛选时，设为 `<filter Class="SpriteEvo.SkeletonVariantFilter_Pawn">`。
- 更换整个 Def 用 `pawn.TrySetSkeleton(def)`（重建句柄与行为）；在同一个 Def 下原地切换形态用 `pawn.TrySetSkeletonVariant("elite")`，默认迁移兼容的轨道进度与皮肤染色，保留运行中的 `SkeletonBehavior` 并回调 `OnVariantChanged`。

## 4. 多轨播放、外观叠加与存档

### 4.1 轨道与肖像刷新

轨道直接使用 Spine 原生非负整数索引（`0, 1, 2, ...`），每条轨道可单独控制倍速（`SetTrackTimeScale`）和权重（`SetTrackAlpha`）。

- 默认重载（如 `SetAnimation(name, loop)`）作用于 `0` 号主轨。
- `CompSkeletonPawn` 默认只在 `0` 号主轨或皮肤、槽位、整体染色变化时刷新殖民者栏肖像，避免高频辅助动画拖慢肖像缓存。
- 若其他轨道的常驻表现需要同步到肖像，调用 `CompSkeletonPawn.SetTrackUpdatesPortrait(track, true)` 开启自动刷新，或按需手动调用 `MarkPortraitDirty()`。

### 4.2 外观叠加顺序

后层覆盖前层同槽位附件：

1. 基础皮肤（`SetSkin` / `CurrentSkin`）
2. 服装映射皮肤（`ApparelSkinRule`，随穿戴自动计算，不写入存档）
3. 命名叠加皮肤层（`SetOverlaySkin(layerKey, skinName, order)`，按 `order` 升序叠放，建议 `layerKey` 带 `YourMod:` 前缀防冲突）
4. 槽位附件覆写（`SetAttachment`）与跨资产借用附件（`SetExternalAttachment`）
5. 槽位染色覆写（`SetSlotColor`；Def 初始染色配在 `properties.slotSettings`）

> 多朝向模型的 `HasSkin` 可能命中其他朝向，不代表当前朝向存在该皮肤；判断切换是否成功直接看 `SetSkin(name)` 的返回值。

### 4.3 状态存档（默认关闭）

框架默认不向存档写入 `<spriteEvo>` 节点（`serializerClass` 默认为 `null`），读档后由 Def 配置与运行期状态机 / `SkeletonBehavior` / `PostSkeletonSetup` 重建表现，减少普通单位的存档体积，也避免动画进度与业务状态机打架。

需要框架自动保存运行期换骨、变体、皮肤、附件、染色、轨道进度或非瞬态渲染效果时，在 `<comps>` 中显式配置内置的稀疏序列化器：

```xml
<li Class="SpriteEvo.CompProperties_SkeletonPawn">
  <skeleton>MyMod_OperatorSkeleton</skeleton>
  <serializerClass>SpriteEvo.Serialization.SkeletonStateSerializer</serializerClass>
</li>
```

使用存档时的几点注意：

- **读档判断**：确认实体是否经历读档用 `CompSkeletonBase.WasLoadedFromSave`。`PostSkeletonSetup(..., restoredFromSave)` 与 `BehaviorContext.IsRestoredFromSave` 只表示主轨从组件缓存恢复，普通离图/重建也可能为 `true`。
- **渲染效果存档**：`Fill` / `Outline` 与基于 `ShaderDef` 的着色器覆写会随存档保留；受击闪白等临时效果调用 `.AsTransient()` 避免落盘。自定义遮罩纹理（`MaskTexture`）与材质属性回调不会序列化，读档后在 `PostSkeletonSetup` 中重新调用 `SetMapEffect` 绑定。

### 4.4 进阶：自定义序列化器与组件扩展

- **自定义序列化器**：继承 `SkeletonStateSerializer` 并在 `<serializerClass>` 中指定（全局按类型复用，必须无状态）。改用自定义结构时覆写 `FormatId` 与 `TryMigrateFrom`，读档数据修改统一放在 `LoadingVars` 阶段。
- **扩展组件**：外部 Mod 只能继承 `CompSkeletonPawn` 或 `CompSkeletonDirect`，不能直接继承 `CompSkeletonBase`；配套的 `CompProperties` 需在构造函数中重设 `compClass`。
- **追加业务存档字段**：`<channel>` 是存档主键，发布后不要改名。仅需随通道保存额外业务字段时，覆写 `HasExtraSaveData` 与 `ExposeExtraData()` 即可（即使未启用 `serializerClass` 也会生效），字段名建议加 Mod 前缀避免与内置标签冲突。

## 5. 常用 API 与配置要点

完整方法签名与字段说明可直接参考 IDE 智能提示及 [Main/Examples](../Main/Examples/) 模板，这里只列常用入口与容易踩坑的点：

- **资产预热与查询（`SkeletonUtil`）**：
  - `Preload` 只是后台预解码提示，不要用 `WaitUntil(() => IsAssetLoaded(asset))` 等待它。
  - 需要查询动画列表、时长、皮肤或槽位元数据时，调用 `TryAcquireAsset` 获取引用对象并在 `using` 中释放：

    ```csharp
    if (SkeletonUtil.TryAcquireAsset(assetDef, out SkeletonAssetLease lease))
    {
        using (lease)
        {
            bool hasAttack = lease.Asset.HasAnimation("Attack");
        }
    }
    ```

- **实体绑定与播放（`SkeletonUtil` 扩展，同时适用 Pawn 与直画 Thing）**：
  - 生命周期：`TrySetSkeleton`、`TrySetSkeletonVariant`、`ClearSkeleton`（卸载并写清空标记）、`ResetSkeletonToDef`、`HasSkeleton`、`TryGetSkeleton`（纯查询，不触发磁盘解码）、`TryEnsureSkeleton`。
  - 动画与事件：`PlaySkeletonAnimation`、`QueueSkeletonAnimation`、`StopSkeletonAnimation`、`WaitSkeletonAnimationComplete`、`TriggerSkeletonAction`、`PlayAnimationInFixedTime`（按固定目标时长折算轨道倍速，受全局 `TimeScale` 影响）。
  - 外观、特效与挂点：`SetSkeletonSkin`、`SetSkeletonOverlaySkin`、`SetSkeletonSlotColor`、`SetSkeletonAttachment`、`SetSkeletonExternalAttachment`；`SpawnEffect` / `SpawnEffectAttached`（支持通过 `EffectSpawnOptions` 覆写循环、变体、位置与跟随）；`TryGetBoneWorldPos`、`TryGetBoneWorldTransform`、`SetSkeletonFollowBone`。
- **多通道、`<pawnRender>` 与 `RenderNodeSkipFlags`**：
  - `CompProperties` 的 `<channel>` 留空时默认继承 `<skeleton>` 的通道名（都留空则默认为 `"body"`）；同一实体上相同通道只能由一个组件驱动，多 Mod 叠加请使用独立 `<channel>`。
  - `PawnRenderProperties` 直接继承原版 `PawnRenderNodeProperties`，`<pawnRender>` 除内置扩展字段外原生支持 `visibleFacing`、`subworkerClasses`、`parentTagDef`、`skipFlag`、`rotDrawMode`、`baseLayer` 等原版节点字段。
  - `pawnRender.skipNodes` 会把同一 Pawn 上所有活跃通道的标记**按位合并**。局部通道（如 `head`）切勿填 `AllVanilla`，否则会隐藏整个角色的身体与服装；其中 `Head` 会一并隐藏胡子与面纹，`HeadBase` 只隐藏头底。
- **渲染效果与全局行为注入**：
  - `SkeletonRenderEffect` 支持防内部槽位叠色的 `FrontToBackDepth` 淡出、描边、填色、`_MaskTex` 自定义遮罩与自定义着色器（内置着色器见 [EvoShaders.xml](../Main/1.7/Defs/EvoShaders.xml)）。
  - `SkeletonUtil.RegisterGlobalBehavior` 可按条件向匹配的骨骼全局注入行为（返回 `null` 即跳过）。工厂回调只做筛选与创建，异步任务请在返回行为的 `OnAttach` 中启动。
- **实验模块**：带 `[PublicApi(..., ApiStability.Experimental)]` 标注的调试句柄与 `SpriteEvo.Experimental.dll` 处于实验阶段，其余公开 API 默认稳定。

## 6. 快速接入示例

### 6.1 最小 Pawn 替换 XML

自定义 Def 在 RimWorld XML 中需写完整类名（`SpriteEvo.*`）；非角色直画与特效示例见 [DirectExample.xml](../Main/Examples/DirectExample.xml) 与 [EffectExample.xml](../Main/Examples/EffectExample.xml)。

```xml
<?xml version="1.0" encoding="utf-8"?>
<Defs>
  <SpriteEvo.SpineAssetDef>
    <defName>MyMod_DemoAsset</defName>
    <!-- 默认 Spine42；Spine 3.8 导出资源须显式填 Spine38 -->
    <runtimeVersion>Spine42</runtimeVersion>
    <assetFolder>Textures/Spine/Demo</assetFolder>
    <!-- 单目录仅一套模型时文件名可留空自动发现；多模型同目录填 <filePrefix> 或具体文件名 -->
    <!-- 直通 Alpha 填 true；Spine 默认预乘 Alpha（PMA）保持 false -->
    <straightAlphaInput>false</straightAlphaInput>
    <scale>0.01</scale>
    <defaultMix>0.15</defaultMix>
  </SpriteEvo.SpineAssetDef>

  <SpriteEvo.SpineSkeletonDef>
    <defName>MyMod_DemoPawnSkeleton</defName>
    <asset>MyMod_DemoAsset</asset>
    <channel>body</channel>
    <properties>
      <skin>default</skin>
      <idleAnimation>Idle</idleAnimation>
      <loop>true</loop>
    </properties>
    <meshRender>
      <drawSize>(1.5, 1.5)</drawSize>
      <facingRule>SpriteEvo_FacingSlotFSB</facingRule>
      <slotDepth>0.001</slotDepth>
    </meshRender>
    <pawnRender>
      <skipNodes>AllVanilla</skipNodes>
    </pawnRender>
  </SpriteEvo.SpineSkeletonDef>
</Defs>
```

原版 `Human` 已内置空 `body` 与 `head` 通道，运行期可直接调 `pawn.TrySetSkeleton("MyMod_DemoPawnSkeleton")`。**非继承自 `Human` 的种族（动物、机械体、独立外星种族）或额外自定义通道，需在目标 `ThingDef` 的 `<comps>` 中挂载 `CompProperties_SkeletonPawn`**（不填 `<skeleton>` 即为空通道，供运行期动态绑定）：

```xml
<li Class="SpriteEvo.CompProperties_SkeletonPawn">
  <skeleton>MyMod_DemoPawnSkeleton</skeleton>
</li>
```

常见排查：

- **半透明边缘发黑或过曝**：核对 `straightAlphaInput` 是否与导出模式一致（`.atlas` 页头带 `pma` 字段时会按页覆写）。
- **加载报错拦截**：核对 `runtimeVersion` 是否与实际 Spine 导出版本一致。
- **角色转向不变面**：按槽位或动画前缀分面的模型须在 `meshRender.facingRule` 指定对应规则。
- **LoadFolders 覆写规则**：`SpineAssetDef` 按 `LoadFolders` 降序命中首个包含成对骨架与图集的 `assetFolder`，以**同目录整套资源（`.skel`/`.json` + `.atlas` + `.png`）原子替换**，不会跨目录逐文件混拼；需要在高优先级目录覆写资产时，请将整套骨架、图集与贴图一并放入目标目录。

### 6.2 C# 控制与 `SkeletonBehavior`

外部逻辑（技能、补丁、UI 点击）触发一次性动作、换肤或发送行为事件时，直接调用 `SkeletonUtil`：

```csharp
using SpriteEvo;

if (!pawn.PlaySkeletonAnimation("Attack", loop: false)) return;
if (await pawn.WaitSkeletonAnimationComplete("Attack").SuppressCancellationThrow()) return;
pawn.PlaySkeletonAnimation("Idle", loop: true);
pawn.TriggerSkeletonAction("shock");
```

需要持续维护状态机、响应转向或跑定时异步流程时，继承 `SkeletonBehavior` 挂入 Def 的 `<behaviors>`（框架经 `MemberwiseClone()` 按实体复制，可变集合字段须在 `OnAttach` 中初始化）：

```xml
<behaviors>
  <li Class="MyMod.PawnMoodBlinkBehavior" />
</behaviors>
```

```csharp
using SpriteEvo.Behaviors;
using SpriteEvo.Threading;
using Verse;

namespace MyMod
{
    // 0 轨交给 Def <idleAnimation> 与外部动作，1 轨状态表情，2 轨定时眨眼。
    public class PawnMoodBlinkBehavior : SkeletonBehavior
    {
        const int TrackStatus = 1;
        const int TrackBlink = 2;

        string lastState;

        public override void OnAttach(BehaviorContext ctx)
        {
            lastState = null;
            BlinkLoop(ctx).Forget();
        }

        public override void OnTick(BehaviorContext ctx, float deltaSeconds)
        {
            if (ctx.Pawn == null) return;

            string state = ResolveState(ctx.Pawn);
            if (state == lastState) return;

            lastState = state;
            ctx.Controller.SetAnimation(TrackStatus, state, true);
        }

        public override void OnFacingChanged(BehaviorContext ctx, Rot4 facing)
        {
            lastState = null;
        }

        async EvoTask BlinkLoop(BehaviorContext ctx)
        {
            while (!ctx.DetachToken.IsCancellationRequested)
            {
                if (await ctx.Delay(2.5f).SuppressCancellationThrow()) return;
                if (ctx.Pawn == null || ctx.Pawn.Dead) continue;

                // 0 秒单帧闭眼姿态：空轨 -> 0.05s 混合闭眼 -> 保持 0.033s 后淡出
                ctx.Controller.SetEmptyAnimation(TrackBlink, 0f);
                ctx.Controller.AddAnimation(TrackBlink, "blink", false, 0.05f, 0.05f);
                ctx.Controller.AddEmptyAnimation(TrackBlink, 0.05f, 0.083f);
            }
        }

        static string ResolveState(Pawn pawn)
        {
            if ((pawn.health?.hediffSet?.PainTotal ?? 0f) > 0.5f) return "sad";
            float mood = pawn.needs?.mood?.CurLevelPercentage ?? 0.5f;
            if (mood > 0.5f) return "happy";
            if (mood < 0.25f) return "angry";
            return "idle";
        }
    }
}
```

不想手写表情状态机时，可引用 `SpriteEvo.Experimental.dll` 直接在 XML 中挂载 `FacialExpressionBehavior`（参考 [FacialExpressionExample.cs](../Main/Examples/FacialAnimation/FacialExpressionExample.cs)）。

**`OnTick` 与 `OnGameTick` 更新节奏**：

- `OnTick`、`ctx.NextTick` 与 `ctx.Delay` 跟随宿主的视觉更新步进：地图宿主（`CompSkeletonPawn` / `CompSkeletonDirect`）走 `PostTickVisuals` 帧聚合（高倍速下多个游戏 Tick 合并推进一次），`Mote_Skeleton` 走 `TimeInterval`，`SkeletonGraphic` 走 UI 渲染帧。
- 需要严格按 **1:1 游戏逻辑 Tick** 执行时，覆写 `SkeletonBehavior.OnGameTick(BehaviorContext ctx)` 或使用 `EvoTask` 游戏时间线（`EvoTaskVerseExtensions` 提供的 `EvoTask.DelayTicks` / `EvoTask.DelayGameSeconds` / `EvoTask.NextTick` / `EvoTask.WaitUntil`）。`OnGameTick` 仅对已落地且未挂起、未销毁的地图宿主（`MapPawn` / `MapThing` / `MapEffect`）在 `TickManager.DoSingleTick` 末尾触发，跳过 UI 视图；未覆写 `OnGameTick` 的行为不进入逐 Tick 调度表，无额外开销。

**`EvoTask` 使用要点**：

- **三种等待入口**：
  - 游戏时间线（严格按 1:1 游戏逻辑 Tick，跟随暂停与倍速，退档/切场景自动取消）：`EvoTask.DelayTicks`、`EvoTask.DelayGameSeconds`、`EvoTask.NextTick`、`EvoTask.WaitUntil`
  - 现实时间线（不受暂停影响，适合 UI 动效）：`EvoTask.DelayRealSeconds`、`EvoTask.NextFrame`
  - 行为绑定（跟随宿主视觉更新步进并在卸载时自动取消）：`ctx.Delay`、`ctx.NextTick`、`ctx.WaitComplete`、`ctx.WaitEvent`、`ctx.WaitAction`、`ctx.WaitUntil`
- **主线程限制**：`EvoTask` 仅限主线程使用，不要在 `async EvoTask` 中 `await Task.Run(...)` 或 `.ConfigureAwait(false)`，避免切回后台线程引发竞态。
- **取消与超时竞争**：建议配合 `.SuppressCancellationThrow()` 避免常规取消抛异常。`EvoTask.WhenAny` 不会自动取消未胜出的分支，行为内做超时竞争时用 `CancellationTokenSource` 统一收尾：

```csharp
using CancellationTokenSource race = new();
try
{
    (bool canceled, int winner) = await EvoTask.WhenAny(
        ctx.WaitComplete(0, "Attack", race.Token),
        ctx.Delay(2f, race.Token)).SuppressCancellationThrow();
    if (canceled || winner == 1) return;
}
finally
{
    race.Cancel();
}
```

### 6.3 跨资产借用附件

可将同版本外部 `SpineAssetDef` 中的 `RegionAttachment` 或带权重 `MeshAttachment`（按骨骼名自动重映射）覆盖到当前槽位；期间自动持有外部资产引用防卸载，启用序列化器时 `SpineAssetDef` 重载支持随档恢复：

```csharp
using SpriteEvo;

SpineAssetDef eyePack = DefDatabase<SpineAssetDef>.GetNamed("MyMod_ExtraEyes");
pawn.SetSkeletonExternalAttachment("eye_left", eyePack, "default", "eye_left", "crimson_eye");
pawn.ClearSkeletonExternalAttachment("eye_left");
```

### 6.4 非 Thing 3D 绘制与实例化合批

不挂载 `Thing` / `Pawn` 的场景（如地图虚拟单位、星球 3D 展示或合批粒子）可通过 `SkeletonUtil.TryCreateAnimator` 创建独立动画器，并经 `SkeletonDraw` 提交到指定 Waylith 渲染层：

```csharp
using RimWorld.Planet;
using SpriteEvo;
using SpriteEvo.Rendering;
using SpriteEvo.Runtime;
using UnityEngine;
using Verse;

if (SkeletonUtil.TryCreateAnimator(myDef, out SkeletonAnimatorBase animator))
{
    animator.Advance(deltaSeconds);
    SkeletonMapMeshes meshes = animator.PrepareMeshes(SkeletonFacing.South, 0f, SkeletonRenderEffect.None);
    SkeletonDraw.Submit(animator, meshes, in worldMatrix, Color.white, SkeletonRenderEffect.None, WorldCameraManager.WorldLayer);
    // 同姿态多实例合批
    SkeletonDraw.SubmitInstanced(animator, meshes, matrices, count, Color.white, SkeletonRenderEffect.None, 0);
    animator.Dispose();
}
```

> `animator.PrepareGraphicInstance(facing)` 返回的是动画器内部持有的借用实例，不要套 `using` 或手动 `Dispose()`。

### 6.5 骨骼检视器与性能监控

- `MeshRender` 页以 `Live Def Edit` 模式直接热调当前 Def，并自动同步刷新所有绑定该 Def 的活跃角色、直画对象、UI 与特效实例（修改 `facingRule` / `useClipping` / `worldMotion` 等结构参数时会同步失效模型缓存并原地重建动画器、保留轨道与外观），调完后可一键 `Copy Render XML` 导出。
- 在游戏内打开骨骼检视器并切换到 `Perf` 页，可查看各阶段耗时（`Advance` / `Geometry` / `MeshUpload` / `MapDraw*`）、分段与三角数、材质重绑、头像同步次数及活跃实例列表（点击行直接跳转检视）。
- `SpriteEvo.Profiler.SkeletonPerfStats.Enabled` 默认关闭；打开 `Perf` 页时仅开启窗口自身采样，关闭窗口后不会覆盖外部代码主动开启的状态。
- `SpriteEvo.MeshUpload`、`SpriteEvo.PawnRenderTree.Prepare`、`SpriteEvo.AtlasUpload` 已接入原版 `DeepProfiler`，可直接配合 `Prefs.LogVerbose` 或 Dubs Performance Analyzer 分析。

### 6.6 地图挂点与瞄准

`SpineAssetDef` 的 `anchors` 声明从当前姿态读取的位置与射向；`aimProfiles` 引用挂点 ID，声明可以修改的骨骼。不需要瞄准的特效挂点只写 `anchors`。

| 挂点来源 | 字段 |
| --- | --- |
| 骨骼原点 | `bone`，默认沿骨骼局部 `+X` |
| 骨骼局部点 | `bone`，可选 `localOffset` 与 `localDirection`（二维向量，如 `(1, 0)`） |
| Spine Point | `slot` + `attachment`，必须匹配当前 Point 附件 |
| 纹理区域或网格前沿 | `slot` + `attachment` + 从零计数的 `frontVertexIndex` / `backVertexIndex`，可用 `tipSlot` + `tipAttachment` 补充更靠前的部分 |

挂点与瞄准配置都可写 `facings`（如 `North`、`Side` 或 `East, South`）；不写表示全向默认项。同 ID 的明确朝向项覆盖默认项，明确掩码之间不能重叠。挂点仍遵守该朝向的槽位可见性；换了附件、隐藏了槽位或顶点索引越界时不会沿用旧位置。

独立炮塔示例，`BarrelTip` 的局部 `+X` 是资产作者标明的射向：

```xml
<SpriteEvo.SpineAssetDef>
    <defName>Example_TurretAsset</defName>
    <assetFolder>Assets/Turret</assetFolder>
    <anchors>
        <li>
            <id>muzzle</id>
            <bone>BarrelTip</bone>
        </li>
    </anchors>
    <aimProfiles>
        <li>
            <id>turret</id>
            <anchor>muzzle</anchor>
            <rotationBone>TurretPivot</rotationBone>
        </li>
    </aimProfiles>
</SpriteEvo.SpineAssetDef>
```

`maxAimDeltaDegrees` 默认 180°。持握可写 `primaryArm`（`upperBone`、`forearmBone`、`handBone`），另配 `supportArm` 做双手持握。可选的 `chestBone`、`maxTorsoLeanDegrees` 和 `torsoLeanFactor` 控制倾身；副手够不到时保留主手和武器。多个目标互不影响时可同时生效；若一项改动了另一项依赖的骨骼，按 XML 声明顺序优先，而不是按 C# 设置顺序。

```csharp
comp.SetAimTarget("turret", targetWorld, 1f);
if (comp.TryGetAnchorWorld("muzzle", out Vector3 position, out Vector3 forward))
{
    // 使用世界坐标与单位射向。
}
comp.ClearAimTarget("turret");
```

`SetAimTarget` 只记录瞬态世界目标与 0–1 权重，返回值表示输入已接受，不代表挂点已求出；权重为 0 等同于清除该项。射击时若 Pawn 需要先转身，应显式调用 `SyncFacingNow()`。查询使用当前地图矩阵和对应朝向的姿态，不推进动画或生成网格；自定义 `SetPoseModifier` 先执行，内置瞄准随后执行，肖像与缓存预览不使用地图瞄准。
