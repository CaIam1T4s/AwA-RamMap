# AwA-RamMap 项目约定

适用于本仓库所有目录。面向用户的回复和项目文档使用简体中文，代码标识符及技术名称保留英文。

## 开发约束

- 目标是轻量的 Windows x64 内存分析与管理工具，功能参考 Sysinternals RAMMap。
- 使用 .NET 10、纯 C#、AwAUI 和 AwAUI.Arc，保持 Native AOT 兼容。避免引入不必要的依赖。
- 优先使用 Arc 控件，尽可能保留 Arc / AwAUI 原生样式和行为，包括滚动、分隔线、拖动、排序与动效。AwAUI 基础节点仅用于布局与内容承载，不自行模拟已有控件的交互。仅在确认原生能力不足时做最小适配，并记录原因和验证方法。
- 所有窗口默认使用 Arc 紧凑主题。支持独立密度或尺寸的控件优先显式指定 `Compact` 或 `Small`，例如 `TableDensity.Compact`、`ControlSize.Small`。
- Arc 控件跟随全局 `HalfCorners()` 半圆角预设，自定义容器使用 `6–8px`，小型色标使用 `2px`，不要单独设置大圆角或胶囊样式。
- UI 入口见 `src/AwA.RamMap/Program.cs`，框架接入与升级步骤见 `docs/ui.md`。依赖变更时同步检查 Debug 的 `packages.debug.lock.json` 和 Release 的 `packages.lock.json`，不要手工修改锁文件。
- Windows 内存采集与界面渲染分离，不在 UI 线程执行耗时枚举。只读查询不得隐式触发清理或提权；影响系统内存状态的操作须由用户明确触发。

## 验证

- 代码修改后在仓库根目录执行 `dotnet restore --locked-mode`、`dotnet build --no-restore`，并运行相关测试。
- 涉及依赖、UI 启动、系统互操作或 AOT 兼容性的修改，另执行 `dotnet publish src/AwA.RamMap -c Release -r win-x64 -p:RestoreLockedMode=true`，启动原生程序验证相关行为。
- 纯文档修改检查内容、链接及 `git diff --cached --check` 即可。无法执行的验证需在交付时说明。

## Git 提交

- 每完成一个独立修改范围并验证后，立即创建一个本地 commit，不等多个范围积累后再提交。与该范围直接相关的代码、测试和文档一并提交。
- 提交前检查 `git status` 和暂存差异，只暂存本次范围内的改动，不夹带用户的其他修改、构建产物或临时文件。未经要求不推送远端。
- 提交标题格式：`<行为>(修改范围): <中文markdown commit信息>`。行为使用 `feat`、`fix`、`refactor`、`perf`、`test`、`docs`、`build`、`chore` 等英文动词或约定类型，范围使用简短模块名。冒号后留一个空格，用简体中文概括变更，技术标识符可用 Markdown 反引号标注。
- 示例：``feat(memory): 使用 `GlobalMemoryStatusEx` 采集物理内存用量``。
- 提交后检查工作区状态，交付时列出提交短哈希和验证结果。
