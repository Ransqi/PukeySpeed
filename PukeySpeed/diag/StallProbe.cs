using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using PukeySpeed;

// READ-ONLY stall diagnostician for the live game, second revision.
//
// Samples the stub's control block ~every 4 ms and, around every QPC-call gap,
// records the context needed to tell the candidate causes apart:
//   - watchdog fallback   : heartbeat age near StaleSeconds, window rate ~1x
//   - spinlock convoy     : lock flag held across consecutive samples
//   - game-side waits     : gap-window CPU% low (voice/video/IO/present waits)
//   - page-fault storm    : kernel time + page fault count spike in the gap
//   - external suspension : kernel+user+faults all flat while window visible
//   - minimized throttling: game window iconic during the gap
//
// Writes a per-sample CSV next to the log for offline analysis. Never writes
// to the game process.
static class StallProbe
{
    [DllImport("kernel32.dll")] static extern bool QueryPerformanceCounter(out long v);
    [DllImport("kernel32.dll")] static extern bool QueryPerformanceFrequency(out long f);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetProcessTimes(IntPtr h, out long create, out long exit, out long kernel, out long user);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr OpenThread(uint access, bool inherit, uint tid);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetThreadTimes(IntPtr h, out long create, out long exit, out long kernel, out long user);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] static extern int GetThreadPriority(IntPtr h);
    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);
    [DllImport("kernel32.dll")]
    static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll")]
    static extern bool Thread32First(IntPtr snap, ref THREADENTRY32 entry);
    [DllImport("kernel32.dll")]
    static extern bool Thread32Next(IntPtr snap, ref THREADENTRY32 entry);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool K32GetProcessMemoryInfo(IntPtr h, ref PROCESS_MEMORY_COUNTERS info, uint size);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr GetTopWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetWindowTextW(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentThread();
    [DllImport("kernel32.dll")] static extern bool SetThreadPriority(IntPtr h, int priority);

    [StructLayout(LayoutKind.Sequential)]
    struct THREADENTRY32
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ThreadID;
        public uint th32OwnerProcessID;
        public int tpBasePri;
        public int tpDeltaPri;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PROCESS_MEMORY_COUNTERS
    {
        public uint cb;
        public uint PageFaultCount;
        public UIntPtr PeakWorkingSetSize;
        public UIntPtr WorkingSetSize;
        public UIntPtr QuotaPeakPagedPoolUsage;
        public UIntPtr QuotaPagedPoolUsage;
        public UIntPtr QuotaPeakNonPagedPoolUsage;
        public UIntPtr QuotaNonPagedPoolUsage;
        public UIntPtr PagefileUsage;
        public UIntPtr PeakPagefileUsage;
    }

    const uint Th32csSnapThread = 0x4;
    const uint ThreadQueryInformation = 0x0040;
    const uint GwChild = 5;

    sealed class ThreadInfo
    {
        public uint Tid;
        public IntPtr Handle;
        public int Priority;
        public double BusySeconds;   // total CPU seconds seen so far
        public double LastSampleSeconds;
        public double BusyPercent;   // % of one core over the last window
        public double WindowPercent; // max BusyPercent since last event/report
    }

    static void Main(string[] args)
    {
        int seconds = args.Length > 0 ? int.Parse(args[0]) : 180;
        double stallMs = args.Length > 1 ? double.Parse(args[1]) : 150.0;
        string logPath = args.Length > 2 ? args[2] : "stall-probe.log";
        string csvPath = Path.ChangeExtension(logPath, ".csv");

        timeBeginPeriod(1);
        // Survive the game's all-core bursts: the game has threads at +1/+2 and
        // starved our normal-priority sampling loop for whole seconds, which
        // made earlier gap measurements read as artifacts.
        SetThreadPriority(GetCurrentThread(), 2 /* THREAD_PRIORITY_HIGHEST */);
        long freq;
        QueryPerformanceFrequency(out freq);
        var log = new StringBuilder();
        Action<string> say = delegate(string s)
        {
            Console.WriteLine(s);
            log.AppendLine(s);
        };

        say("=== PukeySpeed stall probe v2 (read-only) " + DateTime.Now + " ===");
        say("duration=" + seconds + "s  stallThreshold=" + stallMs + "ms  freq=" + freq +
            "  cores=" + Environment.ProcessorCount);

        List<GameProcessInfo> targets = ProcessFinder.FindTargets(TimingBoost.GameExeName);
        if (targets.Count == 0)
        {
            targets = ProcessFinder.FindTargetsByPidScan(TimingBoost.GameExeName);
        }
        if (targets.Count == 0)
        {
            say("NO GAME");
            File.WriteAllText(logPath, log.ToString());
            timeEndPeriod(1);
            return;
        }
        int pid = targets[0].Pid;
        say("pid=" + pid);

        IntPtr h = NativeMethods.OpenProcess(NativeMethods.PROCESS_ACCESS, false, pid);
        if (h == IntPtr.Zero)
        {
            say("OpenProcess DENIED err=" + Marshal.GetLastWin32Error());
            File.WriteAllText(logPath, log.ToString());
            timeEndPeriod(1);
            return;
        }

            ulong dp;
            bool hasLockField;
            using (RemoteMemory mem = new RemoteMemory(h, false))
            {
                IntPtr[] modules = new IntPtr[1024];
                int needed;
                NativeMethods.EnumProcessModulesEx(h, modules, modules.Length * IntPtr.Size, out needed, NativeMethods.LIST_MODULES_ALL);
                NativeMethods.MODULEINFO i0;
                NativeMethods.GetModuleInformation(h, modules[0], out i0, Marshal.SizeOf(typeof(NativeMethods.MODULEINFO)));
                ImportTarget imp = PeImportResolver.FindQpcImport(mem, (ulong)i0.BaseOfDll.ToInt64());
                byte[] hdr = mem.Read(imp.CurrentValue - (ulong)HookLayout.StubOffset, HookLayout.HeaderSize);
                if (HookLayout.GetU64(hdr, 0) != HookLayout.CodeMagic)
                {
                    say("no stub installed; nothing to monitor");
                    File.WriteAllText(logPath, log.ToString());
                    timeEndPeriod(1);
                    return;
                }
                dp = HookLayout.GetU64(hdr, HookLayout.HeaderOffDataPage);
                // The lock-word signal only exists on v2 stubs. v3 (lock-free)
                // stores the CAS pair at +48, so reading it as a lock would be
                // meaningless.
                hasLockField = HookLayout.GetU32(hdr, HookLayout.HeaderOffVersion) == HookLayout.LegacyVersion;
                say("dataPage=0x" + dp.ToString("X") + "  stubVersion=" + HookLayout.GetU32(hdr, HookLayout.HeaderOffVersion));
            }

        List<ThreadInfo> threads = new List<ThreadInfo>();
        RefreshThreads(pid, threads);
        say("threads=" + threads.Count);

        // Find game windows once; sample their iconic/foreground state later.
        List<IntPtr> gameWindows = new List<IntPtr>();
        EnumGameWindows(pid, gameWindows);
        say("game windows=" + gameWindows.Count);

        StringBuilder csv = new StringBuilder();
        csv.AppendLine("t,gapMs,rate,hbAge,cpuPct,kernPct,userPct,lockStreakMs,faultsDelta,wsMB,iconic,fgPid,fgTitle");

        var events = new List<string>();
        var sw = Stopwatch.StartNew();
        long lastReal = 0;
        long lastVirtualRaw = 0;
        long lastChangeWall = 0;
        bool haveBaseline = false;
        RemoteMemory monMem = new RemoteMemory(h, false);

        long procKernelLast = 0;
        long procUserLast = 0;
        long procWallLast = 0;
        long memWallLast = 0;
        uint faultsLast = 0;
        double lastRate = 0;
        double rateMin = 99, rateMax = 0, hbAgeMax = 0;
        int samples = 0, tornReads = 0, fallbackSamples = 0, lockSeen = 0;
        int lockStreak = 0;
        double maxLockStreakMs = 0;
        double cpuSum = 0;
        int threadCycle = 0;
        int slowCycle = 0;
        int threadRescanCountdown = 125;
        double threadCycleSeconds = 0;
        int lastFgPid = -1;
        string fgTitle = "";
        bool iconic = false;
        double cpuPct = 0, kernPct = 0, userPct = 0;
        double faultsDelta = 0;
        double wsMb = 0;
        double statusWall = 0;
        double callRateAvg = 0;
        long changeCounter = 0;

        while (sw.Elapsed.TotalSeconds < seconds)
        {
            long now;
            QueryPerformanceCounter(out now);
            ControlState s = null;
            try
            {
                byte[] data = monMem.Read(dp, HookLayout.DataSize);
                s = HookLayout.ParseControl(data, now);
            }
            catch
            {
                tornReads++;
            }

            long wall = Stopwatch.GetTimestamp();

            // Whole-process CPU since previous sample.
            long create, exit, k2, u2;
            if (GetProcessTimes(h, out create, out exit, out k2, out u2) && procWallLast != 0)
            {
                double wallSec = (double)(wall - procWallLast) / Stopwatch.Frequency;
                if (wallSec > 0)
                {
                    double kern = (k2 - procKernelLast) * 1e-7;
                    double user = (u2 - procUserLast) * 1e-7;
                    kernPct = kern / wallSec * 100.0;
                    userPct = user / wallSec * 100.0;
                    cpuPct = kernPct + userPct;
                }
            }
            procKernelLast = k2;
            procUserLast = u2;
            procWallLast = wall;

            // Per-thread CPU every 5th sample (~20 ms) with measured interval.
            threadCycle++;
            if (threadCycle >= 5)
            {
                double dt = (double)(wall - memWallLast) / Stopwatch.Frequency;
                if (dt > 0 && threadCycleSeconds > 0)
                {
                    foreach (ThreadInfo t in threads)
                    {
                        long c, e, k, u;
                        if (GetThreadTimes(t.Handle, out c, out e, out k, out u))
                        {
                            double busy = (k + u) * 1e-7;
                            double pct = (busy - t.BusySeconds) / dt * 100.0;
                            t.BusyPercent = (pct >= 0 && pct <= 400) ? pct : 0;
                            if (t.BusyPercent > t.WindowPercent) t.WindowPercent = t.BusyPercent;
                            t.BusySeconds = busy;
                        }
                        else
                        {
                            t.BusyPercent = -1;
                        }
                    }
                }
                threadCycle = 0;
                threadCycleSeconds = 1;
                memWallLast = wall;
                threadRescanCountdown--;
                if (threadRescanCountdown <= 0)
                {
                    threadRescanCountdown = 125; // every ~2 s of thread cycles
                    RefreshThreads(pid, threads);
                }
            }

            // Page faults + window state every 12th sample (~50 ms).
            slowCycle++;
            if (slowCycle >= 12)
            {
                slowCycle = 0;
                PROCESS_MEMORY_COUNTERS mc = new PROCESS_MEMORY_COUNTERS();
                mc.cb = (uint)Marshal.SizeOf(typeof(PROCESS_MEMORY_COUNTERS));
                if (K32GetProcessMemoryInfo(h, ref mc, mc.cb))
                {
                    faultsDelta = faultsLast == 0 ? 0 : mc.PageFaultCount - faultsLast;
                    faultsLast = mc.PageFaultCount;
                    wsMb = mc.WorkingSetSize.ToUInt64() / 1048576.0;
                }
                iconic = AnyGameWindowIconic(gameWindows);
                IntPtr fg = GetForegroundWindow();
                uint fgPid;
                GetWindowThreadProcessId(fg, out fgPid);
                if ((int)fgPid != lastFgPid)
                {
                    lastFgPid = (int)fgPid;
                    fgTitle = GetWindowTitle(fg);
                }
            }

            if (s != null)
            {
                samples++;
                double hbAge = (double)(now - s.Heartbeat) / freq;
                if (hbAge > hbAgeMax) hbAgeMax = hbAge;
                if (s.Factor > 1.05 && hbAge * freq > s.StaleThreshold) fallbackSamples++;
                if (s.Lock != 0)
                {
                    lockSeen++;
                    lockStreak++;
                    double streakMs = lockStreak * 4.0;
                    if (streakMs > maxLockStreakMs) maxLockStreakMs = streakMs;
                    if (streakMs >= 12.0)
                    {
                        string line = string.Format("[{0,8:F1}s] LOCK HELD ~{1:F0}ms  {2}",
                            sw.Elapsed.TotalSeconds, streakMs, DescribeThreads(threads));
                        events.Add(line);
                        say(line);
                    }
                }
                else
                {
                    lockStreak = 0;
                }

                if (haveBaseline && s.LastReal != lastReal)
                {
                    changeCounter++;
                    double gapMs = (double)(wall - lastChangeWall) / Stopwatch.Frequency * 1000.0;
                    double dR = s.LastReal - lastReal;
                    double dV = s.LastVirtual - lastVirtualRaw;
                    if (dR > 0 && dV >= 0)
                    {
                        double rate = dV / dR;
                        if (rate >= 0.05 && rate <= 8.0) lastRate = rate;
                        if (rate >= 0.5 && rate <= 8.0)
                        {
                            if (rate < rateMin) rateMin = rate;
                            if (rate > rateMax) rateMax = rate;
                        }
                    }

                    if (gapMs >= stallMs)
                    {
                        string line = string.Format(
                            "[{0,8:F1}s] GAP {1,7:F0}ms  hbAge={2:F2}s  cpu={3,6:F0}% (k={4:F0}% u={5:F0}%)  faults+={6:F0}  ws={7:F0}MB  iconic={8}  fg={9}({10})  rate={11:F2}  {12}",
                            sw.Elapsed.TotalSeconds, gapMs, hbAge, cpuPct, kernPct, userPct, faultsDelta, wsMb,
                            iconic, lastFgPid, fgTitle, lastRate, DescribeThreads(threads));
                        events.Add(line);
                        say(line);
                        foreach (ThreadInfo t in threads)
                        {
                            if (t.WindowPercent > 20)
                            {
                                string tl = string.Format("    during-gap busy thread tid={0} prio={1} peak={2:F0}%",
                                    t.Tid, t.Priority, t.WindowPercent);
                                events.Add(tl);
                                say(tl);
                            }
                            t.WindowPercent = 0;
                        }
                    }

                    lastChangeWall = wall;
                    lastReal = s.LastReal;
                    lastVirtualRaw = (long)s.LastVirtual;
                    haveBaseline = true;
                }
                else if (!haveBaseline && s.LastReal != 0)
                {
                    lastReal = s.LastReal;
                    lastVirtualRaw = (long)s.LastVirtual;
                    lastChangeWall = wall;
                    haveBaseline = true;
                }

                cpuSum += cpuPct;
                callRateAvg = changeCounter / sw.Elapsed.TotalSeconds;

                if (s.Factor > 1.05 && hbAge > 4.0)
                {
                    string line = string.Format("[{0,8:F1}s] HEARTBEAT OLD hbAge={1:F2}s factor={2:F1}",
                        sw.Elapsed.TotalSeconds, hbAge, s.Factor);
                    events.Add(line);
                    say(line);
                }
            }

            csv.AppendLine(string.Format(
                "{0:F3},{1:F1},{2:F3},{3:F2},{4:F0},{5:F0},{6:F0},{7:F0},{8:F0},{9:F1},{10},{11},\"{12}\"",
                sw.Elapsed.TotalSeconds, haveBaseline ? (double)(wall - lastChangeWall) / Stopwatch.Frequency * 1000.0 : 0,
                lastRate, s != null ? (double)(now - s.Heartbeat) / freq : -1,
                cpuPct, kernPct, userPct, lockStreak * 4.0, faultsDelta, wsMb, iconic ? 1 : 0, lastFgPid, fgTitle));

            statusWall += 1;
            if (statusWall >= 250)
            {
                statusWall = 0;
                File.AppendAllText(csvPath, csv.ToString());
                csv.Length = 0;
                say(string.Format("  t={0,6:F1}s rate={1:F2} cpu={2,5:F0}% hbAge={3:F2}s lock={4:F1}ms threads busy>50%={5}",
                    sw.Elapsed.TotalSeconds, lastRate, cpuPct,
                    s != null ? (double)(now - s.Heartbeat) / freq : -1, maxLockStreakMs, CountBusy(threads)));
            }

            long sleepUntil = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 250;
            while (Stopwatch.GetTimestamp() < sleepUntil)
            {
                Thread.Sleep(1);
            }
        }

        File.AppendAllText(csvPath, csv.ToString());
        say("=== summary ===");
        say("samples=" + samples + " tornReads=" + tornReads + " callRate=" + callRateAvg.ToString("F1") + "/s");
        say("rate min=" + rateMin.ToString("F2") + " max=" + rateMax.ToString("F2") + "  max heartbeat age=" + hbAgeMax.ToString("F2") + "s");
        say("watchdog-fallback samples=" + fallbackSamples);
        say("lock seen in " + (samples > 0 ? (100.0 * lockSeen / samples).ToString("F2") : "0") + "% of samples" +
            "  maxLockStreak=" + maxLockStreakMs.ToString("F0") + "ms");
        say("avg whole-process CPU=" + (samples > 0 ? (cpuSum / samples).ToString("F0") : "0") + "% of one core");
        say("gaps>=" + stallMs + "ms: " + events.FindAll(delegate(string e) { return e.Contains("GAP"); }).Count);
        foreach (string e in events) say("  " + e);
        File.AppendAllText(csvPath, csv.ToString());
        File.WriteAllText(logPath, log.ToString());
        say("log: " + Path.GetFullPath(logPath));
        say("csv: " + Path.GetFullPath(csvPath));
        foreach (ThreadInfo t in threads)
        {
            if (t.Handle != IntPtr.Zero) CloseHandle(t.Handle);
        }
        monMem.Dispose();
        NativeMethods.CloseHandle(h);
        timeEndPeriod(1);
    }

    static void RefreshThreads(int pid, List<ThreadInfo> threads)
    {
        Dictionary<uint, ThreadInfo> existing = new Dictionary<uint, ThreadInfo>();
        foreach (ThreadInfo t in threads)
        {
            if (t.BusyPercent >= 0) existing[t.Tid] = t;
            else if (t.Handle != IntPtr.Zero) CloseHandle(t.Handle);
        }
        threads.Clear();
        IntPtr snap = CreateToolhelp32Snapshot(Th32csSnapThread, 0);
        if (snap == IntPtr.Zero || snap == (IntPtr)(-1))
        {
            foreach (KeyValuePair<uint, ThreadInfo> kv in existing) threads.Add(kv.Value);
            return;
        }
        THREADENTRY32 entry = new THREADENTRY32();
        entry.dwSize = (uint)Marshal.SizeOf(typeof(THREADENTRY32));
        if (Thread32First(snap, ref entry))
        {
            do
            {
                if (entry.th32OwnerProcessID != (uint)pid) continue;
                ThreadInfo t;
                if (!existing.TryGetValue(entry.th32ThreadID, out t))
                {
                    IntPtr th = OpenThread(ThreadQueryInformation, false, entry.th32ThreadID);
                    if (th == IntPtr.Zero) continue;
                    t = new ThreadInfo();
                    t.Tid = entry.th32ThreadID;
                    t.Handle = th;
                    t.Priority = GetThreadPriority(th);
                    long c, e, k, u;
                    if (GetThreadTimes(th, out c, out e, out k, out u))
                    {
                        t.BusySeconds = (k + u) * 1e-7;
                    }
                }
                threads.Add(t);
            }
            while (Thread32Next(snap, ref entry));
        }
        CloseHandle(snap);
    }

    static void EnumGameWindows(int pid, List<IntPtr> windows)
    {
        IntPtr cur = GetTopWindow(IntPtr.Zero);
        while (cur != IntPtr.Zero && windows.Count < 8)
        {
            uint wpid;
            GetWindowThreadProcessId(cur, out wpid);
            if ((int)wpid == pid && IsWindowVisible(cur))
            {
                windows.Add(cur);
            }
            cur = GetWindow(cur, GwChild);
        }
    }

    static bool AnyGameWindowIconic(List<IntPtr> windows)
    {
        foreach (IntPtr w in windows)
        {
            if (IsIconic(w)) return true;
        }
        return windows.Count == 0;
    }

    static string GetWindowTitle(IntPtr hwnd)
    {
        StringBuilder sb = new StringBuilder(256);
        int n = GetWindowTextW(hwnd, sb, 256);
        string t = n > 0 ? sb.ToString(0, n) : "";
        if (t.Length > 40) t = t.Substring(0, 40);
        return t;
    }

    static int CountBusy(List<ThreadInfo> threads)
    {
        int n = 0;
        foreach (ThreadInfo t in threads)
        {
            if (t.BusyPercent > 50) n++;
        }
        return n;
    }

    static string DescribeThreads(List<ThreadInfo> threads)
    {
        int busy = 0, idle = 0, gone = 0;
        foreach (ThreadInfo t in threads)
        {
            if (t.BusyPercent < 0) { gone++; continue; }
            if (t.BusyPercent > 50) busy++;
            else if (t.BusyPercent < 5) idle++;
        }
        return "threads busy>50%=" + busy + " idle<5%=" + idle + " gone=" + gone;
    }
}
