using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

// Temporary UAC-approved DirectX ETW reader. Fixed game PID and runtime
// identity; protocol accepts only "sample" or EOF. No input injection, file
// access on request, network, configuration changes or arbitrary command.
internal sealed class FpsAccessSession : IDisposable
{
    private const string Prefix="EclipseFpsSensor-";
    private NamedPipeServerStream? pipe;
    private Process? child;
    private int generation;
    internal bool Starting {get;private set;}
    internal int Target {get;private set;}
    internal bool Connected {get {try{return pipe?.IsConnected==true;}catch{return false;}}}
    internal string Status {get;private set;}="Not connected";
    internal async Task<bool> StartAsync(GameProfilesEngine.Target target)
    {
        if(Connected&&Target==target.Pid)return true;
        if(Starting||target.Pid<=0||target.StartTicks<=0)return false;
        Starting=true;
        int request=generation;
        NamedPipeServerStream? server=null;
        try
        {
            if(!await WaitAsync(false))return false;
            if(request!=generation)return false;
            string name=Prefix+Guid.NewGuid().ToString("N");
            server=SensorAccessSession.CreateServer(name);pipe=server;Target=target.Pid;
            var info=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=true,Verb="runas",WorkingDirectory=Environment.SystemDirectory};
            foreach(var arg in new[]{"--fps-sensor-helper",name,Environment.ProcessId.ToString(),target.Pid.ToString(),target.StartTicks.ToString()})info.ArgumentList.Add(arg);
            Status="Waiting for Windows permission…";
            child=await Task.Run(()=>Process.Start(info));
            if(child==null||!ReferenceEquals(pipe,server))return false;
            using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await server.WaitForConnectionAsync(deadline.Token);
            if(!SensorAccessSession.GetNamedPipeClientProcessId(server.SafePipeHandle,out uint peer)||peer!=(uint)child.Id)
                throw new UnauthorizedAccessException("Unexpected helper.");
            if(!ReferenceEquals(pipe,server))return false;
            Status="FPS permission approved";return true;
        }
        catch(Win32Exception ex) when(ex.NativeErrorCode==1223){Status="Windows permission declined.";}
        catch{Status="FPS helper could not connect. Use the same Windows account and keep security enabled.";}
        finally{Starting=false;if(server!=null&&ReferenceEquals(pipe,server)&&Status!="FPS permission approved")ClosePipe();}
        return false;
    }
    internal async Task<NativeFrameCapture.Reading?> ReadAsync()
    {
        var server=pipe;if(server==null||!Connected)return null;
        try{
            using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(4));
            await server.WriteAsync(new byte[]{1},deadline.Token);await server.FlushAsync(deadline.Token);
            byte[] header=new byte[4];await server.ReadExactlyAsync(header,deadline.Token);
            int count=BitConverter.ToInt32(header);if(count<=0||count>1024)throw new InvalidDataException();
            byte[] bytes=new byte[count];await server.ReadExactlyAsync(bytes,deadline.Token);
            var result=JsonSerializer.Deserialize<NativeFrameCapture.Reading>(bytes);
            if(result==null||result.Status==null||result.Status.Length>100||
                (result.Fps is double fps&&(!double.IsFinite(fps)||fps<0||fps>10000))||
                (result.FrameMs is double ms&&(!double.IsFinite(ms)||ms<0||ms>10000)))throw new InvalidDataException();
            return ReferenceEquals(pipe,server)?result:null;
        }catch{if(ReferenceEquals(pipe,server)){ClosePipe();Status="FPS helper disconnected.";}return null;}
    }
    private void ClosePipe(){var old=pipe;pipe=null;Target=0;try{old?.Dispose();}catch{}}
    internal void Stop(){generation++;ClosePipe();Status="FPS helper stopped";}
    internal async Task<bool> WaitAsync(bool cancel=true)
    {
        if(cancel&&Starting)return false;
        if(cancel)Stop();else ClosePipe();
        var proc=child;if(proc==null)return true;
        try{using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(15));await proc.WaitForExitAsync(timeout.Token);
            if(ReferenceEquals(child,proc)){child=null;proc.Dispose();}return true;}
        catch{return false;}
    }
    public void Dispose(){Stop();child?.Dispose();child=null;}
    internal static int Worker(string name,string parent,string game,string start)
    {
        if(!SensorAccessSession.IsElevated()||!name.StartsWith(Prefix,StringComparison.Ordinal)||!Guid.TryParseExact(name.AsSpan(Prefix.Length),"N",out _)||
            !int.TryParse(parent,out int parentPid)||parentPid<=0||!int.TryParse(game,out int gamePid)||gamePid<=0||!long.TryParse(start,out long ticks)||ticks<=0)return 2;
        try
        {
            if(!SensorAccessSession.SetDefaultDllDirectories(0x00000800))return 3;
            using var target=Process.GetProcessById(gamePid);
            using var requester=Process.GetProcessById(parentPid);
            using var self=Process.GetCurrentProcess();
            if(target.SessionId!=self.SessionId||requester.SessionId!=self.SessionId||target.StartTime.ToUniversalTime().Ticks!=ticks)return 2;
            ServeAsync(name,parentPid,target).GetAwaiter().GetResult();return 0;
        }
        catch{return 3;}
    }
    private static async Task ServeAsync(string name,int parentPid,Process target)
    {
        using var client=new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous,TokenImpersonationLevel.Identification);
        using(var connect=new CancellationTokenSource(TimeSpan.FromSeconds(10)))await client.ConnectAsync(connect.Token);
        if(!SensorAccessSession.GetNamedPipeServerProcessId(client.SafePipeHandle,out uint peer)||peer!=(uint)parentPid)return;
        using var capture=new NativeFrameCapture();
        byte[] command=new byte[1];long last=Environment.TickCount64-1000;
        while(!target.HasExited)
        {
            using var idle=new CancellationTokenSource(TimeSpan.FromSeconds(15));
            if(await client.ReadAsync(command.AsMemory(),idle.Token)!=1||command[0]!=1)return;
            long now=Environment.TickCount64;if(now-last<300)return;last=now;
            capture.SetTarget(target.Id);var reading=capture.Read();
            byte[] bytes=JsonSerializer.SerializeToUtf8Bytes(reading);
            if(bytes.Length>1024)return;
            using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(4));
            await client.WriteAsync(BitConverter.GetBytes(bytes.Length),deadline.Token);await client.WriteAsync(bytes,deadline.Token);await client.FlushAsync(deadline.Token);
        }
    }
}
