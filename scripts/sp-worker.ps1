# Silver Palace quick-start worker.
# Runs ELEVATED. Starts the official launcher on a private (invisible) desktop,
# clicks "Start Game" by coordinates, waits for the game process, then kills the launcher.
# All windows stay on the hidden desktop, so nothing appears on the user's screen.

param(
    [switch]$CalibrateVisible,
    [switch]$Force,
    [string]$LauncherExe = '',
    [string]$GameProcess = 'SilverPalaceClient-Win64-Shipping',
    [string[]]$LauncherProcesses = @('SilverPalaceLauncherCN','SilverPalaceMonitorCN'),
    [int[]]$KillPids = @(),
    [int]$LaunchTimeoutSec = 90,
    [int]$ClickRetries = 5,
    [int]$GhostGraceSec = 5,
    [int]$GhostMaxWaitSec = 30,
    [double]$RelX = 0.860,
    [double]$RelY = 0.800,
    [double]$AnchorRight = 181.5,
    [double]$AnchorBottom = 147.0
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$log  = Join-Path $root 'sp-worker.log'
function Log([string]$m) {
    $line = "[{0}] {1}" -f (Get-Date -Format 'HH:mm:ss.fff'), $m
    Add-Content -Path $log -Value $line -Encoding UTF8
    Write-Host $line
}
trap {
    try { Log ("EXCEPTION: " + $_.Exception.GetType().FullName + ": " + $_.Exception.Message + " @line " + $_.InvocationInfo.ScriptLineNumber) } catch { }
    exit 9
}

function Test-VisibleWindow([int]$procId) {
    if ($procId -le 0) { return $false }
    try {
        foreach ($w in [SPWin]::WindowsOf($hDef, $procId)) {
            $p = $w -split '\|'
            if ($p.Length -lt 5 -or $p[1] -ne 'V') { continue }
            $rr = $p[2] -split ','
            if (([int]$rr[2] - [int]$rr[0]) -ge 800 -and ([int]$rr[3] - [int]$rr[1]) -ge 600) { return $true }
        }
    } catch { }
    return $false
}

function Get-GameWindowHandle([int]$procId) {
    try {
        foreach ($w in [SPWin]::WindowsOf($hDef, $procId)) {
            $p = $w -split '\|'
            if ($p.Length -lt 5 -or $p[1] -ne 'V') { continue }
            $rr = $p[2] -split ','
            if (([int]$rr[2] - [int]$rr[0]) -ge 800 -and ([int]$rr[3] - [int]$rr[1]) -ge 600) { return [IntPtr][int64]$p[0] }
        }
    } catch { }
    return [IntPtr]::Zero
}

function Get-LauncherWindowHandle([int]$procId) {
    try {
        foreach ($w in [SPWin]::WindowsOf($hDef, $procId)) {
            $p = $w -split '\|'
            if ($p.Length -lt 5) { continue }
            if ($p[4] -eq '') { continue }
            if ($p[3] -notlike '*QWindow*') { continue }
            $rr = $p[2] -split ','
            if (([int]$rr[2] - [int]$rr[0]) -ge 1200 -and ([int]$rr[3] - [int]$rr[1]) -ge 700) { return [IntPtr][int64]$p[0] }
        }
    } catch { }
    return [IntPtr]::Zero
}

function Test-GameWindow([int]$procId, [IntPtr]$h) {
    if ($h -ne [IntPtr]::Zero -and [SPWin]::IsWindow($h)) {
        if (-not [SPWin]::IsWindowVisible($h)) { return $false }
        $rr = [SPWin]::RectOf($h) -split ','
        return (([int]$rr[2] - [int]$rr[0]) -ge 800 -and ([int]$rr[3] - [int]$rr[1]) -ge 600)
    }
    return ((Get-GameWindowHandle $procId) -ne [IntPtr]::Zero)
}

$dpiCode = @'
using System;
using System.Runtime.InteropServices;
public class DpiFix {
  [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  public static void Enable() {
    try { if (!SetProcessDpiAwarenessContext(new IntPtr(-4))) { SetProcessDPIAware(); } } catch { try { SetProcessDPIAware(); } catch { } }
  }
}
'@
Add-Type -TypeDefinition $dpiCode -Language CSharp -ErrorAction SilentlyContinue
[DpiFix]::Enable()

$code = @'
using System;
using System.Text;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Drawing;
using System.Drawing.Imaging;

public class SPWin {
  [DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
  public static extern IntPtr CreateDesktop(string name, IntPtr dev, IntPtr devmode, int flags, uint access, IntPtr sa);
  [DllImport("user32.dll", SetLastError=true)] public static extern bool CloseDesktop(IntPtr h);
  [DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
  public static extern IntPtr OpenDesktop(string name, int flags, bool inherit, uint access);
  [DllImport("user32.dll")] public static extern bool EnumDesktopWindows(IntPtr desk, EnumProc cb, IntPtr l);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowTextW(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassNameW(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
  [DllImport("user32.dll", SetLastError=true)] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h, int x, int y, int w, int hh, bool repaint);
  [DllImport("user32.dll", SetLastError=true)] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
  public static string RectOf(IntPtr h) {
    RECT rc; GetWindowRect(h, out rc);
    return rc.Left + "," + rc.Top + "," + rc.Right + "," + rc.Bottom;
  }
  static volatile bool keepRun;
  static IntPtr keepH;
  public static int KeepMoves;
  public static void StartKeepOffscreen(IntPtr h) {
    keepH = h; keepRun = true; KeepMoves = 0;
    var t = new System.Threading.Thread(() => {
      while (keepRun) {
        try {
          RECT rc; GetWindowRect(keepH, out rc);
          if (rc.Left > -3000) { SetWindowPos(keepH, IntPtr.Zero, -4000, -4000, 0, 0, 0x0015); KeepMoves++; }
        } catch { }
        System.Threading.Thread.Sleep(15);
      }
    });
    t.IsBackground = true; t.Start();
  }
  public static void StopKeepOffscreen() { keepRun = false; }

  [ComImport, Guid("56FDF344-FD6D-11d0-958A-006097C9A090")] class CTaskbarList { }
  [ComImport, Guid("EA1AFB91-9E28-4B86-90E9-9E9F8A5EEA84"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface ITaskbarList {
    void HrInit();
    void AddTab(IntPtr hwnd);
    void DeleteTab(IntPtr hwnd);
    void ActivateTab(IntPtr hwnd);
    void SetActiveAlt(IntPtr hwnd);
  }
  [DllImport("user32.dll", EntryPoint="GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr h, int idx);
  [DllImport("user32.dll", EntryPoint="SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr h, int idx, IntPtr val);

  public static bool HideFromTaskbar(IntPtr h) {
    bool ok = false;
    try {
      long ex = GetWindowLongPtr(h, -20).ToInt64();
      long want = ex | 0x00000080L | 0x08000000L;   // WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE
      if (ex != want) { SetWindowLongPtr(h, -20, new IntPtr(want)); ok = true; }
      var tbl = (ITaskbarList)new CTaskbarList();
      tbl.HrInit();
      tbl.DeleteTab(h);
      ok = true;
    } catch { }
    return ok;
  }

  [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
  public struct NOTIFYICONDATA {
    public int cbSize;
    public IntPtr hWnd;
    public uint uID;
    public uint uFlags;
    public uint uCallbackMessage;
    public IntPtr hIcon;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] public string szTip;
    public uint dwState;
    public uint dwStateMask;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst=256)] public string szInfo;
    public uint uVersion;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst=64)] public string szInfoTitle;
    public uint dwInfoFlags;
    public Guid guidItem;
    public IntPtr hBalloonIcon;
  }
  [DllImport("shell32.dll", CharSet=CharSet.Unicode)]
  static extern bool Shell_NotifyIcon(uint msg, ref NOTIFYICONDATA data);
  public static bool DeleteTrayIcon(IntPtr trayHwnd) {
    if (trayHwnd == IntPtr.Zero) return false;
    bool any = false;
    for (uint id = 0; id <= 5; id++) {
      var d = new NOTIFYICONDATA();
      d.cbSize = Marshal.SizeOf(typeof(NOTIFYICONDATA));
      d.hWnd = trayHwnd;
      d.uID = id;
      try { if (Shell_NotifyIcon(2, ref d)) any = true; } catch { }
    }
    return any;
  }
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
  public static extern bool CreateProcess(string app, StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags,
      IntPtr env, string cwd, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
  [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
  [DllImport("kernel32.dll")] public static extern uint GetLastError();

  public struct RECT { public int Left, Top, Right, Bottom; }
  [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
  public struct STARTUPINFO {
    public int cb; public string lpReserved; public string lpDesktop; public string lpTitle;
    public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
    public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
  }
  public struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }
  public delegate bool EnumProc(IntPtr h, IntPtr l);

  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  public static List<string> WindowsOf(IntPtr desk, int pid) {
    var all = Windows(desk);
    var res = new List<string>();
    foreach (var s in all) {
      var p = s.Split('|');
      uint wpid;
      GetWindowThreadProcessId((IntPtr)long.Parse(p[0]), out wpid);
      if ((int)wpid == pid) res.Add(s);
    }
    return res;
  }
  public static List<string> Windows(IntPtr desk) {
    var list = new List<string>();
    EnumDesktopWindows(desk, (h, l) => {
      var sb = new StringBuilder(512); GetWindowTextW(h, sb, 512);
      var cls = new StringBuilder(256); GetClassNameW(h, cls, 256);
      RECT rc; GetWindowRect(h, out rc);
      list.Add(h.ToInt64() + "|" + (IsWindowVisible(h) ? "V" : "H") + "|" + rc.Left + "," + rc.Top + "," + rc.Right + "," + rc.Bottom + "|" + cls + "|" + sb);
      return true;
    }, IntPtr.Zero);
    return list;
  }
  public static bool Shot(IntPtr h, string path) {
    RECT rc; GetWindowRect(h, out rc);
    int w = rc.Right - rc.Left, hh = rc.Bottom - rc.Top;
    if (w <= 0 || hh <= 0) return false;
    using (var bmp = new Bitmap(w, hh))
    using (var g = Graphics.FromImage(bmp)) {
      IntPtr hdc = g.GetHdc();
      bool ok = PrintWindow(h, hdc, 2);
      g.ReleaseHdc(hdc);
      if (!ok) return false;
      bmp.Save(path, ImageFormat.Png);
    }
    return true;
  }
  public static bool ScreenShot(IntPtr h, string path) {
    RECT rc; GetWindowRect(h, out rc);
    int w = rc.Right - rc.Left, hh = rc.Bottom - rc.Top;
    if (w <= 0 || hh <= 0) return false;
    using (var bmp = new Bitmap(w, hh))
    using (var g = Graphics.FromImage(bmp)) {
      g.CopyFromScreen(rc.Left, rc.Top, 0, 0, new Size(w, hh));
      bmp.Save(path, ImageFormat.Png);
    }
    return true;
  }
}
'@
if (-not ('SPWin' -as [type])) { Add-Type -TypeDefinition $code -Language CSharp -ReferencedAssemblies System.Drawing }

$launcherExe = $LauncherExe
$gameProc    = $GameProcess

function Resolve-LauncherExe([string]$explicit) {
    if ($explicit -and (Test-Path -LiteralPath $explicit)) { return $explicit }
    $roots = New-Object System.Collections.Generic.List[string]
    $keys = @(
        'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*',
        'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*',
        'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*'
    )
    foreach ($k in $keys) {
        foreach ($e in @(Get-ItemProperty $k -ErrorAction SilentlyContinue)) {
            $loc = $e.InstallLocation
            $ico = $e.DisplayIcon
            if (($loc -and $loc -like '*SilverPalace*') -or ($ico -and $ico -like '*SilverPalace*')) {
                if ($loc) { $roots.Add($loc) }
                elseif ($ico) { $roots.Add((Split-Path (($ico -replace '"','').Split(',')[0]) -Parent)) }
            }
        }
    }
    $roots.Add((Join-Path $env:ProgramFiles 'SilverPalaceLauncherCN'))
    $roots.Add((Join-Path ${env:ProgramFiles(x86)} 'SilverPalaceLauncherCN'))
    $roots.Add((Join-Path $env:LOCALAPPDATA 'SilverPalaceLauncherCN'))
    foreach ($r in ($roots | Select-Object -Unique)) {
        if (-not $r -or -not (Test-Path -LiteralPath $r)) { continue }
        $cands = @()
        $direct = Join-Path $r 'SilverPalaceLauncherCN.exe'
        if (Test-Path -LiteralPath $direct) { $cands += $direct }
        foreach ($d in @(Get-ChildItem -LiteralPath $r -Directory -ErrorAction SilentlyContinue)) {
            $x = Join-Path $d.FullName 'SilverPalaceLauncherCN.exe'
            if (Test-Path -LiteralPath $x) { $cands += $x }
        }
        if ($cands.Count -gt 0) {
            return ($cands | Sort-Object -Descending -Property @{ Expression = { $n = Split-Path (Split-Path $_ -Parent) -Leaf; $v = [version]'0.0'; try { $v = [version]$n } catch { }; $v } } | Select-Object -First 1)
        }
    }
    return ''
}

$launcherExe = Resolve-LauncherExe $launcherExe
if (-not $launcherExe) {
    Log "launcher exe not found (pass -LauncherExe <path>, or --game in the shortcut)"
    exit 7
}
$launcherDir = Split-Path -Parent $launcherExe
Log ("launcher: " + $launcherExe)
Log ("game process: " + $gameProc)

Log ("worker start. elevated=" + ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator) + " force=$Force")

if (-not $CalibrateVisible -and -not $Force) {
    $running = @(Get-Process -Name $gameProc -ErrorAction SilentlyContinue)
    if ($running.Count -gt 0) {
        $hDef0 = [SPWin]::OpenDesktop('Default', 0, $false, 0x0041)
        $withWindow = @()
        foreach ($g in $running) {
            $has = $false
            foreach ($w in [SPWin]::WindowsOf($hDef0, $g.Id)) {
                $p = $w -split '\|'
                if ($p.Length -lt 5 -or $p[1] -ne 'V') { continue }
                $rr = $p[2] -split ','
                if (([int]$rr[2] - [int]$rr[0]) -ge 800 -and ([int]$rr[3] - [int]$rr[1]) -ge 600) { $has = $true; break }
            }
            if ($has) { $withWindow += $g.Id }
        }
        if ($withWindow.Count -gt 0) { Log ("game already running with window: " + ($withWindow -join ',')); exit 0 }
        Log ("killing stale windowless clients: " + (($running | ForEach-Object { $_.Id }) -join ','))
        $running | ForEach-Object { try { Stop-Process -Id $_.Id -Force -ErrorAction Stop } catch { Log ("kill " + $_.Id + " failed: " + $_.Exception.Message) } }
        Start-Sleep -Milliseconds 1200
    }
}

if ($CalibrateVisible) {
    foreach ($n in $LauncherProcesses) {
        Get-Process -Name $n -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    }
    Start-Sleep -Milliseconds 800
    $siV = New-Object 'SPWin+STARTUPINFO'
    $siV.cb = [System.Runtime.InteropServices.Marshal]::SizeOf($siV)
    $siV.lpDesktop = 'winsta0\default'
    $piV = New-Object 'SPWin+PROCESS_INFORMATION'
    $cmdV = New-Object System.Text.StringBuilder ('"' + $launcherExe + '"')
    $okV = [SPWin]::CreateProcess($launcherExe, $cmdV, [IntPtr]::Zero, [IntPtr]::Zero, $false, 0, [IntPtr]::Zero, $launcherDir, [ref]$siV, [ref]$piV)
    Log "visible launcher started: $okV pid=$($piV.dwProcessId)"
    $hDef = [SPWin]::OpenDesktop('Default', 0, $false, 0x0041)
    Log "default desktop handle: $hDef"
    $winV = $null
    $swV = [Diagnostics.Stopwatch]::StartNew()
    while ($swV.Elapsed.TotalSeconds -lt 60) {
        Start-Sleep -Milliseconds 700
        foreach ($w in [SPWin]::WindowsOf($hDef, $piV.dwProcessId)) {
            $p = $w -split '\|'
            if ($p.Length -lt 5) { continue }
            if ($p[4] -eq '' ) { continue }
            $r = $p[2] -split ','
            if (([int]$r[2] - [int]$r[0]) -ge 800 -and ([int]$r[3] - [int]$r[1]) -ge 500) { $winV = $w; break }
        }
        if ($winV) { break }
    }
    if (-not $winV) { Log 'visible: no window'; exit 6 }
    Log "visible window: $winV"
    $hwndV = [IntPtr][int64](($winV -split '\|')[0])
    [SPWin]::SetForegroundWindow($hwndV) | Out-Null
    Start-Sleep -Seconds 8
    [SPWin]::MoveWindow($hwndV, 0, 0, 1280, 760, $true) | Out-Null
    Start-Sleep -Seconds 4
    Log ("touch1 printwindow: " + [SPWin]::Shot($hwndV, (Join-Path $root 'launcher-fit1.png')))
    $rc0 = New-Object 'SPWin+RECT'
    [SPWin]::GetClientRect($hwndV, [ref]$rc0) | Out-Null
    Log ("fit client " + ($rc0.Right - $rc0.Left) + "x" + ($rc0.Bottom - $rc0.Top))
    foreach ($n in 1..4) {
        $lp = [IntPtr]((400 -shl 16) -bor 600)
        [SPWin]::PostMessage($hwndV, 0x020A, [IntPtr](-120 * 65536), $lp) | Out-Null
        Start-Sleep -Milliseconds 700
    }
    Start-Sleep -Seconds 2
    Log ("touch2 printwindow: " + [SPWin]::Shot($hwndV, (Join-Path $root 'launcher-fit2.png')))
    $p1 = Join-Path $root 'launcher-visible.png'
    $p2 = Join-Path $root 'launcher-visible-pw.png'
    Log ("screenshot: " + [SPWin]::ScreenShot($hwndV, $p1) + " printwindow: " + [SPWin]::Shot($hwndV, $p2))
    try {
        Add-Type -AssemblyName System.Windows.Forms, System.Drawing
        $b = [System.Windows.Forms.SystemInformation]::VirtualScreen
        $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.CopyFromScreen($b.Left, $b.Top, 0, 0, $bmp.Size)
        $bmp.Save((Join-Path $root 'screen-full.png'), [System.Drawing.Imaging.ImageFormat]::Png)
        $g.Dispose(); $bmp.Dispose()
        Log 'full screen saved'
    } catch { Log ("full screen failed: " + $_.Exception.Message) }
    $rcV = New-Object 'SPWin+RECT'
    [SPWin]::GetClientRect($hwndV, [ref]$rcV) | Out-Null
    Log ("client " + ($rcV.Right - $rcV.Left) + "x" + ($rcV.Bottom - $rcV.Top))
    Log 'calibrate-visible done (launcher left running)'
    exit 0
}

# stop stale launcher/monitor so a fresh instance can start
foreach ($n in $LauncherProcesses) {
    Get-Process -Name $n -ErrorAction SilentlyContinue | ForEach-Object {
        try { Stop-Process -Id $_.Id -Force -ErrorAction Stop; Log "killed stale $n pid=$($_.Id)" } catch { Log "kill $n failed: $($_.Exception.Message)" }
    }
}
foreach ($kp in $KillPids) {
    try { Stop-Process -Id $kp -Force -ErrorAction Stop; Log "killed requested pid $kp" } catch { Log "kill $kp failed: $($_.Exception.Message)" }
}
Start-Sleep -Milliseconds 800

$si = New-Object 'SPWin+STARTUPINFO'
$si.cb = [System.Runtime.InteropServices.Marshal]::SizeOf($si)
$si.lpDesktop = 'winsta0\default'
$si.dwFlags = 0
$si.wShowWindow = 0
$pi = New-Object 'SPWin+PROCESS_INFORMATION'
$cmd = New-Object System.Text.StringBuilder ('"' + $launcherExe + '"')
$ok = [SPWin]::CreateProcess($launcherExe, $cmd, [IntPtr]::Zero, [IntPtr]::Zero, $false, 0, [IntPtr]::Zero, $launcherDir, [ref]$si, [ref]$pi)
if (-not $ok) { Log ("CreateProcess failed err=" + [SPWin]::GetLastError()); exit 3 }
$launcherPid = $pi.dwProcessId
Log "launcher pid=$launcherPid"

$hDef = [SPWin]::OpenDesktop('Default', 0, $false, 0x0041)
$hwnd = [IntPtr]::Zero
$sw = [Diagnostics.Stopwatch]::StartNew()
while ($sw.Elapsed.TotalSeconds -lt 40 -and $hwnd -eq [IntPtr]::Zero) {
    foreach ($w in [SPWin]::WindowsOf($hDef, $launcherPid)) {
        $p = $w -split '\|'
        if ($p.Length -lt 5) { continue }
        if ($p[4] -eq '') { continue }
        if ($p[3] -notlike '*QWindow*') { continue }
        $r = $p[2] -split ','
        if (([int]$r[2] - [int]$r[0]) -ge 1200 -and ([int]$r[3] - [int]$r[1]) -ge 700) {
            $hwnd = [IntPtr][int64]$p[0]
            Log ("window appeared after " + [int]$sw.Elapsed.TotalMilliseconds + " ms: " + $w)
            break
        }
    }
    if ($hwnd -eq [IntPtr]::Zero) {
        if (-not (Get-Process -Id $launcherPid -ErrorAction SilentlyContinue)) { Log 'launcher exited early'; break }
        if ($sw.Elapsed.TotalSeconds -lt 6 -and [int]$sw.Elapsed.TotalMilliseconds % 1000 -lt 20) {
            $cand = [SPWin]::WindowsOf($hDef, $launcherPid)
            Log ("candidates@" + [int]$sw.Elapsed.TotalMilliseconds + "ms: " + ($cand -join ' ;; '))
        }
        Start-Sleep -Milliseconds 10
    }
}
if ($hwnd -eq [IntPtr]::Zero) { Log 'no launcher window'; exit 4 }

$trayHwnd = [IntPtr]::Zero
foreach ($w in [SPWin]::WindowsOf($hDef, $launcherPid)) {
    if ($w -match 'TrayIcon') { $trayHwnd = [IntPtr][int64](($w -split '\|')[0]); break }
}
Log ("tray window: " + $trayHwnd)

# keep the launcher off every monitor while Qt finishes its own show/centre logic.
# moving it (instead of hiding) keeps the window "shown" so Qt still processes input
# and so the game child lands on the normal desktop where the user can see it.
$rc = New-Object 'SPWin+RECT'
[SPWin]::GetClientRect($hwnd, [ref]$rc) | Out-Null
$cw = $rc.Right - $rc.Left; $ch = $rc.Bottom - $rc.Top
Log "client ${cw}x${ch} relX=$RelX relY=$RelY"

$baseGamePids = @(Get-Process -Name $gameProc -ErrorAction SilentlyContinue | ForEach-Object { $_.Id })
$started = $false
$moved = 0
$tabHidden = 0
$tick = 0
$trayKills = 0
$clickAt = 2.5
$clicked = $false
$clickAttempts = 0
$maxAttempts = 8
$t = [Diagnostics.Stopwatch]::StartNew()
while ($t.Elapsed.TotalSeconds -lt 45) {
    $r = [SPWin]::RectOf($hwnd)
    $parts = $r -split ','
    if ([int]$parts[0] -gt -3000) {
        [SPWin]::SetWindowPos($hwnd, [IntPtr]::Zero, -4000, -4000, 0, 0, 0x0015) | Out-Null
        $moved++
    }
    if ([SPWin]::HideFromTaskbar($hwnd)) {
        $tabHidden++
        if ($tabHidden -le 3) { Log ("taskbar hidden #" + $tabHidden + " t=" + [int]$t.Elapsed.TotalMilliseconds + "ms") }
    }
    $tick++
    if (($tick % 8) -eq 0 -and $trayHwnd -ne [IntPtr]::Zero) {
        if ([SPWin]::DeleteTrayIcon($trayHwnd)) { $trayKills++ }
    }
    if (-not $clicked -and $t.Elapsed.TotalSeconds -ge $clickAt) {
        # the launcher can recreate its window (e.g. when DPI changes); refresh it
        if (-not [SPWin]::IsWindow($hwnd)) {
            $nh = Get-LauncherWindowHandle $launcherPid
            if ($nh -ne [IntPtr]::Zero) {
                $hwnd = $nh
                $rc2 = New-Object 'SPWin+RECT'
                [SPWin]::GetClientRect($hwnd, [ref]$rc2) | Out-Null
                $cw = $rc2.Right - $rc2.Left; $ch = $rc2.Bottom - $rc2.Top
                Log ("launcher window recreated; new handle " + $hwnd + " client ${cw}x${ch}")
            } else {
                Log "launcher window disappeared before click"
            }
        }
        # Two layout models, tried alternately: the button is anchored to the window's
        # bottom-right corner with fixed logical margins (anchor), but fall back to the
        # proportion of the client area (relative) in case the layout is responsive.
        $useAnchor = (($clickAttempts % 2) -eq 0)
        if ($useAnchor) {
            $dpi = 96.0
            try { $dpi = [double][SPWin]::GetDpiForWindow($hwnd) } catch { }
            if ($dpi -le 0) { $dpi = 96.0 }
            $scale = $dpi / 96.0
            $cx = [int][math]::Round($cw - $AnchorRight * $scale)
            $cy = [int][math]::Round($ch - $AnchorBottom * $scale)
        } else {
            $cx = [int]($cw * $RelX); $cy = [int]($ch * $RelY)
        }
        if ($cx -lt 1) { $cx = 1 }; if ($cy -lt 1) { $cy = 1 }
        if ($cx -gt ($cw - 2)) { $cx = $cw - 2 }; if ($cy -gt ($ch - 2)) { $cy = $ch - 2 }
        $lp = [IntPtr](($cy -shl 16) -bor ($cx -band 0xFFFF))
        [SPWin]::PostMessage($hwnd, 0x0200, [IntPtr]::Zero, $lp) | Out-Null
        Start-Sleep -Milliseconds 60
        [SPWin]::PostMessage($hwnd, 0x0201, [IntPtr]1, $lp) | Out-Null
        Start-Sleep -Milliseconds 60
        [SPWin]::PostMessage($hwnd, 0x0202, [IntPtr]::Zero, $lp) | Out-Null
        $clicked = $true; $clickAttempts++
        $model = if ($useAnchor) { 'anchor' } else { 'relative' }
        Log ("click #$clickAttempts at ($cx,$cy) model=$model client=${cw}x${ch} t=" + [int]$t.Elapsed.TotalMilliseconds + "ms moved=$moved")
    }
    $new = @(Get-Process -Name $gameProc -ErrorAction SilentlyContinue | Where-Object { $baseGamePids -notcontains $_.Id })
    if ($new.Count -gt 0) {
        $gamePid = $new[0].Id
        $gameStartTime = $null
        try { $gameStartTime = $new[0].StartTime } catch { }
        Log ("game started pid=" + (($new | ForEach-Object { $_.Id }) -join ',') + " t=" + [int]$t.Elapsed.TotalMilliseconds + "ms moved=$moved")
        $started = $true
        break
    }
    if ($clicked -and $t.Elapsed.TotalSeconds -gt ($clickAt + 4) -and $clickAttempts -lt $maxAttempts) { $clicked = $false; $clickAt = $t.Elapsed.TotalSeconds }
    Start-Sleep -Milliseconds 25
}
Log ("loop end: started=$started moved=$moved tabHidden=$tabHidden trayKills=$trayKills attempts=$clickAttempts rect=" + [SPWin]::RectOf($hwnd))

if ($started) {
    # keep the launcher invisible while the game boots, and only close it once the
    # game window is really up (closing too early makes the client drop out)
    $winSeenAt = $null
    $gameHwnd = [IntPtr]::Zero
    $guard = [Diagnostics.Stopwatch]::StartNew()
    while ($guard.Elapsed.TotalSeconds -lt 45) {
        if (-not (Get-Process -Id $gamePid -ErrorAction SilentlyContinue)) { Log 'game process exited during boot'; break }
        try {
            $r2 = [SPWin]::RectOf($hwnd)
            if ([int](($r2 -split ',')[0]) -gt -3000) { [SPWin]::SetWindowPos($hwnd, [IntPtr]::Zero, -4000, -4000, 0, 0, 0x0015) | Out-Null; $moved++ }
            [SPWin]::HideFromTaskbar($hwnd) | Out-Null
            if ($trayHwnd -ne [IntPtr]::Zero) { [SPWin]::DeleteTrayIcon($trayHwnd) | Out-Null }
        } catch { }
        if ($null -eq $winSeenAt) {
            foreach ($w in [SPWin]::WindowsOf($hDef, $gamePid)) {
                $p = $w -split '\|'
                if ($p.Length -lt 5 -or $p[1] -ne 'V') { continue }
                $rr = $p[2] -split ','
                if (([int]$rr[2] - [int]$rr[0]) -ge 800 -and ([int]$rr[3] - [int]$rr[1]) -ge 600) {
                    $winSeenAt = $guard.Elapsed.TotalSeconds
                    $gameHwnd = [IntPtr][int64]$p[0]
                    Log ("game window: " + $w + " t=" + [int]$guard.Elapsed.TotalMilliseconds + "ms")
                    break
                }
            }
        } elseif ($guard.Elapsed.TotalSeconds - $winSeenAt -ge 3) {
            break
        }
        Start-Sleep -Milliseconds 100
    }
    Log ("guard end: moved=$moved winSeen=" + ($null -ne $winSeenAt) + " t=" + [int]$guard.Elapsed.TotalMilliseconds + "ms")

    $wrapperPid = 0
    try { $wrapperPid = [int](Get-CimInstance Win32_Process -Filter ("ProcessId=" + $gamePid)).ParentProcessId } catch { }
    if ($wrapperPid -le 0) {
        # fallback: the wrapper is SilverPalaceClient.exe started at the same moment
        try {
            $w = Get-Process -Name 'SilverPalaceClient' -ErrorAction SilentlyContinue |
                 Where-Object { $gameStartTime -and [math]::Abs(($_.StartTime - $gameStartTime).TotalSeconds) -lt 15 } |
                 Select-Object -First 1
            if ($w) { $wrapperPid = $w.Id }
        } catch { }
    }
    foreach ($n in $LauncherProcesses) {
        Get-Process -Name $n -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    }
    Log ("launcher closed; watchdog started game=$gamePid wrapper=$wrapperPid")

    # Watchdog: the client sometimes drops its window and hangs (0% CPU, GBs of RAM).
    # Poll 1s. Once the window is gone we wait for the process' cumulative CPU time to
    # stop advancing (no CPU progress for GhostGraceSec) -> it is not doing any shutdown
    # work anymore, reap it. GhostMaxWaitSec is a hard cap for slowly-spinning threads.
    $noWinSince = $null
    $lastCpu = $null
    $idleSince = $null
    $wd = [Diagnostics.Stopwatch]::StartNew()
    while ($wd.Elapsed.TotalHours -lt 8) {
        $gp = Get-Process -Id $gamePid -ErrorAction SilentlyContinue
        if (-not $gp) {
            # process is gone: give the wrapper a moment, then reap it if it lingered
            Start-Sleep -Seconds 2
            if ($wrapperPid -gt 0 -and (Get-Process -Id $wrapperPid -ErrorAction SilentlyContinue)) {
                try { Stop-Process -Id $wrapperPid -Force -ErrorAction Stop; Log ("wrapper " + $wrapperPid + " lingered after game exit; killed") } catch { }
            }
            Log "game exited; watchdog done"
            break
        }
        if (Test-GameWindow $gamePid $gameHwnd) {
            if ($null -ne $noWinSince) { Log "game window is back" }
            $noWinSince = $null; $lastCpu = $null; $idleSince = $null
        } else {
            $now = $wd.Elapsed.TotalSeconds
            if ($null -eq $noWinSince) {
                $noWinSince = $now
                Log "game window gone; waiting for shutdown to finish"
            }
            $cpu = $gp.TotalProcessorTime.TotalMilliseconds
            if ($null -eq $lastCpu -or [math]::Abs($cpu - $lastCpu) -ge 1) {
                $lastCpu = $cpu
                $idleSince = $now
            }
            $idleFor = $now - $idleSince
            $goneFor = $now - $noWinSince
            if ($idleFor -ge $GhostGraceSec -or $goneFor -ge $GhostMaxWaitSec) {
                $left = 0
                try { $left = [math]::Round([double]$gp.WorkingSet64 / 1MB) } catch { }
                Log ("ghost: window gone for " + [int]$goneFor + "s, no CPU progress for " + [int]$idleFor + "s, still alive (" + $left + " MB) -> killing pid=" + $gamePid)
                try { Get-CimInstance Win32_Process -Filter ("ParentProcessId=" + $gamePid) | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue } } catch { }
                try { Stop-Process -Id $gamePid -Force -ErrorAction Stop } catch { Log ("kill game failed: " + $_.Exception.Message) }
                if ($wrapperPid -gt 0) { try { Stop-Process -Id $wrapperPid -Force -ErrorAction SilentlyContinue } catch { } }
                break
            }
        }
        Start-Sleep -Seconds 1
    }
    Log "watchdog exit"
    exit 0
}

Log 'FAILED: game did not start; restoring launcher on screen'
Start-Sleep -Milliseconds 200
[SPWin]::SetWindowPos($hwnd, [IntPtr]::Zero, 120, 120, 0, 0, 0x0015) | Out-Null
Log 'launcher restored on screen for manual login'
exit 5
