# AwA-RamMap

面向 Windows x64 的轻量内存分析与管理工具，功能规划参考 [Microsoft Sysinternals RAMMap](https://learn.microsoft.com/sysinternals/downloads/rammap)。使用纯 C# 编写界面与应用逻辑，通过 .NET Native AOT 发布。

启动时自动采集一次本机数据，点击右下角「刷新」或「文件 → 刷新」可更新常规视图。物理页需要单独采集。点击表头文字排序，拖动表头右边缘改变列宽，其余弹性列自动分配剩余空间。窗口最小可缩至 [560 × 520](docs/overview-compact.png)，宽表可横向滚动。当前支持以下只读分析：

- **使用统计**：已用、备用、已清零和空闲内存分布，页面列表、系统缓存、内核池和提交量。
- **进程**：PID、工作集、私有提交和峰值工作集，默认按工作集降序排列。右上角可按名称筛选（忽略大小写），输入纯数字时精确匹配 PID。刷新或打开快照会保留筛选条件，点击搜索框内的清除按钮恢复全部进程。
- **优先级摘要**：0–7 级备用列表大小、页数和累计重新分配页数。
- **物理页**：查看物理地址、页框号、用途和页面状态，以及备用页优先级、可识别的私有页所属进程和 PID、映射页文件对象编号与映像标记。每组展示 256 页，支持组内排序、翻页和组号跳转。
- **物理范围**：Windows 物理内存映射的起止地址、大小和页数。
- **文件摘要与文件详细信息**：首次进入文件页时刷新并采集可访问进程的文件映射，之后刷新也会更新文件数据。可按文件名或路径筛选，点击摘要中的文件查看进程、PID 与驻留页数。

文件页只统计可解析路径的映像和映射文件的可共享驻留页。同一物理页可能在多个映射中重复计数，不包括备用列表，不能用来计算唯一物理占用或系统文件缓存总量。

通过「文件 → 保存快照」将当前已采集的数据保存为 `.awaram` 文件。「文件 → 打开快照」可离线查看，点击「返回实时」重新采集本机数据。快照含进程名、PID 和内存统计，采集过文件页时还包含文件完整路径，不含内存页内容。分享前请确认其中没有敏感信息。

`.awaram` 是本项目的格式，不兼容 Sysinternals `.RMP`。快照上限为 16 MiB。

### 物理页与用途统计

双击管理员版 `AwA.RamMap.Admin.exe`，或右键普通版选择「以管理员身份运行」，在「物理页」点击「采集物理页」。成功后点击「用途统计」，即可按用途查看活动、备用、已修改等各状态的容量。在「使用统计」上方可切换常规指标与用途统计。各列单位为 MiB。

逐页查询依赖 Windows 内部接口，目前支持 4 KiB 页、最多 256 GiB 物理内存。普通版不自动提权，系统策略或接口差异可能导致采集失败。多批查询并非同一时刻的原子快照。保存快照会包含已采集的页分类和属性；普通刷新或清理后的重新采集不会查询物理页，也不会沿用旧的分类结果。

物理页按每页 4 字节存储（每 16 GiB 物理内存约 16 MiB 数据）。文件对象编号只用于同一快照内的关联，不代表路径，也不能跨快照比较。进程已退出、系统未提供来源、字段不适用或旧快照未记录时显示「—」，不以 0 代替。

### 手动清理

「清空」菜单可缩减系统工作集、写回已修改页面、清空全部备用列表或仅清空优先级 0 的备用列表。仅在实时视图可用，点击后先显示影响说明，确认才执行。系统通常要求管理员权限，点击清空不会触发提权。

这些操作影响整台计算机，可能造成应用卡顿、缓存失效或磁盘写入。备用页本来就是可用内存，不建议定期清空。

点击标题栏最小化按钮左侧的太阳/月亮图标，可在浅色和[深色主题](docs/overview-dark.png)之间切换。

![使用统计页](docs/overview.png)

## 本地运行

在 Windows 上安装 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)，从仓库根目录执行：

```powershell
dotnet restore --locked-mode
dotnet build --no-restore
Start-Process .\src\AwA.RamMap\bin\Debug\net10.0-windows\win-x64\AwA.RamMap.exe
```

Debug 默认请求管理员权限。若使用 `dotnet run` 或 IDE 调试，请从管理员终端或以管理员身份启动 IDE，否则可能遇到 Windows 错误 740。要测试普通权限，可在非提升终端执行 `dotnet run --project src/AwA.RamMap -p:AdminBuild=false`。

Debug 运行时按 `F12` 打开 AwAUI DevTools 并拾取元素，也可在上述 `Start-Process` 命令末尾加上 `-ArgumentList '--devtools'`。Release 不引用调试面板。

也可打开 `AwA-RamMap.slnx`。已验证的 SDK 为 `10.0.404`。锁文件包含 SDK 对应的 AOT 工具版本，若其他 SDK 补丁版本导致锁定还原失败，请参阅[依赖维护说明](docs/ui.md#依赖维护)。

运行物理页离线回归测试（无需管理员权限，不查询本机物理页）：

```powershell
dotnet run --project tests/PhysicalPages
```

## 发布 Windows x64 原生程序

另需安装 Visual Studio 或 Build Tools 的「使用 C++ 的桌面开发」工作负载，包含 MSVC x64 工具和 Windows SDK。这些工具用于原生链接，项目本身不需要 C++ 代码。

```powershell
dotnet publish src/AwA.RamMap -c Release -r win-x64 -p:RestoreLockedMode=true
```

发布命令会按 Release 锁文件还原。发布目录为 `src/AwA.RamMap/bin/Release/net10.0-windows/win-x64/publish/`。运行 `AwA.RamMap.exe` 不需要安装 .NET 运行时；`.pdb` 是调试符号，可单独保留。

如需与 Sysinternals RAMMap 一样在启动时请求管理员权限，另行发布管理员版：

```powershell
dotnet publish src/AwA.RamMap -c Release -r win-x64 -p:RestoreLockedMode=true -p:AdminBuild=true
```

输出为 `artifacts/admin/AwA.RamMap.Admin.exe`。管理员版在 [应用清单](src/AwA.RamMap/admin.manifest) 中声明 `requireAdministrator`。Windows 根据账户和 UAC 策略决定是否显示提示；程序不修改系统策略。普通 Release 版保持 `asInvoker`。打开外部快照建议使用普通版。

[UI 接入、依赖与上游文档](docs/ui.md)
