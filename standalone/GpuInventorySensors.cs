using System;
using System.Management;
using System.Collections.Generic;
using System.Linq;

internal static class GpuInventorySensors
{
    internal record Reading(double? BusiestEnginePercent,double? DedicatedGb,double? SharedGb);
    internal static Reading Read()
    {
        double? load=null, memory=null, shared=null;
        try
        {
            var engines=new Dictionary<string,double>(StringComparer.OrdinalIgnoreCase);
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
                    if(row["DedicatedUsage"]!=null){double value=Convert.ToDouble(row["DedicatedUsage"]);if(double.IsFinite(value)&&value>=0){bytes+=value;found=true;}}
                    if(row["SharedUsage"]!=null){double value=Convert.ToDouble(row["SharedUsage"]);if(double.IsFinite(value)&&value>=0){sharedBytes+=value;sharedFound=true;}}
                }
            }
            if(found)memory=bytes/1073741824.0;
            if(sharedFound)shared=sharedBytes/1073741824.0;
        }
        catch{}
        return new(load,memory,shared);
    }
}
