using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace PukeySpeed
{
    internal sealed class RemoteMemory : IDisposable
    {
        private IntPtr _handle;
        private bool _ownsHandle;

        public RemoteMemory(IntPtr handle, bool ownsHandle)
        {
            _handle = handle;
            _ownsHandle = ownsHandle;
        }

        public IntPtr Handle
        {
            get { return _handle; }
        }

        public byte[] Read(ulong address, int size)
        {
            if (size < 0)
            {
                throw new ArgumentOutOfRangeException("size");
            }
            byte[] buffer = new byte[size];
            if (size == 0)
            {
                return buffer;
            }
            UIntPtr read;
            if (!NativeMethods.ReadProcessMemory(_handle, AddressToIntPtr(address), buffer, new UIntPtr((uint)size), out read) || read.ToUInt64() != (ulong)size)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "ReadProcessMemory failed at 0x" + address.ToString("X"));
            }
            return buffer;
        }

        public void Write(ulong address, byte[] data)
        {
            if (data == null)
            {
                throw new ArgumentNullException("data");
            }
            if (data.Length == 0)
            {
                return;
            }
            UIntPtr written;
            if (!NativeMethods.WriteProcessMemory(_handle, AddressToIntPtr(address), data, new UIntPtr((uint)data.Length), out written) || written.ToUInt64() != (ulong)data.Length)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "WriteProcessMemory failed at 0x" + address.ToString("X"));
            }
        }

        public void WriteWithProtect(ulong address, byte[] data)
        {
            if (data == null || data.Length == 0)
            {
                return;
            }
            ulong pageStart = address & ~0xFFFUL;
            ulong pageEnd = (address + (ulong)data.Length + 0xFFFUL) & ~0xFFFUL;
            uint oldProtect;
            if (!NativeMethods.VirtualProtectEx(_handle, AddressToIntPtr(pageStart), new UIntPtr((uint)(pageEnd - pageStart)), NativeMethods.PAGE_READWRITE, out oldProtect))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "VirtualProtectEx (make writable) failed at 0x" + pageStart.ToString("X"));
            }
            try
            {
                Write(address, data);
            }
            finally
            {
                uint ignored;
                if (!NativeMethods.VirtualProtectEx(_handle, AddressToIntPtr(pageStart), new UIntPtr((uint)(pageEnd - pageStart)), oldProtect, out ignored))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "VirtualProtectEx (restore) failed at 0x" + pageStart.ToString("X"));
                }
            }
        }

        public uint ReadU32(ulong address)
        {
            return BitConverter.ToUInt32(Read(address, 4), 0);
        }

        public int ReadI32(ulong address)
        {
            return BitConverter.ToInt32(Read(address, 4), 0);
        }

        public ulong ReadU64(ulong address)
        {
            return BitConverter.ToUInt64(Read(address, 8), 0);
        }

        public long ReadI64(ulong address)
        {
            return BitConverter.ToInt64(Read(address, 8), 0);
        }

        public double ReadDouble(ulong address)
        {
            return BitConverter.ToDouble(Read(address, 8), 0);
        }

        public void WriteU32(ulong address, uint value)
        {
            Write(address, BitConverter.GetBytes(value));
        }

        public void WriteI64(ulong address, long value)
        {
            Write(address, BitConverter.GetBytes(value));
        }

        public string ReadAscii(ulong address, int maxLength)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < maxLength; i++)
            {
                byte b = Read(address + (ulong)i, 1)[0];
                if (b == 0)
                {
                    return sb.ToString();
                }
                if (b < 0x20 || b > 0x7E)
                {
                    break;
                }
                sb.Append((char)b);
            }
            return sb.ToString();
        }

        private static IntPtr AddressToIntPtr(ulong address)
        {
            return new IntPtr(unchecked((long)address));
        }

        public void Dispose()
        {
            if (_ownsHandle && _handle != IntPtr.Zero)
            {
                NativeMethods.CloseHandle(_handle);
                _handle = IntPtr.Zero;
            }
        }
    }
}
