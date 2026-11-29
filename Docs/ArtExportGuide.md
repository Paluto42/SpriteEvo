# Spine 美术制作与导出规范

面向制作 RimWorld Spine 角色与道具资源的美术与 Mod 作者，说明坐标、多朝向命名、皮肤与导出时的实用约定。

## 1. 坐标与缩放

- 保持 Spine 标准 2D 坐标（X 轴左右，Y 轴上下），不要在 Spine 编辑器内预先旋转 90 度。
- 同系列角色保持统一画布尺寸与导出比例，游戏内显示大小统一通过 `SpineAssetDef.scale`（常规 `0.01`）与 `meshRender.drawSize` 调整，不要为单套服装修改根骨骼缩放。
- 导出图集时核对 Alpha 模式：默认预乘 Alpha（PMA）对应 XML `straightAlphaInput=false`，直通 Alpha 填 `true`。若 `.atlas` 页头包含 `pma: true` 或 `pma: false` 字段，Spine 3.8 与 4.2 加载器均会按页覆写该设定。

## 2. 骨骼与槽位命名

- 至少保留 1 根无父骨骼的根骨骼作为第 0 号骨骼（常规命名为 `root`）；如需武器、特效或道具挂点，建议固定常用骨骼名（如 `body`、`head`、`face`、`hand_l`、`hand_r`、`weapon_l`、`weapon_r`），发布后避免改名。
- 槽位绘制顺序（Draw Order）按从后到前固定排列；服装与表情槽位保持稳定位置，不依赖材质顺序控制遮挡。

## 3. 多朝向美术组织方式

SpriteEvo 支持三种多朝向资源组织方式，按美术结构选择对应的 XML 配置：

1. **多份 `.skel` 分朝向切面**：
   - 将正、背、侧拆为独立 `.skel`，在 `SpineSkeletonDef.facingAssets` 中按 `north` / `east` / `south` / `west` 分别指定；当需要为同一角色或道具提供多套可切换外观模型时，也可在同一 Def 中配置 `<variants>`（`SkeletonModelVariant`）。

2. **单骨架按槽位或骨骼过滤分面**（配合 `SpriteEvo_FacingSlotFSB` / `SpriteEvo_FacingSlotNESW`）：
   - 三向镜像（`FSB`）：`F_` 正面（South）、`B_` 背面（North）、`S_` 侧面（East，West 自动水平镜像）。
   - 四向不镜像（`NESW`）：`N_`、`E_`、`S_`、`W_` 分别对应四个朝向。
   - 不带朝向前缀的公共槽位（如阴影、特效）在所有朝向都可见。
   - 如需按整条骨骼分支统一控制显隐，可在自定义 `SpineFacingRuleDef` 的 `slotRules` 中设置 `<matchBone>true</matchBone>`（`SlotFacingPatternRule.matchBone`），沿所属骨骼向上匹配父骨骼链。

3. **单骨架按动画名前缀分面**（配合 `SpriteEvo_FacingAnimFSB` / `SpriteEvo_FacingAnimNESW`）：
   - 动画按 `F_Idle` / `B_Idle` / `S_Idle`（或 `N_` / `E_` / `S_` / `W_`）命名，代码里统一播放逻辑名 `Idle`。

## 4. 皮肤与表情动画

- 建议保留名为 `default` 的基础皮肤，保证未穿服装或缺少可选外观时仍可正常绘制。
- 换装与表情皮肤推荐使用分组命名（如 `apparel/jacket`、`face/happy`），皮肤内只替换对应槽位附件，避免修改公共骨骼位置或打乱身体基础 Draw Order。
- 在高编号轨道叠加局部动作（如面部表情、眨眼、口型或上半身辅助动作）时，仅对局部相关骨骼与槽位打关键帧，不要写入 `root` 或身体主骨骼关键帧，以免覆盖 0 号主轨动作；非循环短动画结束后应回到初始姿态。

## 5. 合批与导出检查

减少不必要 Draw Call 的建议：

- 仅当绘制顺序上连续相邻的槽位共用同一张图集纹理、同一混合模式（`BlendMode`）且同为预乘或直通 Alpha 状态时，才会合并为同一个材质渲染段。
- 角色身体与常用部件尽量合在同一张图集页，相邻槽位尽量共用材质。
- 避免在普通服装之间穿插 Clipping 裁剪槽，或将 Additive / Multiply 等混合模式穿插到普通槽位中间。

导出前核对：

- [ ] Spine 导出版本与 `SpineAssetDef.runtimeVersion` 一致（`Spine38` 或 `Spine42`）。
- [ ] 第 0 号根骨骼存在且无父骨骼。
- [ ] `.skel` / `.json`、`.atlas` 与 `.png` 文件名及 `binarySkeleton`、`straightAlphaInput` 配置匹配（或 `.atlas` 页头 `pma` 标志正确）。
- [ ] 朝向前缀或 `facingAssets` 与 `meshRender.facingRule` 对应（使用 `<variants>` 时，未单独填写 `<asset>` 的变体默认继承顶层 `<asset>` 与 `<facingAssets>`）。
- [ ] 叠加表情与眨眼动画未误改身体主骨骼。
- [ ] 角色在肖像、倒地及四个朝向下均显示正常。
