using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

// Session-local beta evidence. No extra polling, WMI, uploads, file writes,
// device identity, process names, music data, or credentials are collected here.
internal sealed class BetaDiagnostics
{
    internal enum Activity { Unknown, Desktop, DesktopReduced, Gaming, GamingReduced }
    internal enum Check { NotChecked, Available, NoReading, NeedsPermission, NeedsDriver, Paused, Waiting }
    internal enum Feature { GpuCounters, CpuTemperature, GpuTemperature, PresentFps }
    [Flags] internal enum Vendor { Unknown=0, AMD=1, Intel=2, NVIDIA=4, Qualcomm=8, Other=16 }
    internal sealed record Usage(int Samples, double Seconds, double? AvgCpu, double? PeakCpu, double? AvgRamMb, double? PeakRamMb)
    {
        internal bool Enough => Samples >= 3 && Seconds >= 30;
    }
    private sealed class Bucket
    {
        internal int Count;
        internal double Seconds, CpuSeconds, RamSeconds, MaxCpu, MaxRam;
        internal void Add(double cpu, double ram, double seconds)
        {
            Count++;Seconds+=seconds;CpuSeconds+=cpu*seconds;RamSeconds+=ram*seconds;
            MaxCpu=Math.Max(MaxCpu,cpu);MaxRam=Math.Max(MaxRam,ram);
        }
        internal Usage Get()=>Count==0?new(0,0,null,null,null,null):
            new(Count,Seconds,CpuSeconds/Seconds,MaxCpu,RamSeconds/Seconds,MaxRam);
    }
    private readonly Dictionary<Activity,Bucket> buckets=new();
    private readonly Dictionary<Feature,Check> features=new();
    private Activity previous=Activity.Unknown;
    private long previousMs=-1;
    private Check installation=Check.NotChecked,audio=Check.NotChecked,driver=Check.NotChecked;
    private int renderer=-1,processors=0;
    private ulong memory;
    private Vendor cpu=Vendor.Unknown,gpus=Vendor.Unknown;
    private bool gpuInventoryChecked;
    private double? uiStartupSeconds;
    internal BetaDiagnostics()
    {
        foreach(var value in Enum.GetValues<Activity>())buckets[value]=new Bucket();
        foreach(var value in Enum.GetValues<Feature>())features[value]=Check.NotChecked;
    }

    internal static Vendor IdentifyVendor(string? label)
    {
        if(string.IsNullOrWhiteSpace(label))return Vendor.Unknown;
        string s=label.ToUpperInvariant();
        if(s.Contains("NVIDIA")||s.Contains("GEFORCE")||s.Contains("QUADRO"))return Vendor.NVIDIA;
        if(s.Contains("ADVANCED MICRO DEVICES")||s.Contains("AMD")||s.Contains("RADEON")||s.Contains("RYZEN"))return Vendor.AMD;
        if(s.Contains("INTEL"))return Vendor.Intel;
        if(s.Contains("QUALCOMM")||s.Contains("SNAPDRAGON")||s.Contains("ADRENO"))return Vendor.Qualcomm;
        return Vendor.Other;
    }
    internal void ObserveHardware(string? cpuName,int logical,ulong ram)
    {cpu=IdentifyVendor(cpuName);processors=Math.Max(0,logical);memory=ram;}
    internal void ObserveInventory(string? report)
    {
        // Parse only the explicitly delimited graphics section of existing inventory.
        // Store vendor flags, never raw hardware strings (or disk/network details).
        gpus=Vendor.Unknown;gpuInventoryChecked=true;
        if(string.IsNullOrEmpty(report))return;
        string text=report.Replace("\r\n","\n");
        var section=text.Split("\n\n",StringSplitOptions.None).FirstOrDefault(x=>x.StartsWith("GRAPHICS\n",StringComparison.Ordinal));
        if(section==null)return;
        foreach(string line in section.Split('\n').Skip(1))
            if(line.StartsWith("Name: ",StringComparison.Ordinal))
                gpus|=IdentifyVendor(line.Split(" · ",StringSplitOptions.None)[0].Substring(6));
    }
    internal void ObserveReadiness(bool writable,bool audioPresent,int tier,string driverReadiness)
    {
        installation=writable?Check.Available:Check.NoReading;
        audio=audioPresent?Check.Available:Check.NoReading;
        renderer=Math.Clamp(tier,0,2);
        driver=driverReadiness.StartsWith("PawnIO not detected",StringComparison.Ordinal)||driverReadiness.StartsWith("Update PawnIO",StringComparison.Ordinal)?Check.NeedsDriver:
            driverReadiness.StartsWith("PawnIO ",StringComparison.Ordinal)?Check.Available:Check.NoReading;
    }
    internal void ObserveStartup(double seconds){if(uiStartupSeconds==null&&double.IsFinite(seconds)&&seconds>=0)uiStartupSeconds=seconds;}
    internal void SetFeature(Feature feature,Check value)=>features[feature]=value;
    internal void BreakInterval(){previous=Activity.Unknown;previousMs=-1;}
    internal void Observe(Activity activity,SystemTelemetry.Sample sample,long nowMs)
    {
        double elapsed=previousMs>=0?(nowMs-previousMs)/1000d:0;
        bool comparable=activity!=Activity.Unknown&&activity==previous&&elapsed>=.5&&elapsed<=60;
        previous=activity;previousMs=nowMs;
        if(!comparable||sample.ProcessCpu is not double usage||!double.IsFinite(usage)||usage<0||usage>100||sample.WorkingSet<=0)return;
        buckets[activity].Add(usage,sample.WorkingSet/1048576d,elapsed);
    }
    internal Usage GetUsage(Activity activity)=>buckets[activity].Get();
    internal void ResetUsage(){foreach(var mode in Enum.GetValues<Activity>())buckets[mode]=new Bucket();BreakInterval();}
    private static string VendorLabel(Vendor flags)
    {
        if(flags==Vendor.Unknown)return "Unknown";
        return string.Join(" + ",new[]{Vendor.AMD,Vendor.Intel,Vendor.NVIDIA,Vendor.Qualcomm,Vendor.Other}.Where(v=>(flags&v)!=0).Select(v=>v.ToString()));
    }
    private static string CheckLabel(Check check)=>check switch{
        Check.Available=>"Observed",
        Check.NoReading=>"No reading / review",
        Check.NeedsPermission=>"Permission needed",
        Check.NeedsDriver=>"Optional driver needed",
        Check.Paused=>"Paused",
        Check.Waiting=>"Waiting",
        _=>"Not checked"
    };
    private static string Label(Activity activity)=>activity switch{
        Activity.Desktop=>"Desktop",
        Activity.DesktopReduced=>"Desktop · reduced",
        Activity.Gaming=>"Gaming · normal",
        Activity.GamingReduced=>"Gaming · reduced",
        _=>"Unknown context"
    };
    private static string Number(double number,string format)=>number.ToString(format,CultureInfo.InvariantCulture);
    internal string UsageLine(Activity activity)
    {
        var data=GetUsage(activity);
        if(data.Samples==0)return Label(activity)+": waiting for stable samples";
        string summary=Label(activity)+": CPU "+Number(data.AvgCpu!.Value,"0.00")+"% avg / "+
            Number(data.PeakCpu!.Value,"0.00")+"% peak · RAM "+Number(data.AvgRamMb!.Value,"0")+" MB avg / "+
            Number(data.PeakRamMb!.Value,"0")+" MB peak";
        return summary+" · "+Number(data.Seconds,"0")+"s / "+data.Samples+" intervals"+(data.Enough?"":" (limited sample)");
    }
    internal string Summary(bool monitoring)
    {
        var header=installation==Check.NotChecked?"Compatibility: awaiting setup checks":
            "Installation: "+(installation==Check.Available?"writable":"review")+" · Audio: "+(audio==Check.Available?"available":"no output / review");
        string[] lines={header,"CPU: "+VendorLabel(cpu)+" · GPU: "+(gpuInventoryChecked?VendorLabel(gpus):"awaiting inventory"),
            monitoring?"Local session measurements":"Resource monitoring paused · retained session measurements",
            UsageLine(Activity.Desktop),UsageLine(Activity.DesktopReduced),UsageLine(Activity.Gaming),UsageLine(Activity.GamingReduced)};
        return string.Join("\n",lines);
    }
    internal string Report(Version version,Version windows,bool monitoring)
    {
        var b=new StringBuilder();
        b.AppendLine("ECLIPSE ISLAND · LOCAL BETA DIAGNOSTICS");
        b.AppendLine("Version: "+version+" · Windows build: "+windows);
        b.AppendLine("CPU vendor: "+VendorLabel(cpu)+" · Logical processors: "+(processors>0?processors.ToString(CultureInfo.InvariantCulture):"Unknown"));
        b.AppendLine("GPU vendor(s): "+(gpuInventoryChecked?VendorLabel(gpus):"Not scanned"));
        b.AppendLine("System RAM: "+(memory>0?Number(memory/1073741824d,"0.0")+" GB":"Unknown"));
        b.AppendLine("Permanent/running update target writable: "+CheckLabel(installation));
        b.AppendLine("Active audio output: "+CheckLabel(audio));
        b.AppendLine("Graphics tier: "+(renderer<0?"Not checked":renderer==0?"0 (software)":"Hardware tier "+renderer));
        b.AppendLine("CPU driver registration: "+CheckLabel(driver));
        b.AppendLine("GPU counters: "+CheckLabel(features[Feature.GpuCounters]));
        b.AppendLine("CPU temperature: "+CheckLabel(features[Feature.CpuTemperature]));
        b.AppendLine("GPU temperature: "+CheckLabel(features[Feature.GpuTemperature]));
        b.AppendLine("DirectX presented FPS: "+CheckLabel(features[Feature.PresentFps]));
        b.AppendLine("UI startup after license verification: "+(uiStartupSeconds is double seconds?Number(seconds,"0.00")+"s":"Not recorded"));
        b.AppendLine("Eclipse process usage (CPU % of logical processors available to Eclipse; working-set RAM; no sensor helper or game included):");
        b.AppendLine("Monitoring: "+(monitoring?"on":"paused"));
        foreach(var mode in new[]{Activity.Desktop,Activity.DesktopReduced,Activity.Gaming,Activity.GamingReduced})b.AppendLine(UsageLine(mode));
        b.AppendLine("Measurements are observed session intervals, not stress tests or guaranteed performance. Optional features may be absent or untested. Copying this report does not upload it.");
        return b.ToString();
    }
    // An explicit, typed allowlist; never serialize the raw inventory or the clipboard report.
    internal bool ReadyToShare()
    {
        bool desktop=GetUsage(Activity.Desktop).Enough||GetUsage(Activity.DesktopReduced).Enough;
        bool gaming=GetUsage(Activity.Gaming).Enough||GetUsage(Activity.GamingReduced).Enough;
        return (desktop&&gaming)||new[]{Activity.Desktop,Activity.DesktopReduced,Activity.Gaming,Activity.GamingReduced}
            .Any(m=>GetUsage(m) is var u&&u.Enough&&u.Seconds>=120);
    }
    internal string UploadJson(Version version,Version windows,string reportId,SmartHealthReport? health=null)
    {
        var modes=new[]{Activity.Desktop,Activity.DesktopReduced,Activity.Gaming,Activity.GamingReduced};
        var data=new{
            kind="beta-performance",schemaVersion=1,reportId,version=version.ToString(),
            windowsBuild=windows.ToString(),cpuVendor=cpu.ToString(),logicalProcessors=processors,
            gpuVendors=gpuInventoryChecked?(int)gpus:-1,
            ramGb=memory>0?(double?)Math.Round(memory/1073741824d,1):null,
            installation=installation.ToString(),audio=audio.ToString(),rendererTier=renderer,
            driver=driver.ToString(),gpuCounters=features[Feature.GpuCounters].ToString(),
            cpuTemperature=features[Feature.CpuTemperature].ToString(),gpuTemperature=features[Feature.GpuTemperature].ToString(),
            presentFps=features[Feature.PresentFps].ToString(),startupSeconds=uiStartupSeconds is double seconds?Math.Round(seconds,2):(double?)null,
            modes=modes.Select(m=>{
                var u=GetUsage(m);
                return new{mode=m.ToString(),samples=u.Samples,seconds=Math.Round(u.Seconds,1),
                    avgCpu=u.AvgCpu is double a?Math.Round(a,2):(double?)null,
                    peakCpu=u.PeakCpu is double p?Math.Round(p,2):(double?)null,
                    avgRamMb=u.AvgRamMb is double r?Math.Round(r,1):(double?)null,
                    peakRamMb=u.PeakRamMb is double q?Math.Round(q,1):(double?)null};
            }).ToArray()
        };
        if(health==null)return System.Text.Json.JsonSerializer.Serialize(data);
        var json=System.Text.Json.JsonSerializer.SerializeToNode(data)!.AsObject();
        json["schemaVersion"]=2;
        json["health"]=System.Text.Json.JsonSerializer.SerializeToNode(health);
        return json.ToJsonString();
    }
    internal static string SelfTest()
    {
        var beta=new BetaDiagnostics();
        void Require(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}
        beta.ObserveHardware("AMD Ryzen SECRET_PC_NAME",16,32UL*1024*1024*1024);
        beta.ObserveInventory("PROCESSORS\nName: PRIVATE_CPU\n\nGRAPHICS\nName: Intel graphics · DriverVersion: private\nName: NVIDIA RTX · DriverVersion: private\n\nNETWORK\nName: PRIVATE_NETWORK");
        beta.ObserveReadiness(true,false,2,"PawnIO not detected; optional CPU temperature setup may be needed.");
        beta.SetFeature(Feature.GpuCounters,Check.Available);beta.SetFeature(Feature.CpuTemperature,Check.NeedsDriver);
        SystemTelemetry.Sample Sample(double? cpu,double ram)=>new(null,cpu,(long)(ram*1048576),32UL*1024*1024*1024,16UL*1024*1024*1024);
        beta.Observe(Activity.Desktop,Sample(null,100),0);
        beta.Observe(Activity.Desktop,Sample(2,100),10000);
        beta.Observe(Activity.Desktop,Sample(4,200),30000);
        beta.Observe(Activity.Desktop,Sample(1,120),45000);
        var desktop=beta.GetUsage(Activity.Desktop);
        Require(desktop.Enough&&desktop.Samples==3&&Math.Abs(desktop.AvgCpu!.Value-(115d/45))<.001&&desktop.PeakRamMb==200,"Weighted session stats incorrect.");
        beta.Observe(Activity.GamingReduced,Sample(99,9999),60000); // mixed interval discarded
        beta.Observe(Activity.GamingReduced,Sample(.5,90),75000);
        beta.Observe(Activity.GamingReduced,Sample(.6,95),150000); // long gap discarded
        beta.Observe(Activity.GamingReduced,Sample(null,95),165000); // unknown sample discarded
        Require(beta.GetUsage(Activity.GamingReduced).Samples==1&&beta.GetUsage(Activity.GamingReduced).PeakCpu==.5,"Mode/invalid interval isolation failed.");
        beta.BreakInterval();beta.Observe(Activity.GamingReduced,Sample(80,100),180000);
        Require(beta.GetUsage(Activity.GamingReduced).Samples==1,"Pause baseline not reset.");
        string report=beta.Report(new Version(6,1,8,35),new Version(10,0,26100),true);
        Require(report.Contains("AMD")&&report.Contains("Intel + NVIDIA")&&report.Contains("GPU counters: Observed")&&report.Contains("CPU temperature: Optional driver needed")&&report.Contains("limited sample")&&!report.Contains("PRIVATE")&&!report.Contains("SECRET"),"Report privacy or status failed.");
        beta.ResetUsage();Require(beta.GetUsage(Activity.Desktop).Samples==0&&beta.GetUsage(Activity.GamingReduced).Samples==0,"Reset failed.");
        // Real Windows telemetry smoke test; hardware variety is covered by
        // actual tester exports, not claimed from simulated vendor fixtures.
        var sampler=new SystemTelemetry();sampler.Read();System.Threading.Thread.Sleep(200);var real=sampler.Read();
        Require(real.ProcessCpu is double actual&&actual>=0&&actual<=100&&real.WorkingSet>0,"Live process telemetry unavailable.");
        return "Beta diagnostics: AMD/Intel/NVIDIA category fixtures, weighted usage, gaming transitions, pause and invalid interval guards, reset, report privacy, optional statuses, and real Windows process telemetry passed.";
    }
}

