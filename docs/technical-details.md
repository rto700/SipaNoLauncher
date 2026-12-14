# 技术细节

本文记录实现依据、实测结论和踩过的坑。所有日志片段来自真实的 Windows 11 + RTX 4090 Laptop（外接显卡坞）环境。

## 1. 为什么不能直接启动游戏本体

直接运行 `SilverPalace\SilverPalaceClient.exe`（或 `Binaries\Win64\SilverPalaceClient-Win64-Shipping.exe`）时，
引擎能起来、UI 能出现，但 **12 秒左右自动退出**，日志里是：

```
HeSDKLog: Display: CmdLine key not found: -Key= (CmdLine: )
HeSDKLog: Display: [HeSDK] SharedMemory skipped: no Key on command line
HeSDKLog: Display: IpcPipeNamea is Empty
```

伪造一个 `-Key=dummy` 会变成 `SharedMemory invalid, will retry later`，能多撑十几到几十秒，仍然退出。

启动器侧的逻辑（从 `SilverPalaceLauncherCN.exe` 的字符串可以读到）：

```
-Key=%1
-ClickId=%1
createSharedMemory / prepareIpcPipe / ipc pipe ready
共享内存字段：Ticket | InstallDir | Timestamp | SubPlatform | TrackId | DeviceUDID | IpcPipeName
环境变量：HESDK_LAUNCHER_DIR
```

即：启动器登录后拿到**服务端签发的一次性 Ticket**，写进具名共享内存，开一个命名管道，
再把 `-Key`（共享内存 key）和 `-ClickId` 传给本体；本体 attach 共享内存、连管道，才算合法启动。

结论：真正“免启动器”必须自己复刻登录 + 共享内存 + 管道协议，等于重写一个启动器。
本项目选择**不碰校验**，只把官方启动器隐身化并自动化点击。

## 2. 隐身：让启动器窗口“不存在”

启动器是 Qt 6 应用，主窗口类名 `Qt693QWindowOwnDCIcon`，默认 2592×1472 物理像素（逻辑 1296×736）。

依次做四件事：

1. **不换桌面**。直觉上会把启动器扔到隐藏桌面（`CreateDesktop`），但游戏进程会继承启动器的桌面，
   结果游戏窗口也在隐藏桌面上——用户看不到。所以必须让启动器留在正常桌面。
2. **移出屏幕**：`SetWindowPos(hwnd, -4000, -4000)`。Qt 启动完成后会自己居中一次（约 1.4 s），
   所以每 25 ms 检查一次，回到屏幕内就再挪走，直到游戏窗口出现。
3. **摘任务栏 / Alt+Tab**：`SetWindowLongPtr(GWL_EXSTYLE, ... | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE)`
   \+ `ITaskbarList::DeleteTab(hwnd)`。
4. **删托盘图标**：`Shell_NotifyIcon(NIM_DELETE)`，hWnd 用启动器自己的 `QTrayIconMessageWindow`，
   uID 从 0 试到 5。

## 3. 点击：不是模拟鼠标

用 `PostMessage` 往窗口投递：

```
WM_MOUSEMOVE → WM_LBUTTONDOWN → WM_LBUTTONUP
```

坐标是客户区坐标，放在 lParam 里（`y << 16 | x`）。

优点：不调用 `SendInput` / `mouse_event` / `SetCursorPos`，光标不动、不抢焦点、不阻塞用户操作。
限制：只对“走窗口消息”的控件有效。启动器是 Qt Widgets/QML，走 Windows 消息，实测可用。

### 两套坐标模型

校准时量到「开始游戏」按钮中心在 `(2229, 1178)`（客户区 2592×1472，DPI 200%）：

| 模型 | 公式 | 适用 |
|---|---|---|
| 相对 | `x = 宽 × 0.860`，`y = 高 × 0.800` | UI 整体等比缩放（DPI 变化） |
| 锚定 | `x = 宽 − 181.5 × (dpi/96)`，`y = 高 − 147.0 × (dpi/96)` | 按钮固定在右下角、边距固定 |

当前配置下两者落点完全一致 `(2229,1178)`。点击时交替使用：第 1 次锚定，失败 4 秒后换相对，最多 8 次。

实测：用 `QT_SCALE_FACTOR=0.75` 模拟 UI 缩放，客户区变成 1944×1104：

```
click #1 at (1581,810) model=anchor   -> 未命中
click #2 at (1672,883) model=relative -> 命中，0.25 秒后游戏进程出现
```

### 关于窗口尺寸 / 分辨率

`SetWindowPos` 改尺寸返回 `TRUE` 但矩形不变（`144,124,2736,1596`），说明 Qt 把窗口设成固定尺寸，
**用户无法拉伸**。所以真正会变的只有 DPI 和分辨率，而这两者下窗口逻辑尺寸（1296×736）不变，
相对模型恒成立；exe 自己声明 PerMonitorV2 DPI 感知，读到的客户区是真实物理像素。

## 4. 启动器必须“等游戏窗口出现再关”

早期实现里游戏进程一出现就关启动器（约启动后 3 秒），结果游戏会跟着掉（`game process exited during boot`）。
现在改为：持续守着启动器（挪屏 + 摘任务栏 + 删托盘），直到游戏自己的窗口（`UnrealWindow`，≥800×600 可见）
出现再等 3 秒，才杀掉启动器和 monitor。

## 5. 退出看门狗：为什么需要、怎么判定

游戏客户端有“退到一半卡住”的缺陷：你关掉游戏窗口后，进程不退出，以 **2.4 GB 内存 / 0% CPU** 挂着。
对比实验（同一台机器、同一个 Windows）：

| 游戏 | 引擎 | 退出后残留 |
|---|---|---|
| 鸣潮 | UE | 无，干净退出 |
| 白银之城 | UE5 | 进程残留，窗口已销毁，网络模块 `ShutdownAllWorkers` 后无下文 |

所以这是游戏侧收尾缺陷（大概率卡在 CEF / 自研 SDK / 反作弊之一的 Shutdown），不是 UE 通病。
System 日志里没有 TDR / WHEA，也不是显卡问题。

看门狗每 1 秒检查：

1. 进程消失 → 正常退出，收工（顺带清理可能残留的 wrapper）；
2. 主窗口消失 → 进入判定；
3. 连续 **5 秒**累计 CPU 时间不增长，或窗口消失满 **30 秒** → 判定卡死，杀掉游戏 + 子进程（CEF 渲染进程）+ wrapper。

为什么不用“0% CPU”：瞬时 0% 在等网络、写盘、登录页闲置时都会出现，会误杀正在落盘的退出流程。
累计 CPU 时间停止增长才是“真的不动了”。

## 6. 权限与 UAC

`SilverPalaceLauncherCN.exe` 清单为 `requireAdministrator`，运行时是高完整性进程：

- 普通权限 `CreateProcess` 直接失败（`ERROR_ELEVATION_REQUIRED` 740）
- 普通权限 `PostMessage` 到高完整性窗口会被 UIPI 拦截

所以本 exe 自己也声明 `requireAdministrator`，双击即弹 UAC；不需要再用 shell 包装。
想彻底免 UAC 只能改成“最高权限计划任务”，本项目没有做。

## 7. 相关现象（非本工具问题，供参考）

游戏每次启动都会重新编译管线状态对象（PSO），日志：

```
LogD3D12RHI: Display: Not using pipeline state disk cache per r.D3D12.PSO.DiskCache=0
LogD3D12RHI: Display: Not using driver-optimized pipeline state disk cache per r.D3D12.PSO.DriverOptimizedDiskCache=0
```

这是游戏自己在配置里关掉的（`[SystemSettings]` / 设备配置层 / `-ExecCmds` 三种覆盖都试过，均无效），
与是否外接显卡无关。
