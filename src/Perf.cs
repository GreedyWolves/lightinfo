using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Vintagestory.API.Common;

namespace LightInfo
{
    // Time spent in the mod's heavier parts, summed up in client-main.log once a minute.
    // For test versions only (Enabled = false in a release).
    internal static class Perf
    {
        static readonly bool Enabled = false;
        const long ReportEveryMs = 60000;

        class Entry
        {
            public int Count;
            public double Total, Max;
        }

        static readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>();
        static readonly Stopwatch sinceReport = new Stopwatch();

        public static long Start() => Enabled ? Stopwatch.GetTimestamp() : 0;

        public static void Stop(string name, long started)
        {
            if (!Enabled) return;
            double ms = (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency;
            if (!entries.TryGetValue(name, out Entry e)) entries[name] = e = new Entry();
            e.Count++;
            e.Total += ms;
            if (ms > e.Max) e.Max = ms;
        }

        public static void Report(ILogger logger)
        {
            if (!Enabled) return;
            if (!sinceReport.IsRunning) sinceReport.Start();
            if (sinceReport.ElapsedMilliseconds < ReportEveryMs) return;
            sinceReport.Restart();
            if (entries.Count == 0) return;

            var line = new StringBuilder("[lightinfo] last minute (count, average / max ms):");
            foreach (var entry in entries)
            {
                Entry e = entry.Value;
                line.AppendFormat(CultureInfo.InvariantCulture, " {0} {1}x {2:0.000} / {3:0.000};",
                    entry.Key, e.Count, e.Total / e.Count, e.Max);
            }
            entries.Clear();
            logger.Notification(line.ToString());
        }
    }
}
