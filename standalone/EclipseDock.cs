using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

namespace EclipseDesktop;

/// <summary>Shared local launcher. Only an explicit click opens a shortcut; no startup execution or network access.</summary>
internal sealed class DockPins
{
    internal const int Count=10, PageSize=5;
    internal sealed record Pin(string Kind,string Target);
    static readonly Dictionary<string,(string Label,string Uri,string Glyph)> Builtins=new(){
        ["explorer"]=("Files","explorer.exe","▣"),["downloads"]=("Downloads","shell:Downloads","↓"),
        ["settings"]=("Settings","ms-settings:","⚙"),["calculator"]=("Calculator","ms-calculator:","▤"),
        ["documents"]=("Documents","shell:Personal","▧")
    };
    readonly string? file;
    readonly Pin?[] slots;
    internal event Action? Changed;
    internal DockPins(string? file)
    {
        this.file=file;slots=Defaults();
        if(file==null)return;
        try{
            if(!File.Exists(file)||new FileInfo(file).Length>32768)return;
            var saved=JsonSerializer.Deserialize<Pin?[]>(File.ReadAllText(file));
            if(saved!=null&&(saved.Length==Count||saved.Length==PageSize))for(int i=0;i<saved.Length;i++)slots[i]=Valid(saved[i])?saved[i]:null;
        }catch{} // recovery: factory defaults; never execute a stored target on startup
    }
    static Pin?[] Defaults()=>new Pin?[]{new("builtin","explorer"),new("builtin","downloads"),new("builtin","calculator"),null,null,null,null,null,null,null};
    internal Pin? this[int index]=>slots[index];
    internal static bool Valid(Pin? pin)
    {
        if(pin==null)return true;
        if(pin.Kind=="builtin")return !string.IsNullOrEmpty(pin.Target)&&Builtins.ContainsKey(pin.Target);
        if(pin.Kind!="app"||string.IsNullOrWhiteSpace(pin.Target)||pin.Target.Length>1024||pin.Target.StartsWith(@"\\",StringComparison.Ordinal)||!Path.IsPathFullyQualified(pin.Target))return false;
        try{
            var ext=Path.GetExtension(pin.Target);
            if(!ext.Equals(".exe",StringComparison.OrdinalIgnoreCase)&&!ext.Equals(".lnk",StringComparison.OrdinalIgnoreCase))return false;
            var full=Path.GetFullPath(pin.Target);
            return full.Equals(pin.Target,StringComparison.OrdinalIgnoreCase)&&full.Length>=3&&char.IsAsciiLetter(full[0])&&full[1]==':'&&full[2]=='\\';
        }catch{return false;}
    }
    internal static string Label(Pin? pin)=>pin==null?"Add":pin.Kind=="builtin"&&Builtins.TryGetValue(pin.Target,out var item)?item.Label:Path.GetFileNameWithoutExtension(pin.Target);
    internal static string Glyph(Pin? pin)=>pin==null?"+":pin.Kind=="builtin"&&Builtins.TryGetValue(pin.Target,out var item)?item.Glyph:"◇";
    internal static IEnumerable<(string Id,string Label)> BuiltinChoices=>Builtins.Select(p=>(p.Key,p.Value.Label));
    bool Commit(Pin?[] next)
    {
        if(file!=null){
            string? tmp=null;
            try{Directory.CreateDirectory(Path.GetDirectoryName(file)!);tmp=file+".tmp-"+Guid.NewGuid().ToString("N");File.WriteAllText(tmp,JsonSerializer.Serialize(next));File.Move(tmp,file,true);}
            catch{try{if(tmp!=null)File.Delete(tmp);}catch{}return false;}
        }
        Array.Copy(next,slots,Count);Changed?.Invoke();return true;
    }
    internal bool Set(int index,Pin? pin)
    {if(index<0||index>=Count||!Valid(pin))return false;var next=(Pin?[])slots.Clone();next[index]=pin;return Commit(next);}
    internal bool Move(int index,int direction)
    {int to=index+direction;if((direction!=1&&direction!=-1)||index<0||index>=Count||to<0||to>=Count)return false;var copy=(Pin?[])slots.Clone();(copy[index],copy[to])=(copy[to],copy[index]);return Commit(copy);}
    internal bool Reset()=>Commit(Defaults());
    internal bool Open(int index)
    {
        var pin=slots[index];if(pin==null||!Valid(pin))return false;
        try{
            if(pin.Kind=="builtin"){
                var uri=Builtins[pin.Target].Uri;
                if(pin.Target=="explorer")uri=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
                return IslandChrome.Open(uri);
            }
            // A selected executable or Windows shortcut is launched by the OS only on click.
            // No command-line text, web URLs, elevation or argument interpolation.
            if(new DriveInfo(Path.GetPathRoot(pin.Target)!).DriveType!=DriveType.Fixed||!File.Exists(pin.Target))return false;
            using var process=Process.Start(new ProcessStartInfo(pin.Target){UseShellExecute=true});return true;
        }catch{return false;}
    }
}

internal sealed class DockPinStrip : Grid
{
    readonly DockPins pins;
    readonly Action<string> status;
    readonly Button[] buttons=new Button[DockPins.PageSize];
    readonly Button back,forward;
    int page;
    internal int VisibleSlots=>buttons.Length;
    internal DockPinStrip(DockPins pins,Action<string> status)
    {
        this.pins=pins;this.status=status;
        ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(22)});ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(22)});
        back=IslandChrome.Button("‹",42);back.Padding=new Thickness(0);back.Margin=new Thickness(1);back.ToolTip="Shortcuts 1–5";back.Click+=(_,_)=>{page=0;Refresh();};Children.Add(back);
        forward=IslandChrome.Button("›",42);forward.Padding=new Thickness(0);forward.Margin=new Thickness(1);forward.ToolTip="Shortcuts 6–10";forward.Click+=(_,_)=>{page=1;Refresh();};Grid.SetColumn(forward,2);Children.Add(forward);
        var slots=new UniformGrid{Columns=DockPins.PageSize,Rows=1};Grid.SetColumn(slots,1);Children.Add(slots);
        int Index(int n)=>page*DockPins.PageSize+n;
        for(int i=0;i<buttons.Length;i++){
            int n=i;var button=IslandChrome.Button("",42);button.Margin=new Thickness(2);button.Padding=new Thickness(2,0,2,0);
            button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            button.Click+=(_,_)=>{if(pins[Index(n)]==null)Edit(Index(n));else status(pins.Open(Index(n))?"Opened "+DockPins.Label(pins[Index(n)])+".":"Shortcut unavailable. Right-click to replace it.");};
            var context=new ContextMenu{MinWidth=140};
            var choose=new MenuItem{Header="Choose app…"};choose.Click+=(_,_)=>Edit(Index(n));context.Items.Add(choose);
            foreach(var entry in DockPins.BuiltinChoices){var add=new MenuItem{Header="Pin "+entry.Label};add.Click+=(_,_)=>Save(Index(n),new("builtin",entry.Id));context.Items.Add(add);}
            context.Items.Add(new Separator());
            var remove=new MenuItem{Header="Remove shortcut"};remove.Click+=(_,_)=>Save(Index(n),null);context.Items.Add(remove);
            var earlier=new MenuItem{Header="Move earlier"};earlier.Click+=(_,_)=>status(pins.Move(Index(n),-1)?"Shortcut moved.":"Could not move shortcut.");context.Items.Add(earlier);
            var later=new MenuItem{Header="Move later"};later.Click+=(_,_)=>status(pins.Move(Index(n),1)?"Shortcut moved.":"Could not move shortcut.");context.Items.Add(later);
            var reset=new MenuItem{Header="Restore default shortcuts"};reset.Click+=(_,_)=>status(pins.Reset()?"Default shortcuts restored.":"Could not save shortcuts.");context.Items.Add(reset);
            button.ContextMenu=context;buttons[i]=button;slots.Children.Add(button);
        }
        pins.Changed+=Refresh;Refresh();
    }
    void Save(int index,DockPins.Pin? pin)=>status(pins.Set(index,pin)?"Shortcuts saved on this PC.":"Could not save shortcut.");
    void Edit(int index)
    {
        var dialog=new Microsoft.Win32.OpenFileDialog{Title="Choose an application or shortcut",Filter="Windows apps and shortcuts (*.exe;*.lnk)|*.exe;*.lnk",CheckFileExists=true,Multiselect=false,ValidateNames=true};
        var owner=Window.GetWindow(this);bool? result=owner!=null&&owner.IsVisible?dialog.ShowDialog(owner):dialog.ShowDialog();
        if(result==true)Save(index,new("app",dialog.FileName));
    }
    void Refresh()
    {
        back.IsEnabled=page>0;forward.IsEnabled=page<1;
        for(int i=0;i<buttons.Length;i++){
            var pin=pins[page*DockPins.PageSize+i];string label=DockPins.Label(pin);
            var line=new StackPanel{HorizontalAlignment=HorizontalAlignment.Stretch};
            var glyph=IslandChrome.Label(DockPins.Glyph(pin),15,IslandChrome.Highlight);glyph.TextAlignment=TextAlignment.Center;glyph.HorizontalAlignment=HorizontalAlignment.Stretch;
            var text=IslandChrome.Label(label,10);text.HorizontalAlignment=HorizontalAlignment.Stretch;text.TextAlignment=TextAlignment.Center;text.TextTrimming=TextTrimming.CharacterEllipsis;line.Children.Add(glyph);line.Children.Add(text);
            buttons[i].Content=line;buttons[i].ToolTip=pin==null?"Add app shortcut":label+" · right-click to edit";
            AutomationProperties.SetName(buttons[i],pin==null?"Add app shortcut":label+" launcher");
            buttons[i].Background=pin==null?Brushes.Transparent:IslandChrome.Surface;
        }
    }
    internal void Detach()=>pins.Changed-=Refresh;
}

internal static class DockNative
{
    internal sealed record Target(IntPtr Handle,uint Pid,string Title,bool Active);
    delegate bool WindowsCallback(IntPtr hwnd,IntPtr param);
    [DllImport("user32.dll")]static extern bool EnumWindows(WindowsCallback callback,IntPtr param);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")]static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")]static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr hwnd,uint command);
    [DllImport("user32.dll")]static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetWindowText(IntPtr hwnd,StringBuilder text,int count);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr hwnd,StringBuilder text,int count);
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")]static extern int GetWindowLong(IntPtr hwnd,int index);
    [DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")]static extern bool ShowWindowAsync(IntPtr hwnd,int command);
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr hwnd,out NativeRect rect);
    [DllImport("dwmapi.dll")]static extern int DwmGetWindowAttribute(IntPtr hwnd,int attribute,out int value,int size);
    [StructLayout(LayoutKind.Sequential)]struct NativeRect{public int Left,Top,Right,Bottom;}
    static bool Cloaked(IntPtr hwnd){try{return DwmGetWindowAttribute(hwnd,14,out int result,sizeof(int))==0&&result!=0;}catch{return false;}}
    static string ClassName(IntPtr hwnd){var b=new StringBuilder(128);GetClassName(hwnd,b,b.Capacity);return b.ToString();}
    internal static bool Eligible(bool visible,bool own,bool owned,bool tool,bool appWindow,bool cloaked,string windowClass,string title)
        =>visible&&!own&&!cloaked&&!string.IsNullOrWhiteSpace(title)&&(!owned||appWindow)&&(!tool||appWindow)&&windowClass!="Shell_TrayWnd"&&windowClass!="Shell_SecondaryTrayWnd"&&windowClass!="Progman"&&windowClass!="WorkerW";
    internal static Target[] Read()
    {
        var result=new List<Target>();var foreground=GetForegroundWindow();var shell=GetShellWindow();
        EnumWindows((h,_)=>{
            try{
                if(result.Count>=48)return false;if(h==shell||!IsWindowVisible(h))return true;
                GetWindowThreadProcessId(h,out uint pid);if(pid==Environment.ProcessId||pid==0)return true;
                int style=GetWindowLong(h,-20);bool app=(style&0x40000)!=0;
                var title=new StringBuilder(256);GetWindowText(h,title,title.Capacity);
                if(Eligible(true,false,GetWindow(h,4)!=IntPtr.Zero,(style&0x80)!=0,app,Cloaked(h),ClassName(h),title.ToString()))
                    result.Add(new(h,pid,title.ToString(),h==foreground));
            }catch{}return true;
        },IntPtr.Zero);
        return result.OrderByDescending(x=>x.Active).ThenBy(x=>x.Title,StringComparer.CurrentCultureIgnoreCase).ToArray();
    }
    internal static bool Activate(Target target)
    {
        if(!IsWindow(target.Handle)||!IsWindowVisible(target.Handle)||Cloaked(target.Handle))return false;
        GetWindowThreadProcessId(target.Handle,out uint pid);if(pid!=target.Pid)return false;
        if(IsIconic(target.Handle))ShowWindowAsync(target.Handle,9);
        return SetForegroundWindow(target.Handle)||GetForegroundWindow()==target.Handle;
    }
    internal static bool CoversPrimary()
    {
        try{
            var h=GetForegroundWindow();if(h==IntPtr.Zero||h==GetShellWindow()||!IsWindowVisible(h)||IsIconic(h))return false;
            GetWindowThreadProcessId(h,out uint pid);if(pid==Environment.ProcessId)return false;
            var cls=ClassName(h);if(cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")return false;
            var screen=Forms.Screen.PrimaryScreen;if(screen==null||!GetWindowRect(h,out var rect))return false;
            var b=screen.Bounds;return rect.Left<=b.Left+2&&rect.Top<=b.Top+2&&rect.Right>=b.Right-2&&rect.Bottom>=b.Bottom-2;
        }catch{return false;}
    }
}

internal sealed class EclipseDockWindow : Window,IDisposable
{
    internal const double BarHeight=58, DrawerHeight=278;
    readonly DockPinStrip pins;
    readonly DispatcherTimer timer;
    readonly StackPanel drawer;
    readonly TextBlock notice,clock,battery;
    readonly Button listButton,play,controls,widgets,tools;
    readonly Grid bar;readonly StackPanel powerStatus;readonly IslandGlass glass;
    readonly Func<DockOptions> options;readonly Func<Color> tint;
    readonly UniformGrid windows;
    readonly Button previous,next;
    readonly TextBlock pages,track;
    readonly Func<bool> shouldShow;
    readonly Func<string> nowPlaying;
    readonly Action disable;
    bool active,disposed,busy,drawerOpen;
    int page;
    DockNative.Target[] targets=Array.Empty<DockNative.Target>();
    internal EclipseDockWindow(DockPins store,Func<bool> shouldShow,Func<string> nowPlaying,Action disable,Action start,Action music,Action quick,Action settings,Action openWidgets,Action openTools,Func<DockOptions> options,Func<Color> tint)
    {
        this.shouldShow=shouldShow;this.nowPlaying=nowPlaying;this.disable=disable;this.options=options;this.tint=tint;
        Title="Eclipse Dock";WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;AllowsTransparency=true;Background=Brushes.Transparent;Topmost=true;ShowActivated=false;ShowInTaskbar=false;
        glass=new IslandGlass(Color.FromRgb(138,161,255));
        var layout=new Grid();layout.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});layout.RowDefinitions.Add(new RowDefinition{Height=new GridLength(BarHeight)});
        var frame=new Border{CornerRadius=new CornerRadius(15),BorderBrush=glass.Rim,BorderThickness=new Thickness(1),Background=glass.Surface,Child=layout,ClipToBounds=true};Content=frame;
        drawer=new StackPanel{Margin=new Thickness(12,8,12,3),Visibility=Visibility.Collapsed};layout.Children.Add(drawer);
        var heading=new DockPanel{Height=28};var close=IslandChrome.Button("Close",24);close.Width=56;close.Click+=(_,_)=>ToggleDrawer(false);DockPanel.SetDock(close,Dock.Right);heading.Children.Add(close);heading.Children.Add(IslandChrome.Label("Open windows",16));drawer.Children.Add(heading);
        windows=new UniformGrid{Columns=2,Rows=3,Height=126,Margin=new Thickness(0,2,0,0)};drawer.Children.Add(windows);
        var nav=new DockPanel{Height=28};previous=IslandChrome.Button("‹",23);previous.Width=34;next=IslandChrome.Button("›",23);next.Width=34;
        previous.Click+=(_,_)=>{page=Math.Max(0,page-1);RenderWindows();};next.Click+=(_,_)=>{page++;RenderWindows();};
        DockPanel.SetDock(previous,Dock.Left);nav.Children.Add(previous);DockPanel.SetDock(next,Dock.Right);nav.Children.Add(next);pages=IslandChrome.Label("No windows",11,IslandChrome.Muted);pages.TextAlignment=TextAlignment.Center;nav.Children.Add(pages);drawer.Children.Add(nav);
        notice=IslandChrome.Label("Select a window to switch to it.",11,IslandChrome.Muted);drawer.Children.Add(notice);
        bar=new Grid{Margin=new Thickness(7,3,7,3)};
        foreach(double width in new[]{42d,0,76,42,42,42,42,42,86})bar.ColumnDefinitions.Add(new ColumnDefinition{Width=width==0?new GridLength(1,GridUnitType.Star):new GridLength(width)});
        void Put(UIElement item,int col){Grid.SetColumn(item,col);bar.Children.Add(item);}
        var startButton=IslandChrome.Button("▦",42);startButton.FontSize=20;startButton.ToolTip="Windows Start";AutomationProperties.SetName(startButton,"Open Windows Start");startButton.Click+=(_,_)=>{ToggleDrawer(false);start();};Put(startButton,0);
        pins=new DockPinStrip(store,s=>{notice.Text=s;if(!drawerOpen&&s.StartsWith("Shortcut unavailable",StringComparison.Ordinal))listButton!.ToolTip=s;});Put(pins,1);
        listButton=IslandChrome.Button("Windows",42);listButton.Click+=(_,_)=>ToggleDrawer(!drawerOpen);Put(listButton,2);
        play=IslandChrome.Button("♫",42);play.FontSize=18;play.ToolTip="Open music";play.Click+=(_,_)=>{ToggleDrawer(false);music();};Put(play,3);
        controls=IslandChrome.Button("◫",42);controls.FontSize=17;controls.ToolTip="Open Eclipse quick controls";controls.Click+=(_,_)=>{ToggleDrawer(false);quick();};Put(controls,4);
        widgets=IslandChrome.Button("▦",42);widgets.ToolTip="Open island widgets";widgets.Click+=(_,_)=>{ToggleDrawer(false);openWidgets();};Put(widgets,5);
        tools=IslandChrome.Button("＋",42);tools.ToolTip="Open productivity tools";tools.Click+=(_,_)=>{ToggleDrawer(false);openTools();};Put(tools,6);
        var gear=IslandChrome.Button("⚙",42);gear.FontSize=16;gear.ToolTip="Open Control Center";gear.Click+=(_,_)=>{ToggleDrawer(false);settings();};Put(gear,7);
        powerStatus=new StackPanel{VerticalAlignment=VerticalAlignment.Center};clock=IslandChrome.Label("",12);clock.TextAlignment=TextAlignment.Center;powerStatus.Children.Add(clock);
        battery=IslandChrome.Label("",10,IslandChrome.Muted);battery.TextAlignment=TextAlignment.Center;powerStatus.Children.Add(battery);Put(powerStatus,8);
        track=IslandChrome.Label("",11,IslandChrome.Muted);track.TextAlignment=TextAlignment.Left;drawer.Children.Add(track);
        Grid.SetRow(bar,1);layout.Children.Add(bar);
        timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};timer.Tick+=async (_,_)=>await Tick();
        Closing+=(_,e)=>{if(!disposed){e.Cancel=true;disable();}};
        PreviewKeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Escape&&drawerOpen){ToggleDrawer(false);e.Handled=true;}};
        Deactivated+=(_,_)=>{if(drawerOpen&&!IsMouseOver)ToggleDrawer(false);};
        Place();UpdateStatus();
    }
    internal static Rect Bounds(Rect work,bool drawer,DockOptions? options=null)
    {
        options??=new(1,1,true,true,false,false,true);
        double w=Math.Max(1,Math.Min(options.Width,work.Width-16)),h=Math.Max(1,Math.Min(work.Height-6,drawer?DrawerHeight:BarHeight));
        double left=options.Align==0?work.Left+8:options.Align==2?work.Right-w-8:work.Left+(work.Width-w)/2;
        return new Rect(left,work.Bottom-h-6,w,h);
    }
    void Place(){
        var o=options();var r=Bounds(SystemParameters.WorkArea,drawerOpen,o);
        if(Width!=r.Width)Width=r.Width;if(Height!=r.Height)Height=r.Height;if(Left!=r.Left)Left=r.Left;if(Top!=r.Top)Top=r.Top;
        void Show(UIElement element,int column,bool visible,double width){element.Visibility=visible?Visibility.Visible:Visibility.Collapsed;bar.ColumnDefinitions[column].Width=new GridLength(visible?width:0);}
        // Preserve Start, Settings, window switcher and pins. On narrow screens
        // leave full controls reachable through the top island instead of clipping.
        bool wide=r.Width>=700;
        Show(play,3,o.Music,36);Show(controls,4,o.Quick,36);
        Show(widgets,5,o.Widgets&&wide,36);Show(tools,6,o.Tools&&wide,36);
        Show(powerStatus,8,o.Clock,76);glass.Update(tint(),true,false);
    }
    internal void SettingsChanged(){if(!disposed&&active)Place();}
    void UpdateStatus(){
        clock.Text=DateTime.Now.ToString("h:mm tt");clock.ToolTip=DateTime.Now.ToString("dddd, MMMM d, yyyy");
        var p=Forms.SystemInformation.PowerStatus;var flags=p.BatteryChargeStatus;
        battery.Text=(flags&Forms.BatteryChargeStatus.NoSystemBattery)!=0?"Desktop AC":flags==Forms.BatteryChargeStatus.Unknown?"Power unknown":$"{Math.Clamp(p.BatteryLifePercent,0,1)*100:0}%"+(p.PowerLineStatus==Forms.PowerLineStatus.Online?" · AC":"");
        track.Text="Music · "+nowPlaying();
    }
    internal void Enable(bool value){
        if(disposed)return;
        active=value;
        if(!value){timer.Stop();drawerOpen=false;drawer.Visibility=Visibility.Collapsed;Hide();targets=Array.Empty<DockNative.Target>();windows.Children.Clear();return;}
        if(!timer.IsEnabled)timer.Start();_=Tick();
    }
    async Task Tick()
    {
        if(disposed||!active)return;
        if(!shouldShow()||DockNative.CoversPrimary()){
            if(IsVisible){ToggleDrawer(false);Hide();}targets=Array.Empty<DockNative.Target>();windows.Children.Clear();return;
        }
        try{Place();UpdateStatus();if(!IsVisible)Show();}catch{return;}
        if(!drawerOpen||busy)return;
        busy=true;
        try{
            var result=await Task.Run(DockNative.Read);if(disposed||!active||!IsVisible||!drawerOpen)return;
            if(!targets.SequenceEqual(result)){targets=result;RenderWindows();}
        }catch{notice.Text="Window list unavailable; use Alt+Tab.";}finally{busy=false;}
    }
    void ToggleDrawer(bool show){
        drawerOpen=show;drawer.Visibility=show?Visibility.Visible:Visibility.Collapsed;listButton.Background=show?IslandChrome.Selected:IslandChrome.Surface;Place();
        if(show){page=0;RenderWindows();_=Tick();}else{targets=Array.Empty<DockNative.Target>();windows.Children.Clear();}
    }
    void RenderWindows(){
        page=Math.Clamp(page,0,Math.Max(0,(targets.Length-1)/6));windows.Children.Clear();
        foreach(var target in targets.Skip(page*6).Take(6)){
            var button=IslandChrome.Button("",36);var label=IslandChrome.Label(target.Title,11);label.HorizontalAlignment=HorizontalAlignment.Stretch;button.Content=label;button.HorizontalContentAlignment=HorizontalAlignment.Stretch;button.ToolTip=target.Title;AutomationProperties.SetName(button,target.Title);
            button.Background=target.Active?IslandChrome.Selected:IslandChrome.Surface;
            button.Click+=(_,_)=>{if(DockNative.Activate(target))ToggleDrawer(false);else notice.Text="Windows did not switch. Use Alt+Tab or refresh the list.";};windows.Children.Add(button);
        }
        if(targets.Length==0)windows.Children.Add(IslandChrome.Label("No open windows found.",11,IslandChrome.Muted));
        pages.Text=targets.Length==0?"No windows":$"{page*6+1}–{Math.Min(page*6+6,targets.Length)} of {targets.Length}";
        previous.IsEnabled=page>0;next.IsEnabled=(page+1)*6<targets.Length;
    }
    public void Dispose(){if(disposed)return;disposed=true;timer.Stop();pins.Detach();Close();}
    internal static string SelfTest()
    {
        string folder=Path.Combine(Path.GetTempPath(),"eclipse-dock-"+Guid.NewGuid().ToString("N"));try{
            string config=Path.Combine(folder,"pins.json");
            var store=new DockPins(config);if(store[0]?.Target!="explorer"||store[3]!=null)throw new InvalidOperationException("Default pins");
            if(!store.Set(3,new("builtin","documents"))||new DockPins(config)[3]?.Target!="documents")throw new InvalidOperationException("Pin persistence");
            if(store.Set(3,new("app","https://example.com/a.exe"))||store.Set(3,new("app",@"\\server\share\x.exe"))||store.Set(3,new("app",@"C:\x.bat"))||store.Set(3,new("builtin","unknown")))throw new InvalidOperationException("Unsafe target accepted");
            if(!store.Set(9,new("builtin","settings"))||!store.Move(9,-1)||new DockPins(config)[8]?.Target!="settings")throw new InvalidOperationException("Extended slots and ordering");
            if(!store.Reset()||new DockPins(config)[3]!=null)throw new InvalidOperationException("Pin reset");
            File.WriteAllText(config,JsonSerializer.Serialize(new DockPins.Pin?[]{new("builtin","documents"),null,null,null,new("builtin","settings")}));
            var migrated=new DockPins(config);if(migrated[0]?.Target!="documents"||migrated[4]?.Target!="settings"||migrated[9]!=null)throw new InvalidOperationException("Five-slot migration");
            var strip=new DockPinStrip(store,_=>{});strip.Measure(new Size(350,double.PositiveInfinity));if(strip.DesiredSize.Height>52||strip.VisibleSlots!=DockPins.PageSize)throw new InvalidOperationException("Pin strip layout");strip.Detach();
            foreach(var area in new[]{new Rect(0,0,1920,1030),new Rect(-1280,20,1280,720),new Rect(0,0,640,440)})
            foreach(int align in new[]{0,1,2})foreach(int size in new[]{0,1,2})foreach(bool expanded in new[]{false,true}){var rect=Bounds(area,expanded,new DockOptions(align,size,true,true,true,true,true));if(rect.Left<area.Left||rect.Right>area.Right||rect.Top<area.Top||rect.Bottom>area.Bottom)throw new InvalidOperationException("Dock placement");}
            if(!DockNative.Eligible(true,false,false,false,false,false,"Chrome_WidgetWin_1","Example")||DockNative.Eligible(true,true,false,false,false,false,"test","Eclipse")||DockNative.Eligible(true,false,false,false,false,true,"test","Hidden")||DockNative.Eligible(true,false,false,false,false,false,"Shell_TrayWnd","Taskbar")||DockNative.Eligible(true,false,true,true,false,false,"test","Tool"))throw new InvalidOperationException("Window filter");
            return "Dock shortcut storage, allowed local targets, layout, placement and window filtering passed. No apps launched or taskbar changed.";
        }finally{try{Directory.Delete(folder,true);}catch{}}
    }
}
