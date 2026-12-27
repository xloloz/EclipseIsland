using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Management;

// Local Windows counters shared by the hardware panel. No extra service, vendor
// utility, driver installation, administrator rights, or network call is required.
internal static class ComponentSensorEngine
{
    internal record ProcessorReading(int Group, int LogicalProcessor, double? UsagePercent);
    internal record DriveReading(int DiskNumber, string Name, double? ActivityPercent,
        double? ReadBytesPerSecond, double? WriteBytesPerSecond);
    internal record Snapshot(DateTimeOffset SampledAt, IReadOnlyList<ProcessorReading> Processors,
        IReadOnlyList<DriveReading> Drives, IReadOnlyList<GpuInventorySensors.AdapterReading> Gpus);

    private static readonly object Gate = new();
    private static Snapshot? cached;
    private static long lastRead;
    internal static Snapshot Read(bool reducedActivity)
    {
        lock (Gate)
        {
            long interval = reducedActivity ? 30000 : 10000;
            if (cached is not null && Environment.TickCount64 - lastRead < interval) return cached;
            var processors = ReadProcessors();
            var drives = ReadDrives();
            GpuInventorySensors.AdapterReading[] gpus;
            try { gpus = GpuInventorySensors.ReadAdapters(); }
            catch { gpus = Array.Empty<GpuInventorySensors.AdapterReading>(); }
            lastRead = Environment.TickCount64;
            return cached = new Snapshot(DateTimeOffset.Now, processors.AsReadOnly(),
                drives.AsReadOnly(), Array.AsReadOnly(gpus));
        }
    }

    private static double? Nonnegative(object? value)
    {
        try
        {
            if (value is null) return null;
            var number = Convert.ToDouble(value, CultureInfo.InvariantCulture);
            return double.IsFinite(number) && number >= 0 ? number : null;
        }
        catch { return null; }
    }

    private static double? Percent(object? value) =>
        Nonnegative(value) is double number && number <= 100 ? number : null;

    // ProcessorInformation is group-aware: e.g. "0,3" and "1,3" are separate
    // logical processors. Do not display group totals as individual cores.
    private static bool TryProcessorId(string name, out int group, out int processor)
    {
        group = processor = -1;
        var parts = name.Split(',');
        if (parts.Length == 1)
        {
            group = 0;
            return int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out processor)
                && processor >= 0;
        }
        return parts.Length == 2
            && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out group)
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out processor)
            && group >= 0 && processor >= 0;
    }

    private static bool TryDiskNumber(string name, out int disk)
    {
        // The PhysicalDisk counter names are e.g. "0 C:" or "1 D: E:".
        // The counter is for the physical disk, not each of its partitions.
        return int.TryParse(name.Split(' ', 2)[0], NumberStyles.None,
            CultureInfo.InvariantCulture, out disk) && disk >= 0;
    }

    private static void Query(string wql, Action<ManagementObject> accept)
    {
        try
        {
            using var search = new ManagementObjectSearcher("root\\CIMV2", wql);
            search.Options.Timeout = TimeSpan.FromSeconds(3);
            search.Options.ReturnImmediately = true;
            using var rows = search.Get();
            foreach (ManagementObject row in rows)
            {
                using (row)
                {
                    try { accept(row); } catch { /* Skip a broken instance. */ }
                }
            }
        }
        catch { /* Missing/disabled counters are optional, never fabricated. */ }
    }

    private static List<ProcessorReading> ReadProcessors()
    {
        var readings = new Dictionary<(int Group, int LogicalProcessor), ProcessorReading>();
        void Collect(string type)
        {
            Query("SELECT Name,PercentProcessorTime FROM " + type, row =>
            {
                string name = Convert.ToString(row["Name"], CultureInfo.InvariantCulture) ?? "";
                if (TryProcessorId(name, out int group, out int processor))
                    readings[(group, processor)] = new(group, processor, Percent(row["PercentProcessorTime"]));
            });
        }
        Collect("Win32_PerfFormattedData_Counters_ProcessorInformation");
        // The older Windows counter is a fallback, not a second source to merge.
        if (readings.Count == 0) Collect("Win32_PerfFormattedData_PerfOS_Processor");
        return readings.Values.OrderBy(x => x.Group).ThenBy(x => x.LogicalProcessor).ToList();
    }

    private static List<DriveReading> ReadDrives()
    {
        var readings = new Dictionary<int, DriveReading>();
        Query("SELECT Name,PercentIdleTime,DiskReadBytesPersec,DiskWriteBytesPersec FROM Win32_PerfFormattedData_PerfDisk_PhysicalDisk", row =>
        {
            string name = Convert.ToString(row["Name"], CultureInfo.InvariantCulture) ?? "";
            if (!TryDiskNumber(name, out int disk)) return;
            var idle = Percent(row["PercentIdleTime"]);
            readings[disk] = new(disk, name, idle is double p ? 100 - p : null,
                Nonnegative(row["DiskReadBytesPersec"]), Nonnegative(row["DiskWriteBytesPersec"]));
        });
        return readings.Values.OrderBy(x => x.DiskNumber).ToList();
    }

    internal static string FormatRate(double? bytesPerSecond)
    {
        if (bytesPerSecond is not double value) return "—";
        return value >= 1048576 ? $"{value / 1048576:0.0} MiB/s" : $"{value / 1024:0.0} KiB/s";
    }

    // The integration check is also run on the Windows CI host. Optional counters
    // may be missing (especially GPU counters on a VM), but available values must
    // always have the correct bounds and unique component identities.
    internal static string IntegrationTest()
    {
        SelfTest();
        var first = Read(false);
        if (!ReferenceEquals(first, Read(false)))
            throw new InvalidOperationException("Component snapshot cache was not reused.");
        bool Valid(double? value, double maximum) =>
            value is null || (double.IsFinite(value.Value) && value.Value >= 0 && value.Value <= maximum);
        if (first.Processors.Select(x => (x.Group, x.LogicalProcessor)).Distinct().Count() != first.Processors.Count ||
            first.Processors.Any(x => x.Group < 0 || x.LogicalProcessor < 0 || !Valid(x.UsagePercent, 100)) ||
            first.Drives.Select(x => x.DiskNumber).Distinct().Count() != first.Drives.Count ||
            first.Drives.Any(x => x.DiskNumber < 0 || !Valid(x.ActivityPercent, 100) ||
                !Valid(x.ReadBytesPerSecond, double.MaxValue) || !Valid(x.WriteBytesPerSecond, double.MaxValue)) ||
            first.Gpus.Select(x => x.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != first.Gpus.Count ||
            first.Gpus.Any(x => !Valid(x.EnginePercent, 100) || !Valid(x.DedicatedGb, double.MaxValue) ||
                !Valid(x.SharedGb, double.MaxValue)))
            throw new InvalidOperationException("Invalid component sensor reading.");

        return $"Logical CPU counters: {first.Processors.Count} ({first.Processors.Count(x => x.UsagePercent.HasValue)} with usage)\n" +
            $"Physical disk counters: {first.Drives.Count} ({first.Drives.Count(x => x.ReadBytesPerSecond.HasValue && x.WriteBytesPerSecond.HasValue)} with read/write rates)\n" +
            $"GPU adapter counters: {first.Gpus.Count}\n" +
            "Cache reuse and counter validation passed. Zero instances are reported as unavailable, not measured hardware.";
    }

    internal static void SelfTest()
    {
        if (!TryProcessorId("2,17", out int group, out int processor) || group != 2 || processor != 17 ||
            !TryProcessorId("7", out group, out processor) || group != 0 || processor != 7 ||
            TryProcessorId("_Total", out _, out _) || TryProcessorId("0,_Total", out _, out _) ||
            !TryDiskNumber("3 D: E:", out int disk) || disk != 3 ||
            TryDiskNumber("_Total", out _) || Percent(0) != 0 || Percent(100) != 100 ||
            Percent(101) != null || Percent(-1) != null || Percent(null) != null ||
            Nonnegative(double.NaN) != null || Nonnegative(double.PositiveInfinity) != null ||
            Nonnegative(1024UL) != 1024 || FormatRate(null) != "—")
            throw new InvalidOperationException("Component sensor counter self-test failed.");
    }
}
