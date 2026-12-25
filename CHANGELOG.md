# SipaNoLauncher 更新日志

本项目的版本变更记录。下载与完整发布说明见 [GitHub Releases](https://github.com/rto700/SipaNoLauncher/releases)。

## v1.0.4 — 2026-12-25

**新增**

- 启动前与游戏退出后自动清理本游戏在 `%LOCALAPPDATA%\NVIDIA\DXCache` 的历史着色器缓存集：按 `.nvph` 文件头识别所属 exe，按文件名后 8 位分组，保留最近写入的 2 套、删除更旧套。
- 仅在游戏未运行时清理；不会删除 `D3DSCache`、游戏文件、`PersistentDownloadDir` 或其它程序的缓存；删除失败只记日志，不影响启动。
- 本机首次清理：5 套 / 9 个文件（约 1.79 GB）→ 保留 2 套，删除 3 套旧缓存集（约 768 MB）。

**修复**

- exe 文件版本号同步为 `1.0.4.0`（修正 v1.0.3 仍显示 `1.0.2.0` 的问题）。

**文档**

- README 增加“着色器缓存自动清理”核查结果、清理策略和限制说明。

**发布**

- [v1.0.4](https://github.com/rto700/SipaNoLauncher/releases/tag/v1.0.4)

## v1.0.3 — 2026-12-24

**修复**

- 修复窗口识别误杀：当游戏内分辨率为 `1920×1080`、Windows 缩放为 `200%` 时，窗口外框约为 `973×576`（客户区约 `960×540`），旧版 `≥800×600` 阈值会把它当作“窗口消失”。60 秒后看门狗会结束仍然正常运行的《白银之城》进程。
- 窗口识别改为：游戏进程 PID + 可见顶层窗口 + 窗口类名 `UnrealWindow`（最小化仍按存在处理）；完全移除 800×600 尺寸判断，也不再依赖窗口标题或窗口矩形尺寸（`e64c04e`、`4aabc31`）。
- 启动握手 / IPC 流程未变。

**文档**

- 记录已定位的一类根因：开启光追时 ACE 退出回调空指针异常触发 `MiniDumpWriteDump`，与 NVIDIA 光追后台线程在 `RtlFreeHeap` 堆锁上形成死锁；关闭光追可正常退出（`9c090f2`）。
- README 新增“窗口识别（2026-12-24 适配）”说明。

**发布**

- [v1.0.3](https://github.com/rto700/SipaNoLauncher/releases/tag/v1.0.3)

## v1.0.2 — 2026-12-16

**修复**

- 窗口最小化时通过 `IsIconic` 仍视为窗口存在，不再被误判为幽灵进程。
- 缓存窗口句柄失效、隐藏或不再属于游戏进程时，重新查找该 PID 的窗口并校验 PID（`902e837`）。

**文档**

- README 中的窗口/看门狗说明同步更新。

**发布**

- [v1.0.2](https://github.com/rto700/SipaNoLauncher/releases/tag/v1.0.2)

## v1.0.1 — 2026-12-15

**修复**

- 修复“读不到设备 ID”：按当前账号配置 → 其他本机账号配置 → 注册表 `HKLM\SOFTWARE\Happyelements\SilverPalaceLauncherCN\DeviceUDID` 回退；改进错误弹窗和日志中的诊断信息（`23aa53e`）。

**发布**

- [v1.0.1](https://github.com/rto700/SipaNoLauncher/releases/tag/v1.0.1)

## v1.0.0 — 2026-12-15

**新增**

- 项目改写为 **SipaNoLauncher**：使用官方 `SilverPalaceClient.exe` 外壳和 `launcher_ipc.dll` 重建启动握手，不运行官方启动器进程；替换旧的 SipaHideLauncher 项目与 Release。
- 动态读取 DeviceUDID、活动网卡 MAC、AES key/iv；`-Key`、共享内存名、管道名、Ticket 等每次生成。
- 支持 `--game`、`--launcher-dir`、`--install-dir`、`--game-process` 等路径覆盖参数。
- 自带退出看门狗，处理关窗后无窗口残留进程。

**发布**

- [v1.0.0](https://github.com/rto700/SipaNoLauncher/releases/tag/v1.0.0)

## 已知问题

- 开启光线追踪时，ACE 的退出/崩溃处理与 NVIDIA 光追驱动可能在进程退出阶段形成堆锁死锁，导致关窗后残留；关闭光追可规避，看门狗继续兜底清理。详见 README 的“已定位的一类根因”。
