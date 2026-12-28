using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

// Dispatcher-owned, session-local evidence; no new hardware, activity, or network polling.
// Thresholds apply to Eclipse's own process, not games or other apps.
internal sealed class SmartHealthMonitor
{
    internal enum Sensor { CpuTemperature, GpuTemperature, GpuCounters }
    internal enum Reading { Available, Missing, Inactive }
    private sealed class SensorState
    {
        internal bool Observed, Lost;
        internal int Misses;
        internal long LastMiss = -1;
    }
    private readonly Dictionary<Sensor, SensorState> sensors = new();
    private readonly Queue<string> events = new();
    private readonly Func<long> clock;
    private long lastSample = -1, highSince = -1, normalSince = -1;
    private int highSamples, normalSamples;
    private bool active;
    private double? cpu, ramMb;
    private double memoryLimitMb = 1024;
    internal bool ResourcePressure { get; private set; }
    internal int LoadEvents { get; private set; }
    internal int SensorLossEvents { get; private set; }
    internal int UiDelayEvents { get; private set; }
    internal int SensorWarnings => sensors.Values.Count(s => s.Lost);
    internal SmartHealthMonitor(Func<long>? clock = null)
    {
        this.clock = clock ?? (() => Environment.TickCount64);
        foreach (Sensor s in Enum.GetValues<Sensor>()) sensors[s] = new();
    }
    private void Note(string message)
    {
        if (events.Count >= 16) events.Dequeue();
        events.Enqueue(message); // fixed labels only, no exception texts or identifying data
    }
    private void ResetWindow() { highSince = normalSince = -1; highSamples = normalSamples = 0; }
    internal void PauseResources()
    {
        active = false; lastSample = -1; cpu = ramMb = null; ResetWindow();
        if (ResourcePressure) { ResourcePressure = false; Note("Resource watch paused"); }
    }
    internal void ObserveResources(SystemTelemetry.Sample sample)
    {
        long now = clock();
        active = true;
        cpu = sample.ProcessCpu is double p && double.IsFinite(p) && p >= 0 && p <= 100 ? p : null;
        ramMb = sample.WorkingSet > 0 ? sample.WorkingSet / 1048576d : null;
        memoryLimitMb = sample.TotalMemory > 0 ? Math.Clamp(sample.TotalMemory / 1048576d * .05, 768, 1536) : 1024;
        if (lastSample >= 0 && (now < lastSample || now - lastSample > 60000))
        {
            ResetWindow();
            ResourcePressure = false; // evidence from before sleep/long sampling gaps is no longer current
        }
        // Rapid manual refreshes cannot manufacture sustained load.
        if (lastSample >= 0 && now >= lastSample && now - lastSample < 4000) return;
        lastSample = now;
        bool high = cpu >= 5 || ramMb >= memoryLimitMb;
        bool normal = cpu is double c && c < 3 && ramMb is double r && r < memoryLimitMb * .85;
        if (high)
        {
            normalSince = -1; normalSamples = 0;
            if (highSince < 0) highSince = now;
            highSamples = Math.Min(8, highSamples + 1);
            if (!ResourcePressure && highSamples >= 3 && now - highSince >= 20000)
            {
                ResourcePressure = true; LoadEvents=Math.Min(100000,LoadEvents+1); Note("Sustained Eclipse CPU or RAM load · reduced activity requested");
            }
        }
        else if (normal)
        {
            highSince = -1; highSamples = 0;
            if (normalSince < 0) normalSince = now;
            normalSamples = Math.Min(8, normalSamples + 1);
            if (ResourcePressure && normalSamples >= 3 && now - normalSince >= 30000)
            { ResourcePressure = false; Note("Eclipse resource load returned to normal"); }
        }
        else ResetWindow(); // missing/ambiguous readings cannot count as normal or high
    }
    internal void ExpireResources()
    {
        if (active && lastSample >= 0 && clock() - lastSample > 60000) PauseResources();
    }
    private static string Label(Sensor sensor) => sensor switch
    {
        Sensor.CpuTemperature => "CPU temperature",
        Sensor.GpuTemperature => "GPU temperature",
        _ => "GPU counters"
    };
    internal void ObserveSensor(Sensor sensor, Reading reading)
    {
        var s = sensors[sensor]; long now = clock();
        if (reading == Reading.Inactive) { s.Observed = s.Lost = false; s.Misses = 0; s.LastMiss = -1; return; }
        if (reading == Reading.Available)
        {
            if (s.Lost) Note(Label(sensor) + " readings restored");
            s.Observed = true; s.Lost = false; s.Misses = 0; s.LastMiss = -1; return;
        }
        // Unsupported sensors are never called disconnected. Require previously observed
        // numeric readings and two separated failed probes before warning.
        if (!s.Observed || s.Lost) return;
        if (s.LastMiss >= 0 && now - s.LastMiss < 10000) return;
        s.LastMiss = now;
        if (++s.Misses >= 2) { s.Lost = true; SensorLossEvents=Math.Min(100000,SensorLossEvents+1); Note(Label(sensor) + " readings lost after previous availability"); }
    }
    internal void ResetSensors() { foreach (Sensor s in Enum.GetValues<Sensor>()) ObserveSensor(s, Reading.Inactive); }
    internal void ObserveDispatcherDelay(long gapMs)
    {
        // Recorded only AFTER dispatch resumes; cannot prove a frozen process or distinguish sleep.
        if (gapMs >= 12000 && gapMs <= 60000) { UiDelayEvents=Math.Min(100000,UiDelayEvents+1); Note("UI dispatch delayed · responsiveness restored"); }
    }
    internal string Resources()
    {
        string Value(double? v, string format) => v?.ToString(format, CultureInfo.InvariantCulture) ?? "—";
        return !active ? "Eclipse resource sampling paused / waiting" :
            $"Eclipse CPU {Value(cpu, "0.0")}% · RAM {Value(ramMb, "0")} MB" +
            (ResourcePressure ? " · sustained load" : " · no sustained load detected");
    }
    internal string Sensors()
    {
        var warnings = sensors.Where(p => p.Value.Lost).Select(p => Label(p.Key)).ToArray();
        return warnings.Length == 0 ? "No previously working sensor losses detected" : "Reading unavailable: " + string.Join(", ", warnings);
    }
    internal SmartHealthReport Report(ModuleRecovery recovery) => new(
        Math.Min(100000,recovery.TotalFailures), Math.Min(100000,recovery.RecoveryCount),
        Math.Min(100000,recovery.TotalStalls), LoadEvents, SensorLossEvents, UiDelayEvents);
    internal string RecentEvents() => events.Count == 0 ? "No health events recorded this session." : string.Join("\n", events.Reverse());
    internal static string SelfTest()
    {
        long time = 0; var h = new SmartHealthMonitor(() => time);
        void Assert(bool valid, string reason) { if (!valid) throw new InvalidOperationException(reason); }
        SystemTelemetry.Sample Sample(double? c, double mb) => new(99, c, (long)(mb*1048576), 32UL*1024*1024*1024, 16UL*1024*1024*1024);
        h.ObserveResources(Sample(.4, 429)); time += 15000; h.ObserveResources(Sample(.4, 429));
        Assert(!h.ResourcePressure, "System CPU cannot count as Eclipse load");
        time += 10000; h.ObserveResources(Sample(7, 430));
        for (int i=0;i<10;i++) h.ObserveResources(Sample(8, 430));
        Assert(!h.ResourcePressure,"rapid samples cannot trigger load");
        time+=10000; h.ObserveResources(Sample(8,430)); time+=10000; h.ObserveResources(Sample(8,430));
        Assert(h.ResourcePressure,"sustained process CPU detection");
        time+=15000; h.ObserveResources(Sample(.4,429)); Assert(h.ResourcePressure,"avoid rapid load recovery");
        time+=15000; h.ObserveResources(Sample(.4,429)); time+=15000; h.ObserveResources(Sample(.4,429));
        Assert(!h.ResourcePressure,"sustained recovery");
        time+=15000; h.ObserveResources(Sample(.4,1800));time+=15000;h.ObserveResources(Sample(.4,1800));time+=15000;h.ObserveResources(Sample(.4,1800));
        Assert(h.ResourcePressure,"sustained working set detection");
        time+=61000;h.ExpireResources();Assert(!h.ResourcePressure,"stale resource evidence expires");
        h.ObserveSensor(Sensor.CpuTemperature,Reading.Missing);time+=15000;h.ObserveSensor(Sensor.CpuTemperature,Reading.Missing);
        Assert(h.SensorWarnings==0,"unsupported sensor is not a loss");
        h.ObserveSensor(Sensor.CpuTemperature,Reading.Available);h.ObserveSensor(Sensor.CpuTemperature,Reading.Missing);
        h.ObserveSensor(Sensor.CpuTemperature,Reading.Missing);Assert(h.SensorWarnings==0,"sensor debounce");
        time+=10000;h.ObserveSensor(Sensor.CpuTemperature,Reading.Missing);Assert(h.SensorWarnings==1,"sensor loss");
        h.ObserveSensor(Sensor.CpuTemperature,Reading.Available);Assert(h.SensorWarnings==0,"sensor restored");
        h.ObserveSensor(Sensor.CpuTemperature,Reading.Inactive);h.ObserveSensor(Sensor.CpuTemperature,Reading.Missing);
        Assert(h.SensorWarnings==0,"paused sensor reset");
        for(int i=0;i<40;i++)h.ObserveDispatcherDelay(15000);
        Assert(h.RecentEvents().Split('\n').Length==16,"bounded local history");
        return "Smart health: actual process vs system load, sustained CPU/RAM hysteresis, stale evidence, sensor loss/recovery and bounded local history passed.";
    }
}


// Exact, numeric-only optional health summary. No raw errors, timestamps, names or license IDs.
internal sealed record SmartHealthReport(int moduleFailures,int moduleRecoveries,int stalledReads,
    int sustainedLoadEvents,int sensorLossEvents,int uiDelayEvents);
