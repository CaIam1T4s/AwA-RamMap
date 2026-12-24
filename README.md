# AwA-RamMap

AwA-RamMap 是一个参考 Microsoft Sysinternals RAMMap 的 Windows 内存分析与管理工具。项目使用纯 C#、.NET 10、AwAUI 和 AwAUI.Arc 构建，提供实时内存采集、物理页分析、文件映射、内存池、离线快照和 RAMMap RMP 互操作，并以 Windows x64 Native AOT 发布。

## 支持范围

- 正式目标：受 .NET 10 支持的 Windows 10/11 x64 桌面环境；
- 运行需要管理员权限；
- Release 是自包含 `win-x64` Native AOT 程序，不需要安装 .NET Runtime；
- Windows Server 2022/2025 已纳入 x64 CI 实时验证；
- Windows ARM64 目前只做编译探测，不属于正式运行支持；
- x86、ARM32、Windows 7、Linux 和 macOS 不支持；
- 物理页数据层上限为 1 TiB，尚未承诺该容量下的实机性能。

## 主要功能

- 使用统计、进程、优先级摘要、物理页、物理范围、文件摘要、文件详细信息和内存池；
- 物理页按地址、页框号、用途、状态、PID、进程、路径、文件偏移、虚拟地址和 Pool Tag 查找；
- 表格排序、分页、横向滚动、列宽和列显示设置、MiB/GiB 切换；
- `Ctrl+F`、`F3`、`Shift+F3`、Arc 原生多选、批量复制、路径菜单和 Explorer 定位；
- 文件树展开、逐页详情、文件对象和状态分页；
- `.awaram` 快照保存、打开、离线查看、返回实时和后台取消；
- 五项需要明确确认的 Windows 内存清理操作；
- CLI 快照、RMP 导出和清理参数。

UI 继续使用 Arc 原生 `Table`、`TreeTable`、`Pagination`、`ContextMenu`、`Dialog` 和 `ToastStack`。窗口尺寸、位置、页签、列宽、列显示状态、排序和单位偏好会按当前 Windows 用户保存。

## RAMMap 文件兼容

当前目标是 RAMMap 1.6x 生成的 amd64 XML 1.0 快照：

```text
Application  = RamMap
Version      = 1.0
Architecture = amd64
```

已实测 RAMMap 1.62 和 1.64：

- 两个版本可以互相打开各自生成的 RMP；
- AwA-RamMap 可以导入两者生成的 RMP；
- AwA-RamMap 导出文件可以重新导入；
- 用途、状态、交叉计数、物理范围、进程归属、文件偏移和文件摘要等可重建字段通过往返核对。

RAMMap 1.5x 不属于当前兼容目标。RMP 不包含完整系统性能历史和进程工作集，离线查看时这些字段显示为未知。PoolInfo 原始数据可以保留，但无法可靠恢复的逐页关联不会被伪造。

## 安全和限制

- 只读查询不会隐式执行清理；影响系统内存状态的操作必须由用户明确触发并确认；
- FileInfo 不会自动安装、启用或重启；
- 无法可靠获取的内核指针、虚拟地址、PoolInfo 归属和性能数据显示为「—」或未知；
- `.awaram` 和 `.RMP` 可能包含进程名、PID、完整路径、用户虚拟地址或内核虚拟地址；
- 物理页采集使用 Windows 内部接口，系统版本、安全策略和硬件布局可能影响结果；
- 文件映射和物理页不是同一时刻的原子采集。

## 本地运行

仓库使用 `global.json` 指定 .NET 10 SDK 的最低兼容版本，并允许使用当前 .NET 10 feature band。CI 和本地不会要求精确的 SDK 补丁版本。

从管理员 PowerShell 执行：

```powershell
dotnet restore
dotnet build --no-restore
Start-Process .\src\AwA.RamMap\bin\Debug\net10.0-windows\win-x64\AwA.RamMap.exe -Verb RunAs
```

Debug 运行时按 `F12` 打开 AwAUI DevTools，或在启动参数中加入 `--devtools`。

运行离线回归：

```powershell
dotnet run --project tests/PhysicalPages
```

## 命令行

在发布目录中执行。命令行程序同样要求管理员权限。

```powershell
.\AwA.RamMap.exe --save .\sample.awaram
.\AwA.RamMap.exe --open .\sample.awaram
.\AwA.RamMap.exe --open .\sample.rmp
.\AwA.RamMap.exe --export-rmp .\sample.awaram .\sample.rmp
.\AwA.RamMap.exe --save-rmp .\sample.rmp
```

退出码：`0` 成功，`1` 操作失败，`2` 参数错误，`3` 已保存但缺少物理页，`4` 清理未确认。支持 `-Ew`、`-Es`、`-Em`、`-Et`、`-E0` 清理参数；清理前必须输入完整的 `YES`。

## 构建发布

Native AOT 需要 Visual Studio 或 Build Tools 的「使用 C++ 的桌面开发」工作负载，以及 MSVC x64 工具和 Windows SDK。

```powershell
dotnet publish src/AwA.RamMap -c Release -r win-x64
```

发布目录：

```text
src/AwA.RamMap/bin/Release/net10.0-windows/win-x64/publish/
```

### 手动创建 Draft Release

运行 `.github/workflows/release-windows-x64.yml`，输入 Release tag（例如 `v0.0.1`）和标题。工作流会执行离线回归、发布 `win-x64` Native AOT，并创建或更新 Draft Release：

```text
AwA-RamMap-windows10-11-x64-<tag>.zip
```

如果发布目录过滤调试文件后只剩一个可发布文件，工作流会直接上传该文件，不再额外创建 zip。

Windows 10 和 Windows 11 x64 共用同一份产物。工作流在 Windows hosted runner 上构建，不替代 Windows 10/11 实机测试。`v0.0.1` 的说明位于 [docs/releases/v0.0.1.md](docs/releases/v0.0.1.md)。

## GitHub Actions

[`.github/workflows/build.yml`](.github/workflows/build.yml) 提供：

- `windows-2022` 和 `windows-2025` 的 x64 构建、离线回归、Native AOT 发布和只读实时采集；
- Windows x64 Arc UI 回归，覆盖八个页签、窗口缩放、表格末行、查找、多选、文件树分页和快照隔离；
- `windows-11-arm` 的 ARM64 编译探测。

[`.github/workflows/rammap-interop.yml`](.github/workflows/rammap-interop.yml) 是手动触发的 RAMMap 1.6x 官方互操作回归，需要接受 Sysinternals 许可。

## 文档和截图

- [UI 接入与测试说明](docs/ui.md)
- [最小窗口示例](docs/overview-compact.png)
- [使用统计页](docs/overview.png)
- [深色主题](docs/overview-dark.png)
- [Microsoft Sysinternals RAMMap](https://learn.microsoft.com/sysinternals/downloads/rammap)
- [AwAUI 高性能组件指南](https://awaui.com/docs/concepts/high-performance-components.md?locale=zh-CN)
