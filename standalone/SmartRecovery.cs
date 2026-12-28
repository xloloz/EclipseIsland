using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

internal sealed class SettingsRecoveryStore
{
    private const int MaxBytes = 1024 * 1024;
    private readonly string path;
    private string BackupPath => path + ".last-good";
    private bool writable = true;
    internal sealed record LoadResult(Dictionary<string, bool> Preferences, bool FirstLaunch,
        bool NeedsSave, bool Recovered, string Status);
    internal sealed record SaveResult(bool Saved, bool BackupSaved, string Status);
    private enum ReadStatus { Valid, Missing, Invalid, Unavailable }

    internal SettingsRecoveryStore(string path) { this.path = path; }

    private static bool Valid(Dictionary<string, bool>? values) =>
        values != null && values.Count <= 4096 && values.Keys.All(k => k.Length is > 0 and <= 512);

    private static ReadStatus Read(string file, out Dictionary<string, bool>? values)
    {
        values = null;
        try
        {
            using var stream = File.OpenRead(file);
            if (stream.Length > MaxBytes || stream.Length == 0) return ReadStatus.Invalid;
            values = JsonSerializer.Deserialize<Dictionary<string, bool>>(stream);
            return Valid(values) ? ReadStatus.Valid : ReadStatus.Invalid;
        }
        catch (FileNotFoundException) { return ReadStatus.Missing; }
        catch (DirectoryNotFoundException) { return ReadStatus.Missing; }
        catch (JsonException) { return ReadStatus.Invalid; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        { return ReadStatus.Unavailable; }
    }

    private static void WriteAtomic(string file, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string temp = file + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { output.Write(bytes); output.Flush(true); }
            File.Move(temp, file, true);
        }
        finally { try { if (File.Exists(temp)) File.Delete(temp); } catch { } }
    }

    private static void PreserveInvalid(string file) =>
        File.Move(file, file + ".invalid-" + Guid.NewGuid().ToString("N"), false);

    // A stale backup must never silently re-enable consent or a different audio route.
    private static Dictionary<string, bool> Conservative(Dictionary<string, bool>? source)
    {
        var values = source == null ? new Dictionary<string, bool>() : new Dictionary<string, bool>(source);
        foreach (var key in new[] { "remoteDiagnostics", "remoteBetaDiagnostics", "remoteHealthSummary", "shareTesterPresence", "presenceClearPending", "autoCity", "windowsLocation", "autoWeather", "spotifyWindowsFallback" })
            values[key] = false;
        // Never restore stale presence consent. Queue an authenticated deletion only if
        // the recovered copy had previously opted in or recorded an unfinished deletion.
        values["presenceClearPending"] = source != null &&
            ((source.TryGetValue("shareTesterPresence", out var shared) && shared) ||
             (source.TryGetValue("presenceClearPending", out var pending) && pending));
        return values;
    }

    internal LoadResult Load()
    {
        var primary = Read(path, out var original);
        var backup = Read(BackupPath, out var saved);
        if (primary == ReadStatus.Valid)
        {
            bool same = backup == ReadStatus.Valid && saved!.Count == original!.Count &&
                original.All(p => saved.TryGetValue(p.Key, out bool v) && v == p.Value);
            return new(original!, false, !same, false, same ? "Settings and automatic backup verified" : "Settings loaded · refreshing backup");
        }
        if (primary == ReadStatus.Unavailable || backup == ReadStatus.Unavailable)
        {
            writable = false;
            return new(Conservative(null), false, false, false, "Settings access unavailable · files preserved; changes are session-only");
        }
        var manual = ReadStatus.Missing;
        if (backup != ReadStatus.Valid)
        {
            manual = Read(path + ".backup", out var exported);
            if (manual == ReadStatus.Valid) saved = exported;
        }
        bool hasBackup = backup == ReadStatus.Valid || manual == ReadStatus.Valid;
        bool fresh = primary == ReadStatus.Missing && backup == ReadStatus.Missing && manual == ReadStatus.Missing;
        if (fresh) return new(new(), true, true, false, "First launch · automatic backup will be created");

        // Keep corrupt originals instead of deleting them; do not touch an unreadable file.
        try
        {
            if (primary == ReadStatus.Invalid) PreserveInvalid(path);
            if (backup == ReadStatus.Invalid) PreserveInvalid(BackupPath);
        }
        catch
        {
            writable = false;
            return new(Conservative(hasBackup ? saved : null), false, false, false,
                "Could not preserve invalid settings · changes are session-only");
        }
        return new(Conservative(hasBackup ? saved : null), false, true, true,
            hasBackup ? "Settings restored from a valid backup · optional reporting, location and mixer fallback paused"
                      : "Invalid settings preserved · safe defaults restored; optional integrations paused");
    }

    private static byte[] Serialize(Dictionary<string, bool> values)
    {
        if (!Valid(values)) throw new InvalidDataException("Settings validation failed.");
        byte[] data = JsonSerializer.SerializeToUtf8Bytes(values);
        if (data.Length > MaxBytes) throw new InvalidDataException("Settings file too large.");
        return data;
    }

    internal SaveResult Save(Dictionary<string, bool> values)
    {
        if (!writable) return new(false, false, "Settings files preserved · changes are session-only");
        byte[] data;
        try { data = Serialize(values); WriteAtomic(path, data); }
        catch { return new(false, false, "Could not save settings · previous disk copy retained"); }
        try { WriteAtomic(BackupPath, data); return new(true, true, "Settings saved · automatic backup ready"); }
        catch { return new(true, false, "Settings saved · automatic backup unavailable"); }
    }

    internal bool Export(Dictionary<string, bool> values)
    {
        if (!writable) return false;
        try { WriteAtomic(path + ".backup", Serialize(values)); return true; }
        catch { return false; }
    }

    // Single-instance caller; record the restart before launching another process.
    internal static bool TryClaimRestart(string marker, DateTime utcNow)
    {
        try
        {
            if (File.Exists(marker) && utcNow - File.GetLastWriteTimeUtc(marker) < TimeSpan.FromMinutes(10)) return false;
            WriteAtomic(marker, Encoding.UTF8.GetBytes(utcNow.ToString("O")));
            return true;
        }
        catch { return false; }
    }

    internal static string SelfTest()
    {
        string dir = Path.Combine(Path.GetTempPath(), "EclipseRecovery-" + Guid.NewGuid().ToString("N"));
        try
        {
            string file = Path.Combine(dir, "settings.json");
            var store = new SettingsRecoveryStore(file);
            if (!store.Load().FirstLaunch) throw new InvalidOperationException("Fresh install detection failed.");
            var prefs = new Dictionary<string, bool> { ["visualizer"] = false, ["gameReduction:rocketleague"] = false,
                ["gamingLiveTemperature"] = true, ["remoteDiagnostics"] = true, ["remoteBetaDiagnostics"] = true, ["remoteHealthSummary"] = true, ["shareTesterPresence"] = true, ["autoCity"] = true,
                ["windowsLocation"] = true, ["autoWeather"] = true, ["spotifyWindowsFallback"] = true };
            if (!store.Save(prefs).BackupSaved || !store.Export(prefs)) throw new InvalidOperationException("Backups failed.");
            var normal = new SettingsRecoveryStore(file).Load();
            if (normal.NeedsSave || normal.Recovered || !normal.Preferences["remoteDiagnostics"])
                throw new InvalidOperationException("Valid settings changed.");
            File.WriteAllText(file, "{broken");
            store = new SettingsRecoveryStore(file);
            var recovered = store.Load();
            if (!recovered.Recovered || recovered.FirstLaunch || recovered.Preferences["visualizer"] ||
                recovered.Preferences["gameReduction:rocketleague"] || !recovered.Preferences["gamingLiveTemperature"] ||
                recovered.Preferences["remoteDiagnostics"] || recovered.Preferences["remoteBetaDiagnostics"] || recovered.Preferences["remoteHealthSummary"] || recovered.Preferences["shareTesterPresence"] || !recovered.Preferences["presenceClearPending"] || recovered.Preferences["autoCity"] ||
                recovered.Preferences["windowsLocation"] || recovered.Preferences["autoWeather"] ||
                recovered.Preferences["spotifyWindowsFallback"] || Directory.GetFiles(dir, "settings.json.invalid-*").Length != 1 ||
                !store.Save(recovered.Preferences).BackupSaved)
                throw new InvalidOperationException("Backup restore or privacy isolation failed.");
            File.Delete(file);File.Delete(file + ".last-good");
            if (!new SettingsRecoveryStore(file).Load().Recovered) throw new InvalidOperationException("Manual backup fallback failed.");
            var marker = Path.Combine(dir, "restart.txt");
            var now = DateTime.UtcNow;
            if (!TryClaimRestart(marker, now) || TryClaimRestart(marker, now))
                throw new InvalidOperationException("Restart loop protection failed.");
            File.SetLastWriteTimeUtc(marker, now.AddMinutes(-11));
            if (!TryClaimRestart(marker, now)) throw new InvalidOperationException("Restart cooldown failed.");
            return "Atomic saved settings, automatic last-good backup, malformed-file preservation, recovery privacy defaults, manual backup fallback, and restart cooldown passed.";
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}

// Called by the WPF dispatcher; no additional worker loops or health polling.
// Normal provider absences/unsupported readings are observations, not failures.
internal sealed class ModuleRecovery
{
    internal enum Module { Media, Audio, Games, System, Components, Gpu, Temperature }
    private sealed class State
    {
        internal bool Busy, Stalled;
        internal int Failures, Recoveries, TotalFailures, Stalls;
        internal System.Threading.CancellationTokenSource? Cancellation;
        internal System.Threading.Tasks.Task? CancelTask;
        internal long RetryAfter, Started;
        internal string Last = "Not sampled";
    }
    private readonly Dictionary<Module, State> states = new();
    private readonly Func<long> clock;
    private readonly Queue<string> history = new();
    private static readonly string[] Labels = { "Music session", "Audio readings", "Game detection", "System telemetry", "Component counters", "GPU counters", "Temperature sensors" };
    private void Event(Module module, string message)
    {
        if (history.Count >= 16) history.Dequeue();
        history.Enqueue(Labels[(int)module]+": "+message);
    }
    internal string RecentEvents()=>history.Count==0?"No module events recorded this session.":string.Join("\n",history.Reverse());
    internal int StalledCount=>states.Values.Count(s=>s.Busy&&s.Stalled);
    internal int FaultedCount=>states.Values.Count(s=>s.Failures>0);
    internal int RecoveryCount=>states.Values.Sum(s=>s.Recoveries);
    internal int RepeatedFaults=>states.Values.Count(s=>s.Failures>=3);
    internal int TotalFailures=>states.Values.Sum(s=>s.TotalFailures);
    internal int TotalStalls=>states.Values.Sum(s=>s.Stalls);
    private static long Timeout(Module module)=>module switch { Module.Components or Module.Gpu or Module.Temperature=>60000, _=>20000 };
    internal System.Threading.CancellationToken Token(Module module)=>states[module].Cancellation?.Token??System.Threading.CancellationToken.None;
    internal void Poll(bool enabled)
    {
        long now=clock();
        foreach(var (module,s) in states)
        {
            if(!s.Busy||now-s.Started<Timeout(module))continue;
            if(!s.Stalled)
            {
                s.Stalled=true;s.Stalls=Math.Min(100000,s.Stalls+1);
                Event(module,"Slow/stalled read detected");
            }
            // Only the cancellable music API receives a cooperative cancellation.
            // Never unlock a probe or attempt an overlapping native read.
            if(enabled&&s.Cancellation!=null&&s.CancelTask==null)
            {
                s.CancelTask=s.Cancellation.CancelAsync();
                Event(module,"Cancellation requested; waiting for completion");
            }
        }
    }
    internal ModuleRecovery(Func<long>? clock = null)
    {
        this.clock = clock ?? (() => Environment.TickCount64);
        foreach (Module module in Enum.GetValues<Module>()) states[module] = new State();
    }
    internal bool Begin(Module module, bool enabled)
    {
        var s = states[module]; long now = clock();
        if (s.Busy || (enabled && now < s.RetryAfter)) return false;
        s.Busy = true; s.Stalled = false; s.Started = now;
        if(module==Module.Media && enabled) s.Cancellation=new System.Threading.CancellationTokenSource();
        return true;
    }
    internal void Success(Module module, string status = "Last read succeeded")
    {
        var s = states[module];
        if (s.Failures > 0 || s.Stalled)
        { s.Recoveries=Math.Min(100000,s.Recoveries+1);Event(module,"Read restored"); }
        s.Failures = 0; s.RetryAfter = 0; s.Last = status;
    }
    internal void Failure(Module module, Exception error)
    {
        var s = states[module];
        s.Failures = Math.Min(6, s.Failures + 1);
        s.TotalFailures=Math.Min(100000,s.TotalFailures+1);
        if(s.Failures<=3||s.Failures==6&&s.TotalFailures%10==0)
            Event(module,s.Failures>=3?"Repeated read failure":"Read failed; retry scheduled");
        long delay = s.Failures switch { 1 => 2000, 2 => 5000, 3 => 15000, 4 => 30000, _ => 120000 };
        s.RetryAfter = clock() + delay;
        s.Last = "Last error: " + error.GetType().Name;
    }
    internal void End(Module module)
    {
        var s=states[module];s.Busy=false;s.Stalled=false;
        var c=s.Cancellation;var task=s.CancelTask;s.Cancellation=null;s.CancelTask=null;
        if(c!=null)
        {
            if(task==null)c.Dispose();
            else _=task.ContinueWith(t=>{_ = t.Exception;c.Dispose();},System.Threading.Tasks.TaskScheduler.Default);
        }
    }
    internal void RetryEligible()
    {
        foreach (var s in states.Values) if (!s.Busy && s.Failures > 0) s.RetryAfter = 0;
    }
    internal string Summary(bool enabled)
    {
        int recovered = states.Values.Sum(s => s.Recoveries), failed = states.Values.Count(s => s.Failures > 0);
        return !enabled ? "Automatic module recovery off" :
            failed > 0 ? $"{failed} module(s) retrying or waiting for their next refresh · {recovered} recovered this session" :
            recovered > 0 ? $"{recovered} module recovery(s) this session" : "Automatic recovery ready · no module failures observed";
    }
    internal string Details(bool enabled)
    {
        
        long now = clock();
        return string.Join("\n", states.Select(p =>
        {
            var s = p.Value;
            string status = s.Busy ? (s.Stalled ? (s.CancelTask!=null?"Cancelling stalled read · no overlapping retry":"Slow/stalled · waiting for native read") : "Reading…") :
                s.Failures > 0 && enabled && now < s.RetryAfter ? $"Retry eligible in {Math.Ceiling((s.RetryAfter - now) / 1000d):0}s" : s.Last;
            return $"{Labels[(int)p.Key]} · {status}";
        }));
    }
    internal static string SelfTest()
    {
        long now = 1000;
        var recovery = new ModuleRecovery(() => now);
        const Module m = Module.Media;
        if (!recovery.Begin(m, true) || recovery.Begin(m, true)) throw new InvalidOperationException("Overlap guard.");
        recovery.Failure(m, new IOException()); recovery.End(m);
        if (recovery.Begin(m, true) || !recovery.Begin(Module.System, true)) throw new InvalidOperationException("Isolation/backoff.");
        recovery.Success(Module.System); recovery.End(Module.System); now += 2000;
        if (!recovery.Begin(m, true)) throw new InvalidOperationException("Retry did not recover.");
        recovery.Failure(m, new IOException()); recovery.End(m); now += 4999;
        if (recovery.Begin(m, true)) throw new InvalidOperationException("Second retry not throttled.");
        now++;
        if (!recovery.Begin(m, true)) throw new InvalidOperationException("Retry deadline.");
        recovery.Success(m, "Waiting for Spotify"); recovery.End(m);
        if (!recovery.Summary(true).Contains("1 module recovery") || !recovery.Begin(m, true))
            throw new InvalidOperationException("Recovery did not reset.");
        recovery.Failure(m, new IOException()); recovery.End(m);
        if (!recovery.Begin(m, false)) throw new InvalidOperationException("Opt-out not respected.");
        recovery.End(m); recovery.RetryEligible();
        if (!recovery.Begin(m, true)) throw new InvalidOperationException("Explicit retry did not release cooldown.");
        recovery.End(m);
        var monitor=new ModuleRecovery(()=>now);
        if(!monitor.Begin(Module.Media,true)||!monitor.Begin(Module.Temperature,true))throw new InvalidOperationException("Health fixtures");
        now+=21000;monitor.Poll(false);
        if(monitor.StalledCount!=1||monitor.Token(Module.Media).IsCancellationRequested||monitor.Begin(Module.Media,true))throw new InvalidOperationException("Stall and opt-out guard");
        monitor.Poll(true);
        if(!monitor.Token(Module.Media).IsCancellationRequested||monitor.Begin(Module.Media,true)||monitor.StalledCount!=1)throw new InvalidOperationException("Cooperative cancellation and no overlap");
        monitor.Failure(Module.Media,new OperationCanceledException());monitor.End(Module.Media);
        now+=2000;if(!monitor.Begin(Module.Media,true))throw new InvalidOperationException("Cancelled operation retry");
        monitor.Success(Module.Media);monitor.End(Module.Media);
        now+=40000;monitor.Poll(true);
        if(monitor.StalledCount!=1||monitor.Begin(Module.Temperature,true)||monitor.Token(Module.Temperature).CanBeCanceled)throw new InvalidOperationException("Native stall guard");
        monitor.Success(Module.Temperature);monitor.End(Module.Temperature);
        if(monitor.StalledCount!=0||monitor.RecoveryCount!=2||monitor.TotalFailures!=1)throw new InvalidOperationException("Health recovery count");
        return "Module isolation, bounded backoff, cancellation of stalled media, native no-overlap guard, opt-out, health counts and retry passed (simulated clock).";
    }
}

