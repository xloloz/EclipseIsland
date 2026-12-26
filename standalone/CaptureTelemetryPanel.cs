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
        Children.Add(Note("Connect local CSV logs from PresentMon or HWiNFO. Eclipse reads them only while this panel is visible. No files or readings are uploaded."));
        presentSource = Note("PresentMon: not connected");
        Children.Add(presentSource);
        var pickPresent = ActionButton("Connect PresentMon CSV");
        Children.Add(pickPresent);
        Children.Add(Note("Exact game executable name (including .exe)"));
        gameName = new TextBox { MaxLength = 120, Foreground = Brushes.White,
            Background = new SolidColorBrush(Color.FromRgb(35,35,42)), Margin = new Thickness(0,2,0,4) };
        Children.Add(gameName);
        fps = Reading(); fps.Text = "Presented FPS / frame time unavailable";Children.Add(fps);
        graphScale=Note("Frame interval graph: no data");Children.Add(graphScale);
        var canvas=new Canvas{Width=300,Height=62,ClipToBounds=true,Background=new SolidColorBrush(Color.FromRgb(26,28,36))};
        frameTrace=new Polyline{Stroke=new SolidColorBrush(Color.FromRgb(116,183,255)),StrokeThickness=1.7};
        canvas.Children.Add(frameTrace);Children.Add(new Viewbox{Child=canvas,Height=62,Stretch=Stretch.Fill});
        gameName.TextChanged+=(_,_)=>{lastFrameSignature=null;fps.Text="Waiting for matching frame samples…";ClearGraph();};
        tempSource = Note("CPU temperature log: not connected");Children.Add(tempSource);
        var pickTemp = ActionButton("Connect HWiNFO CSV");Children.Add(pickTemp);
        tempColumns = new ComboBox { Margin = new Thickness(0,4,0,4) };Children.Add(tempColumns);
        Children.Add(Note("Select the CPU temperature sensor (for Ryzen, typically CPU Tctl/Tdie)."));
        temperature = Reading(); temperature.Text = "CPU temperature unavailable";Children.Add(temperature);
        var disconnect = ActionButton("Disconnect capture logs");Children.Add(disconnect);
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
        disconnect.Click += (_,_) => { presentPath=tempPath=null;tempColumn=-1;chosenColumn=null;tempColumns.Items.Clear();
            presentSource.Text="PresentMon: not connected";tempSource.Text="CPU temperature log: not connected";
            fps.Text="Presented FPS / frame time unavailable";temperature.Text="CPU temperature unavailable";lastFrameSignature=null;ClearGraph(); };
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
            var p=presentPath;var t=tempPath;string game=gameName.Text.Trim();
            if (p != null)
            {
                try
                {
                    var capture=await Task.Run(()=>CaptureTelemetry.Read(p));
                    if (p==presentPath && IsVisible && !safeMode())
                    {
                        if (!Fresh(capture,ref lastPresentLength,ref presentChangedAt)) {fps.Text="Capture paused or stale";ClearGraph();}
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
