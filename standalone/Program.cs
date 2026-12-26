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
  var window = new Window { Title="Eclipse Island Alpha", Width=320, Height=48, WindowStyle=WindowStyle.None, ResizeMode=ResizeMode.NoResize, Topmost=true, ShowInTaskbar=false, Background=Brushes.Transparent, AllowsTransparency=true };
  var area=SystemParameters.WorkArea;
  window.Left=area.Left+(area.Width-window.Width)/2; window.Top=area.Top+8;
  var panel=new StackPanel { Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center };
  panel.Children.Add(new TextBlock { Text="Eclipse Island  •  Alpha 2", Foreground=Brushes.White, FontSize=15, VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(12) });
  var hide=new Button { Content="Hide", Margin=new Thickness(5), Padding=new Thickness(8) };
  var exit=new Button { Content="Exit", Margin=new Thickness(5), Padding=new Thickness(8) };
  panel.Children.Add(hide); panel.Children.Add(exit);
  foreach(var b in new[]{hide,exit}) { b.Background=new SolidColorBrush(Color.FromRgb(42,42,48)); b.Foreground=Brushes.White; b.BorderThickness=new Thickness(0); b.Visibility=Visibility.Collapsed; }
  bool isExpanded=false;
  var collapseTimer=new System.Windows.Threading.DispatcherTimer { Interval=TimeSpan.FromMilliseconds(300) };
  void Expand(bool expanded) {
   if(isExpanded==expanded) return;
   isExpanded=expanded;
   hide.Visibility=exit.Visibility=expanded?Visibility.Visible:Visibility.Collapsed;
   double width=expanded?460:320, height=expanded?90:48;
   var duration=new Duration(TimeSpan.FromMilliseconds(180));
   window.BeginAnimation(Window.WidthProperty,new System.Windows.Media.Animation.DoubleAnimation(width,duration));
   window.BeginAnimation(Window.HeightProperty,new System.Windows.Media.Animation.DoubleAnimation(height,duration));
   window.BeginAnimation(Window.LeftProperty,new System.Windows.Media.Animation.DoubleAnimation(area.Left+(area.Width-width)/2,duration));
  }
  collapseTimer.Tick+=(_,_)=> { collapseTimer.Stop(); if(!window.IsMouseOver) Expand(false); };
  window.MouseEnter+=(_,_)=> { collapseTimer.Stop(); Expand(true); };
  window.MouseLeave+=(_,_)=> { collapseTimer.Stop(); collapseTimer.Start(); };
  window.Deactivated+=(_,_)=> { if(!window.IsMouseOver) { collapseTimer.Stop(); collapseTimer.Start(); } };
  window.Content=new Border { Background=new SolidColorBrush(Color.FromRgb(8,8,10)), CornerRadius=new CornerRadius(24), Child=panel };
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