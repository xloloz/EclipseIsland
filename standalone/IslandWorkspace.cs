using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WinClip = Windows.ApplicationModel.DataTransfer.Clipboard;
using ClipItem = Windows.ApplicationModel.DataTransfer.ClipboardHistoryItem;
using Formats = Windows.ApplicationModel.DataTransfer.StandardDataFormats;

namespace EclipseDesktop;

// Timers use monotonic elapsed time: correcting the Windows clock does not
// complete a timer early or postpone a reminder. No background worker is needed.
internal sealed class WorkspaceSchedule
{
    internal sealed record Reminder(string Title,long Due);
    internal sealed record Alert(string Title,string Kind);
    internal readonly List<Reminder> Reminders=new();
    internal readonly List<Alert> Alerts=new();
    internal int DurationMinutes {get;private set;}=25;
    long? until;
    long remaining=25*60000;
    internal bool Running=>until.HasValue;
    internal long Remaining(long now)=>Math.Max(0,until.HasValue?until.Value-now:remaining);
    internal void Toggle(long now){if(Running){remaining=Remaining(now);until=null;}else{if(remaining==0)remaining=DurationMinutes*60000L;until=now+remaining;}}
    internal void Reset(int minutes){DurationMinutes=Math.Clamp(minutes,1,120);until=null;remaining=DurationMinutes*60000L;}
    internal bool Add(string title,int minutes,long now)
    {
        title=title.Trim();if(title.Length==0||title.Length>80||minutes<1||minutes>1440||Reminders.Count>=12)return false;
        Reminders.Add(new(title,now+minutes*60000L));return true;
    }
    internal List<Alert> Tick(long now)
    {
        var due=new List<Alert>();
        if(until.HasValue&&Remaining(now)==0){until=null;remaining=0;due.Add(new("Focus session complete","Focus"));}
        foreach(var r in Reminders.Where(r=>r.Due<=now).ToArray()){Reminders.Remove(r);due.Add(new(r.Title,"Reminder"));}
        foreach(var a in due){Alerts.Insert(0,a);if(Alerts.Count>24)Alerts.RemoveAt(Alerts.Count-1);}
        return due;
    }
}
internal static class WorkspaceShelf
{
    internal static bool LocalPath(string? path)
    {
        if(string.IsNullOrWhiteSpace(path)||path.Length>1024)return false;
        // Only ordinary drive-qualified paths; do not resolve network/UNC/device paths.
        return path.Length>=3&&char.IsAsciiLetter(path[0])&&path[1]==':'&&(path[2]=='\\'||path[2]=='/')&&Path.IsPathFullyQualified(path);
    }
    internal static void Add(List<string> entries,IEnumerable<string> paths)
    {
        foreach(var p in paths){if(entries.Count>=24)break;if(LocalPath(p)&&!entries.Contains(p,StringComparer.OrdinalIgnoreCase))entries.Add(p);}
    }
}
internal static class EclipseTheme
{
    internal static readonly string[] Names={"Adaptive","Obsidian","Aurora","Orchid","Ember","Glacier"};
    static readonly Color[] Colors={ColorsFallback(),Color.FromRgb(168,181,202),Color.FromRgb(65,218,178),Color.FromRgb(180,143,250),Color.FromRgb(255,143,89),Color.FromRgb(100,187,255)};
    static Color ColorsFallback()=>Color.FromRgb(158,155,172);
    internal static int Selected(IDictionary<string,bool> prefs){for(int i=1;i<Names.Length;i++)if(prefs.TryGetValue("islandTheme:"+Names[i],out bool on)&&on)return i;return 0;}
    internal static void Select(IDictionary<string,bool> prefs,int index){foreach(var name in Names)prefs.Remove("islandTheme:"+name);if(index>0&&index<Names.Length)prefs["islandTheme:"+Names[index]]=true;}
    internal static Color Resolve(int index,Color art,bool adaptive)=>index>0&&index<Colors.Length?Colors[index]:adaptive?art:Color.FromRgb(30,215,96);
}
internal sealed class IslandWorkspace:StackPanel,IDisposable
{
    internal const int ExpandedHeight=400;
    readonly Button[] tabs=new Button[5];
    readonly StackPanel[] pages=new StackPanel[5];
    readonly List<string> shelf=new();
    readonly List<(ClipItem Item,string Kind,string Label)> clips=new();
    readonly WorkspaceSchedule schedule=new();
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(1)};
    readonly StackPanel clipRows=new(),shelfRows=new(),reminderRows=new(),alertRows=new();
    readonly TextBlock clipStatus=IslandChrome.Label("Load Windows history when you need it.",11,IslandChrome.Muted),
        shelfStatus=IslandChrome.Label("Only references are kept. No files are moved or deleted.",11,IslandChrome.Muted),
        countdown=IslandChrome.Label("25:00",34),focusStatus=IslandChrome.Label("Choose a focus duration.",11,IslandChrome.Muted),
        alertStatus=IslandChrome.Label("Local Eclipse reminders and focus alerts.",11,IslandChrome.Muted);
    readonly TextBox reminderTitle=new(){MaxLength=80,FontSize=12,Margin=new Thickness(3),Height=30,VerticalContentAlignment=VerticalAlignment.Center};
    readonly TextBox reminderMinutes=new(){Text="10",MaxLength=4,Width=45,Margin=new Thickness(3),Height=30,VerticalContentAlignment=VerticalAlignment.Center};
    Button? toggle;
    int section,clipPage,shelfPage,reminderPage,alertPage,clipGeneration;
    string filter="All";
    bool disposed,loading;
    internal bool IsBusy {get;private set;}
    internal string FocusSummary
    {
        get{long seconds=(schedule.Remaining(Now)+999)/1000;return $"{seconds/60:00}:{seconds%60:00} · {schedule.Reminders.Count} due later";}
    }
    internal event Action<string>? AlertRaised;
    static long Now=>Environment.TickCount64;
    static Button ActionButton(string name,Action action,double height=29)
    {
        var b=IslandChrome.Button(name,height);b.Click+=(_,_)=>action();return b;
    }
    static UniformGrid Row(params UIElement[] items){var row=new UniformGrid{Columns=items.Length};foreach(var item in items)row.Children.Add(item);return row;}
    static StackPanel Page()=>new(){Margin=new Thickness(12,4,12,8)};
    static TextBlock Heading(string title)=>IslandChrome.Label(title,15);
    static void Entry(StackPanel rows,string title,string detail,params Button[] actions)
    {
        var grid=new Grid{Margin=new Thickness(3,2,3,2),Height=36};
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        var texts=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(7,0,4,0)};
        texts.Children.Add(IslandChrome.Label(title,12));texts.Children.Add(IslandChrome.Label(detail,10,IslandChrome.Muted));grid.Children.Add(texts);
        int i=1;foreach(var button in actions){grid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});Grid.SetColumn(button,i++);grid.Children.Add(button);}
        rows.Children.Add(new Border{Background=IslandChrome.Surface,BorderBrush=IslandChrome.Edge,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(8),Child=grid});
    }
    static int LastPage(int count,int size)=>Math.Max(0,(count-1)/size);
    static void Pager(StackPanel rows,int page,int count,int size,Action<int> change)
    {
        var prev=ActionButton("‹",()=>change(page-1),25);prev.IsEnabled=page>0;
        var next=ActionButton("›",()=>change(page+1),25);next.IsEnabled=page<LastPage(count,size);
        var label=IslandChrome.Label(count==0?"No items":$"{page*size+1}–{Math.Min(count,(page+1)*size)} of {count}",11,IslandChrome.Muted);label.HorizontalAlignment=HorizontalAlignment.Center;
        rows.Children.Add(Row(prev,label,next));
    }
    internal IslandWorkspace(StackPanel launcher)
    {
        var toolbar=new UniformGrid{Columns=5,Margin=new Thickness(9,0,9,2)};
        var names=new[]{"Launch","Clipboard","Shelf","Focus","Alerts"};
        for(int i=0;i<names.Length;i++){int index=i;tabs[i]=ActionButton(names[i],()=>ShowSection(index),28);tabs[i].FontSize=11;toolbar.Children.Add(tabs[i]);}
        Children.Add(toolbar);
        pages[0]=launcher;for(int i=1;i<5;i++)pages[i]=Page();
        foreach(var page in pages)Children.Add(page);
        BuildClipboard();BuildShelf();BuildFocus();BuildAlerts();
        timer.Tick+=(_,_)=>Tick();
        IsVisibleChanged+=(_,_)=>{if(!IsVisible)ForgetClipboard();};
        ShowSection(0);
    }
    internal void ShowSection(int index)
    {
        if(index<0||index>=pages.Length)return;
        if(section==1&&index!=1)ForgetClipboard();
        section=index;
        for(int i=0;i<pages.Length;i++){pages[i].Visibility=i==section?Visibility.Visible:Visibility.Collapsed;IslandChrome.Select(tabs[i],i==section);}
        if(index==2)RenderShelf();if(index==3)RenderFocus(true);if(index==4)RenderAlerts();
    }
    void BuildClipboard()
    {
        var p=pages[1];p.Children.Add(Heading("Windows clipboard history"));
        p.Children.Add(Row(ActionButton("Load history",()=>LoadClipboard()),ActionButton("Hide history",ForgetClipboard),ActionButton("Settings",()=>IslandChrome.Open("ms-settings:clipboard"))));
        var filters=new UniformGrid{Columns=5};
        foreach(var name in new[]{"All","Text","Link","Image","Files"})filters.Children.Add(ActionButton(name,()=>{filter=name;clipPage=0;RenderClipboard();},24));
        p.Children.Add(filters);p.Children.Add(clipRows);p.Children.Add(clipStatus);RenderClipboard();
    }
    void ForgetClipboard(){clipGeneration++;clips.Clear();clipPage=0;loading=false;clipStatus.Text="History hidden. Windows history is unchanged.";RenderClipboard();}
    async void LoadClipboard()
    {
        if(loading||disposed)return;int generation=++clipGeneration;loading=true;clips.Clear();clipPage=0;clipStatus.Text="Reading Windows history…";RenderClipboard();
        try
        {
            var result=await WinClip.GetHistoryItemsAsync();
            if(generation!=clipGeneration||disposed)return;
            if(result.Status.ToString()!="Success"){clipStatus.Text=result.Status.ToString()=="ClipboardHistoryDisabled"?"Enable Windows clipboard history in Settings.":"Windows history access is unavailable. Try Win+V.";return;}
            foreach(var item in result.Items.Take(24))
            {
                if(generation!=clipGeneration||disposed)return;
                try
                {
                    var content=item.Content;string kind=content.Contains(Formats.StorageItems)?"Files":content.Contains(Formats.Bitmap)?"Image":content.Contains(Formats.WebLink)?"Link":content.Contains(Formats.Text)?"Text":"Other";
                    string title=kind;
                    if(kind=="Text"||kind=="Link"){
                        if(content.Contains(Formats.Text)){var text=await content.GetTextAsync();if(generation!=clipGeneration||disposed)return;var trimmed=text.Trim();if(trimmed.Length>160)trimmed=trimmed.Substring(0,160);title=string.Join(" ",trimmed.Split(new[]{'\r','\n','\t'},StringSplitOptions.RemoveEmptyEntries));if(Uri.TryCreate(title,UriKind.Absolute,out var uri)&&(uri.Scheme=="http"||uri.Scheme=="https"))kind="Link";}
                        else if(kind=="Link"){var uri=await content.GetWebLinkAsync();if(generation!=clipGeneration||disposed)return;title=uri.Host;}
                    }
                    clips.Add((item,kind,string.IsNullOrWhiteSpace(title)?kind:title));
                }catch{/* An unavailable item is omitted. */}
            }
            clipStatus.Text=clips.Count==0?"No history items. Copy something and try again.":"Select Copy to restore an item. Not saved by Eclipse.";
        }catch{if(generation==clipGeneration&&!disposed)clipStatus.Text="Windows history unavailable. Open Settings or use Win+V.";}
        finally{if(generation==clipGeneration&&!disposed){loading=false;RenderClipboard();}}
    }
    void RenderClipboard()
    {
        clipRows.Children.Clear();var items=clips.Where(c=>filter=="All"||c.Kind==filter).ToList();clipPage=Math.Clamp(clipPage,0,LastPage(items.Count,4));
        foreach(var c in items.Skip(clipPage*4).Take(4))Entry(clipRows,c.Label,c.Kind,ActionButton("Copy",()=>{try{clipStatus.Text=WinClip.SetHistoryItemAsContent(c.Item).ToString()=="Success"?"Copied.":"Copy unavailable. Reload history.";}catch{clipStatus.Text="Windows could not restore this item.";}}));
        Pager(clipRows,clipPage,items.Count,4,i=>{clipPage=i;RenderClipboard();});
    }
    void BuildShelf()
    {
        var p=pages[2];p.AllowDrop=true;p.Background=Brushes.Transparent;p.Children.Add(Heading("File shelf · drop files or folders here"));
        p.Children.Add(Row(ActionButton("Add files",()=>PickFiles()),ActionButton("Add folder",()=>PickFolder()),ActionButton("Clear shelf",()=>{shelf.Clear();RenderShelf();})));
        p.Children.Add(shelfRows);p.Children.Add(shelfStatus);
        p.DragOver+=(_,e)=>{e.Effects=e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;};
        p.Drop+=(_,e)=>{if(e.Data.GetData(DataFormats.FileDrop) is string[] files){WorkspaceShelf.Add(shelf,files);RenderShelf();}e.Handled=true;};
        RenderShelf();
    }
    void PickFiles(){IsBusy=true;try{var d=new Microsoft.Win32.OpenFileDialog{Multiselect=true,CheckFileExists=true};if(d.ShowDialog()==true)WorkspaceShelf.Add(shelf,d.FileNames);}catch{shelfStatus.Text="File selection unavailable.";}finally{IsBusy=false;RenderShelf();}}
    void PickFolder(){IsBusy=true;try{using var d=new System.Windows.Forms.FolderBrowserDialog();if(d.ShowDialog()==System.Windows.Forms.DialogResult.OK)WorkspaceShelf.Add(shelf,new[]{d.SelectedPath});}catch{shelfStatus.Text="Folder selection unavailable.";}finally{IsBusy=false;RenderShelf();}}
    void RenderShelf()
    {
        shelfRows.Children.Clear();shelfPage=Math.Clamp(shelfPage,0,LastPage(shelf.Count,4));
        foreach(var path in shelf.Skip(shelfPage*4).Take(4).ToArray()){
            string title=Path.GetFileName(path.TrimEnd('\\','/'));if(string.IsNullOrEmpty(title))title=path;
            var copy=ActionButton("Copy",()=>{try{var paths=new System.Collections.Specialized.StringCollection();paths.Add(path);Clipboard.SetFileDropList(paths);shelfStatus.Text="File reference copied. Paste in File Explorer.";}catch{shelfStatus.Text="Clipboard unavailable.";}}); 
            var remove=ActionButton("Remove",()=>{shelf.Remove(path);RenderShelf();});
            var drag=IslandChrome.Button("Drag",29);Point start=default;
            drag.PreviewMouseLeftButtonDown+=(_,e)=>start=e.GetPosition(drag);
            drag.PreviewMouseMove+=(_,e)=>{if(e.LeftButton!=MouseButtonState.Pressed)return;var pos=e.GetPosition(drag);if(Math.Abs(pos.X-start.X)<SystemParameters.MinimumHorizontalDragDistance&&Math.Abs(pos.Y-start.Y)<SystemParameters.MinimumVerticalDragDistance)return;IsBusy=true;try{DragDrop.DoDragDrop(drag,new DataObject(DataFormats.FileDrop,new[]{path}),DragDropEffects.Copy);}catch{shelfStatus.Text="Drag unavailable.";}finally{IsBusy=false;}};
            Entry(shelfRows,title,"Local reference",drag,copy,remove);
        }
        Pager(shelfRows,shelfPage,shelf.Count,4,i=>{shelfPage=i;RenderShelf();});
    }
    void BuildFocus()
    {
        var p=pages[3];p.Children.Add(Heading("Focus timer"));
        var row=new Grid();row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});row.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});row.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        row.Children.Add(countdown);toggle=ActionButton("Start",()=>{schedule.Toggle(Now);RenderFocus(false);UpdateTimer();});Grid.SetColumn(toggle,1);row.Children.Add(toggle);
        var reset=ActionButton("Reset",()=>{schedule.Reset(schedule.DurationMinutes);RenderFocus(false);UpdateTimer();});Grid.SetColumn(reset,2);row.Children.Add(reset);p.Children.Add(row);
        p.Children.Add(Row(new[]{5,25,50,75}.Select(min=>(UIElement)ActionButton(min+" min",()=>{if(schedule.Running){focusStatus.Text="Pause or reset the timer first.";return;}schedule.Reset(min);RenderFocus(false);UpdateTimer();},24)).ToArray()));
        p.Children.Add(Heading("Reminders"));
        var entry=new DockPanel();var add=ActionButton("Add",()=>{if(!int.TryParse(reminderMinutes.Text,out int min)||!schedule.Add(reminderTitle.Text,min,Now)){focusStatus.Text="Enter a title and 1–1440 minutes (max 12).";return;}reminderTitle.Clear();focusStatus.Text="Reminder scheduled.";reminderPage=0;RenderFocus(true);UpdateTimer();});DockPanel.SetDock(add,Dock.Right);entry.Children.Add(add);
        var unit=IslandChrome.Label("min",11,IslandChrome.Muted);DockPanel.SetDock(unit,Dock.Right);entry.Children.Add(unit);DockPanel.SetDock(reminderMinutes,Dock.Right);entry.Children.Add(reminderMinutes);reminderTitle.ToolTip="Reminder title";reminderMinutes.ToolTip="Minutes from now";entry.Children.Add(reminderTitle);p.Children.Add(entry);p.Children.Add(reminderRows);p.Children.Add(focusStatus);RenderFocus(true);
    }
    void RenderFocus(bool list)
    {
        long seconds=(schedule.Remaining(Now)+999)/1000;countdown.Text=$"{seconds/60:00}:{seconds%60:00}";if(toggle!=null)toggle.Content=schedule.Running?"Pause":"Start";
        if(!list)return;reminderRows.Children.Clear();var items=schedule.Reminders.OrderBy(r=>r.Due).ToList();reminderPage=Math.Clamp(reminderPage,0,LastPage(items.Count,2));
        foreach(var r in items.Skip(reminderPage*2).Take(2))Entry(reminderRows,r.Title,$"In {Math.Max(1,(r.Due-Now+59999)/60000)} min",ActionButton("Cancel",()=>{schedule.Reminders.Remove(r);RenderFocus(true);UpdateTimer();}));
        Pager(reminderRows,reminderPage,items.Count,2,i=>{reminderPage=i;RenderFocus(true);});
    }
    void BuildAlerts(){var p=pages[4];p.Children.Add(Heading("Eclipse alerts"));p.Children.Add(Row(ActionButton("Clear local alerts",()=>{schedule.Alerts.Clear();RenderAlerts();}),ActionButton("Windows settings",()=>IslandChrome.Open("ms-settings:notifications"))));p.Children.Add(alertRows);p.Children.Add(alertStatus);RenderAlerts();}
    void RenderAlerts()
    {
        alertRows.Children.Clear();alertPage=Math.Clamp(alertPage,0,LastPage(schedule.Alerts.Count,4));
        foreach(var a in schedule.Alerts.Skip(alertPage*4).Take(4).ToArray()){
            var done=ActionButton("Done",()=>{schedule.Alerts.Remove(a);RenderAlerts();});
            if(a.Kind=="Reminder")Entry(alertRows,a.Title,a.Kind,ActionButton("Snooze 10m",()=>{if(schedule.Add(a.Title,10,Now)){schedule.Alerts.Remove(a);RenderAlerts();UpdateTimer();}else alertStatus.Text="Reminder list is full.";}),done);
            else Entry(alertRows,a.Title,a.Kind,done);
        }
        Pager(alertRows,alertPage,schedule.Alerts.Count,4,i=>{alertPage=i;RenderAlerts();});
    }
    void Tick(){var due=schedule.Tick(Now);if(section==3&&IsVisible)RenderFocus(due.Count>0);if(due.Count>0){if(section==4&&IsVisible)RenderAlerts();foreach(var a in due)try{AlertRaised?.Invoke(a.Title);}catch{}}UpdateTimer();}
    void UpdateTimer(){if(!disposed&&(schedule.Running||schedule.Reminders.Count>0)){if(!timer.IsEnabled)timer.Start();}else timer.Stop();}
    public void Dispose(){disposed=true;timer.Stop();ForgetClipboard();shelf.Clear();schedule.Alerts.Clear();schedule.Reminders.Clear();}
    internal static string SelfTest()
    {
        var s=new WorkspaceSchedule();s.Reset(1);s.Toggle(1000);s.Toggle(31000);if(s.Remaining(90000)!=30000)throw new InvalidOperationException("Pause");s.Toggle(100000);
        if(s.Tick(129999).Count!=0||s.Tick(130000).Count!=1||s.Tick(131000).Count!=0)throw new InvalidOperationException("Timer deadline");
        if(!s.Add("Test",1,200000)||s.Add(" ",1,200000)||s.Tick(260000).Count!=1)throw new InvalidOperationException("Reminder validation");
        var files=new List<string>();WorkspaceShelf.Add(files,new[]{@"C:\test.txt",@"c:\TEST.txt",@"\\server\share\test.txt","relative.txt"});if(files.Count!=1)throw new InvalidOperationException("Shelf path rules");
        var settings=new Dictionary<string,bool>();EclipseTheme.Select(settings,3);if(EclipseTheme.Selected(settings)!=3||EclipseTheme.Resolve(3,Colors.Red,true)==Colors.Red)throw new InvalidOperationException("Theme selection");EclipseTheme.Select(settings,0);if(EclipseTheme.Selected(settings)!=0)throw new InvalidOperationException("Theme reset");
        using var workspace=new IslandWorkspace(IslandChrome.Tools());
        WorkspaceShelf.Add(workspace.shelf,Enumerable.Range(1,6).Select(i=>@"C:\test"+i+".txt"));
        for(int i=0;i<5;i++){workspace.ShowSection(i);workspace.Measure(new Size(IslandChrome.Width-2,double.PositiveInfinity));if(workspace.DesiredSize.Width>IslandChrome.Width-2||workspace.DesiredSize.Height>ExpandedHeight-34)throw new InvalidOperationException($"Workspace section {i} overflow: {workspace.DesiredSize}");}
        return "Workspace timer, reminder, local file policy, theme and five paged layout checks passed. No clipboard or user files accessed.";
    }
}
