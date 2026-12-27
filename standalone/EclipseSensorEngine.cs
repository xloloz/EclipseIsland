using System;
using System.Runtime.InteropServices;

internal static class EclipseSensorEngine
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, Load;
        public ulong Total, Available, TotalPage, AvailablePage, TotalVirtual, AvailableVirtual, Extended;
    }
    [DllImport("kernel32.dll", SetLastError=true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
    [DllImport("kernel32.dll", SetLastError=true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    internal record Snapshot(double? CpuPercent, double? FreeRamGb, double? RamPercent);
    private static readonly object Gate = new();
    private static long lastIdle, lastKernel, lastUser, lastTick;
    private static bool initialized;
    private static Snapshot cached = new(null,null,null);
    internal static Snapshot Read()
    {
        lock(Gate)
        {
            long now=Environment.TickCount64;
            if(initialized && now-lastTick<1000) return cached;
            double? cpu=null, free=null, load=null;
            var m=new MemoryStatus{Length=(uint)Marshal.SizeOf<MemoryStatus>()};
            if(GlobalMemoryStatusEx(ref m) && m.Total>0 && m.Available<=m.Total)
            {
                free=m.Available/1073741824.0;
                load=100.0*(1.0-(double)m.Available/m.Total);
            }
            if(GetSystemTimes(out long i,out long k,out long u))
            {
                if(initialized && i>=lastIdle && k>=lastKernel && u>=lastUser)
                {
                    long total=(k-lastKernel)+(u-lastUser);
                    long idle=i-lastIdle;
                    if(total>0 && idle<=total) cpu=100.0*(total-idle)/total;
                }
                lastIdle=i;lastKernel=k;lastUser=u;initialized=true;
            }
            else initialized=false;
            lastTick=now;
            return cached=new(cpu,free,load);
        }
    }
}
