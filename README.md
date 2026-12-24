# AwA-RamMap

AwA-RamMap 是一个面向 Windows x64 的内存分析与管理工具，参考 Microsoft Sysinternals RAMMap，使用纯 C#、.NET 10、AwAUI 和 AwAUI.Arc 构建，并以 Native AOT 发布。它将实时内存采集、物理页分析、文件映射、内存池、离线快照和 RAMMap RMP 互操作集中在一个紧凑的桌面界面中。

## 当前状态

当前正式产品目标是：

- 受 .NET 10 和 AwAUI 支持的 Windows 10/11 x64 桌面环境；
- 需要管理员权限运行；
- Release 使用 Windows x64 Native AOT，自包含，不需要安装 .NET Runtime；
- Windows Server 2022 和 Windows Server 2025 已纳入 GitHub Actions 的 x64 构建与实时采集验证目标。

Windows ARM64 目前只做编译探测，不属于正式运行支持；x86、ARM32、Windows 7、Linux 和 macOS 不支持。项目的 1 TiB 物理内存限制是当前数据层的工程边界，不代表已在 1 TiB 实机上完成性能验证。

## 主要功能

- **使用统计**：显示已用、备用、已清零、空闲、系统缓存、内核池和提交量等常规指标，并提供用途和状态分布。
- **进程分析**：查看 PID、会话、工作集、私有提交、峰值工作集、私有物理页、备用页、已修改页、页表和合计容量。
- **优先级摘要**：按 0–7 级显示备用页容量、页数、占比和累计重新分配页数。
- **物理页**：查看物理地址、页框号、用途、状态、优先级、进程归属、会话、文件对象、文件偏移、用户虚拟地址、映像标志和可识别的 Pool Tag。
- **物理范围**：查看物理地址范围、大小、页数、首尾页框号及 Total 行，并可跳转到范围内的物理页。
- **文件摘要和详细信息**：按路径汇总唯一物理页、文件对象、驻留视图和共享引用；通过树形表展开文件对象、状态和逐页详情。
- **内存池**：按 Pool Tag 汇总大池记录，保留原始 PoolInfo，提供分配明细和可可靠关联的物理页。
- **内存清理**：提供五项需要用户明确确认的清理操作。命令行清理还要求输入完整的 `YES`，测试不会自动执行清理。
- **快照**：保存和打开 `.awaram` 离线快照，支持取消后台打开/刷新，并保证离线数据不混入当前机器数据。
- **查找和交互**：支持 `Ctrl+F`、`F3`、`Shift+F3`、表格排序、列宽调整、列显示设置、MiB/GiB 切换、原生多选、批量复制、路径菜单和 Explorer 定位。

表格使用 Arc 原生 `Table`、`TreeTable`、`Pagination`、`ContextMenu`、`Dialog`、`ToastStack` 等控件。表格和文件树支持窗口缩放、横向滚动、虚拟化及末行定位；窗口位置、尺寸、页签、列宽、列显示状态、排序和单位偏好按当前 Windows 用户保存。

## RAMMap RMP 互操作

当前兼容目标是 RAMMap 1.6x 生成的 amd64 XML 1.0 快照：

```text
Application  = RamMap
Version      = 1.0
Architecture = amd64
```

已实际验证 RAMMap 1.62 和 1.64：

- 两个版本可以互相打开各自生成的 RMP；
- AwA-RamMap 可以导入两者生成的快照；
- AwA-RamMap 导出文件可以重新导入；
- 用途、状态、交叉计数、物理范围、进程归属、文件偏移和文件摘要等可重建字段通过往返核对；
- PoolInfo 原始数据可以保留，但部分逐页 Pool Tag 关联无法可靠恢复，因此不会伪造内核地址或分配归属。

RAMMap 1.5x 不属于当前兼容目标。RMP 不包含完整系统性能历史和进程工作集，离线查看时这些字段显示为未知，不会用当前机器数据补齐。

## 安全和数据限制

- 只读查询不会隐式执行清理或提权；影响系统内存状态的操作必须由用户明确触发并确认。
- FileInfo 不会自动安装、启用或重启服务，程序只检测状态并提供服务管理器入口。
- 无法可靠获取的内核指针、PoolInfo 归属、虚拟地址或性能数据显示为「—」或未知。
- `.awaram` 和 `.RMP` 可能包含进程名、PID、完整文件路径、用户虚拟地址或内核虚拟地址。分享前请检查文件内容。
- 物理页采集使用 Windows 内部接口，Windows 版本、安全策略和硬件布局可能影响结果。
- 文件映射和物理页不是同一时刻的原子采集，文件关闭、重命名或进程退出可能造成统计差异。

## 本地运行

仓库使用 [global.json](global.json) 固定 .NET SDK `10.0.404`。从管理员 PowerShell 执行：

```powershell
dotnet restore --locked-mode
dotnet build --no-restore
Start-Process .\src\AwA.RamMap\bin\Debug\net10.0-windows\win-x64\AwA.RamMap.exe -Verb RunAs
```

Debug 运行时按 `F12` 打开 AwAUI DevTools，或在启动参数中加入 `--devtools`。Release 不包含 DevTools。

运行离线数据层回归：

```powershell
dotnet run --project tests/PhysicalPages
```

## 命令行

在发布目录中执行。命令行程序同样要求管理员权限。

```powershell
# 保存 AwA-RamMap 快照
.\AwA.RamMap.exe --save .\sample.awaram

# 打开 AwA-RamMap 或 RAMMap 快照
.\AwA.RamMap.exe --open .\sample.awaram
.\AwA.RamMap.exe --open .\sample.rmp

# 将已有 AwA-RamMap 快照导出为 RAMMap RMP
.\AwA.RamMap.exe --export-rmp .\sample.awaram .\sample.rmp

# 保存官方 RAMMap RMP
.\AwA.RamMap.exe --save-rmp .\sample.rmp
```

退出码：`0` 成功，`1` 操作失败，`2` 参数错误，`3` 已保存但缺少物理页，`4` 清理未确认。支持 `-Ew`、`-Es`、`-Em`、`-Et`、`-E0` 清理参数；清理前必须输入完整的 `YES`。

## 构建和发布

Native AOT 需要 Visual Studio 或 Build Tools 的「使用 C++ 的桌面开发」工作负载，包含 MSVC x64 工具和 Windows SDK。

```powershell
dotnet publish src/AwA.RamMap -c Release -r win-x64 -p:RestoreLockedMode=true
```

发布目录：

```text
src/AwA.RamMap/bin/Release/net10.0-windows/win-x64/publish/
```

### 手动创建 Draft Release

`.github/workflows/release-windows-x64.yml` 通过 `workflow_dispatch` 手动触发，默认版本为 `v0.0.1`。该版本说明见 [`docs/releases/v0.0.1.md`](docs/releases/v0.0.1.md)。输入 Release tag（例如 `v0.1.0`）和可选标题后，工作流会：

1. 使用 `global.json` 固定的 SDK；
2. 执行离线回归；
3. 发布 `win-x64` Native AOT；
4. 生成 `AwA-RamMap-windows10-11-x64-<tag>.zip`；
5. 创建或更新同名 GitHub Draft Release。

Windows 10 和 Windows 11 x64 共用同一份 `win-x64` 自包含产物。工作流在 Windows hosted runner 上构建，不替代 Windows 10/11 实机兼容性测试。已存在的正式 Release 不会被覆盖。

## GitHub Actions 验证

[`.github/workflows/build.yml`](.github/workflows/build.yml) 提供：

- `windows-2022` 和 `windows-2025` 的 Windows x64 构建、离线回归、Native AOT 发布和只读实时采集；
- Windows x64 Arc UI 回归，覆盖八个页签、窗口缩放、表格末行、查找、多选、文件树分页和快照隔离；
- `windows-11-arm` 的 ARM64 编译探测，不执行 ARM64 物理页内部 ABI 采集。

[`.github/workflows/rammap-interop.yml`](.github/workflows/rammap-interop.yml) 是手动触发的 RAMMap 1.6x 官方互操作回归，需要接受 Sysinternals 许可。它只上传汇总结果，不上传包含进程路径和内核地址的原始快照。

当前 UI 回归使用合成快照和真实窗口消息，检查 78 个状态点；测试不移动真实鼠标，不执行系统清理。

## 相关文档

- [UI 接入、性能和依赖说明](docs/ui.md)
- [最小窗口示例](docs/overview-compact.png)
- [使用统计页](docs/overview.png)
- [深色主题](docs/overview-dark.png)
- [Microsoft Sysinternals RAMMap](https://learn.microsoft.com/sysinternals/downloads/rammap)
- [AwAUI 高性能组件指南](https://awaui.com/docs/concepts/high-performance-components.md?locale=zh-CN)
