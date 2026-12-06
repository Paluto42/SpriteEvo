# RimUnity 1.7 接入示例

本目录提供将 SpriteEvo 封装为 RimUnity `MonoBehaviour` / `MeshGraphic` 的实验参考源码，默认不参与 `SpriteEvo.Experimental.csproj` 编译。

## 1. 文件说明

| 文件 | 说明 |
| --- | --- |
| `EvoSkeletonGraphic.cs` | 继承 `RimUnity.UI.MeshGraphic` 的 UGUI 骨骼控件，消费 `SkeletonGraphic.CreateExternal()` 与 `SubmitGeometry<T>` |
| `EvoSkeletonGraphicShaders.cs` | 基于 `RimUnity_UI` 按需派生 8 种 `(BlendMode, PMA)` 带 `_DarkColor` 的 UI 着色器，保留外层 `Mask` / `RectMask2D` |
| `EvoSkeletonBehaviour.cs` | 继承 `RimUnity.MonoBehaviour` 的世界空间宿主，复用全局资产池创建独立动画器，支持直接绘制与 `MeshRenderer` 两种输出 |
| `EvoSkeletonWorldShaders.cs` | 按 `(BlendMode, PMA, HasDarkColor)` 解析对应的 SpriteEvo 地图着色器并包装为 `RimUnity.Shader` |
| `EvoBoneFollower.cs` | 在 `LateUpdate` 中按骨骼仿射矩阵同步子节点变换，用于把粒子或拖尾挂到指定骨骼 |
| `UnityAuthoringStubs.cs` | Unity 制作端空壳占位脚本（`#if !RIMWORLD_1_7`），字段与游戏侧一致 |

## 2. 下游 Mod 软依赖配置

下游 Mod 如需启用 RimUnity 联动，可将所需源码拷贝到独立的 `net10.0` 桥接项目（改用自己的命名空间以免与其他 Mod 撞名），定义编译符号 `RIMWORLD_1_7`，并引用：

- 游戏程序集：`Assembly-CSharp.dll`、`UnityStubs.dll`、`Waylith.dll`
- RimUnity：`RimUnity.Core.dll`、`RimUnity.dll`
- SpriteEvo：`SpriteEvo.dll`

编译产物放在软依赖目录（勿随包分发上述第三方 DLL），并在 `LoadFolders.xml` 中按 `Chezhou.RimUnity` 条件加载：

```xml
<loadFolders>
  <v1.7>
    <li>1.7</li>
    <li IfModActive="Chezhou.RimUnity">SoftRely/1.7/RimUnity</li>
  </v1.7>
</loadFolders>
```

## 3. Unity 制作端绑定

- 将 `UnityAuthoringStubs.cs` 中的三个组件拆分为各自与类名同名的 `.cs` 脚本放入 Unity 工程 `Assets/`（枚举单独保留一份），供 Inspector 填字段与导出 Prefab。
- 若游戏侧更改了组件命名空间或类名，在首次加载 Prefab 前于桥接程序集启动时注册一次映射：

```csharp
RimUnity.Assets.TypeResolver.Register(
    "MyMod.Authoring.EffectSkeleton",
    typeof(MyMod.RimUnity.EvoSkeletonBehaviour));
```

- 如需实例化后再由代码决定骨架，可将 Prefab 根节点默认设为 `active = false` 并留空 `skeletonDefName`，调用 `TrySetSkeleton(...)` 后再 `SetActive(true)`。

## 4. 两种场景与绘制模式

### 4.1 UGUI 面板（`EvoSkeletonGraphic`）

- 挂在 `ScreenSpaceOverlay` `Canvas` 下的 `RectTransform` 节点，配置 `skeletonDefName`、`variantId`、`fitMode`、`clipToRect`、`contentOffset`、`contentScale`。
- 运行期可调用 `TrySetSkeleton(def, pawn, variant)`、`TrySetVariant(variant)`、`Notify_ApparelChanged()`、`TriggerAction(...)`、`ResetAutoBoundsCache()`；关闭 `autoAdvance` 后由外部显式调用 `Advance(deltaSeconds)`。
- 贴图通过 `RimUnity.Texture2D.FromNative(atlas.CoreTexture)` 零拷贝复用；控件销毁时在 `Release()` 中成对释放 `SkeletonGraphic` 与自建材质。

### 4.2 世界空间 Prefab（`EvoSkeletonBehaviour` + `EvoBoneFollower`）

`EvoSkeletonBehaviour` 通过 `renderMode` 切换两种绘制方式：

| 模式 | 实现方式 | 适用场景 |
| --- | --- | --- |
| `DirectWaylith` | 直接调用 `PrepareMeshes` + `SkeletonDraw.Submit` 提交到 `gameObject.layer`，零顶点拷贝 | 常规地图/指定层绘制，追求最低 CPU 开销 |
| `RimUnityMeshRenderer` | 几何变化时写入可复用多子网格 `RimUnity.Mesh`（UV0 图集坐标、Color32 亮色、UV1 归一化暗色），交由 `MeshFilter` + `MeshRenderer` 绘制 | 需要接入 RimUnity Layer Bloom、离屏相机抓取、阴影或自定义 RimUnity Shader |

关键约束：

- **节点独占**：`RimUnityMeshRenderer` 模式下挂在专用空节点；`OnDestroy()` 会自动释放 `SkeletonAnimatorBase`、自建 `Mesh`、材质与动态添加的组件。
- **深度遮罩边界**：`writeDepth` 与 `depthAlphaCutoff` 的独立深度遮罩提交仅在 `DirectWaylith` 模式下生效；`RimUnityMeshRenderer` 模式不提交独立深度遮罩通道。
- **坐标与挂点**：两种模式统一将 Spine `(x, y)` 写入宿主局部 `(x, slotOrder * slotDepth, y)`；`EvoBoneFollower` 挂在子节点上并在 `LateUpdate` 用骨骼完整仿射矩阵变换 `localOffset`（支持镜像与斜切）。
- **时间轴**：`syncRimWorldTime = true` 时按 `Find.TickManager.TicksThisFrame / 60f` 推进（暂停或主菜单为 `0`）；`false` 时改用 `RimUnity.Time.deltaTime`。
