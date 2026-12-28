using System;
using System.Diagnostics;
using System.Linq;
using System.Management;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using NAudio.CoreAudioApi;
using Windows.Devices.Radios;

namespace EclipseDesktop;

internal static class IslandChrome
{
    internal const double Width = 482, CompactWidth = 252;
    internal static readonly Brush Surface = new SolidColorBrush(Color.FromRgb(27, 31, 44));
    internal static readonly Brush Edge = new SolidColorBrush(Color.FromRgb(62, 69, 88));
    internal static readonly Brush Highlight = new SolidColorBrush(Color.FromRgb(189, 181, 255));
    internal static readonly Brush Selected = new SolidColorBrush(Color.FromRgb(53, 47, 81));
    internal static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(174, 181, 200));
    static ControlTemplate? template;
    internal static Button Button(string label, double height=32)
    {
        template ??= (ControlTemplate)System.Windows.Markup.XamlReader.Parse("""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Button">
          <Border x:Name="frame" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}" CornerRadius="8" Padding="{TemplateBinding Padding}">
            <ContentPresenter HorizontalAlignment="{TemplateBinding HorizontalContentAlignment}" VerticalAlignment="Center"/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="frame" Property="BorderBrush" Value="#BDB5FF"/></Trigger>
            <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="frame" Property="BorderBrush" Value="#FFFFFF"/></Trigger>
            <Trigger Property="IsPressed" Value="True"><Setter TargetName="frame" Property="Opacity" Value=".75"/></Trigger>
            <Trigger Property="IsEnabled" Value="False"><Setter TargetName="frame" Property="Opacity" Value=".48"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
        """);
        var b = new Button { Content=label, Height=height, FontSize=12, Foreground=Brushes.White, Background=Surface,
            BorderBrush=Edge, BorderThickness=new Thickness(1), Margin=new Thickness(3), Padding=new Thickness(5,0,5,0), Template=template };
        AutomationProperties.SetName(b,label);
        return b;
    }
    internal static Button Tab(string title, string symbol)
    {
        var button=Button(title,26);
        button.Width=74; button.Margin=new Thickness(2,3,2,3); button.FontSize=10.5; button.Padding=new Thickness(3,0,3,0);
        var line=new StackPanel{Orientation=Orientation.Horizontal};
        line.Children.Add(new TextBlock{Text=symbol,FontFamily=new FontFamily("Segoe UI Symbol"),FontSize=11.5,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,4,0),Foreground=Highlight});
        line.Children.Add(new TextBlock{Text=title,VerticalAlignment=VerticalAlignment.Center});
        button.Content=line;button.ToolTip=title;button.Background=Brushes.Transparent;button.BorderBrush=Brushes.Transparent;return button;
    }
    internal static void Select(Button b,bool selected)
    {
        b.Background=selected?Selected:Brushes.Transparent;
        b.BorderBrush=selected?Highlight:Brushes.Transparent;
        AutomationProperties.SetHelpText(b,selected?"Selected":"");
    }
    internal static TextBlock Label(string s,double size=12,Brush? brush=null) => new(){Text=s,FontSize=size,Foreground=brush??Brushes.White,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
    internal static StackPanel Tools()
    {
        var page=new StackPanel{Margin=new Thickness(12,8,12,12)};
        page.Children.Add(Label("Desktop tools",15));
        var grid=new UniformGrid{Columns=2,Margin=new Thickness(0,5,0,0)};
        var status=Label("Opens Windows tools when selected.",11,Muted);
        void Add(string name,string uri){var b=Button(name,50);b.Click+=(_,_)=>{status.Text=Open(uri)?"Opened Windows tool.":"Windows could not open this tool.";};grid.Children.Add(b);}
        Add("Screen snip","ms-screenclip:");Add("Downloads folder","shell:Downloads");
        Add("Clipboard settings","ms-settings:clipboard");Add("Notification settings","ms-settings:notifications");
        page.Children.Add(grid);page.Children.Add(status);return page;
    }
    internal static bool Open(string uri)
    {
        try{using var p=Process.Start(new ProcessStartInfo(uri){UseShellExecute=true});return true;}catch{return false;}
    }
    internal static string SelfTest()
    {
        var tabs=new StackPanel{Orientation=Orientation.Horizontal};foreach(var (name,glyph) in new[]{("Music","♫"),("Widgets","▦"),("Quick","◫"),("Gaming","◇"),("Tools","＋"),("Settings","⚙")})tabs.Children.Add(Tab(name,glyph));
        tabs.Measure(new Size(double.PositiveInfinity,32));
        if(tabs.DesiredSize.Width>Width-2||tabs.DesiredSize.Height>32)throw new InvalidOperationException("Tab strip exceeds island bounds.");
        var first=(Button)tabs.Children[0];Select(first,true);if(first.Background!=Selected||first.BorderBrush!=Highlight)throw new InvalidOperationException("Selection not visible");
        foreach(var (page,height) in new (FrameworkElement,double)[]{(new IslandQuickControls(),324),(Tools(),224)})
        {
            page.Measure(new Size(Width-2,double.PositiveInfinity));
            if(page.DesiredSize.Width>Width-2||page.DesiredSize.Height>height-34)throw new InvalidOperationException($"Island page overflow: {page.GetType().Name} {page.DesiredSize}");
            page.Arrange(new Rect(0,0,Width-2,height-34));page.UpdateLayout();
        }
        return "Island tab, active state, quick controls and tools layout checks passed. No hardware settings changed.";
    }
}

internal sealed class IslandQuickControls : StackPanel
{
    readonly Slider volume, brightness;
    readonly TextBlock volumeValue, brightnessValue, status;
    readonly Button mute, mic, wifi, bluetooth;
    readonly DispatcherTimer refresh, delayed;
    bool syncing, busy, pendingVolume, pendingBrightness;
    string? renderId, captureId, monitorId;
    Radio? wifiRadio, bluetoothRadio;
    internal bool IsBusy => busy || pendingVolume || pendingBrightness;
    sealed record Audio(string? RenderId, float? Volume, bool? Muted, string? CaptureId, bool? MicMuted);
    sealed record Brightness(string Instance, byte Value);
    internal IslandQuickControls()
    {
        Margin=new Thickness(12,5,12,10);
        Children.Add(IslandChrome.Label("Quick controls",15));
        (volume,volumeValue)=SliderRow("System volume");
        (brightness,brightnessValue)=SliderRow("Display brightness");
        var grid=new UniformGrid{Columns=3,Margin=new Thickness(0,4,0,0)};
        mute=IslandChrome.Button("Output mute",38); mic=IslandChrome.Button("Mic mute",38);
        wifi=IslandChrome.Button("Wi-Fi settings",38);bluetooth=IslandChrome.Button("Bluetooth settings",38);
        foreach(var b in new[]{mute,mic,wifi,bluetooth})grid.Children.Add(b);
        var night=IslandChrome.Button("Night light ↗",38);night.ToolTip="Open Windows display settings";
        var focus=IslandChrome.Button("Focus ↗",38);focus.ToolTip="Open Windows focus or notification settings";
        grid.Children.Add(night);grid.Children.Add(focus);Children.Add(grid);
        var bottom=new StackPanel{Orientation=Orientation.Horizontal};
        var sound=IslandChrome.Button("Sound ↗",25);var display=IslandChrome.Button("Display ↗",25);
        bottom.Children.Add(sound);bottom.Children.Add(display);Children.Add(bottom);
        status=IslandChrome.Label("Checking available device controls…",11,IslandChrome.Muted);status.TextWrapping=TextWrapping.Wrap;status.MaxHeight=32;Children.Add(status);
        mute.IsEnabled=mic.IsEnabled=false;
        volume.ValueChanged+=(_,_)=>{if(syncing||!volume.IsEnabled)return;volumeValue.Text=$"{volume.Value:0}%";pendingVolume=true;Schedule();};
        brightness.ValueChanged+=(_,_)=>{if(syncing||!brightness.IsEnabled)return;brightnessValue.Text=$"{brightness.Value:0}%";pendingBrightness=true;Schedule();};
        mute.Click+=async (_,_)=>await ChangeMute(false);mic.Click+=async (_,_)=>await ChangeMute(true);
        wifi.Click+=async (_,_)=>await ToggleRadio(wifiRadio,"ms-settings:network-wifi");
        bluetooth.Click+=async (_,_)=>await ToggleRadio(bluetoothRadio,"ms-settings:bluetooth");
        sound.Click+=(_,_)=>OpenSettings("ms-settings:sound");display.Click+=(_,_)=>OpenSettings("ms-settings:display");
        night.Click+=(_,_)=>OpenSettings("ms-settings:nightlight");
        focus.Click+=(_,_)=>OpenSettings("ms-settings:notifications");
        delayed=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(180)};delayed.Tick+=async (_,_)=>{delayed.Stop();await WriteSliders();};
        refresh=new DispatcherTimer{Interval=TimeSpan.FromSeconds(3)};refresh.Tick+=async (_,_)=>await Read(false);
        IsVisibleChanged+=async (_,_)=>{if(IsVisible){refresh.Start();await Read(true);}else{refresh.Stop();delayed.Stop();pendingVolume=pendingBrightness=false;}};
    }
    (Slider,TextBlock) SliderRow(string label)
    {
        var line=new Grid{Height=37,Margin=new Thickness(3,1,3,1)};
        line.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(120)});
        line.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        line.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(78)});
        line.Children.Add(IslandChrome.Label(label));
        var slider=new Slider{Minimum=0,Maximum=100,IsEnabled=false,VerticalAlignment=VerticalAlignment.Center,IsMoveToPointEnabled=true,Margin=new Thickness(4,0,4,0),Foreground=IslandChrome.Highlight};
        AutomationProperties.SetName(slider,label);Grid.SetColumn(slider,1);line.Children.Add(slider);
        var value=IslandChrome.Label("—",11,IslandChrome.Muted);value.HorizontalAlignment=HorizontalAlignment.Right;Grid.SetColumn(value,2);line.Children.Add(value);
        Children.Add(line);return (slider,value);
    }
    void OpenSettings(string uri){status.Text=IslandChrome.Open(uri)?"Opened Windows settings.":"Windows settings unavailable.";}
    void Schedule(){delayed.Stop();delayed.Start();}
    static Audio ReadAudio()
    {
        string? output=null,input=null;float? v=null;bool? m=null,mm=null;
        using var devices=new MMDeviceEnumerator();
        try{using var d=devices.GetDefaultAudioEndpoint(DataFlow.Render,Role.Multimedia);output=d.ID;v=d.AudioEndpointVolume.MasterVolumeLevelScalar;m=d.AudioEndpointVolume.Mute;}catch{}
        try{using var d=devices.GetDefaultAudioEndpoint(DataFlow.Capture,Role.Communications);input=d.ID;mm=d.AudioEndpointVolume.Mute;}catch{}
        return new(output,v,m,input,mm);
    }
    static Brightness? ReadBrightness()
    {
        using var search=new ManagementObjectSearcher(@"root\WMI","SELECT * FROM WmiMonitorBrightness",new EnumerationOptions{Timeout=TimeSpan.FromSeconds(2),ReturnImmediately=true});
        using var results=search.Get();Brightness? found=null;
        foreach(ManagementObject item in results){using(item){if(item["Active"] is not true)continue;if(found!=null)return null;if(item["InstanceName"] is string id&&item["CurrentBrightness"] is byte value)found=new(id,value);}}return found;
    }
    static void SetBrightness(string expected,byte level)
    {
        if(ReadBrightness()?.Instance!=expected)throw new InvalidOperationException("Display changed.");
        using var search=new ManagementObjectSearcher(@"root\WMI","SELECT * FROM WmiMonitorBrightnessMethods",new EnumerationOptions{Timeout=TimeSpan.FromSeconds(2),ReturnImmediately=true});
        using var results=search.Get();
        foreach(ManagementObject item in results){using(item){if(item["InstanceName"] as string!=expected)continue;var result=item.InvokeMethod("WmiSetBrightness",new object[]{(uint)0,level});if(Convert.ToUInt32(result)!=0)throw new InvalidOperationException("Brightness change rejected.");return;}}
        throw new InvalidOperationException("Brightness control unavailable.");
    }
    async Task Read(bool devices)
    {
        if(busy||pendingVolume||pendingBrightness||volume.IsMouseCaptureWithin||brightness.IsMouseCaptureWithin)return;
        busy=true;
        try{
            var audio=await Task.Run(ReadAudio);
            if(!IsVisible)return;
            syncing=true;renderId=audio.RenderId;captureId=audio.CaptureId;
            volume.IsEnabled=audio.Volume!=null;volume.Value=(audio.Volume??0)*100;volumeValue.Text=audio.Volume is float v?$"{v*100:0}%":"Unavailable";
            mute.IsEnabled=audio.Muted!=null;mute.Content=audio.Muted==true?"Output muted":"Mute output";mute.Background=audio.Muted==true?IslandChrome.Selected:IslandChrome.Surface;
            mic.IsEnabled=audio.MicMuted!=null;mic.Content=audio.MicMuted==true?"Mic muted":"Mute mic";mic.Background=audio.MicMuted==true?IslandChrome.Selected:IslandChrome.Surface;
            if(devices){
                Brightness? reading=null;try{reading=await Task.Run(ReadBrightness);}catch{}
                monitorId=reading?.Instance;brightness.IsEnabled=reading!=null;brightness.Value=reading?.Value??0;brightnessValue.Text=reading==null?"Unavailable":$"{reading.Value}%";
                try{using var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(4));var radios=await Radio.GetRadiosAsync().AsTask(cancel.Token);wifiRadio=radios.Where(r=>r.Kind==RadioKind.WiFi).Take(2).ToArray() is {Length:1} w?w[0]:null;bluetoothRadio=radios.Where(r=>r.Kind==RadioKind.Bluetooth).Take(2).ToArray() is {Length:1} b?b[0]:null;}catch{wifiRadio=bluetoothRadio=null;}
                UpdateRadio(wifi,wifiRadio,"Wi-Fi");UpdateRadio(bluetooth,bluetoothRadio,"Bluetooth");
                status.Text=reading==null?"Brightness: use Display for unsupported monitors.":"Controls apply to the current Windows devices.";
            }
        }catch{status.Text="Device controls unavailable; use Windows settings.";}finally{syncing=false;busy=false;}
    }
    static void UpdateRadio(Button button,Radio? radio,string title)
    {
        button.Content=radio?.State==RadioState.On?title+" on":radio?.State==RadioState.Off?title+" off":title+" ↗";
        button.Background=radio?.State==RadioState.On?IslandChrome.Selected:IslandChrome.Surface;
    }
    async Task ToggleRadio(Radio? radio,string uri)
    {
        if(busy)return;if(radio==null||radio.State is not (RadioState.On or RadioState.Off)){OpenSettings(uri);return;}
        busy=true;
        try{
            using var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(15));
            if(await Radio.RequestAccessAsync().AsTask(cancel.Token)!=RadioAccessStatus.Allowed){OpenSettings(uri);return;}
            var target=radio.State==RadioState.On?RadioState.Off:RadioState.On;
            if(await radio.SetStateAsync(target).AsTask(cancel.Token)!=RadioAccessStatus.Allowed){OpenSettings(uri);return;}
            status.Text="Radio change requested. Windows reports "+radio.State+".";
        }catch{OpenSettings(uri);}finally{busy=false;UpdateRadio(wifi,wifiRadio,"Wi-Fi");UpdateRadio(bluetooth,bluetoothRadio,"Bluetooth");}
    }
    async Task ChangeMute(bool input)
    {
        if(busy)return;string? expected=input?captureId:renderId;if(expected==null)return;busy=true;
        try{await Task.Run(()=>{using var devices=new MMDeviceEnumerator();using var d=devices.GetDefaultAudioEndpoint(input?DataFlow.Capture:DataFlow.Render,input?Role.Communications:Role.Multimedia);if(d.ID!=expected)throw new InvalidOperationException("Device changed.");d.AudioEndpointVolume.Mute=!d.AudioEndpointVolume.Mute;});}
        catch{status.Text="Device changed or permission denied. Try again.";}finally{busy=false;}await Read(false);
    }
    async Task WriteSliders()
    {
        if(busy){Schedule();return;}if(!IsVisible){pendingBrightness=pendingVolume=false;return;}
        bool v=pendingVolume, b=pendingBrightness;pendingVolume=pendingBrightness=false;
        var id=renderId;var monitor=monitorId;float level=(float)(volume.Value/100);byte display=(byte)Math.Round(brightness.Value);
        busy=true;
        try{await Task.Run(()=>{if(v&&id!=null){using var devices=new MMDeviceEnumerator();using var d=devices.GetDefaultAudioEndpoint(DataFlow.Render,Role.Multimedia);if(d.ID!=id)throw new InvalidOperationException("Audio device changed.");d.AudioEndpointVolume.MasterVolumeLevelScalar=level;}if(b&&monitor!=null)SetBrightness(monitor,display);});}
        catch{status.Text="Device change not confirmed; use Windows settings.";}finally{busy=false;}
        if(pendingVolume||pendingBrightness)Schedule();else if(b)await Read(true);else await Read(false);
    }
}
