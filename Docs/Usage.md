# SpriteEvo 使用与接入指南
本指南适用于 RimWorld 1.7.5014 rev1195版本

面向 Mod 开发者，说明 RimWorld 1.7 下 SpriteEvo 的 XML 配置、多朝向规则、多轨播放、外观叠加与 C# 控制入口。美术导出规范见 [ArtExportGuide.md](./ArtExportGuide.md)。

## 1. 引用与前置

- **Mod 前置**：在 `About/About.xml` 中将 `Paluto22.SpriteEvo` 设为依赖并排在其后加载。
- **C# 编译引用**：从发行包（Releases 或创意工坊目录）的 `1.7/Assemblies/` 中引用 `SpriteEvo.dll`、`SpriteEvo.Core.dll`、`SpriteEvo.Base.dll`（如需使用面部表情等试验性辅助组件，可额外引用 `SpriteEvo.Experimental.dll`；勿随下游 Mod 重复分发）。因 RimWorld 1.7 公开 API 依赖 `Color`、`Vector2`、`Vector3`、`Rect`、`Matrix4x4` 与 `GuiVertex` 等类型，编译下游项目需同时引用游戏目录的 `Assembly-CSharp.dll` 与 `UnityStubs.dll`（调用 `SkeletonDraw` 或底层图形类型时一并引用 `Waylith.dll`）。
- **常用命名空间**：核心扩展与组件在 `SpriteEvo`；运行时接口与渲染效果在 `SpriteEvo.Runtime`；地图网格容器在 `SpriteEvo.Rendering`；UI 视图在 `SpriteEvo.UI`；行为脚本在 `SpriteEvo.Behaviors`；异步任务 `EvoTask` 在 `SpriteEvo.Threading`；资产加载与引用管理在 `SpriteEvo.Assets`。
- **Spine 版本**：默认 Spine 4.2（`Spine42`），兼容 Spine 3.8（`Spine38`，旧版资产须显式指定 `<runtimeVersion>Spine38</runtimeVersion>`），直接读取导出文件（`.skel` / `.json` + `.atlas` + `.png`）。

## 2. 四种使用场景

| 场景 | 组件 / 类型 | 对应 Def | 说明与配置要求 |
| --- | --- | --- | --- |
| 角色（Pawn） | `CompSkeletonPawn` / `CompProperties_SkeletonPawn` | `SpineSkeletonDef` | 仅适用于 Pawn `ThingDef`（`race != null`）；支持多通道叠加、服装联动皮肤 |
| 非角色地图对象直画 | `CompSkeletonDirect` / `CompProperties_SkeletonDirect` | `SpineSkeletonDef` | 仅适用于非 Pawn `ThingWithComps`（`race == null`），含建筑、物体与 `Ethereal` 借壳挂点；宿主 `drawerType` 须为 `RealtimeOnly` 或 `MapMeshAndRealtime`，动画按每渲染帧 `Find.TickManager.TicksThisFrame` 合并推进（`Ethereal` 跟随挂点需 `tickerType=Normal` 以在离屏时保持位置同步）；`altitudeLayer` 留空时默认继承宿主 `ThingDef.altitudeLayer`，`followParentRotation` 默认 `false` |
| 地图特效 | `Mote_Skeleton` / `SubEffecter_Skeleton` | `SpineEffectDef` | 瞬态技能特效、受击特效（支持淡入淡出与 `antiOverlapFade` 防叠色淡出）；可通过 `SubEffecterDef_Skeleton` 接入原版 `EffecterDef`（`loop`、`followTargetFlip`、`followTargetRotation` 留空时继承 `SpineEffectDef`） |
| UI 动态立绘 | `SkeletonGraphic` | `SpineSkeletonDef` | 通过 `Draw` 在 RimWorld IMGUI 内绘制，或通过 `SubmitGeometry<T>` 输出局部三角形供外部 UI 使用 |

- **UI 生命周期与布局**：默认构造函数 `new SkeletonGraphic()` 创建的视图随切换场景自动释放；`SkeletonGraphic.CreateExternal()` 创建的外部画布视图不随切换场景释放，须由调用方在控件销毁时显式调用 `Dispose()`。支持通过 `FitMode`（`GraphicFitMode.Default` / `GraphicFitMode.AutoBounds`）、`AutoBoundsPadding`、`ContentOffset`、`ContentScale` 与 `Advance(float)` 控制适配与帧推进。
- **1.7 迁移与 UI 交互**：RimWorld 1.7 换到 Waylith 后不再自带 Unity 的 UGUI（`Canvas`、`EventSystem`、`IPointerClickHandler`）和副相机 `RenderTexture` 渲染。`SkeletonGraphic` 直接在 Waylith IMGUI 里画网格，但 UI 交互没有事件系统（需等 Waylith 后续完善）：原生 IMGUI 请在对应 `Rect` 上用 `Event.current` 判断点击再调 `TriggerAction` 或播动画；离不开 UGUI 的界面现阶段配合 RimUnity 通过 `SubmitGeometry<T>` 接入。

## 3. 多朝向配置

按美术资源结构在 XML 中选择对应的多朝向配置：

| 美术工作流 | 配置方式 | 说明 |
| --- | --- | --- |
| 单份 `.skel` 按槽位或骨骼分面 | `meshRender.facingRule` 选用内置 `SpriteEvo_FacingSlotFSB` 或 `SpriteEvo_FacingSlotNESW` | 按当前朝向过滤对应槽位；自定义规则支持通过 `SlotFacingPatternRule.matchBone` 按骨骼子树匹配 |
| 单份 `.skel` 按动画名前缀分面 | `meshRender.facingRule` 选用内置 `SpriteEvo_FacingAnimFSB` 或 `SpriteEvo_FacingAnimNESW` | 代码里传逻辑动画名（如 `Idle`），转向时自动切换前缀并续播 |
| 多份 `.skel` 分朝向切面 | 在 `facingAssets` 中按 `north` / `east` / `south` / `west` 指定资产 | 转向时自动同步轨道进度、皮肤与表情 |

内置规则定义见 [EvoFacingRules.xml](../Main/1.7/Defs/EvoFacingRules.xml)；如有特殊需求可通过 `SpineFacingRuleDef.workerClass`（继承 `SlotFacingRuleWorker`）或 `SkeletonDefBase.animatorClass` 自定义。

### 3.1 单 Def 多模型变体

当同一份 `SpineSkeletonDef`（或 `SpineEffectDef`）需要按权重随机或按运行态切换不同 `.skel` 模型（如角色形态、阵营外观或装备阶段）时，可在 Def 中配置 `<variants>`：

- 每个变体条目（`SkeletonModelVariant`）以唯一 `id` 标识；若未单独指定 `<asset>`，自动继承顶层 `<asset>` 与 `<facingAssets>`（仅当顶层与变体都未配置资产时才在 `ConfigErrors` 报错）。可按需覆写的字段包括 `asset`、`facingAssets`、`facingRule`、`flipMode`、`animatorClass`、`skin`、`idleAnimation`、`loop`、`timeScale`、`skeletonColor`、`slotSettings`、`drawSize`、`drawOffset`、`facingDraw`、`uiCenter`、`uiViewHeight`、`uiScale` 与 `apparelSkins`（仅 `SpineSkeletonDef` 的 Pawn 与 UI 宿主演算服装皮肤）。
- 默认使用 `SkeletonVariantWorker_Weighted` 按实体 `thingIDNumber` 与 Def 哈希做确定性加权抽取；`weight = 0` 的变体不参与随机抽取，仅供代码显式指定（负数为无效配置，会在 `ConfigErrors` 报错）。当全部变体均为 `weight = 0` 或均未命中筛选条件时，`SelectInitialVariant` 会依次回退到首个 `weight > 0` 变体或 `variants[0]`。也可在 `variantWorkerClass` 中指定继承自 `SkeletonVariantWorker` 的自定义选型器。
- 变体筛选器 `<filter>` 默认类型为 `SkeletonVariantFilter`（仅提供通用的 `races` 匹配与虚方法 `Matches(Thing)`）；需按角色性别、成长阶段（`developmentalStages`）、生命阶段（`lifeStages`）、头型（`headTypes`）、异种（`xenotypes`）或基因（`genes`）筛选时，在 XML 中声明 `<filter Class="SpriteEvo.SkeletonVariantFilter_Pawn">`。
- 运行期调用 `pawn.TrySetSkeletonVariant("elite")` 或显式指定通道的 `pawn.TrySetSkeletonVariant(SkeletonUtil.DefaultChannel, "elite", true)`（也可直接调用 `CompSkeletonPawn`、`CompSkeletonDirect` 或 `SkeletonGraphic` 实例上的 `TrySetVariant(variantId, preserveTracks)`）可原地切换骨骼资产，默认迁移兼容的轨道进度与皮肤染色并保留外部 `SkeletonHandle` 与运行中的 `SkeletonBehavior`（同步回调 `SkeletonBehavior.OnVariantChanged`）。

## 4. 多轨播放、外观叠加与存档

### 4.1 轨道与肖像刷新

轨道直接使用 Spine 原生的非负整数索引（`0, 1, 2, ...`），框架不预置业务语义轨道名；各轨道可独立调节倍速（`SetTrackTimeScale`）与权重（`SetTrackAlpha`）。

- 默认重载（如 `SetAnimation(name, loop)`）作用于 `0` 号主轨。
- `CompSkeletonPawn` 默认仅在 `0` 号主轨变化（或皮肤、叠加皮肤层、槽位覆写、整体颜色变化）时调用 `PortraitsCache.SetDirty` 刷新殖民者栏肖像，避免高频辅助动画拖慢肖像缓存。
- 若业务 Mod 在其他轨道上播放需要反映到肖像的常驻状态，可调用 `CompSkeletonPawn.SetTrackUpdatesPortrait(track, true)` 开启对应轨道的自动刷新，或按需手动调用 `CompSkeletonPawn.MarkPortraitDirty()`。完整动态表情组合示例见 [FacialExpressionExample.cs](../Main/Examples/FacialAnimation/FacialExpressionExample.cs)。

### 4.2 外观叠加顺序

后层覆盖前层同槽位附件：

1. 基础皮肤（`SetSkin` / `CurrentSkin`）
2. 服装映射派生皮肤（`ApparelSkinRule`，随穿戴自动计算，不写入存档）
3. 命名叠加皮肤层（`SetOverlaySkin(layerKey, skinName, order)`，按 `order` 升序叠放，同 `layerKey` 自动替换；建议采用 `YourMod:feature` 前缀避免跨 Mod 键名冲突）
4. 运行期槽位附件覆写（`SetAttachment`）与跨资产外借附件（`SetExternalAttachment`）
5. 运行期槽位染色覆写（`SetSlotColor`；Def 初始槽位染色通过 `properties.slotSettings` 配置，对应运行时的 `SlotTint`）

### 4.3 读档与可选状态存档

**框架默认不启用骨骼状态自动存档**（`CompProperties_SkeletonBase.serializerClass` 默认为 `null`）：存盘时不写 `<spriteEvo>` 节点，读档后直接按 Def 默认配置与运行期状态机 / `SkeletonBehavior` / `PostSkeletonSetup` 重建骨骼表现，避免动画轨道进度与业务状态机冲突，也减少普通单位的存盘开销。

- **按需开启内置稀疏存档**：若无自定义业务组件、希望框架直接保存运行期换骨（`TrySetSkeleton`）、变体、皮肤/叠加层/附件/染色、轨道进度、非瞬态渲染效果或 `CompSkeletonDirect` 跟随目标，可在 `<comps>` 中显式配置内置的 `SpriteEvo.Serialization.SkeletonStateSerializer`（同一 `Thing` 下所有启用通道聚合在单个 `<spriteEvo>` 节点内，相对 Def 默认值稀疏落盘；待机未偏离默认态的单位不写节点；读档后静默恢复轨道进度并抑制完成与帧事件重放）：

```xml
<li Class="SpriteEvo.CompProperties_SkeletonPawn">
  <skeleton>MyMod_OperatorSkeleton</skeleton>
  <serializerClass>SpriteEvo.Serialization.SkeletonStateSerializer</serializerClass>
</li>
```

- **读档标志区分**：
  - `CompSkeletonBase.WasLoadedFromSave`（`CompSkeletonPawn` / `CompSkeletonDirect` 共同基类）：无论是否启用序列化器，宿主经历读档 `PostLoadInit` 后无条件为 `true`。
  - `OnChannelPostLoad(bool hadSavedEntry)`：读档 `PostLoadInit` 无条件触发；参数 `hadSavedEntry` 仅在存档中实际存在本通道 `<li>` 节点时为 `true`。
  - `PostSkeletonSetup(..., bool restoredFromSave)` 与 `BehaviorContext.IsRestoredFromSave`：仅在启用序列化器且 0 号主轨确实从存档轨道记录恢复成功时为 `true`（默认关闭存档、未保存轨道或零动画重建模式为 `false`）。
- **渲染效果存档边界**（启用序列化器时）：`Fill` / `Outline` 与基于 `ShaderDef` 的着色器覆写会随存档保留；受击闪白等临时效果请调用 `.AsTransient()` 标记为瞬态以免写入存档。`MaskTexture`、`ConfigureProperties` 回调与非 `ShaderDef` 运行时创建的着色器无法序列化，读档后请在 `PostSkeletonSetup` 中调用 `SetMapEffect` 重新绑定。
- **自定义序列化器（`SpriteEvo.Serialization`）**：
  - 在 `CompProperties_SkeletonPawn` / `CompProperties_SkeletonDirect`（基类 `CompProperties_SkeletonBase`）中可将 `<serializerClass>` 设为 `SkeletonStateSerializer`（启用内置稀疏 XML 存档）或其自定义子类（接管单通道状态读写，如经 `DataExposeUtility.LookByteArray` / Base64 编码的二进制载荷）；序列化器按类型全局缓存复用，**必须保持无状态**。

```xml
<li Class="SpriteEvo.CompProperties_SkeletonPawn">
  <skeleton>MyMod_OperatorSkeleton</skeleton>
  <serializerClass>MyMod.OperatorSkeletonSerializer</serializerClass>
</li>
```

  - 自定义序列化器若改用非默认结构，应覆写 `FormatId`（非空时写入 `<fmt>` 标签），并可覆写 `TryMigrateFrom(string savedFormatId, SkeletonSaveContext context)` 在 `LoadingVars` 阶段迁移旧格式；`Expose(SkeletonSaveContext)` 会随 Scribe 阶段被调用多次，直接调用 `ApplyLoadedData(SkeletonSaveData)` 仅在 `LoadingVars`（或离线测试 `Inactive`）生效。
  - 二进制或轻量格式可通过 `SkeletonSaveContext` 读取只读属性（`CurrentSkin` / `CurrentAnimation` 等）或调用 `HasPersistableTracks(in SkeletonDefaults)`（同上下文内缓存复用，首次对活跃 Animator 查询时按需捕获轨道状态）、`CaptureSaveData()` / `ApplyLoadedData()`，并通过 `SetIdentity(SpineSkeletonDef, bool)` / `ExposeIdentity()`、`Follow` / `ExposeFollow()`（XML 标签为 `target / channel / bone / offset / flip`）、`SkeletonStateSerializer.ExposeMapEffectNode(ref effect)` 与 `SkeletonRenderEffect.CreateFull(...)` / `WithOutlineShader(...)` 完整还原状态并保留 RimWorld `Scribe_Defs` 与 `CrossRefHandler` 引用解析。
- **组件子类扩展**：
  - 外部 Mod 只能继承 `CompSkeletonPawn` 或 `CompSkeletonDirect`，**不得直接继承 `CompSkeletonBase`**（基类包含仅供框架内部实现的 `internal abstract` 成员）。派生时须在自定义 `CompProperties` 构造中重设 `compClass`，如需覆写 `CompProperties_SkeletonBase.ResolveChannel()` 须保持纯函数语义；RimWorld 读档按 `ThingDef` 中的 `compClass` 实例化组件，升级为子类组件不影响既有 `<spriteEvo>` 节点加载。
  - `<channel>` 是通道存档主键，Mod 发布后不要随意改名；同一实体上若重复挂载相同 `<channel>`，只有首个主组件参与状态与 `ExposeExtraData()` 存档，多 Mod 叠加请使用各自独立的 `<channel>`。
  - 仅追加业务字段时覆写 `HasExtraSaveData` 与 `ExposeExtraData()` 即可在当前通道 `<li>` 作用域内隔离读写（即使未配置 `serializerClass`，子类业务扩展字段仍可独立存读档）；为避免与框架字段撞名，扩展字段请加 Mod 前缀，避开保留标签：`channel`、`fmt`、`cleared`、`def`、`variant`、`skin`、`animation`、`loop`、`timeScale`、`flipX`、`west`、`color`、`overlaySkins`、`attachments`、`externalAttachments`、`slotColors`、`tracks`、`effect`、`follow`。
  - 若直接覆写 `ExposeChannelState(SkeletonSaveContext)`，必须成对覆写 `ShouldSaveChannel(SkeletonSaveContext)`（并在需要隔离格式时同步覆写 `Serializer` 返回带独立 `FormatId` 的序列化器）。

## 5. C# 扩展入口

- **快捷 API（`SpriteEvo.SkeletonUtil`）**：
  - 预热与资产引用：`Preload`、`IsAssetLoaded`、`UnloadAsset`、`TryAcquireAsset(SpineAssetDef assetDef, out SkeletonAssetLease lease)`（返回 `bool`，成功时通过 `out lease` 输出实现 `IDisposable` 的资产引用对象 `SkeletonAssetLease`，可通过 `lease.Asset` 查询 `ReferenceBounds`、`GetDataStats`、`HasAnimation`、`TryGetAnimationDuration`、`HasSkin`、`HasSlot`、`HasAttachment`、`GetAnimations`、`GetSkins`、`GetSlots`、`GetEvents`，用完调用 `Dispose()` 释放引用）
  - 绑定、变体与查询：`TrySetSkeleton`、`TrySetSkeletonVariant`、`ClearSkeleton`（卸载骨骼并写存档清空标记）、`ResetSkeletonToDef`（恢复至 Def 默认骨骼）、`HasSkeleton` / `TryGetSkeleton` / `GetSkeletonAnimation`（纯查询，不触发同步资产解码）、`TryEnsureSkeleton`（按需创建控制器）、`GetSkeletonComp`（返回 `CompSkeletonPawn`）、`GetSkeletonDirectComp`（返回 `CompSkeletonDirect`）、`GetSkeletonCompBase`（返回公共基类 `CompSkeletonBase`）。`CompSkeletonBase` 的 `Current*` / `GetAnimation` / `GetLoop` 不触发磁盘解码；`HasAnimation` / `HasSkin` / `HasSlot` / `HasAttachment` / `TryGetAnimationDuration` / `TryGetBoneLocal*` / `TryGetWorldMatrix` / `TryGetBoneWorldTransform` 在动画器未创建时会按需初始化，其中 `TryGetBoneLocalTransform` 在存在未应用姿态时会先刷新当前帧骨骼变换。
  - 播放与外观（统一提供 `this Thing` 与多通道重载，同时适用 `Pawn` 与非角色直画对象）：`PlaySkeletonAnimation`、`QueueSkeletonAnimation`、`StopSkeletonAnimation`（仅清轨道停播动画，不卸载骨骼）、`GetSkeletonAnimation`、`WaitSkeletonAnimationComplete`、`TriggerSkeletonAction`、`SetSkeletonSkin`、`SetSkeletonOverlaySkin`、`ClearSkeletonOverlaySkin`、`SetSkeletonSlotColor`、`ClearSkeletonSlotColor`、`SetSkeletonColor`、`SetSkeletonTimeScale`、`SetSkeletonAttachment`、`SetSkeletonFlipX`
  - 特效、挂点、朝向与 UI：`SpawnEffect`（支持 `EffectSpawnOptions` 覆写循环/变体/跟随）、`SpawnEffectAttached`（支持绑定任意 `Thing` 及其骨骼挂点）、`TrySetSkeletonEffect`、`ClearSkeletonEffect`、`TryGetBoneWorldPos`、`TryGetBoneWorldTransform`（返回单骨三维位置、旋转、缩放、镜像与局部到世界矩阵）、`TryGetBoneLocalToWorldMatrix`、`BoneLocalToWorld`、`ToSkeletonFacing`、`SetSkeletonFollow`、`SetSkeletonFollowBone`（支持跟随 `Pawn` 或直画 `Thing` 的骨骼）、`ClearSkeletonFollow`、`CreateGraphic`、`RegisterRuntimeAdapter` / `HasRuntimeAdapter`
- **多通道配置规则**：`CompProperties_SkeletonPawn` 与 `CompProperties_SkeletonDirect` 的 `<channel>` 留空时继承 `<skeleton>` 的 `channel`（均留空时默认为 `"body"`）；同时填写 `<skeleton>` 与 `<channel>` 且两者不一致时会在 `ConfigErrors` 报错提示冲突；同实体禁止同通道重复挂载（仅首个主组件生效与存档）。行为脚本内可通过 `BehaviorContext.Channel` 读取当前宿主通道名（特效与 UI 视图为 `null`）。
- **XML Def 配置分组与常用字段**：
  - `SkeletonDefBase`（`SpineSkeletonDef` 与 `SpineEffectDef` 共用）：`<properties>`（`skin`、`idleAnimation`、`loop`（`SpineSkeletonDef` 默认 `true`，`SpineEffectDef` 默认 `false`）、`timeScale`、`skeletonColor`、`slotSettings`）、`<ui>`（`center`、`viewHeight`、`fitMode`、`autoBoundsPadding`、`scale`）、`<physics>`（`worldMotion`、`positionFactor`、`rotationFactor`）、`<meshRender>`（`drawSize`、`drawOffset`、`facingDraw`、`facingRule`、`flipMode`、`ignoreBodyRotation`、`useClipping`、`slotDepth`、`renderQueue`、`writeDepth`、`depthAlphaCutoff`）。`CompProperties_SkeletonDirect.drawOffset` 与 `meshRender.drawOffset` 为叠加关系。
  - `SpineSkeletonDef.pawnRender`（仅 `PawnRenderTree` 生效）：`nodeClass`（默认 `PawnRenderNode_Skeleton`，须具备 4 参构造 `(Pawn, PawnRenderNodeProperties, PawnRenderTree, CompSkeletonPawn)`）、`workerClass`（默认 `PawnRenderNodeWorker_Skeleton`）、`parentTagDef`、`skipFlag`、`rotDrawMode`、`useRottenColor`、`drawData`、`baseLayer`、`skipNodes`。
  - `RenderNodeSkipFlags`（按 Pawn 所有活跃通道**按位 OR** 合并生效；局部通道如 `head` 切勿填 `AllVanilla`，否则会隐藏整个人物全部原版节点）：
    - `Hair` / `Body` / `Apparel` / `AnimalBody` / `Carried` / `Overlays`：分别跳过对应原版节点；
    - `Head`：跳过原版头部及附带的胡子与面部纹身；`HeadBase`：仅跳过原版头底与断头残端，保留胡子与面部纹身；`Beard` / `HeadTattoo`：单独跳过胡子或面部纹身；
    - `AllVanilla`：跳过全部原版角色渲染节点（含上述各项以外的其余原版节点）。
  - `SpineEffectDef` 专有字段：`altitudeLayer`（默认 `MoteOverhead`）、`altitudeOffset`、`fadeInTime`、`solidTime`（默认 `-1`，`< 0` 表示不按固定时长结束）、`fadeOutTime`、`destroyOnComplete`（默认 `true`）、`destroyIfTargetLost`（默认 `true`）、`followTargetFlip`（默认 `true`）、`followTargetRotation`、`realTime`、`ignoreMoteSaturation`（默认 `false`，设为 `true` 时忽略原版 250 Mote 饱和上限）、`antiOverlapFade`、`fadeAlphaCutoff`、`maxSlotDepthSpan`、`yFightingOffsetScalar01`、`soundOnSpawn`。
  - `SubEffecterDef_Skeleton`（继承原版 `SubEffecterDef`）：`effectDef`、`variantId`、`animationName`、`loop`（留空继承 `effectDef`）、`boneName`、`boneChannel`、`followTargetFlip`、`followTargetRotation`、`continuous`（`false` 单次触发，`true` 周期持续生成）。
- **运行时配置模型（`SpriteEvo.Runtime` / `SpriteEvo.Assets`）**：`SkeletonModel` 将配置拆分为只读结构体 `SkeletonInstanceOptions`、`SkeletonMeshRenderOptions` 与 `SkeletonGraphicOptions`；`SkeletonAssetSource`（包含 `AnimationMix` 混合配置，对应 XML `SpineAssetDef.mixes` 中的 `AnimationMixSetting`）与 `SlotTint` 分别承载资产加载键与槽位初始染色。
- **自定义着色器与渲染效果覆写（`SkeletonRenderEffect`）**：支持防内部槽位叠色的 `FrontToBackDepth` 淡出模式、描边/填色、自定义着色器、`_MaskTex` 遮罩纹理（供自定义着色器声明 `_MaskTex` 消费；内置 15 个地图着色器默认未声明 `_MaskTex`）、材质属性回调及 `.AsTransient()` 瞬态标记；内置着色器见 [EvoShaders.xml](../Main/1.7/Defs/EvoShaders.xml)。
- **行为脚本（`SkeletonBehavior`）**：继承后可挂入 `SpineSkeletonDef.behaviors` / `SpineEffectDef.behaviors`，或通过 `SkeletonUtil.RegisterGlobalBehavior` 全局按条件注入（返回 `null` 即跳过）。
- **实验接口**：标记 `[PublicApi(..., ApiStability.Experimental)]` 的调试句柄（`SkeletonHandle`、`SkeletonGraphic.Handle`、`SkeletonUtil.GetActiveHandles`）与 `SpriteEvo.Experimental.dll` 辅助模块处于实验阶段，其余公开 API 默认稳定。

## 6. 快速接入示例

### 6.1 最小 Pawn 替换 XML

自定义 `Def` 在 RimWorld XML 中需使用完整类名（`SpriteEvo.*`）；更多模板（含 `DirectExample.xml` 与 `EffectExample.xml`）见 [Main/Examples](../Main/Examples/)。

```xml
<?xml version="1.0" encoding="utf-8"?>
<Defs>
  <SpriteEvo.SpineAssetDef>
    <defName>MyMod_DemoAsset</defName>
    <!-- 默认 Spine42；Spine 3.8 导出资源须显式填 Spine38 -->
    <runtimeVersion>Spine42</runtimeVersion>
    <assetFolder>Textures/Spine/Demo</assetFolder>
    <atlasFile>demo.atlas.txt</atlasFile>
    <skeletonFile>demo.skel.bytes</skeletonFile>
    <!-- 可选：留空按 .skel/.skel.bytes（true）或 .json/.json.txt（false）后缀自动推断 -->
    <binarySkeleton>true</binarySkeleton>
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

原版 `Human` 已内置空 `body` 与 `head` 通道，运行期可直接调用 `pawn.TrySetSkeleton("MyMod_DemoPawnSkeleton")`，不需要额外编写补丁；**非继承自 `Human` 的自定义种族（如动物、机械体、独立外星种族）或额外自定义通道，必须在目标 `ThingDef` 的 `<comps>` 中显式挂载 `CompProperties_SkeletonPawn`**（不填 `<skeleton>` 即为空通道供运行期动态绑定），否则 `TrySetSkeleton` 会打印一次性告警并返回 `false`：

```xml
<li Class="SpriteEvo.CompProperties_SkeletonPawn">
  <skeleton>MyMod_DemoPawnSkeleton</skeleton>
</li>
```

常见排查：

- **`straightAlphaInput` 填错**：半透明边缘发黑或异常过曝（若 `.atlas` 页头声明了 `pma: true/false`，会按页覆写该字段）。
- **`runtimeVersion` 填错**：加载阶段报错并拦截。
- **朝向未切换**：按槽位前缀或动画前缀分面的模型须在 `meshRender.facingRule` 指定对应规则。

### 6.2 C# 控制与 `SkeletonBehavior`

```csharp
using SpriteEvo;

pawn.PlaySkeletonAnimation("Attack", false);
pawn.QueueSkeletonAnimation("Idle", true);
```

自定义 `SkeletonBehavior` 经 `MemberwiseClone()` 实例化，运行态可变集合字段须在 `OnAttach` 中初始化（完整的动态表情接入参考见 [FacialExpressionExample.cs](../Main/Examples/FacialAnimation/FacialExpressionExample.cs)）：

```csharp
using SpriteEvo.Behaviors;
using SpriteEvo.Threading;
using System.Collections.Generic;
using System.Threading;

public class PeriodicOverlayBehavior : SkeletonBehavior
{
    const int OverlayTrack = 1;

    public float interval = 4f;
    List<string> recentEvents;

    public override void OnAttach(BehaviorContext context)
    {
        recentEvents = [];
        RunLoop(context).Forget();
    }

    async EvoTask RunLoop(BehaviorContext context)
    {
        while (!DetachToken.IsCancellationRequested)
        {
            if (await Delay(interval).SuppressCancellationThrow()) return;
            if (!context.Controller.SetAnimation(OverlayTrack, "OverlayClip", false)) continue;

            using CancellationTokenSource roundCts = CancellationTokenSource.CreateLinkedTokenSource(DetachToken);
            try
            {
                int finished = await EvoTask.WhenAny(
                    WaitComplete(OverlayTrack, "OverlayClip", roundCts.Token),
                    Delay(5f, roundCts.Token));
                if (finished == 1) context.Controller.ClearTrack(OverlayTrack);
            }
            finally
            {
                roundCts.Cancel();
            }
        }
    }
}
```

- **`EvoTask` 线程与异步原语约束**：
  - **`EvoTask` / `EvoTask<T>` / `EvoTaskClock` / `EvoTaskSource` 仅限主线程使用**，底层对象池与等待队列均无锁且非线程安全；**不要在 `async EvoTask` 方法内直接 `await` 会切到后台线程池恢复的 `System.Threading.Tasks.Task`**（例如 `Task.Run(...)` 或 `.ConfigureAwait(false)`），否则后续状态机恢复、对象池回收与 RimWorld / Waylith API 调用会在后台线程发生竞态或崩溃。
  - 取消路径建议配合 `.SuppressCancellationThrow()`（`EvoTask` 返回 `bool isCanceled`，`EvoTask<T>` 返回 `(bool IsCanceled, T Result)`），在不抛出 `OperationCanceledException` 的前提下安全回收状态盒并减少调试器异常中断；非取消异常仍正常抛出。
  - `EvoTask.WhenAny` 与 `EvoTask.WhenAll` 提供 2 参数与 3 参数的无数组重载（适合 `EvoTask.WhenAny(WaitComplete(...), Delay(timeout))` 等高频超时写法）。

### 6.3 跨资产动态借用附件

可将同版本外部 `SpineAssetDef` 中的 `RegionAttachment` 或带权重 `MeshAttachment`（按骨骼名称自动重映射索引）覆盖到当前骨骼槽位；借用期间自动持有外部资产引用防卸载，使用 `SpineAssetDef` 重载时自动参与稀疏存档与变体迁移：

```csharp
using SpriteEvo;

SpineAssetDef eyePack = DefDatabase<SpineAssetDef>.GetNamed("MyMod_ExtraEyes");
pawn.SetSkeletonExternalAttachment("eye_left", eyePack, "default", "eye_left", "crimson_eye");
pawn.ClearSkeletonExternalAttachment("eye_left");
```

### 6.4 自定义非 Thing 3D 场景与实例化合批

对于不挂载 `Thing`/`Pawn` 的场景（如地图虚拟单位、合批粒子或星球 3D 场景），可通过 `SkeletonUtil.TryCreateAnimator` 复用全局资产池创建独立动画器，并配合 `SkeletonDraw` 指定 Waylith 渲染层或 GPU 实例化提交：

```csharp
using RimWorld.Planet;
using SpriteEvo.Rendering;
using SpriteEvo.Runtime;
using SpriteEvo;
using UnityEngine;
using Verse;

if (SkeletonUtil.TryCreateAnimator(myDef, out SkeletonAnimatorBase animator))
{
    animator.Advance(deltaSeconds);
    SkeletonMapMeshes meshes = animator.PrepareMeshes(SkeletonFacing.South, 0f, SkeletonRenderEffect.None);
    SkeletonDraw.Submit(animator, meshes, in worldMatrix, Color.white, SkeletonRenderEffect.None, WorldCameraManager.WorldLayer);
    // 同姿态多实例合批：
    SkeletonDraw.SubmitInstanced(animator, meshes, matrices, count, Color.white, SkeletonRenderEffect.None, 0);
    // 不再使用时显式释放：
    animator.Dispose();
}
```

### 6.5 性能监控与检视器 Perf 页

- 在骨骼检视器顶部切换到 `Perf` 页即可实时查看各阶段耗时（`Advance` / `Geometry` / `MeshUpload` / `MapDraw*`）、上传分段与三角数、材质重绑、头像同步次数、资产池/预解码状态及最重活跃实例列表（点击行直接跳转检视）。
- `SpriteEvo.Profiler.SkeletonPerfStats.Enabled` 默认关闭，仅控制 SpriteEvo 自身采样；检视器 `Perf` 页持有独立的窗口请求位，切离或关闭窗口时仅撤销窗口请求，不覆盖外部代码主动开启的采样。
- 关键热点（`SpriteEvo.MeshUpload`、`SpriteEvo.PawnRenderTree.Prepare`、`SpriteEvo.AtlasUpload`）独立接入原版 `DeepProfiler`（由 RimWorld `Prefs.LogVerbose` 或 Dubs Performance Analyzer 驱动）。
