using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

// Windows kernel counters; no elevation, external process, network, or WMI polling.
internal sealed class SystemTelemetry
{
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);

    private (ulong idle, ulong kernel, ulong user)? previous;
    private TimeSpan? previousProcessCpu;
    private long previousTimestamp;

    internal readonly record struct Sample(double? SystemCpu, double? ProcessCpu,
        long WorkingSet, ulong TotalMemory, ulong AvailableMemory)
    {
        public double? MemoryPercent => TotalMemory == 0 ? null :
            100d * (TotalMemory - Math.Min(TotalMemory, AvailableMemory)) / TotalMemory;
    }

    internal static double? CalculateCpu((ulong idle, ulong kernel, ulong user) before,
        (ulong idle, ulong kernel, ulong user) after)
    {
        if (after.idle < before.idle || after.kernel < before.kernel || after.user < before.user)
            return null;
        double total = (double)(after.kernel - before.kernel) + (after.user - before.user);
        double idle = after.idle - before.idle;
        // Kernel time includes idle time. A zero-duration or inconsistent sample isn't usable.
        return total > 0 && idle <= total ? Math.Clamp(100 * (total - idle) / total, 0, 100) : null;
    }

    internal void Reset()
    {
        previous = null;
        previousProcessCpu = null;
        previousTimestamp = 0;
    }

    internal Sample Read()
    {
        double? systemCpu = null;
        if (GetSystemTimes(out ulong idle, out ulong kernel, out ulong user))
        {
            var next = (idle, kernel, user);
            if (previous is { } old) systemCpu = CalculateCpu(old, next);
            previous = next;
        }
        else previous = null;

        using var process = Process.GetCurrentProcess();
        var elapsedCpu = process.TotalProcessorTime;
        long timestamp = Stopwatch.GetTimestamp();
        double? processCpu = null;
        if (previousProcessCpu is { } prior && timestamp > previousTimestamp && elapsedCpu >= prior)
        {
            double elapsed = (timestamp - previousTimestamp) / (double)Stopwatch.Frequency;
            processCpu = Math.Clamp(100 * (elapsedCpu - prior).TotalSeconds /
                elapsed / Math.Max(1, Environment.ProcessorCount), 0, 100);
        }
        previousProcessCpu = elapsedCpu;
        previousTimestamp = timestamp;
        var memory = new Microsoft.VisualBasic.Devices.ComputerInfo();
        return new Sample(systemCpu, processCpu, process.WorkingSet64,
            memory.TotalPhysicalMemory, memory.AvailablePhysicalMemory);
    }

    internal static void SelfTest()
    {
        if (CalculateCpu((100, 200, 100), (150, 260, 140)) != 50 ||
            CalculateCpu((0, 0, 0), (100, 100, 0)) != 0 ||
            CalculateCpu((0, 0, 0), (0, 60, 40)) != 100 ||
            CalculateCpu((2, 2, 2), (1, 3, 3)) != null ||
            CalculateCpu((1, 2, 3), (1, 2, 3)) != null ||
            new Sample(null, null, 0, 100, 25).MemoryPercent != 75 ||
            new Sample(null, null, 0, 0, 0).MemoryPercent != null)
            throw new InvalidOperationException("Telemetry counter self-test failed.");
        var sampler = new SystemTelemetry();
        var first = sampler.Read();
        System.Threading.Thread.Sleep(100);
        var second = sampler.Read();
        if (first.TotalMemory == 0 || second.AvailableMemory > second.TotalMemory ||
            second.SystemCpu is not double system || system < 0 || system > 100 ||
            second.ProcessCpu is not double process || process < 0 || process > 100)
            throw new InvalidOperationException("Windows telemetry integration self-test failed.");

    }
}
