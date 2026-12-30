using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace GaugeHarbor
{
    internal sealed class Preferences
    {
        public static readonly int[] Intervals = { 10, 30, 60, 300, 3600 };
        public bool AutoResources, AutoStorage, WidgetVisible, Collapsed, Pinned, Export;
        public int Interval = 60;
        public int? Left, Top;
    }

    internal sealed class LocalFiles
    {
        private readonly string settingsFile;
        internal readonly string PanelFile;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer();

        public LocalFiles(string directory)
        {
            settingsFile = Path.Combine(directory, "settings.json");
            PanelFile = Path.Combine(directory, "Panel", "status.json");
        }

        public Preferences Load()
        {
            try
            {
                if (File.Exists(settingsFile))
                {
                    var settings = json.Deserialize<Preferences>(File.ReadAllText(settingsFile));
                    if (settings == null) return new Preferences();
                    if (!Preferences.Intervals.Contains(settings.Interval)) settings.Interval = 60;
                    return settings;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            catch (OverflowException) { }
            catch (FormatException) { }
            return new Preferences();
        }

        private static void Replace(string file, string contents)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, contents, new UTF8Encoding(false));
                if (File.Exists(file)) File.Replace(temp, file, null);
                else File.Move(temp, file);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        public void Save(Preferences prefs)
        {
            Replace(settingsFile, json.Serialize(prefs));
        }

        public void Publish(Preferences prefs, Resources metrics, Storage storage)
        {
            if (!prefs.Export)
            {
                if (File.Exists(PanelFile)) File.Delete(PanelFile);
                return;
            }

            // Match the macOS v1 snapshot and explicitly select only the public display fields.
            var snapshot = new {
                version = 1,
                resources = metrics == null ? null : new {
                    sampledAt = metrics.SampledAt, cpuPercent = metrics.Cpu,
                    memoryUsedBytes = metrics.Used, memoryTotalBytes = metrics.Total,
                    downloadBytesPerSecond = metrics.Download, uploadBytesPerSecond = metrics.Upload
                },
                storage = storage == null ? null : new {
                    sampledAt = storage.SampledAt,
                    refreshIntervalSeconds = prefs.AutoStorage ? (int?)prefs.Interval : null,
                    volumes = storage.Volumes.Select(v => new { name = v.Name, totalBytes = v.Total, usedBytes = v.Used }).ToArray(),
                    disks = storage.Disks.Select(d => new {
                        name = d.Name, health = d.State.ToString().ToLowerInvariant(), temperatureC = d.Temperature
                    }).ToArray()
                }
            };
            Replace(PanelFile, json.Serialize(snapshot));
        }
    }
}
