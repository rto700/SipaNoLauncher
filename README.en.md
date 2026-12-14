# SipaHideLauncher

Start *Silver Palace* (CN PC client) **without showing its launcher** on Windows.

> Unofficial. Not affiliated with Elementa Games / Happy Elements. It only automates the official launcher.

## Why this exists

The game client refuses to start on its own: the launcher obtains a one-time launch token from the
server and hands it to the client via the `-Key=<token>` command line, a named shared-memory block and a
named pipe. Without it the client exits within seconds. So there is no way to skip the launcher — only to
hide it.

This tool runs the official launcher **invisibly**, clicks its “开始游戏” (Start Game) button by posting
window messages, and closes it once the game window is up. All you see: one UAC prompt, then the game.

## Features

- Launcher never appears: moved off-screen, removed from taskbar / Alt+Tab / task view / tray
- Single native exe (~23 KB), .NET Framework 4.8 (built into Windows 10/11)
- No injection, no game-file modification, no physical mouse simulation — `PostMessage` only,
  the cursor is never moved and focus is never stolen
- Exit watchdog: the client has a “half shutdown” bug that leaves a 2.4 GB / 0 % CPU ghost process;
  the watchdog reaps it once the window is gone and CPU time stops advancing
- Shortcut argument `--game "<launcher path>"`, or auto-detect from the registry

## Requirements

- Windows 10 / 11 x64
- Official CN launcher installed (`SilverPalaceLauncherCN.exe`)
- .NET Framework 4.8

## Usage

Download `SipaHideLauncher.exe` from Releases (or run `dist\SipaHideLauncher.exe` after building), then double-click it.
No arguments are required: the official launcher is auto-detected from the registry.

If the launcher lives in a non-standard location, pass `--game` (placeholder in angle brackets, use the real full path):

```
SipaHideLauncher.exe --game "<full path to SilverPalaceLauncherCN.exe>"
```

Accept the UAC prompt and wait for the game window.

## Build

```powershell
.\build.ps1          # -> dist\SipaHideLauncher.exe
```

Only the `csc.exe` that ships with the .NET Framework is needed.

## Exit codes

`0` ok · `3` could not create launcher · `4` no launcher window · `5` start button never worked ·
`7` launcher exe not found · `9` unhandled exception

## More

- How it works: [docs/technical-details.md](docs/technical-details.md)
- FAQ: [docs/faq.md](docs/faq.md)

## Disclaimer

This project only launches and clicks the official launcher. It does not inject into or modify the game.
Use at your own risk; it may break whenever the launcher or its checks change.

## License

[MIT](LICENSE)
