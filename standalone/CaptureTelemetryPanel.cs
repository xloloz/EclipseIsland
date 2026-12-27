using System;
using System.IO;
using System.Linq;
using Polyline = System.Windows.Shapes.Polyline;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

// All monitoring is explicitly attached for this session; paths never leave the machine.
internal sealed class CaptureTelemetryPanel : StackPanel
{
    private readonly Func<bool> safeMode;
    private readonly Func<bool> gaming;
    private readonly DispatcherTimer timer;
    private readonly TextBox gameName;
    private readonly ComboBox tempColumns;
    private readonly TextBlock fps, temperature, presentSource, tempSource, graphScale;
    private readonly Polyline frameTrace;
    private string? lastFrameSignature;
    private DateTime lastFrameChanged;
    private string? presentPath, tempPath;
    private long lastPresentLength = -1, lastTempLength = -1;
    private DateTime presentChangedAt, tempChangedAt;
    private bool busy;
    private readonly TextBlock nativeSensors;
    private readonly CheckBox nativeEnabled;
    private DateTime nextNative;
    private readonly StackPanel advanced = new();
    private bool autoConnect = true;
    private DateTime nextDiscovery;
    private bool autoGame = true;
    private int tempColumn = -1;
    private string? chosenColumn;
    private bool loadingColumns;

    private static TextBlock Note(string text) => new() { Text = text, Foreground = Brushes.Silver,
        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4) };
    private static TextBlock Reading() => new() { Foreground = Brushes.White,
        FontWeight = FontWeights.SemiBold, FontSize = 15, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 8) };
    private static Button ActionButton(string label) => new() { Content = label, Height = 30,
        HorizontalAlignment = HorizontalAlignment.Stretch, Background = new SolidColorBrush(Color.FromRgb(48, 50, 62)),
        Foreground = Brushes.White, Margin = new Thickness(0, 4, 0, 4), BorderThickness = new Thickness(0) };

    internal CaptureTelemetryPanel(Func<bool> safeMode, Func<bool> gaming)
    {
        this.safeMode = safeMode;
        this.gaming = gaming;
        Children.Add(new TextBlock { Text = "Optional live game & CPU sensors", Foreground = Brushes.White,
            FontWeight = FontWeights.SemiBold, FontSize = 16, Margin = new Thickness(0, 10, 0, 4) });
        nativeSensors=Reading();nativeSensors.Text="Hardware sensors: enable to read local temperatures";Children.Add(nativeSensors);
        nativeEnabled=new CheckBox{Content="Enable integrated hardware sensors",Foreground=Brushes.White,IsChecked=false};Children.Add(nativeEnabled);
        var advancedToggle=new Expander{Header="Advanced external capture / FPS",Foreground=Brushes.Silver,Content=advanced,IsExpanded=false};Children.Add(advancedToggle);
        advanced.Children.Add(Note("Automatically find recent compatible CSV logs in Documents, Downloads and the Eclipse capture folder. Capture tools must already be logging. No readings are uploaded."));
        presentSource = Note("PresentMon: not connected");
        advanced.Children.Add(presentSource);
        var automatic = new CheckBox { Content="Automatically connect local capture logs", IsChecked=true, Foreground=Brushes.White }; advanced.Children.Add(automatic);
        automatic.Checked+=(_,_)=>{autoConnect=true;nextDiscovery=DateTime.MinValue;}; automatic.Unchecked+=(_,_)=>autoConnect=false;
        var pickPresent = ActionButton("Connect PresentMon CSV");
        advanced.Children.Add(pickPresent);
        advanced.Children.Add(Note("Exact game executable name (including .exe)"));
        gameName = new TextBox { MaxLength = 120, Foreground = Brushes.White,
            Background = new SolidColorBrush(Color.FromRgb(35,35,42)), Margin = new Thickness(0,2,0,4) };
        advanced.Children.Add(gameName);
        fps = Reading(); fps.Text = "Presented FPS / frame time unavailable";advanced.Children.Add(fps);
        graphScale=Note("Frame interval graph: no data");advanced.Children.Add(graphScale);
        var canvas=new Canvas{Width=300,Height=62,ClipToBounds=true,Background=new SolidColorBrush(Color.FromRgb(26,28,36))};
        frameTrace=new Polyline{Stroke=new SolidColorBrush(Color.FromRgb(116,183,255)),StrokeThickness=1.7};
        canvas.Children.Add(frameTrace);advanced.Children.Add(new Viewbox{Child=canvas,Height=62,Stretch=Stretch.Fill});
        var detectGame = new CheckBox { Content="Automatically select a captured game (when unambiguous)", IsChecked=true, Foreground=Brushes.White }; advanced.Children.Add(detectGame); detectGame.Checked+=(_,_)=>autoGame=true;detectGame.Unchecked+=(_,_)=>autoGame=false;
        gameName.TextChanged+=(_,_)=>{lastFrameSignature=null;fps.Text="Waiting for matching frame samples…";ClearGraph();};
        tempSource = Note("CPU temperature log: not connected");advanced.Children.Add(tempSource);
        var pickTemp = ActionButton("Connect HWiNFO CSV");advanced.Children.Add(pickTemp);
        tempColumns = new ComboBox { Margin = new Thickness(0,4,0,4) };advanced.Children.Add(tempColumns);
        advanced.Children.Add(Note("Select the CPU temperature sensor (for Ryzen, typically CPU Tctl/Tdie)."));
        temperature = Reading(); temperature.Text = "CPU temperature unavailable";advanced.Children.Add(temperature);
        var disconnect = ActionButton("Disconnect capture logs");advanced.Children.Add(disconnect);
        timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += async (_,_) => await Refresh();
        IsVisibleChanged += async (_,_) => { if (IsVisible) { timer.Start(); await Refresh(); } else { timer.Stop(); } };
        Unloaded += (_,_) => timer.Stop();
        Loaded += (_,_) => { if (IsVisible) timer.Start(); };
        pickPresent.Click += async (_,_) => { string? p = Pick(); if (p == null) return; presentPath = p;
            lastPresentLength = -1;lastFrameSignature=null; ClearGraph(); presentSource.Text = "PresentMon: " + Path.GetFileName(p); fps.Text = "Waiting for capture…"; await Refresh(); };
        pickTemp.Click += async (_,_) => { string? p = Pick(); if (p == null) return; tempPath = p;
            lastTempLength = -1;tempColumn = -1;chosenColumn = null;tempColumns.Items.Clear();tempSource.Text = "Temperature log: " + Path.GetFileName(p); await Refresh(); };
        tempColumns.SelectionChanged += async (_,_) => { if (loadingColumns) return;
            if (tempColumns.SelectedItem is SensorChoice choice) { tempColumn=choice.Index;chosenColumn=choice.Name; }
            else { tempColumn=-1;chosenColumn=null; } await Refresh(); };
        disconnect.Click += (_,_) => { automatic.IsChecked=false; presentPath=tempPath=null;tempColumn=-1;chosenColumn=null;tempColumns.Items.Clear();
            presentSource.Text="PresentMon: not connected";tempSource.Text="CPU temperature log: not connected";
            fps.Text="Presented FPS / frame time unavailable";temperature.Text="CPU temperature unavailable";lastFrameSignature=null;ClearGraph(); };
    }
    private static string ReadNativeSensors()
    {
        var computer=new LibreHardwareMonitor.Hardware.Computer{IsCpuEnabled=true,IsGpuEnabled=true};
        try
        {
            computer.Open();
            var readings=new System.Collections.Generic.List<string>();
            foreach(var hardware in computer.Hardware)
            {
                hardware.Update();
                foreach(var sensor in hardware.Sensors)
                    if(sensor.SensorType==LibreHardwareMonitor.Hardware.SensorType.Temperature && sensor.Value is float v && float.IsFinite(v))
                        readings.Add($"{hardware.Name} · {sensor.Name}: {v:0.0} °C");
            }
            return readings.Count==0?"No supported temperature sensors available.":string.Join("\n",readings.Take(12));
        }
        catch{return "Integrated sensors unavailable on this PC.";}
        finally{try{computer.Close();}catch{}}
    }
    private static string? TryChooseGame(CaptureTelemetry.Capture capture)
    {
        int col=Array.FindIndex(capture.Columns,x=>x.Equals("Application",StringComparison.OrdinalIgnoreCase));
        if(col<0)return null;
        var names=capture.Rows.Select(x=>x[col]).Where(x=>x.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToArray();
        return names.Length==1?names[0]:null;
    }
    private static (string? present,string? temp) Discover()
    {
        string? present=null,temp=null;
        var roots=new[]{Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads"),Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"EclipseIsland","Captures")};
        foreach(var root in roots)
        {
            try {
                if(!Directory.Exists(root)||new DriveInfo(Path.GetPathRoot(root)!).DriveType!=DriveType.Fixed||(File.GetAttributes(root)&FileAttributes.ReparsePoint)!=0)continue;
                foreach(var file in Directory.EnumerateFiles(root,"*.csv").Take(100).Select(x=>new FileInfo(x)).Where(x=>(x.Attributes&FileAttributes.ReparsePoint)==0&&DateTime.UtcNow-x.LastWriteTimeUtc<TimeSpan.FromSeconds(15)).OrderByDescending(x=>x.LastWriteTimeUtc).Take(8))
                {
                    try {
                        var cap=CaptureTelemetry.Read(file.FullName);
                        if(present==null&&new[]{"Application","ProcessID","SwapChainAddress","MsBetweenPresents"}.All(x=>cap.Columns.Contains(x,StringComparer.OrdinalIgnoreCase)))present=file.FullName;
                        if(temp==null&&cap.Columns.Any(x=>CaptureTelemetry.IsTemperatureColumn(x)&&(x.Contains("Tctl/Tdie",StringComparison.OrdinalIgnoreCase)||x.Contains("CPU Package",StringComparison.OrdinalIgnoreCase))))temp=file.FullName;
                    }catch{}
                    if(present!=null&&temp!=null)return(present,temp);
                }
            }catch{}
        }
        return(present,temp);
    }
    private sealed record SensorChoice(int Index, string Name)
    {
        public override string ToString() => Name + $" (column {Index + 1})";
    }
    static string? Pick()
    {
        var dialog = new OpenFileDialog { Filter="CSV capture (*.csv)|*.csv",CheckFileExists=true,
            Multiselect=false,Title="Choose a local capture log" };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
    static bool Fresh(CaptureTelemetry.Capture capture, ref long previousLength, ref DateTime changedAt)
    {
        var now=DateTime.UtcNow;
        if (previousLength == -1) { previousLength=capture.Length;changedAt=capture.WriteTimeUtc; }
        else if (previousLength != capture.Length) { previousLength=capture.Length;changedAt=now; }
        return now - changedAt <= TimeSpan.FromSeconds(15) && changedAt <= now.AddSeconds(5);
    }
    private void ClearGraph(){frameTrace.Points.Clear();graphScale.Text="Frame interval graph: no data";}
    private void DrawGraph(double[] samples)
    {
        if(samples.Length<2){ClearGraph();return;}
        double max=Math.Max(10,Math.Ceiling(samples.Max()/10)*10);
        var points=new PointCollection();
        for(int i=0;i<samples.Length;i++)points.Add(new Point(300d*i/(samples.Length-1),61-60*samples[i]/max));
        frameTrace.Points=points;
        graphScale.Text=$"Frame interval · 0–{max:0} ms · last {samples.Length} frames";
    }
    private async Task Refresh()
    {
        if (busy || !IsVisible) return;
        if (safeMode()) { fps.Text="Paused in safe mode";temperature.Text="Paused in safe mode";ClearGraph();return; }
        var desired=TimeSpan.FromSeconds(gaming()?6:3);if(timer.Interval!=desired)timer.Interval=desired;
        busy=true;
        try
        {
            if(nativeEnabled.IsChecked==true && DateTime.UtcNow>=nextNative)
            {
                nextNative=DateTime.UtcNow.AddSeconds(30);
                nativeSensors.Text=await Task.Run(ReadNativeSensors);
            }
            else if(nativeEnabled.IsChecked!=true)nativeSensors.Text="Integrated hardware sensors disabled";
            if(!advanced.IsVisible)return;
            if(autoConnect && DateTime.UtcNow>=nextDiscovery && (presentPath==null||tempPath==null))
            {
                nextDiscovery=DateTime.UtcNow.AddSeconds(20);
                var found=await Task.Run(Discover);
                if(!IsVisible||!autoConnect)return;
                if(presentPath==null&&found.present!=null){presentPath=found.present;lastPresentLength=-1;presentSource.Text="PresentMon: "+Path.GetFileName(presentPath);}
                if(tempPath==null&&found.temp!=null){tempPath=found.temp;lastTempLength=-1;tempSource.Text="Temperature log: "+Path.GetFileName(tempPath);}
            }
            var p=presentPath;var t=tempPath;string game=gameName.Text.Trim();
            if (p != null)
            {
                try
                {
                    var capture=await Task.Run(()=>CaptureTelemetry.Read(p));
                    if (p==presentPath && IsVisible && !safeMode())
                    {
                        if (!Fresh(capture,ref lastPresentLength,ref presentChangedAt)) {fps.Text="Capture paused or stale";ClearGraph();}
                        else if (autoGame && game.Length==0 && TryChooseGame(capture) is string detected) { gameName.Text=detected; }
                        else if (game.Length==0) {fps.Text="Enter the exact game process name.";ClearGraph();}
                        else if (game==gameName.Text.Trim())
                        {
                            var f=CaptureTelemetry.ReadFrames(capture,game);
                            if(f==null){fps.Text="Waiting for matching frame samples…"; ClearGraph();}
                            else {
                                if(lastFrameSignature!=f.LatestSignature){lastFrameSignature=f.LatestSignature;lastFrameChanged=DateTime.UtcNow;}
                                if(DateTime.UtcNow-lastFrameChanged>TimeSpan.FromSeconds(15)){fps.Text="No new frames for the selected game";ClearGraph();}
                                else {
                                    fps.Text=$"{f.Fps:0.0} presented FPS · {f.MeanMs:0.00} ms avg\n{f.P95Ms:0.00} ms P95 · {f.Count} recent presents\n{f.Application} · PID {f.ProcessId} (dominant swap chain)";
                                    DrawGraph(f.RecentMs);
                                }
                            }
                        }
                    }
                }
                catch (Exception ex) { if(p==presentPath){fps.Text=ex is FormatException?ex.Message:"Cannot read capture; confirm the CSV is running locally.";ClearGraph();} }
            }
            if (t != null)
            {
                try
                {
                    var capture=await Task.Run(()=>CaptureTelemetry.Read(t));
                    if(t!=tempPath||!IsVisible||safeMode())return;
                    if(tempColumns.Items.Count==0)
                    {
                        loadingColumns=true;
                        try { for(int i=0;i<capture.Columns.Length;i++) if(CaptureTelemetry.IsTemperatureColumn(capture.Columns[i]))
                            tempColumns.Items.Add(new SensorChoice(i,capture.Columns[i])); }
                        finally { loadingColumns=false; }
                        var preferred=tempColumns.Items.OfType<SensorChoice>().FirstOrDefault(x=>x.Name.Contains("Tctl/Tdie",StringComparison.OrdinalIgnoreCase)) ?? tempColumns.Items.OfType<SensorChoice>().FirstOrDefault(x=>x.Name.Contains("CPU Package",StringComparison.OrdinalIgnoreCase));
                        if(preferred!=null){tempColumns.SelectedItem=preferred;tempColumn=preferred.Index;chosenColumn=preferred.Name;}
                    }
                    if (!Fresh(capture,ref lastTempLength,ref tempChangedAt)) temperature.Text="Sensor log paused or stale";
                    else if (tempColumn < 0 || tempColumn>=capture.Columns.Length || capture.Columns[tempColumn]!=chosenColumn)
                        temperature.Text=tempColumns.Items.Count==0?"No Celsius sensor columns found.":"Select the CPU temperature column.";
                    else temperature.Text=CaptureTelemetry.ReadTemperature(capture,tempColumn) is double c?$"{c:0.0} °C · {chosenColumn}":"CPU temperature reading unavailable";
                }
                catch { if(t==tempPath)temperature.Text="Cannot read sensor log; confirm HWiNFO logging is active."; }
            }
        }
        finally {busy=false;}
    }
}
