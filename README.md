# SipaNoLauncher

直接启动《白银之城》（Silver Palace，国服 PC 端）客户端，**不启动官方启动器进程**，并自带退出看门狗。

> 非官方项目，与乐元素 / Elementa Games 无关。本工具不修改游戏文件；它绕过官方启动器，使用官方 `SilverPalaceClient.exe` 外壳和 `launcher_ipc.dll` 在本地重建启动握手。是否使用、是否违反游戏用户协议或触发反作弊，请自行判断并承担风险。

[English](README.en.md) · [更新日志](CHANGELOG.md)

## 为什么需要它

1. **绕过官方启动器**：《白银之城》客户端启动需要 `-Key` 参数、共享内存 JSON 和命名管道握手，官方启动器通常负责生成这些数据。本工具仍然需要已安装的官方启动器文件（如 `launcher_ipc.dll`、`SilverPalaceClient.exe` 外壳和 `SilverPalaceLauncherCN.exe`），但读取这些文件、设备信息和动态参数后，会自己生成启动数据并直接拉起外壳，不运行 `SilverPalaceLauncherCN.exe` 进程。账号登录仍在游戏内完成。
2. **处理幽灵进程**：官方启动器自己的收尾也没做好：即使通过官方启动器启动，关闭游戏窗口后也会出现同样的幽灵进程，官方启动器退出后不会清理它。`SilverPalaceClient-Win64-Shipping.exe` 有时不会退出，留在后台变成无窗口、CPU 几乎不增长的残留进程，内存仍占约 2.4–4.7 GB；残留会占用内存，并可能在下次启动时造成干扰。SipaNoLauncher 启动游戏后会常驻运行看门狗：
    - 窗口最小化时仍视为窗口存在，不会当幽灵进程处理；
    - 窗口消失后先等待游戏正常退出；
    - 如果窗口消失后累计 CPU 时间 5 秒没有增长，或窗口消失超过 30 秒，就判定为幽灵进程，杀掉游戏、子进程和外壳进程；
    - 正常退出则清理外壳后退出；
    - 启动时也会先清理已有的无窗口游戏残留。

## 已定位的一类根因：光追 × ACE 退出死锁

有用户通过崩溃栈排查指出，在开启光线追踪时，关闭游戏后的残留进程可以由退出阶段的死锁解释：

1. 退出阶段，`ucrtbase!execute_onexit_table` 调用 ACE 退出回调，在 `ACE-Base64.dll+0x339C19` 触发空指针读取异常（`0xC0000005`）。
2. ACE 的崩溃处理随后在进程内调用 `dbgcore!MiniDumpWriteDump`，挂起其它线程。
3. 此时一个 D3D 后台线程正在 `ntdll!RtlFreeHeap` 中释放堆内存并持有进程堆锁；它的调用栈经过 NVIDIA 光追相关驱动 `nvwgf2umx.dll` / `nvrtum64.dll` / `nvcuda64.dll`。
4. 持有堆锁的后台线程已被挂起，`MiniDumpWriteDump` 与该线程在进程堆锁上形成永久死锁，进程因此无法退出。

该反馈中，关闭光线追踪后游戏进程可以正常退出，残留不再出现。这属于 ACE 的退出/崩溃处理与 NVIDIA 光追驱动的兼容性/时序缺陷，不是 SipaNoLauncher 注入或修改游戏导致的，也不是经典僵尸进程或内存泄漏。这是一类已定位的根因，不代表所有残留都一定由它引起。

开启光线追踪的用户遇到关窗后残留，可在游戏内关闭光线追踪后再退出；看门狗仍作为未关闭光追用户和其它残留原因的兜底清理。

## 特性

- **不运行官方启动器进程**，只使用官方外壳和 `launcher_ipc.dll`
- **动态读取/生成**：DeviceUDID、活动网卡 MAC、AES key/iv、`-Key`、共享内存名、管道名、Ticket 时间戳
- **AES key/iv 动态提取**：启动时扫描当前安装的启动器二进制，不依赖固定常量；内置值仅作兜底
- **固定路径可覆盖**：游戏路径、启动器目录、InstallDir、游戏进程名都能在快捷方式里追加参数
- **退出看门狗**：应对游戏“关窗后进程不退”的幽灵进程（见“为什么需要它”）
- **着色器缓存自动清理**：启动前和游戏退出后，清理本游戏在 `%LOCALAPPDATA%\NVIDIA\DXCache` 中较旧的 `.nvph` 缓存集，保留最近写入的 2 套（见“着色器缓存自动清理”）
- 单文件，.NET Framework 4.8（Windows 10/11 自带），无需额外运行时

## 着色器缓存自动清理

有人反馈“每次编译着色器会导致着色器缓存重复储存”。核查结果：

- `D3DSCache` 是 Windows 的 D3D 着色器缓存，每个 exe 各有一份。本机《白银之城》只有一个活动文件（约 2.3 GB），没有发现重复副本；它不在自动清理范围。
- `NVIDIA\DXCache` 的 `.nvph` 文件头部会记录所属 exe。本机清理前属于本游戏的有 5 套缓存集（9 个文件，约 1.79 GB），创建于 12 月 11 日和 14 日。最后写入时间：`77f0aa1f` 为 12 月 25 日，`77f0aa20` 为 12 月 15 日；`77f0aa21`～`77f0aa23` 自 12 月 14 日后未再更新。这里确实会累积旧缓存，但并非每次编译都会新增一份。
- `Saved\PersistentDownloadDir\Paks` 约 42 GB 是按版本下载的游戏内容/着色器补丁，不是重复缓存；不同文件内容并不相同，未纳入清理。
- `Saved\SilverPalace_PCD3D_SM6.upipelinecache` 只有一个，约 256 KB。

处理方式：每次启动前和游戏退出后，扫描 `%LOCALAPPDATA%\NVIDIA\DXCache`，只处理文件头含本游戏 exe 名（由 `--game-process` 决定）的 `.nvph`。文件名后 8 位相同的文件属于同一缓存集；保留最近写入的 2 套，删除更旧的缓存集。游戏仍在运行时跳过；删除失败只写日志，不影响启动。不会删除 `D3DSCache`、游戏文件、`PersistentDownloadDir` 或其它程序的缓存。

本机实测清理前为 5 套 9 个文件（约 1.79 GB）；第一次清理删除 3 套旧缓存集（3 个文件，约 768 MB），保留 2 套。旧缓存删除后，如果游戏以后用到其中内容，只会重新编译对应着色器，不会损坏游戏。

## 系统要求

- Windows 10 / 11 x64
- 已安装官方的国服启动器，并至少正常启动过一次以生成设备 ID 配置文件
- 启动器版本目录下存在 `launcher_ipc.dll`
- .NET Framework 4.8

## 使用

从 Releases 下载 `SipaNoLauncher.exe`，或自行编译得到 `dist\SipaNoLauncher.exe`。

1. 双击运行，接受 UAC（程序清单要求管理员权限）。
2. 不带参数时，自动通过注册表/默认目录定位启动器和游戏目录。
3. 游戏窗口出现后正常登录；关闭游戏后看门狗会清理残留进程。
4. 日志写入 exe 同目录的 `SipaNoLauncher.log`。

### 读不到设备 ID？

设备 ID 由官方启动器写入，本工具按以下顺序读取：

1. 当前账号的 `%APPDATA%\SilverPalaceLauncherCN\data\unique_device_id.conf.dat`（解析 `state` JSON，取 `fp` 前 36 位）；
2. 其他本机 Windows 账号的同一配置文件（取最后修改时间最新的一份）；
3. 官方启动器同时写入的全局注册表 `HKLM\SOFTWARE\Happyelements\SilverPalaceLauncherCN` 中的 `DeviceUDID`。

如果仍读不到：关闭本工具，用**官方启动器**（`SilverPalaceLauncherCN.exe`，不是 SipaNoLauncher）启动游戏到登录界面至少一次，再运行本工具。若 UAC 弹窗使用的是另一个管理员账号，建议改用运行官方启动器的同一个 Windows 账号运行本工具。`SipaNoLauncher.log` 会记录尝试过的路径和失败原因。

### 可选参数

不填写时使用自动定位；填写后优先使用手动值。

| 参数 | 说明 | 不填写时 |
|---|---|---|
| `--game <路径>` | 游戏/启动器位置。可填游戏目录、`SilverPalaceClient.exe`、`SilverPalaceClient-Win64-Shipping.exe`、启动器目录、`SilverPalaceLauncherCN.exe` 或安装根目录 | 自动通过注册表/默认目录定位 |
| `--launcher-dir <路径>` | 启动器版本目录（包含 `SilverPalaceLauncherCN.exe` 和 `launcher_ipc.dll`） | 从 `--game` 或安装目录自动寻找最新版本 |
| `--install-dir <路径>` | 写入共享内存 JSON 的 `InstallDir`（Paks 目录） | 由游戏目录推导 `SDKGamedata\Paks` |
| `--game-process <名称>` | 要监视的游戏进程/exe 名称，可带或不带 `.exe` | `SilverPalaceClient-Win64-Shipping` |

别名：`--game` 也可写作 `--game-path` / `--launcher` / `-LauncherExe`；也支持 `--参数=值` 形式。未知参数或缺失参数值会报错退出，不会静默忽略。

示例（`<...>` 表示按实际安装位置填写）：

```text
SipaNoLauncher.exe --game "<Silver Palace 目录>"
SipaNoLauncher.exe --game "<启动器版本目录>\SilverPalaceLauncherCN.exe"
SipaNoLauncher.exe --game "<Silver Palace 目录>" --install-dir "<Silver Palace 目录>\SDKGamedata\Paks"
SipaNoLauncher.exe --launcher-dir "<启动器版本目录>" --game "<Silver Palace 目录>"
```

快捷方式里可在“属性 → 目标”一栏，把参数追加到 exe 路径后面：

```text
"<SipaNoLauncher.exe 的完整路径>" --game "<Silver Palace 目录>"
```

## 仍然动态读取的参数

每次启动都会重新读取或生成，**不提供手动覆盖**：

- **DeviceUDID**：优先读当前账号的 `%APPDATA%\SilverPalaceLauncherCN\data\unique_device_id.conf.dat`（解析 state JSON，取 `fp` 前 36 位）；读不到时尝试其他本机 Windows 账号的同一配置文件，再回退到注册表 `HKLM\SOFTWARE\Happyelements\SilverPalaceLauncherCN\DeviceUDID`。
- **MAC**：优先选择活动物理网卡（匹配配置里的 `link`、有 IPv4 网关者优先），否则回退到配置里的 `link`。
- **AES key/iv**：启动时扫描当前安装的 `SilverPalaceLauncherCN.exe`，寻找相邻的 32 字符 base64 key 和 24 字符 base64 iv（解码后为 24/16 字节且是 ASCII），并用文件里的原始 ASCII key/iv 做交叉校验；找不到再尝试 `launchbase_dynamic.dll`；都失败才使用内置回退值。
- **`-Key`、共享内存名、管道名**：每次随机/加密生成。
- **Ticket 时间戳和 JSON 内的 `Timestamp`**。
- **官方 `launcher_ipc.dll` 的管道握手**。

`env=official_cn_release` 等仍固定；AES key/iv 优先动态提取，内置值仅作兜底。

## 工作原理

1. 构造 `-Key` 和共享内存 JSON：
   - AES-192-CBC，key/iv 启动时从启动器二进制动态提取（内置值兜底）；
   - `-Key` = Base64(AES("SilverPalace_<32hex>"))；
   - 共享内存内容 = Base64(AES(JSON))；
   - Ticket = `||<当前活动网卡MAC>|<本地时间>|<AES key 的 base64>`。
2. 创建 `SilverPalace_<guid>` 共享内存和 `_sem` 信号量。
3. 加载官方 `launcher_ipc.dll`，创建 `\\.\pipe\SPLauncher_<guid>` 并处理游戏握手。
4. 以 `-Key=... -ClickId= --enable-metrics --log-level=info` 启动官方 `SilverPalaceClient.exe` 外壳。
5. 监视游戏进程/窗口；窗口消失后若 CPU 不再推进或超时，杀掉游戏、子进程和外壳进程。

### 窗口识别（2026-12-24 适配）

主窗口识别现在是 **游戏进程 PID + 可见顶层窗 + 类名 `UnrealWindow`**（最小化仍视为窗口存在），不再检查窗口矩形尺寸，也不再依赖窗口标题。早期没有按类名识别时，800×600 只是一个用来排除启动器、IME、小工具窗的启发式；现在 PID 与类名已经足够，所以这一整块尺寸判断已删除。旧阈值在《白银之城》1.0.0.36 / 1920×1080 分辨率、200% 系统缩放下会得到约 `973×576` 的外框（客户区约 `960×540`），会被误判成“窗口消失”，随后 watchdog 把仍然正常的游戏进程杀掉。

## 已验证

当前机器、国服 `1.2.8.2416` 上已验证：

- 不启动官方启动器进程即可拉起游戏；
- `LauncherIpcIsAuthenticated()` 通过，游戏窗口出现；
- 游戏内账号登录正常；
- 动态读取的 DeviceUDID、MAC 与官方一致；
- AES key/iv 已从当前 `SilverPalaceLauncherCN.exe` 动态提取，并成功完成启动与 IPC 认证；
- 关闭游戏窗口后，看门狗成功清理幽灵进程。
- 着色器缓存自动清理通过隔离目录测试（5 套测试缓存保留最近 2 套、删除 3 套，其它程序的缓存不受影响）；本机首次清理删除 3 套旧缓存（约 768 MB）。

## 限制与风险

- 依赖当前官方启动器/游戏版本的本地启动协议和文件布局；游戏或启动器更新后可能失效。
- AES key/iv 的提取依赖启动器把 key/iv 以“相邻 base64 字符串”的形式存放；若未来改为混淆/加密，可能需要适配，内置兜底也会过期。
- 目前只扫描启动器 exe 和 `launchbase_dynamic.dll`，不扫描约 222 MB 的游戏本体。
- 没有保留“官方启动器隐藏启动”的线上回退逻辑；本工具只走直接启动。
- 若配置文件和注册表都读不到，需要先用官方启动器正常启动游戏到登录界面一次；这通常意味着当前 Windows 账号没有运行过官方启动器（或 UAC 使用了另一个管理员账号）。
- 绕过官方启动器是否违反游戏用户协议、是否触发反作弊或带来账号风险，本项目不作保证；请自行判断并承担风险。
- 仅测试了国服 `1.2.8.2416` 和当前机器。

## 从源码编译

只需要 Windows 自带的 .NET Framework csc（Win10/11 自带），无需 Visual Studio：

```powershell
.\build.ps1
# 产物：dist\SipaNoLauncher.exe
```

可通过 `-OutputDir` 指定其他输出目录。

## 退出码

| 码 | 含义 |
|---|---|
| 0 | 正常（启动成功、已有游戏窗口运行，或已有实例运行） |
| 2 | 参数错误 |
| 3 | 启动后未找到游戏进程 |
| 4 | 游戏在启动阶段退出 |
| 7 | 找不到游戏/启动器路径或必要文件 |
| 8 | 读不到设备 ID 或 MAC |
| 9 | 未处理异常 |

## 免责声明

本项目不修改游戏文件、不注入游戏进程，但会绕过官方启动器的本地启动流程。是否使用、是否影响账号安全由使用者自行判断并承担风险；官方调整启动器或游戏协议后本工具可能失效。

## 许可

[MIT](LICENSE)
