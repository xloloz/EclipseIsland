using System;
using System.Collections.Generic;
using System.Diagnostics;
using NAudio.CoreAudioApi;

internal sealed class SpotifyAudioEngine
{
    internal enum Route { None, Windows, Bridge, Direct }
    internal sealed record Session(double Volume, double Peak, bool Muted, bool DefaultOutput, bool Active);
    internal sealed record Snapshot(double Volume, double Peak, bool Muted, int Count);
    internal sealed record Request(double Value, long Created);
    private readonly object gate = new();
    // All Core Audio operations are serialized off the UI thread. Audio devices can
    // disappear at any point; failure on one endpoint does not stop the others.
    private static void Visit(Action<AudioSessionControl, bool> action)
    {
        using var devices = new MMDeviceEnumerator();
        string? preferred = null;
        try { using var endpoint = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia); preferred = endpoint.ID; } catch { }
        foreach (var endpoint in devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            using (endpoint)
            {
                try
                {
                    bool isDefault = endpoint.ID == preferred;
                    var sessions = endpoint.AudioSessionManager.Sessions;
                    for (int i = 0; i < sessions.Count; i++)
                    {
                        try
                        {
                            using var session = sessions[i];
                            uint pid = session.GetProcessID;
                            if (pid == 0 || pid > int.MaxValue) continue;
                            using var process = Process.GetProcessById((int)pid);
                            if (process.ProcessName.Equals("Spotify", StringComparison.OrdinalIgnoreCase))
                                action(session, isDefault);
                        }
                        catch { /* A process/session may have exited or be inaccessible. */ }
                    }
                }
                catch { /* Audio endpoint disconnected. */ }
            }
        }
    }
    internal static bool DesktopRunning()
    {
        try
        {
            var processes = Process.GetProcessesByName("Spotify");
            try { return processes.Length > 0; }
            finally { foreach (var process in processes) process.Dispose(); }
        }
        catch { return false; }
    }
    internal static Route SelectRoute(bool bridgeAvailable, int sessionCount, bool directConfigured = false, bool directAvailable = false, bool allowWindows = true)
        => bridgeAvailable ? Route.Bridge : directConfigured && directAvailable ? Route.Direct : allowWindows && sessionCount > 0 ? Route.Windows : Route.None;
    internal static Snapshot Aggregate(IEnumerable<Session> sessions)
    {
        Session? preferred = null;
        int rank = -1, count = 0;
        double peak = 0;
        foreach (var s in sessions)
        {
            if (!double.IsFinite(s.Volume) || !double.IsFinite(s.Peak)) continue;
            count++;
            peak = Math.Max(peak, Math.Clamp(s.Peak, 0, 1));
            // Prefer an active session over an idle one, then the current default
            // device. Never choose a different session merely because its peak changed.
            int priority = (s.Active ? 2 : 0) + (s.DefaultOutput ? 1 : 0);
            if (priority > rank) { preferred = s; rank = priority; }
        }
        return new(Math.Clamp(preferred?.Volume ?? 0, 0, 1), peak, preferred?.Muted ?? false, count);
    }
    internal Snapshot Read(bool reportProviderFailure=false)
    {
        lock (gate)
        {
            var sessions = new List<Session>();
            try
            {
                Visit((s, preferred) => sessions.Add(new(s.SimpleAudioVolume.Volume,
                    s.AudioMeterInformation.MasterPeakValue, s.SimpleAudioVolume.Mute, preferred,
                    (int)s.State == 1)));
            }
            catch when (!reportProviderFailure) { }
            return Aggregate(sessions);
        }
    }
    internal int Write(double value, Func<bool> allowed)
    {
        if (!double.IsFinite(value)) return 0;
        lock (gate)
        {
            int count = 0;
            try
            {
                if (!allowed()) return 0;
                Visit((s, _) =>
                {
                    if (!allowed()) return;
                    // Setting an app's volume must never alter master volume, device,
                    // other apps, or an explicit Windows mute state.
                    s.SimpleAudioVolume.Volume = (float)Math.Clamp(value, 0, 1);
                    count++;
                });
            }
            catch { }
            return count;
        }
    }
    internal static bool IsFresh(Request request, long now) => now >= request.Created && now - request.Created <= 1500;
    internal static string SelfTest()
    {
        var samples = new[] { new Session(.2, .9, false, false, true), new Session(.65, .1, true, true, true),
            new Session(.1, 0, false, true, false) };
        var result = Aggregate(samples);
        if (result.Volume != .65 || result.Peak != .9 || !result.Muted || result.Count != 3)
            throw new InvalidOperationException("Audio session selection failed.");
        if (Aggregate(Array.Empty<Session>()).Count != 0 || SelectRoute(false, 0) != Route.None ||
            SelectRoute(false, 1) != Route.Windows || SelectRoute(true, 1) != Route.Bridge ||
            SelectRoute(true, 0) != Route.Bridge || SelectRoute(false, 1, true, true) != Route.Direct || SelectRoute(true, 1, true, true) != Route.Bridge || SelectRoute(true, 1, true, false) != Route.Bridge || SelectRoute(false, 1, true, false) != Route.Windows || SelectRoute(false, 1, true, false, false) != Route.None || SelectRoute(false, 1, false, false, false) != Route.None || IsFresh(new(.4, 100), 1601) || !IsFresh(new(.4, 100), 200))
            throw new InvalidOperationException("Audio route or stale-write guard failed.");
        var actual = new SpotifyAudioEngine().Read();
        return $"Native audio selection, mute state, output priority, route switching and stale-write guards passed. Windows Core Audio probe: {actual.Count} Spotify sessions (Spotify not required on CI).";
    }
}

