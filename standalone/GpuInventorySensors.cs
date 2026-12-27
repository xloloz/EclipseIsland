using System;
using System.Management;
using System.Collections.Generic;
using System.Linq;

internal static class GpuInventorySensors
{
    internal record Reading(double? BusiestEnginePercent,double? DedicatedGb,double? SharedGb);
    internal record AdapterReading(string Id,double? EnginePercent,double? DedicatedGb,double? SharedGb);
    private static readonly object Gate=new();
    private static long lastRead=-10000;
    private static Reading cached=new(null,null,null);
    private static AdapterReading[] adapters=Array.Empty<AdapterReading>();
    internal static AdapterReading[] ReadAdapters(){lock(Gate){Read();return (AdapterReading[])adapters.Clone();}}
    internal static Reading Read(){lock(Gate){if(Environment.TickCount64-lastRead<10000)return cached;cached=Collect();lastRead=Environment.TickCount64;return cached;}}
    private static Reading Collect()
    {
        var perEngine=new Dictionary<string,double>(StringComparer.OrdinalIgnoreCase);
        var perMemory=new Dictionary<string,(double? Dedicated,double? Shared)>(StringComparer.OrdinalIgnoreCase);
        double? load=null, memory=null, shared=null;
        try
        {
            var engines=perEngine;
            using var query=new ManagementObjectSearcher("SELECT Name,UtilizationPercentage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine");
            query.Options.Timeout=TimeSpan.FromSeconds(3);
            using var results=query.Get();
            foreach(ManagementObject row in results)
            {
                using(row)
                {
                    string name=Convert.ToString(row["Name"])??"";
                    int pos=name.IndexOf("luid_",StringComparison.OrdinalIgnoreCase);
                    if(pos<0||row["UtilizationPercentage"]==null)continue;
                    string key=name.Substring(pos);
                    double value=Convert.ToDouble(row["UtilizationPercentage"]);
                    if(!double.IsFinite(value)||value<0||value>100)continue;
                    engines[key]=engines.TryGetValue(key,out double prior)?prior+value:value;
                }
            }
            if(engines.Count>0)load=Math.Clamp(engines.Values.Max(),0,100);
        }
        catch{}
        try
        {
            using var query=new ManagementObjectSearcher("SELECT Name,DedicatedUsage,SharedUsage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUAdapterMemory");
            query.Options.Timeout=TimeSpan.FromSeconds(3);
            using var results=query.Get();
            double bytes=0,sharedBytes=0;bool found=false,sharedFound=false;
            foreach(ManagementObject row in results)
            {
                using(row)
                {
                    string name=Convert.ToString(row["Name"])??"";
                    if(!name.StartsWith("luid_",StringComparison.OrdinalIgnoreCase))continue;
                    double? d=null,s=null;
                    if(row["DedicatedUsage"]!=null){double value=Convert.ToDouble(row["DedicatedUsage"]);if(double.IsFinite(value)&&value>=0){bytes+=value;found=true;d=value/1073741824.0;}}
                    if(row["SharedUsage"]!=null){double value=Convert.ToDouble(row["SharedUsage"]);if(double.IsFinite(value)&&value>=0){sharedBytes+=value;sharedFound=true;s=value/1073741824.0;}}
                    perMemory[name]=(d,s);
                }
            }
            if(found)memory=bytes/1073741824.0;
            if(sharedFound)shared=sharedBytes/1073741824.0;
        }
        catch{}
        string AdapterId(string key){int i=key.IndexOf("_eng_",StringComparison.OrdinalIgnoreCase);return i<0?key:key.Substring(0,i);}
        var loads=perEngine.GroupBy(x=>AdapterId(x.Key),StringComparer.OrdinalIgnoreCase).ToDictionary(g=>g.Key,g=>Math.Clamp(g.Max(x=>x.Value),0,100),StringComparer.OrdinalIgnoreCase);
        adapters=loads.Keys.Union(perMemory.Keys,StringComparer.OrdinalIgnoreCase).OrderBy(x=>x).Select(id=>new AdapterReading(id,loads.TryGetValue(id,out var l)?l:null,perMemory.TryGetValue(id,out var m)?m.Dedicated:null,perMemory.TryGetValue(id,out var s)?s.Shared:null)).ToArray();
        return new(load,memory,shared);
    }
}
