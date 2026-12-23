using System;

namespace PukeySpeed
{
    internal sealed class ControlState
    {
        public uint ActiveFactorIndex;
        public long Heartbeat;
        public long StaleThreshold;
        public uint Lock;
        /// <summary>Factor stored in the active slot. Not necessarily what the stub is applying.</summary>
        public double Factor;
        /// <summary>
        /// Factor the stub is actually applying right now: the stored factor
        /// while the heartbeat is fresh, otherwise 1.0 (the stub's watchdog).
        /// </summary>
        public double EffectiveFactor;
        public long LastReal;
        public double LastVirtual;
    }

    internal static class HookLayout
    {
        public const ulong CodeMagic = 0x3143505150534B50UL;   // "PKSPQPC1"
        public const ulong DataMagic = 0x314C544350534B50UL;   // "PKSPCTL1"
        public const uint Version = 2;

        public const int HeaderSize = 0x80;
        public const int StubOffset = StubBytes.StubOffset;
        public const int DataSize = 72;
        public const int CodePageSize = 0x1000;
        public const int DataPageSize = 0x1000;

        public const int HeaderOffVersion = 8;
        public const int HeaderOffHeaderSize = 12;
        public const int HeaderOffDataPage = 16;
        public const int HeaderOffOriginalQpc = 24;
        public const int HeaderOffStubEntry = 32;
        public const int HeaderOffDataSize = 40;

        public const int DataOffMagic = 0;
        public const int DataOffVersion = 8;
        public const int DataOffActiveFactorIndex = 12;
        public const int DataOffHeartbeat = 16;
        public const int DataOffStaleThreshold = 24;
        public const int DataOffFactor0 = 32;
        public const int DataOffFactor1 = 40;
        public const int DataOffLock = 48;
        public const int DataOffLastReal = 56;
        public const int DataOffLastVirtual = 64;

        // The controller updates its heartbeat every 500 ms. The game itself can
        // stall for several seconds at high factors (a single frame that does 4x
        // the work), during which it does not call QPC and the heartbeat looks
        // old to the stub only because the stub is not running either. Six
        // seconds absorbs those stalls; a dead controller is still detected in
        // well under ten seconds.
        public const double StaleSeconds = 6.0;

        public static byte[] BuildCodePage(ulong originalQpc, ulong dataPage, ulong stubEntry)
        {
            byte[] page = new byte[CodePageSize];
            PutU64(page, 0, CodeMagic);
            PutU32(page, HeaderOffVersion, Version);
            PutU32(page, HeaderOffHeaderSize, (uint)HeaderSize);
            PutU64(page, HeaderOffDataPage, dataPage);
            PutU64(page, HeaderOffOriginalQpc, originalQpc);
            PutU64(page, HeaderOffStubEntry, stubEntry);
            PutU32(page, HeaderOffDataSize, (uint)DataSize);

            byte[] code = (byte[])StubBytes.Code.Clone();
            PutU64(code, StubBytes.OriginalQpcOffset, originalQpc);
            PutU64(code, StubBytes.DataPointerOffset, dataPage);
            Buffer.BlockCopy(code, 0, page, StubOffset, code.Length);
            return page;
        }

        public static byte[] BuildInitialDataPage(long heartbeat, long staleThreshold)
        {
            byte[] page = new byte[DataPageSize];
            PutU64(page, DataOffMagic, DataMagic);
            PutU32(page, DataOffVersion, Version);
            PutU32(page, DataOffActiveFactorIndex, 0);
            PutU64(page, DataOffHeartbeat, unchecked((ulong)heartbeat));
            PutU64(page, DataOffStaleThreshold, unchecked((ulong)staleThreshold));
            PutDouble(page, DataOffFactor0, 1.0);
            PutDouble(page, DataOffFactor1, 1.0);
            PutU32(page, DataOffLock, 0);
            PutU64(page, DataOffLastReal, unchecked((ulong)heartbeat));
            PutDouble(page, DataOffLastVirtual, (double)heartbeat);
            return page;
        }

        public static void PutU32(byte[] buffer, int offset, uint value)
        {
            byte[] bytes = BitConverter.GetBytes(value);
            Buffer.BlockCopy(bytes, 0, buffer, offset, 4);
        }

        public static void PutU64(byte[] buffer, int offset, ulong value)
        {
            byte[] bytes = BitConverter.GetBytes(value);
            Buffer.BlockCopy(bytes, 0, buffer, offset, 8);
        }

        public static void PutDouble(byte[] buffer, int offset, double value)
        {
            PutU64(buffer, offset, (ulong)BitConverter.DoubleToInt64Bits(value));
        }

        public static uint GetU32(byte[] buffer, int offset)
        {
            return BitConverter.ToUInt32(buffer, offset);
        }

        public static ulong GetU64(byte[] buffer, int offset)
        {
            return BitConverter.ToUInt64(buffer, offset);
        }

        public static double GetDouble(byte[] buffer, int offset)
        {
            return BitConverter.ToDouble(buffer, offset);
        }

        public static ControlState ParseControl(byte[] data)
        {
            return ParseControl(data, 0);
        }

        /// <summary>
        /// Parses the control block. Pass the current QPC value in <paramref name="now"/>
        /// (or 0 to skip) so <see cref="ControlState.EffectiveFactor"/> can mirror the
        /// stub's watchdog decision.
        /// </summary>
        public static ControlState ParseControl(byte[] data, long now)
        {
            if (data.Length < DataSize)
            {
                throw new InvalidOperationException("控制数据块长度不足。");
            }
            if (GetU64(data, DataOffMagic) != DataMagic || GetU32(data, DataOffVersion) != Version)
            {
                throw new InvalidOperationException("控制数据块标识不匹配。");
            }

            uint active = GetU32(data, DataOffActiveFactorIndex);
            if (active > 1)
            {
                throw new InvalidOperationException("控制数据块的倍率槽索引无效。");
            }

            ControlState state = new ControlState();
            state.ActiveFactorIndex = active;
            state.Heartbeat = unchecked((long)GetU64(data, DataOffHeartbeat));
            state.StaleThreshold = unchecked((long)GetU64(data, DataOffStaleThreshold));
            state.Lock = GetU32(data, DataOffLock);
            state.LastReal = unchecked((long)GetU64(data, DataOffLastReal));
            state.LastVirtual = GetDouble(data, DataOffLastVirtual);
            if (active == 0)
            {
                state.Factor = GetDouble(data, DataOffFactor0);
            }
            else
            {
                state.Factor = GetDouble(data, DataOffFactor1);
            }
            // Mirror the stub: if now - heartbeat > staleThreshold, it uses 1.0.
            if (now != 0)
            {
                long sinceHeartbeat = now - state.Heartbeat;
                state.EffectiveFactor = sinceHeartbeat > state.StaleThreshold ? 1.0 : state.Factor;
            }
            else
            {
                state.EffectiveFactor = state.Factor;
            }
            return state;
        }
    }
}
