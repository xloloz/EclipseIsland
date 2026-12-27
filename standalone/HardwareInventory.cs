using System;
using System.Management;
using System.Collections.Generic;
using System.Linq;

internal static class HardwareInventory
{
    internal static string Scan()
    {
        var sections=new List<string>();
        void Query(string title,string type,params string[] fields)
        {
            var rows=new List<string>();
            try
            {
                using var search=new ManagementObjectSearcher("root\\CIMV2","SELECT "+string.Join(",",fields)+" FROM "+type);
                search.Options.Timeout=TimeSpan.FromSeconds(3);
                search.Options.ReturnImmediately=true;
                using var results=search.Get();
                foreach(ManagementObject item in results)
                {
                    using(item)
                    {
                        var values=new List<string>();
                        foreach(var field in fields)
                        {
                            var value=Convert.ToString(item[field])?.Trim();
                            if(!string.IsNullOrWhiteSpace(value)) values.Add(field+": "+value);
                        }
                        if(values.Count>0)rows.Add(string.Join(" · ",values));
                    }
                    if(rows.Count>=24)break;
                }
                sections.Add(title+"\n"+(rows.Count==0?"Not detected or not exposed":string.Join("\n",rows)));
            }
            catch { sections.Add(title+"\nUnavailable through Windows inventory"); }
        }
        Query("PROCESSORS","Win32_Processor","Name","Manufacturer","NumberOfCores","NumberOfLogicalProcessors");
        Query("GRAPHICS","Win32_VideoController","Name","DriverVersion");
        Query("MOTHERBOARD","Win32_BaseBoard","Manufacturer","Product");
        Query("MEMORY MODULES (capacity in bytes)","Win32_PhysicalMemory","Manufacturer","Capacity","ConfiguredClockSpeed","SMBIOSMemoryType");
        Query("STORAGE (size in bytes)","Win32_DiskDrive","Model","InterfaceType","Size");
        Query("NETWORK","Win32_NetworkAdapter","Name","AdapterType","PhysicalAdapter");
        Query("BATTERY","Win32_Battery","Name","EstimatedChargeRemaining");
        Query("DISPLAYS","Win32_DesktopMonitor","Name","ScreenWidth","ScreenHeight");
        Query("COOLING","Win32_Fan","Name","Status");
        Query("POWER SUPPLY","Win32_PowerSupply","Name","Status");
        Query("WINDOWS","Win32_OperatingSystem","Caption","Version","OSArchitecture");
        return string.Join("\n\n",sections);
    }
}
