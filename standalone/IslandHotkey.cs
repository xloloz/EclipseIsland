using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

internal sealed class IslandHotkey : IDisposable
{
    [DllImport("user32.dll", SetLastError=true)] private static extern bool RegisterHotKey(IntPtr hwnd,int id,uint modifiers,uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hwnd,int id);
    private const int Id=0x45C1;
    private readonly Window window;
    private readonly Action toggle;
    private readonly Action<bool> status;
    private HwndSource? source;
    private bool registered, enabled;
    internal IslandHotkey(Window window,Action toggle,Action<bool> status,bool enabled=true)
    {
        this.window=window;this.toggle=toggle;this.status=status;this.enabled=enabled;
        window.SourceInitialized+=Initialize;window.Closed+=Closed;
        if(new WindowInteropHelper(window).Handle!=IntPtr.Zero) Initialize(window,EventArgs.Empty);
    }
    private void Initialize(object? sender,EventArgs e)
    {
        if(source!=null)return;
        source=HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
        if(source==null){status(false);return;}
        source.AddHook(Hook);
        ApplyRegistration();
    }
    internal void SetEnabled(bool value)
    {
        if (enabled == value) return;
        enabled=value;
        ApplyRegistration();
    }
    private void ApplyRegistration()
    {
        if(source==null||source.IsDisposed){status(false);return;}
        if(enabled && !registered) registered=RegisterHotKey(source.Handle,Id,0x4003,0x45);
        else if(!enabled && registered){UnregisterHotKey(source.Handle,Id);registered=false;}
        status(registered);
    }
    private IntPtr Hook(IntPtr hwnd,int msg,IntPtr wParam,IntPtr lParam,ref bool handled)
    {
        if(registered&&msg==0x0312&&wParam.ToInt64()==Id){handled=true;toggle();}
        return IntPtr.Zero;
    }
    private void Closed(object? sender,EventArgs e)=>Dispose();
    public void Dispose()
    {
        window.SourceInitialized-=Initialize;window.Closed-=Closed;
        if(source!=null&&!source.IsDisposed){if(registered)UnregisterHotKey(source.Handle,Id);source.RemoveHook(Hook);}
        registered=false;source=null;
    }
}
