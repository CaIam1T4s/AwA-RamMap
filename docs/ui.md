# AwAUI 与 Arc 接入

## 依赖清单

直接依赖在 [AwA.RamMap.csproj](../src/AwA.RamMap/AwA.RamMap.csproj) 中声明，完整解析结果见 [packages.lock.json](../src/AwA.RamMap/packages.lock.json)。使用 NuGet.org，无需另外克隆框架源码。

| 包 | 版本 | 用途 |
| --- | --- | --- |
| [AwAUI](https://www.nuget.org/packages/AwAUI/0.2.26) | 0.2.26 | UI 树、布局、文本、软件渲染和基础控件 |
| [AwAUI.Desktop.Windows](https://www.nuget.org/packages/AwAUI.Desktop.Windows/0.2.26) | 0.2.26 | 桌面生命周期、Windows 后端注册与 Win32 窗口 |
| [AwAUI.DevTools](https://www.nuget.org/packages/AwAUI.DevTools/0.2.26) | 0.2.26 | 仅 Debug，按 F12 打开独立的元素检查窗口 |
| [AwAUI.Arc.Themes.Corners](https://www.nuget.org/packages/AwAUI.Arc.Themes.Corners/0.1.17) | 0.1.17 | 全局使用官方 `HalfCorners()`（默认半径的 50%），自定义容器使用 6–8px，色标使用 2px |
| [AwAUI.Arc](https://www.nuget.org/packages/AwAUI.Arc/0.1.17) | 0.1.17 | 聚合 Core、Primitives、Tables、Charts、Extras，C# 命名空间为 `AwA.Arc` |

## GitHub Actions 架构探测

`.github/workflows/build.yml` 在 `windows-2025` 上执行锁定还原、Debug 构建、离线回归和 `win-x64` Native AOT 发布；在 `windows-11-arm` 上执行 `win-arm64` 编译探测。ARM64 runner 只验证项目入口、UI 和纯 C# 代码能够编译，不执行 `NtQuerySystemInformation`、物理页采集或其他内部 ABI 路径。GitHub 提供 runner 不等于本项目已经支持该平台，真实 Windows 版本、内存布局和 ABI 仍需单独验证。

## 窗口与控件

[Program.cs](../src/AwA.RamMap/Program.cs) 负责应用启动，[MainView.cs](../src/AwA.RamMap/MainView.cs) 负责主窗口布局和交互：

1. `Program.Main` 在 STA 线程启动 `AwAppBuilder`，使用 Windows 平台包自动注册的后端、软件渲染和默认文字引擎。
2. `RamMapApplication.Initialize` 注册 Arc 控件和主题，在创建窗口前通过 `ArcTheme.Apply` 设置全局 `Compact` 密度。按钮显式使用 `ControlSize.Small`，表格使用 `TableDensity.Compact`，无独立尺寸选项的控件跟随主题。
3. `MainView.OnMount` 在组件挂载后调用 `ArcTheme.Attach(Root!)`。同一根节点下的子组件无需重复绑定主题。
4. `Build()` 组合 `DropdownMenu`、`Tabs`、`Table` 和底部操作区。[MemoryPage.cs](../src/AwA.RamMap/MemoryPage.cs) 定义页签、表头和排序逻辑。切换页签复用最近一次采集，首次进入实时文件页时例外。

## 标题栏与主题

窗口使用 `WindowDecorations.None` 关闭系统标题栏，仅显示紧凑的 Arc `TitleBar`。非最大化时保留 5 个逻辑像素的边缘缩放区。`ThemeSwitcher` 放在 `Actions` 中，位于最小化按钮左侧。系统按钮跟随 Arc 小号控件高度，标题栏上、下、右侧均保留 4px 内边距，底部操作区使用 6px 内边距。标题栏根据实际控件边界划分拖动区和按钮区，窗口状态变化时同步最大化/还原图标。

应用启动默认使用浅色，点击标题栏的太阳/月亮按钮切换当前会话的主题。新增视图优先使用 `bg-surface`、`text-secondary`、`border-border` 等主题类，避免硬编码浅色背景与文字颜色。Arc `Table` 使用 AwAUI 原生 `ScrollbarStyle.Overlay`，不指定滚动槽、宽度或颜色。半透明滑块浮在表体上方，悬停或拖动时展宽，空闲后淡出。

## 窗口自动回归

[Run.ps1](../tests/UI/Run.ps1) 使用 `UiRegression=true` 独立构建 Debug 测试程序，产物在 `bin/UiRegression`，不覆盖常规 Debug 或 Release。只在此构建中编入 [UiRegression.cs](../tests/UI/UiRegression.cs)，跳过 `UserSettings` 的注册表读写。用 [UiFixtures.cs](../tests/PhysicalPages/UiFixtures.cs) 生成有地址空洞的 800 页 `.awaram` 和独立的 12 页 `.rmp`，脚本退出时删除临时目录。测试不移动鼠标，不用系统级输入注入。

- 在实际窗口通过 `PostMessageW` 点击 Arc 页签、列头、选择按钮、树节点和分页控件，发送字符、F3 和滚轮消息。按窗口 DPI 换算坐标；用 `SetWindowPos` 依次缩放至 560 × 520、1280 × 900、1120 × 796。在 UI 线程检查表头与行的列宽、表体与容器底边、分页边界及末行 ID。每步须连续两次满足断言。
- 文件树检查 600 页分三组、首组和尾组的末行、从第三组切到另一个文件再返回及上一组。切换文件先清空当前分页索引，恢复分支时读取该路径的旧组号，再写回新状态，避免串页。
- 校验 PID 降序、筛选后 F3、单选与多选、物理页查找跨组循环，以及同窗口重新打开快照后旧数据不残留。物理页查询、反向导航和第二份快照走应用内部处理函数，不自动操作系统文件对话框。此套件检查布局与状态，不做逐像素比对。
- 每步超时 10 秒，脚本等待窗口进程最多 120 秒。CI 仅上传 JSON，保留七天。若托管机无法创建可用桌面窗口，作业会失败而非跳过；可用同一脚本在交互式 Windows 桌面复现。

### 表格性能回归

参考 [AwAUI 高性能组件指南](https://awaui.com/docs/concepts/high-performance-components.md?locale=zh-CN)，保留当前版本的 Arc 虚拟化、动效和 `ReactiveOffsetX` 联动，不在 `Build()` 中订阅滚动。查找只缓存最近的行数组、查询和有效排序；替换数据时必须换行数组，不能就地修改单元格。选中 ID 仅在行集或选择变化后校验，复制时才收集完整行。布局测量共享一次表头查找，按整数比较列宽，复用最小宽度样式，但仍检查滚动后新增的虚拟行。

物理页查找在同组内只更新选中位置，跨组或改变筛选、排序、显示单位才重建行。内存池先按四字节标签统计，再为显示分组生成文本。快照进度按本次操作的阶段和百分比去掉连续重复通知，阶段切换即使百分比不变也要显示。

窗口回归 `steady:table` 在筛选并全选 10 条进程后预热 5 次，再用 `GC.GetAllocatedBytesForCurrentThread` 计量 100 次重复查找、多选校验和布局测量。`ui.json` 的 `steadyBytesPerCall` 是各方法单次平均分配，超过 128 字节即失败。此预算不含首次排序、窗口渲染和测试调度，不代表整帧开销。

## 窗口尺寸与表格

表格的 `viewport.Container` 必须作为页面纵向布局的直接子项，与工具栏和分页并列。Arc `ContextMenu` 的触发层按内容定高，因此只能放在测量容器内部；反过来会让上一次的 `Table.MaxHeight` 决定下一次测量值，缩窗后分页会覆盖末行。多选时跳过 `arc-table-select-all` 所在的首列，单独扣除它的宽度，不把复选框或自动分配的列宽写成用户拖动值。

回归时在每个页签依次设为 560 × 520、1280 × 900、1120 × 796，缩小时滚到底，检查最后一行、表头对齐、横向滚动条与分页边界。放大后短表允许留空，但表框应撑满剩余区域；进程页再开多选重复缩放。物理页用本组最后一个 PFN 验证，不能仅凭窗口响应或滚动条位置判定通过。

启动尺寸为 1120 × 796，最小尺寸为 560 × 520（逻辑像素）。所有窗口宽度使用相同的菜单内边距、页签间距、内容区外边距和概览内边距，不再按宽度切换布局。标题栏、菜单、搜索框、概览图例、分页栏和底栏不参与压缩，剩余空间由表格使用。表格始终使用官方 `TableDensity.Compact`，不覆盖字体、行高和单元格内边距。

窗口尺寸和位置、上次页签、各表列宽、隐藏列、排序及 MiB/GiB 单位选择和物理页全局排序写入 `HKCU\Software\AwA-RamMap` 的 `UserSettings`。列宽在窗口布局和关闭时从 Arc 表头测量，重启后作为 `TableColumn.Width` 初始值，拖动仍由 Arc `Table` 处理。普通表格使用 Arc `SortChanged` 保存排序键和方向。隐藏列通过 Arc `Checkbox` 配置并缓存当前可见列定义；至少保留一列，隐藏当前排序列时清除该表排序。恢复旧窗口位置时，若与所有屏幕工作区交集不足 64×48 逻辑像素，则移入主屏幕可见区域。「设置 → 切换到 GiB/MiB」在后台按当前快照重新生成所有统计行，不重新采集系统数据；物理页过滤、排序和当前分页保持不变。页面列头保留稳定内部键，仅切换 `MiB`/`GiB` 显示标题。最大化状态不覆盖上次正常窗口尺寸和位置。页签切换前先保存旧页列宽；变更用途统计视图也单独保存对应列宽。窗口尺寸限制为 560–4096px，列宽限制为 40–4096px，读取无效值使用默认布局；普通权限读取失败不影响启动。验证两种窗口尺寸、不同页签和宽表列宽跨重启恢复，且 560×520 窗口可横向滚动。

内容区使用 Arc `Card`，外层布局节点保留固定外边距。进程和文件筛选共用 `SearchField` 的清除按钮和 `Badge` 计数。有物理页数据时，`SegmentedControl` 切换常规指标和用途统计。物理页用 `Pagination` 和小号 `NumberField` 导航，组号从 1 开始；`SiblingCount = 0` 为六位数组号和跳转框留出空间。升级后在最小窗口验证搜索清除、视图切换及首尾和中间组跳转。普通表格和文件摘要由 Arc `ContextMenu` 提供右键复制当前行、当前可见表格和完整路径；复制内容使用制表符分列和换行分行，完整路径优先取当前行路径；本地完整路径可用同一菜单打开 Explorer 并选中文件，`\\Device\` 路径和无效路径不启用该动作。表格左键选中后再打开菜单，未选中行时复制当前行项保持禁用。普通表格工具栏的“多选”启用 Arc `TableSelectionMode.Multiple`，复制菜单按当前显示顺序输出所有选中行；物理页分页表保留单选和跳转行为。普通表格按页面分别保存多选 ID，筛选或重建表格时移除不可见 ID，切换快照时清空全部多选状态。

窗口快捷键使用 `Root.Input.PreviewKeyDown`，卸载时取消订阅。`F5` 仅刷新实时视图。`Ctrl+F` 在进程、文件摘要、物理页、使用统计、优先级、物理范围及文件进程明细表定位查找框。普通 Arc `Table` 由 `TableSearch` 匹配行标识和单元格文本，沿用当前排序顺序；上一项／下一项、F3/Shift+F3 循环选中匹配行并调用 `Table.ScrollToRow`。进程和文件摘要继续使用各自筛选框，筛选后的行参与导航。文件摘要按路径自然顺序显示，文件进程明细按进程名称和 PID 自然顺序显示。文件状态树继续使用 Arc `TreeTable` 的原生展开；按文件路径保存展开节点，切换页签或从物理页反查后恢复，同一进程切换到另一份快照时清除旧节点。

物理页查找按筛选与全局排序后的页序循环；首次查找选中首项，跨 256 行分页时调用 Arc `Pagination` 更新组并用 `Table.ScrollToRow` 滚动。用途 × 状态统计表里的非零合计与状态单元格由 Arc `Button` 承载，点击后按对应用途和状态跳转到物理页。物理页表也使用 Arc `ContextMenu`，按当前分页和排序复制已选页的可见列。根窗口快捷键 `Ctrl+C` 复用同一复制逻辑；Windows 剪贴板被占用时按递增间隔重试。表格重建后用稳定行 ID 恢复选中记录，找不到原记录才清除选择。文件树状态按路径保存展开节点、当前状态分支和分页组，恢复时先校验节点仍存在。

离线测试 `SearchCursor` 的跨组边界、首尾循环、空结果和 MiB/GiB 换算。可运行 `dotnet run --project tests/PhysicalPages -- --write-ui-sample <输出.awaram>` 生成 600 页、跨两个不连续物理范围的测试快照。实机以 Win32 消息定向交互验证当前表格查找、高亮、F3 循环、跨组滚动和统计单元格跳转；测试不调用指针移动或全局鼠标输入 API。

表格使用 Arc `Table`，外层内容区不滚动。参考 [Arc Gallery 的 Table 示例](https://github.com/AwAUI/AwA.Arc/blob/main/samples/AwA.Arc.Gallery/Demos/Components/TableDemo.cs)，点击表头文字排序，拖动表头右边缘调整列宽，刷新当前页保留调整。表头列宽手柄与表体行列分隔线均使用 Arc 原生样式。Arc 0.1.17 的空手柄在此布局下实测高度为零，仅用 `--arc-control-sm` 补足最小命中高度。只有表头支持拖动调宽，表体行间线不处理拖动。窄窗口下拖动表格底部滚动条查看右侧列。

[TableViewport.cs](../src/AwA.RamMap/TableViewport.cs) 在 `LayoutCompleted` 时测量表格可用区域。Arc 默认外层横向滚动会把宽表的纵向滑块推到最后一列，因此仅调整溢出容器：由 `arc-table-body` 同时处理横向和纵向滚动，行可超宽，表头和表体都保持视口宽度。AwAUI 0.2.26 的 `Scrolled` 在帧末派发，不能用来同步当前帧的表头。使用 `Reactive.Effect` 订阅 `ReactiveOffsetX`，在绘制前更新表头位置，换表及卸载时释放绑定。窗口尺寸变化时，在各列最小宽度上均摊余量，末列用 Arc 弹性布局填充剩余空间。这样拖动中间列时左侧列不会反向缩放，Arc 自身记录的手动列宽优先于初始值。已调整的列按实际宽度参与横向滚动范围计算。升级 Arc 后应在 960 × 540 和 560 × 520 下检查列对齐、拖动、刷新和最右列的可见性，并确认 `data-slot`、`flex-1` 未变化。固定宽度调整窗口高度，检查滚动条出现前后列边界不动；在宽表中连续横向滚动或拖动滑块，检查表头和行的同列边界在移动过程中始终对齐，纵向滑块在滚动时始终位于视口右侧。

## 渲染与性能

使用软件渲染和 `ArcMotionLevel.Reduced`，避免主题切换时捕获整个窗口并逐帧绘制遮罩。表格单独设置 `MotionLevelOverride = ArcMotionLevel.Full`，启用 Arc 内置排序指示器和行重排动画。列定义按页复用，只在成功采集新快照时替换行集合。

评估性能时在相同窗口大小下重复同一操作，分别记录是否打开 DevTools、帧间隔和渲染耗时。AwAUI 按需绘制，空闲时无需持续刷新。请用 Release 原生程序复核实际交互。

## 数据视图

`MainView.RunAsync` 串行处理刷新、打开、保存、物理页采集和清理。刷新和打开使用 `CancellationTokenSource`，右下角进度 Toast 提供「取消」动作；取消只在后台阶段边界生效，系统采集或原子写入已开始时不强行终止，完成后丢弃结果并保留原视图。`.awaram` 和 `.RMP` 的打开、保存、导出会通过同一个 Toast 更新阶段和百分比；百分比只基于已知的元数据、物理页块或输出记录，不表示系统采集的内部进度。执行期间刷新按钮使用 `IsLoading` 并禁用。操作提示统一使用右下角的 `ToastStack`，不替换底栏数据来源。结束或取消时仅移除该操作的进度提示；保存和清理成功提示自动消失，错误提示设置 `DurationMs = 0`，切换页签、刷新或等待超过 5 秒后仍保留，直至用户手动关闭。帮助菜单通过 `Dialog` 显示关于信息。后台调用 [MemorySnapshot.Capture](../src/AwA.RamMap/MemorySnapshot.cs) 或读取文件后，使用同一个 `SnapshotTables.FromSnapshot` 构建各页数据。UI 调度器一次性替换数据，取消或失败时保留上次结果。

[RamMapImport.cs](../src/AwA.RamMap/RamMapImport.cs) 只读导入经 RAMMap 1.62 和 1.64 实测的 amd64 XML 1.0 布局。通过 `XmlReader` 禁用 DTD 和外部解析，分批解码 `PfnDatabase`，核对范围、页号、8 个状态、16 个原始用途及 128 个交叉计数。原始用途校验后，界面将已清零和空闲页归入未使用（Unused）。解析并校验每个进程的 `PFNs` 列表（四字节页号、去重和范围），官方列表是跳过物理地址空洞的压缩物理范围索引；导入器按 `PhysRanges` 将其展开为本项目全局页索引，并与 `PfnDatabase` 归属交叉校验，冲突或越界即拒绝快照，不做猜测关联。只使用文件中的归属与大池记录，不保留对象键、内核指针或重复 PFN 索引。另存 `.awaram` 保留导入标识和原文件修改时间。可用 `dotnet run --project tests/PhysicalPages -- <本地样本.rmp>` 核对页数和解析覆盖率，不提交真实样本。

[RamMapExport.cs](../src/AwA.RamMap/RamMapExport.cs) 输出与导入器共用的 RAMMap amd64 XML 1.0 格式。范围、逐页分类、进程名和已保存文件路径均来自当前快照；已清零和空闲页按 1.62 实测写入用途 12，状态分别为 0、1；文件对象键是本次导出的临时键，低两位保留给标志；无路径的对象保留关联但不生成路径，同路径不同对象仍有独立编号。进程 `PFNs` 只导出活动私有页，按物理范围拼接后的零基页索引编码，PoolInfo 有原始记录时按原样写入，否则写入空表，不构造逐页内核地址。导出后用 `RamMapImport.Open()` 回读并核对页数、用途/状态计数和进程 PFN 明细。进程 PFN 展开使用范围起点预计算和二分定位，跨物理空洞不会逐范围线性扫描。官方程序能读取此格式，但只有本项目记录过的字段可恢复。保留原始 `UseCounts` 和 `PageUseCounts` 供校验；导出前重新核对 8 个状态、16 个用途、128 个交叉计数及物理页总数，任一行列合计不一致即拒绝生成文件；实时和离线的用途表、总计、分布条及跳转均使用逐页分类。Zero、Free 是未使用行的两个独立状态，Standby 是备用状态，不是用途。

[SnapshotFile.cs](../src/AwA.RamMap/SnapshotFile.cs) 以 `AwA-RamMap` 加版本字节 2 为文件头，随后为小端长度及 `System.Text.Json` 源生成的元数据（最多 64 MiB）、列数和各数据列。文件上限 4 GiB。保存使用当前快照，不重新采集；写入同目录临时文件后再替换目标。打开文件时校验版本、页大小、指标范围、优先级数组和行标识。文件菜单的「快照信息」对话框显示来源、采集时间、RMP XML 版本、架构、物理页数和当前支持范围，以及物理页状态、文件映射状态、工作集状态和离线缺失字段；导入错误区分应用、版本、架构、截断和归属冲突，不以当前机器数据填补未知项。使用 `Window.StorageProvider` 显示原生文件选择器。

- `GetPerformanceInfo` 返回以页为单位的物理内存、缓存、内核池和提交计数。已用量按总量减可用量计算。各指标有重叠，不能对表格逐行求和。
- `Process.GetProcesses()` 提供工作集和私有提交等计数。工作集包含共享页，私有提交不等于私有物理内存。跳过 PID 0 及读取期间退出的进程。
- `NtQuerySystemInformation(SystemMemoryListInformation)` 使用 Windows 内部布局。返回长度不匹配或查询失败时，省略不可用的页面计数，优先级页报告原因。多次 API 调用不是原子采样，页数可能有少量变化。分布条以 `GetPerformanceInfo` 的已用/可用比例为准，在可用区按备用、已清零、空闲的实际计数比例分色。缺少列表数据时回退到两段显示。
- 物理范围读取 `HKLM\HARDWARE\RESOURCEMAP\System Resources\Physical Memory` 的 `.Translated`，按 x64 资源描述符解析。地址末端包含在范围内。读取失败不影响其他视图。

## 物理页与用途统计

RAMMap 1.62 amd64 实测：私有页和页表页的 `UniqueProcessKey` 均可关联进程。仅接受非零且唯一匹配的键，页表按所有状态累计，不把其引用解码为用户虚拟地址。点击进程行查看私有页，点击页表单元格查看该进程的页表页；PID 查找同时覆盖两类。验证时对同一 RMP 按 PID 核对 Page Table，未归属页表只计入用途统计，不分摊。

启动、刷新、清理后刷新和返回实时视图均通过 `MemorySnapshot.Capture` 在后台自动查询物理页。[MemoryPrivileges.cs](../src/AwA.RamMap/MemoryPrivileges.cs) 只在查询期间为临时令牌启用已有的 `SeProfileSingleProcessPrivilege` 和 `SeDebugPrivilege`，不另行请求提升。逐页查询失败时显示错误 Toast，并保留本次常规数据，不沿用旧页。打开快照只读取文件，不补采本机物理页。

[PhysicalPages.cs](../src/AwA.RamMap/PhysicalPages.cs) 校验物理范围顺序、对齐和总页数后；累计页数在加法前执行 1 TiB 上限检查，拒绝溢出或伪造的超大范围后，按每批最多 8192 页调用 `NtQuerySystemInformation(SystemSuperfetchInformation)` 的 `SuperfetchPfnQuery`。布局参考 phnt 的 [ntpfapi.h](https://github.com/winsiderss/phnt/blob/master/ntpfapi.h) 和 [ntmmapi.h](https://github.com/winsiderss/phnt/blob/master/ntmmapi.h)。这是非公开 ABI，Windows 版本和安全策略可能影响结果。已清零页和空闲页按未使用统计。

[PhysicalPageMap.cs](../src/AwA.RamMap/PhysicalPageMap.cs) 按列存储每页 1 字节分类、1 字节属性、2 字节归属索引和 6 字节可选位置列。物理页表另显示可可靠关联的 `Session` 和 `Private` 类型：私有页的会话来自所属进程，文件映射页显示 `Private=否`，内核及未知用途显示「—」。位置列按用途保存 `FILEOFFSET_INFORMATION.Offset`（页单位）、对齐的用户虚拟页号或大池分配的四字节标签。[PoolTags.cs](../src/AwA.RamMap/PoolTags.cs) 只在解码期间按 `SystemBigPoolInformation` 范围匹配，冲突、非打印标签或查询失败则显示未知。内存池页顶部同时显示 PoolInfo 原始记录数、有效/无效记录数、重叠记录数和索引范围数；物理页只按可靠标签关联，不把重叠记录或标签相同记录推断为单条分配。属性包含备用页优先级和映射页的映像标记。[PageOwners.cs](../src/AwA.RamMap/PageOwners.cs) 使用 `SuperfetchPrivSourceQuery` 关联私有页与进程表；映射页按文件对象在快照内编号。两个索引空间独立，各支持 65,535 个编号。无法解析或超出容量时索引为 0，界面显示「—」。不把内核指针、原始对象键或页内容写入快照。

[FileInfoStatus.cs](../src/AwA.RamMap/FileInfoStatus.cs) 检测 `\\?\GLOBALROOT\Device\FileInfo` 设备，GUI 在「设置 → FileInfo 路径驱动状态」显示错误码和服务管理器入口。应用不自动安装、启用或修改 FileInfo 服务。

[PageFileNames.cs](../src/AwA.RamMap/PageFileNames.cs) 通过 `FileInfo` 只读查询文件名，结构参考 [MemInfo](https://github.com/zodiacon/WindowsInternals/tree/master/MemInfo)。仅接受已验证的 x64 日志布局 13，限制缓冲区为 32 MiB。核对对象键、卷键与卷序号，按 `QueryDosDeviceW` 结果转换盘符；对象键冲突、记录缺失或接口不兼容时不推测路径。验证时对照系统 DLL 路径，检查物理页路径排序、旧快照及截断记录。文件名查询与 PFN 枚举非原子，路径只供分析，应用不打开这些文件。

`.awaram` 以可选的 `PageFilePaths` 数组按文件对象编号记录路径，未解析项为 `null`。新版逐列按 1 MiB 分块写入 Brotli，每块前置小端压缩长度，按物理范围校验解码长度，并拒绝尾随数据。兼容旧版 16 MiB JSON 文件及其中的 `CompressedPages` 和 `CompressedPageDetails`。仅有分类的旧快照仍可查看。可运行 [离线测试](../tests/PhysicalPages/Program.cs) 检查进程与文件归属、优先级、旧数据兼容性和无效索引拒绝逻辑。

[SnapshotTables.Pages.cs](../src/AwA.RamMap/SnapshotTables.Pages.cs) 在后台生成用途 × 状态交叉表。优先级摘要复用 `CountByState()` 同次遍历的逐页统计；缺少属性时退回系统列表计数。累计重新分配来自系统计数，缺失显示「—」。验证时按大小排序后点击任一级，检查跳转后该级页数和「全部备用页」合计。物理页用 Arc `Select` 组合筛选用途、状态、备用优先级及映像类型；不含页面属性的旧快照隐藏后两项。[PageSelection.cs](../src/AwA.RamMap/PageSelection.cs) 在后台按每 512 页记录累计匹配数，1 TiB 的筛选索引最多占 2 MiB，未筛选时不建筛选索引。翻页时二分定位命中块，只创建当前组最多 256 条表格行。物理地址按原始页索引和物理范围分段计算，跳过地址空洞。点击进程行时，按 Arc 提供的原始行号找到筛选后的记录，再映射回快照进程索引。仅匹配该索引的私有页，排除编号相同的文件页。切换用途或点击 PID 按钮解除进程限定，状态条件仍保留。更换数据源后重置筛选，避免 PID 复用导致误关联。保存快照不裁剪原始数据。验证时应检查不连续范围、最后一组、无物理页的旧快照、损坏的压缩块和非管理员权限错误。管理员机器上还需确认用途总量和物理范围一致，刷新后仍可查看新采集的物理页，切换到旧快照后不再显示本机物理页。

[MainView.Colors.cs](../src/AwA.RamMap/MainView.Colors.cs) 通过 Arc `Dialog`、`Select` 和 `ColorPicker` 编辑配色。默认 440px 对话框无法同时容纳 304px 取色器和右侧选项，因此仅覆盖此弹窗最大宽度为 528px，在最小窗口内两侧仍各留 16px。保存时将 8 种状态、16 个内部用途槽位和 2 项常规指标的 `#RRGGBB` 写入 `HKCU\Software\AwA-RamMap` 下的 `DistributionColorsV1`。读取时校验长度和格式，不合规时使用默认值。验证保存后重启、恢复默认后取消、恢复默认后保存，以及小窗口的选项和按钮可见性。

[PageDistribution.cs](../src/AwA.RamMap/PageDistribution.cs) 复用交叉表计数，按选定用途取一行或按选定状态取一列，不重复累加总计行。[MainView.Distribution.cs](../src/AwA.RamMap/MainView.Distribution.cs) 使用 Arc `Select`、`Tooltip` 和小号按钮。Arc `UsageMeter` 仅支持单比例，堆叠图无法压缩到 14px，因此仅色段使用布局节点承载。界面只显示 RAMMap 定义的 14 个正式用途，保留槽位只用于 RMP 校验。验证时检查两行分别切换、空分布禁用跳转、悬停数值及「查看页」计数，旧快照无物理页时仍应显示常规概览。

[OfficialInterop.ps1](../tests/PhysicalPages/OfficialInterop.ps1) 测试官方快照经项目转换后能否由生成它的官方版本回读。[InteropChecks.cs](../tests/PhysicalPages/InteropChecks.cs) 比较转换前后两次导入的数据，而不是用两次实时采集互相比对。`differences` 中的七项分别覆盖用途与状态矩阵、进程信息和归属统计、优先级采样及逐页结果、物理范围、逐页分类和用户地址、文件路径及状态汇总、文件对象和逐页偏移及映像标志。任一非零均失败。`poolInfoPreserved` 校验存在的原始池记录；`poolTagDifferences` 单列不阻断，因为不会为恢复逐页关联而伪造内核引用。该计数非零时不可称为无损转换。官方窗口比对只涉及当前默认页及其可见区域，不等于七个官方页面逐单元格比对。

官方互导验证：分别用 Microsoft 签名有效的 RAMMap64 1.62 和 1.64 生成独立快照，再用两个版本各执行 `RAMMap64.exe -o <文件.rmp>`，核实窗口标题中的文件路径，并比较同一文件的 `Use Counts` 客户区截图。位置参数是保存，不能替代 `-o`。两份样本均为 `Application=RamMap`、`Version=1.0`、`Architecture=amd64`，`PhysRanges` 版本均为 2。XML 格式版本不是生成程序版本，不据此标注为某一发行版。

| 生成版本 | 1.62 打开 | 1.64 打开 | Active / Standby（KiB） |
| --- | --- | --- | --- |
| 1.62 | 通过 | 通过 | 6,538,380 / 9,040,832 |
| 1.64 | 通过 | 通过 | 4,906,228 / 5,690,980 |

同一文件在两个版本中的 `Use Counts` 截图哈希相同。用 `dotnet run --project tests/PhysicalPages -- <文件.rmp>` 导入两份各 4,145,667 页的样本，16 个用途和 128 个交叉计数与逐页重建结果均无差异。此验证不代表所有页签逐字段相同，也不证明其他版本、格式或架构兼容。

[PageSearch.cs](../src/AwA.RamMap/PageSearch.cs) 只读取当前快照。单个物理地址、页框号按物理范围换算索引，不扫描全部页；物理地址区间按范围累计页数换算成半开索引区间；用户虚拟地址和文件偏移按 4 KiB 对齐后比较，池标签比较四字节值。按起始地址降序后点击物理范围行，检查自动填入的闭区间和页数。点击已归属的私有页应在进程页按 PID 精确筛选，不重新采集。名称与路径预先匹配进程及文件对象字典，再按编号筛选。物理页搜索通过回车或按钮提交，避免每次键入都重建全局索引。验证时检查跨物理范围、空洞和页内地址，确保切换状态筛选后仍保留搜索条件。

普通 Arc 表格使用页面默认排序：进程按工作集降序，文件按唯一物理页降序，范围按起始地址升序，优先级按级别升序；用途统计按用途升序，与常规指标分别保存排序。显示和 F3 查找共用当前可见列的排序，用户设置（含取消排序）优先。Arc `TableValues.CompareForSort` 自动将空字符串置后，但会反转「—」的降序比较结果，因此只对降序列的占位符预先反转比较。验证时在含重复值和缺失值的列切换升降序、隐藏列或切换子视图，检查 F3 顺序和高亮位置。物理页使用 Arc `Table.SortChanged` 和受控的 `SortKey`、`SortDirection`。Arc 只能排序传入的 256 行，因此 [PageSort.cs](../src/AwA.RamMap/PageSort.cs) 在后台先对全部匹配页排序再分页。地址和页框号直接正向或反向取组；文件偏移、虚拟地址和标签按原始数值稳定基数排序，未知值置后；其他列按不同键计数并稳定排列，相同键按物理地址递增，多个键时另用每个匹配页 4 字节的索引。检查排序时跨组翻页并切换状态筛选，第三次点击应恢复默认地址顺序。

## 文件物理页与映射工作集

[FilePageTotals.cs](../src/AwA.RamMap/FilePageTotals.cs) 按文件对象计数后，将同一路径的对象合并。文件摘要取已解析物理页路径与进程映射路径的并集。唯一物理页统计按 PFN 每页只计一次，映射工作集统计单独保留，同一共享页可能重复计数，不推算缺失值。仅首次进入实时文件页、此后实时刷新或打开快照时构建文件摘要，避免启动时生成大量未使用的表格行。

[MainView.Files.cs](../src/AwA.RamMap/MainView.Files.cs) 使用紧凑的 Arc `TreeTable` 展示选中文件的物理页合计、文件对象、非空页面状态和逐页记录。通过 `ExpandedIdsChanged` 异步筛选唯一对象与状态，按偏移稳定排序；同时仅展开一个状态，配合 `Pagination` 限制树节点数，版本号丢弃过期结果。验证同路径的不同对象、展开后翻页和跨文件快速切换。点击带路径的物理页行时只为当前快照补建文件索引，不重新抓取工作集。两种数据都存在时通过 `SegmentedControl` 切换到进程表。验证时可搜索 `ntdll.dll`，按完整路径区分同名文件，展开对象检查状态页数之和，再切换到映射进程。缺少工作集的快照仍可查看物理页树，缺少路径的旧快照仍可查看已有的进程映射。

[FileWorkingSets.cs](../src/AwA.RamMap/FileWorkingSets.cs) 按需通过 `K32QueryWorkingSet` 获取可访问进程的驻留虚拟页，按 `Shared` 位排除私有副本。按地址排序后用 `VirtualQueryEx` 分区，仅处理 `MEM_IMAGE` 和 `MEM_MAPPED`，按分配基址调用 `K32GetMappedFileNameW` 解析路径。不会读取页面内容或启用调试权限。单个工作集查询缓冲区上限为 32 MiB。扫描数表示成功读到工作集的进程数，不保证能解析其所有路径。进程退出和映射变化可能造成遗漏；共享页未按物理页去重。

[MainView.Files.cs](../src/AwA.RamMap/MainView.Files.cs) 复用 Arc 表格选择和排序，摘要按路径汇总，详情按 PID 拆分。`WorkingSets` 是快照的可选字段，旧快照缺少该字段时不回查本机。保存前和打开时检查路径唯一性、进程引用和页数范围。

## 清理操作

[MainView.UsageHelp.cs](../src/AwA.RamMap/MainView.UsageHelp.cs) 提供内置 Usage 说明，解释各页用途、字段限制、快捷键、快照和清理影响。

[SnapshotCommand.cs](../src/AwA.RamMap/SnapshotCommand.cs) 成功保存、导出和清理会输出统一的中文结果行；错误写入标准错误，退出码分别表示成功、失败、参数错误、缺物理页和未确认清理。兼容 `--save-rmp`、`--export-rmp`、RMP 位置输出文件和 `-Ew`、`-Es`、`-Em`、`-Et`、`-E0`。命令行清理在输入完整 `YES` 前只返回退出码 4，不执行 `MemoryCleanup`。`--export-rmp` 要求输入 `.awaram`、输出 `.rmp` 且拒绝同一路径；扩展名比较不区分大小写，选项名称仍保持严格匹配。导出和参数解析在离线测试覆盖，清理不执行真实系统操作。

[MainView.Cleanup.cs](../src/AwA.RamMap/MainView.Cleanup.cs) 使用 Arc `Dialog` 做二次确认。实时数据不可用、正在刷新或查看离线快照时禁用清空。确认后由 [MemoryCleanup.cs](../src/AwA.RamMap/MemoryCleanup.cs) 在后台执行。「系统工作集」使用 [SetSystemFileCacheSize](https://learn.microsoft.com/windows/win32/api/memoryapi/nf-memoryapi-setsystemfilecachesize) 清空文件系统缓存工作集，两个大小均为 `(SIZE_T)-1`，标志为 0，不改变缓存限制策略，仅启用 `SeIncreaseQuotaPrivilege`。进程工作集及其余三项使用 Windows 内部接口 `NtSetSystemInformation(SystemMemoryListInformation)` 和 `SeProfileSingleProcessPrivilege`。两条路径均仅在临时令牌上启用已有权限，调用结束即释放。成功后重新采集，失败保留原数据。

启动应用需要管理员权限，验证菜单和取消路径不会执行清理。实际清空会改变系统状态，只应在获准的独立测试环境中验证。

## 依赖维护

Debug 使用 [packages.debug.lock.json](../src/AwA.RamMap/packages.debug.lock.json)，Release 使用 `packages.lock.json`。切换配置时必须重新还原，不要跨配置复用 `--no-restore`。日常使用 `dotnet restore --locked-mode`。需要升级时，先核对 Arc 依赖的 AwAUI 版本，保持框架和 Windows 宿主同版。[global.json](../global.json) 禁止自动切换 SDK 补丁版本，所有 `setup-dotnet` 步骤从此文件安装 SDK。若 `NU1004` 提示 `Microsoft.DotNet.ILCompiler` 版本变化，先在仓库根目录运行 `dotnet --version` 核对版本，不要关闭锁定还原。有意升级 SDK 时先安装目标版本并更新 `global.json`，再按以下步骤同时更新 Debug 和 Release 锁文件；升级包时同样执行：

```powershell
dotnet restore --force-evaluate
dotnet build --no-restore
dotnet restore -p:Configuration=Release --force-evaluate
git diff -- src/AwA.RamMap/packages*.lock.json
dotnet list src/AwA.RamMap package --include-transitive --no-restore
dotnet publish src/AwA.RamMap -c Release -r win-x64 --no-restore
```

检查锁文件差异及裁剪、AOT 警告。启动发布目录中的 EXE，确认窗口能响应、显示中文和 Arc 控件，并能正常关闭。

`.github/workflows/release-windows-x64.yml` 是手动 Draft Release 工作流。输入版本标签后，它使用 `win-x64` 发布一个供受支持 Windows 10/11 x64 版本共用的 Native AOT 压缩包，GitHub hosted runner 只负责构建和离线回归；Windows 10 与 Windows 11 的实机测试需要另外执行。若目标标签已有正式 Release，工作流拒绝修改。

## 上游资料

- [AwAUI 框架与示例](https://github.com/AwAUI/AwAUI) · [HelloWorld 桌面入口](https://github.com/AwAUI/AwAUI/tree/main/samples/HelloWorld)
- [AwA.Arc 控件与主题](https://github.com/AwAUI/AwA.Arc) · [桌面 Gallery](https://github.com/AwAUI/AwA.Arc/tree/main/samples/AwA.Arc.Gallery.Desktop)
- [Microsoft Native AOT 发布与工具链要求](https://learn.microsoft.com/zh-cn/dotnet/core/deploying/native-aot/)
