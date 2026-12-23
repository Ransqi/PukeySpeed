using System;
using System.ComponentModel;

namespace PukeySpeed
{
    internal sealed class ImportTarget
    {
        public ulong IatSlot;
        public ulong CurrentValue;
        public string ImportedDll;
    }

    internal static class PeImportResolver
    {
        private const string QueryPerformanceCounterName = "QueryPerformanceCounter";
        private const uint ImportDirectoryIndex = 1;

        public static ImportTarget FindQpcImport(RemoteMemory memory, ulong moduleBase)
        {
            byte[] header = memory.Read(moduleBase, 0x40);
            if (header[0] != (byte)'M' || header[1] != (byte)'Z')
            {
                throw new InvalidOperationException("目标进程主模块不是有效的 PE 文件。");
            }

            uint peOffset = BitConverter.ToUInt32(header, 0x3C);
            if (peOffset < 0x40 || peOffset > 0x100000)
            {
                throw new InvalidOperationException("目标进程的 PE 头偏移不合理。");
            }

            byte[] nt = memory.Read(moduleBase + peOffset, 0x120);
            if (BitConverter.ToUInt32(nt, 0) != 0x00004550)
            {
                throw new InvalidOperationException("目标进程的 PE 签名无效。");
            }

            ushort optionalHeaderSize = BitConverter.ToUInt16(nt, 20);
            ushort magic = BitConverter.ToUInt16(nt, 24);
            if (magic != 0x20B)
            {
                throw new InvalidOperationException("目标进程不是 64 位 PE，本工具只支持 x64 游戏。");
            }
            if (optionalHeaderSize < 120)
            {
                throw new InvalidOperationException("目标进程的 PE 可选头不完整。");
            }

            int dataDirectoryOffset = 24 + 112;
            int importEntryOffset = dataDirectoryOffset + (int)ImportDirectoryIndex * 8;
            uint importRva = BitConverter.ToUInt32(nt, importEntryOffset);
            uint importSize = BitConverter.ToUInt32(nt, importEntryOffset + 4);
            if (importRva == 0)
            {
                throw new InvalidOperationException("目标程序没有导入表。");
            }

            int maxDescriptors = importSize >= 20 ? (int)(importSize / 20) : 4096;
            if (maxDescriptors > 4096)
            {
                maxDescriptors = 4096;
            }

            for (int i = 0; i < maxDescriptors; i++)
            {
                byte[] descriptor = memory.Read(moduleBase + importRva + (ulong)(i * 20), 20);
                uint originalFirstThunk = BitConverter.ToUInt32(descriptor, 0);
                uint nameRva = BitConverter.ToUInt32(descriptor, 12);
                uint firstThunk = BitConverter.ToUInt32(descriptor, 16);
                if (originalFirstThunk == 0 && nameRva == 0 && firstThunk == 0)
                {
                    break;
                }
                if (firstThunk == 0)
                {
                    continue;
                }

                string dllName;
                try
                {
                    dllName = memory.ReadAscii(moduleBase + nameRva, 260);
                }
                catch (Win32Exception)
                {
                    continue;
                }

                // The executable imports this function from KERNEL32; its API-set
                // forwarding can appear as KERNELBASE or another core DLL.
                bool plausibleClockDll = dllName.Length > 0 &&
                    (dllName.IndexOf("kernel", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     dllName.IndexOf("ntdll", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     dllName.IndexOf("api-ms-win-core", StringComparison.OrdinalIgnoreCase) >= 0);
                if (!plausibleClockDll)
                {
                    continue;
                }

                uint thunkRva = originalFirstThunk != 0 ? originalFirstThunk : firstThunk;
                for (int thunkIndex = 0; thunkIndex < 65536; thunkIndex++)
                {
                    ulong thunk = memory.ReadU64(moduleBase + thunkRva + (ulong)(thunkIndex * 8));
                    if (thunk == 0)
                    {
                        break;
                    }
                    if ((thunk & 0x8000000000000000UL) != 0)
                    {
                        continue;
                    }

                    ulong nameAddress = moduleBase + (thunk & 0x7FFFFFFFFFFFFFFFUL);
                    string functionName;
                    try
                    {
                        functionName = memory.ReadAscii(nameAddress + 2, 256);
                    }
                    catch (Win32Exception)
                    {
                        continue;
                    }

                    if (string.Equals(functionName, QueryPerformanceCounterName, StringComparison.Ordinal))
                    {
                        ImportTarget target = new ImportTarget();
                        target.IatSlot = moduleBase + firstThunk + (ulong)(thunkIndex * 8);
                        target.CurrentValue = memory.ReadU64(target.IatSlot);
                        target.ImportedDll = dllName;
                        return target;
                    }
                }
            }

            throw new MissingMethodException("游戏主模块没有导入 QueryPerformanceCounter，无法使用这套计时加速方案。");
        }
    }
}
