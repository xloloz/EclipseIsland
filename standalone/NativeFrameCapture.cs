using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.Tracing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;

// Read DXGI Present calls through Windows ETW. No injection, hooks, external
// capture executable, log files, screenshots, network or security setting changes.
// Counts successful submissions from one process and one swap chain, NOT scanout FPS.
internal sealed class NativeFrameCapture : IDisposable
{
    private static readonly Guid DxgiProvider = new("ca11c036-0102-4a2d-a6ad-f03cfed5d3c9");
    private const int PresentStart = 42, PresentStop = 43;
    internal sealed record Reading(double? Fps, double? FrameMs, string Status);
    private readonly object gate = new();
    private CaptureRun? active;
    private int? target;
    private long retryAfter;
    private string lastStatus = "No active game";
    private bool disposed;

    internal void SetTarget(int? pid)
    {
        lock (gate)
        {
            if (disposed) return;
            if (pid <= 0) pid = null;
            if (target != pid)
            {
                target = pid;
                retryAfter = 0;
                lastStatus = pid.HasValue ? "Starting capture" : "No active game";
                active?.RequestStop();
            }
            if (!target.HasValue || active != null || Environment.TickCount64 < retryAfter) return;
            var run = new CaptureRun(target.Value, DxgiProvider, "EclipseIsland.DirectXFrames");
            active = run;
            lastStatus = "Starting capture";
            run.Start();
            _ = run.Completion.ContinueWith(_ =>
            {
                lock (gate)
                {
                    if (active != run) return;
                    active = null;
                    if (target == run.Pid)
                    {
                        lastStatus = run.Status;
                        // A deliberate stop must not delay reopening the Gaming tab.
                        retryAfter = run.Stopping ? 0 : Environment.TickCount64 + 30000;
                    }
                }
            }, TaskScheduler.Default);
        }
    }

    internal Reading Read()
    {
        lock (gate)
        {
            if (!target.HasValue) return new(null, null, lastStatus);
            if (active == null || active.Pid != target || active.Stopping)
                return new(null, null, lastStatus);
            return active.Read();
        }
    }

    public void Dispose()
    {
        CaptureRun? run;
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            target = null;
            run = active;
            run?.RequestStop();
        }
        // Exit is rare; allow our session to stop before the app process exits.
        if (run != null) try { run.Completion.Wait(2000); } catch { }
    }

    // ETW callbacks are serial on a single processing thread. Keep just bounded
    // successful-present timestamps; never retain an ETW event or pointer.
    private sealed class FrameAccumulator
    {
        private sealed record Pending(ulong Chain, double Time);
        private sealed class Stream
        {
            internal readonly Queue<double> Starts = new();
            internal long LastArrival;
            internal double LastStart;
        }
        private readonly object gate = new();
        private readonly Dictionary<int, Pending> pending = new();
        private readonly Dictionary<ulong, Stream> streams = new();
        private const double WindowMs = 1250;
        private const long FreshMs = 4000;
        private const int MaxSamples = 4096, MaxStreams = 16, MaxThreads = 128;

        internal void Begin(int thread, ulong chain, uint flags, double time)
        {
            lock (gate)
            {
                pending.Remove(thread);
                // TEST and DO_NOT_SEQUENCE are not reliably frame submissions.
                if (thread <= 0 || chain == 0 || (flags & 3) != 0 || !double.IsFinite(time)) return;
                if (pending.Count >= MaxThreads) return;
                pending[thread] = new(chain, time);
            }
        }

        internal void End(int thread, uint result, double time, long arrival)
        {
            lock (gate)
            {
                if (!pending.Remove(thread, out var start) || result != 0 ||
                    !double.IsFinite(time) || time < start.Time || time - start.Time > FreshMs) return;
                if (!streams.TryGetValue(start.Chain, out var stream))
                {
                    if (streams.Count >= MaxStreams)
                    {
                        var oldest = streams.OrderBy(x => x.Value.LastArrival).First().Key;
                        streams.Remove(oldest);
                    }
                    streams[start.Chain] = stream = new Stream();
                }
                var samples = stream.Starts;
                if (arrival - stream.LastArrival > FreshMs) samples.Clear();
                if (samples.Count > 0 && start.Time <= stream.LastStart) return;
                samples.Enqueue(start.Time);
                while (samples.Count > MaxSamples || start.Time - samples.Peek() > WindowMs) samples.Dequeue();
                stream.LastArrival = arrival;
                stream.LastStart = start.Time;
            }
        }

        internal Reading Sample(long now)
        {
            lock (gate)
            {
                var best = streams.Values.Where(s => now >= s.LastArrival && now - s.LastArrival <= FreshMs &&
                        s.Starts.Count >= 5 && s.LastStart - s.Starts.Peek() >= 200)
                    .OrderByDescending(s => s.Starts.Count).ThenByDescending(s => s.LastArrival).FirstOrDefault();
                if (best == null) return new(null, null, "Waiting for game frames");
                double ms = (best.LastStart - best.Starts.Peek()) / (best.Starts.Count - 1);
                double fps = 1000 / ms;
                return double.IsFinite(fps) && fps is > 0 and <= 10000
                    ? new(fps, ms, "DirectX present submissions")
                    : new(null, null, "Invalid frame interval");
            }
        }
    }

    private sealed class CaptureRun
    {
        internal int Pid { get; }
        private readonly Guid provider;
        private readonly string name;
        private readonly CancellationTokenSource stop = new();
        private readonly FrameAccumulator frames = new();
        private readonly byte[] buffer = new byte[12];
        private string status = "Starting capture";
        internal string Status => Volatile.Read(ref status);
        private int stopRequested;
        private long captureStarted;
        internal bool Stopping => Volatile.Read(ref stopRequested) != 0;
        internal Task Completion { get; private set; } = Task.CompletedTask;
        internal CaptureRun(int pid, Guid provider, string name)
        {
            Pid = pid;
            this.provider = provider;
            this.name = name;
        }
        internal void Start() => Completion = Task.Factory.StartNew(Run, CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default);
        internal void RequestStop()
        {
            // Cancellation registrations may call native ETW APIs; never do so on WPF's dispatcher.
            if (Interlocked.Exchange(ref stopRequested, 1) == 0) _ = Task.Run(() => { try { stop.Cancel(); } catch { } });
        }
        internal Reading Read()
        {
            string current = Status;
            if (current != "Capturing") return new(null, null, current);
            long now = Environment.TickCount64;
            var sample = frames.Sample(now);
            return sample.Fps == null && now - Interlocked.Read(ref captureStarted) >= 7000
                ? new(null, null, "No DirectX frames") : sample;
        }

        private void OnEvent(TraceEvent data)
        {
            if (Stopping || data.ProviderGuid != provider || data.ProcessID != Pid || data.Version != 0) return;
            try
            {
                int id = (int)data.ID;
                if (id == PresentStart)
                {
                    int pointer = data.PointerSize;
                    if ((pointer != 4 && pointer != 8) || data.EventDataLength < pointer + 4) return;
                    data.EventData(buffer, 0, 0, pointer + 4);
                    ulong chain = pointer == 8 ? BinaryPrimitives.ReadUInt64LittleEndian(buffer) :
                        BinaryPrimitives.ReadUInt32LittleEndian(buffer);
                    uint flags = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(pointer, 4));
                    frames.Begin(data.ThreadID, chain, flags, data.TimeStampRelativeMSec);
                }
                else if (id == PresentStop && data.EventDataLength >= 4)
                {
                    data.EventData(buffer, 0, 0, 4);
                    frames.End(data.ThreadID, BinaryPrimitives.ReadUInt32LittleEndian(buffer),
                        data.TimeStampRelativeMSec, Environment.TickCount64);
                }
            }
            catch { /* An unfamiliar or malformed payload never becomes an FPS reading. */ }
        }

        private void Run()
        {
            try
            {
                if (Stopping) return;
                using var session = new TraceEventSession(name);
                session.StopOnDispose = true;
                using var registration = stop.Token.Register(() => { try { session.Stop(); } catch { } });
                if (Stopping) return;
                session.EnableProvider(provider, TraceEventLevel.Verbose, ulong.MaxValue,
                    new TraceEventProviderOptions
                    {
                        ProcessIDFilter = new[] { Pid },
                        EventIDsToEnable = new[] { PresentStart, PresentStop }
                    });
                if (Stopping) { session.Stop(); return; }
                var source = session.Source;
                source.AllEvents += OnEvent;
                Interlocked.Exchange(ref captureStarted, Environment.TickCount64);
                Volatile.Write(ref status, "Capturing");
                source.Process();
                Volatile.Write(ref status, Stopping ? "Stopped" : "Trace ended");
            }
            catch (Exception ex)
            {
                bool denied = ex is UnauthorizedAccessException ||
                    ex is Win32Exception { NativeErrorCode: 5 } || (ex.HResult & 0xffff) == 5;
                Volatile.Write(ref status, Stopping ? "Stopped" : denied ? "ETW access denied" : "Frame capture unavailable");
            }
        }
    }

    internal static void SelfTest()
    {
        var f = new FrameAccumulator();
        for (int i = 0; i < 100; i++)
        {
            f.Begin(11, 100, 0, i * 10); f.End(11, 0, i * 10 + 1, 1000);
            // Rejected test/failed calls must not become frames.
            f.Begin(12, 200, 1, i * 2); f.End(12, 0, i * 2 + 1, 1000);
            f.Begin(13, 300, 0, i * 2); f.End(13, 0x887a0001, i * 2 + 1, 1000);
        }
        for (int i = 0; i < 30; i++) { f.Begin(14, 400, 0, i * 20); f.End(14, 0, i * 20 + 1, 1000); }
        var result = f.Sample(1000);
        if (result.Fps is not double fps || Math.Abs(fps - 100) > .001 ||
            result.FrameMs is not double ms || Math.Abs(ms - 10) > .001 ||
            f.Sample(6000).Fps != null || new FrameAccumulator().Sample(0).Fps != null)
            throw new InvalidOperationException("Native FPS calculation, stream isolation or freshness self-test failed.");
    }

    // This provider exists only in the explicit Windows CI test. Its real ETW
    // events exercise the same ID/PID filtering, binary decoder and stop path
    // with a known stream, without exposing synthetic readings in the app.
    [EventSource(Name = "EclipseIsland-FrameCaptureSelfTest")]
    private sealed class TestEventSource : EventSource
    {
        [Event(PresentStart, Level = EventLevel.Informational)]
        public void Present(long swapChain, int flags) => WriteEvent(PresentStart, swapChain, flags);
        [Event(PresentStop, Level = EventLevel.Informational)]
        public void Presented(int result) => WriteEvent(PresentStop, result);
    }

    internal static string IntegrationTest()
    {
        SelfTest();
        using var test = new TestEventSource();
        var run = new CaptureRun(Environment.ProcessId, test.Guid, "EclipseIsland.FrameTest." + Guid.NewGuid().ToString("N"));
        run.Start();
        try
        {
            long deadline = Environment.TickCount64 + 10000;
            while (!test.IsEnabled() && Environment.TickCount64 < deadline && !run.Completion.IsCompleted)
                Thread.Sleep(25);
            if (!test.IsEnabled()) throw new InvalidOperationException("ETW test provider could not start: " + run.Status);
            for (int i = 0; i < 100; i++)
            {
                test.Present(7L, 0);
                test.Presented(0);
                Thread.Sleep(10);
            }
            deadline = Environment.TickCount64 + 6000;
            Reading reading;
            do
            {
                reading = run.Read();
                if (reading.Fps.HasValue) break;
                Thread.Sleep(50);
            } while (!run.Completion.IsCompleted && Environment.TickCount64 < deadline);
            if (reading.Fps is not double fps || fps <= 0 || fps > 250)
                throw new InvalidOperationException("No valid frames received through real ETW: " + reading.Status);
            return $"Native ETW transport and real-time frame decoding passed ({fps:0.0} test submissions/s). Real game/DirectX capture still requires PC testing.";
        }
        finally
        {
            run.RequestStop();
            if (!run.Completion.Wait(5000))
                throw new InvalidOperationException("Native ETW session did not stop within five seconds.");
        }
    }
}
