# 第三方版权声明 / Third-Party Notices

## Spine 3.8 Runtime (`spine-csharp`)

`Source/Spine38`（对应发布程序集 `1.7/Assemblies/Spine38.dll`）包含 Esoteric Software LLC 的 Spine 3.8 Runtime（`spine-csharp`），保留其独立许可，并非 CC BY-NC-SA 4.0。为与 Spine 4.2 同进程共存，已将其 C# 命名空间调整为 `Spine38`；其 `AssemblyInfo.cs` 中的 2016 年份为上游文件原样保留。

`Source/Spine38` (compiled into `1.7/Assemblies/Spine38.dll`) contains Esoteric Software LLC's Spine 3.8 Runtime (`spine-csharp`) under its own license, not CC BY-NC-SA 4.0. Its C# namespace has been adjusted to `Spine38` for side-by-side coexistence with Spine 4.2; the 2016 year in `AssemblyInfo.cs` is preserved verbatim from upstream.

- Copyright (c) 2013-2020, Esoteric Software LLC
- 完整许可 / Full license: [Spine38-LICENSE.txt](Spine38-LICENSE.txt)
- 上游致谢 / Upstream attribution: `OrderedDictionary.cs` 保留原上游致谢 Travis Parks (`jehugaleahsa/truncon.collections.OrderedDictionary`)。

## Spine 4.2 Runtime (`spine-csharp`)

`Source/Spine42`（对应发布程序集 `1.7/Assemblies/Spine42.dll`）包含 Esoteric Software LLC 的 Spine 4.2 Runtime（`spine-csharp`），保留其独立许可，并非 CC BY-NC-SA 4.0。

`Source/Spine42` (compiled into `1.7/Assemblies/Spine42.dll`) contains Esoteric Software LLC's Spine 4.2 Runtime (`spine-csharp`) under its own license, not CC BY-NC-SA 4.0.

- Copyright (c) 2013-2025, Esoteric Software LLC
- 完整许可 / Full license: [Spine42-LICENSE.txt](Spine42-LICENSE.txt)

## Embedded Third-Party Components in Both Spine Runtimes

以下两项随上游 `spine-csharp` 一并包含并编译进 `1.7/Assemblies/Spine38.dll` 与 `1.7/Assemblies/Spine42.dll`：

The following two components are included upstream in `spine-csharp` and compiled into both `1.7/Assemblies/Spine38.dll` and `1.7/Assemblies/Spine42.dll`:

- **ExposedList**（`ExposedList.cs`）：Copyright (C) 2004-2005 Novell, Inc；Copyright (C) 2005 David Waite（MIT 许可 / MIT License）— 完整声明 / Full notice: [ExposedList-LICENSE.txt](ExposedList-LICENSE.txt)
- **SharpJson**（`Json.cs`）：Copyright (c) 2016 Adriano Tinoco d'Oliveira Rezende，基于 Patrick van Bergen 的 JSON 解析器（MIT 许可 / MIT License）— 完整声明 / Full notice: [SharpJson-LICENSE.txt](SharpJson-LICENSE.txt)

---

**Spine 许可提示 / Spine License Notice**：依据 Esoteric Software 的 Spine Runtimes License Agreement，集成、修改或分发包含 Spine Runtimes 的衍生软件须遵守 [Spine Editor License Agreement 第 2 条](https://esotericsoftware.com/spine-editor-license) 或要求各使用者自行持有有效的 Spine 编辑器许可，且任何形式的再分发均须随附上述许可与版权声明。

Pursuant to the Spine Runtimes License Agreement, integrating, modifying, or redistributing derivative software containing the Spine Runtimes is subject to [Section 2 of the Spine Editor License Agreement](https://esotericsoftware.com/spine-editor-license) or requires each user to hold a valid Spine Editor license, and any redistribution must include the license and copyright notices above.

---

`Source/SpriteEvo.Base`、`Source/SpriteEvo.Core`、`Source/SpriteEvo`、`Source/SpriteEvo.Experimental` 及由 `Source/Spine38.Waylith`、`Source/Spine42.Waylith` 编译的 `Source/Shared` 适配代码为 SpriteEvo 原创实现（Copyright (c) 2025-2026 Paluto22），采用根目录 [CC BY-NC-SA 4.0](../../LICENSE) 许可；仅声明外部前置依赖的独立 Mod 不受 NC/SA 约束。

The framework code under `Source/SpriteEvo.Base`, `Source/SpriteEvo.Core`, `Source/SpriteEvo`, `Source/SpriteEvo.Experimental`, and the shared adapter code under `Source/Shared` (built by `Source/Spine38.Waylith` and `Source/Spine42.Waylith`) are original SpriteEvo code (Copyright (c) 2025-2026 Paluto22) licensed under [CC BY-NC-SA 4.0](../../LICENSE); independent mods that merely declare SpriteEvo as an external dependency are not restricted by the NC/SA terms.
