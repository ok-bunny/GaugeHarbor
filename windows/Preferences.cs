using System;
using System.Collections.Generic;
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

        // A bad field should not discard the other settings or coerce strings into booleans.
        public static Preferences Parse(IDictionary<string, object> fields)
        {
            var values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            foreach (var field in fields) values[field.Key] = field.Value;
            Func<string, object> get = key => {
                object value;
                return values.TryGetValue(key, out value) ? value : null;
            };
            int interval = get("Interval") as int? ?? 60;
            return new Preferences {
                AutoResources = get("AutoResources") as bool? == true, AutoStorage = get("AutoStorage") as bool? == true,
                WidgetVisible = get("WidgetVisible") as bool? == true, Collapsed = get("Collapsed") as bool? == true,
                Pinned = get("Pinned") as bool? == true, Export = get("Export") as bool? == true,
                Left = get("Left") as int?, Top = get("Top") as int?,
                Interval = Intervals.Contains(interval) ? interval : 60
            };
        }
    }

    internal sealed class LocalFiles
    {
        private readonly string settingsFile, exportOff;
        private bool malformed;
        internal readonly string PanelFile;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer();

        public LocalFiles(string directory)
        {
            settingsFile = Path.Combine(directory, "settings.json");
            exportOff = Path.Combine(directory, "export.off");
            PanelFile = Path.Combine(directory, "Panel", "status.json");
        }

        public Preferences Load()
        {
            string contents;
            try
            {
                contents = File.ReadAllText(settingsFile);
            }
            catch (FileNotFoundException) { return new Preferences(); }
            catch (DirectoryNotFoundException) { return new Preferences(); }
            // A locked configuration is not a first run. Retry without touching either file.
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }

            IDictionary<string, object> fields = null;
            try { fields = json.DeserializeObject(contents) as IDictionary<string, object>; }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            catch (OverflowException) { }
            catch (FormatException) { }
            malformed = fields == null;
            var settings = malformed ? new Preferences() : Preferences.Parse(fields);
            if (File.Exists(exportOff)) settings.Export = false;
            return settings;
        }

        private static void Replace(string file, string contents, string backup = null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, contents, new UTF8Encoding(false));
                if (File.Exists(file)) File.Replace(temp, file, backup);
                else File.Move(temp, file);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        public void Save(Preferences prefs)
        {
            Replace(settingsFile, json.Serialize(prefs), malformed ? settingsFile + ".invalid" : null);
            malformed = false;
            File.Delete(exportOff);
        }

        // Remember an opt-out across restarts even if another process blocks settings.json.
        public void BlockExport()
        {
            Replace(exportOff, "");
        }

        public void Publish(Preferences prefs, Resources metrics, Storage storage)
        {
            if (!prefs.Export)
            {
                try { File.Delete(PanelFile); }
                catch (DirectoryNotFoundException) { }
                return;
            }
            if (metrics == null && storage == null) return;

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
