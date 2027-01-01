// ModUi 0.1.0 - shared settings window library (https://github.com/GreedyWolves/modui).
// This file is a copy: change it in the modui repository, not in the mod.
using System.Diagnostics;
using System.Globalization;
using Vintagestory.API.Common;

namespace GreedyWolves.ModUi
{
    // Time measurements written to client-main.log. Turned on by the mod in test versions only;
    // otherwise every call returns right away.
    public static class UiPerf
    {
        public static ILogger Log;

        static int frames, rowsDrawn, rowsThisFrame, worstRows;
        static double total, worst;

        public static long Start() => Log == null ? 0 : Stopwatch.GetTimestamp();

        public static void Report(string what, long start)
        {
            if (Log == null) return;
            Log.Notification("[modui perf] {0}: {1} ms", what, Text(Milliseconds(start)));
        }

        internal static void RowDrawn()
        {
            if (Log != null) rowsThisFrame++;
        }

        internal static void ListFrame(long start)
        {
            if (Log == null) return;
            double ms = Milliseconds(start);
            frames++;
            total += ms;
            rowsDrawn += rowsThisFrame;
            if (ms > worst)
            {
                worst = ms;
                worstRows = rowsThisFrame;
            }
            rowsThisFrame = 0;
        }

        // Everything since the last call: when the page changes and when the window is closed.
        internal static void ReportList(string page)
        {
            if (Log == null || frames == 0) return;
            Log.Notification("[modui perf] list '{0}': {1} frames, average {2} ms, worst {3} ms ({4} rows drawn in it), {5} rows drawn in all",
                page, frames, Text(total / frames), Text(worst), worstRows, rowsDrawn);
            frames = rowsDrawn = worstRows = 0;
            total = worst = 0;
        }

        static double Milliseconds(long start) => (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;

        static string Text(double ms) => ms.ToString("0.000", CultureInfo.InvariantCulture);
    }
}
