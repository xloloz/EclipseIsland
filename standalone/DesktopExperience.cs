using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

namespace EclipseDesktop;

internal static class DesktopPreferences
{
    internal static readonly string[] Cards={"clock","world","weather","focus","system","music","power","network"};
    internal static readonly string[] CardNames={"Clock & date","World clock","Weather","Focus & reminders","CPU & memory","Now playing","Battery & power","Network"};
    internal static readonly string[] Zones={"Tokyo","New York","London","Mexico City","UTC","Los Angeles"};
    static readonly string[] ZoneIds={"Tokyo Standard Time","Eastern Standard Time","GMT Standard Time","Central Standard Time (Mexico)","UTC","Pacific Standard Time"};
    internal static bool On(IReadOnlyDictionary<string,bool> p,string key,bool fallback=false)=>p.TryGetValue(key,out bool v)?v:fallback;
    internal static int Choice(IReadOnlyDictionary<string,bool> p,string key,int count,int fallback=0){for(int i=0;i<count;i++)if(On(p,key+":"+i))return i;return fallback;}
    internal static void Choose(Dictionary<string,bool> p,string key,int count,int index){for(int i=0;i<count;i++)p.Remove(key+":"+i);if(index>=0&&index<count)p[key+":"+index]=true;}
    internal static string CardName(string id)=>CardNames[Array.IndexOf(Cards,id)];
    internal static bool CardOn(IReadOnlyDictionary<string,bool> p,string id)=>On(p,"deskWidget:"+id,Array.IndexOf(Cards,id)<4);
    internal static string[] Order(IReadOnlyDictionary<string,bool> p)
    {
        var result=new List<string>();
        for(int i=0;i<Cards.Length;i++)foreach(var id in Cards)if(On(p,"deskRank:"+i+":"+id)&&!result.Contains(id)){result.Add(id);break;}
        foreach(var id in Cards)if(!result.Contains(id))result.Add(id);
        return result.ToArray();
    }
    internal static void Move(Dictionary<string,bool> p,string id,int delta)
    {
        if(delta!=1&&delta!=-1)return;var order=Order(p);int i=Array.IndexOf(order,id);int j=i+delta;if(i<0||j<0||j>=order.Length)return;
        (order[i],order[j])=(order[j],order[i]);
        foreach(var k in p.Keys.Where(k=>k.StartsWith("deskRank:",StringComparison.Ordinal)).ToArray())p.Remove(k);
        for(int rank=0;rank<order.Length;rank++)p["deskRank:"+rank+":"+order[rank]]=true;
    }
    internal static void ResetWidgets(Dictionary<string,bool> p){foreach(var k in p.Keys.Where(k=>k.StartsWith("deskWidget:",StringComparison.Ordinal)||k.StartsWith("deskRank:",StringComparison.Ordinal)||k.StartsWith("deskLocation:",StringComparison.Ordinal)||k.StartsWith("deskZone:",StringComparison.Ordinal)||k=="deskCompact"||k=="deskTopmost").ToArray())p.Remove(k);}
    internal static string WorldTime(int zone,DateTime utc)
    {
        try{return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc,DateTimeKind.Utc),TimeZoneInfo.FindSystemTimeZoneById(ZoneIds[Math.Clamp(zone,0,ZoneIds.Length-1)] )).ToString("h:mm tt",System.Globalization.CultureInfo.InvariantCulture);}catch{return "Unavailable";}
    }
}
internal sealed record DockOptions(int Align,int Size,bool Music,bool Quick,bool Widgets,bool Tools,bool Clock)
{
    internal static DockOptions Read(IReadOnlyDictionary<string,bool> p)=>new(DesktopPreferences.Choice(p,"dockAlign",3,1),DesktopPreferences.Choice(p,"dockSize",3,1),DesktopPreferences.On(p,"dockMusic",true),DesktopPreferences.On(p,"dockQuick",true),DesktopPreferences.On(p,"dockWidgets",false),DesktopPreferences.On(p,"dockTools",false),DesktopPreferences.On(p,"dockClock",true));
    internal double Width=>Size==0?620:Size==2?960:760;
}

internal sealed class DesktopWidgetEditor : StackPanel
{
    readonly Dictionary<string,bool> prefs;
    readonly Func<Action,bool> change;
    readonly StackPanel rows=new();
    readonly TextBlock status=IslandChrome.Label("",11,IslandChrome.Muted);
    int page;
    internal DesktopWidgetEditor(Dictionary<string,bool> prefs,Func<Action,bool> change)
    {
        this.prefs=prefs;this.change=change;Children.Add(rows);Children.Add(status);Refresh();
    }
    Button B(string label,Action action,int height=27){var b=IslandChrome.Button(label,height);b.Click+=(_,_)=>action();return b;}
    UniformGrid Choices(string key,string[] names,int fallback)
    {
        var grid=new UniformGrid{Columns=names.Length};int chosen=DesktopPreferences.Choice(prefs,key,names.Length,fallback);
        for(int i=0;i<names.Length;i++){int n=i;var b=B(names[i],()=>Edit(()=>DesktopPreferences.Choose(prefs,key,names.Length,n)));IslandChrome.Select(b,chosen==i);grid.Children.Add(b);}return grid;
    }
    CheckBox Toggle(string key,string label,bool fallback=false){var check=new CheckBox{Content=label,Foreground=Brushes.White,IsChecked=DesktopPreferences.On(prefs,key,fallback),Margin=new Thickness(4,4,4,4)};check.Click+=(_,_)=>Edit(()=>prefs[key]=check.IsChecked==true);return check;}
    void Edit(Action action){bool ok=change(action);Refresh();status.Text=ok?"Saved on this PC.":"Could not save; previous settings kept.";}
    internal void Refresh()
    {
        rows.Children.Clear();
        rows.Children.Add(Toggle("desktopWidgets","Show desktop widgets"));
        var nav=new UniformGrid{Columns=3};var names=new[]{"Cards","Placement","World clock"};
        for(int i=0;i<names.Length;i++){int n=i;var b=B(names[i],()=>{page=n;Refresh();});IslandChrome.Select(b,(page==3?0:page)==i);nav.Children.Add(b);}rows.Children.Add(nav);
        if(page==0||page==3)
        {
            int start=page==3?4:0;var order=DesktopPreferences.Order(prefs);
            foreach(string id in order.Skip(start).Take(4)){
                int n=Array.IndexOf(order,id);var row=new DockPanel{Height=31};
                var down=B("↓",()=>Edit(()=>DesktopPreferences.Move(prefs,id,1)),24);down.Width=29;down.IsEnabled=n<order.Length-1;DockPanel.SetDock(down,Dock.Right);row.Children.Add(down);
                var up=B("↑",()=>Edit(()=>DesktopPreferences.Move(prefs,id,-1)),24);up.Width=29;up.IsEnabled=n>0;DockPanel.SetDock(up,Dock.Right);row.Children.Add(up);
                var check=new CheckBox{Content=DesktopPreferences.CardName(id),Foreground=Brushes.White,IsChecked=DesktopPreferences.CardOn(prefs,id),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(6,0,0,0)};check.Click+=(_,_)=>Edit(()=>prefs["deskWidget:"+id]=check.IsChecked==true);row.Children.Add(check);rows.Children.Add(row);
            }
            rows.Children.Add(B(page==3?"‹ Cards 1–4":"Cards 5–8 ›",()=>{page=page==3?0:3;Refresh();}));
            rows.Children.Add(B("Reset widget layout",()=>Edit(()=>DesktopPreferences.ResetWidgets(prefs))));
        }
        else if(page==1)
        {
            rows.Children.Add(IslandChrome.Label("Primary screen · position",12,IslandChrome.Highlight));
            rows.Children.Add(Choices("deskLocation",new[]{"Left top","Right top","Left center","Right center"},1));
            rows.Children.Add(Toggle("deskCompact","Compact size"));
            rows.Children.Add(Toggle("deskTopmost","Keep above other windows"));
            rows.Children.Add(IslandChrome.Label("Widgets hide during detected games and fullscreen apps.",11,IslandChrome.Muted));
        }
        else
        {
            rows.Children.Add(IslandChrome.Label("Choose a second timezone",12,IslandChrome.Highlight));
            var zoneGrid=new UniformGrid{Columns=2};int selected=DesktopPreferences.Choice(prefs,"deskZone",DesktopPreferences.Zones.Length);
            for(int i=0;i<DesktopPreferences.Zones.Length;i++){int n=i;var b=B(DesktopPreferences.Zones[i],()=>Edit(()=>DesktopPreferences.Choose(prefs,"deskZone",DesktopPreferences.Zones.Length,n)));IslandChrome.Select(b,selected==i);zoneGrid.Children.Add(b);}rows.Children.Add(zoneGrid);
        }
    }
}

internal sealed class DesktopWidgetsWindow:Window,IDisposable
{
    readonly Dictionary<string,bool> prefs;
    readonly Func<bool> canShow;
    readonly Func<string> weather,system,music,focus;
    readonly Func<Color> accent;
    readonly Action<string> open;
    readonly Action disable;
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(2)};
    readonly IslandGlass glass=new(Color.FromRgb(138,161,255));
    readonly StackPanel cards=new();
    readonly TextBlock pageText=IslandChrome.Label("",11,IslandChrome.Muted);
    readonly Button previous,next;
    readonly Dictionary<string,(TextBlock Value,TextBlock Hint)> labels=new();
    bool enabled,disposed;
    int page,shownCount,perPage=4;
    string layoutKey="";
    internal DesktopWidgetsWindow(Dictionary<string,bool> prefs,Func<bool> canShow,Func<string> weather,Func<string> system,Func<string> music,Func<string> focus,Func<Color> accent,Action<string> open,Action disable)
    {
        this.prefs=prefs;this.canShow=canShow;this.weather=weather;this.system=system;this.music=music;this.focus=focus;this.accent=accent;this.open=open;this.disable=disable;
        Title="Eclipse Widgets";ShowInTaskbar=false;ShowActivated=false;WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;AllowsTransparency=true;Background=Brushes.Transparent;
        var outer=new StackPanel{Margin=new Thickness(8)};
        var header=new DockPanel{Height=29};
        var hide=IslandChrome.Button("×",23);hide.Width=29;hide.ToolTip="Hide desktop widgets";hide.Click+=(_,_)=>disable();DockPanel.SetDock(hide,Dock.Right);header.Children.Add(hide);
        var gear=IslandChrome.Button("⚙",23);gear.Width=29;gear.ToolTip="Customize desktop widgets";gear.Click+=(_,_)=>open("edit");DockPanel.SetDock(gear,Dock.Right);header.Children.Add(gear);
        header.Children.Add(IslandChrome.Label("DESKTOP",11,IslandChrome.Highlight));outer.Children.Add(header);outer.Children.Add(cards);
        var footer=new DockPanel{Height=27};previous=IslandChrome.Button("‹",23);previous.Width=30;previous.Click+=(_,_)=>{page=Math.Max(0,page-1);Refresh(true);};DockPanel.SetDock(previous,Dock.Left);footer.Children.Add(previous);
        next=IslandChrome.Button("›",23);next.Width=30;next.Click+=(_,_)=>{page++;Refresh(true);};DockPanel.SetDock(next,Dock.Right);footer.Children.Add(next);pageText.TextAlignment=TextAlignment.Center;footer.Children.Add(pageText);outer.Children.Add(footer);
        Content=new Border{CornerRadius=new CornerRadius(18),BorderBrush=glass.Rim,Background=glass.Surface,BorderThickness=new Thickness(1),Child=outer,ClipToBounds=true};
        timer.Tick+=(_,_)=>Tick();Closing+=(_,e)=>{if(!disposed){e.Cancel=true;disable();}};
    }
    internal static Rect Bounds(Rect work,int anchor,bool compact,int count)
    {
        double width=Math.Max(1,Math.Min(compact?226:270,work.Width-16));
        double height=Math.Max(1,Math.Min(work.Height-16,74+Math.Max(1,count)*(compact?64:82)));
        double left=anchor is 0 or 2?work.Left+8:work.Right-width-8;
        double top=anchor>=2?work.Top+(work.Height-height)/2:work.Top+8;
        return new Rect(left,top,width,height);
    }
    static int PerPage(Rect work,bool compact)=>Math.Clamp((int)Math.Floor((work.Height-90)/(compact?64:82)),1,4);
    internal void Enable(bool value)
    {
        if(disposed)return;enabled=value;if(!value){timer.Stop();Hide();return;}if(!timer.IsEnabled)timer.Start();Tick();
    }
    internal void SettingsChanged(){layoutKey="";if(enabled)Tick();}
    void Tick()
    {
        if(!enabled||disposed)return;
        if(!canShow()||DockNative.CoversPrimary()){if(IsVisible)Hide();return;}
        try{Topmost=DesktopPreferences.On(prefs,"deskTopmost");glass.Update(accent(),true,false);Refresh(false);if(!IsVisible)Show();}catch{if(IsVisible)Hide();}
    }
    void Refresh(bool force)
    {
        bool compact=DesktopPreferences.On(prefs,"deskCompact");Rect work=SystemParameters.WorkArea;perPage=PerPage(work,compact);
        var order=DesktopPreferences.Order(prefs).Where(id=>DesktopPreferences.CardOn(prefs,id)).ToArray();
        page=Math.Clamp(page,0,Math.Max(0,(order.Length-1)/perPage));var visible=order.Skip(page*perPage).Take(perPage).ToArray();
        string key=compact+":"+string.Join(",",visible);
        if(force||key!=layoutKey){
            layoutKey=key;cards.Children.Clear();labels.Clear();shownCount=visible.Length;
            foreach(var id in visible){
                var panel=new StackPanel{Margin=new Thickness(9,4,9,4),HorizontalAlignment=HorizontalAlignment.Stretch};
                panel.Children.Add(IslandChrome.Label(DesktopPreferences.CardName(id).ToUpperInvariant(),10,IslandChrome.Highlight));
                var value=IslandChrome.Label("—",compact?16:20);value.FontWeight=FontWeights.SemiBold;panel.Children.Add(value);
                var hint=IslandChrome.Label("",10,IslandChrome.Muted);hint.Visibility=compact?Visibility.Collapsed:Visibility.Visible;panel.Children.Add(hint);
                var button=IslandChrome.Button("",compact?58:76);button.Margin=new Thickness(2,3,2,3);button.Padding=new Thickness(0);button.HorizontalContentAlignment=HorizontalAlignment.Stretch;button.Content=panel;button.Click+=(_,_)=>open(id);cards.Children.Add(button);labels[id]=(value,hint);
            }
            if(visible.Length==0){var b=IslandChrome.Button("Choose widgets",54);b.Click+=(_,_)=>open("edit");cards.Children.Add(b);}
        }
        previous.IsEnabled=page>0;next.IsEnabled=(page+1)*perPage<order.Length;pageText.Text=order.Length==0?"No cards":$"{page*perPage+1}–{Math.Min(order.Length,(page+1)*perPage)} of {order.Length}";
        var r=Bounds(work,DesktopPreferences.Choice(prefs,"deskLocation",4,1),compact,shownCount);
        if(Width!=r.Width)Width=r.Width;if(Height!=r.Height)Height=r.Height;if(Left!=r.Left)Left=r.Left;if(Top!=r.Top)Top=r.Top;
        foreach(var (id,l) in labels)
        {
            string value="",hint="";var now=DateTime.Now;
            switch(id)
            {
                case "clock":value=now.ToString("h:mm tt");hint=now.ToString("ddd, MMM d");break;
                case "world":int zone=DesktopPreferences.Choice(prefs,"deskZone",DesktopPreferences.Zones.Length);value=DesktopPreferences.WorldTime(zone,DateTime.UtcNow);hint=DesktopPreferences.Zones[zone];break;
                case "weather":value=weather();hint="Last requested weather";break;
                case "focus":value=focus();hint="Open focus & reminders";break;
                case "system":value=system();hint="CPU · RAM · recent sample";break;
                case "music":value=music();hint="Open media controls";break;
                case "power":var p=Forms.SystemInformation.PowerStatus;value=(p.BatteryChargeStatus&Forms.BatteryChargeStatus.NoSystemBattery)!=0?"AC power":p.BatteryChargeStatus==Forms.BatteryChargeStatus.Unknown?"Unavailable":$"{Math.Clamp(p.BatteryLifePercent,0,1)*100:0}%";hint=p.PowerLineStatus==Forms.PowerLineStatus.Online?"Plugged in":p.PowerLineStatus==Forms.PowerLineStatus.Offline?"On battery":"Power status unknown";break;
                case "network":value=System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable()?"Connected":"Offline";hint="Local network availability";break;
            }
            if(l.Value.Text!=value)l.Value.Text=value;if(l.Hint.Text!=hint)l.Hint.Text=hint;l.Value.ToolTip=value;
        }
    }
    public void Dispose(){if(disposed)return;disposed=true;timer.Stop();Close();}
    internal static string SelfTest()
    {
        var p=new Dictionary<string,bool>{{"unrelated",true}};DesktopPreferences.Move(p,"clock",1);if(DesktopPreferences.Order(p)[1]!="clock")throw new InvalidOperationException("Widget ordering");
        DesktopPreferences.Choose(p,"deskLocation",4,3);if(DesktopPreferences.Choice(p,"deskLocation",4,1)!=3)throw new InvalidOperationException("Widget location");
        p["deskWidget:power"]=true;DesktopPreferences.ResetWidgets(p);if(DesktopPreferences.CardOn(p,"power")||!p["unrelated"])throw new InvalidOperationException("Widget reset");
        if(DesktopPreferences.WorldTime(0,new DateTime(2026,1,1,0,0,0,DateTimeKind.Utc))!="9:00 AM")throw new InvalidOperationException("World timezone");
        foreach(var work in new[]{new Rect(0,0,1920,1030),new Rect(-1280,20,1280,720),new Rect(0,0,640,440)})
        foreach(int anchor in Enumerable.Range(0,4))foreach(bool compact in new[]{false,true}){int count=PerPage(work,compact);var r=Bounds(work,anchor,compact,count);if(r.Left<work.Left||r.Top<work.Top||r.Right>work.Right||r.Bottom>work.Bottom)throw new InvalidOperationException("Widget bounds");}
        var editor=new DesktopWidgetEditor(p,_=>true);editor.Measure(new Size(430,double.PositiveInfinity));if(editor.DesiredSize.Height>350)throw new InvalidOperationException("Widget editor overflow");
        return "Desktop widget ordering, placement, timezone, reset and editor layout passed.";
    }
}
