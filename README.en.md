# SipaNoLauncher

Start the *Silver Palace* (CN PC client) **without running the official launcher**, with an exit watchdog built in.

> Unofficial project. Not affiliated with Elementa Games / Happy Elements. This tool does not modify game files, but it bypasses the official launcher and reconstructs the local launch handshake with the official `SilverPalaceClient.exe` wrapper and `launcher_ipc.dll`. Use at your own risk; check the game's terms of service and any anti-cheat/account implications yourself.

[中文](README.md) · [Changelog](CHANGELOG.md)

## Why this exists

1. **Bypass the official launcher**: The *Silver Palace* client needs a `-Key` argument, a shared-memory JSON payload, and a named-pipe connection; the official launcher normally creates these. SipaNoLauncher still needs the installed official launcher files (such as `launcher_ipc.dll`, the `SilverPalaceClient.exe` wrapper, and `SilverPalaceLauncherCN.exe`), but it reads those files, device data, and dynamic values, generates the launch data itself, and starts the wrapper directly without running the `SilverPalaceLauncherCN.exe` process. Account login still happens inside the game.
2. **Handle ghost processes**: The official launcher's own cleanup falls short as well: the same ghost process appears even when the game is launched through the official launcher, and the launcher does not clean it up after it exits. After the game window closes, `SilverPalaceClient-Win64-Shipping.exe` sometimes stays alive with no window, almost no CPU progress, and roughly 2.4–4.7 GB of memory still allocated; leftovers consume memory and can interfere with the next launch. SipaNoLauncher stays running as a watchdog after starting the game:
    - a minimized game window still counts as the window being present; it is not treated as a ghost;
    - after the window disappears, it first waits for a normal shutdown;
    - if the cumulative CPU time makes no progress for 5 seconds after the window is gone, or the window has been gone for 30 seconds, it treats the process as a ghost and kills the game, its child processes, and the wrapper;
    - on a normal exit it cleans up the wrapper and exits;
    - at startup it also removes existing windowless game clients.

## Known root cause (reported): ray tracing × ACE exit deadlock

A user's crash-stack investigation indicates that, with ray tracing enabled, the lingering process after closing the game can be explained by an exit-time deadlock:

1. During shutdown, `ucrtbase!execute_onexit_table` invokes the ACE exit callback, which triggers a null-pointer read exception (`0xC0000005`) at `ACE-Base64.dll+0x339C19`.
2. ACE's crash handler then calls `dbgcore!MiniDumpWriteDump` inside the process, suspending the other threads.
3. A D3D background thread is concurrently freeing heap memory inside `ntdll!RtlFreeHeap` while holding the process heap lock; its call stack passes through the NVIDIA ray-tracing related drivers `nvwgf2umx.dll` / `nvrtum64.dll` / `nvcuda64.dll`.
4. With the heap-lock holder suspended, `MiniDumpWriteDump` and that background thread deadlock permanently on the heap lock, so the process cannot exit.

In the reported case, disabling ray tracing allowed the game process to exit normally with no lingering process. This is a compatibility/timing defect between ACE's exit/crash handling and NVIDIA's ray-tracing driver; it is not caused by SipaNoLauncher injection or game-file modifications, and it is neither a classic zombie process nor a memory leak. This is one identified root cause; not every lingering process is necessarily caused by it.

Users running with ray tracing can turn it off in the game settings before exiting; the watchdog remains a fallback for users who keep ray tracing enabled and for other causes of lingering processes.

## Features

- **Does not run the official launcher process**; uses the official wrapper and `launcher_ipc.dll`
- **Dynamic values**: DeviceUDID, active NIC MAC, AES key/iv, `-Key`, shared-memory name, pipe name, ticket timestamp
- **Dynamic AES key/iv extraction** from the installed launcher binary; no fixed constants required (the built-in values are only a fallback)
- **Fixed paths can be overridden** via shortcut arguments: game path, launcher directory, InstallDir, game process name
- **Exit watchdog**: handles the game's "window closes but process stays" ghost-process bug (see "Why this exists")
- **Automatic shader-cache cleanup**: before launch and after the game exits, removes older `.nvph` cache sets owned by this game from `%LOCALAPPDATA%\NVIDIA\DXCache`, keeping the 2 most recently written sets (see "Automatic shader-cache cleanup")
- Single file, .NET Framework 4.8 (built into Windows 10/11), no extra runtime needed

## Automatic shader-cache cleanup

A user reported that "every shader compile causes duplicated shader-cache storage". Investigation results:

- `D3DSCache` is Windows' D3D shader cache, with one store per executable. On this machine, Silver Palace has one active file (about 2.3 GB) and no duplicate; it is not touched by cleanup.
- `.nvph` files in `NVIDIA\DXCache` carry the owning executable name in their header. Before cleanup, this game had 5 cache sets on this machine (9 files, about 1.79 GB), created on Dec 11 and Dec 14. Last writes: `77f0aa1f` on Dec 25, `77f0aa20` on Dec 15; `77f0aa21`–`77f0aa23` have not been written since Dec 14. Old sets do accumulate, but not one fresh duplicate per compile.
- `Saved\PersistentDownloadDir\Paks` (about 42 GB) is versioned game content/shader patches, not duplicate cache; the files do not have identical content and are left alone.
- There is a single `Saved\SilverPalace_PCD3D_SM6.upipelinecache` (about 256 KB).

What the launcher does: before each launch and after the game exits, scan `%LOCALAPPDATA%\NVIDIA\DXCache` and select only `.nvph` files whose header contains this game's executable name (from `--game-process`). Files sharing the last 8 hex characters of the filename belong to the same cache set. The 2 most recently written sets are kept and older sets are deleted. Cleanup is skipped while the game is running; delete failures are only logged and never block startup. It never deletes `D3DSCache`, game files, `PersistentDownloadDir`, or other applications' caches.

On this machine, the first cleanup went from 5 sets / 9 files (about 1.79 GB) to 2 sets, removing 3 old sets (3 files, about 768 MB). If the game later needs content from a removed set, it simply recompiles those shaders; game files are not affected.

## Requirements

- Windows 10 / 11 x64
- Official CN launcher installed (and run at least once to create the device-ID config file)
- `launcher_ipc.dll` present in the launcher version directory
- .NET Framework 4.8

## Usage

Download `SipaNoLauncher.exe` from Releases, or build it to `dist\SipaNoLauncher.exe`.

1. Double-click and accept the UAC prompt (the manifest requires administrator privileges).
2. With no arguments, the tool auto-detects the launcher and game directory from the registry/default locations.
3. Log in normally in the game window. When you close the game, the watchdog cleans up any lingering process.
4. The log is written to `SipaNoLauncher.log` next to the exe.

### Device ID not found?

The device ID is written by the official launcher. SipaNoLauncher tries the following sources in order:

1. The current account's `%APPDATA%\SilverPalaceLauncherCN\data\unique_device_id.conf.dat` (parse the `state` JSON and take the first 36 characters of `fp`);
2. The same config file under other local Windows accounts (the most recently modified valid one);
3. `DeviceUDID` in the global registry key `HKLM\SOFTWARE\Happyelements\SilverPalaceLauncherCN`, which the official launcher also writes.

If it still cannot find a device ID: close the tool, use the **official launcher** (`SilverPalaceLauncherCN.exe`, not SipaNoLauncher) to launch the game to the login screen at least once, then run the tool again. If the UAC prompt used a different administrator account, run the tool under the same Windows account that launched the official launcher. `SipaNoLauncher.log` records the paths tried and the reason for each failure.

### Optional arguments

If omitted, paths are auto-detected. If supplied, manual values take precedence.

| Argument | Description | When omitted |
|---|---|---|
| `--game <path>` | Game/launcher location. Accepts the game root, `SilverPalaceClient.exe`, `SilverPalaceClient-Win64-Shipping.exe`, launcher directory, `SilverPalaceLauncherCN.exe`, or the install root | Auto-detect from registry/default locations |
| `--launcher-dir <path>` | Launcher version directory containing `SilverPalaceLauncherCN.exe` and `launcher_ipc.dll` | Find the latest version from `--game` or the install directory |
| `--install-dir <path>` | `InstallDir` written to the shared-memory JSON (the Paks directory) | Derive `<game root>\SDKGamedata\Paks` |
| `--game-process <name>` | Name of the game process/exe to watch (with or without `.exe`) | `SilverPalaceClient-Win64-Shipping` |

Aliases: `--game` can also be written as `--game-path`, `--launcher`, or `-LauncherExe`; `--name=value` syntax is also accepted. Unknown arguments or missing values cause an error instead of being ignored.

Examples (`<...>` is a placeholder for your real installation):

```text
SipaNoLauncher.exe --game "<Silver Palace directory>"
SipaNoLauncher.exe --game "<launcher version directory>\SilverPalaceLauncherCN.exe"
SipaNoLauncher.exe --game "<Silver Palace directory>" --install-dir "<Silver Palace directory>\SDKGamedata\Paks"
SipaNoLauncher.exe --launcher-dir "<launcher version directory>" --game "<Silver Palace directory>"
```

To pass arguments through a shortcut, edit its Properties → Target and append them after the exe path:

```text
"<full path to SipaNoLauncher.exe>" --game "<Silver Palace directory>"
```

## Values still read dynamically

Every launch reads or generates these again; they are **not manually overridable**:

- **DeviceUDID**: prefer the current account's `%APPDATA%\SilverPalaceLauncherCN\data\unique_device_id.conf.dat` (parse the base64 state JSON and take the first 36 characters of `fp`); if unavailable, try the same config file under other local Windows accounts, then fall back to `DeviceUDID` in `HKLM\SOFTWARE\Happyelements\SilverPalaceLauncherCN`.
- **MAC**: prefer an active physical NIC (prefer the one matching `link` and having an IPv4 gateway); otherwise fall back to `link` in the config.
- **AES key/iv**: scan the installed `SilverPalaceLauncherCN.exe` for adjacent 32-character base64 key and 24-character base64 iv strings (decode to 24/16 bytes and printable ASCII), cross-check the raw ASCII key/iv in the same file; if not found, scan `launchbase_dynamic.dll`; if both fail, fall back to built-in values.
- **`-Key`, shared-memory name, pipe name**: generated/encrypted on every launch.
- **Ticket timestamp and JSON `Timestamp`**.
- **The pipe handshake with the official `launcher_ipc.dll`**.

`env=official_cn_release` and similar constants remain fixed; AES key/iv is extracted dynamically first, with built-in values as fallback only.

## How it works

1. Builds the `-Key` and shared-memory JSON:
   - AES-192-CBC; key/iv extracted from the launcher binary at startup (built-in fallback);
   - `-Key` = Base64(AES("SilverPalace_<32hex>"));
   - shared-memory content = Base64(AES(JSON));
   - Ticket = `||<active NIC MAC>|<local time>|<base64 of the AES key>`.
2. Creates the `SilverPalace_<guid>` shared memory and `_sem` semaphore.
3. Loads the official `launcher_ipc.dll`, creates `\\.\pipe\SPLauncher_<guid>`, and handles the game handshake.
4. Starts the official `SilverPalaceClient.exe` wrapper with `-Key=... -ClickId= --enable-metrics --log-level=info`.
5. Watches the game process/window; if the window disappears and CPU time stops advancing (or a timeout elapses), kills the game, its children, and the wrapper.

### Window recognition (2026-12-24 adaptation)

The main window is now identified by **game process PID + a visible top-level window + window class `UnrealWindow`** (a minimized window still counts as present). It no longer uses the window rectangle size or title. Early versions without class-based matching used the 800×600 threshold only as a heuristic to exclude launcher/IME/tool windows; PID plus class now make that unnecessary, so the size check is removed entirely. With the old threshold, Silver Palace 1.0.0.36 at a 1920×1080 in-game resolution and 200% Windows scaling produced an outer rectangle of about `973×576` (client area about `960×540`), which was misclassified as "window gone"; after 60 seconds the watchdog treated the still-running game process as a ghost and killed it.

## Tested

On the current machine with CN `1.2.8.2416`:

- starts the game without running the official launcher process;
- `LauncherIpcIsAuthenticated()` returns true and the game window appears;
- in-game account login works;
- dynamically read DeviceUDID and MAC match the official values;
- AES key/iv is extracted from the current `SilverPalaceLauncherCN.exe` and the launch/IPC handshake succeeds;
- after closing the game window, the watchdog cleans up the ghost process.
- Shader-cache cleanup passed an isolated-directory test (5 test sets: kept 2 newest, removed 3 oldest; another program's cache was untouched); the first real cleanup removed 3 old sets (about 768 MB).

## Limitations and risks

- Depends on the current launcher/game version's local protocol and file layout; game or launcher updates may break it.
- AES key/iv extraction relies on the launcher storing them as adjacent base64 strings. If this changes to obfuscation/encryption, the extractor may need updating, and the built-in fallback may become stale.
- Currently scans only the launcher exe and `launchbase_dynamic.dll`, not the ~222 MB game executable.
- No hidden-start fallback via the official launcher; this tool only supports the direct-launch path.
- If neither the config file nor the registry value exists, launch the game through the official launcher to the login screen once. This usually means the current Windows account has never run the official launcher (or UAC used a different administrator account).
- Bypassing the official launcher may violate the game's terms and may create anti-cheat/account risk; no guarantee is made. Use at your own risk.
- Only tested on CN `1.2.8.2416` and the current machine.

## Build

Only the `.NET Framework` `csc.exe` that ships with Windows is required; Visual Studio is not needed.

```powershell
.\build.ps1
# output: dist\SipaNoLauncher.exe
```

Use `-OutputDir` to choose another output directory.

## Exit codes

| Code | Meaning |
|---|---|
| 0 | Normal (launch succeeded, a game window is already running, or another instance is already running) |
| 2 | Argument error |
| 3 | Game process did not appear after launch |
| 4 | Game exited during startup |
| 7 | Game/launcher paths or required files not found |
| 8 | Device ID or MAC could not be read |
| 9 | Unhandled exception |

## Disclaimer

This project does not modify game files or inject into the game process, but it bypasses the official launcher's local launch flow. Whether it affects account safety is for the user to judge and bear. It may break when the official launcher or game protocol changes.

## License

[MIT](LICENSE)
