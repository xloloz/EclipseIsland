using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Forms = System.Windows.Forms;
internal static class Program {
 [STAThread] static void Main(string[] args) {
  using var mutex = new System.Threading.Mutex(true, "Local\\EclipseIslandStandaloneAlpha", out bool first);
  if (!first) return;
  var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
  var window = new Window { Title="Eclipse Island Alpha", Width=480, Height=112, ShowActivated=false, WindowStyle=WindowStyle.None, ResizeMode=ResizeMode.NoResize, Topmost=true, ShowInTaskbar=false, Background=Brushes.Transparent, AllowsTransparency=true };
  var area=SystemParameters.WorkArea;
  window.Left=area.Left+(area.Width-window.Width)/2; window.Top=area.Top+8;
  var panel=new StackPanel { Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center };
  panel.Children.Add(new TextBlock { Text="Eclipse Island  •  Alpha 2.2", Foreground=Brushes.White, FontSize=15, VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(12) });
  var hide=new Button { Content="Hide", Margin=new Thickness(5), Padding=new Thickness(8) };
  var exit=new Button { Content="Exit", Margin=new Thickness(5), Padding=new Thickness(8) };
  panel.Children.Add(hide); panel.Children.Add(exit);
  foreach(var b in new[]{hide,exit}) { b.Background=new SolidColorBrush(Color.FromRgb(42,42,48)); b.Foreground=Brushes.White; b.BorderThickness=new Thickness(0); b.Visibility=Visibility.Visible; b.Opacity=0; b.IsHitTestVisible=false; }
  var bubble=new Border { Width=320, Height=48, HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Top, Background=new SolidColorBrush(Color.FromRgb(8,8,10)), CornerRadius=new CornerRadius(24), Child=panel, ClipToBounds=true };
  var root=new Grid(); root.Children.Add(bubble); window.Content=root;
  bool isExpanded=false;
  var collapseTimer=new System.Windows.Threading.DispatcherTimer { Interval=TimeSpan.FromMilliseconds(350) };
  void Expand(bool expanded) {
   if(isExpanded==expanded) return;
   isExpanded=expanded;
   double width=expanded?460:320, height=expanded?90:48;
   var duration=new Duration(TimeSpan.FromMilliseconds(expanded?420:360));
   var ease=new System.Windows.Media.Animation.CubicEase { EasingMode=System.Windows.Media.Animation.EasingMode.EaseInOut };
   bubble.BeginAnimation(FrameworkElement.WidthProperty,new System.Windows.Media.Animation.DoubleAnimation(bubble.Width,width,duration){EasingFunction=ease});
   bubble.BeginAnimation(FrameworkElement.HeightProperty,new System.Windows.Media.Animation.DoubleAnimation(bubble.Height,height,duration){EasingFunction=ease});
   foreach(var button in new[]{hide,exit}) {
    if(expanded) { button.Visibility=Visibility.Visible; button.Opacity=0; }
    button.IsHitTestVisible=expanded;
    button.BeginAnimation(UIElement.OpacityProperty,new System.Windows.Media.Animation.DoubleAnimation(expanded?1:0,new Duration(TimeSpan.FromMilliseconds(220))) { BeginTime=TimeSpan.FromMilliseconds(expanded?160:0) });
   }
  }
  collapseTimer.Tick+=(_,_)=> { collapseTimer.Stop(); if(!bubble.IsMouseOver) Expand(false); };
  bubble.MouseEnter+=(_,_)=> { collapseTimer.Stop(); Expand(true); };
  bubble.MouseLeave+=(_,_)=> { collapseTimer.Stop(); collapseTimer.Start(); };
  using var tray=new Forms.NotifyIcon { Icon=System.Drawing.SystemIcons.Application, Text="Eclipse Island Alpha", Visible=true };
  using var menu=new Forms.ContextMenuStrip();
  menu.Items.Add("Show",null,(_,_)=>window.Show());
  menu.Items.Add("Hide",null,(_,_)=>window.Hide());
  menu.Items.Add("Exit",null,(_,_)=>app.Shutdown());
  tray.ContextMenuStrip=menu; tray.DoubleClick+=(_,_)=>window.Show();
  hide.Click+=(_,_)=>window.Hide(); exit.Click+=(_,_)=>app.Shutdown();
  window.Closed+=(_,_)=>app.Shutdown();
  if (Array.Exists(args,a=>a=="--smoke-test")) {
   window.Loaded+=(_,_)=> { var timer=new System.Windows.Threading.DispatcherTimer { Interval=TimeSpan.FromSeconds(1) }; timer.Tick+=(_,_)=>{timer.Stop(); Expand(true); exit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}; timer.Start(); };
  }
  window.Show(); app.Run(); tray.Visible=false;
 }
}