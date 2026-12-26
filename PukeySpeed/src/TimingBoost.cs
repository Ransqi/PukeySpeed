using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace PukeySpeed
{
    /// <summary>
    /// Owns the in-game QueryPerformanceCounter hook. The injected stub is
    /// deliberately left in place, passive at 1x, until the game exits; that is
    /// what keeps the game clock monotonic when this controller is closed.
    /// </summary>
    /// <summary>
    /// Thrown when the game process exists but OpenProcess refuses to grant the
    /// memory access the hook needs. Carries the Win32 error and a probe result so
    /// the UI can tell an elevation problem from a security-tool block.
    /// </summary>
    internal sealed class GameAccessDeniedException : InvalidOperationException
    {
        public int NativeErrorCode { get; private set; }
        public AccessProbeResult Probe { get; private set; }

        public GameAccessDeniedException(int errorCode, AccessProbeResult probe, string message)
            : base(message)
        {
            NativeErrorCode = errorCode;
            Probe = probe;
        }
    }

    internal sealed class TimingBoost : IDisposable
    {
        public const string GameExeName = "PUKEY_GODDESS_SHOT_TRICK-Win64-Shipping.exe";
        public const double MinFactor = 1.0;
        public const double MaxFactor = 4.0;

        private sealed class ModuleRange
        {
            public ulong Start;
            public ulong End;
            public string Name;
        }

        private readonly object _sync = new object();
        private RemoteMemory _memory;
        private int _pid;
        private ulong _mainBase;
        private ulong _imageSize;
        private ulong _iatSlot;
        private ulong _originalQpc;
        private ulong _codePage;
        private ulong _dataPage;
        private ulong _stubEntry;
        private List<ModuleRange> _clockModules;
        private int _hookVersion;
        private double _appliedFactor;
        private bool _adopted;
        private bool _disposed;

        public int Pid
        {
            get { return _pid; }
        }

        public bool IsAttached
        {
            get
            {
                lock (_sync)
                {
                    return _memory != null;
                }
            }
        }

        public bool WasAdopted
        {
            get
            {
                lock (_sync)
                {
                    return _adopted;
                }
            }
        }

        public double AppliedFactor
        {
            get
            {
                lock (_sync)
                {
                    return _appliedFactor;
                }
            }
        }

        public void Attach(int pid)
        {
            lock (_sync)
            {
                if (_disposed)
                {
                    throw new ObjectDisposedException("TimingBoost");
                }
                if (_memory != null)
                {
                    throw new InvalidOperationException("已经连接到游戏进程。");
                }
                if (pid <= 0)
                {
                    throw new ArgumentException("无效的进程 ID。");
                }

                // SeDebugPrivilege overrides the target's DACL. It only exists on
                // an elevated token, and is harmless to request otherwise.
                NativeMethods.EnableDebugPrivilege();

                IntPtr handle = NativeMethods.OpenProcess(NativeMethods.PROCESS_ACCESS, false, pid);
                if (handle == IntPtr.Zero)
                {
                    int error = Marshal.GetLastWin32Error();
                    if (error == 5)
                    {
                        AccessProbeResult probe = NativeMethods.ProbeProcessAccess(pid);
                        int selfRid = NativeMethods.GetCurrentIntegrityRid();
                        int targetRid = NativeMethods.GetProcessIntegrityRid(pid);
                        string detail;
                        switch (probe)
                        {
                            case AccessProbeResult.NotFoundOrBlocked:
                                detail = "连查询进程基本信息的权限都被拒绝，通常是安全软件（360、火绒、电脑管家等）的进程保护或游戏保护在拦截。请把 PukeySpeed.exe 加入该软件的信任/白名单后重试。";
                                break;
                            case AccessProbeResult.QueryDenied:
                                detail =
                                    "可以打开进程但不能查询信息。\n\n" +
                                    "本工具的完整性级别：" + IntegrityName(selfRid) + "\n" +
                                    "游戏的完整性级别：" + IntegrityName(targetRid) + "\n\n" +
                                    (selfRid < targetRid
                                        ? "Windows 不允许低完整性进程访问高完整性进程。这通常是因为本工具是从另一个程序内部启动的（例如从聊天软件、IDE 或文件管理器的链接点击），继承了它的较低权限。\n\n" +
                                          "请在资源管理器里直接双击 PukeySpeed.exe 启动，不要从其他软件内部打开。"
                                        : "权限级别相同却仍被拒绝，通常是安全软件的进程保护在拦截。请把 PukeySpeed.exe 加入该软件的信任/白名单后重试。");
                                break;
                            case AccessProbeResult.ReadDenied:
                                detail =
                                    "可以查询进程但不能读取内存。\n\n" +
                                    "本工具的完整性级别：" + IntegrityName(selfRid) + "\n" +
                                    "游戏的完整性级别：" + IntegrityName(targetRid) + "\n\n" +
                                    (selfRid < targetRid
                                        ? "请关闭本工具，在资源管理器里直接双击 PukeySpeed.exe 重新启动（不要从其他软件内部打开）。"
                                        : "权限级别相同却仍被拒绝，通常是安全软件的进程保护在拦截。请把 PukeySpeed.exe 加入该软件的信任/白名单后重试。");
                                break;
                            default:
                                detail =
                                    "可以查询进程，但读取/写入内存的权限被拒绝。\n\n" +
                                    "本工具的完整性级别：" + IntegrityName(selfRid) + "\n" +
                                    "游戏的完整性级别：" + IntegrityName(targetRid) + "\n\n" +
                                    (selfRid < targetRid
                                        ? "Windows 不允许低完整性进程修改高完整性进程。这通常是因为本工具是从另一个程序内部启动的（例如从聊天软件、IDE 或文件管理器的链接点击），继承了它的较低权限。\n\n" +
                                          "请在资源管理器里直接双击 PukeySpeed.exe 启动，不要从其他软件内部打开。"
                                        : "权限级别相同却仍被拒绝，通常是安全软件的进程保护在拦截。请把 PukeySpeed.exe 加入该软件的信任/白名单后重试。");
                                break;
                        }
                        throw new GameAccessDeniedException(error, probe, detail);
                    }
                    throw new GameAccessDeniedException(
                        error,
                        AccessProbeResult.NotFoundOrBlocked,
                        "无法打开游戏进程（错误 " + error + "）。");
                }

                RemoteMemory memory = new RemoteMemory(handle, true);
                ulong codeMem = 0;
                ulong dataMem = 0;
                bool iatPatched = false;
                try
                {
                    bool wow64;
                    if (!NativeMethods.IsWow64Process(handle, out wow64))
                    {
                        throw new Win32Exception(Marshal.GetLastWin32Error(), "无法检查游戏进程的位数。");
                    }
                    if (wow64)
                    {
                        throw new InvalidOperationException("目标是 32 位进程，本工具只支持 64 位游戏。");
                    }

                    ulong mainBase;
                    ulong imageSize;
                    List<ModuleRange> clockModules = GetModules(handle, out mainBase, out imageSize);

                    ImportTarget import = PeImportResolver.FindQpcImport(memory, mainBase);
                    if (import.CurrentValue == 0)
                    {
                        throw new InvalidOperationException("游戏尚未解析 QueryPerformanceCounter 的导入地址，请稍后重试。");
                    }

                    bool existingChained = !IsClockAddress(import.CurrentValue, clockModules);
                    ulong originalQpc;
                    ulong codePage;
                    ulong dataPage;
                    ulong stubEntry;
                    int hookVersion;
                    bool adopted = false;

                    if (existingChained)
                    {
                        if (!TryAdopt(memory, import, clockModules, out originalQpc, out codePage, out dataPage, out stubEntry, out hookVersion))
                        {
                            throw new InvalidOperationException(
                                "游戏的计时函数已经被其他程序接管，本工具不会覆盖它。请重启游戏后再试。");
                        }
                        adopted = true;
                    }
                    else
                    {
                        InstallNewHook(memory, import, clockModules, out originalQpc, out codePage, out dataPage, out stubEntry);
                        hookVersion = (int)HookLayout.Version;
                        iatPatched = true;
                        codeMem = codePage;
                        dataMem = dataPage;
                    }

                    _memory = memory;
                    _pid = pid;
                    _mainBase = mainBase;
                    _imageSize = imageSize;
                    _iatSlot = import.IatSlot;
                    _originalQpc = originalQpc;
                    _codePage = codePage;
                    _dataPage = dataPage;
                    _stubEntry = stubEntry;
                    _clockModules = clockModules;
                    _hookVersion = hookVersion;
                    _adopted = adopted;
                    _appliedFactor = 1.0;

                    // Adopted hooks may still be accelerating. Stop immediately
                    // without moving the clock backwards.
                    ApplyFactorLocked(1.0, true);
                }
                catch
                {
                    if (iatPatched)
                    {
                        // The stub has only been reachable for an instant. Let
                        // any in-flight call finish before releasing its pages.
                        try
                        {
                            RestoreIat(memory, 0, 0);
                        }
                        catch
                        {
                        }
                        Thread.Sleep(100);
                    }
                    if (codeMem != 0)
                    {
                        NativeMethods.VirtualFreeEx(handle, new IntPtr(unchecked((long)codeMem)), UIntPtr.Zero, NativeMethods.MEM_RELEASE);
                    }
                    if (dataMem != 0)
                    {
                        NativeMethods.VirtualFreeEx(handle, new IntPtr(unchecked((long)dataMem)), UIntPtr.Zero, NativeMethods.MEM_RELEASE);
                    }
                    _memory = null;
                    _pid = 0;
                    _mainBase = 0;
                    _imageSize = 0;
                    _iatSlot = 0;
                    _originalQpc = 0;
                    _codePage = 0;
                    _dataPage = 0;
                    _stubEntry = 0;
                    _clockModules = null;
                    _hookVersion = 0;
                    _adopted = false;
                    _appliedFactor = 0.0;
                    memory.Dispose();
                    throw;
                }
            }
        }

        public void SetFactor(double factor)
        {
            lock (_sync)
            {
                EnsureUsable();
                ValidateFactor(factor);
                ApplyFactorLocked(factor, true);
            }
        }

        public void UpdateHeartbeat()
        {
            lock (_sync)
            {
                EnsureUsable();
                long now = ReadQpc();
                _memory.WriteI64(_dataPage + HookLayout.DataOffHeartbeat, now);
            }
        }

        public bool IsTargetAlive()
        {
            lock (_sync)
            {
                if (_memory == null)
                {
                    return false;
                }
                return ProcessFinder.IsProcessAlive(_memory.Handle);
            }
        }

        private void EnsureUsable()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException("TimingBoost");
            }
            if (_memory == null)
            {
                throw new InvalidOperationException("尚未连接到游戏进程。");
            }
        }

        private void ValidateFactor(double factor)
        {
            if (double.IsNaN(factor) || double.IsInfinity(factor) || factor < MinFactor || factor > MaxFactor)
            {
                throw new ArgumentOutOfRangeException("factor", "倍率必须在 1.0 到 4.0 之间。");
            }
        }

        private void InstallNewHook(
            RemoteMemory memory,
            ImportTarget import,
            List<ModuleRange> clockModules,
            out ulong originalQpc,
            out ulong codePage,
            out ulong dataPage,
            out ulong stubEntry)
        {
            IntPtr handle = memory.Handle;
            ulong codeAddress = 0;
            ulong dataAddress = 0;
            bool patched = false;
            byte[] originalBytes = BitConverter.GetBytes(import.CurrentValue);

            try
            {
                // The v3 stub publishes its clock pair with lock cmpxchg16b.
                if (!NativeMethods.IsProcessorFeaturePresent(NativeMethods.PF_COMPARE64EXCHANGE128))
                {
                    throw new InvalidOperationException("本机 CPU 不支持 128 位原子比较交换（CMPXCHG16B），无法安装加速钩子。");
                }

                IntPtr allocData = NativeMethods.VirtualAllocEx(
                    handle, IntPtr.Zero, new UIntPtr((uint)HookLayout.DataPageSize),
                    NativeMethods.MEM_COMMIT | NativeMethods.MEM_RESERVE, NativeMethods.PAGE_READWRITE);
                if (allocData == IntPtr.Zero)
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "无法在游戏进程中分配控制数据页。");
                }
                dataAddress = (ulong)allocData.ToInt64();

                IntPtr allocCode = NativeMethods.VirtualAllocEx(
                    handle, IntPtr.Zero, new UIntPtr((uint)HookLayout.CodePageSize),
                    NativeMethods.MEM_COMMIT | NativeMethods.MEM_RESERVE, NativeMethods.PAGE_READWRITE);
                if (allocCode == IntPtr.Zero)
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "无法在游戏进程中分配代码页。");
                }
                codeAddress = (ulong)allocCode.ToInt64();

                ulong entry = codeAddress + (ulong)HookLayout.StubOffset;
                long frequency = ReadFrequency();
                long now = ReadQpc();
                long staleThreshold = (long)Math.Round(frequency * HookLayout.StaleSeconds);
                byte[] codePageBytes = HookLayout.BuildCodePage(import.CurrentValue, dataAddress, entry);
                byte[] dataPageBytes = HookLayout.BuildInitialDataPage(now, staleThreshold);

                memory.Write(codeAddress, codePageBytes);
                memory.Write(dataAddress, dataPageBytes);

                uint oldCodeProtect;
                if (!NativeMethods.VirtualProtectEx(
                    handle, new IntPtr(unchecked((long)codeAddress)), new UIntPtr((uint)HookLayout.CodePageSize),
                    NativeMethods.PAGE_EXECUTE_READ, out oldCodeProtect))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "无法把钩子代码页设为可执行。");
                }

                byte[] readHeader = memory.Read(codeAddress, 64);
                if (HookLayout.GetU64(readHeader, 0) != HookLayout.CodeMagic ||
                    HookLayout.GetU64(readHeader, HookLayout.HeaderOffOriginalQpc) != import.CurrentValue ||
                    HookLayout.GetU64(readHeader, HookLayout.HeaderOffDataPage) != dataAddress ||
                    HookLayout.GetU64(readHeader, HookLayout.HeaderOffStubEntry) != entry)
                {
                    throw new InvalidOperationException("钩子代码页回读校验失败。");
                }

                byte[] expectedCode = new byte[StubBytes.Code.Length];
                Buffer.BlockCopy(codePageBytes, HookLayout.StubOffset, expectedCode, 0, expectedCode.Length);
                if (!BytesEqual(memory.Read(codeAddress + (ulong)HookLayout.StubOffset, expectedCode.Length), expectedCode))
                {
                    throw new InvalidOperationException("计时桩机器码回读校验失败。");
                }

                // The IAT write is the actual activation point. All pages and
                // code are fully prepared before this line.
                memory.WriteWithProtect(import.IatSlot, BitConverter.GetBytes(entry));
                patched = true;

                if (memory.ReadU64(import.IatSlot) != entry)
                {
                    throw new InvalidOperationException("无法写入游戏的 QueryPerformanceCounter 导入表。");
                }

                originalQpc = import.CurrentValue;
                codePage = codeAddress;
                dataPage = dataAddress;
                stubEntry = entry;
            }
            catch
            {
                if (patched)
                {
                    try
                    {
                        memory.WriteWithProtect(import.IatSlot, originalBytes);
                    }
                    catch
                    {
                    }
                    Thread.Sleep(100);
                }
                if (codeAddress != 0)
                {
                    NativeMethods.VirtualFreeEx(handle, new IntPtr(unchecked((long)codeAddress)), UIntPtr.Zero, NativeMethods.MEM_RELEASE);
                }
                if (dataAddress != 0)
                {
                    NativeMethods.VirtualFreeEx(handle, new IntPtr(unchecked((long)dataAddress)), UIntPtr.Zero, NativeMethods.MEM_RELEASE);
                }
                throw;
            }
        }

        private bool TryAdopt(
            RemoteMemory memory,
            ImportTarget import,
            List<ModuleRange> clockModules,
            out ulong originalQpc,
            out ulong codePage,
            out ulong dataPage,
            out ulong stubEntry,
            out int hookVersion)
        {
            originalQpc = 0;
            codePage = 0;
            dataPage = 0;
            stubEntry = 0;
            hookVersion = 0;

            try
            {
                ulong candidate = import.CurrentValue;
                if ((candidate & 0xFFFUL) != (ulong)HookLayout.StubOffset || candidate < (ulong)HookLayout.StubOffset)
                {
                    return false;
                }
                ulong page = candidate - (ulong)HookLayout.StubOffset;
                byte[] header = memory.Read(page, HookLayout.HeaderSize);
                uint version = HookLayout.GetU32(header, HookLayout.HeaderOffVersion);
                if (HookLayout.GetU64(header, 0) != HookLayout.CodeMagic ||
                    (version != HookLayout.Version && version != HookLayout.LegacyVersion) ||
                    HookLayout.GetU32(header, HookLayout.HeaderOffHeaderSize) != (uint)HookLayout.HeaderSize ||
                    HookLayout.GetU64(header, HookLayout.HeaderOffStubEntry) != candidate)
                {
                    return false;
                }

                ulong storedOriginal = HookLayout.GetU64(header, HookLayout.HeaderOffOriginalQpc);
                ulong storedData = HookLayout.GetU64(header, HookLayout.HeaderOffDataPage);
                if (!IsClockAddress(storedOriginal, clockModules) || storedData < 0x10000 || (storedData & 0xFFFUL) != 0)
                {
                    return false;
                }

                if (version == HookLayout.Version)
                {
                    // The entry point must hold this build's CAS stub. The two
                    // movabs placeholders are patched per install, so they are
                    // excluded from the comparison.
                    byte[] probe = memory.Read(candidate, StubBytes.Code.Length);
                    if (!StubCodeMatches(probe))
                    {
                        return false;
                    }
                }
                else
                {
                    // Legacy v2 spin-lock stub prefix (placeholders skipped).
                    byte[] probe = memory.Read(candidate, 21);
                    if (probe.Length < 21 ||
                        probe[0] != 0x51 || probe[1] != 0x48 || probe[2] != 0x83 || probe[3] != 0xEC ||
                        probe[4] != 0x20 || probe[5] != 0x48 || probe[6] != 0xB8 ||
                        probe[15] != 0xFF || probe[16] != 0xD0 || probe[17] != 0x85 || probe[18] != 0xC0 ||
                        probe[19] != 0x75 || probe[20] != 0x05)
                    {
                        return false;
                    }
                }

                byte[] data = memory.Read(storedData, HookLayout.DataSize);
                HookLayout.ParseControl(data);

                originalQpc = storedOriginal;
                codePage = page;
                dataPage = storedData;
                stubEntry = candidate;
                hookVersion = (int)version;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Compares machine code at the hook entry with this build's stub,
        /// skipping the two patched movabs placeholders.
        /// </summary>
        private static bool StubCodeMatches(byte[] probe)
        {
            if (probe == null || probe.Length < StubBytes.Code.Length)
            {
                return false;
            }
            for (int i = 0; i < StubBytes.Code.Length; i++)
            {
                bool inPlaceholder =
                    (i >= StubBytes.OriginalQpcOffset && i < StubBytes.OriginalQpcOffset + 8) ||
                    (i >= StubBytes.DataPointerOffset && i < StubBytes.DataPointerOffset + 8);
                if (inPlaceholder)
                {
                    continue;
                }
                if (probe[i] != StubBytes.Code[i])
                {
                    return false;
                }
            }
            return true;
        }

        private void ApplyFactorLocked(double factor, bool updateHeartbeat)
        {
            ControlState state = ReadControlState();
            long now = ReadQpc();

            // Compare against the STORED factor, not the watchdog-mirrored
            // effective factor: after a stale period the stub applies 1.0 even
            // though the stored factor is still high. Refreshing only the
            // heartbeat then would suddenly restore the old factor.
            if (Math.Abs(state.Factor - factor) < 1e-9)
            {
                if (updateHeartbeat)
                {
                    _memory.WriteI64(_dataPage + HookLayout.DataOffHeartbeat, now);
                }
                _appliedFactor = factor;
                return;
            }

            // The stub integrates elapsed real time into a virtual clock.
            // Changing the factor therefore needs no offset correction.
            uint newIndex = 0;
            if (_hookVersion == (int)HookLayout.LegacyVersion)
            {
                // v2 stubs read the factor through a slot pair plus an index
                // flip; write the inactive slot, then flip the index.
                newIndex = state.ActiveFactorIndex == 0 ? 1U : 0U;
                int factorOffset = newIndex == 0 ? HookLayout.DataOffFactor0 : HookLayout.DataOffFactor1;
                _memory.Write(_dataPage + (ulong)factorOffset, BitConverter.GetBytes(factor));
                _memory.WriteU32(_dataPage + HookLayout.DataOffActiveFactorIndex, newIndex);
            }
            else
            {
                // v3: one aligned 8-byte store of the factor. The stub's CAS
                // pair keeps integrating across the change, so there is no
                // time jump and no lock for the game to contend on.
                _memory.Write(_dataPage + HookLayout.DataOffFactor, BitConverter.GetBytes(factor));
            }
            if (updateHeartbeat)
            {
                _memory.WriteI64(_dataPage + HookLayout.DataOffHeartbeat, now);
            }

            ControlState verify = ReadControlState();
            if (_hookVersion == (int)HookLayout.LegacyVersion && verify.ActiveFactorIndex != newIndex)
            {
                throw new InvalidOperationException("写入倍率后回读校验失败。");
            }
            if (Math.Abs(verify.Factor - factor) > 1e-9)
            {
                throw new InvalidOperationException("写入倍率后回读校验失败。");
            }
            _appliedFactor = factor;
        }

        private ControlState ReadControlState()
        {
            byte[] data = _memory.Read(_dataPage, HookLayout.DataSize);
            return HookLayout.ParseControl(data, ReadQpc());
        }

        private void RestoreIat(RemoteMemory memory, ulong slot, ulong originalQpc)
        {
            ulong iat = slot != 0 ? slot : _iatSlot;
            ulong original = originalQpc != 0 ? originalQpc : _originalQpc;
            if (iat != 0 && original != 0)
            {
                memory.WriteWithProtect(iat, BitConverter.GetBytes(original));
            }
        }

        /// <summary>
        /// Enumerates modules through the already-opened process handle. The
        /// System.Diagnostics.Process class is deliberately avoided here: it
        /// relies on process enumeration, which anti-cheat drivers may filter
        /// even when direct access to the process is allowed.
        /// </summary>
        private static List<ModuleRange> GetModules(IntPtr process, out ulong mainBase, out ulong imageSize)
        {
            List<ModuleRange> ranges = new List<ModuleRange>();
            mainBase = 0;
            imageSize = 0;

            IntPtr[] modules = new IntPtr[1024];
            int needed;
            if (!NativeMethods.EnumProcessModulesEx(process, modules, modules.Length * IntPtr.Size, out needed, NativeMethods.LIST_MODULES_ALL))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "无法枚举游戏进程的模块列表。");
            }
            if (needed >= modules.Length * IntPtr.Size)
            {
                modules = new IntPtr[needed / IntPtr.Size * 2 + 64];
                if (!NativeMethods.EnumProcessModulesEx(process, modules, modules.Length * IntPtr.Size, out needed, NativeMethods.LIST_MODULES_ALL))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "无法枚举游戏进程的模块列表。");
                }
            }

            int count = needed / IntPtr.Size;
            if (count == 0)
            {
                throw new InvalidOperationException("游戏进程的模块列表为空。");
            }

            StringBuilder nameBuffer = new StringBuilder(260);
            for (int i = 0; i < count; i++)
            {
                NativeMethods.MODULEINFO info;
                if (!NativeMethods.GetModuleInformation(process, modules[i], out info, Marshal.SizeOf(typeof(NativeMethods.MODULEINFO))))
                {
                    continue;
                }
                if (i == 0)
                {
                    mainBase = (ulong)info.BaseOfDll.ToInt64();
                    imageSize = info.SizeOfImage;
                }

                nameBuffer.Length = 0;
                int copied = NativeMethods.GetModuleBaseNameW(process, modules[i], nameBuffer, nameBuffer.Capacity);
                if (copied <= 0)
                {
                    continue;
                }
                string name = nameBuffer.ToString();
                if (!IsClockModuleName(name))
                {
                    continue;
                }
                ModuleRange range = new ModuleRange();
                range.Start = (ulong)info.BaseOfDll.ToInt64();
                range.End = range.Start + info.SizeOfImage;
                range.Name = name;
                ranges.Add(range);
            }

            if (mainBase == 0 || imageSize == 0)
            {
                throw new InvalidOperationException("无法确定游戏主模块的基址。");
            }
            if (ranges.Count == 0)
            {
                throw new InvalidOperationException("没有找到系统计时模块，无法安全地接入游戏时钟。");
            }
            return ranges;
        }

        private static bool IsClockModuleName(string name)
        {
            return string.Equals(name, "kernel32.dll", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(name, "kernelbase.dll", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(name, "ntdll.dll", StringComparison.OrdinalIgnoreCase);
        }

        private static string IntegrityName(int rid)
        {
            if (rid <= 0)
            {
                return "未知";
            }
            // RID values: 0x0000 Untrusted, 0x1000 Low, 0x2000 Medium,
            // 0x3000 High, 0x4000 System.
            if (rid < 0x1000)
            {
                return "Untrusted (0x" + rid.ToString("X") + ")";
            }
            switch (rid)
            {
                case 0x1000:
                    return "Low (0x" + rid.ToString("X") + ")";
                case 0x2000:
                    return "Medium 普通 (0x" + rid.ToString("X") + ")";
                case 0x3000:
                    return "High 管理员 (0x" + rid.ToString("X") + ")";
                case 0x4000:
                    return "System (0x" + rid.ToString("X") + ")";
                default:
                    return "0x" + rid.ToString("X");
            }
        }

        private static bool BytesEqual(byte[] left, byte[] right)
        {
            if (left == null || right == null || left.Length != right.Length)
            {
                return false;
            }
            for (int i = 0; i < left.Length; i++)
            {
                if (left[i] != right[i])
                {
                    return false;
                }
            }
            return true;
        }

        private static bool IsClockAddress(ulong address, List<ModuleRange> ranges)
        {
            foreach (ModuleRange range in ranges)
            {
                if (address >= range.Start && address < range.End)
                {
                    return true;
                }
            }
            return false;
        }

        private static long ReadFrequency()
        {
            long frequency;
            if (!NativeMethods.QueryPerformanceFrequency(out frequency) || frequency <= 0)
            {
                throw new InvalidOperationException("无法读取系统高精度计时器频率。");
            }
            return frequency;
        }

        private static long ReadQpc()
        {
            long value;
            if (!NativeMethods.QueryPerformanceCounter(out value))
            {
                throw new InvalidOperationException("QueryPerformanceCounter 调用失败。");
            }
            return value;
        }

        public void Dispose()
        {
            lock (_sync)
            {
                if (_disposed)
                {
                    return;
                }
                _disposed = true;
                if (_memory != null)
                {
                    try
                    {
                        if (ProcessFinder.IsProcessAlive(_memory.Handle))
                        {
                            // Restore 1x immediately. The stub stays passive in
                            // the game process and keeps the clock monotonic.
                            ApplyFactorLocked(1.0, true);
                        }
                    }
                    catch
                    {
                    }
                    try
                    {
                        _memory.Dispose();
                    }
                    catch
                    {
                    }
                    _memory = null;
                }
            }
        }
    }
}
