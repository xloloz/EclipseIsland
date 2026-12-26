using System;
using NAudio.CoreAudioApi;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Forms = System.Windows.Forms;
internal static class Program {
 [System.Runtime.InteropServices.DllImport("user32.dll")]
 static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
 static void Media(byte key) { keybd_event(key,0,0,UIntPtr.Zero); keybd_event(key,0,2,UIntPtr.Zero); }
 static class VM {
  [System.Runtime.InteropServices.DllImport("VoicemeeterRemote64.dll")] internal static extern int VBVMR_Login();
  [System.Runtime.InteropServices.DllImport("VoicemeeterRemote64.dll")] internal static extern int VBVMR_Logout();
  [System.Runtime.InteropServices.DllImport("VoicemeeterRemote64.dll")] internal static extern int VBVMR_IsParametersDirty();
  [System.Runtime.InteropServices.DllImport("VoicemeeterRemote64.dll",CharSet=System.Runtime.InteropServices.CharSet.Ansi)] internal static extern int VBVMR_GetParameterFloat(string name,out float value);
  [System.Runtime.InteropServices.DllImport("VoicemeeterRemote64.dll",CharSet=System.Runtime.InteropServices.CharSet.Ansi)] internal static extern int VBVMR_SetParameterFloat(string name,float value);
 }
 [STAThread] static void Main(string[] args) {
  using var mutex = new System.Threading.Mutex(true, "Local\\EclipseIslandStandaloneAlpha", out bool first);
  if (!first) return;
  var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
  var window = new Window { Title="Eclipse Island Alpha", Width=480, Height=280, ShowActivated=false, WindowStyle=WindowStyle.None, ResizeMode=ResizeMode.NoResize, Topmost=true, ShowInTaskbar=false, Background=Brushes.Transparent, AllowsTransparency=true };
  var area=SystemParameters.WorkArea;
  window.Left=area.Left+(area.Width-window.Width)/2; window.Top=area.Top+8;
  var panel=new StackPanel { Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center };
  panel.Children.Add(new TextBlock { Text="Eclipse Island  •  Alpha 3.5", Foreground=Brushes.White, FontSize=15, VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(12) });
  var hide=new Button { Content="Hide", Margin=new Thickness(5), Padding=new Thickness(8) };
  var exit=new Button { Content="Exit", Margin=new Thickness(5), Padding=new Thickness(8) };
  var bars=new StackPanel { Orientation=Orientation.Horizontal, VerticalAlignment=VerticalAlignment.Center };
  var meters=new Border[5]; for(int i=0;i<5;i++){meters[i]=new Border{Width=4,Height=3,Margin=new Thickness(2,0,2,0),CornerRadius=new CornerRadius(2),Background=new SolidColorBrush(Color.FromRgb(30,215,96))};bars.Children.Add(meters[i]);}
  panel.Children.Add(bars); panel.Children.Add(hide); panel.Children.Add(exit);
  foreach(var b in new[]{hide,exit}) { b.Background=new SolidColorBrush(Color.FromRgb(42,42,48)); b.Foreground=Brushes.White; b.BorderThickness=new Thickness(0); b.Visibility=Visibility.Visible; b.Opacity=0; b.IsHitTestVisible=false; }
  var mediaPanel=new StackPanel { Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Center, Opacity=0, IsHitTestVisible=false };
  foreach(var item in new (string label,byte key)[]{("⏮",0xB1),("▶ / Ⅱ",0xB3),("⏭",0xB0)}) {
   var control=new Button { Content=item.label, Foreground=Brushes.White, Background=new SolidColorBrush(Color.FromRgb(42,42,48)), BorderThickness=new Thickness(0), Margin=new Thickness(3), Padding=new Thickness(8) };
   byte key=item.key; control.Click+=(_,_)=>Media(key); mediaPanel.Children.Add(control);
  }
  using var devices=new MMDeviceEnumerator();
  var volume=new Slider { Minimum=0,Maximum=100,Width=220,Margin=new Thickness(8),Foreground=new SolidColorBrush(Color.FromRgb(30,215,96)),IsMoveToPointEnabled=true };
  var volumeText=new TextBlock { Foreground=Brushes.White,VerticalAlignment=VerticalAlignment.Center,Text="Volume" };
  var volumeRow=new StackPanel { Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center };volumeRow.Children.Add(volume);volumeRow.Children.Add(volumeText);
  var output=new ComboBox { Width=310,Margin=new Thickness(4),DisplayMemberPath="FriendlyName" };
  var endpoints=devices.EnumerateAudioEndPoints(DataFlow.Render,DeviceState.Active);
  foreach(var endpoint in endpoints) output.Items.Add(endpoint);
  try { using var def=devices.GetDefaultAudioEndpoint(DataFlow.Render,Role.Multimedia); foreach(MMDevice endpoint in output.Items) if(endpoint.ID==def.ID) output.SelectedItem=endpoint; } catch {}
  if(output.SelectedIndex<0&&output.Items.Count>0)output.SelectedIndex=0;
  var nativeRow=new StackPanel { Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center };
  foreach(var item in new (string label,byte key)[]{("Windows Vol −",0xAE),("Windows Vol +",0xAF)}) {var b=new Button{Content=item.label,Margin=new Thickness(4)};byte k=item.key;b.Click+=(_,_)=>Media(k);nativeRow.Children.Add(b);}
  bool vmConnected=false;
  try {
   var dll=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"VB","Voicemeeter","VoicemeeterRemote64.dll");
   if(System.IO.File.Exists(dll)) System.Runtime.InteropServices.NativeLibrary.SetDllImportResolver(typeof(Program).Assembly,(name,assembly,search)=>name=="VoicemeeterRemote64.dll"?System.Runtime.InteropServices.NativeLibrary.Load(dll):IntPtr.Zero);
   vmConnected=VM.VBVMR_Login()==0;
  } catch {}
  var vmMode=new CheckBox { Content="Voicemeeter A1 master",Foreground=Brushes.White,HorizontalAlignment=HorizontalAlignment.Center,IsEnabled=vmConnected,IsChecked=false };
  bool syncing=false;
  string defaultId="";
  void FollowDefault() {
   using var def=devices.GetDefaultAudioEndpoint(DataFlow.Render,Role.Multimedia);
   if(defaultId==def.ID)return;
   defaultId=def.ID;
   output.Items.Clear();
   foreach(var endpoint in devices.EnumerateAudioEndPoints(DataFlow.Render,DeviceState.Active)) output.Items.Add(endpoint);
   foreach(MMDevice endpoint in output.Items) if(endpoint.ID==defaultId) {output.SelectedItem=endpoint;break;}
   vmMode.IsChecked=vmConnected && def.FriendlyName.Contains("Voicemeeter",StringComparison.OrdinalIgnoreCase);
  }
  try{FollowDefault();}catch{}
  output.IsEnabled=false;
  vmMode.IsEnabled=false;
  volume.ValueChanged+=(_,_)=>{if(syncing)return;try{if(vmMode.IsChecked==true){float gain=(float)(volume.Value<=0?-60:20*Math.Log10(volume.Value/100));if(VM.VBVMR_SetParameterFloat("Bus[0].Gain",gain)!=0)throw new InvalidOperationException("Voicemeeter gain failed");volumeText.Text=$"{volume.Value:0}%";return;}var d=(MMDevice?)output.SelectedItem ?? throw new InvalidOperationException("Select output");d.AudioEndpointVolume.MasterVolumeLevelScalar=(float)(volume.Value/100);volumeText.Text=$"{d.AudioEndpointVolume.MasterVolumeLevelScalar*100:0}%";}catch(Exception ex){volumeText.Text="Audio error";volume.ToolTip=ex.Message;}};
  volume.PreviewMouseLeftButtonDown+=(_,e)=>{var pos=e.GetPosition(volume);volume.Value=Math.Clamp(pos.X/Math.Max(1,volume.ActualWidth)*100,0,100);};
  volume.PreviewMouseWheel+=(_,e)=>{volume.Value=Math.Clamp(volume.Value+(e.Delta>0?2:-2),0,100);e.Handled=true;};
  var audioTimer=new System.Windows.Threading.DispatcherTimer { Interval=TimeSpan.FromMilliseconds(80) };
  double level=0; int tick=0;
  audioTimer.Tick+=(_,_)=>{try{if(tick%6==0)FollowDefault();var d=(MMDevice?)output.SelectedItem ?? throw new InvalidOperationException("Select output");level=level*.65+d.AudioMeterInformation.MasterPeakValue*.35;tick++;for(int i=0;i<5;i++)meters[i].Height=3+level*25*(.65+.35*Math.Sin(tick*.7+i));if(tick%6==0&&!volume.IsMouseCaptureWithin&&!volume.IsMouseOver){syncing=true;try{if(vmMode.IsChecked==true){VM.VBVMR_IsParametersDirty();if(VM.VBVMR_GetParameterFloat("Bus[0].Gain",out float gain)==0)volume.Value=gain<=-59?0:Math.Clamp(100*Math.Pow(10,gain/20),0,100);}else volume.Value=d.AudioEndpointVolume.MasterVolumeLevelScalar*100;volumeText.Text=$"{volume.Value:0}%";}finally{syncing=false;}}}catch{foreach(var bar in meters)bar.Height=3;}};
  audioTimer.Start();
  var content=new StackPanel { VerticalAlignment=VerticalAlignment.Center }; content.Children.Add(panel); content.Children.Add(mediaPanel); content.Children.Add(vmMode);content.Children.Add(output);content.Children.Add(volumeRow);content.Children.Add(nativeRow); vmMode.Visibility=output.Visibility=nativeRow.Visibility=volumeRow.Visibility=Visibility.Collapsed;
  mediaPanel.Visibility=Visibility.Collapsed;
  var bubble=new Border { Width=320, Height=48, HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Top, Background=new SolidColorBrush(Color.FromRgb(8,8,10)), CornerRadius=new CornerRadius(24), Child=content, ClipToBounds=true };
  var root=new Grid(); root.Children.Add(bubble); window.Content=root;
  bool isExpanded=false;
  var collapseTimer=new System.Windows.Threading.DispatcherTimer { Interval=TimeSpan.FromMilliseconds(350) };
  void Expand(bool expanded) {
   if(isExpanded==expanded) return;
   isExpanded=expanded;
   double width=expanded?460:320, height=expanded?260:48;
   var duration=new Duration(TimeSpan.FromMilliseconds(expanded?420:360));
   var ease=new System.Windows.Media.Animation.CubicEase { EasingMode=System.Windows.Media.Animation.EasingMode.EaseInOut };
   bubble.BeginAnimation(FrameworkElement.WidthProperty,new System.Windows.Media.Animation.DoubleAnimation(bubble.Width,width,duration){EasingFunction=ease});
   bubble.BeginAnimation(FrameworkElement.HeightProperty,new System.Windows.Media.Animation.DoubleAnimation(bubble.Height,height,duration){EasingFunction=ease});
   if(expanded) mediaPanel.Visibility=Visibility.Visible;
   vmMode.Visibility=output.Visibility=nativeRow.Visibility=volumeRow.Visibility=expanded?Visibility.Visible:Visibility.Collapsed;
   mediaPanel.IsHitTestVisible=expanded;
   var fade=new System.Windows.Media.Animation.DoubleAnimation(expanded?1:0,new Duration(TimeSpan.FromMilliseconds(220)));
   fade.Completed+=(_,_)=> { if(!isExpanded) mediaPanel.Visibility=Visibility.Collapsed; };
   mediaPanel.BeginAnimation(UIElement.OpacityProperty,fade);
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
  window.Closed+=(_,_)=>{audioTimer.Stop();app.Shutdown();};
  if (Array.Exists(args,a=>a=="--smoke-test")) {
   window.Loaded+=(_,_)=> { var timer=new System.Windows.Threading.DispatcherTimer { Interval=TimeSpan.FromSeconds(1) }; timer.Tick+=(_,_)=>{timer.Stop(); Expand(true); exit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}; timer.Start(); };
  }
  window.Show(); app.Run(); if(vmConnected)VM.VBVMR_Logout(); tray.Visible=false;
 }
}