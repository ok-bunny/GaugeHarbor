using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;

namespace GaugeHarbor
{
    // Detach values from COM before handing the results to another thread.
    internal sealed class Row : Dictionary<string, object>
    {
        internal Row() : base(StringComparer.OrdinalIgnoreCase) { }

        public string Text(string key)
        {
            object value;
            return TryGetValue(key, out value) ? Convert.ToString(value, CultureInfo.InvariantCulture).Trim() : "";
        }

        public long? Number(string key)
        {
            long number;
            return long.TryParse(Text(key), out number) ? (long?)number : null;
        }

        public static List<Row> Query(string scope, string query)
        {
            var results = new List<Row>();
            var options = new EnumerationOptions { ReturnImmediately = true, Rewindable = false,
                                                   Timeout = TimeSpan.FromSeconds(5) };
            using (var search = new ManagementObjectSearcher(scope, query, options))
            using (var records = search.Get())
            {
                foreach (ManagementObject record in records)
                using (record)
                {
                    var row = new Row();
                    foreach (PropertyData prop in record.Properties)
                        if (prop.Value != null) row[prop.Name] = prop.Value;
                    results.Add(row);
                }
            }
            return results;
        }

        // Some storage providers, especially virtual controllers, omit these classes.
        public static List<Row> Optional(string scope, string query)
        {
            try { return Query(scope, query); }
            catch (ManagementException) { }
            catch (UnauthorizedAccessException) { }
            catch (COMException) { }
            return null;
        }
    }

    internal sealed class Resources
    {
        public long SampledAt;
        public double? Cpu, Download, Upload;
        public long? Used, Total, SwapUsed, SwapTotal;
    }

    internal sealed class Counters
    {
        public struct Traffic
        {
            public ulong Received, Sent;
        }

        public long Timestamp;
        public ulong Idle, Kernel, User;
        public bool HaveCpu;
        public readonly Dictionary<ulong, Traffic> Links = new Dictionary<ulong, Traffic>();

        public Resources Since(Counters old)
        {
            var result = new Resources();
            if (old == null) return result;
            double seconds = (Timestamp - old.Timestamp) / (double)Stopwatch.Frequency;
            if (seconds <= 0 || seconds > 6) return result;
            if (HaveCpu && old.HaveCpu && Kernel >= old.Kernel && User >= old.User && Idle >= old.Idle)
            {
                // Windows accounts for idle ticks in kernel time.
                double total = (Kernel - old.Kernel) + (double)(User - old.User);
                ulong idle = Idle - old.Idle;
                if (total > 0 && total >= idle) result.Cpu = 100 * (total - idle) / total;
            }

            if (Links.Count == 0 || Links.Count != old.Links.Count) return result;
            double download = 0, upload = 0;
            foreach (var pair in Links)
            {
                Traffic previous;
                if (!old.Links.TryGetValue(pair.Key, out previous) ||
                    pair.Value.Received < previous.Received || pair.Value.Sent < previous.Sent)
                    return result;
                download += pair.Value.Received - previous.Received;
                upload += pair.Value.Sent - previous.Sent;
            }
            result.Download = download / seconds;
            result.Upload = upload / seconds;
            return result;
        }
    }

    internal static class SystemProbe
    {
        [DllImport("kernel32.dll")]
        private static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);
        [DllImport("kernel32.dll")]
        private static extern bool GlobalMemoryStatusEx(ref MemoryStatus data);
        [DllImport("kernel32.dll")]
        public static extern ulong GetTickCount64();
        [DllImport("iphlpapi.dll")]
        private static extern uint GetIfTable2(out IntPtr table);
        [DllImport("iphlpapi.dll")]
        private static extern void FreeMibTable(IntPtr table);

        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryStatus
        {
            public uint Size, Load;
            public long Physical, Available, CommitLimit, CommitAvailable, Virtual, VirtualAvailable, Extended;
        }

        // MIB_IF_ROW2, including the reserved space for alias, description and MAC addresses.
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct InterfaceRow
        {
            public ulong Luid;
            public uint Index;
            public Guid Id;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 257)] public string Alias;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 257)] public string Description;
            public uint AddressLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 64)] public byte[] Addresses;
            public uint Mtu, Type, Tunnel, Medium, PhysicalMedium, Access, Direction;
            public byte Flags;
            public uint Status, AdminStatus, MediaState;
            public Guid Network;
            public uint ConnectionType;
            public ulong TxSpeed, RxSpeed;
            public ulong Received, InUnicast, InOther, InDiscards, InErrors, InUnknown;
            public ulong InUnicastBytes, InMulticastBytes, InBroadcastBytes;
            public ulong Sent, OutUnicast, OutOther, OutDiscards, OutErrors;
            public ulong OutUnicastBytes, OutMulticastBytes, OutBroadcastBytes, OutQueue;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct InterfaceTable
        {
            public uint Count;
            public InterfaceRow First;
        }

        public static long Now { get { return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); } }

        public static Counters Capture()
        {
            var counters = new Counters { Timestamp = Stopwatch.GetTimestamp() };
            counters.HaveCpu = GetSystemTimes(out counters.Idle, out counters.Kernel, out counters.User);
            IntPtr table;
            if (GetIfTable2(out table) != 0) return counters;
            try
            {
                int count = Marshal.ReadInt32(table);
                int stride = Marshal.SizeOf(typeof(InterfaceRow));
                var address = IntPtr.Add(table, Marshal.OffsetOf(typeof(InterfaceTable), "First").ToInt32());
                for (int i = 0; i < count; ++i, address = IntPtr.Add(address, stride))
                {
                    var row = (InterfaceRow)Marshal.PtrToStructure(address, typeof(InterfaceRow));
                    // Active hardware Ethernet (6) and Wi-Fi (71), excluding filter interfaces.
                    if (row.Status != 1 || (row.Flags & 3) != 1 || (row.Type != 6 && row.Type != 71)) continue;
                    counters.Links[row.Luid] = new Counters.Traffic { Received = row.Received, Sent = row.Sent };
                }
            }
            finally { FreeMibTable(table); }
            return counters;
        }

        public static Resources Read(Counters previous, Counters current)
        {
            var data = current.Since(previous);
            data.SampledAt = Now;
            var memory = new MemoryStatus { Size = (uint)Marshal.SizeOf(typeof(MemoryStatus)) };
            if (GlobalMemoryStatusEx(ref memory) && memory.Physical > 0 && memory.Available <= memory.Physical)
            {
                data.Total = memory.Physical;
                data.Used = memory.Physical - memory.Available;
            }
            // Committed memory also includes RAM. Query actual paging files, in MiB.
            var pages = Row.Optional(@"root\cimv2", "SELECT CurrentUsage,AllocatedBaseSize FROM Win32_PageFileUsage");
            if (pages != null)
            {
                long used = 0, total = 0;
                foreach (var page in pages)
                {
                    long? usedMb = page.Number("CurrentUsage"), totalMb = page.Number("AllocatedBaseSize");
                    if (!usedMb.HasValue || !totalMb.HasValue || usedMb > totalMb) return data;
                    used += usedMb.Value;
                    total += totalMb.Value;
                }
                data.SwapUsed = used * 1048576;
                data.SwapTotal = total * 1048576;
            }
            return data;
        }
    }
}
