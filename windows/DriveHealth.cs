using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;

namespace GaugeHarbor
{
    internal enum Health { Healthy, Unknown, Warning, Critical }

    internal static class Format
    {
        public const string Missing = "—";
        public static string Value(string text) { return string.IsNullOrWhiteSpace(text) ? Missing : text; }
        public static string Size(long? bytes, bool memory)
        {
            if (!bytes.HasValue) return Missing;
            double value = bytes.Value;
            int scale = memory ? 1024 : 1000;
            string[] units = { "B", "KB", "MB", "GB", "TB", "PB", "EB" };
            int i = 0;
            while (value >= scale && i < units.Length - 1) { value /= scale; ++i; }
            return value.ToString("0.##", CultureInfo.InvariantCulture) + " " + units[i];
        }
        public static string Rate(double? rate)
        {
            if (!rate.HasValue || rate < 0 || double.IsNaN(rate.Value) || double.IsInfinity(rate.Value)) return Missing;
            if (rate > 0 && rate < 1) return "<1 B/s";
            string[] units = { "B/s", "KB/s", "MB/s", "GB/s", "TB/s", "PB/s", "EB/s" };
            double value = rate.Value;
            int i = 0;
            while (value >= 999.95 && i < units.Length - 1) { value /= 1000; ++i; }
            return value.ToString("0.#", CultureInfo.InvariantCulture) + " " + units[i];
        }
        public static string Uptime(ulong ms)
        {
            ulong minutes = ms / 60000;
            if (minutes == 0) return "不足 1 分钟";
            string days = minutes >= 1440 ? minutes / 1440 + " 天 " : "";
            string hours = minutes >= 60 ? minutes / 60 % 24 + " 小时 " : "";
            return days + hours + minutes % 60 + " 分钟";
        }
        public static string Time(long milliseconds, bool seconds)
        {
            return DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).ToLocalTime()
                .ToString(seconds ? "HH:mm:ss" : "HH:mm", CultureInfo.InvariantCulture);
        }
        public static string Label(Health health)
        {
            switch (health)
            {
                case Health.Healthy: return "健康";
                case Health.Warning: return "警告";
                case Health.Critical: return "危险";
                default: return "未知";
            }
        }
    }

    internal sealed class Disk
    {
        public int Index;
        public string Model, Serial, Firmware, Bus;
        public long? Size;
        public bool Virtual, External;
        public int? Temperature, Wear, Spare, Threshold;
        public bool? PredictFailure;
        public int? WindowsHealth;
        public long? Hours, ReadErrors, WriteErrors;
        public readonly Dictionary<int, ulong> Ata = new Dictionary<int, ulong>();
        public NvmeLog Nvme;
        public Health State = Health.Unknown;
        public readonly List<string> Reasons = new List<string>();

        public string Name { get { return string.IsNullOrWhiteSpace(Model) ? Id : Model; } }
        public string Id { get { return "磁盘 " + Index; } }
        public string Key { get { return Index + "#" + Model + "#" + Serial; } }
        public string Connection
        {
            get
            {
                if (Virtual) return "虚拟";
                if (External) return "外接";
                switch (Bus)
                {
                    case "ATAPI": case "ATA": case "SATA": case "SAS": case "NVMe": case "MMC": case "UFS":
                        return "内置";
                    default: return null;
                }
            }
        }

        private void Flag(Health state, string reason)
        {
            if (state > State) State = state;
            Reasons.Add(reason);
        }

        public void Evaluate()
        {
            Reasons.Clear();
            State = Health.Unknown;
            if (Virtual)
            {
                Reasons.Add("虚拟磁盘未提供宿主机 SMART 数据");
                return;
            }
            if (Nvme != null ? Spare.HasValue && Threshold.HasValue :
                PredictFailure == false || new[] { 5, 197, 198 }.All(Ata.ContainsKey))
                State = Health.Healthy;
            if (PredictFailure == true) Flag(Health.Critical, "设备自报 SMART 阈值超限（Failing）");
            if (WindowsHealth == 2) Flag(Health.Critical, "Windows 存储服务报告磁盘异常");
            if (WindowsHealth == 1) Flag(Health.Warning, "Windows 存储服务报告警告");
            if (Nvme != null)
            {
                if (Nvme.Warning != 0) Flag(Health.Critical, "控制器临界警告位 0x" + Nvme.Warning.ToString("X2"));
                if (Spare < Threshold)
                    Flag(Threshold <= 30 ? Health.Critical : Health.Warning, "可用备件低于阈值");
                else if (Threshold <= 30 && Spare < Threshold * 2)
                    Flag(Health.Warning, "可用备件接近阈值");
                if (Nvme.MediaErrors > 0) Flag(Health.Warning, "累计介质错误 " + Nvme.MediaErrors + " 次");
            }
            if (Wear >= 100) Flag(Health.Critical, "标称寿命已用尽");
            else if (Wear >= 80) Flag(Health.Warning, "寿命已用 " + Wear + "%");
            if (Temperature >= (Nvme == null ? 60 : 70)) Flag(Health.Warning, "温度偏高（" + Temperature + "°C）");
            if (ReadErrors > 0 || WriteErrors > 0) Flag(Health.Warning, "存在无法纠正的读写错误");
            if (Raw(197) > 0) Flag(Health.Critical, "待映射扇区 " + Raw(197) + " 个");
            if (Raw(198) > 0) Flag(Health.Critical, "离线无法纠正扇区 " + Raw(198) + " 个");
            if (Raw(5) > 0) Flag(Health.Warning, "已有重映射扇区 " + Raw(5) + " 个");
            if (Raw(199) > 50) Flag(Health.Warning, "UDMA CRC 错误较多（" + Raw(199) + "）");
            if (State == Health.Unknown) Reasons.Add("未取得可用的 SMART 健康结论");
        }

        private ulong? Raw(int id)
        {
            ulong value;
            return Ata.TryGetValue(id, out value) ? (ulong?)value : null;
        }
        private static string Count(object value, string suffix)
        {
            return value == null ? Format.Missing : value.ToString() + suffix;
        }
        private static string Transfer(BigInteger raw, long unit)
        {
            return ((double)raw * unit / 1e12).ToString("0.00", CultureInfo.InvariantCulture) + " TB";
        }
        private string AtaTransfer(int code)
        {
            ulong? counter = Raw(code);
            if (!counter.HasValue) return Format.Missing;
            string name = Name.ToUpperInvariant();
            if (Regex.IsMatch(name, @"^(?:INTEL )?(?:SSDSC(?:2BB|1NB)\d{3}[GHT]4[CERT]?$|(?:SSD )?DC S3500(?: |$))"))
                return Transfer(counter.Value, 33554432);
            if (code == 241 && Regex.IsMatch(name, @"^SAMSUNG SSD (?:840(?: EVO| PRO)?|845DC (?:EVO|PRO)|860 PRO)(?: |$)"))
                return Transfer(counter.Value, 512);
            return counter + "（原始计数，单位未知）";
        }

        public Dictionary<string, string> Details()
        {
            var result = new Dictionary<string, string>();
            result["序列号"] = Format.Value(Serial);
            result["固件"] = Format.Value(Firmware);
            if (Nvme == null)
                result["SMART 状态"] = !PredictFailure.HasValue ? "不可读" : PredictFailure.Value ? "Failing（故障）" : "Verified（正常）";
            if (Nvme != null)
            {
                result["累计读取"] = Transfer(Nvme.Read, 512000);
                result["累计写入"] = Transfer(Nvme.Written, 512000);
                result["通电时间"] = Nvme.Hours + " 小时";
                result["通电次数"] = Nvme.Cycles + " 次";
                result["异常断电"] = Nvme.UnsafeShutdowns + " 次";
                result["控制器繁忙"] = Nvme.Busy + " 分钟";
                result["介质错误"] = Nvme.MediaErrors.ToString();
                result["错误日志条目"] = Nvme.ErrorEntries.ToString();
                result["主机读/写命令"] = Nvme.Reads + " / " + Nvme.Writes;
                result["临界警告位"] = "0x" + Nvme.Warning.ToString("X2");
            }
            else
            {
                if (Ata.Count > 0)
                {
                    result["累计读取"] = AtaTransfer(242);
                    result["累计写入"] = AtaTransfer(241);
                    result["通电次数"] = Count(Raw(12), " 次");
                    result["异常断电"] = Count(Raw(192), " 次");
                    result["重映射扇区"] = Count(Raw(5), "");
                    result["待映射扇区"] = Count(Raw(197), "");
                    result["离线坏扇区"] = Count(Raw(198), "");
                    result["UDMA CRC 错误"] = Count(Raw(199), "");
                }
                if (Hours.HasValue || Ata.Count > 0) result["通电时间"] = Count(Hours, " 小时");
                if (ReadErrors.HasValue) result["无法纠正的读取错误"] = Count(ReadErrors, "");
                if (WriteErrors.HasValue) result["无法纠正的写入错误"] = Count(WriteErrors, "");
            }
            return result;
        }
    }

    internal sealed class Volume
    {
        public string Name, Connection;
        public long Used, Total;
    }

    internal sealed class Storage
    {
        public long SampledAt;
        public readonly List<Disk> Disks = new List<Disk>();
        public readonly List<Volume> Volumes = new List<Volume>();

        public Health Overall { get { return Disks.Count == 0 ? Health.Unknown : Disks.Max(d => d.State); } }

        public string Summary()
        {
            if (Disks.Count == 0) return "未发现物理磁盘";
            if (Overall == Health.Healthy) return Disks.Count == 1 ? "磁盘健康" : Disks.Count + " 块磁盘均健康";
            var groups = Disks.Where(d => d.State != Health.Healthy).GroupBy(d => d.State).OrderByDescending(g => g.Key);
            return string.Join("\n", groups.Select(g => string.Join("、", g.Select(d => d.Id)) + " 健康" + Format.Label(g.Key)));
        }
    }
}
