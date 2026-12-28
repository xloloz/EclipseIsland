using System;
using System.Net.Http;
using System.Windows;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

internal static class BetaLicenseClock
{
    internal const int MaxOnlineSkewSeconds = 120;
    internal const string SyncHelp = "Windows time differs from the license server. Open Date & time, enable Set time automatically, click Sync now, then verify again.";
    // Only call with time received over the authenticated licensing connection.
    internal static long OnlineNow(long local, long? server)
    {
        if (server is not long utc) throw new LicenseFeedback("License server time was unavailable. Retry online.");
        if (Math.Abs((decimal)local - utc) > MaxOnlineSkewSeconds) throw new LicenseFeedback(SyncHelp);
        return utc;
    }
    internal static long EnforcementNow(long local, long verifiedServer, long elapsedSeconds)
        => verifiedServer > 0 ? Math.Max(local, verifiedServer + Math.Max(0, elapsedSeconds)) : local;
    internal static bool CacheSafe(long local, long server, long issued) => local >= server && local >= issued;
    internal static bool ValidPeriod(long issued, long expires, long now)
        => issued > 0 && expires > issued && expires - issued <= 86400 && issued <= now && expires > now;
    internal static string Error(Exception ex)
    {
        if (ex is LicenseFeedback known) return known.Message;
        if (ex is HttpRequestException http)
        {
            if (http.HttpRequestError == HttpRequestError.SecureConnectionError)
                return "Secure connection failed. Check Windows date and time, then retry. Eclipse never bypasses TLS checks.";
            return http.StatusCode switch {
                System.Net.HttpStatusCode.Forbidden => "License denied: expired, revoked, already linked to a different PC, or incorrect key. Contact your beta administrator.",
                System.Net.HttpStatusCode.TooManyRequests => "Too many activation requests. Wait a minute, then retry.",
                System.Net.HttpStatusCode.BadRequest => "License request rejected. Verify the key and device identity.",
                _ => http.StatusCode.HasValue ? "License service unavailable (HTTP " + (int)http.StatusCode.Value + "). Retry later." : "Cannot reach the licensing service. Check your internet connection."
            };
        }
        if (ex is System.Threading.Tasks.TaskCanceledException) return "License verification timed out. Check your connection and retry.";
        if (ex is System.Security.Cryptography.CryptographicException) return "Secure license or device key could not be read. Verify from the same Windows account and contact support if needed.";
        return "License verification failed. Retry online or contact your beta administrator.";
    }
    internal static void OpenTimeSettings() => Process.Start(new ProcessStartInfo("ms-settings:dateandtime"){ UseShellExecute=true });
}
internal sealed class LicenseFeedback : InvalidOperationException
{
    internal LicenseFeedback(string safeMessage) : base(safeMessage) {}
}

// A deliberately hidden island is not resurrected by a game ending.
// Manual show/hide during an auto-hide session cancels automatic restoration.
internal sealed class GamingVisibility
{
    internal enum Effect { None, Hide, Restore }
    internal bool Engaged { get; private set; }
    private bool autoHidden, manualOverride;
    internal Effect Update(bool enabled, bool known, bool running, int screens, bool visible)
    {
        if (!known && enabled) return Effect.None;
        bool shouldHide = enabled && known && running && screens == 1;
        if (shouldHide == Engaged) return Effect.None;
        Engaged = shouldHide;
        if (shouldHide)
        {
            manualOverride = false;
            autoHidden = visible;
            return visible ? Effect.Hide : Effect.None;
        }
        bool restore = autoHidden && !manualOverride && !visible;
        autoHidden = manualOverride = false;
        return restore ? Effect.Restore : Effect.None;
    }
    internal void ManualVisibility() { if (Engaged) { manualOverride = true; autoHidden = false; } }
    internal static bool UseSecondMonitor(bool enabled, bool running, int screens) => enabled && running && screens > 1;
}
internal static class GameMonitorPosition
{
    [DllImport("user32.dll", SetLastError=true)]
    private static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int cx,int cy,uint flags);
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd,out RectNative rect);
    [StructLayout(LayoutKind.Sequential)] private struct RectNative { public int Left,Top,Right,Bottom; }
    internal static bool MoveOffGame(Window window, int pid)
    {
        try
        {
            using var game=Process.GetProcessById(pid);
            if(game.MainWindowHandle==IntPtr.Zero)return false;
            var hwnd=new WindowInteropHelper(window).Handle;
            if(hwnd==IntPtr.Zero)return false;
            var gameScreen=Forms.Screen.FromHandle(game.MainWindowHandle);
            if(Forms.Screen.FromHandle(hwnd).DeviceName!=gameScreen.DeviceName)return false;
            var other=Forms.Screen.AllScreens.FirstOrDefault(s=>s.DeviceName!=gameScreen.DeviceName);
            if(other==null||!GetWindowRect(hwnd,out var rect))return false;
            var area=other.WorkingArea;
            return SetWindowPos(hwnd,IntPtr.Zero,area.Left+(area.Width-(rect.Right-rect.Left))/2,area.Top+8,0,0,0x0001|0x0004|0x0010);
        }
        catch{return false;}
    }
}
internal static class Beta48Policy
{
    internal static string SelfTest()
    {
        void Require(bool pass,string label) { if(!pass) throw new InvalidOperationException(label); }
        Require(BetaLicenseClock.OnlineNow(100,110)==110,"Small clock lag");
        Require(BetaLicenseClock.OnlineNow(115,110)==110,"Small clock lead");
        bool rejected=false;try{BetaLicenseClock.OnlineNow(100,221);}catch(LicenseFeedback){rejected=true;}Require(rejected,"Large skew");
        Require(BetaLicenseClock.ValidPeriod(100,200,100)&&!BetaLicenseClock.ValidPeriod(101,200,100)&&!BetaLicenseClock.ValidPeriod(100,200,200)&&!BetaLicenseClock.ValidPeriod(100,86501,100),"Strict token time");
        Require(!BetaLicenseClock.CacheSafe(100,110,110)&&BetaLicenseClock.CacheSafe(111,110,110)&&BetaLicenseClock.EnforcementNow(100,110,90)==200,"Online-only skew and expiry");
        var g=new GamingVisibility();
        Require(g.Update(true,true,true,1,true)==GamingVisibility.Effect.Hide,"Hide on launch");
        Require(g.Update(true,false,false,1,false)==GamingVisibility.Effect.None,"Unknown detection doesn't restore");
        Require(g.Update(true,true,true,1,false)==GamingVisibility.Effect.None,"Repeated poll");
        Require(g.Update(true,true,false,1,false)==GamingVisibility.Effect.Restore,"Restore on close");
        Require(g.Update(true,true,true,1,false)==GamingVisibility.Effect.None&&g.Update(true,true,false,1,false)==GamingVisibility.Effect.None,"Manual hidden stays hidden");
        Require(g.Update(true,true,true,1,true)==GamingVisibility.Effect.Hide,"Second game");
        g.ManualVisibility();
        Require(g.Update(true,true,false,1,false)==GamingVisibility.Effect.None,"Manual override");
        Require(g.Update(true,true,true,2,true)==GamingVisibility.Effect.None&&GamingVisibility.UseSecondMonitor(true,true,2),"Dual display");
        Require(g.Update(true,true,true,1,true)==GamingVisibility.Effect.Hide&&g.Update(true,true,true,2,false)==GamingVisibility.Effect.Restore,"Display hotplug");
        Require(g.Update(true,true,true,1,true)==GamingVisibility.Effect.Hide&&g.Update(false,true,true,1,false)==GamingVisibility.Effect.Restore,"Disable restores");
        return "Clock skew, strict offline time, expiry, gaming visibility, manual override and monitor topology policies passed.";
    }
}
