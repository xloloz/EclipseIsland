using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace EclipseDesktop;

/// <summary>One replaceable transition per property. No perpetual animations or blur shaders.</summary>
internal static class IslandMotion
{
    internal static int Duration(bool enabled,bool systemAnimations,bool safe,int stability,bool reduced,bool closing=false)
        => !enabled||!systemAnimations||safe||stability>=2 ? 0 : reduced||stability==1 ? 100 : closing ? 180 : 230;

    internal static void Size(Border frame,double width,double height,int ms)
    {
        Change(frame,FrameworkElement.WidthProperty,width,ms);
        Change(frame,FrameworkElement.HeightProperty,height,ms);
    }
    static void Change(FrameworkElement element,DependencyProperty property,double to,int ms)
    {
        double from=(double)element.GetValue(property);
        if(!double.IsFinite(from))from=to;
        element.BeginAnimation(property,null);
        element.SetValue(property,to);
        if(ms>0&&Math.Abs(from-to)>.25)
            element.BeginAnimation(property,new DoubleAnimation(from,to,TimeSpan.FromMilliseconds(ms)){
                FillBehavior=FillBehavior.Stop,EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}
            },HandoffBehavior.SnapshotAndReplace);
    }
    internal static void Reveal(UIElement element,int ms)
    {
        element.BeginAnimation(UIElement.OpacityProperty,null);
        element.Opacity=1;
        if(ms>0)element.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(.72,1,TimeSpan.FromMilliseconds(Math.Min(ms,150))){FillBehavior=FillBehavior.Stop},HandoffBehavior.SnapshotAndReplace);
    }
}

/// <summary>Opaque, layered glass-inspired shading, with restrained adaptive color and a separately tinted rim.</summary>
internal sealed class IslandGlass
{
    readonly LinearGradientBrush shade=new(){StartPoint=new Point(.12,0),EndPoint=new Point(.92,1)};
    readonly LinearGradientBrush rim=new(){StartPoint=new Point(0,0),EndPoint=new Point(.75,1)};
    Color? last;
    bool lastRich,lastAnimate;
    internal Brush Surface=>shade;
    internal Brush Rim=>rim;
    internal IslandGlass(Color initial)
    {
        foreach(double offset in new[]{0,.14,.53,.85,1})shade.GradientStops.Add(new GradientStop(Colors.Black,offset));
        foreach(double offset in new[]{0,.40,1})rim.GradientStops.Add(new GradientStop(Colors.Black,offset));
        Update(initial,true,false);
    }
    internal static Color[] Palette(Color a,bool rich)
    {
        Color Mix(byte r,byte g,byte b,double amount)=>Color.FromRgb(
            (byte)Math.Round(r+(a.R-r)*amount),(byte)Math.Round(g+(a.G-g)*amount),(byte)Math.Round(b+(a.B-b)*amount));
        return rich ? new[]{Mix(32,37,55,.27),Mix(19,23,35,.15),Mix(12,15,23,.055),Mix(21,25,37,.13),Mix(29,32,45,.20)}
                    : new[]{Mix(22,25,34,.15),Mix(17,20,29,.08),Mix(12,15,22,.04),Mix(17,20,29,.08),Mix(22,25,34,.15)};
    }
    static void Tint(GradientStop stop,Color color,bool animate)
    {
        // Snapshot the actual displayed color, commit the target as the base value,
        // then let the clock expire (FillBehavior.Stop). Repeated album updates do not stack.
        var from=stop.Color;
        stop.BeginAnimation(GradientStop.ColorProperty,null);
        stop.Color=color;
        if(animate&&from!=color)
            stop.BeginAnimation(GradientStop.ColorProperty,new ColorAnimation(from,color,TimeSpan.FromMilliseconds(320)){FillBehavior=FillBehavior.Stop},HandoffBehavior.SnapshotAndReplace);
    }
    internal void Update(Color accent,bool rich,bool animate)
    {
        if(last==accent&&lastRich==rich&&lastAnimate==animate)return;
        bool run=animate&&last!=null&&(last!=accent||lastRich!=rich);
        last=accent;lastRich=rich;lastAnimate=animate;
        var palette=Palette(accent,rich);
        for(int i=0;i<palette.Length;i++)Tint(shade.GradientStops[i],palette[i],run);
        var colors=new[]{Color.FromArgb(rich?(byte)180:(byte)90,194,201,233),Color.FromArgb(105,accent.R,accent.G,accent.B),Color.FromArgb(70,96,107,137)};
        for(int i=0;i<colors.Length;i++)Tint(rim.GradientStops[i],colors[i],run);
    }
}

internal sealed class WidgetEditor : StackPanel
{
    readonly StackPanel rows=new();
    readonly Button density,reset;
    readonly TextBlock message;
    readonly IReadOnlyDictionary<string,string> names;
    readonly Action<string,bool> toggle;
    readonly Action<string,int> move;
    readonly Action<bool> setCompact;
    readonly Action restore;
    internal WidgetEditor(IReadOnlyDictionary<string,string> names,Action<string,bool> toggle,Action<string,int> move,Action<bool> compact,Action reset)
    {
        this.names=names;this.toggle=toggle;this.move=move;this.setCompact=compact;restore=reset;
        Children.Add(rows);
        var footer=new DockPanel{LastChildFill=false,Margin=new Thickness(0,3,0,0)};
        density=IslandChrome.Button("Compact cards",27);density.ToolTip="Toggle between compact and comfortable widget cards";
        this.reset=IslandChrome.Button("Restore defaults",27);
        DockPanel.SetDock(density,Dock.Left);footer.Children.Add(density);
        DockPanel.SetDock(this.reset,Dock.Right);footer.Children.Add(this.reset);
        Children.Add(footer);
        message=IslandChrome.Label("",11,IslandChrome.Muted);message.TextWrapping=TextWrapping.Wrap;message.MaxHeight=30;Children.Add(message);
        this.reset.Click+=(_,_)=>restore();
    }
    bool currentCompact;
    bool densityWired;
    internal void Refresh(IReadOnlyDictionary<string,bool> prefs,string? status=null)
    {
        rows.Children.Clear();
        var order=WidgetLayout.ReadOrder(prefs);
        for(int i=0;i<order.Length;i++)
        {
            string id=order[i];var row=new DockPanel{LastChildFill=true,Height=33,Margin=new Thickness(0,1,0,1)};
            var enable=new CheckBox{Content=names[id],Foreground=Brushes.White,IsChecked=WidgetLayout.IsEnabled(prefs,id),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(7,0,0,0)};
            AutomationProperties.SetName(enable,"Show "+names[id]);
            var up=IslandChrome.Button("↑",24);up.Width=32;up.IsEnabled=i>0;up.ToolTip="Move "+names[id]+" earlier";AutomationProperties.SetName(up,up.ToolTip.ToString());
            var down=IslandChrome.Button("↓",24);down.Width=32;down.IsEnabled=i+1<order.Length;down.ToolTip="Move "+names[id]+" later";AutomationProperties.SetName(down,down.ToolTip.ToString());
            up.Click+=(_,_)=>move(id,-1);down.Click+=(_,_)=>move(id,1);enable.Click+=(_,_)=>toggle(id,enable.IsChecked==true);
            DockPanel.SetDock(down,Dock.Right);row.Children.Add(down);DockPanel.SetDock(up,Dock.Right);row.Children.Add(up);row.Children.Add(enable);rows.Children.Add(row);
        }
        currentCompact=WidgetLayout.Compact(prefs);
        density.Content=currentCompact?"Compact ✓":"Comfortable ✓";density.Background=currentCompact?IslandChrome.Selected:IslandChrome.Surface;
        if(!densityWired){density.Click+=(_,_)=>setCompact(!currentCompact);densityWired=true;}
        message.Text=status??"Changes are saved automatically.";
        message.Foreground=status==null?IslandChrome.Muted:Brushes.Salmon;
    }
}

internal static class IslandPresentationTests
{
    internal static string SelfTest()
    {
        if(IslandMotion.Duration(true,true,false,0,false)<=0||IslandMotion.Duration(false,true,false,0,false)!=0||
          IslandMotion.Duration(true,false,false,0,false)!=0||IslandMotion.Duration(true,true,true,0,false)!=0||
          IslandMotion.Duration(true,true,false,2,false)!=0||IslandMotion.Duration(true,true,false,0,true)>=IslandMotion.Duration(true,true,false,0,false))
            throw new InvalidOperationException("Motion policy failed.");
        var frame=new Border{Width=252,Height=40};
        IslandMotion.Size(frame,482,324,230);IslandMotion.Size(frame,252,40,0);
        if(frame.Width!=252||frame.Height!=40||frame.HasAnimatedProperties)throw new InvalidOperationException("Interrupted transition did not settle.");
        var glass=new IslandGlass(Colors.DeepSkyBlue);glass.Update(Colors.Red,true,true);glass.Update(Colors.Gold,false,false);
        var stops=((LinearGradientBrush)glass.Surface).GradientStops;
        if(stops.Any(s=>s.HasAnimatedProperties)||!stops.Select(s=>s.Color).SequenceEqual(IslandGlass.Palette(Colors.Gold,false)))throw new InvalidOperationException("Glass palette cancellation.");
        foreach(var color in new[]{Colors.White,Colors.Red,Colors.Lime,Colors.Blue,Colors.Black})
        foreach(bool rich in new[]{true,false})
        foreach(var c in IslandGlass.Palette(color,rich))
            if(c.A!=255||Math.Max(c.R,Math.Max(c.G,c.B))>120)throw new InvalidOperationException("Glass palette too bright for legible text.");
        var prefs=new Dictionary<string,bool>{{"unrelated",false}};
        var names=WidgetLayout.DefaultOrder.ToDictionary(x=>x,x=>x);
        var editor=new WidgetEditor(names,(id,enabled)=>{},(id,dir)=>{},compact=>{},()=>{});
        editor.Refresh(prefs);
        editor.Measure(new Size(IslandChrome.Width-26,double.PositiveInfinity));
        if(editor.DesiredSize.Height>WidgetLayout.EditorHeight-80)throw new InvalidOperationException("Widget editor overflow: "+editor.DesiredSize);
        for(int count=0;count<=6;count++)foreach(bool compact in new[]{true,false})
        {
            var grid=new System.Windows.Controls.Primitives.UniformGrid{Columns=2};
            for(int i=0;i<count;i++)grid.Children.Add(IslandChrome.Button("Test widget",WidgetLayout.CardHeight(compact)));
            grid.Measure(new Size(IslandChrome.Width-26,double.PositiveInfinity));
            if(grid.DesiredSize.Height+80>WidgetLayout.HubHeight(count,compact))throw new InvalidOperationException("Widget hub overflow.");
        }
        WidgetLayout.Move(prefs,"music",-1);if(WidgetLayout.ReadOrder(prefs)[0]!="music")throw new InvalidOperationException("Move by widget ID.");
        prefs[WidgetLayout.EnabledKey("clock")]=false;prefs[WidgetLayout.CompactKey]=true;
        WidgetLayout.Reset(prefs);
        if(!WidgetLayout.ReadOrder(prefs).SequenceEqual(WidgetLayout.DefaultOrder)||!WidgetLayout.IsEnabled(prefs,"clock")||WidgetLayout.Compact(prefs)||prefs["unrelated"])throw new InvalidOperationException("Widget reset modified unrelated settings.");
        return "Motion interruption, reduced animation, adaptive glass contrast, widget editor size, density, move and reset checks passed.";
    }
}
