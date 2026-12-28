using System;
using System.Collections.Generic;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.PawnIo;

internal static class TemperatureSensorEngine
{
    internal const string DriverUrl = "https://pawnio.eu/";
    internal sealed record Sample(string Name, float? Celsius);
    internal sealed record Reading(float? Celsius, string Display, string Detail, bool DriverSetup = false);
    internal sealed record Snapshot(Reading Cpu, Reading Gpu);
    private sealed record Selected(float Celsius, string Sensor, int Priority);
    private static readonly Version MinimumDriver = new(2, 1, 0);
    private const string DriverHelp = "CPU temperature requires supported hardware access. Open the official PawnIO driver page; choose the signed official edition, then restart Eclipse. Do not disable antivirus, memory integrity, or anti-cheat.";

    internal static Reading Off() => new(null, "Off", "Enable live temperature sensors to read this value.");
    internal static Reading Paused() => new(null, "Paused", "Temperature monitoring is paused by safe mode or resource monitoring.");
    internal static Reading Waiting() => new(null, "Scanning…", "Waiting for a local hardware temperature reading.");
    internal static Snapshot Unavailable() => new(new(null, "Unavailable", "CPU temperature query failed. No temperature was assumed."), new(null, "Unavailable", "GPU temperature query failed."));

    private static bool Valid(float? value) => value is float v && float.IsFinite(v) && v > 0 && v <= 125;
    // Match actual CPU temperature sensors only. Never substitute an ACPI thermal zone,
    // a motherboard/socket reading, distance to TjMax, clocks or a calculated guess.
    private static int CpuPriority(string label)
    {
        string n = label.Trim().ToLowerInvariant();
        if (n.Contains("distance") || n.Contains("tjmax") || n.Contains("limit") || n.Contains("socket") || n.Contains("offset")) return 0;
        if (n is "core (tdie)" or "cpu (tdie)" or "tdie" or "cpu die") return 60;
        if (n is "core (tctl/tdie)" or "cpu (tctl/tdie)" or "tctl/tdie" or "cpu package" or "package" or "cpu package temperature") return 55;
        if (n is "ccds max (tdie)" or "core max") return 40;
        if (n.StartsWith("ccd", StringComparison.Ordinal) && n.EndsWith("(tdie)", StringComparison.Ordinal) && !n.Contains("average")) return 35;
        if (n is "cpu core" or "core" or "cpu temperature" or "core average" || n.StartsWith("core #", StringComparison.Ordinal)) return 30;
        if (n is "core (tctl)" or "cpu (tctl)" or "tctl") return 20; // Cooling-control value may be offset.
        return 0;
    }

    private static Selected? SelectCpu(IEnumerable<Sample> samples)
    {
        Selected? best = null;
        foreach (var item in samples)
        {
            if (!Valid(item.Celsius)) continue;
            int priority = CpuPriority(item.Name);
            if (priority > 0 && (best == null || priority > best.Priority || (priority == best.Priority && item.Celsius!.Value > best.Celsius)))
                best = new(item.Celsius!.Value, item.Name, priority);
        }
        return best;
    }

    private static Reading FromSensor(float celsius, string hardware, string name)
    {
        string meaning = name.Contains("Tctl", StringComparison.OrdinalIgnoreCase) && !name.Contains("Tdie", StringComparison.OrdinalIgnoreCase)
            ? " · cooling-control temperature; may include an offset"
            : name.Contains("CCD", StringComparison.OrdinalIgnoreCase) || name.Contains("Core Max", StringComparison.OrdinalIgnoreCase)
                ? " · hottest available die/core sensor, not necessarily package temperature"
                : "";
        return new(celsius, $"{celsius:0} °C", $"{hardware} · {name}{meaning} · actual sensor reading");
    }

    private static Reading MissingCpu(Version? driver, bool versionKnown, bool denied, bool failed)
    {
        if (versionKnown && driver == null) return new(null, "Driver needed", DriverHelp, true);
        if (driver != null && driver < MinimumDriver) return new(null, "Update driver", $"Detected PawnIO {driver}. {DriverHelp}", true);
        if (denied) return new(null, "Access denied", "Windows denied CPU sensor access. A one-time administrator test may help if Eclipse is trusted. Keep Windows security enabled.");
        return new(null, failed ? "Unavailable" : "No reading",
            $"{(driver == null ? "Driver installation could not be verified" : "PawnIO " + driver + " detected")}. No usable CPU temperature returned. Restart Eclipse after a driver install. If it persists, check Windows security/event logs for blocked hardware access; do not override security blocks.");
    }

    internal static Snapshot Read() => ReadCore(true);
    internal static Reading ReadCpuOnly() => ReadCore(false).Cpu;
    internal static Reading ReadGpuOnly() => ReadCore(true, false).Gpu;
    internal static string DriverReadiness() { try { return PawnIo.Version is Version v ? (v<MinimumDriver?$"Update PawnIO {v}; minimum {MinimumDriver}.":$"PawnIO {v} detected; CPU access checked in Gaming.") : "PawnIO not detected; optional CPU temperature setup may be needed."; } catch { return "CPU driver registration could not be checked."; } }

    private static Snapshot ReadCore(bool includeGpu, bool includeCpu = true)
    {
        Version? version = null;
        bool versionKnown = false;
        try { version = PawnIo.Version; versionKnown = true; }
        catch { /* Report unknown installation, not falsely missing. */ }

        bool cpuEnabled = includeCpu && (!versionKnown || (version != null && version >= MinimumDriver));
        var cpu = MissingCpu(version, versionKnown, false, false);
        var gpu = new Reading(null, "No reading", "No usable GPU core temperature returned.");
        bool cpuDenied = false, cpuFailed = false;
        bool gpuFailed = false, openFailed = false;

        void Scan(bool includeCpu)
        {
            var computer = new Computer { IsCpuEnabled = includeCpu, IsGpuEnabled = includeGpu };
            try
            {
                computer.Open();
                foreach (var hw in computer.Hardware)
                {
                    bool isCpu = hw.HardwareType == HardwareType.Cpu;
                    bool isGpu = hw.HardwareType.ToString().StartsWith("Gpu", StringComparison.Ordinal);
                    if (!isCpu && !isGpu) continue;
                    try
                    {
                        hw.Update();
                        if (isCpu)
                        {
                            var samples = new List<Sample>();
                            foreach (var sensor in hw.Sensors)
                                if (sensor.SensorType == SensorType.Temperature) samples.Add(new(sensor.Name, sensor.Value));
                            var pick = SelectCpu(samples);
                            if (pick != null && (cpu.Celsius == null || pick.Celsius > cpu.Celsius.Value))
                                cpu = FromSensor(pick.Celsius, hw.Name, pick.Sensor);
                        }
                        else
                        {
                            foreach (var sensor in hw.Sensors)
                                if (sensor.SensorType == SensorType.Temperature && sensor.Name.Equals("GPU Core", StringComparison.OrdinalIgnoreCase) &&
                                    Valid(sensor.Value) && (gpu.Celsius == null || sensor.Value!.Value > gpu.Celsius.Value))
                                    gpu = FromSensor(sensor.Value!.Value, hw.Name, sensor.Name);
                        }
                    }
                    catch (UnauthorizedAccessException) { if (isCpu) cpuDenied = true; else gpuFailed = true; }
                    catch { if (isCpu) cpuFailed = true; else gpuFailed = true; }
                }
            }
            catch (UnauthorizedAccessException) { openFailed = true; if (includeCpu) cpuDenied = true; else gpuFailed = true; }
            catch { openFailed = true; if (includeCpu) cpuFailed = true; else gpuFailed = true; }
            finally { try { computer.Close(); } catch { } }
        }

        Scan(cpuEnabled);
        // CPU initialization must not suppress otherwise working GPU telemetry.
        if (includeGpu && openFailed && cpuEnabled && gpu.Celsius == null) Scan(false);
        if (cpu.Celsius == null) cpu = MissingCpu(version, versionKnown, cpuDenied, cpuFailed);
        if (gpu.Celsius == null && gpuFailed) gpu = new(null, "Unavailable", "GPU core sensor query failed.");
        return new(cpu, gpu);
    }

    internal static string IntegrationTest()
    {
        void Expect(float expected, params Sample[] samples)
        {
            var actual = SelectCpu(samples);
            if (actual?.Celsius != expected) throw new InvalidOperationException("CPU sensor selection failed.");
        }
        Expect(61, new("Core (Tctl)", 80), new("Core (Tdie)", 61), new("CCD1 (Tdie)", 70));
        Expect(66, new("Core (Tctl/Tdie)", 66), new("CCD1 (Tdie)", 70), new("CPU Package", 62));
        Expect(73, new("CCD1 (Tdie)", 69), new("CCD2 (Tdie)", 73), new("Core (Tctl)", null));
        Expect(54, new("CPU Package", 54), new("Core Max", 64), new("Core #1 Distance to TjMax", 99));
        Expect(52, new("Core #1", 41), new("Core #2", 52));
        if (SelectCpu(new Sample[] { new("CPU Package", 0), new("Core (Tdie)", float.NaN), new("Core (Tctl/Tdie)", 130), new("Motherboard", 42), new("CPU Socket", 40), new("Core #1 Distance to TjMax", 60), new("CCD1 (Tdie)", null) }) != null)
            throw new InvalidOperationException("Invalid or non-CPU sensor was selected.");
        if (!MissingCpu(null, true, false, false).DriverSetup ||
            !MissingCpu(new Version(2, 0), true, false, false).DriverSetup ||
            MissingCpu(new Version(2, 2), true, true, false).Display != "Access denied" ||
            MissingCpu(null, false, false, false).DriverSetup)
            throw new InvalidOperationException("Driver diagnostic classification failed.");

        var current = Read(); // Real Windows library smoke test; CI may have no temperature hardware/driver.
        if ((current.Cpu.Celsius.HasValue && !Valid(current.Cpu.Celsius)) || (current.Gpu.Celsius.HasValue && !Valid(current.Gpu.Celsius)))
            throw new InvalidOperationException("Invalid live temperature.");
        return $"Temperature selection: AMD Tdie/Tctl, CCD and Intel package/core cases passed; missing-driver diagnostics passed. Windows probe: CPU={current.Cpu.Display}; GPU={current.Gpu.Display}. Actual CPU/GPU temperature hardware is not required on CI.";
    }
}

