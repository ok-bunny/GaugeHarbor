using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace GaugeHarbor
{
    internal sealed class NvmeLog
    {
        public byte Warning;
        public BigInteger Read, Written, Reads, Writes, Busy, Cycles, Hours, UnsafeShutdowns, MediaErrors, ErrorEntries;

        // The log stores unsigned little-endian counters. BigInteger needs a positive sign byte.
        private static BigInteger Counter(byte[] log, int offset)
        {
            byte[] field = new byte[17];
            Buffer.BlockCopy(log, offset, field, 0, 16);
            return new BigInteger(field);
        }

        public static void Decode(Disk disk, byte[] log)
        {
            if (log == null || log.Length != 512 || log[0] == 255) return;
            int kelvin = BitConverter.ToUInt16(log, 1);
            bool temperature = kelvin >= 173 && kelvin <= 523;
            bool spare = log[3] <= 100 && log[4] <= 100 && (log[3] != 0 || log[4] != 0);
            var errors = Counter(log, 160);
            // Do not turn an empty/placeholder page into a clean bill of health.
            // Preserve explicit alarms even when a driver omits other fields.
            if (!temperature && !spare && log[0] == 0 && errors.IsZero && (log[5] == 0 || log[5] == 255)) return;
            if (temperature) disk.Temperature = kelvin - 273;
            if (spare)
            {
                disk.Spare = log[3];
                disk.Threshold = log[4];
            }
            if (spare || (log[5] > 0 && (temperature || log[5] != 255))) disk.Wear = log[5];
            disk.Nvme = new NvmeLog {
                Warning = log[0], Read = Counter(log, 32), Written = Counter(log, 48),
                Reads = Counter(log, 64), Writes = Counter(log, 80), Busy = Counter(log, 96),
                Cycles = Counter(log, 112), Hours = Counter(log, 128), UnsafeShutdowns = Counter(log, 144),
                MediaErrors = errors, ErrorEntries = Counter(log, 176)
            };
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string path, uint access, FileShare share,
            IntPtr security, FileMode mode, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(SafeFileHandle file, uint code, byte[] input,
            int inputSize, [Out] byte[] output, int outputSize, out int returned, IntPtr overlapped);

        public static void ReadDevice(Disk disk)
        {
            const uint QueryStorageProperty = 0x002D1400;
            const int Header = 8, ProtocolSize = 40, LogSize = 512;
            using (var handle = CreateFile(@"\\.\PhysicalDrive" + disk.Index, 0, FileShare.ReadWrite,
                IntPtr.Zero, FileMode.Open, 0, IntPtr.Zero))
            {
                if (handle.IsInvalid) return;
                // StorageDeviceProtocolSpecificProperty, then controller scope for compatible drivers.
                foreach (uint property in new uint[] { 50, 49 })
                {
                    var input = new byte[Header + ProtocolSize + LogSize];
                    var output = new byte[input.Length];
                    // Standard query, ProtocolTypeNvme, NVMeDataTypeLogPage, health log 02h.
                    uint[] request = { property, 0, 3, 2, 2, 0, ProtocolSize, LogSize };
                    Buffer.BlockCopy(request, 0, input, 0, request.Length * sizeof(uint));
                    int returned;
                    if (!DeviceIoControl(handle, QueryStorageProperty, input, input.Length, output,
                        output.Length, out returned, IntPtr.Zero) || returned < Header + ProtocolSize) continue;
                    int offset = BitConverter.ToInt32(output, Header + 16);
                    int size = BitConverter.ToInt32(output, Header + 20);
                    if (BitConverter.ToUInt32(output, 0) != Header + ProtocolSize ||
                        BitConverter.ToUInt32(output, 4) != Header + ProtocolSize ||
                        BitConverter.ToUInt32(output, Header) != 3 || BitConverter.ToUInt32(output, Header + 4) != 2 ||
                        size < LogSize || offset < ProtocolSize || offset > returned - Header - LogSize) continue;
                    var log = new byte[LogSize];
                    Buffer.BlockCopy(output, Header + offset, log, 0, log.Length);
                    Decode(disk, log);
                    if (disk.Nvme != null) break;
                }
            }
        }
    }

    internal static class StorageProbe
    {
        private const string StorageScope = @"root\Microsoft\Windows\Storage";
        private const string SystemScope = @"root\cimv2";
        private static readonly string[] Buses = {
            "", "SCSI", "ATAPI", "ATA", "IEEE 1394", "SSA", "Fibre Channel", "USB", "RAID",
            "iSCSI", "SAS", "SATA", "SD", "MMC", "Virtual", "VHD", "Storage Spaces", "NVMe", "SCM", "UFS"
        };
        private static readonly Lazy<bool> VirtualMachine = new Lazy<bool>(() => {
            var rows = Row.Optional(SystemScope, "SELECT Manufacturer,Model FROM Win32_ComputerSystem");
            return rows != null && rows.Any(r => VirtualName(r.Text("Manufacturer") + " " + r.Text("Model")));
        });

        private static bool VirtualName(string value)
        {
            string[] markers = { "Parallels", "Virtual", "VMware", "QEMU" };
            return markers.Any(m => value.IndexOf(m, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static Row Matching(List<Row> rows, string property, int index)
        {
            return rows == null ? null : rows.FirstOrDefault(r => r.Number(property) == index);
        }

        public static void DecodeAta(Disk disk, byte[] page)
        {
            if (page == null || page.Length != 512 || (page.Sum(b => (int)b) & 255) != 0) return;
            int version = BitConverter.ToUInt16(page, 0);
            if (version == 0 || version == 65535) return;
            for (int pos = 2; pos < 362; pos += 12)
            {
                int id = page[pos];
                if (id == 0 || id == 255) continue;
                ulong value = 0;
                for (int n = 5; n >= 0; --n) value = (value << 8) | page[pos + 5 + n];
                disk.Ata[id] = value;
                if (id == 9) disk.Hours = (long)value;
                if (id == 194 || (id == 190 && !disk.Temperature.HasValue))
                {
                    int temp = page[pos + 5];
                    if (temp > 0 && temp < 150) disk.Temperature = temp;
                }
            }
        }

        private static Row ForInstance(List<Row> rows, string instance)
        {
            if (rows == null || string.IsNullOrWhiteSpace(instance)) return null;
            return rows.FirstOrDefault(r => r.Text("InstanceName").StartsWith(instance + "_", StringComparison.OrdinalIgnoreCase)
                || r.Text("InstanceName").Equals(instance, StringComparison.OrdinalIgnoreCase));
        }

        private static void ReadCounters(Disk disk, Row counters)
        {
            if (counters == null) return;
            long? temperature = counters.Number("Temperature"), wear = counters.Number("Wear");
            if (temperature > 0 && temperature < 150) disk.Temperature = (int?)temperature;
            if (wear >= 0 && wear <= 100) disk.Wear = (int?)wear;
            disk.Hours = counters.Number("PowerOnHours");
            disk.ReadErrors = counters.Number("ReadErrorsUncorrected");
            disk.WriteErrors = counters.Number("WriteErrorsUncorrected");
        }

        // Fixed media can be attached over USB. Only label an unambiguous partition mapping.
        internal static string VolumeConnection(char drive, List<Row> partitions, List<Disk> disks)
        {
            if (partitions == null) return null;
            char letter = char.ToUpperInvariant(drive);
            var numbers = partitions.Where(p =>
                p.Text("DriveLetter").Equals(letter.ToString(), StringComparison.OrdinalIgnoreCase) ||
                p.Number("DriveLetter") == letter).Select(p => p.Number("DiskNumber")).Distinct().ToArray();
            if (numbers.Length != 1) return null;
            var disk = disks.Find(d => d.Index == numbers[0]);
            return disk == null ? null : disk.Connection;
        }

        public static Storage Read()
        {
            var result = new Storage();
            var drives = Row.Query(SystemScope, "SELECT Index,Model,SerialNumber,FirmwareRevision,InterfaceType,Size,PNPDeviceID FROM Win32_DiskDrive");
            var devices = Row.Optional(StorageScope, "SELECT Number,BusType,HealthStatus FROM MSFT_Disk");
            var partitions = Row.Optional(StorageScope, "SELECT DiskNumber,DriveLetter FROM MSFT_Partition");
            var counters = Row.Optional(StorageScope, "SELECT DeviceId,Temperature,Wear,PowerOnHours,ReadErrorsUncorrected,WriteErrorsUncorrected FROM MSFT_StorageReliabilityCounter");
            var predictions = Row.Optional(@"root\wmi", "SELECT InstanceName,PredictFailure FROM MSStorageDriver_FailurePredictStatus");
            var attributes = Row.Optional(@"root\wmi", "SELECT InstanceName,VendorSpecific FROM MSStorageDriver_FailurePredictData");

            foreach (var drive in drives.OrderBy(r => r.Number("Index")))
            {
                long? number = drive.Number("Index");
                if (!number.HasValue || number < 0 || number > int.MaxValue) continue;
                int index = (int)number.Value;
                var device = Matching(devices, "Number", index);
                int bus = device == null ? 0 : (int)(device.Number("BusType") ?? 0);
                // Exclude mounted VHDs and Storage Spaces logical aggregates.
                if (bus == 15 || bus == 16) continue;
                string model = drive.Text("Model");
                string instance = drive.Text("PNPDeviceID");
                string adapter = drive.Text("InterfaceType");
                string connection = bus > 0 && bus < Buses.Length ? Buses[bus] : adapter;
                bool external = bus == 7 || bus == 4 || bus == 12 || adapter.Equals("USB", StringComparison.OrdinalIgnoreCase)
                    || instance.StartsWith(@"USBSTOR\", StringComparison.OrdinalIgnoreCase);
                var disk = new Disk {
                    Index = index, Model = model, Firmware = drive.Text("FirmwareRevision"),
                    Size = drive.Number("Size"), Serial = drive.Text("SerialNumber"),
                    Bus = connection, External = external,
                    Virtual = bus == 14 || VirtualName(model) || (VirtualMachine.Value && !external && bus != 17)
                };
                if (!disk.Virtual)
                {
                    if (device != null) disk.WindowsHealth = (int?)device.Number("HealthStatus");
                    ReadCounters(disk, Matching(counters, "DeviceId", index));
                    if (bus == 17 || model.IndexOf("NVMe", StringComparison.OrdinalIgnoreCase) >= 0)
                        NvmeLog.ReadDevice(disk);
                    Row status = ForInstance(predictions, instance);
                    if (status != null && status.ContainsKey("PredictFailure"))
                        disk.PredictFailure = Convert.ToBoolean(status["PredictFailure"]);
                    Row data = ForInstance(attributes, instance);
                    if (disk.Nvme == null && data != null && data.ContainsKey("VendorSpecific"))
                        DecodeAta(disk, data["VendorSpecific"] as byte[]);
                }
                disk.Evaluate();
                result.Disks.Add(disk);
            }

            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                try
                {
                    DriveType kind = drive.DriveType;
                    if ((kind != DriveType.Fixed && kind != DriveType.Removable) || !drive.IsReady) continue;
                    long size = drive.TotalSize, available = drive.TotalFreeSpace;
                    if (size <= 0 || available < 0 || available > size) continue;
                    string letter = drive.Name.TrimEnd('\\');
                    string label = drive.VolumeLabel;
                    result.Volumes.Add(new Volume {
                        Name = label.Length == 0 ? letter : label + " (" + letter + ")",
                        Used = size - available, Total = size, Connection = VolumeConnection(letter[0], partitions, result.Disks)
                    });
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            result.SampledAt = SystemProbe.Now;
            return result;
        }
    }
}
