using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

[assembly: AssemblyTitle("SipaNoLauncher")]
[assembly: AssemblyDescription("Start Silver Palace without the official launcher")]
[assembly: AssemblyProduct("SipaNoLauncher")]
[assembly: AssemblyCopyright("MIT License")]
[assembly: AssemblyVersion("1.0.4.0")]
[assembly: AssemblyFileVersion("1.0.4.0")]

namespace SipaNoLauncher
{
    internal static class Native
    {
        public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        public const uint PAGE_READWRITE = 0x04;
        public const uint FILE_MAP_WRITE = 0x0002;
        public const uint LOAD_WITH_ALTERED_SEARCH_PATH = 0x00000008;

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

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
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int MessageBoxW(IntPtr owner, string text, string caption, uint type);

        [DllImport("kernel32.dll", SetLastError = true)] public static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
        [DllImport("ntdll.dll")] public static extern int NtQueryInformationProcess(IntPtr h, int cls, ref PROCESS_BASIC_INFORMATION pbi, int len, out int ret);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr CreateFileMappingW(IntPtr hFile, IntPtr lpAttributes, uint flProtect,
            uint dwMaximumSizeHigh, uint dwMaximumSizeLow, string lpName);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr MapViewOfFile(IntPtr hFileMappingObject, uint dwDesiredAccess,
            uint dwFileOffsetHigh, uint dwFileOffsetLow, UIntPtr dwNumberOfBytesToMap);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool UnmapViewOfFile(IntPtr lpBaseAddress);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr CreateSemaphoreW(IntPtr lpSemaphoreAttributes, int lInitialCount, int lMaximumCount, string lpName);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr LoadLibraryExW(string lpFileName, IntPtr hFile, uint dwFlags);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Ansi)]
        public static extern IntPtr GetProcAddress(IntPtr hModule, string lpProcName);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool FreeLibrary(IntPtr hModule);
    }

    internal static class Ipc
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct StartParams
        {
            public IntPtr PipeName;
            public IntPtr GameBinDir;
            public IntPtr Callback1;
            public IntPtr Context;
            public IntPtr Callback2;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int GeneratePipeNameFn(IntPtr buffer, int size);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int StartFn(ref StartParams p);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private delegate bool IsAuthenticatedFn();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int StopFn();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void Callback1Fn(IntPtr data, int ev, IntPtr context);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void Callback2Fn(int ev, IntPtr context);

        private static IntPtr _dll;
        private static GeneratePipeNameFn _generatePipeName;
        private static StartFn _start;
        private static IsAuthenticatedFn _isAuthenticated;
        private static StopFn _stop;
        private static IntPtr _pipeNamePtr;
        private static IntPtr _gameBinDirPtr;

        private static readonly Callback1Fn Callback1 = OnCallback1;
        private static readonly Callback2Fn Callback2 = OnCallback2;
        private static readonly IntPtr Callback1Ptr = Marshal.GetFunctionPointerForDelegate(Callback1);
        private static readonly IntPtr Callback2Ptr = Marshal.GetFunctionPointerForDelegate(Callback2);

        internal static bool Loaded { get { return _dll != IntPtr.Zero; } }

        internal static void Load(string dllPath)
        {
            _dll = Native.LoadLibraryExW(dllPath, IntPtr.Zero, Native.LOAD_WITH_ALTERED_SEARCH_PATH);
            if (_dll == IntPtr.Zero)
                throw new Exception("LoadLibraryEx failed for " + dllPath + " win32=" + Marshal.GetLastWin32Error());

            IntPtr p = Native.GetProcAddress(_dll, "LauncherIpcGeneratePipeName");
            if (p == IntPtr.Zero) throw new Exception("LauncherIpcGeneratePipeName not found");
            _generatePipeName = (GeneratePipeNameFn)Marshal.GetDelegateForFunctionPointer(p, typeof(GeneratePipeNameFn));

            p = Native.GetProcAddress(_dll, "LauncherIpcStart");
            if (p == IntPtr.Zero) throw new Exception("LauncherIpcStart not found");
            _start = (StartFn)Marshal.GetDelegateForFunctionPointer(p, typeof(StartFn));

            p = Native.GetProcAddress(_dll, "LauncherIpcIsAuthenticated");
            if (p == IntPtr.Zero) throw new Exception("LauncherIpcIsAuthenticated not found");
            _isAuthenticated = (IsAuthenticatedFn)Marshal.GetDelegateForFunctionPointer(p, typeof(IsAuthenticatedFn));

            p = Native.GetProcAddress(_dll, "LauncherIpcStop");
            if (p == IntPtr.Zero) throw new Exception("LauncherIpcStop not found");
            _stop = (StopFn)Marshal.GetDelegateForFunctionPointer(p, typeof(StopFn));
        }

        internal static string GeneratePipeName()
        {
            const int chars = 64;
            IntPtr buffer = Marshal.AllocHGlobal(chars * 2 + 2);
            try
            {
                int ok = _generatePipeName(buffer, chars);
                if (ok != 1) throw new Exception("LauncherIpcGeneratePipeName failed win32=" + Marshal.GetLastWin32Error());
                return Marshal.PtrToStringUni(buffer);
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        internal static void StartServer(string pipeName, string gameBinDir)
        {
            _pipeNamePtr = Marshal.StringToHGlobalUni(pipeName);
            _gameBinDirPtr = Marshal.StringToHGlobalUni(gameBinDir);
            StartParams p = new StartParams();
            p.PipeName = _pipeNamePtr;
            p.GameBinDir = _gameBinDirPtr;
            p.Callback1 = Callback1Ptr;
            p.Context = IntPtr.Zero;
            p.Callback2 = Callback2Ptr;
            int ret = _start(ref p);
            if (ret != 1) throw new Exception("LauncherIpcStart failed ret=" + ret + " win32=" + Marshal.GetLastWin32Error());
        }

        internal static bool IsAuthenticated()
        {
            if (_isAuthenticated == null) return false;
            try { return _isAuthenticated(); } catch { return false; }
        }

        internal static void StopServer()
        {
            if (_stop == null) return;
            try { _stop(); } catch { }
        }

        private static void OnCallback1(IntPtr data, int ev, IntPtr context)
        {
            Program.Log("IPC callback1 ev=" + ev + " data=0x" + data.ToInt64().ToString("X") + " context=0x" + context.ToInt64().ToString("X"));
        }

        private static void OnCallback2(int ev, IntPtr context)
        {
            Program.Log("IPC callback2 ev=" + ev + " context=0x" + context.ToInt64().ToString("X"));
        }
    }

    internal static class Program
    {
        const string DefaultGameProcessName = "SilverPalaceClient-Win64-Shipping";
        const string WrapperProcessName = "SilverPalaceClient";
        const string AesKey = "vs0U9Jo1Iz3TpEfnTORHm7Eh";
        const string AesIV = "1aORFg5tC2AT5MBM";
        const string EnvName = "official_cn_release";
        const int DeviceUdidLength = 36;
        const int KeepShaderCacheSets = 2;

        static readonly object LogLock = new object();
        static string exeDir;
        static string logPath;

        static string launcherExe;
        static string launcherVersionDir;
        static string gameRoot;
        static string gameBinDir;
        static string installDir;
        static string wrapperExe;
        static string ipcDll;
        static string gameProcessName = DefaultGameProcessName;
        static byte[] aesKeyBytes = Encoding.ASCII.GetBytes(AesKey);
        static byte[] aesIVBytes = Encoding.ASCII.GetBytes(AesIV);
        static string aesKeyB64 = Convert.ToBase64String(Encoding.ASCII.GetBytes(AesKey));

        sealed class Options
        {
            public string GamePath = "";
            public string LauncherDir = "";
            public string InstallDir = "";
            public string GameProcess = "";
            public string Error = "";
        }

        sealed class CryptoCandidate
        {
            public byte[] Key;
            public byte[] IV;
            public int Offset;
            public bool RawKey;
            public bool RawIV;
        }

        [STAThread]
        static int Main(string[] args)
        {
            try { exeDir = Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName); }
            catch { exeDir = AppDomain.CurrentDomain.BaseDirectory; }
            if (string.IsNullOrEmpty(exeDir)) exeDir = AppDomain.CurrentDomain.BaseDirectory;
            logPath = Path.Combine(exeDir, "SipaNoLauncher.log");

            bool createdNew;
            using (Mutex mutex = new Mutex(true, "SipaNoLauncher_SingleInstance_Mutex", out createdNew))
            {
                if (!createdNew)
                {
                    Log("another SipaNoLauncher instance is already running");
                    return 0;
                }
                try
                {
                    return Run(args);
                }
                catch (Exception ex)
                {
                    Log("EXCEPTION " + ex.GetType().Name + ": " + ex.Message);
                    Log(ex.StackTrace);
                    if (Ipc.Loaded) Ipc.StopServer();
                    Alert("SipaNoLauncher 启动失败:\n\n" + ex.Message + "\n\n日志: " + logPath);
                    return 9;
                }
            }
        }

        static int Run(string[] args)
        {
            Log("=== SipaNoLauncher start, args=" + string.Join(" ", args));

            Options opt = ParseOptions(args);
            if (opt.Error.Length > 0)
            {
                Log("argument error: " + opt.Error);
                Alert("参数错误：" + opt.Error);
                return 2;
            }

            string requestedProcess = opt.GameProcess.Trim();
            if (requestedProcess.Length > 0)
            {
                if (requestedProcess.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    requestedProcess = requestedProcess.Substring(0, requestedProcess.Length - 4);
                gameProcessName = requestedProcess;
            }
            else
            {
                gameProcessName = DefaultGameProcessName;
            }

            string manualVersionDir = "";
            if (opt.GamePath.Length > 0)
            {
                if (!ResolveManualGamePaths(opt.GamePath, out manualVersionDir, out gameRoot))
                {
                    Log("manual game path did not resolve: " + opt.GamePath);
                    Alert("无法从 --game 指定的路径找到游戏目录。\n\n请填写游戏目录、SilverPalaceClient.exe、SilverPalaceClient-Win64-Shipping.exe 或启动器目录之一。");
                    return 7;
                }
                launcherVersionDir = manualVersionDir;
            }
            else if (opt.LauncherDir.Length > 0)
            {
                launcherVersionDir = NormalizeDir(opt.LauncherDir);
                if (!IsValidLauncherDir(launcherVersionDir))
                {
                    Log("manual launcher dir invalid: " + launcherVersionDir);
                    Alert("--launcher-dir 指定的目录里找不到 SilverPalaceLauncherCN.exe 和 launcher_ipc.dll。");
                    return 7;
                }
                gameRoot = FindGameRoot(launcherVersionDir);
                if (string.IsNullOrEmpty(gameRoot))
                {
                    Log("game root not found from launcher dir: " + launcherVersionDir);
                    Alert("找到了启动器，但找不到 Silver Palace 游戏目录。请用 --game 指定游戏目录。");
                    return 7;
                }
            }
            else
            {
                launcherExe = ResolveLauncher("");
                if (string.IsNullOrEmpty(launcherExe) || !File.Exists(launcherExe))
                {
                    Log("launcher exe not found");
                    Alert("找不到《白银之城》启动器。\n\n请用 --game 指定游戏或启动器路径，或用 --launcher-dir 指定启动器版本目录。");
                    return 7;
                }
                launcherVersionDir = Path.GetDirectoryName(launcherExe);
                gameRoot = FindGameRoot(launcherVersionDir);
                if (string.IsNullOrEmpty(gameRoot))
                {
                    Log("game root not found from launcher dir: " + launcherVersionDir);
                    Alert("找到了启动器，但找不到 Silver Palace 游戏目录。请用 --game 指定游戏目录。");
                    return 7;
                }
            }

            if (opt.LauncherDir.Length > 0)
            {
                string forcedLauncherDir = NormalizeDir(opt.LauncherDir);
                if (!IsValidLauncherDir(forcedLauncherDir))
                {
                    Log("manual launcher dir invalid: " + forcedLauncherDir);
                    Alert("--launcher-dir 指定的目录里找不到 SilverPalaceLauncherCN.exe 和 launcher_ipc.dll。");
                    return 7;
                }
                launcherVersionDir = forcedLauncherDir;
                if (string.IsNullOrEmpty(gameRoot))
                {
                    gameRoot = FindGameRoot(launcherVersionDir);
                    if (string.IsNullOrEmpty(gameRoot))
                    {
                        Log("game root not found from launcher dir: " + launcherVersionDir);
                        Alert("找到了启动器，但找不到 Silver Palace 游戏目录。请用 --game 指定游戏目录。");
                        return 7;
                    }
                }
            }

            if (string.IsNullOrEmpty(launcherVersionDir) || !IsValidLauncherDir(launcherVersionDir))
            {
                Log("launcher version dir unresolved or invalid");
                Alert("找不到启动器版本目录（包含 SilverPalaceLauncherCN.exe 和 launcher_ipc.dll）。\n\n请用 --game 或 --launcher-dir 指定。");
                return 7;
            }

            launcherExe = Path.Combine(launcherVersionDir, "SilverPalaceLauncherCN.exe");
            wrapperExe = Path.Combine(gameRoot, "SilverPalaceClient.exe");
            gameBinDir = Path.Combine(gameRoot, "SilverPalace");
            gameBinDir = Path.Combine(gameBinDir, "Binaries");
            gameBinDir = Path.Combine(gameBinDir, "Win64");
            if (opt.InstallDir.Trim().Length > 0)
                installDir = opt.InstallDir.Trim();
            else
            {
                installDir = Path.Combine(gameRoot, "SDKGamedata");
                installDir = Path.Combine(installDir, "Paks");
            }
            ipcDll = Path.Combine(launcherVersionDir, "launcher_ipc.dll");

            Log("option.game=" + opt.GamePath);
            Log("option.launcherDir=" + opt.LauncherDir);
            Log("option.installDir=" + opt.InstallDir);
            Log("option.gameProcess=" + gameProcessName);
            Log("launcher=" + launcherExe);
            Log("gameRoot=" + gameRoot);
            Log("wrapper=" + wrapperExe);
            Log("gameBinDir=" + gameBinDir);
            Log("installDir=" + installDir);
            Log("ipcDll=" + ipcDll);

            if (!File.Exists(wrapperExe) ||
                !File.Exists(Path.Combine(gameBinDir, gameProcessName + ".exe")) ||
                !File.Exists(ipcDll))
            {
                Log("required files are missing");
                Alert("游戏文件不完整：找不到外壳、游戏本体或 launcher_ipc.dll。请检查 --game / --launcher-dir / --game-process。");
                return 7;
            }

            LoadCryptoMaterial();

            string udid, persistedMac;
            if (!TryReadDeviceIdentity(out udid, out persistedMac))
            {
                Alert("未读取到设备 ID。\n\n" +
                    "请先用官方启动器启动游戏到登录界面（不是用 SipaNoLauncher），再重试。\n" +
                    "如果 UAC 使用了另一个管理员账号，请改用运行官方启动器的同一 Windows 账号运行本工具。\n\n" +
                    "已尝试读取：\n" +
                    "1. %APPDATA%\\SilverPalaceLauncherCN\\data\\unique_device_id.conf.dat\n" +
                    "2. 其他本机 Windows 账号的 unique_device_id.conf.dat\n" +
                    "3. 注册表 HKLM\\SOFTWARE\\Happyelements\\SilverPalaceLauncherCN\\DeviceUDID\n\n" +
                    "详情见日志：" + logPath);
                return 8;
            }
            string mac = GetTicketMac(persistedMac);
            if (string.IsNullOrEmpty(mac))
            {
                Log("unable to determine MAC address");
                Alert("无法确定本机网卡 MAC 地址。");
                return 8;
            }
            Log("deviceUdid=" + udid + " mac=" + mac);

            if (!PrepareGameState()) return 0;
            CleanupOldShaderCaches();

            Ipc.Load(ipcDll);
            string pipeName = Ipc.GeneratePipeName();
            Log("pipe=" + pipeName);

            string memoryName = "SilverPalace_" + Guid.NewGuid().ToString("N");
            string keyArg = EncryptBase64(memoryName);
            DateTime now = DateTime.Now;
            DateTime utcNow = now.ToUniversalTime();
            long ts = (long)(utcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
            string ticketTime = now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
            string ticket = "||" + mac + "|" + ticketTime + "|" + aesKeyB64;
            string json = "{\"DeviceUDID\":\"" + JsonEscape(udid) +
                "\",\"InstallDir\":\"" + JsonEscape(installDir) +
                "\",\"IpcPipeName\":\"" + JsonEscape(pipeName) +
                "\",\"SubPlatform\":\"\",\"Ticket\":\"" + JsonEscape(ticket) +
                "\",\"Timestamp\":" + ts +
                ",\"TrackId\":\"\",\"account\":\"\",\"env\":\"" + EnvName + "\"}";
            string payload = EncryptBase64(json);
            Log("memoryName=" + memoryName);
            Log("keyArg=" + keyArg);
            Log("ticket=" + ticket);
            Log("json=" + json);

            IntPtr hMap = Native.CreateFileMappingW(new IntPtr(-1), IntPtr.Zero, Native.PAGE_READWRITE, 0, 0x800, memoryName);
            if (hMap == IntPtr.Zero)
            {
                Ipc.StopServer();
                throw new Exception("CreateFileMapping failed win32=" + Marshal.GetLastWin32Error());
            }
            IntPtr view = Native.MapViewOfFile(hMap, Native.FILE_MAP_WRITE, 0, 0, UIntPtr.Zero);
            if (view == IntPtr.Zero)
            {
                Ipc.StopServer();
                throw new Exception("MapViewOfFile failed win32=" + Marshal.GetLastWin32Error());
            }
            byte[] payloadBytes = Encoding.ASCII.GetBytes(payload);
            if (payloadBytes.Length >= 0x800)
            {
                Ipc.StopServer();
                throw new Exception("payload too large");
            }
            Marshal.Copy(payloadBytes, 0, view, payloadBytes.Length);
            IntPtr hSem = Native.CreateSemaphoreW(IntPtr.Zero, 1, 1, memoryName + "_sem");
            if (hSem == IntPtr.Zero)
            {
                Ipc.StopServer();
                throw new Exception("CreateSemaphore failed win32=" + Marshal.GetLastWin32Error());
            }
            Log("shared memory and semaphore created");

            Ipc.StartServer(pipeName, gameBinDir);
            Log("IPC server started");

            List<int> baseline = PidsOf(gameProcessName);
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = wrapperExe;
            psi.Arguments = "-Key=" + keyArg + " -ClickId= --enable-metrics --log-level=info";
            psi.WorkingDirectory = gameRoot;
            psi.UseShellExecute = false;
            Process wrapper = Process.Start(psi);
            if (wrapper == null)
            {
                Ipc.StopServer();
                throw new Exception("SilverPalaceClient.exe did not start");
            }
            Log("wrapper started pid=" + wrapper.Id);

            int gamePid = WaitForNewGameProcess(baseline, 30);
            if (gamePid == 0)
            {
                Log("game process not found");
                try { wrapper.Kill(); } catch { }
                Ipc.StopServer();
                return 3;
            }
            DateTime gameStart = DateTime.Now;
            try { gameStart = Process.GetProcessById(gamePid).StartTime; } catch { }
            Log("game pid=" + gamePid);

            IntPtr gameHwnd = IntPtr.Zero;
            bool winSeen = false;
            bool authLogged = false;
            double winSeenAt = 0;
            Stopwatch guard = Stopwatch.StartNew();
            while (guard.Elapsed.TotalSeconds < 60)
            {
                if (!ProcessExists(gamePid))
                {
                    Log("game process exited during boot");
                    try { wrapper.Kill(); } catch { }
                    Ipc.StopServer();
                    return 4;
                }
                if (!winSeen)
                {
                    IntPtr gh = FindGameWindow(gamePid);
                    if (gh != IntPtr.Zero)
                    {
                        winSeen = true;
                        gameHwnd = gh;
                        winSeenAt = guard.Elapsed.TotalSeconds;
                        Log("game window: " + Describe(gh));
                    }
                }
                if (!authLogged && Ipc.IsAuthenticated())
                {
                    authLogged = true;
                    Log("IPC authenticated");
                }
                if (winSeen && guard.Elapsed.TotalSeconds - winSeenAt >= 3) break;
                if (!winSeen && guard.Elapsed.TotalSeconds >= 60) break;
                Thread.Sleep(100);
            }
            Log("guard end: winSeen=" + winSeen + " auth=" + authLogged + " t=" + (int)guard.Elapsed.TotalMilliseconds + "ms");

            int wrapperPid = GetParentPid(gamePid);
            if (wrapperPid <= 0) wrapperPid = wrapper.Id;
            if (wrapperPid <= 0) wrapperPid = FindWrapperByStartTime(gameStart);
            Log("watchdog started game=" + gamePid + " wrapper=" + wrapperPid);
            Watchdog(gamePid, gameHwnd, wrapperPid, gameStart);
            Log("watchdog exit");
            CleanupOldShaderCaches();
            Ipc.StopServer();
            return 0;
        }

        static Options ParseOptions(string[] args)
        {
            Options o = new Options();
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (string.IsNullOrEmpty(a)) continue;
                string lc = a.ToLowerInvariant();

                if (lc == "--game" || lc == "--game-path" || lc == "--launcher" || lc == "-launcherexe" || lc == "-game")
                {
                    if (i + 1 >= args.Length) { o.Error = "缺少参数值: " + a; continue; }
                    o.GamePath = args[++i];
                    continue;
                }
                if (lc.StartsWith("--game=")) { o.GamePath = a.Substring(7); continue; }
                if (lc.StartsWith("--game-path=")) { o.GamePath = a.Substring(12); continue; }
                if (lc.StartsWith("--launcher=")) { o.GamePath = a.Substring(11); continue; }
                if (lc.StartsWith("-launcherexe=")) { o.GamePath = a.Substring(13); continue; }
                if (lc.StartsWith("-game=")) { o.GamePath = a.Substring(6); continue; }

                if (lc == "--launcher-dir" || lc == "--launcherdir" || lc == "-launcherdir")
                {
                    if (i + 1 >= args.Length) { o.Error = "缺少参数值: " + a; continue; }
                    o.LauncherDir = args[++i];
                    continue;
                }
                if (lc.StartsWith("--launcher-dir=")) { o.LauncherDir = a.Substring(15); continue; }
                if (lc.StartsWith("--launcherdir=")) { o.LauncherDir = a.Substring(14); continue; }

                if (lc == "--install-dir" || lc == "--installdir" || lc == "-installdir")
                {
                    if (i + 1 >= args.Length) { o.Error = "缺少参数值: " + a; continue; }
                    o.InstallDir = args[++i];
                    continue;
                }
                if (lc.StartsWith("--install-dir=")) { o.InstallDir = a.Substring(14); continue; }
                if (lc.StartsWith("--installdir=")) { o.InstallDir = a.Substring(13); continue; }

                if (lc == "--game-process" || lc == "--gameprocess" || lc == "-gameprocess")
                {
                    if (i + 1 >= args.Length) { o.Error = "缺少参数值: " + a; continue; }
                    o.GameProcess = args[++i];
                    continue;
                }
                if (lc.StartsWith("--game-process=")) { o.GameProcess = a.Substring(15); continue; }
                if (lc.StartsWith("--gameprocess=")) { o.GameProcess = a.Substring(14); continue; }

                o.Error = "未知参数: " + a;
            }
            return o;
        }

        static string NormalizeDir(string p)
        {
            if (string.IsNullOrEmpty(p)) return "";
            p = p.Trim().Trim('"');
            if (p.Length == 0) return "";
            try { return Path.GetFullPath(p); } catch { return p; }
        }

        static bool IsValidLauncherDir(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
            return File.Exists(Path.Combine(dir, "SilverPalaceLauncherCN.exe")) &&
                   File.Exists(Path.Combine(dir, "launcher_ipc.dll"));
        }

        static Version ParseVersionDir(string name)
        {
            try { return new Version(name); } catch { return new Version(0, 0); }
        }

        static void ConsiderLauncherDir(string dir, ref string best, ref Version bestV)
        {
            if (!IsValidLauncherDir(dir)) return;
            Version v = ParseVersionDir(Path.GetFileName(dir));
            if (best.Length == 0 || v > bestV) { best = dir; bestV = v; }
        }

        static string FindLauncherVersionDirNearGameRoot(string gameRoot)
        {
            string best = "";
            Version bestV = new Version(0, 0);
            var roots = new List<string>();
            string parent = Path.GetDirectoryName(gameRoot);
            if (!string.IsNullOrEmpty(parent))
            {
                roots.Add(parent);
                string gp = Path.GetDirectoryName(parent);
                if (!string.IsNullOrEmpty(gp)) roots.Add(gp);
            }
            roots.Add(gameRoot);
            foreach (string root in roots)
            {
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
                ConsiderLauncherDir(root, ref best, ref bestV);
                try
                {
                    foreach (string d in Directory.GetDirectories(root))
                        ConsiderLauncherDir(d, ref best, ref bestV);
                }
                catch { }
            }
            return best;
        }

        static bool ResolveManualGamePaths(string input, out string versionDir, out string gameRootOut)
        {
            versionDir = "";
            gameRootOut = "";
            string p = input.Trim().Trim('"');
            if (p.Length == 0) return false;
            string full;
            try { full = Path.GetFullPath(p); }
            catch { Log("invalid --game path: " + input); return false; }
            if (!File.Exists(full) && !Directory.Exists(full))
            {
                Log("--game path not found: " + full);
                return false;
            }
            string inputDir = File.Exists(full) ? Path.GetDirectoryName(full) : full;
            if (IsValidLauncherDir(inputDir)) versionDir = inputDir;
            string dir = inputDir;
            for (int i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
            {
                if (File.Exists(Path.Combine(dir, "SilverPalaceClient.exe")) &&
                    Directory.Exists(Path.Combine(dir, "SilverPalace")))
                {
                    gameRootOut = dir;
                    break;
                }
                string candidate = Path.Combine(dir, "Silver Palace");
                if (File.Exists(Path.Combine(candidate, "SilverPalaceClient.exe")))
                {
                    gameRootOut = candidate;
                    break;
                }
                dir = Path.GetDirectoryName(dir);
            }
            if (gameRootOut.Length == 0)
            {
                Log("no Silver Palace game root found from: " + full);
                return false;
            }
            if (versionDir.Length == 0) versionDir = FindLauncherVersionDirNearGameRoot(gameRootOut);
            return true;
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

        static string FindGameRoot(string versionDir)
        {
            string dir = versionDir;
            for (int i = 0; i < 4 && !string.IsNullOrEmpty(dir); i++)
            {
                string candidate = Path.Combine(dir, "Silver Palace");
                if (File.Exists(Path.Combine(candidate, "SilverPalaceClient.exe"))) return candidate;
                dir = Path.GetDirectoryName(dir);
            }
            return "";
        }

        static bool TryReadDeviceIdentity(out string udid, out string persistedMac)
        {
            udid = "";
            persistedMac = "";

            // 1. Current Windows user's launcher config.
            string currentConfig = GetDeviceConfigPath(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            string unusedReason;
            if (TryReadDeviceConfigFile(currentConfig, out udid, out persistedMac, out unusedReason))
            {
                Log("device identity source=user config " + currentConfig);
                return true;
            }

            // 2. Another local Windows account ran the official launcher. This is the common
            //    case when UAC uses a different administrator account. Using its full config
            //    also keeps the launcher's persisted MAC (link) available.
            string otherConfig = FindOtherProfileDeviceConfig(currentConfig, out udid, out persistedMac);
            if (otherConfig.Length > 0)
            {
                Log("device identity source=other profile config " + otherConfig);
                return true;
            }

            // 3. The launcher also writes DeviceUDID to HKLM, which is independent of the
            //    Windows account that approved UAC / runs the tool.
            string registryUdid = ReadRegistryDeviceUdid();
            if (registryUdid.Length > 0)
            {
                udid = registryUdid;
                persistedMac = "";
                Log("device identity source=registry DeviceUDID");
                return true;
            }

            Log("device identity unavailable (currentConfig=" + currentConfig + ", registry=missing, otherProfiles=none)");
            return false;
        }

        static string GetDeviceConfigPath(string profileDir)
        {
            if (string.IsNullOrEmpty(profileDir)) return "";
            return Path.Combine(profileDir, "AppData", "Roaming", "SilverPalaceLauncherCN", "data", "unique_device_id.conf.dat");
        }

        static bool TryReadDeviceConfigFile(string file, out string udid, out string persistedMac, out string reason)
        {
            udid = "";
            persistedMac = "";
            reason = "";
            try
            {
                if (string.IsNullOrEmpty(file) || !File.Exists(file))
                {
                    Log("device config missing: " + file);
                    return false;
                }
                string raw;
                using (FileStream fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (StreamReader reader = new StreamReader(fs, Encoding.UTF8, true))
                {
                    raw = reader.ReadToEnd();
                }
                Match sm = Regex.Match(raw, "\"state\"\\s*:\\s*\"([^\"]+)\"");
                if (!sm.Success)
                {
                    Log("state field missing in device config: " + file);
                    return false;
                }
                string stateJson;
                try
                {
                    stateJson = Encoding.UTF8.GetString(Convert.FromBase64String(sm.Groups[1].Value));
                }
                catch (Exception ex)
                {
                    Log("device state decode failed: " + file + ": " + ex.Message);
                    return false;
                }
                Match fm = Regex.Match(stateJson, "\"fp\"\\s*:\\s*\"([0-9a-fA-F]+)\"");
                if (!fm.Success || fm.Groups[1].Value.Length < DeviceUdidLength)
                {
                    Log("fp field missing or short in device state: " + file);
                    return false;
                }
                udid = fm.Groups[1].Value.Substring(0, DeviceUdidLength);
                Match lm = Regex.Match(raw, "\"link\"\\s*:\\s*\"([^\"]+)\"");
                if (lm.Success) persistedMac = lm.Groups[1].Value;
                return true;
            }
            catch (Exception ex)
            {
                Log("device config read failed: " + file + ": " + ex.Message);
                return false;
            }
        }

        static string ReadRegistryDeviceUdid()
        {
            string[] subkeys = new string[]
            {
                @"SOFTWARE\Happyelements\SilverPalaceLauncherCN",
                @"SOFTWARE\WOW6432Node\Happyelements\SilverPalaceLauncherCN"
            };
            foreach (string subkey in subkeys)
            {
                try
                {
                    using (RegistryKey key = Registry.LocalMachine.OpenSubKey(subkey, false))
                    {
                        if (key == null) continue;
                        string value = key.GetValue("DeviceUDID") as string;
                        if (string.IsNullOrEmpty(value)) continue;
                        if (value.Length < DeviceUdidLength)
                        {
                            Log("registry DeviceUDID too short in HKLM\\" + subkey);
                            continue;
                        }
                        string candidate = value.Substring(0, DeviceUdidLength);
                        if (!Regex.IsMatch(candidate, "^[0-9a-fA-F]+$"))
                        {
                            Log("registry DeviceUDID is not hex in HKLM\\" + subkey);
                            continue;
                        }
                        Log("registry DeviceUDID found in HKLM\\" + subkey);
                        return candidate;
                    }
                }
                catch (Exception ex)
                {
                    Log("registry DeviceUDID read failed: HKLM\\" + subkey + ": " + ex.Message);
                }
            }
            return "";
        }

        static string FindOtherProfileDeviceConfig(string currentConfig, out string udid, out string persistedMac)
        {
            udid = "";
            persistedMac = "";
            string bestPath = "";
            string bestUdid = "";
            string bestMac = "";
            DateTime bestTime = DateTime.MinValue;
            string currentFull = "";
            try { if (!string.IsNullOrEmpty(currentConfig)) currentFull = Path.GetFullPath(currentConfig); } catch { }

            var roots = new List<string>();
            try
            {
                string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                string systemDrive = Path.GetPathRoot(windows);
                if (!string.IsNullOrEmpty(systemDrive)) roots.Add(Path.Combine(systemDrive, "Users"));
            }
            catch { }
            try
            {
                string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrEmpty(profile))
                {
                    string parent = Path.GetDirectoryName(profile.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                    if (!string.IsNullOrEmpty(parent)) roots.Add(parent);
                }
            }
            catch { }

            foreach (string root in roots)
            {
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
                string[] dirs;
                try { dirs = Directory.GetDirectories(root); } catch { continue; }
                foreach (string dir in dirs)
                {
                    string candidatePath = GetDeviceConfigPath(dir);
                    if (candidatePath.Length == 0 || !File.Exists(candidatePath)) continue;
                    string full = "";
                    try { full = Path.GetFullPath(candidatePath); } catch { }
                    if (full.Length > 0 && currentFull.Length > 0 && string.Equals(full, currentFull, StringComparison.OrdinalIgnoreCase)) continue;
                    string candidateUdid, candidateMac, candidateReason;
                    if (!TryReadDeviceConfigFile(candidatePath, out candidateUdid, out candidateMac, out candidateReason)) continue;
                    DateTime t = DateTime.MinValue;
                    try { t = File.GetLastWriteTimeUtc(candidatePath); } catch { }
                    if (bestPath.Length == 0 || t > bestTime)
                    {
                        bestPath = candidatePath;
                        bestUdid = candidateUdid;
                        bestMac = candidateMac;
                        bestTime = t;
                    }
                }
            }
            if (bestPath.Length > 0)
            {
                udid = bestUdid;
                persistedMac = bestMac;
                return bestPath;
            }
            return "";
        }

        static string NormalizeMac(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string n = s.Replace(":", "").Replace("-", "").Trim().ToLowerInvariant();
            if (n.Length != 12) return "";
            for (int i = 0; i < n.Length; i++)
            {
                char c = n[i];
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return "";
            }
            return n;
        }

        static byte[] MacBytes(string normalized)
        {
            byte[] b = new byte[6];
            for (int i = 0; i < 6; i++) b[i] = Convert.ToByte(normalized.Substring(i * 2, 2), 16);
            return b;
        }

        static string FormatMac(byte[] bytes)
        {
            if (bytes == null || bytes.Length != 6) return "";
            return BitConverter.ToString(bytes).Replace("-", ":").ToUpperInvariant();
        }

        static bool HasIPv4Gateway(NetworkInterface nic)
        {
            try
            {
                IPInterfaceProperties props = nic.GetIPProperties();
                foreach (GatewayIPAddressInformation gw in props.GatewayAddresses)
                {
                    if (gw.Address.AddressFamily == AddressFamily.InterNetwork && !gw.Address.Equals(IPAddress.Any))
                        return true;
                }
            }
            catch { }
            return false;
        }

        static bool IsPhysicalType(NetworkInterfaceType t)
        {
            return t == NetworkInterfaceType.Ethernet ||
                t == NetworkInterfaceType.Wireless80211 ||
                t == NetworkInterfaceType.GigabitEthernet ||
                t == NetworkInterfaceType.FastEthernetT ||
                t == NetworkInterfaceType.FastEthernetFx ||
                t == NetworkInterfaceType.Ethernet3Megabit;
        }

        static string GetTicketMac(string persistedMac)
        {
            string persistedNorm = NormalizeMac(persistedMac);
            NetworkInterface best = null;
            int bestScore = -1;
            try
            {
                foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    byte[] pa;
                    try { pa = nic.GetPhysicalAddress().GetAddressBytes(); } catch { continue; }
                    if (pa == null || pa.Length != 6) continue;
                    string norm = BitConverter.ToString(pa).Replace("-", "").ToLowerInvariant();
                    bool match = persistedNorm.Length == 12 && norm == persistedNorm;
                    bool gw = HasIPv4Gateway(nic);
                    bool phys = IsPhysicalType(nic.NetworkInterfaceType);
                    int score = (gw ? 4 : 0) + (phys ? 2 : 0) + (match ? 8 : 0);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = nic;
                    }
                }
            }
            catch (Exception ex)
            {
                Log("MAC enumeration failed: " + ex.Message);
            }
            if (best != null)
            {
                string chosen = FormatMac(best.GetPhysicalAddress().GetAddressBytes());
                Log("selected network interface: " + best.Name + " score=" + bestScore + " mac=" + chosen);
                return chosen;
            }
            if (persistedNorm.Length == 12)
            {
                string fallback = FormatMac(MacBytes(persistedNorm));
                Log("using persisted link MAC fallback: " + fallback);
                return fallback;
            }
            return "";
        }

        static bool PrepareGameState()
        {
            List<int> pids = PidsOf(gameProcessName);
            if (pids.Count == 0) return true;
            var withWindow = new List<int>();
            foreach (int pid in pids)
                if (FindGameWindow(pid) != IntPtr.Zero) withWindow.Add(pid);
            if (withWindow.Count > 0)
            {
                Log("game already running with window: " + string.Join(",", withWindow.ConvertAll(i => i.ToString()).ToArray()));
                return false;
            }
            Log("killing stale windowless clients: " + string.Join(",", pids.ConvertAll(i => i.ToString()).ToArray()));
            foreach (int pid in pids) { KillChildren(pid); KillPid(pid); }
            Thread.Sleep(1200);
            return true;
        }

        static int WaitForNewGameProcess(List<int> baseline, int seconds)
        {
            Stopwatch sw = Stopwatch.StartNew();
            while (sw.Elapsed.TotalSeconds < seconds)
            {
                int pid = NewPid(gameProcessName, baseline);
                if (pid != 0) return pid;
                Thread.Sleep(50);
            }
            return 0;
        }

        static bool ProcessExists(int pid)
        {
            try { using (Process p = Process.GetProcessById(pid)) { return !p.HasExited; } } catch { return false; }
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

        static void KillPid(int pid)
        {
            try { using (Process p = Process.GetProcessById(pid)) { p.Kill(); } } catch { }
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
                foreach (var p in Process.GetProcessesByName(WrapperProcessName))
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

        static void KillChildren(int pid)
        {
            try
            {
                foreach (var p in Process.GetProcesses())
                {
                    try { if (GetParentPid(p.Id) == pid) { try { p.Kill(); } catch { } } }
                    catch { }
                    p.Dispose();
                }
            }
            catch { }
        }

        static Native.RECT RectOf(IntPtr h)
        {
            Native.RECT r;
            Native.GetWindowRect(h, out r);
            return r;
        }

        static string Describe(IntPtr h)
        {
            var r = RectOf(h);
            var sb = new StringBuilder(256);
            Native.GetWindowTextW(h, sb, 256);
            var cls = new StringBuilder(256);
            Native.GetClassNameW(h, cls, 256);
            return "0x" + h.ToInt64().ToString("X") + "|" + (Native.IsWindowVisible(h) ? "V" : "H") + "|" +
                r.Left + "," + r.Top + "," + r.Right + "," + r.Bottom + "|" + cls + "|" + sb;
        }

        static IntPtr FindGameWindow(int pid)
        {
            IntPtr found = IntPtr.Zero;
            Native.EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                uint wp;
                Native.GetWindowThreadProcessId(h, out wp);
                if ((int)wp != pid || found != IntPtr.Zero) return true;
                if (IsGameWindowCandidate(h)) { found = h; return false; }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        static bool IsGameWindowCandidate(IntPtr h)
        {
            // A minimized window is still a live game window. Its rectangle is
            // off-screen (e.g. -16000,-16000) and tiny, so never use size for it.
            if (Native.IsIconic(h)) return true;
            if (!Native.IsWindowVisible(h)) return false;

            // The game's real top-level window has the "UnrealWindow" class.
            // Callers already verify that the window belongs to the game PID.
            // Do not judge it by rectangle size: DPI scaling, the in-game
            // resolution and window borders all change the outer rectangle.
            var cls = new StringBuilder(256);
            Native.GetClassNameW(h, cls, 256);
            return string.Equals(cls.ToString(), "UnrealWindow", StringComparison.Ordinal);
        }

        static bool TestGameWindow(int pid, IntPtr h)
        {
            if (h != IntPtr.Zero && Native.IsWindow(h))
            {
                uint wp;
                Native.GetWindowThreadProcessId(h, out wp);
                if ((int)wp == pid)
                {
                    if (IsGameWindowCandidate(h)) return true;
                }
            }
            // The cached handle may be stale, hidden, or belong to another window now.
            // Look for another live window owned by the game process.
            return FindGameWindow(pid) != IntPtr.Zero;
        }

        static void Watchdog(int gamePid, IntPtr gameHwnd, int wrapperPid, DateTime gameStart)
        {
            double? noWinSince = null, lastCpu = null, idleSince = null;
            var sw = Stopwatch.StartNew();
            while (true)
            {
                Process gp = null;
                try { gp = Process.GetProcessById(gamePid); } catch { gp = null; }
                if (gp == null)
                {
                    Thread.Sleep(2000);
                    if (wrapperPid > 0 && ProcessExists(wrapperPid))
                    {
                        KillPid(wrapperPid);
                        Log("wrapper " + wrapperPid + " lingered after game exit; killed");
                    }
                    else
                    {
                        int w2 = FindWrapperByStartTime(gameStart);
                        if (w2 > 0) { KillPid(w2); Log("wrapper " + w2 + " lingered after game exit; killed"); }
                    }
                    Log("game exited; watchdog done");
                    return;
                }
                bool winOk = false;
                try { winOk = TestGameWindow(gamePid, gameHwnd); } catch { }
                if (winOk)
                {
                    if (noWinSince != null) Log("game window is back");
                    noWinSince = null;
                    lastCpu = null;
                    idleSince = null;
                }
                else
                {
                    double now = sw.Elapsed.TotalSeconds;
                    if (noWinSince == null)
                    {
                        noWinSince = now;
                        Log("game window gone; waiting for shutdown to finish");
                    }
                    double cpu = 0;
                    try { cpu = gp.TotalProcessorTime.TotalMilliseconds; } catch { }
                    if (lastCpu == null || Math.Abs(cpu - lastCpu.Value) >= 1)
                    {
                        lastCpu = cpu;
                        idleSince = now;
                    }
                    double idleFor = now - idleSince.Value;
                    double goneFor = now - noWinSince.Value;
                    if (idleFor >= 5 || goneFor >= 30)
                    {
                        long mb = 0;
                        try { mb = gp.WorkingSet64 / (1024 * 1024); } catch { }
                        Log("ghost: window gone for " + (int)goneFor + "s, no CPU progress for " + (int)idleFor +
                            "s, still alive (" + mb + " MB) -> killing pid=" + gamePid);
                        KillChildren(gamePid);
                        KillPid(gamePid);
                        if (wrapperPid > 0) KillPid(wrapperPid);
                        else
                        {
                            int w2 = FindWrapperByStartTime(gameStart);
                            if (w2 > 0) KillPid(w2);
                        }
                        return;
                    }
                }
                try { gp.Dispose(); } catch { }
                Thread.Sleep(1000);
            }
        }

        static void CleanupOldShaderCaches()
        {
            try
            {
                // The game may still be terminating after the watchdog issued a kill.
                for (int i = 0; i < 20 && PidsOf(gameProcessName).Count > 0; i++) Thread.Sleep(100);
                if (PidsOf(gameProcessName).Count > 0)
                {
                    Log("shader cache cleanup skipped: game is still running");
                    return;
                }

                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string cacheDir = Path.Combine(Path.Combine(local, "NVIDIA"), "DXCache");
                if (!Directory.Exists(cacheDir)) return;

                string summary = CleanupOldShaderCacheSets(cacheDir, gameProcessName, KeepShaderCacheSets, false);
                if (summary.Length > 0) Log("shader cache cleanup: " + summary);
            }
            catch (Exception ex)
            {
                Log("shader cache cleanup failed: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        // NVIDIA DXCache stores "<8 hex prefix><8 hex cache-set id>.nvph"; the file header
        // names the executable that owns it. Keep the newest sets and delete older ones.
        static string CleanupOldShaderCacheSets(string cacheDir, string processName, int keepSets, bool dryRun)
        {
            if (keepSets < 1) keepSets = 1;
            string procName = (processName ?? "").Trim();
            if (procName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                procName = procName.Substring(0, procName.Length - 4);
            if (procName.Length == 0) return "";
            if (PidsOf(procName).Count > 0) return "skipped: " + procName + " is running";

            string needle = procName.ToLowerInvariant() + ".exe";
            var groups = new Dictionary<string, List<FileInfo>>();
            foreach (string path in Directory.GetFiles(cacheDir, "*.nvph"))
            {
                try
                {
                    string baseName = Path.GetFileNameWithoutExtension(path);
                    if (baseName.Length != 16) continue;
                    bool isHex = true;
                    for (int i = 0; i < baseName.Length; i++)
                    {
                        char c = baseName[i];
                        if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'))) { isHex = false; break; }
                    }
                    if (!isHex) continue;

                    string header;
                    using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        byte[] buffer = new byte[512];
                        int read = fs.Read(buffer, 0, buffer.Length);
                        header = Encoding.ASCII.GetString(buffer, 0, read).ToLowerInvariant();
                    }
                    if (header.IndexOf(needle, StringComparison.Ordinal) < 0) continue;

                    string setKey = baseName.Substring(8, 8);
                    List<FileInfo> files;
                    if (!groups.TryGetValue(setKey, out files))
                    {
                        files = new List<FileInfo>();
                        groups.Add(setKey, files);
                    }
                    files.Add(new FileInfo(path));
                }
                catch (Exception ex)
                {
                    Log("shader cache cleanup: skip " + Path.GetFileName(path) + " (" + ex.GetType().Name + ")");
                }
            }
            if (groups.Count == 0) return "";

            var order = new List<KeyValuePair<string, DateTime>>();
            foreach (KeyValuePair<string, List<FileInfo>> kv in groups)
            {
                DateTime newest = DateTime.MinValue;
                foreach (FileInfo fi in kv.Value)
                {
                    try { if (fi.LastWriteTimeUtc > newest) newest = fi.LastWriteTimeUtc; } catch { }
                }
                order.Add(new KeyValuePair<string, DateTime>(kv.Key, newest));
            }
            order.Sort(delegate(KeyValuePair<string, DateTime> a, KeyValuePair<string, DateTime> b)
            {
                return b.Value.CompareTo(a.Value);
            });

            int keep = Math.Min(keepSets, order.Count);
            int removedSets = 0;
            int removedFiles = 0;
            int failedFiles = 0;
            long freedBytes = 0;
            for (int s = keep; s < order.Count; s++)
            {
                bool removedAny = false;
                foreach (FileInfo fi in groups[order[s].Key])
                {
                    try
                    {
                        long len = fi.Length;
                        if (!dryRun) fi.Delete();
                        freedBytes += len;
                        removedFiles++;
                        removedAny = true;
                    }
                    catch (Exception ex)
                    {
                        failedFiles++;
                        Log("shader cache cleanup: could not delete " + fi.Name + " (" + ex.GetType().Name + ")");
                    }
                }
                if (removedAny) removedSets++;
            }
            if (removedFiles == 0 && failedFiles == 0) return "";
            string summary = "game=" + procName + " sets=" + order.Count + " keep=" + keep +
                " removed_sets=" + removedSets + " removed_files=" + removedFiles +
                " freed_mb=" + (freedBytes / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture);
            if (failedFiles > 0) summary += " failed=" + failedFiles;
            if (dryRun) summary = "dry_run=1 " + summary;
            return summary;
        }

        static string JsonEscape(string s)
        {
            if (s == null) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        static string EncryptBase64(string plaintext)
        {
            using (Aes aes = Aes.Create())
            {
                aes.KeySize = 192;
                aes.BlockSize = 128;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                aes.Key = aesKeyBytes;
                aes.IV = aesIVBytes;
                using (MemoryStream ms = new MemoryStream())
                using (CryptoStream cs = new CryptoStream(ms, aes.CreateEncryptor(), CryptoStreamMode.Write))
                {
                    byte[] data = Encoding.UTF8.GetBytes(plaintext);
                    cs.Write(data, 0, data.Length);
                    cs.FlushFinalBlock();
                    return Convert.ToBase64String(ms.ToArray());
                }
            }
        }

        static void LoadCryptoMaterial()
        {
            aesKeyBytes = Encoding.ASCII.GetBytes(AesKey);
            aesIVBytes = Encoding.ASCII.GetBytes(AesIV);
            aesKeyB64 = Convert.ToBase64String(aesKeyBytes);
            try
            {
                string[] files = new string[]
                {
                    launcherExe,
                    Path.Combine(launcherVersionDir, "launchbase_dynamic.dll")
                };
                foreach (string file in files)
                {
                    if (string.IsNullOrEmpty(file) || !File.Exists(file)) continue;
                    byte[] key, iv;
                    if (TryExtractCryptoKeyIV(file, out key, out iv))
                    {
                        aesKeyBytes = key;
                        aesIVBytes = iv;
                        aesKeyB64 = Convert.ToBase64String(key);
                        Log("AES key/iv dynamically loaded from " + file);
                        return;
                    }
                }
                Log("AES key/iv not found dynamically; using built-in fallback");
            }
            catch (Exception ex)
            {
                Log("AES key/iv dynamic extraction failed: " + ex.Message + "; using built-in fallback");
            }
        }

        static bool TryExtractCryptoKeyIV(string file, out byte[] key, out byte[] iv)
        {
            key = null;
            iv = null;
            byte[] data;
            try { data = File.ReadAllBytes(file); }
            catch (Exception ex)
            {
                Log("crypto scan read failed: " + file + " " + ex.Message);
                return false;
            }

            var candidates = new List<CryptoCandidate>();
            int n = data.Length;
            for (int i = 0; i < n; )
            {
                if (!IsBase64Byte(data[i])) { i++; continue; }
                int keyStart = i;
                while (i < n && IsBase64Byte(data[i])) i++;
                int keyLen = i - keyStart;
                if (keyLen != 32) continue;

                bool keyHasPadding = false;
                for (int j = keyStart; j < keyStart + 32; j++)
                    if (data[j] == (byte)'=') { keyHasPadding = true; break; }
                if (keyHasPadding) continue;

                int p = i;
                while (p < n && data[p] == 0) p++;
                if (p == i) continue;

                int ivStart = p;
                int q = p;
                while (q < n && IsBase64Byte(data[q])) q++;
                if (q - ivStart != 24) { i = q; continue; }
                if (q >= n || data[q] != 0) { i = q; continue; }
                if (data[ivStart + 22] != (byte)'=' || data[ivStart + 23] != (byte)'=') { i = q; continue; }

                string keyStr = Encoding.ASCII.GetString(data, keyStart, 32);
                string ivStr = Encoding.ASCII.GetString(data, ivStart, 24);
                byte[] k, v;
                try
                {
                    k = Convert.FromBase64String(keyStr);
                    v = Convert.FromBase64String(ivStr);
                }
                catch { i = q; continue; }
                if (k.Length != 24 || v.Length != 16) { i = q; continue; }
                if (!AllPrintable(k) || !AllPrintable(v)) { i = q; continue; }

                CryptoCandidate c = new CryptoCandidate();
                c.Key = k;
                c.IV = v;
                c.Offset = keyStart;
                c.RawKey = ContainsZeroTerminated(data, k);
                c.RawIV = ContainsZeroTerminated(data, v);
                candidates.Add(c);
                i = q;
            }

            CryptoCandidate chosen = null;
            foreach (CryptoCandidate c in candidates)
            {
                if (c.RawKey && c.RawIV) { chosen = c; break; }
            }
            if (chosen == null)
            {
                var rawCandidates = new List<CryptoCandidate>();
                foreach (CryptoCandidate c in candidates)
                    if (c.RawKey || c.RawIV) rawCandidates.Add(c);
                if (rawCandidates.Count == 1) chosen = rawCandidates[0];
                else if (rawCandidates.Count == 0 && candidates.Count == 1) chosen = candidates[0];
            }
            if (chosen == null)
            {
                Log("crypto scan: " + candidates.Count + " candidate(s), ambiguous or empty in " + file);
                return false;
            }
            key = chosen.Key;
            iv = chosen.IV;
            Log("crypto scan: " + file + " offset=0x" + chosen.Offset.ToString("X") +
                " rawKey=" + chosen.RawKey + " rawIV=" + chosen.RawIV);
            return true;
        }

        static bool IsBase64Byte(byte b)
        {
            return (b >= (byte)'A' && b <= (byte)'Z') ||
                   (b >= (byte)'a' && b <= (byte)'z') ||
                   (b >= (byte)'0' && b <= (byte)'9') ||
                   b == (byte)'+' || b == (byte)'/' || b == (byte)'=';
        }

        static bool AllPrintable(byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
                if (bytes[i] < 0x20 || bytes[i] > 0x7E) return false;
            return true;
        }

        static bool ContainsZeroTerminated(byte[] data, byte[] needle)
        {
            int n = needle.Length;
            for (int i = 0; i + n < data.Length; i++)
            {
                if (data[i] != needle[0]) continue;
                bool ok = true;
                for (int j = 1; j < n; j++)
                {
                    if (data[i + j] != needle[j]) { ok = false; break; }
                }
                if (ok && data[i + n] == 0) return true;
            }
            return false;
        }

        internal static void Log(string msg)
        {
            string line = "[" + DateTime.Now.ToString("HH:mm:ss.fff") + "] " + msg;
            lock (LogLock)
            {
                try { File.AppendAllText(logPath, line + "\r\n", Encoding.UTF8); } catch { }
            }
        }

        static void Alert(string text)
        {
            try { Native.MessageBoxW(IntPtr.Zero, text, "SipaNoLauncher", 0x10); } catch { }
        }
    }
}
