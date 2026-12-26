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
  var window = new Window { Title="Eclipse Island Alpha", Width=420, Height=90, WindowStyle=WindowStyle.None, ResizeMode=ResizeMode.NoResize, Topmost=true, ShowInTaskbar=false, Background=Brushes.Transparent, AllowsTransparency=true };
  var area=SystemParameters.WorkArea;
  window.Left=area.Left+(area.Width-window.Width)/2; window.Top=area.Top+8;
  var panel=new StackPanel { Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center };
  panel.Children.Add(new TextBlock { Text="Eclipse Island  •  Alpha", Foreground=Brushes.White, FontSize=18, VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(12) });
  var hide=new Button { Content="Hide", Margin=new Thickness(5), Padding=new Thickness(8) };
  var exit=new Button { Content="Exit", Margin=new Thickness(5), Padding=new Thickness(8) };
  panel.Children.Add(hide); panel.Children.Add(exit);
  window.Content=new Border { Background=new SolidColorBrush(Color.FromRgb(20,20,24)), CornerRadius=new CornerRadius(24), Child=panel };
  using var tray=new Forms.NotifyIcon { Icon=System.Drawing.SystemIcons.Application, Text="Eclipse Island Alpha", Visible=true };
  using var menu=new Forms.ContextMenuStrip();
  menu.Items.Add("Show",null,(_,_)=>window.Show());
  menu.Items.Add("Hide",null,(_,_)=>window.Hide());
  menu.Items.Add("Exit",null,(_,_)=>app.Shutdown());
  tray.ContextMenuStrip=menu; tray.DoubleClick+=(_,_)=>window.Show();
  hide.Click+=(_,_)=>window.Hide(); exit.Click+=(_,_)=>app.Shutdown();
  window.Closed+=(_,_)=>app.Shutdown();
  if (Array.Exists(args,a=>a=="--smoke-test")) {
   window.Loaded+=(_,_)=> { var timer=new System.Windows.Threading.DispatcherTimer { Interval=TimeSpan.FromSeconds(1) }; timer.Tick+=(_,_)=>{timer.Stop(); exit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}; timer.Start(); };
  }
  window.Show(); app.Run(); tray.Visible=false;
 }
}