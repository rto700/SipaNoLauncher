using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

[assembly: AssemblyTitle("sipaHideLauncher")]
[assembly: AssemblyDescription("Start Silver Palace without showing the official launcher")]
[assembly: AssemblyProduct("sipaHideLauncher")]
[assembly: AssemblyCopyright("MIT License")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace Sipa
{
    internal static class Native
    {
        public const int SWP_NOSIZE = 0x0001;
        public const int SWP_NOMOVE = 0x0002;
        public const int SWP_NOZORDER = 0x0004;
        public const int SWP_NOACTIVATE = 0x0010;
        public const int GWL_EXSTYLE = -20;
        public const long WS_EX_TOOLWINDOW = 0x00000080L;
        public const long WS_EX_NOACTIVATE = 0x08000000L;
        public const uint WM_MOUSEMOVE = 0x0200;
        public const uint WM_LBUTTONDOWN = 0x0201;
        public const uint WM_LBUTTONUP = 0x0202;
        public const uint NIM_DELETE = 2;
        public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct STARTUPINFO
        {
            public int cb;
            public string lpReserved;
            public string lpDesktop;
            public string lpTitle;
            public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
            public short wShowWindow, cbReserved2;
            public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct NOTIFYICONDATA
        {
            public int cbSize;
            public IntPtr hWnd;
            public uint uID;
            public uint uFlags;
            public uint uCallbackMessage;
            public IntPtr hIcon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
            public uint dwState, dwStateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
            public uint uVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
            public uint dwInfoFlags;
            public Guid guidItem;
            public IntPtr hBalloonIcon;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PROCESS_BASIC_INFORMATION
        {
            public IntPtr ExitStatus, PebBaseAddress, AffinityMask, BasePriority, UniqueProcessId, InheritedFromUniqueProcessId;
        }

        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowTextW(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassNameW(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static extern IntPtr GetWindowLongPtr(IntPtr h, int idx);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] public static extern IntPtr SetWindowLongPtr(IntPtr h, int idx, IntPtr val);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int MessageBoxW(IntPtr owner, string text, string caption, uint type);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool CreateProcess(string app, StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string cwd, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
        [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll")] public static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("ntdll.dll")] public static extern int NtQueryInformationProcess(IntPtr h, int cls, ref PROCESS_BASIC_INFORMATION pbi, int len, out int ret);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern bool Shell_NotifyIcon(uint msg, ref NOTIFYICONDATA d);

        [ComImport, Guid("56FDF344-FD6D-11d0-958A-006097C9A090")] public class CTaskbarList { }

        [ComImport, Guid("EA1AFB91-9E28-4B86-90E9-9E9F8A5EEA84"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface ITaskbarList
        {
            void HrInit();
            void AddTab(IntPtr hwnd);
            void DeleteTab(IntPtr hwnd);
            void ActivateTab(IntPtr hwnd);
            void SetActiveAlt(IntPtr hwnd);
        }
    }

    internal static class Program
    {
        // ---- tuned defaults (same numbers as sp-worker.ps1) ----
        const double RelX = 0.860;
        const double RelY = 0.800;
        const double AnchorRight = 181.5;
        const double AnchorBottom = 147.0;
        const int GhostGraceSec = 5;
        const int GhostMaxWaitSec = 30;
        const int ClickRetries = 8;

        const string DefaultGameProcess = "SilverPalaceClient-Win64-Shipping";
        const string WrapperProcess = "SilverPalaceClient";
        static readonly string[] LauncherProcesses = new string[] { "SilverPalaceLauncherCN", "SilverPalaceMonitorCN" };

        static string exeDir;
        static string logPath;
        static string launcherExe = "";
        static string gameProc = DefaultGameProcess;
        static bool force;

        static void Log(string msg)
        {
            try { File.AppendAllText(logPath, "[" + DateTime.Now.ToString("HH:mm:ss.fff") + "] " + msg + "\r\n", Encoding.UTF8); }
            catch { }
        }

        static void Alert(string text)
        {
            try { Native.MessageBoxW(IntPtr.Zero, text, "sipa", 0x10); } catch { }
        }

        static void Main(string[] args)
        {
            exeDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            logPath = Path.Combine(exeDir, Path.GetFileNameWithoutExtension(Assembly.GetExecutingAssembly().Location) + ".log");
            try { Native.SetProcessDPIAware(); } catch { }

            Log("=== sipa start. args=" + string.Join(" ", args));
            try
            {
                ParseArgs(args);
                launcherExe = ResolveLauncher(launcherExe);
                if (launcherExe.Length == 0)
                {
                    Log("launcher exe not found (pass --game <path>)");
                    Alert("找不到《白银之城》启动器。\n\n请在快捷方式参数里指定：\n--game \"...\\SilverPalaceLauncherCN.exe\"");
                    Environment.ExitCode = 7;
                    return;
                }
                Log("launcher: " + launcherExe);
                Log("game process: " + gameProc);

                if (!force) PrepareGameState();

                KillLauncherProcesses();
                Thread.Sleep(700);

                int launcherPid;
                if (!StartLauncher(out launcherPid))
                {
                    Log("CreateProcess failed: " + Marshal.GetLastWin32Error());
                    Environment.ExitCode = 3;
                    return;
                }
                Log("launcher pid=" + launcherPid);

                IntPtr hwnd = IntPtr.Zero;
                var sw = Stopwatch.StartNew();
                while (sw.Elapsed.TotalSeconds < 40 && hwnd == IntPtr.Zero)
                {
                    hwnd = FindLauncherWindow(launcherPid);
                    if (hwnd != IntPtr.Zero) break;
                    if (!ProcessExists(launcherPid)) { Log("launcher exited early"); break; }
                    Thread.Sleep(10);
                }
                if (hwnd == IntPtr.Zero)
                {
                    Log("no launcher window");
                    Environment.ExitCode = 4;
                    return;
                }
                Log("window appeared after " + (int)sw.Elapsed.TotalMilliseconds + " ms: " + Describe(hwnd));
                IntPtr trayHwnd = FindTrayWindow(launcherPid);

                int gamePid = 0;
                DateTime gameStart = DateTime.MinValue;
                int moved = 0, tabHidden = 0, trayKills = 0, tick = 0, attempts = 0;
                bool clicked = false;
                double clickAt = 2.5;
                var basePids = PidsOf(gameProc);
                var loop = Stopwatch.StartNew();

                while (loop.Elapsed.TotalSeconds < 45)
                {
                    var r = RectOf(hwnd);
                    if (r.Left > -3000)
                    {
                        Native.SetWindowPos(hwnd, IntPtr.Zero, -4000, -4000, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
                        moved++;
                    }
                    if (HideFromTaskbar(hwnd))
                    {
                        tabHidden++;
                        if (tabHidden <= 3) Log("taskbar hidden #" + tabHidden + " t=" + (int)loop.Elapsed.TotalMilliseconds + "ms");
                    }
                    tick++;
                    if (tick % 8 == 0 && trayHwnd != IntPtr.Zero)
                        if (DeleteTrayIcon(trayHwnd)) trayKills++;

                    if (!clicked && loop.Elapsed.TotalSeconds >= clickAt)
                    {
                        if (!Native.IsWindow(hwnd))
                        {
                            IntPtr nh = FindLauncherWindow(launcherPid);
                            if (nh != IntPtr.Zero)
                            {
                                hwnd = nh;
                                Log("launcher window recreated; new handle 0x" + hwnd.ToInt64().ToString("X"));
                            }
                            else Log("launcher window disappeared before click");
                        }
                        int cw, ch;
                        ClientSize(hwnd, out cw, out ch);
                        bool useAnchor = (attempts % 2 == 0);
                        int cx, cy;
                        if (useAnchor)
                        {
                            double dpi = 0;
                            try { dpi = Native.GetDpiForWindow(hwnd); } catch { }
                            if (dpi <= 0) dpi = 96.0;
                            double scale = dpi / 96.0;
                            cx = (int)Math.Round(cw - AnchorRight * scale);
                            cy = (int)Math.Round(ch - AnchorBottom * scale);
                            if (cx > -1 && cx > cw - 2) cx = cw - 2;
                        }
                        else
                        {
                            cx = (int)(cw * RelX);
                            cy = (int)(ch * RelY);
                        }
                        if (cx < 1) cx = 1; if (cy < 1) cy = 1;
                        if (cx > cw - 2) cx = cw - 2; if (cy > ch - 2) cy = ch - 2;
                        ClickAt(hwnd, cx, cy);
                        clicked = true; attempts++;
                        Log("click #" + attempts + " at (" + cx + "," + cy + ") model=" + (useAnchor ? "anchor" : "relative") + " client=" + cw + "x" + ch + " t=" + (int)loop.Elapsed.TotalMilliseconds + "ms moved=" + moved);
                    }

                    int np = NewPid(gameProc, basePids);
                    if (np != 0)
                    {
                        gamePid = np;
                        try { gameStart = Process.GetProcessById(np).StartTime; } catch { gameStart = DateTime.Now; }
                        Log("game started pid=" + np + " t=" + (int)loop.Elapsed.TotalMilliseconds + "ms moved=" + moved);
                        break;
                    }

                    if (clicked && loop.Elapsed.TotalSeconds > clickAt + 4 && attempts < ClickRetries)
                    {
                        clicked = false;
                        clickAt = loop.Elapsed.TotalSeconds;
                    }
                    Thread.Sleep(25);
                }
                Log("loop end: started=" + (gamePid != 0) + " moved=" + moved + " tabHidden=" + tabHidden + " trayKills=" + trayKills + " attempts=" + attempts + " rect=" + Describe(hwnd));

                if (gamePid == 0)
                {
                    Log("FAILED: game did not start; restoring launcher on screen");
                    Thread.Sleep(200);
                    Native.SetWindowPos(hwnd, IntPtr.Zero, 120, 120, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
                    Environment.ExitCode = 5;
                    return;
                }

                // wait for the game's own window, keep guarding the launcher meanwhile
                IntPtr gameHwnd = IntPtr.Zero;
                bool winSeen = false;
                double winSeenAt = 0;
                var guard = Stopwatch.StartNew();
                while (guard.Elapsed.TotalSeconds < 45)
                {
                    if (!ProcessExists(gamePid)) { Log("game process exited during boot"); break; }
                    try
                    {
                        var r2 = RectOf(hwnd);
                        if (r2.Left > -3000) { Native.SetWindowPos(hwnd, IntPtr.Zero, -4000, -4000, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE); moved++; }
                        HideFromTaskbar(hwnd);
                        if (trayHwnd != IntPtr.Zero) DeleteTrayIcon(trayHwnd);
                    }
                    catch { }
                    if (!winSeen)
                    {
                        IntPtr gh = FindGameWindow(gamePid);
                        if (gh != IntPtr.Zero)
                        {
                            winSeen = true; gameHwnd = gh; winSeenAt = guard.Elapsed.TotalSeconds;
                            Log("game window: " + Describe(gh) + " t=" + (int)guard.Elapsed.TotalMilliseconds + "ms");
                        }
                    }
                    else if (guard.Elapsed.TotalSeconds - winSeenAt >= 3) break;
                    Thread.Sleep(100);
                }
                Log("guard end: moved=" + moved + " winSeen=" + winSeen + " t=" + (int)guard.Elapsed.TotalMilliseconds + "ms");

                int wrapperPid = GetParentPid(gamePid);
                if (wrapperPid <= 0) wrapperPid = FindWrapperByStartTime(gameStart);
                KillLauncherProcesses();
                Log("launcher closed; watchdog started game=" + gamePid + " wrapper=" + wrapperPid);

                Watchdog(gamePid, gameHwnd, wrapperPid, gameStart);
                Log("watchdog exit");
                Environment.ExitCode = 0;
            }
            catch (Exception ex)
            {
                Log("EXCEPTION: " + ex.GetType().Name + ": " + ex.Message);
                Environment.ExitCode = 9;
            }
        }

        // ---------------- args / launcher discovery ----------------

        static void ParseArgs(string[] args)
        {
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                string lc = a.ToLowerInvariant();
                if (lc == "--force" || lc == "-force") { force = true; continue; }
                if (lc == "--game" || lc == "--launcher" || lc == "-launcherexe")
                {
                    if (i + 1 < args.Length) { launcherExe = args[++i]; }
                    continue;
                }
                if (lc.StartsWith("--game=")) { launcherExe = a.Substring(7); continue; }
                if (lc.StartsWith("--launcher=")) { launcherExe = a.Substring(11); continue; }
                if (lc.StartsWith("-launcherexe=")) { launcherExe = a.Substring(13); continue; }
                if (lc == "--game-process" || lc == "-gameprocess")
                {
                    if (i + 1 < args.Length) { gameProc = args[++i]; }
                    continue;
                }
            }
        }

        static string ResolveLauncher(string explicitPath)
        {
            if (explicitPath.Length > 0 && File.Exists(explicitPath)) return explicitPath;
            var roots = new List<string>();
            string[] keys = new string[]
            {
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
                @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall",
            };
            foreach (var hive in new RegistryKey[] { Registry.LocalMachine, Registry.CurrentUser })
            {
                foreach (var key in keys)
                {
                    try
                    {
                        using (var un = hive.OpenSubKey(key))
                        {
                            if (un == null) continue;
                            foreach (var sub in un.GetSubKeyNames())
                            {
                                try
                                {
                                    using (var e = un.OpenSubKey(sub))
                                    {
                                        if (e == null) continue;
                                        string loc = e.GetValue("InstallLocation") as string;
                                        string ico = e.GetValue("DisplayIcon") as string;
                                        if (!string.IsNullOrEmpty(loc) && loc.IndexOf("SilverPalace", StringComparison.OrdinalIgnoreCase) >= 0) roots.Add(loc);
                                        else if (!string.IsNullOrEmpty(ico) && ico.IndexOf("SilverPalace", StringComparison.OrdinalIgnoreCase) >= 0)
                                        {
                                            string p = ico.Trim('"');
                                            int comma = p.IndexOf(',');
                                            if (comma > 0) p = p.Substring(0, comma);
                                            try { roots.Add(Path.GetDirectoryName(p)); } catch { }
                                        }
                                    }
                                }
                                catch { }
                            }
                        }
                    }
                    catch { }
                }
            }
            roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "SilverPalaceLauncherCN"));
            roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "SilverPalaceLauncherCN"));
            roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SilverPalaceLauncherCN"));

            foreach (var r in roots)
            {
                if (string.IsNullOrEmpty(r) || !Directory.Exists(r)) continue;
                string best = null;
                Version bestV = new Version(0, 0);
                string direct = Path.Combine(r, "SilverPalaceLauncherCN.exe");
                if (File.Exists(direct)) best = direct;
                try
                {
                    foreach (var d in Directory.GetDirectories(r))
                    {
                        string x = Path.Combine(d, "SilverPalaceLauncherCN.exe");
                        if (!File.Exists(x)) continue;
                        Version v = new Version(0, 0);
                        try { v = new Version(Path.GetFileName(d)); } catch { }
                        if (best == null || v > bestV) { bestV = v; best = x; }
                    }
                }
                catch { }
                if (best != null) return best;
            }
            return "";
        }

        // ---------------- process / window helpers ----------------

        static bool ProcessExists(int pid)
        {
            try { using (var p = Process.GetProcessById(pid)) { return !p.HasExited; } } catch { return false; }
        }

        static List<int> PidsOf(string name)
        {
            var list = new List<int>();
            try { foreach (var p in Process.GetProcessesByName(name)) { list.Add(p.Id); p.Dispose(); } } catch { }
            return list;
        }

        static int NewPid(string name, List<int> baseline)
        {
            try
            {
                foreach (var p in Process.GetProcessesByName(name))
                {
                    int id = p.Id; p.Dispose();
                    if (!baseline.Contains(id)) return id;
                }
            }
            catch { }
            return 0;
        }

        static void PrepareGameState()
        {
            var pids = PidsOf(gameProc);
            if (pids.Count == 0) return;
            var withWindow = new List<int>();
            foreach (var pid in pids)
                if (FindGameWindow(pid) != IntPtr.Zero) withWindow.Add(pid);
            if (withWindow.Count > 0)
            {
                Log("game already running with window: " + string.Join(",", withWindow.ConvertAll(i => i.ToString()).ToArray()));
                Environment.ExitCode = 0;
                Environment.Exit(0);
            }
            Log("killing stale windowless clients: " + string.Join(",", pids.ConvertAll(i => i.ToString()).ToArray()));
            foreach (var pid in pids) KillPid(pid);
            Thread.Sleep(1200);
        }

        static void KillLauncherProcesses()
        {
            foreach (var n in LauncherProcesses)
            {
                try { foreach (var p in Process.GetProcessesByName(n)) { try { p.Kill(); } catch { } p.Dispose(); } }
                catch { }
            }
        }

        static void KillPid(int pid)
        {
            try { using (var p = Process.GetProcessById(pid)) { p.Kill(); } } catch { }
        }

        static void KillByName(string name)
        {
            try { foreach (var p in Process.GetProcessesByName(name)) { try { p.Kill(); } catch { } p.Dispose(); } } catch { }
        }

        static bool StartLauncher(out int pid)
        {
            pid = 0;
            var si = new Native.STARTUPINFO();
            si.cb = Marshal.SizeOf(typeof(Native.STARTUPINFO));
            si.lpDesktop = "winsta0\\default";
            var cmd = new StringBuilder("\"" + launcherExe + "\"");
            Native.PROCESS_INFORMATION pi;
            bool ok = Native.CreateProcess(launcherExe, cmd, IntPtr.Zero, IntPtr.Zero, false, 0, IntPtr.Zero,
                Path.GetDirectoryName(launcherExe), ref si, out pi);
            if (!ok) return false;
            pid = pi.dwProcessId;
            Native.CloseHandle(pi.hThread);
            Native.CloseHandle(pi.hProcess);
            return true;
        }

        static Native.RECT RectOf(IntPtr h)
        {
            Native.RECT r;
            Native.GetWindowRect(h, out r);
            return r;
        }

        static void ClientSize(IntPtr h, out int w, out int hgt)
        {
            Native.RECT r;
            Native.GetClientRect(h, out r);
            w = r.Right - r.Left; hgt = r.Bottom - r.Top;
        }

        static string Describe(IntPtr h)
        {
            var r = RectOf(h);
            var sb = new StringBuilder(256);
            Native.GetWindowTextW(h, sb, 256);
            var cls = new StringBuilder(256);
            Native.GetClassNameW(h, cls, 256);
            return "0x" + h.ToInt64().ToString("X") + "|" + (Native.IsWindowVisible(h) ? "V" : "H") + "|" + r.Left + "," + r.Top + "," + r.Right + "," + r.Bottom + "|" + cls + "|" + sb;
        }

        static IntPtr FindLauncherWindow(int pid)
        {
            IntPtr found = IntPtr.Zero;
            Native.EnumWindows(delegate (IntPtr h, IntPtr l)
            {
                uint wp;
                Native.GetWindowThreadProcessId(h, out wp);
                if ((int)wp != pid) return true;
                var sb = new StringBuilder(256);
                Native.GetWindowTextW(h, sb, 256);
                if (sb.Length == 0) return true;
                var cls = new StringBuilder(256);
                Native.GetClassNameW(h, cls, 256);
                if (cls.ToString().IndexOf("QWindow", StringComparison.OrdinalIgnoreCase) < 0) return true;
                var r = RectOf(h);
                if ((r.Right - r.Left) >= 1200 && (r.Bottom - r.Top) >= 700) { found = h; return false; }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        static IntPtr FindTrayWindow(int pid)
        {
            IntPtr found = IntPtr.Zero;
            Native.EnumWindows(delegate (IntPtr h, IntPtr l)
            {
                uint wp;
                Native.GetWindowThreadProcessId(h, out wp);
                if ((int)wp != pid || found != IntPtr.Zero) return true;
                var cls = new StringBuilder(256);
                Native.GetClassNameW(h, cls, 256);
                if (cls.ToString().IndexOf("TrayIcon", StringComparison.OrdinalIgnoreCase) >= 0) { found = h; return false; }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        static IntPtr FindGameWindow(int pid)
        {
            IntPtr found = IntPtr.Zero;
            Native.EnumWindows(delegate (IntPtr h, IntPtr l)
            {
                uint wp;
                Native.GetWindowThreadProcessId(h, out wp);
                if ((int)wp != pid || found != IntPtr.Zero) return true;
                if (!Native.IsWindowVisible(h)) return true;
                var r = RectOf(h);
                if ((r.Right - r.Left) >= 800 && (r.Bottom - r.Top) >= 600) { found = h; return false; }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        static bool TestGameWindow(int pid, IntPtr h)
        {
            if (h != IntPtr.Zero && Native.IsWindow(h))
            {
                if (!Native.IsWindowVisible(h)) return false;
                var r = RectOf(h);
                return (r.Right - r.Left) >= 800 && (r.Bottom - r.Top) >= 600;
            }
            return FindGameWindow(pid) != IntPtr.Zero;
        }

        static bool HideFromTaskbar(IntPtr h)
        {
            bool ok = false;
            try
            {
                long ex = Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE).ToInt64();
                long want = ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;
                if (ex != want) { Native.SetWindowLongPtr(h, Native.GWL_EXSTYLE, new IntPtr(want)); ok = true; }
                var t = (Native.ITaskbarList)new Native.CTaskbarList();
                t.HrInit();
                t.DeleteTab(h);
                ok = true;
            }
            catch { }
            return ok;
        }

        static bool DeleteTrayIcon(IntPtr tray)
        {
            if (tray == IntPtr.Zero) return false;
            bool any = false;
            for (uint id = 0; id <= 5; id++)
            {
                var d = new Native.NOTIFYICONDATA();
                d.cbSize = Marshal.SizeOf(typeof(Native.NOTIFYICONDATA));
                d.hWnd = tray;
                d.uID = id;
                try { if (Native.Shell_NotifyIcon(Native.NIM_DELETE, ref d)) any = true; } catch { }
            }
            return any;
        }

        static void ClickAt(IntPtr h, int x, int y)
        {
            IntPtr lp = new IntPtr((y << 16) | (x & 0xFFFF));
            Native.PostMessage(h, Native.WM_MOUSEMOVE, IntPtr.Zero, lp);
            Thread.Sleep(60);
            Native.PostMessage(h, Native.WM_LBUTTONDOWN, new IntPtr(1), lp);
            Thread.Sleep(60);
            Native.PostMessage(h, Native.WM_LBUTTONUP, IntPtr.Zero, lp);
        }

        static int GetParentPid(int pid)
        {
            IntPtr h = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return 0;
            try
            {
                var pbi = new Native.PROCESS_BASIC_INFORMATION();
                int ret;
                int st = Native.NtQueryInformationProcess(h, 0, ref pbi, Marshal.SizeOf(typeof(Native.PROCESS_BASIC_INFORMATION)), out ret);
                if (st != 0) return 0;
                return pbi.InheritedFromUniqueProcessId.ToInt32();
            }
            finally { Native.CloseHandle(h); }
        }

        static int FindWrapperByStartTime(DateTime gameStart)
        {
            try
            {
                foreach (var p in Process.GetProcessesByName(WrapperProcess))
                {
                    try
                    {
                        if (Math.Abs((p.StartTime - gameStart).TotalSeconds) < 15) { int id = p.Id; p.Dispose(); return id; }
                    }
                    catch { }
                    p.Dispose();
                }
            }
            catch { }
            return 0;
        }

        // ---------------- exit watchdog ----------------

        static void Watchdog(int gamePid, IntPtr gameHwnd, int wrapperPid, DateTime gameStart)
        {
            double? noWinSince = null, lastCpu = null, idleSince = null;
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed.TotalHours < 8)
            {
                Process gp = null;
                try { gp = Process.GetProcessById(gamePid); } catch { gp = null; }
                if (gp == null)
                {
                    Thread.Sleep(2000);
                    if (wrapperPid > 0 && ProcessExists(wrapperPid)) { KillPid(wrapperPid); Log("wrapper " + wrapperPid + " lingered after game exit; killed"); }
                    else { int w2 = FindWrapperByStartTime(gameStart); if (w2 > 0) { KillPid(w2); Log("wrapper " + w2 + " lingered after game exit; killed"); } }
                    Log("game exited; watchdog done");
                    return;
                }
                bool winOk = false;
                try { winOk = TestGameWindow(gamePid, gameHwnd); } catch { }
                if (winOk)
                {
                    if (noWinSince != null) Log("game window is back");
                    noWinSince = null; lastCpu = null; idleSince = null;
                }
                else
                {
                    double now = sw.Elapsed.TotalSeconds;
                    if (noWinSince == null) { noWinSince = now; Log("game window gone; waiting for shutdown to finish"); }
                    double cpu = 0;
                    try { cpu = gp.TotalProcessorTime.TotalMilliseconds; } catch { }
                    if (lastCpu == null || Math.Abs(cpu - lastCpu.Value) >= 1) { lastCpu = cpu; idleSince = now; }
                    double idleFor = now - idleSince.Value;
                    double goneFor = now - noWinSince.Value;
                    if (idleFor >= GhostGraceSec || goneFor >= GhostMaxWaitSec)
                    {
                        long mb = 0;
                        try { mb = gp.WorkingSet64 / (1024 * 1024); } catch { }
                        Log("ghost: window gone for " + (int)goneFor + "s, no CPU progress for " + (int)idleFor + "s, still alive (" + mb + " MB) -> killing pid=" + gamePid);
                        KillChildren(gamePid);
                        KillPid(gamePid);
                        if (wrapperPid > 0) KillPid(wrapperPid);
                        else { int w2 = FindWrapperByStartTime(gameStart); if (w2 > 0) KillPid(w2); }
                        return;
                    }
                }
                try { gp.Dispose(); } catch { }
                Thread.Sleep(1000);
            }
            Log("watchdog timeout (8h)");
        }

        static void KillChildren(int pid)
        {
            try
            {
                var all = Process.GetProcesses();
                foreach (var p in all)
                {
                    try { if (GetParentPid(p.Id) == pid) { try { p.Kill(); } catch { } } }
                    catch { }
                    p.Dispose();
                }
            }
            catch { }
        }
    }
}
