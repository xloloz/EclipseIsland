using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

// A UI-owned, temporary session. The privileged peer has ONE operation: return CPU
// temperature. It never reads paths, commands, credentials, settings or updater data.
internal sealed class SensorAccessSession : IDisposable
{
    private const string Prefix = "EclipseCpuSensor-";
    private const int MaxPacket = 4096;
    private NamedPipeServerStream? pipe;
    private Process? child;
    private int stopGeneration;
    internal bool Starting { get; private set; }
    internal string Status { get; private set; } = "Not connected";
    internal bool Connected { get { try { return pipe?.IsConnected == true; } catch { return false; } } }
    internal static bool IsElevated()
    {
        try { using var id = WindowsIdentity.GetCurrent(); return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator); }
        catch { return false; }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint pid);
    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint pid);
    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool SetDefaultDllDirectories(uint flags);

    internal static NamedPipeServerStream CreateServer(string name)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new InvalidOperationException("Current user unavailable.");
        var acl = new PipeSecurity();
        acl.SetAccessRuleProtection(true, false);
        acl.SetOwner(user);
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        acl.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl, AccessControlType.Allow));
        // CurrentUserOnly is NOT used: it also rejects a different elevation level.
        return NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 4096, 4096, acl);
    }

    private static ProcessStartInfo LaunchInfo(string name, bool elevate)
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Executable missing.");
        var info = new ProcessStartInfo(exe) { UseShellExecute = elevate, WorkingDirectory = Environment.SystemDirectory };
        if (elevate) info.Verb = "runas";
        info.ArgumentList.Add("--cpu-sensor-helper");
        info.ArgumentList.Add(name);
        info.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return info;
    }

    internal async Task<bool> StartAsync()
    {
        if (Connected) return true;
        if (Starting) return false;
        Starting = true;
        int generation = stopGeneration;
        NamedPipeServerStream? server = null;
        try
        {
            if (!await StopAndWaitAsync(false)) { Status = "Previous sensor helper is stopping. Try again shortly."; return false; }
            if (generation != stopGeneration) return false;
            string name = Prefix + Guid.NewGuid().ToString("N");
            server = CreateServer(name);
            pipe = server;
            Status = "Waiting for Windows permission…";
            // Only invoked from an explicit user click. No scheduled task or permanent service.
            var started = await Task.Run(() => Process.Start(LaunchInfo(name, true)));
            if (started == null) throw new InvalidOperationException("Windows did not return the helper process.");
            child = started;
            if (!ReferenceEquals(pipe, server)) { Status = "Sensor request stopped."; return false; }
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await server.WaitForConnectionAsync(deadline.Token);
            if (!GetNamedPipeClientProcessId(server.SafePipeHandle, out uint pid) || pid != (uint)started.Id)
                throw new UnauthorizedAccessException("Unexpected sensor helper.");
            if (!ReferenceEquals(pipe, server)) return false;
            Status = "CPU sensor helper connected";
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { Status = "Windows permission was declined. Click to try again."; }
        catch (OperationCanceledException) { Status = "Helper did not connect. Use administrator approval for the same Windows account."; }
        catch (Exception) { Status = "CPU helper could not connect; normal monitoring still works."; }
        finally
        {
            Starting = false;
            if (server != null && ReferenceEquals(pipe, server) && !Status.Equals("CPU sensor helper connected", StringComparison.Ordinal)) StopPipe();
        }
        return false;
    }

    internal async Task<TemperatureSensorEngine.Reading?> ReadAsync()
    {
        var server = pipe;
        if (server == null || !Connected) return null;
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            await server.WriteAsync(new byte[] { 1 }, deadline.Token);
            await server.FlushAsync(deadline.Token);
            var response = await ReadPacketAsync(server, deadline.Token);
            if (!ReferenceEquals(pipe, server)) return null;
            Status = "CPU sensor helper connected";
            return response;
        }
        catch
        {
            if (ReferenceEquals(pipe, server)) { StopPipe(); Status = "CPU sensor helper disconnected. Click to reconnect."; }
            return null;
        }
    }

    private static async Task<TemperatureSensorEngine.Reading> ReadPacketAsync(Stream stream, CancellationToken token)
    {
        byte[] sizeBytes = new byte[4];
        await stream.ReadExactlyAsync(sizeBytes, token);
        int size = BitConverter.ToInt32(sizeBytes);
        if (size is <= 0 or > MaxPacket) throw new InvalidDataException("Invalid sensor packet.");
        byte[] packet = new byte[size];
        await stream.ReadExactlyAsync(packet, token);
        var result = JsonSerializer.Deserialize<TemperatureSensorEngine.Reading>(packet) ?? throw new InvalidDataException();
        if (result.Detail == null || result.Detail.Length > 1500) throw new InvalidDataException();
        if (result.Celsius is float c)
        {
            if (!float.IsFinite(c) || c <= 0 || c > 125) throw new InvalidDataException();
            return new(c, $"{c:0} °C", result.Detail + " · permission-approved CPU helper");
        }
        if (result.Display is not ("No reading" or "Unavailable" or "Access denied" or "Driver needed" or "Update driver")) throw new InvalidDataException();
        return new(null, result.Display, result.Detail, result.Display is "Driver needed" or "Update driver");
    }

    private void StopPipe()
    {
        var previous = pipe; pipe = null;
        try { previous?.Dispose(); } catch { }
    }

    internal void Stop()
    {
        stopGeneration++;
        StopPipe();
        Status = "CPU sensor helper stopped";
    }

    // Updater waits for the executable image to be released, rather than forcibly killing an admin process.
    internal async Task<bool> StopAndWaitAsync(bool checkStarting = true)
    {
        if (checkStarting && Starting) return false;
        if (checkStarting) Stop(); else StopPipe();
        var process = child;
        if (process == null) return true;
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await process.WaitForExitAsync(deadline.Token);
            if (ReferenceEquals(child, process)) { child = null; process.Dispose(); }
            return true;
        }
        catch { return false; }
    }

    public void Dispose()
    {
        Stop();
        child?.Dispose(); child = null;
    }

    internal static int Worker(string name, string parent)
    {
        if (!IsElevated() || !name.StartsWith(Prefix, StringComparison.Ordinal) ||
            !Guid.TryParseExact(name.AsSpan(Prefix.Length), "N", out _) ||
            !int.TryParse(parent, out int pid) || pid <= 0) return 2;
        try
        {
            // Avoid resolving driver-access P/Invokes from a user-controlled working directory.
            if (!SetDefaultDllDirectories(0x00000800)) return 3; // LOAD_LIBRARY_SEARCH_SYSTEM32
            ServeAsync(name, pid, TemperatureSensorEngine.ReadCpuOnly).GetAwaiter().GetResult();
            return 0;
        }
        catch { return 3; }
    }

    private static async Task ServeAsync(string name, int expectedParent, Func<TemperatureSensorEngine.Reading> sample)
    {
        // Identification only: the medium-integrity server may not impersonate this elevated client.
        using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        using (var connect = new CancellationTokenSource(TimeSpan.FromSeconds(10))) await client.ConnectAsync(connect.Token);
        if (!GetNamedPipeServerProcessId(client.SafePipeHandle, out uint peer) || peer != (uint)expectedParent) return;
        byte[] command = new byte[1];
        long last = -1;
        for (;;)
        {
            // No background sampling. Idle sessions expire automatically; EOF stops on app exit.
            using var idle = new CancellationTokenSource(TimeSpan.FromMinutes(10));
            if (await client.ReadAsync(command.AsMemory(), idle.Token) != 1 || command[0] != 1) return;
            long now = Environment.TickCount64;
            if (last >= 0 && now - last < 10000) return;
            last = now;
            TemperatureSensorEngine.Reading reading;
            try { reading = sample(); } catch { reading = TemperatureSensorEngine.Unavailable().Cpu; }
            byte[] payload = JsonSerializer.SerializeToUtf8Bytes(reading);
            if (payload.Length > MaxPacket) return;
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await client.WriteAsync(BitConverter.GetBytes(payload.Length), deadline.Token);
            await client.WriteAsync(payload, deadline.Token);
            await client.FlushAsync(deadline.Token);
        }
    }

    internal static string IntegrationTest()
    {
        // The real helper executable is tested without UAC when the Windows runner is elevated.
        // On a limited runner the same protocol is tested with an in-process synthetic peer.
        string name = Prefix + Guid.NewGuid().ToString("N");
        using var server = CreateServer(name);
        bool elevated = IsElevated();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        using var process = elevated ? Process.Start(LaunchInfo(name, false)) : null;
        if (elevated && process == null) throw new InvalidOperationException("Could not launch sensor worker.");
        Task? synthetic = elevated ? null : Task.Run(() => ServeAsync(name, Environment.ProcessId, () => new(62, "62 °C", "Test only")));
        try
        {
            server.WaitForConnectionAsync(deadline.Token).GetAwaiter().GetResult();
            if (!GetNamedPipeClientProcessId(server.SafePipeHandle, out uint peer) || peer != (uint)(process?.Id ?? Environment.ProcessId))
                throw new InvalidOperationException("Client validation failed.");
            server.WriteByte(1);
            server.Flush();
            var result = ReadPacketAsync(server, deadline.Token).GetAwaiter().GetResult();
            if (!elevated && result.Celsius != 62) throw new InvalidOperationException("Protocol validation failed.");
            server.WriteByte(0x7F); // Unsupported request must terminate; never execute arbitrary actions.
            server.Flush();
            if (process != null && (!process.WaitForExit(10000) || process.ExitCode != 0)) throw new InvalidOperationException("Helper did not exit on invalid request.");
            if (synthetic != null) synthetic.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
            return $"Read-only CPU helper protocol, peer identity and exit tests passed ({(elevated ? "real worker process" : "same-process transport test")}); Windows UAC consent and physical CPU remain PC tests.";
        }
        finally
        {
            server.Dispose();
            if (process != null && !process.HasExited) { try { process.Kill(); } catch { } }
        }
    }
}

