using System;
using NAudio.CoreAudioApi;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Forms = System.Windows.Forms;
using GameTarget = GameProfilesEngine.Target;
using RecoveryModule = ModuleRecovery.Module;
using Windows.Media.Control;
using System.Linq;
using System.Collections.Generic;
using EclipseDesktop;
internal static class Program {
 [System.Runtime.InteropServices.DllImport("user32.dll")]
 static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
 [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput info);
 [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] struct LastInput { public uint size,tick; }
 static bool Idle(){var i=new LastInput{size=8};return GetLastInputInfo(ref i)&&unchecked((uint)Environment.TickCount-i.tick)>=300000;}
 static GameTarget? DetectGame()=>GameProfilesEngine.Detect();
 static bool GameRunning()=>DetectGame()!=null;
 static void Media(byte key) { keybd_event(key,0,0,UIntPtr.Zero); keybd_event(key,0,2,UIntPtr.Zero); }
 static void ApplyUpdate(string target,string parent){
  try{
   var source=Environment.ProcessPath??throw new InvalidOperationException();
   target=System.IO.Path.GetFullPath(target);
   if(!int.TryParse(parent,out int pid)||!string.Equals(System.IO.Path.GetDirectoryName(source),System.IO.Path.GetDirectoryName(target),StringComparison.OrdinalIgnoreCase)||!string.Equals(source,target+".pending.exe",StringComparison.OrdinalIgnoreCase))return;
   try{using var p=System.Diagnostics.Process.GetProcessById(pid);if(!p.WaitForExit(30000))return;}catch(ArgumentException){}
   var temp=target+".installing";var backup=target+".backup";
   System.IO.File.Copy(source,temp,true);
   System.IO.File.Replace(temp,target,backup,true);
   try{
    string signal="Local\\EclipseHealth-"+Guid.NewGuid().ToString("N");
    using var healthy=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.ManualReset,signal);
    var launch=new System.Diagnostics.ProcessStartInfo(target){UseShellExecute=false};
    launch.ArgumentList.Add("--update-health");launch.ArgumentList.Add(signal);
    using var child=System.Diagnostics.Process.Start(launch)??throw new InvalidOperationException("Launch failed");
    bool ok=false;
    for(int i=0;i<120;i++){if(child.HasExited)break;if(healthy.WaitOne(250)){ok=!child.HasExited;break;}}
    if(!ok){if(!child.HasExited){child.Kill();if(!child.WaitForExit(10000))throw new InvalidOperationException("Updated process did not stop");}throw new InvalidOperationException("Startup health check failed");}
   }
   catch{System.IO.File.Replace(backup,target,null,true);System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target){UseShellExecute=false});return;}
   // Only remove the rollback executable after the replacement signals healthy startup.
   for(int attempt=0;attempt<5;attempt++){try{System.IO.File.Delete(backup);break;}catch(System.IO.IOException){System.Threading.Thread.Sleep(500);}catch(UnauthorizedAccessException){break;}}
  }catch(Exception ex){System.Windows.MessageBox.Show("Eclipse update could not be installed: "+ex.Message);}
 }
 static bool InitialReportingConsent=false;
 static bool OfflineLicense=false;
 static long OfflineExpires=0;
 static long LicenseExpires=0;
 static bool OwnerAccessGranted=false;
 static bool OwnerAccessCurrent()=>OwnerNavigation.CanShow(OwnerAccessGranted,OfflineLicense,LicenseExpires,LicenseNow())&&!ClockSuspect();
 static long VerifiedWall=0,VerifiedTick=0,VerifiedServer=0;
 static long LicenseNow()=>BetaLicenseClock.EnforcementNow(DateTimeOffset.UtcNow.ToUnixTimeSeconds(),VerifiedServer,Math.Max(0,Environment.TickCount64-VerifiedTick)/1000);
 static bool ClockSuspect()=>VerifiedWall>0&&DateTimeOffset.UtcNow.ToUnixTimeSeconds()+10<VerifiedWall+Math.Max(0,Environment.TickCount64-VerifiedTick)/1000;
 static void MarkVerifiedClock(long server=0){VerifiedWall=DateTimeOffset.UtcNow.ToUnixTimeSeconds();VerifiedTick=Environment.TickCount64;VerifiedServer=server;}
 static void CheckOfflineClock(string cache,byte[] scope){
  var path=cache+".clock";
  var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
  var prior=long.Parse(System.Text.Encoding.UTF8.GetString(System.Security.Cryptography.ProtectedData.Unprotect(System.IO.File.ReadAllBytes(path),scope,System.Security.Cryptography.DataProtectionScope.CurrentUser)),System.Globalization.CultureInfo.InvariantCulture);
  if(now+10<prior||ClockSuspect())throw new LicenseFeedback(BetaLicenseClock.SyncHelp);
 }
 static void SaveClock(string cache,byte[] scope){
  var path=cache+".clock";
  var bytes=System.Text.Encoding.UTF8.GetBytes(DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture));
  System.IO.File.WriteAllBytes(path+".tmp",System.Security.Cryptography.ProtectedData.Protect(bytes,scope,System.Security.Cryptography.DataProtectionScope.CurrentUser));
  System.IO.File.Move(path+".tmp",path,true);
 }
 static long ValidateOffline(string json,string publicKey,long? authenticatedNow=null){
  using var doc=System.Text.Json.JsonDocument.Parse(json);
  var bytes=Convert.FromBase64String(doc.RootElement.GetProperty("payload").GetString()!);
  var sig=Convert.FromBase64String(doc.RootElement.GetProperty("signature").GetString()!);
  using var rsa=System.Security.Cryptography.RSA.Create();
  rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String("MIIBojANBgkqhkiG9w0BAQEFAAOCAY8AMIIBigKCAYEAqGx82VaH0/x0IF3j0r+bR7fQv0EH2x08O6ZYCjq16UaxHAgu3n+if8Vny5IuBtFow6KM8tK4vSqFfmfaO7i01Y6PIOGbdMOGEUcrNUeIAN+3nqvOv6MDHlFRFEafN1aQwNY7EeuTQMVkOBN386agnhL+v/dujfVxx+7KpJB78qAv19Vl9ikOL4IifSv9EM41Bs+AfrlysNE029eOL+ePdhGHT9QOAigRKjI9dLM3KWeBpO64leFzlT9N7OS9ncLD59ea7teRNLd2DF9FBKgpX2jKQxzbqI58wu+45BwnGWW2RJMtLZI+C2PslQISufgoLMMjpxqCP971wtf8nMCJVXTFvp+lZRsFmt2kGUy2woe7AAjHja3f6Wm5KNj1fNyQINTU5umH8IF3GvZxNvKklg6iuipTjMSknqMnAI6zQcqrPJVWY+dd3CJiYXeWxStfjH/78H44XjUglmj+I9AnlDjohc/HV655GTrP3U6RF++Fpahhdxa5IiLYzUtGGyrVAgMBAAE="),out _);
  if(!rsa.VerifyData(bytes,sig,System.Security.Cryptography.HashAlgorithmName.SHA256,System.Security.Cryptography.RSASignaturePadding.Pkcs1))throw new InvalidOperationException("Invalid offline signature");
  using var payload=System.Text.Json.JsonDocument.Parse(bytes);var p=payload.RootElement;
  var device=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(publicKey))).ToLowerInvariant();
  long now=authenticatedNow??DateTimeOffset.UtcNow.ToUnixTimeSeconds(),issued=p.GetProperty("issuedAt").GetInt64(),expires=p.GetProperty("expiresAt").GetInt64();
  if(p.GetProperty("version").GetInt32()!=1||p.GetProperty("audience").GetString()!="EclipseIsland"||p.GetProperty("device").GetString()!=device||!BetaLicenseClock.ValidPeriod(issued,expires,now))throw new LicenseFeedback("Signed offline authorization expired or invalid. Verify online; check Windows date and time.");
  var nonce=System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
  using var deviceRsa=System.Security.Cryptography.RSA.Create();deviceRsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey),out _);
  if(!deviceRsa.VerifyData(nonce,DeviceIdentity.SignChallenge(nonce),System.Security.Cryptography.HashAlgorithmName.SHA256,System.Security.Cryptography.RSASignaturePadding.Pkcs1))throw new InvalidOperationException("Device proof failed");
  OfflineExpires=expires;return issued;
 }
 static async System.Threading.Tasks.Task VerifyDeviceLicense(string licensePath,string entered="",string username=""){
    OwnerAccessGranted=false;
    var scope=System.Text.Encoding.UTF8.GetBytes("EclipseIsland.License.v1");
    string license=entered;
    if(string.IsNullOrEmpty(license)){if(!System.IO.File.Exists(licensePath)){throw new LicenseFeedback("Enter your individual beta license.");}var clear=System.Security.Cryptography.ProtectedData.Unprotect(System.IO.File.ReadAllBytes(licensePath),scope,System.Security.Cryptography.DataProtectionScope.CurrentUser);try{license=System.Text.Encoding.UTF8.GetString(clear);}finally{Array.Clear(clear,0,clear.Length);}}
    if(!System.Text.RegularExpressions.Regex.IsMatch(license,@"\A[a-f0-9]{64}\z")){throw new LicenseFeedback("Invalid license format. Enter the full 64-character key provided by your beta administrator.");}
    string publicKey;try{publicKey=await System.Threading.Tasks.Task.Run(()=>Convert.ToBase64String(DeviceIdentity.ExportPublicKey()));}catch{throw new LicenseFeedback("Secure device identity could not initialize. Check TPM availability and contact support.");}
    var cache=licensePath+".offline";
    // Existing authorization remains bounded while an online request is pending.
    try{
    using var handler=new System.Net.Http.HttpClientHandler{AllowAutoRedirect=false};
    using var client=new System.Net.Http.HttpClient(handler){Timeout=TimeSpan.FromSeconds(15)};
    const string server="https://eclipse-licensing.monzterrocks.workers.dev";
    long? serverTime=null;
    async System.Threading.Tasks.Task<System.Text.Json.JsonDocument> Post(string route,object payload){
     using var content=new System.Net.Http.StringContent(System.Text.Json.JsonSerializer.Serialize(payload),System.Text.Encoding.UTF8,"application/json");
     using var response=await client.PostAsync(server+route,content);
     response.EnsureSuccessStatusCode();
     serverTime=response.Headers.Date?.ToUnixTimeSeconds();
     return System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }
    using var challenge=await Post("/challenge",new{license,publicKey,username});
    var id=challenge.RootElement.GetProperty("id").GetString()??"";
    var nonce=Convert.FromHexString(challenge.RootElement.GetProperty("nonce").GetString()??"");
    if(!System.Text.RegularExpressions.Regex.IsMatch(id,@"\A[a-fA-F0-9]{64}\z")||nonce.Length!=32)throw new InvalidOperationException();
    var signature=await System.Threading.Tasks.Task.Run(()=>Convert.ToBase64String(DeviceIdentity.SignChallenge(nonce)));
    using var result=await Post("/activate",new{id,signature});
    if(!result.RootElement.GetProperty("active").GetBoolean())throw new InvalidOperationException();
    long serverExpiry=result.RootElement.GetProperty("expiresAt").GetInt64();
    long trustedNow=BetaLicenseClock.OnlineNow(DateTimeOffset.UtcNow.ToUnixTimeSeconds(),serverTime);
    if(serverExpiry<=trustedNow)throw new LicenseFeedback("This license has expired. Ask your beta administrator to renew it.");
    OfflineExpires=0;
    if(System.IO.File.Exists(cache))System.IO.File.Delete(cache);
    if(result.RootElement.TryGetProperty("offlineAuthorization",out var auth)){
     var json=auth.GetRawText();long issued=ValidateOffline(json,publicKey,trustedNow);
     if(BetaLicenseClock.CacheSafe(DateTimeOffset.UtcNow.ToUnixTimeSeconds(),trustedNow,issued)){System.IO.File.WriteAllBytes(cache,System.Security.Cryptography.ProtectedData.Protect(System.Text.Encoding.UTF8.GetBytes(json),scope,System.Security.Cryptography.DataProtectionScope.CurrentUser));SaveClock(cache,scope);}
     else OfflineExpires=0; // Clock behind server: online use only until synced.
    }
    if(!string.IsNullOrEmpty(entered)){System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(licensePath)!);var clear=System.Text.Encoding.UTF8.GetBytes(license);try{System.IO.File.WriteAllBytes(licensePath,System.Security.Cryptography.ProtectedData.Protect(clear,scope,System.Security.Cryptography.DataProtectionScope.CurrentUser));}finally{Array.Clear(clear,0,clear.Length);}}
    OfflineLicense=false;LicenseExpires=serverExpiry;MarkVerifiedClock(trustedNow);
    OwnerAccessGranted=OwnerNavigation.FromVerifiedResponse(result.RootElement,serverExpiry,LicenseNow());
    }catch(Exception ex) when(string.IsNullOrEmpty(entered)&&(ex is System.Threading.Tasks.TaskCanceledException||ex is System.Net.Http.HttpRequestException h&&h.StatusCode==null&&h.HttpRequestError is System.Net.Http.HttpRequestError.NameResolutionError or System.Net.Http.HttpRequestError.ConnectionError)){
     if(!System.IO.File.Exists(cache))throw new LicenseFeedback("Online verification required. Connect to the internet and sync Windows time.");
     CheckOfflineClock(cache,scope);
     var bytes=System.Security.Cryptography.ProtectedData.Unprotect(System.IO.File.ReadAllBytes(cache),scope,System.Security.Cryptography.DataProtectionScope.CurrentUser);
     ValidateOffline(System.Text.Encoding.UTF8.GetString(bytes),publicKey);OfflineLicense=true;LicenseExpires=0;MarkVerifiedClock();SaveClock(cache,scope);
    }catch{try{System.IO.File.Delete(cache);}catch{}throw;}
 }
 static bool RequireLicense(string[] args){
  var path=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"EclipseIsland","license-v1.dat");
  bool newTester=!System.IO.File.Exists(path)&&!System.IO.File.Exists(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path)!,"settings.json"));
  var gate=new Window{Title="Eclipse Island | Activation",Width=490,Height=newTester?710:620,ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterScreen,WindowStyle=WindowStyle.None,AllowsTransparency=true,Background=Brushes.Transparent,Foreground=Brushes.White};
  var shell=new Border{CornerRadius=new CornerRadius(26),BorderThickness=new Thickness(1),BorderBrush=new SolidColorBrush(Color.FromRgb(57,53,75)),Background=new LinearGradientBrush(Color.FromRgb(35,30,52),Color.FromRgb(14,15,21),90)};
  gate.Content=shell;gate.MaxHeight=SystemParameters.WorkArea.Height;
  var body=new StackPanel{Margin=new Thickness(32)};shell.Child=new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
  var header=new DockPanel{Margin=new Thickness(0,0,0,20)};
  var close=new TextBlock{Text="×",FontSize=23,Foreground=Brushes.Silver,Cursor=System.Windows.Input.Cursors.Hand};DockPanel.SetDock(close,Dock.Right);header.Children.Add(close);close.MouseLeftButtonUp+=(_,_)=>gate.Close();
  header.Children.Add(new TextBlock{Text="E C L I P S E   /   I S L A N D",FontSize=11,Foreground=new SolidColorBrush(Color.FromRgb(180,169,242)),VerticalAlignment=VerticalAlignment.Center});body.Children.Add(header);
  shell.Background= new LinearGradientBrush(Color.FromRgb(35,30,52),Color.FromRgb(14,15,21),90);
  gate.PreviewMouseLeftButtonDown+=(_,e)=>{
   var node=e.OriginalSource as DependencyObject;
   while(node!=null){
    if(node==close||node is Button||node is PasswordBox||node is TextBox||node is CheckBox)return;
    node=node is Visual?VisualTreeHelper.GetParent(node):LogicalTreeHelper.GetParent(node);
   }
   try{gate.DragMove();}catch(InvalidOperationException){}
  };
  var emblem=new Grid{Width=54,Height=54,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,0,0,14)};
  emblem.Children.Add(new System.Windows.Shapes.Ellipse{Fill=new SolidColorBrush(Color.FromRgb(128,106,231))});
  emblem.Children.Add(new System.Windows.Shapes.Ellipse{Fill=new SolidColorBrush(Color.FromRgb(30,26,45)),Width=43,Height=43,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Top});body.Children.Add(emblem);
  body.Children.Add(new TextBlock{Text="Unlock your Eclipse",FontSize=28,FontWeight=FontWeights.SemiBold,Foreground=Brushes.White,TextAlignment=TextAlignment.Center});
  body.Children.Add(new TextBlock{Text="Created & Developed by Lolo",FontSize=12,Foreground=Brushes.Silver,TextAlignment=TextAlignment.Center,Margin=new Thickness(0,3,0,0)});
  body.Children.Add(new TextBlock{Text="Activate once with your personal license.\nYour access is securely linked to this PC.",TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center,Foreground=Brushes.Silver,Margin=new Thickness(0,8,0,22)});
  body.Children.Add(new TextBlock{Text="USERNAME (optional until server upgrade)",FontSize=11,Foreground=Brushes.Silver,Margin=new Thickness(0,0,0,7)});
  var usernameInput=new TextBox{MaxLength=32,Height=34,Foreground=Brushes.White,Background=new SolidColorBrush(Color.FromRgb(25,25,36)),Padding=new Thickness(8,5,8,0)};body.Children.Add(usernameInput);
  body.Children.Add(new TextBlock{Text="Your username is shared with the license administrator when supported by the service.",Foreground=Brushes.Silver,FontSize=11,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,5,0,10)});
  body.Children.Add(new TextBlock{Text="LICENSE KEY",FontSize=11,Foreground=Brushes.Silver,Margin=new Thickness(0,0,0,7)});
  var input=new PasswordBox{MaxLength=64,Height=36,Background=Brushes.Transparent,Foreground=Brushes.White,BorderThickness=new Thickness(0),Padding=new Thickness(10,7,10,0)};
  body.Children.Add(new Border{CornerRadius=new CornerRadius(10),Background=new SolidColorBrush(Color.FromRgb(25,25,36)),BorderBrush=new SolidColorBrush(Color.FromRgb(65,61,83)),BorderThickness=new Thickness(1),Child=input});
  var firstReportConsent=new CheckBox{Foreground=Brushes.Silver,IsChecked=false,Visibility=newTester?Visibility.Visible:Visibility.Collapsed,
   Margin=new Thickness(0,12,0,0),Content=new TextBlock{Text="Share optional crash and performance diagnostics automatically. Only exception types, versions, broad hardware and aggregate usage are reported. Turn off anytime in Recovery.",TextWrapping=TextWrapping.Wrap,Width=365,Foreground=Brushes.Silver,FontSize=11}};
  body.Children.Add(firstReportConsent);
  var status=new TextBlock{TextWrapping=TextWrapping.Wrap,Foreground=Brushes.Silver,FontSize=12,MinHeight=36,Margin=new Thickness(0,10,0,8)};body.Children.Add(status);
  Button GateButton(string label,bool primary){
   var button=new Button{Content=label,Height=40,Foreground=Brushes.White,Background=new SolidColorBrush(primary?Color.FromRgb(101,79,189):Color.FromRgb(35,34,48)),FontWeight=FontWeights.SemiBold};
   button.Template=(ControlTemplate)System.Windows.Markup.XamlReader.Parse("<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'><Border Background='{TemplateBinding Background}' CornerRadius='12'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border></ControlTemplate>");
   return button;
  }
  var activate=GateButton("Activate / verify license",true);body.Children.Add(activate);
  var sync=GateButton("Open Windows Date & time",false);sync.Margin=new Thickness(0,6,0,0);sync.Visibility=Visibility.Collapsed;body.Children.Add(sync);sync.Click+=(_,_)=>{try{BetaLicenseClock.OpenTimeSettings();status.Text="In Date & time click Sync now, then return and verify again.";}catch{status.Text=BetaLicenseClock.SyncHelp;}};
  var quit=GateButton("Exit Eclipse",false);quit.Margin=new Thickness(0,8,0,0);body.Children.Add(quit);quit.Click+=(_,_)=>gate.Close();
  bool busy=false,closed=false;gate.Closed+=(_,_)=>closed=true;
  async System.Threading.Tasks.Task Check(){
   if(busy||closed)return;busy=true;activate.IsEnabled=false;input.IsEnabled=false;status.Text="Verifying securely…";
   string entered=input.Password.Trim();input.Clear();
   try{var username=usernameInput.Text.Trim();if(username.Length>0&&!System.Text.RegularExpressions.Regex.IsMatch(username,@"\A[a-zA-Z0-9_.-]{3,32}\z")){status.Text="Use 3–32 letters, numbers, periods, underscores or hyphens.";return;}await VerifyDeviceLicense(path,entered,username);if(!closed){InitialReportingConsent=newTester&&firstReportConsent.IsChecked==true;gate.DialogResult=true;}}
   catch(Exception ex){status.Text=BetaLicenseClock.Error(ex);sync.Visibility=status.Text.Contains("time",StringComparison.OrdinalIgnoreCase)?Visibility.Visible:Visibility.Collapsed;if(!closed)input.Password=entered;}
   finally{busy=false;activate.IsEnabled=true;input.IsEnabled=true;}
  }
  activate.Click+=async (_,_)=>await Check();
  gate.Loaded+=async (_,_)=>{
   if(args.Length==2&&args[0]=="--update-health"&&args[1].StartsWith("Local\\EclipseHealth-",StringComparison.Ordinal)){try{using var signal=System.Threading.EventWaitHandle.OpenExisting(args[1]);signal.Set();}catch{}}
   if(System.IO.File.Exists(path))await Check();else status.Text="Enter your individual beta license.";
  };
  return gate.ShowDialog()==true;
 }
 [STAThread] static void Main(string[] args) {
  if(args.Length==2&&args[0]=="--desktop-experience-test"){try{System.IO.File.WriteAllText(args[1],DesktopWidgetsWindow.SelfTest());}catch(Exception e){System.IO.File.WriteAllText(args[1],e.ToString());Environment.ExitCode=1;}return;}
  if(args.Length==2&&args[0]=="--workspace-test"){try{System.IO.File.WriteAllText(args[1],IslandWorkspace.SelfTest());}catch(Exception e){System.IO.File.WriteAllText(args[1],e.ToString());Environment.ExitCode=1;}return;}
  if(args.Length==2&&args[0]=="--dock-test"){try{System.IO.File.WriteAllText(args[1],EclipseDockWindow.SelfTest());}catch(Exception e){System.IO.File.WriteAllText(args[1],e.ToString());Environment.ExitCode=1;}return;}
  if(args.Length==2&&args[0]=="--island-presentation-test"){try{System.IO.File.WriteAllText(args[1],IslandPresentationTests.SelfTest());}catch(Exception e){System.IO.File.WriteAllText(args[1],e.ToString());Environment.ExitCode=1;}return;}
  if(args.Length==2&&args[0]=="--island-chrome-test"){try{System.IO.File.WriteAllText(args[1],IslandChrome.SelfTest());}catch(Exception e){System.IO.File.WriteAllText(args[1],e.ToString());Environment.ExitCode=1;}return;}
  if(args.Length==2&&args[0]=="--pawnio-verify-download"){try{System.IO.File.WriteAllText(args[1],PawnIoSetup.VerifyDownloadOnlyAsync().GetAwaiter().GetResult());}catch(Exception e){System.IO.File.WriteAllText(args[1],e.ToString());Environment.ExitCode=1;}return;}
  if(args.Length==2&&args[0]=="--beta48-policy-test"){try{System.IO.File.WriteAllText(args[1],Beta48Policy.SelfTest()+"\n"+PawnIoSetup.SelfTest()+"\n"+WidgetLayout.SelfTest());}catch(Exception e){System.IO.File.WriteAllText(args[1],e.ToString());Environment.ExitCode=1;}return;}
  if(args.Length>0&&args[0]=="--fps-sensor-helper"){Environment.ExitCode=args.Length==5?FpsAccessSession.Worker(args[1],args[2],args[3],args[4]):2;return;}
  if(args.Length>0&&args[0]=="--cpu-sensor-helper"){Environment.ExitCode=args.Length==3?SensorAccessSession.Worker(args[1],args[2]):2;return;}
  if(args.Length==2&&args[0]=="--owner-navigation-test"){try{System.IO.File.WriteAllText(args[1],OwnerNavigation.SelfTest()+"\n"+OwnerEmbeddedPanel.SelfTest());}catch(Exception e){System.IO.File.WriteAllText(args[1],e.ToString());Environment.ExitCode=1;}return;}
  if(args.Length==2&&args[0]=="--beta-reporting-test"){try{System.IO.File.WriteAllText(args[1],BetaReportSender.SelfTest()+"\n"+LicensedReportTransport.SelfTest());}catch(Exception e){System.IO.File.WriteAllText(args[1],e.ToString());Environment.ExitCode=1;}return;}
  if(args.Length==2&&args[0]=="--beta-diagnostics-test"){try{System.IO.File.WriteAllText(args[1],BetaDiagnostics.SelfTest());}catch(Exception e){System.IO.File.WriteAllText(args[1],e.ToString());Environment.ExitCode=1;}return;}
  if(args.Length==2&&args[0]=="--permanent-installer-test"){try{System.IO.File.WriteAllText(args[1],PermanentInstaller.SelfTest());}catch(Exception e){System.IO.File.WriteAllText(args[1],e.ToString());Environment.ExitCode=1;}return;}
  if(args.Length==2&&args[0]=="--spotify-media-test"){try{System.IO.File.WriteAllText(args[1],SpotifyMediaSelection.SelfTest());}catch(Exception e){System.IO.File.WriteAllText(args[1],e.ToString());Environment.ExitCode=1;}return;}
  if(args.Length==2&&args[0]=="--smart-health-test"){try{System.IO.File.WriteAllText(args[1],SmartHealthMonitor.SelfTest());}catch(Exception e){System.IO.File.WriteAllText(args[1],e.ToString());Environment.ExitCode=1;}return;}
  if(args.Length==2&&args[0]=="--smart-recovery-test"){try{System.IO.File.WriteAllText(args[1],SettingsRecoveryStore.SelfTest()+"\n"+ModuleRecovery.SelfTest());}catch(Exception e){System.IO.File.WriteAllText(args[1],e.ToString());Environment.ExitCode=1;}return;}
  if(args.Length==2&&args[0]=="--game-profiles-test"){try{System.IO.File.WriteAllText(args[1],GameProfilesEngine.SelfTest()+"\n"+UpdatePolicy.SelfTest());}catch(Exception e){System.IO.File.WriteAllText(args[1],e.ToString());Environment.ExitCode=1;}return;}
  if(args.Length==2&&args[0]=="--spotify-audio-test"){try{System.IO.File.WriteAllText(args[1],SpotifyAudioEngine.SelfTest()+"\n"+SpotifyBridge.SelfTest()+"\n"+SpotifyConnectVolume.SelfTest());}catch(Exception e){System.IO.File.WriteAllText(args[1],e.ToString());Environment.ExitCode=1;}return;}
  if(args.Length==2&&args[0]=="--readiness-test"){try{System.IO.File.WriteAllText(args[1],StartupReadiness.SelfTest()+"\n"+PermanentUpdateTarget.SelfTest()+"\n"+SensorAccessSession.IntegrationTest());}catch(Exception e){System.IO.File.WriteAllText(args[1],e.ToString());Environment.ExitCode=1;}return;}
  if(args.Length==3&&args[0]=="--apply-update"){ApplyUpdate(args[1],args[2]);return;}
  if(args.Length==2&&args[0]=="--temperature-test"){try{System.IO.File.WriteAllText(args[1],TemperatureSensorEngine.IntegrationTest());}catch(Exception e){System.IO.File.WriteAllText(args[1],e.ToString());Environment.ExitCode=1;}return;}
  if(args.Length==2&&args[0]=="--tester-presence-test"){try{System.IO.File.WriteAllText(args[1],TesterPresenceTransport.SelfTest());}catch(Exception e){System.IO.File.WriteAllText(args[1],e.ToString());Environment.ExitCode=1;}return;}
  if(args.Length==2&&args[0]=="--control-center-layout-test"){try{System.IO.File.WriteAllText(args[1],ControlCenterChrome.SelfTest());}catch(Exception e){System.IO.File.WriteAllText(args[1],e.ToString());Environment.ExitCode=1;}return;}
  if(args.Length==2&&args[0]=="--gaming-layout-test"){try{System.IO.File.WriteAllText(args[1],GamingDashboard.SelfTest());}catch(Exception e){System.IO.File.WriteAllText(args[1],e.ToString());Environment.ExitCode=1;}return;}
  if(args.Length==2&&args[0]=="--frame-capture-test"){System.IO.File.WriteAllText(args[1],NativeFrameCapture.IntegrationTest());return;}
  if(args.Length==2&&args[0]=="--component-sensor-test"){System.IO.File.WriteAllText(args[1],ComponentSensorEngine.IntegrationTest());return;}
  if(args.Length>=2&&(args[0]=="--recovered"||args[0]=="--permanent-launch")&&int.TryParse(args[1],out int previousPid)){try{using var previous=System.Diagnostics.Process.GetProcessById(previousPid);if(!previous.WaitForExit(15000))return;}catch(ArgumentException){}}
  if(Array.Exists(args,a=>a=="--smoke-test")){SystemTelemetry.SelfTest();CaptureTelemetry.SelfTest();ComponentSensorEngine.SelfTest();NativeFrameCapture.SelfTest();var sensorFirst=EclipseSensorEngine.Read();System.Threading.Thread.Sleep(1200);var second=EclipseSensorEngine.Read();if(sensorFirst.FreeRamGb is not double free||free<=0||second.RamPercent is not double ram||ram<0||ram>100||second.CpuPercent is not double cpu||cpu<0||cpu>100)throw new InvalidOperationException("Native sensor smoke test failed");return;}
  using var mutex = new System.Threading.Mutex(true, "Local\\EclipseIslandStandaloneAlpha", out bool first);
  if (!first) return;
  int startupDelay=10;try{using var k=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\EclipseIsland");startupDelay=Math.Clamp((int)(k?.GetValue("StartupDelay")??10),0,60);}catch{}
  if(Array.Exists(args,a=>a=="--startup"))System.Threading.Thread.Sleep(startupDelay*1000);
  var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
  var moduleRecovery=new ModuleRecovery();var smartHealth=new SmartHealthMonitor();bool autoModuleRecovery=true;
  var darkResources=(ResourceDictionary)System.Windows.Markup.XamlReader.Parse("""
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
 <Style TargetType="{x:Type ScrollBar}">
  <Setter Property="Width" Value="10"/>
  <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="{x:Type ScrollBar}">
   <Border Background="Transparent" CornerRadius="3"><Track x:Name="PART_Track" Orientation="{TemplateBinding Orientation}" Minimum="{TemplateBinding Minimum}" Maximum="{TemplateBinding Maximum}" Value="{Binding Value, RelativeSource={RelativeSource TemplatedParent}, Mode=TwoWay}" ViewportSize="{TemplateBinding ViewportSize}" IsDirectionReversed="True">
    <Track.DecreaseRepeatButton><RepeatButton Command="ScrollBar.PageUpCommand" Opacity="0" Focusable="False"/></Track.DecreaseRepeatButton>
    <Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType="{x:Type Thumb}"><Border Background="#55596A" CornerRadius="3" Margin="1"/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
    <Track.IncreaseRepeatButton><RepeatButton Command="ScrollBar.PageDownCommand" Opacity="0" Focusable="False"/></Track.IncreaseRepeatButton>
   </Track></Border>
  </ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style TargetType="{x:Type ComboBoxItem}"><Setter Property="Foreground" Value="White"/><Setter Property="Background" Value="#24242A"/><Setter Property="Padding" Value="8,4"/><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="{x:Type ComboBoxItem}"><Border x:Name="ItemBorder" Background="{TemplateBinding Background}" Padding="{TemplateBinding Padding}"><ContentPresenter/></Border><ControlTemplate.Triggers><Trigger Property="IsHighlighted" Value="True"><Setter TargetName="ItemBorder" Property="Background" Value="#393943"/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
 <Style TargetType="{x:Type ComboBox}"><Setter Property="Foreground" Value="White"/><Setter Property="Background" Value="#24242A"/><Setter Property="MinHeight" Value="30"/><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="{x:Type ComboBox}"><Grid>
  <ToggleButton IsChecked="{Binding IsDropDownOpen, RelativeSource={RelativeSource TemplatedParent}, Mode=TwoWay}" Focusable="False"><ToggleButton.Template><ControlTemplate TargetType="{x:Type ToggleButton}"><Border Background="#24242A" CornerRadius="6"><TextBlock Text="⌄" Foreground="White" HorizontalAlignment="Right" VerticalAlignment="Center" Margin="0,0,8,0"/></Border></ControlTemplate></ToggleButton.Template></ToggleButton>
  <ContentPresenter Content="{TemplateBinding SelectionBoxItem}" ContentTemplate="{TemplateBinding SelectionBoxItemTemplate}" Margin="8,0,24,0" VerticalAlignment="Center" IsHitTestVisible="False"/>
  <Popup x:Name="PART_Popup" IsOpen="{TemplateBinding IsDropDownOpen}" Placement="Bottom" AllowsTransparency="True" Focusable="False"><Border Background="#24242A" BorderBrush="#484850" BorderThickness="1" MinWidth="{TemplateBinding ActualWidth}"><ScrollViewer MaxHeight="220"><ItemsPresenter/></ScrollViewer></Border></Popup>
 </Grid></ControlTemplate></Setter.Value></Setter></Style>
</ResourceDictionary>
""");app.Resources.MergedDictionaries.Add(darkResources);

  if(!RequireLicense(args)){app.Shutdown();return;}
  var betaDiagnostics=new BetaDiagnostics();var betaStartupClock=System.Diagnostics.Stopwatch.StartNew();
  var window = new Window { Title="Eclipse Island Alpha", Width=740, Height=410, ShowActivated=false, WindowStyle=WindowStyle.None, ResizeMode=ResizeMode.NoResize, Topmost=true, ShowInTaskbar=false, Background=Brushes.Transparent, AllowsTransparency=true };
  window.Loaded+=(_,_)=>betaDiagnostics.ObserveStartup(betaStartupClock.Elapsed.TotalSeconds);
  var area=SystemParameters.WorkArea;
  window.Left=area.Left+(area.Width-window.Width)/2; window.Top=area.Top+8;
  var panel=new StackPanel { Height=40, Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center };
  var compactTitle=new TextBlock { Text="Spotify", Foreground=Brushes.White, FontSize=12, Width=138, TextTrimming=TextTrimming.CharacterEllipsis, VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(8) };
  var compactArt=new Image{Width=30,Height=30,Stretch=Stretch.UniformToFill};
  panel.Children.Add(new Border{CornerRadius=new CornerRadius(8),Background=IslandChrome.Surface,Child=compactArt,ClipToBounds=true});panel.Children.Add(compactTitle);compactTitle.Opacity=1;
  using var bridge=new SpotifyBridge();
  var art=new Image{Width=62,Height=62,Stretch=Stretch.UniformToFill};
  var song=new TextBlock{Text="Spotify",FontSize=16,FontWeight=FontWeights.SemiBold,Foreground=Brushes.White,TextTrimming=TextTrimming.CharacterEllipsis,Width=174};
  var artist=new TextBlock{Foreground=Brushes.Silver,FontSize=12,Width=174,TextTrimming=TextTrimming.CharacterEllipsis};
  var info=new StackPanel{Margin=new Thickness(12,0,0,0),VerticalAlignment=VerticalAlignment.Center};info.Children.Add(song);info.Children.Add(artist);
  var trackRow=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(4,4,4,4)};trackRow.Children.Add(new Border{CornerRadius=new CornerRadius(12),ClipToBounds=true,Child=art});trackRow.Children.Add(info);
  var idleMusicAccent=Color.FromRgb(158,155,172);
  var accent=new SolidColorBrush(idleMusicAccent);
  Color artworkAccent=idleMusicAccent;int themeIndex=0;
  Color BrightAccent(byte r,byte g,byte b){double max=Math.Max(r,Math.Max(g,b));if(max<1)return Color.FromRgb(180,180,190);double scale=235/max;return Color.FromRgb((byte)Math.Clamp(r*scale,85,255),(byte)Math.Clamp(g*scale,85,255),(byte)Math.Clamp(b*scale,85,255));}
  UIElement MediaIcon(byte key,bool playing=false){
   string shape=key==0xB1?"M 3,3 L 5,3 5,17 3,17 Z M 17,3 L 6,10 17,17 Z":key==0xB0?"M 15,3 L 17,3 17,17 15,17 Z M 3,3 L 14,10 3,17 Z":playing?"M 5,3 L 8,3 8,17 5,17 Z M 12,3 L 15,3 15,17 12,17 Z":"M 5,3 L 17,10 5,17 Z";
   return new System.Windows.Shapes.Path{Data=Geometry.Parse(shape),Fill=key==0xB3?Brushes.Black:Brushes.White,Width=16,Height=16,Stretch=Stretch.Uniform};
  }
  bool? displayedPlaying=null;
  void StyleSlider(Slider slider){
   const string xaml=@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Slider'><Grid Height='24' Background='Transparent'><Track x:Name='PART_Track' VerticalAlignment='Center'><Track.DecreaseRepeatButton><RepeatButton Command='Slider.DecreaseLarge'><RepeatButton.Template><ControlTemplate TargetType='RepeatButton'><Border Height='4' CornerRadius='2' Background='{Binding Foreground, RelativeSource={RelativeSource AncestorType=Slider}}'/></ControlTemplate></RepeatButton.Template></RepeatButton></Track.DecreaseRepeatButton><Track.Thumb><Thumb Width='12' Height='12'><Thumb.Template><ControlTemplate TargetType='Thumb'><Border Background='White' CornerRadius='6'/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb><Track.IncreaseRepeatButton><RepeatButton Command='Slider.IncreaseLarge'><RepeatButton.Template><ControlTemplate TargetType='RepeatButton'><Border Height='4' CornerRadius='2' Background='#414146'/></ControlTemplate></RepeatButton.Template></RepeatButton></Track.IncreaseRepeatButton></Track></Grid></ControlTemplate>";
   slider.Foreground=accent;slider.Template=(ControlTemplate)System.Windows.Markup.XamlReader.Parse(xaml);
  }
  var progress=new Slider{Minimum=0,Maximum=1,Width=380,IsMoveToPointEnabled=true,IsEnabled=false};
  StyleSlider(progress);
  var time=new TextBlock{Foreground=Brushes.Silver,FontSize=11,HorizontalAlignment=HorizontalAlignment.Center};
  var timeline=new StackPanel{Margin=new Thickness(0,1,0,4)};timeline.Children.Add(progress);timeline.Children.Add(time);
  bool updatingProgress=false;
  bool seeking=false;
  DateTime seekUntil=DateTime.MinValue;
  double pendingSeek=-1;
  var seekTimer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(40)};
  Windows.Media.Control.GlobalSystemMediaTransportControlsSession? nativeSession=null;
  bool nativeCanSeek=false,nativePlaying=false,nativeCanToggle=false,nativeCanNext=false,nativeCanPrevious=false; double nativePosition=0,nativeDuration=0;
  var nativeKind=SpotifyMediaSelection.Kind.None;string nativeSource="",playbackKey="";
  bool playbackUsesBridge=false;int playbackGeneration=0,seekGeneration=0;
  void ResetSeek(){seeking=false;pendingSeek=-1;seekUntil=DateTime.MinValue;seekTimer.Stop();playbackGeneration++;}
  void PlaybackIdentity(bool useBridge,string key){if(playbackUsesBridge!=useBridge||playbackKey!=key){playbackUsesBridge=useBridge;playbackKey=key;ResetSeek();}}
  DateTime nativePositionAt=DateTime.MinValue;
  async System.Threading.Tasks.Task<bool> NativeTransport(string action,double destination=0){
   if(playbackUsesBridge)return bridge.Control(action,destination);
   var session=nativeSession;if(session==null)return false;
   try{
    return action switch{
     "next" when nativeCanNext=>await session.TrySkipNextAsync(),
     "previous" when nativeCanPrevious=>await session.TrySkipPreviousAsync(),
     "toggle" when nativeCanToggle=>await session.TryTogglePlayPauseAsync(),
     "seek" when nativeCanSeek&&double.IsFinite(destination)=>await session.TryChangePlaybackPositionAsync(TimeSpan.FromMilliseconds(Math.Clamp(destination,0,nativeDuration)).Ticks),
     _=>false};
   }catch{return false;}
  }
  async void FinishSeek(){
   seekTimer.Stop();if(!seeking||seekGeneration!=playbackGeneration){seeking=false;return;}seeking=false;double destination=progress.Value;
   pendingSeek=destination;seekUntil=DateTime.UtcNow.AddSeconds(3);
   int requestGeneration=playbackGeneration;
   if(!await NativeTransport("seek",destination)&&requestGeneration==playbackGeneration){pendingSeek=-1;seekUntil=DateTime.MinValue;}
  }
  progress.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent,new System.Windows.Input.MouseButtonEventHandler((_,_)=>{seeking=true;seekGeneration=playbackGeneration;seekTimer.Start();}),true);
  progress.ValueChanged+=(_,_)=>{if(seeking&&!updatingProgress)time.Text=TimeSpan.FromMilliseconds(progress.Value).ToString(@"m\:ss")+"   /   "+TimeSpan.FromMilliseconds(progress.Maximum).ToString(@"m\:ss");};
  progress.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent,new System.Windows.Input.MouseButtonEventHandler((_,_)=>progress.Dispatcher.BeginInvoke(new Action(FinishSeek))),true);
  progress.AddHandler(System.Windows.Controls.Primitives.Thumb.DragCompletedEvent,new System.Windows.Controls.Primitives.DragCompletedEventHandler((_,_)=>FinishSeek()),true);
  seekTimer.Tick+=(_,_)=>{if(seeking&&System.Windows.Input.Mouse.LeftButton==System.Windows.Input.MouseButtonState.Released)FinishSeek();};
  string artUrl="",bridgeArtKey="";
  GlobalSystemMediaTransportControlsSessionManager? mediaManager=null;
  string nativeTitle="",nativeArtist="";
  System.Windows.Media.Imaging.BitmapSource? nativeArt=null,bridgeArt=null;
  string nativeKey="";DateTime nativeMetadataAt=DateTime.MinValue,nextNativeArtTry=DateTime.MinValue;bool singleNativeDesktop=false;
  Button? playButton=null,previousButton=null,nextButton=null;
  void ApplyMediaArt(System.Windows.Media.Imaging.BitmapSource? image){
   if(art.Source==image)return;art.Source=compactArt.Source=image;
   if(image==null){artworkAccent=idleMusicAccent;return;}
   void Tint(){if(art.Source!=image)return;try{var tiny=new System.Windows.Media.Imaging.TransformedBitmap(image,new ScaleTransform(1.0/image.PixelWidth,1.0/image.PixelHeight));var pixel=new System.Windows.Media.Imaging.FormatConvertedBitmap(tiny,PixelFormats.Bgra32,null,0);var data=new byte[4];pixel.CopyPixels(data,4,0);artworkAccent=BrightAccent(data[2],data[1],data[0]);}catch{}}
   if(image is System.Windows.Media.Imaging.BitmapImage bitmap&&bitmap.IsDownloading)bitmap.DownloadCompleted+=(_,_)=>Tint();else Tint();
  }
  void RenderTimeline(double position,double duration,bool canSeek){
   progress.IsEnabled=canSeek&&duration>0;
   progress.ToolTip=progress.IsEnabled?"Seek in the selected Spotify session.":"This Spotify session has not exposed a seekable timeline.";
   if(!progress.IsVisible||seeking||progress.IsMouseCaptureWithin)return;
   position=Math.Clamp(position,0,Math.Max(0,duration));
   if(pendingSeek>=0&&(Math.Abs(position-pendingSeek)<1500||DateTime.UtcNow>=seekUntil)){pendingSeek=-1;seekUntil=DateTime.MinValue;}
   if(DateTime.UtcNow<seekUntil)return;
   updatingProgress=true;try{progress.Maximum=Math.Max(1,duration);progress.Value=position;}finally{updatingProgress=false;}
   time.Text=duration>0?TimeSpan.FromMilliseconds(position).ToString(@"m\:ss")+"   /   "+TimeSpan.FromMilliseconds(duration).ToString(@"m\:ss"):"Timeline unavailable";
  }
  void RenderPlayback(){
   bool bridgeReady=bridge.TryReadPlayback(out var track);
   bool useBridge=SpotifyMediaSelection.PreferBridge(bridgeReady,track.Playing,nativeKind,nativePlaying);
   bool available=useBridge||nativeSession!=null;
   var display=useBridge?SpotifyMediaSelection.ResolveDisplay(track.Title,track.Artist,track.Duration,track.Playing,nativeKind,nativeTitle,nativeArtist,nativeDuration,nativePlaying,(DateTime.UtcNow-nativeMetadataAt).TotalSeconds<7,singleNativeDesktop):new SpotifyMediaSelection.DisplayMetadata(nativeTitle,nativeArtist,true);
   string title=display.Title,by=display.Artist;
   bool playing=useBridge?track.Playing:nativePlaying;
   string key=useBridge?"bridge|"+title+"|"+by:nativeKey;
   PlaybackIdentity(useBridge,key);
   string shown=string.IsNullOrWhiteSpace(title)?"Spotify":title;
   if(song.Text!=shown)compactTitle.Text=song.Text=shown;if(artist.Text!=by)artist.Text=by;
   song.ToolTip=string.IsNullOrWhiteSpace(by)?shown:shown+" · "+by;
   if(playButton!=null){playButton.IsEnabled=available&&(useBridge||nativeCanToggle);if(displayedPlaying!=playing){displayedPlaying=playing;playButton.Content=MediaIcon(0xB3,playing);}}
   if(previousButton!=null)previousButton.IsEnabled=available&&(useBridge||nativeCanPrevious);
   if(nextButton!=null)nextButton.IsEnabled=available&&(useBridge||nativeCanNext);
   if(useBridge){
    string currentArtKey=title+"|"+by;
    if(currentArtKey!=bridgeArtKey||track.Art!=artUrl){bridgeArtKey=currentArtKey;artUrl=track.Art;bridgeArt=null;
     if(Uri.TryCreate(track.Art,UriKind.Absolute,out var uri)&&uri.Scheme=="https"&&(uri.Host=="i.scdn.co"||uri.Host=="image-cdn-ak.spotifycdn.com"||uri.Host=="image-cdn-fa.spotifycdn.com")){
      try{var bitmap=new System.Windows.Media.Imaging.BitmapImage();bitmap.BeginInit();bitmap.UriSource=uri;bitmap.DecodePixelWidth=96;bitmap.EndInit();bridgeArt=bitmap;}catch{}}
    }
    ApplyMediaArt(display.PreferNativeArtwork&&nativeArt!=null?nativeArt:bridgeArt);
    RenderTimeline(track.Position,track.Duration,track.Duration>0);
   }else{
    ApplyMediaArt(nativeArt);
    double elapsed=nativePlaying?Math.Clamp((DateTime.UtcNow-nativePositionAt).TotalMilliseconds,0,5000):0;
    RenderTimeline(nativePosition+elapsed,nativeDuration,available&&nativeCanSeek);
   }
  }
  var metadataTimer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
  bool metadataBusy=false;long lastMetadataStart=-10000;int mediaRefreshQueued=0;
  void RequestMediaRefresh(){
   if(window.Dispatcher.HasShutdownStarted||System.Threading.Interlocked.Exchange(ref mediaRefreshQueued,1)!=0)return;
   try{window.Dispatcher.BeginInvoke(new Action(()=>{System.Threading.Interlocked.Exchange(ref mediaRefreshQueued,0);RefreshMetadata();}),System.Windows.Threading.DispatcherPriority.Background);}
   catch{System.Threading.Interlocked.Exchange(ref mediaRefreshQueued,0);}
  }
  void MediaChanged(object sender,object args)=>RequestMediaRefresh();
  void DetachNative(){if(nativeSession!=null){try{nativeSession.MediaPropertiesChanged-=MediaChanged;nativeSession.PlaybackInfoChanged-=MediaChanged;}catch{}}nativeSession=null;}
  void ClearNative(){DetachNative();nativeKind=SpotifyMediaSelection.Kind.None;nativeSource=nativeKey=nativeTitle=nativeArtist="";nativeArt=null;nativeMetadataAt=nextNativeArtTry=DateTime.MinValue;singleNativeDesktop=false;nativeCanSeek=nativePlaying=nativeCanToggle=nativeCanNext=nativeCanPrevious=false;nativePosition=nativeDuration=0;}
  void DetachManager(){if(mediaManager!=null){try{mediaManager.SessionsChanged-=MediaChanged;mediaManager.CurrentSessionChanged-=MediaChanged;}catch{}}mediaManager=null;}
  async void RefreshMetadata(){
   if(metadataBusy||!window.IsVisible||Environment.TickCount64-lastMetadataStart<Math.Min(500,metadataTimer.Interval.TotalMilliseconds/2)||!moduleRecovery.Begin(RecoveryModule.Media,autoModuleRecovery))return;
   metadataBusy=true;lastMetadataStart=Environment.TickCount64;
   var mediaCancellation=moduleRecovery.Token(RecoveryModule.Media);
   try{
    if(mediaManager==null){mediaManager=await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask(mediaCancellation);mediaManager.SessionsChanged+=MediaChanged;mediaManager.CurrentSessionChanged+=MediaChanged;}
    var sessions=mediaManager.GetSessions().Where(x=>SpotifyMediaSelection.Identify(x.SourceAppUserModelId)!=SpotifyMediaSelection.Kind.None).ToArray();
    var current=mediaManager.GetCurrentSession();
    bool IsMatch(GlobalSystemMediaTransportControlsSession item,GlobalSystemMediaTransportControlsSession? other)=>other!=null&&(item.Equals(other)||(string.Equals(item.SourceAppUserModelId,other.SourceAppUserModelId,StringComparison.OrdinalIgnoreCase)&&sessions.Count(x=>string.Equals(x.SourceAppUserModelId,item.SourceAppUserModelId,StringComparison.OrdinalIgnoreCase))==1));
    var candidates=new List<SpotifyMediaSelection.Candidate>();var usable=new List<GlobalSystemMediaTransportControlsSession>();var playbacks=new List<GlobalSystemMediaTransportControlsSessionPlaybackInfo>();Exception? probeError=null;
    foreach(var item in sessions){try{var playback=item.GetPlaybackInfo();if(playback.PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed)continue;usable.Add(item);playbacks.Add(playback);candidates.Add(new(item.SourceAppUserModelId,playback.PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,IsMatch(item,current),IsMatch(item,nativeSession)));}catch(Exception ex){probeError=ex;}}
    int index=SpotifyMediaSelection.Pick(candidates);
    if(index<0){if(probeError!=null)throw probeError;ClearNative();RenderPlayback();moduleRecovery.Success(RecoveryModule.Media,"Waiting for Spotify");return;}
    var session=usable[index];var playbackInfo=playbacks[index];
    bool same=IsMatch(session,nativeSession);
    if(!same){ClearNative();RenderPlayback();}
    if(nativeSession==null||!nativeSession.Equals(session)){DetachNative();nativeSession=session;nativeSession.MediaPropertiesChanged+=MediaChanged;nativeSession.PlaybackInfoChanged+=MediaChanged;}
    nativeSource=session.SourceAppUserModelId;nativeKind=SpotifyMediaSelection.Identify(nativeSource);singleNativeDesktop=usable.Count(x=>SpotifyMediaSelection.Identify(x.SourceAppUserModelId)==SpotifyMediaSelection.Kind.Desktop)==1;
    var times=session.GetTimelineProperties();
    nativePlaying=playbackInfo.PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
    nativeCanSeek=playbackInfo.Controls.IsPlaybackPositionEnabled;nativeCanToggle=playbackInfo.Controls.IsPlayPauseToggleEnabled;nativeCanNext=playbackInfo.Controls.IsNextEnabled;nativeCanPrevious=playbackInfo.Controls.IsPreviousEnabled;
    nativeDuration=Math.Clamp(times.EndTime.TotalMilliseconds,0,604800000);
    nativePosition=Math.Clamp(times.Position.TotalMilliseconds,0,nativeDuration);
    if(nativePlaying&&times.LastUpdatedTime!=DateTimeOffset.MinValue)nativePosition=Math.Clamp(nativePosition+Math.Clamp((DateTimeOffset.UtcNow-times.LastUpdatedTime).TotalMilliseconds,0,5000),0,nativeDuration);
    nativePositionAt=DateTime.UtcNow;
    var props=await session.TryGetMediaPropertiesAsync().AsTask(mediaCancellation);nativeTitle=props.Title??"";nativeArtist=props.Artist??"";nativeMetadataAt=DateTime.UtcNow;
    var key=nativeSource+"|"+nativeTitle+"|"+nativeArtist+"|"+props.AlbumTitle;
    if(key!=nativeKey){nativeKey=key;nativeArt=null;nextNativeArtTry=DateTime.MinValue;}
    if(nativeArt==null&&DateTime.UtcNow>=nextNativeArtTry){nextNativeArtTry=DateTime.UtcNow.AddSeconds(10);if(props.Thumbnail!=null){try{using var stream=await props.Thumbnail.OpenReadAsync().AsTask(mediaCancellation);using var input=System.IO.WindowsRuntimeStreamExtensions.AsStreamForRead(stream);var bmp=new System.Windows.Media.Imaging.BitmapImage();bmp.BeginInit();bmp.CacheOption=System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;bmp.DecodePixelWidth=96;bmp.StreamSource=input;bmp.EndInit();bmp.Freeze();nativeArt=bmp;}catch(OperationCanceledException) when(mediaCancellation.IsCancellationRequested){throw;}catch{}}}
    mediaCancellation.ThrowIfCancellationRequested();RenderPlayback();moduleRecovery.Success(RecoveryModule.Media,"Spotify session read");
   }catch(Exception ex){moduleRecovery.Failure(RecoveryModule.Media,ex);ClearNative();if(autoModuleRecovery)DetachManager();RenderPlayback();}
   finally{metadataBusy=false;moduleRecovery.End(RecoveryModule.Media);}
  }
  metadataTimer.Tick+=(_,_)=>RefreshMetadata();
  metadataTimer.Start();window.Loaded+=(_,_)=>RefreshMetadata();
  window.Closed+=(_,_)=>{metadataTimer.Stop();DetachNative();DetachManager();};
  void Round(Button b,bool primary=false){
   var template=new ControlTemplate(typeof(Button));
   var border=new FrameworkElementFactory(typeof(Border));border.SetValue(Border.CornerRadiusProperty,new CornerRadius(22));border.SetValue(Border.BackgroundProperty,primary?Brushes.White:new SolidColorBrush(Color.FromRgb(36,36,40)));
   var presenter=new FrameworkElementFactory(typeof(ContentPresenter));presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Center);presenter.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);border.AppendChild(presenter);template.VisualTree=border;b.Template=template;if(double.IsNaN(b.Width)){if(b.Content is string label)b.MinWidth=Math.Max(b.MinWidth,Math.Min(240,label.Length*7+24));else b.Width=primary?44:38;}if(double.IsNaN(b.Height))b.Height=primary?44:32;b.Foreground=primary?Brushes.Black:Brushes.White;
  }
  var hide=new Button { Content="Hide", Margin=new Thickness(5), Padding=new Thickness(8) };
  var exit=new Button { Content="Exit", Margin=new Thickness(5), Padding=new Thickness(8) };
  var bars=new StackPanel { Orientation=Orientation.Horizontal, VerticalAlignment=VerticalAlignment.Center };
  var meters=new Border[5]; for(int i=0;i<5;i++){meters[i]=new Border{Width=4,Height=28,RenderTransformOrigin=new Point(.5,.5),RenderTransform=new ScaleTransform(1,.11),Margin=new Thickness(2,0,2,0),CornerRadius=new CornerRadius(2),Background=accent};bars.Children.Add(meters[i]);}
  var expandedBars=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,Height=28,Margin=new Thickness(0,0,0,0)};
  var wideMeters=new Border[24];for(int i=0;i<24;i++){wideMeters[i]=new Border{Width=5,Height=36,RenderTransformOrigin=new Point(.5,.5),RenderTransform=new ScaleTransform(1,.11),Margin=new Thickness(2,0,2,0),CornerRadius=new CornerRadius(3),Background=accent,VerticalAlignment=VerticalAlignment.Center};expandedBars.Children.Add(wideMeters[i]);}
  SkiaSharp.Views.WPF.SKElement? skiaBars=null;float skiaLevel=0;double skiaTime=0;bool skiaFailed=false;
  void EnsureSkia(){if(skiaBars!=null||skiaFailed)return;try{skiaBars=new SkiaSharp.Views.WPF.SKElement{Width=216,Height=28,Visibility=Visibility.Collapsed};skiaBars.PaintSurface+=(_,args)=>{try{var canvas=args.Surface.Canvas;canvas.Clear(SkiaSharp.SKColors.Transparent);float w=args.Info.Width/24f;using var paint=new SkiaSharp.SKPaint{IsAntialias=true,Color=new SkiaSharp.SKColor(accent.Color.R,accent.Color.G,accent.Color.B)};for(int j=0;j<24;j++){float h=(float)(args.Info.Height*(.11+.78*skiaLevel*(.55+.45*Math.Sin(skiaTime*8+j*.7))));canvas.DrawRoundRect(new SkiaSharp.SKRect(j*w+w*.22f,(args.Info.Height-h)/2,(j+1)*w-w*.22f,(args.Info.Height+h)/2),w*.25f,w*.25f,paint);}}catch{skiaFailed=true;}};expandedBars.Children.Add(skiaBars);}catch{skiaFailed=true;}}

  panel.Children.Add(bars); compactTitle.Visibility=Visibility.Visible; panel.Width=242; panel.HorizontalAlignment=HorizontalAlignment.Center;
  foreach(var b in new[]{hide,exit}) { Round(b); b.Width=48; b.Background=new SolidColorBrush(Color.FromRgb(42,42,48)); b.Foreground=Brushes.White; b.BorderThickness=new Thickness(0); b.Visibility=Visibility.Visible; b.Opacity=0; b.IsHitTestVisible=false; }
  var mediaPanel=new StackPanel { Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Center, Opacity=0, IsHitTestVisible=false };
  foreach(var item in new (string label,byte key)[]{("⏮",0xB1),("▶ / Ⅱ",0xB3),("⏭",0xB0)}) {
   var control=new Button { Content=item.label, Foreground=Brushes.White, Background=new SolidColorBrush(Color.FromRgb(42,42,48)), BorderThickness=new Thickness(0), Margin=new Thickness(3), Padding=new Thickness(8) };
   byte key=item.key; Round(control,key==0xB3);control.Content=MediaIcon(key);if(key==0xB3)playButton=control;else if(key==0xB1)previousButton=control;else nextButton=control;control.IsEnabled=false; control.Click+=async (_,_)=>{string action=key==0xB1?"previous":key==0xB0?"next":"toggle";await NativeTransport(action);}; mediaPanel.Children.Add(control);
  }
  
  var volume=new Slider { Minimum=0,Maximum=100,Width=164,Margin=new Thickness(8),Foreground=new SolidColorBrush(Color.FromRgb(30,215,96)),IsMoveToPointEnabled=true };
  StyleSlider(volume);
  var volumeText=new TextBlock { Foreground=Brushes.White,FontSize=11,MaxWidth=143,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center,Text="Volume" };
  var volumeRow=new StackPanel { Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center };volumeRow.Children.Add(volume);volumeRow.Children.Add(volumeText);
  var connectQuick=new Button{Content="Connect Spotify",Visibility=Visibility.Collapsed,Width=124,Height=28,Margin=new Thickness(8,0,0,0),ToolTip="Connect once through Spotify to control the desktop app volume directly."};Round(connectQuick);volumeRow.Children.Add(connectQuick);
  bool spotifyDesktopDetected=false;DateTime nextSpotifyDetect=DateTime.MinValue;

  using var spotifyConnect=new SpotifyConnectVolume();
  var spotifyAudio=new SpotifyAudioEngine();
  bool allowWindowsSpotify=true;
  SpotifyAudioEngine.Request? directRequest=null;string? directDevice=null;bool directBusy=false;long lastDirectDispatch=-10000;bool directRelease=false;
  var audioSnapshot=new SpotifyAudioEngine.Snapshot(0,0,false,0);
  var volumeRoute=SpotifyAudioEngine.Route.None;
  SpotifyAudioEngine.Request? queuedVolume=null;
  bool syncing=false,nativeWriteBusy=false;
  DateTime volumeUntil=DateTime.MinValue;
  volume.IsEnabled=false;
  void UpdateVolumeUI(){
   bool linked=bridge.Read(out double v);
   var route=nativeKind==SpotifyMediaSelection.Kind.NamedSpotify&&!playbackUsesBridge?SpotifyAudioEngine.Route.None:SpotifyAudioEngine.SelectRoute(linked,audioSnapshot.Count,spotifyConnect.Configured,spotifyConnect.Current!=null,allowWindowsSpotify);
   if(route!=volumeRoute){queuedVolume=null;directRequest=null;directDevice=null;volumeUntil=DateTime.MinValue;volumeRoute=route;}
   volume.IsEnabled=route!=SpotifyAudioEngine.Route.None;
   volume.Visibility=route==SpotifyAudioEngine.Route.None?Visibility.Collapsed:Visibility.Visible;
   volume.ToolTip=route switch{
    SpotifyAudioEngine.Route.Bridge=>"Spotify internal volume · optional Spicetify connected.",
    SpotifyAudioEngine.Route.Direct=>"Official Spotify Connect volume · "+spotifyConnect.Status,
    SpotifyAudioEngine.Route.Windows=>"Spotify Windows app volume · independent of Spotify internal slider. Windows mute is preserved.",
    _=>spotifyConnect.Configured?spotifyConnect.Status+" · "+bridge.Status:allowWindowsSpotify?"Play audio in Spotify to create a Windows audio session.":bridge.HasInstalledExtension?bridge.Status:"Connect Spotify in Control Center → Permissions for direct volume."};
   if(route==SpotifyAudioEngine.Route.None){
    volumeText.ToolTip=volume.ToolTip;
    volumeText.Text=nativeKind==SpotifyMediaSelection.Kind.NamedSpotify&&!playbackUsesBridge?"Volume in Spotify player":
     spotifyConnect.NeedsAuthorization?"Reconnect Spotify":
     spotifyConnect.Configured&&spotifyConnect.Status.StartsWith("Play Spotify")?"Play Spotify to connect":
     spotifyConnect.Configured&&spotifyConnect.Status.Contains("limit",StringComparison.OrdinalIgnoreCase)?"Spotify limit · retrying":
     spotifyConnect.Configured||bridge.HasInstalledExtension?"Reconnecting Spotify…":allowWindowsSpotify?"Open Spotify":"Connect Spotify";return;
   }
   if(volume.IsMouseCaptureWithin||queuedVolume!=null||directRequest!=null||nativeWriteBusy||directBusy||DateTime.UtcNow<volumeUntil)return;
   double actual=route==SpotifyAudioEngine.Route.Bridge?v:route==SpotifyAudioEngine.Route.Direct?(spotifyConnect.Current?.Volume??0)/100d:audioSnapshot.Volume;
   syncing=true;try{
    if(Math.Abs(volume.Value-actual*100)>.05)volume.Value=actual*100;
    volumeText.Text=(route==SpotifyAudioEngine.Route.Windows?(audioSnapshot.Muted?"Muted":"Windows"):"Spotify")+$" · {volume.Value:0}%";
   }finally{syncing=false;}
  }
  var volumeSyncTimer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(50)};
  volumeSyncTimer.Tick+=async (_,_)=>{
   if(!window.IsVisible)return;
   if(volumeRow.IsVisible)UpdateVolumeUI();
   if(!directBusy&&directRequest is SpotifyAudioEngine.Request direct&&directDevice is string target&&(directRelease||Environment.TickCount64-lastDirectDispatch>=(volume.IsMouseCaptureWithin?450:120))){
    directRequest=null;directDevice=null;directRelease=false;lastDirectDispatch=Environment.TickCount64;
    if(volumeRoute==SpotifyAudioEngine.Route.Direct&&Environment.TickCount64-direct.Created<=3000&&spotifyConnect.Current?.Id==target){
     directBusy=true;try{bool sent=await spotifyConnect.SetVolumeAsync((int)Math.Round(direct.Value*100),target,direct.Created);if(volumeRoute==SpotifyAudioEngine.Route.Direct)volumeUntil=sent?DateTime.UtcNow.AddMilliseconds(1200):DateTime.MinValue;}finally{directBusy=false;}
    }
   }
   if(nativeWriteBusy||queuedVolume is not SpotifyAudioEngine.Request request)return;
   queuedVolume=null;
   if(volumeRoute!=SpotifyAudioEngine.Route.Windows||!SpotifyAudioEngine.IsFresh(request,Environment.TickCount64))return;
   nativeWriteBusy=true;
   try{
    int written=await System.Threading.Tasks.Task.Run(()=>spotifyAudio.Write(request.Value,()=>!bridge.Read(out double ignored)&&spotifyConnect.Current==null&&allowWindowsSpotify&&nativeKind!=SpotifyMediaSelection.Kind.NamedSpotify&&SpotifyAudioEngine.IsFresh(request,Environment.TickCount64)));
    if(written==0&&volumeRoute==SpotifyAudioEngine.Route.Windows){volumeUntil=DateTime.MinValue;volumeText.Text="Waiting for Spotify";}
   }finally{nativeWriteBusy=false;}
  };
  volumeSyncTimer.Start();
  volume.ValueChanged+=(_,_)=>{
   if(syncing||!volume.IsEnabled)return;
   volumeUntil=DateTime.UtcNow.AddMilliseconds(500);
   double value=volume.Value/100;
   if(volumeRoute==SpotifyAudioEngine.Route.Bridge){
    if(!bridge.Set(value)){UpdateVolumeUI();return;}
   }else if(volumeRoute==SpotifyAudioEngine.Route.Direct){
    if(spotifyConnect.Current is not SpotifyConnectVolume.Device target){UpdateVolumeUI();return;}
    directRequest=new(value,Environment.TickCount64);directDevice=target.Id;
   }else if(volumeRoute==SpotifyAudioEngine.Route.Windows){
    if(bridge.Read(out double ignored)||spotifyConnect.Current!=null||!allowWindowsSpotify||nativeKind==SpotifyMediaSelection.Kind.NamedSpotify){UpdateVolumeUI();return;}
    queuedVolume=new(value,Environment.TickCount64);
   }else return;
   volumeText.Text=(volumeRoute==SpotifyAudioEngine.Route.Windows?(audioSnapshot.Muted?"Muted":"Windows"):"Spotify")+$" · {volume.Value:0}%";
  };
  volume.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent,new System.Windows.Input.MouseButtonEventHandler((_,_)=>{if(directRequest!=null)directRelease=true;}),true);
  volume.PreviewMouseWheel+=(_,e)=>{if(volume.IsEnabled)volume.Value=Math.Clamp(volume.Value+(e.Delta>0?2:-2),0,100);e.Handled=true;};
  var audioTimer=new System.Windows.Threading.DispatcherTimer { Interval=TimeSpan.FromMilliseconds(180) };
  double level=0,targetLevel=0;
  bool polling=false;
  audioTimer.Tick+=async (_,_)=>{if(polling||!window.IsVisible)return;polling=true;try{
   if(moduleRecovery.Begin(RecoveryModule.Audio,autoModuleRecovery)){
    try{audioSnapshot=await System.Threading.Tasks.Task.Run(()=>spotifyAudio.Read(true));moduleRecovery.Success(RecoveryModule.Audio,audioSnapshot.Count>0?"Audio sessions read":"Waiting for local audio session");}
    catch(Exception ex){moduleRecovery.Failure(RecoveryModule.Audio,ex);audioSnapshot=new SpotifyAudioEngine.Snapshot(0,0,false,0);queuedVolume=null;}
    finally{moduleRecovery.End(RecoveryModule.Audio);}
   }
   targetLevel=audioSnapshot.Peak;RenderPlayback();UpdateVolumeUI();}catch(Exception ex){volumeText.Text="Audio error";volume.ToolTip=ex.Message;}finally{polling=false;}};
  audioTimer.Start();
  var tabs=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,Height=32,Visibility=Visibility.Collapsed};
  var settingsSurface=new SolidColorBrush(Color.FromRgb(15,17,23));
  var settingsCard=new SolidColorBrush(Color.FromRgb(26,29,38));
  var settingsEdge=new SolidColorBrush(Color.FromRgb(42,45,57));
  var settingsAccent=new SolidColorBrush(Color.FromRgb(182,170,255));
  double settingsWidth=Math.Min(860,Math.Max(620,SystemParameters.WorkArea.Width-24));
  double settingsHeight=Math.Min(590,Math.Max(420,SystemParameters.WorkArea.Height-32));
  double settingsViewport=settingsHeight-153;
  var settingsPage=new StackPanel{Visibility=Visibility.Collapsed,Margin=new Thickness(18,4,18,10)};
  var settingsLabel=new TextBlock{Text="Eclipse settings",Foreground=Brushes.White,FontSize=23,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,6)};
  settingsPage.Children.Add(settingsLabel);
  settingsPage.Children.Add(new TextBlock{Text="Created & Developed by Lolo",Foreground=Brushes.Silver,FontSize=12,Margin=new Thickness(0,0,0,8)});
  var updateStatus=new TextBlock{Text="Standalone beta channel",Foreground=Brushes.Silver,FontSize=12,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,6)};
  var updateButton=new Button{Content="Check for updates",Height=30,Margin=new Thickness(0,0,0,6)};Round(updateButton);updateButton.Width=190;
  var installButton=new Button{Content="Install and restart",Height=30,Visibility=Visibility.Collapsed};Round(installButton);installButton.Width=190;
  var updateProgress=new ProgressBar{Height=6,Minimum=0,Maximum=100,Visibility=Visibility.Collapsed,Margin=new Thickness(0,4,0,4)};
  settingsPage.Children.Add(new TextBlock{Text="Installed version: "+System.Reflection.Assembly.GetExecutingAssembly().GetName().Version,Foreground=Brushes.Silver,FontSize=12,Margin=new Thickness(0,0,0,5)});settingsPage.Children.Add(updateStatus);settingsPage.Children.Add(updateButton);settingsPage.Children.Add(updateProgress);settingsPage.Children.Add(installButton);
  var prefPath=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"EclipseIsland","settings.json");
  var installFolder=System.IO.Path.Combine(System.IO.Path.GetDirectoryName(prefPath)!,"App");
  var settingsStore=new SettingsRecoveryStore(prefPath);
  var settingsLoad=settingsStore.Load();
  bool firstLaunch=settingsLoad.FirstLaunch;
  var prefs=settingsLoad.Preferences;themeIndex=EclipseTheme.Selected(prefs);
  DesktopWidgetsWindow? desktopWidgets=null;
  bool DesktopWidgetsEnabled()=>DesktopPreferences.On(prefs,"desktopWidgets");
  bool DesktopSystemVisible()=>desktopWidgets?.IsVisible==true&&DesktopPreferences.CardOn(prefs,"system");
  string desktopSystemValue="Measuring…";long desktopSystemAt=0;
  bool defaultsChanged=StartupReadiness.ApplyDefaults(prefs,firstLaunch);
  if(firstLaunch&&InitialReportingConsent){prefs["remoteDiagnostics"]=true;prefs["remoteBetaDiagnostics"]=true;defaultsChanged=true;}
  bool Enabled(string key)=>!prefs.TryGetValue(key,out bool value)||value;
  autoModuleRecovery=Enabled("smartModuleRecovery");
  var settingsBackupStatus=new TextBlock{Text=settingsLoad.Status,Foreground=Brushes.Silver,FontSize=12,TextWrapping=TextWrapping.Wrap};
  var settingsLoadNotice=new TextBlock{Text=settingsLoad.Status,Foreground=settingsAccent,FontSize=12,TextWrapping=TextWrapping.Wrap,Visibility=settingsLoad.Recovered?Visibility.Visible:Visibility.Collapsed};
  bool SavePrefs(){var result=settingsStore.Save(prefs);settingsBackupStatus.Text=result.Status;if(!result.Saved)updateStatus.Text=result.Status;return result.Saved;}
  if(defaultsChanged||settingsLoad.NeedsSave)SavePrefs();
  string permanentInstallStatus="Permanent installation: "+installFolder;
  bool permanentLaunchRequested=false;
  bool LaunchPermanent(PermanentInstaller.Result result){
   permanentInstallStatus=result.Status;
   if(result.LaunchPath==null)return false;
   var source=Environment.ProcessPath??throw new InvalidOperationException();
   var launch=new System.Diagnostics.ProcessStartInfo(result.LaunchPath){UseShellExecute=false,WorkingDirectory=installFolder};
   launch.ArgumentList.Add("--permanent-launch");launch.ArgumentList.Add(Environment.ProcessId.ToString());
   using var child=System.Diagnostics.Process.Start(launch);
   if(child==null){permanentInstallStatus="Verified copy saved; open the permanent installation to continue.";return false;}
   PermanentInstaller.RepairStartup(source,result.LaunchPath);
   permanentLaunchRequested=true;return true;
  }
  if(Enabled("autoPermanentInstall")&&!Array.Exists(args,a=>a=="--permanent-launch"||a=="--recovered"||a=="--update-health"||a=="--safe-mode"||a=="--smoke-test")){
   try{if(!string.Equals(Environment.ProcessPath,System.IO.Path.Combine(installFolder,"EclipseIsland.exe"),StringComparison.OrdinalIgnoreCase)&&(!Enabled("pauseGaming")||!GameRunning())){
    if(LaunchPermanent(PermanentInstaller.Prepare(Environment.ProcessPath!,installFolder))){app.Shutdown();return;}
   }}catch{permanentInstallStatus="Automatic installation deferred; existing files preserved.";}
  }
  if(string.Equals(Environment.ProcessPath,System.IO.Path.Combine(installFolder,"EclipseIsland.exe"),StringComparison.OrdinalIgnoreCase)){
   permanentInstallStatus="Installed permanently · automatic signed updates ready";
   window.Loaded+=(_,_)=>{_ = System.Threading.Tasks.Task.Run(()=>PermanentInstaller.EnsureShortcut(Environment.ProcessPath!));};
  }
  Action? refreshBudget=null;
  var options=new StackPanel();
  bool manualSafeMode=Array.Exists(args,a=>a=="--safe-mode");
  string DesktopSystemText()=>manualSafeMode||!Enabled("resourceMonitor")?"Paused":Environment.TickCount64-desktopSystemAt>45000||desktopSystemAt==0?"Measuring…":desktopSystemValue;
  var appearance=new ControlCenterPage();var hardware=new ControlCenterPage();var compatibility=new ControlCenterPage{AllowColumns=false};var performance=new TextBlock{Foreground=Brushes.Silver,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,8)};var cpuCard=new TelemetryCard("System CPU",Color.FromRgb(116,183,255));
  var ramCard=new TelemetryCard("System memory",Color.FromRgb(141,220,173));
  hardware.Children.Add(cpuCard);hardware.Children.Add(ramCard);hardware.Children.Add(performance);
  bool resourcePressure=false,batteryReduced=false;

  int profile=1;bool scanned=false;ulong memoryBytes=0;
  var specs=new TextBlock{Foreground=Brushes.Silver,Text="Scanning local hardware…",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,8)};
  hardware.Children.Add(specs);
  var inventoryText=new TextBlock{Text="Scan to identify installed components. Unsupported readings remain unavailable.",Foreground=Brushes.Silver,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,8)};
  var inventoryButton=new Button{Content="Scan My PC",Width=180,Margin=new Thickness(0,4,0,4)};Round(inventoryButton);
  var componentStatus=new TextBlock{Text="Live component readings refresh while this panel is open.",Foreground=Brushes.Silver,FontSize=12,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,4)};
  var adapterButton=new Button{Content="Refresh component sensors",Width=210,Margin=new Thickness(0,4,0,4)};Round(adapterButton);
  var adapterText=new TextBlock{Text="Waiting for readings…",Foreground=Brushes.Silver,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,10)};
  var coreText=new TextBlock{Text="Waiting for readings…",Foreground=Brushes.Silver,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,10)};
  var driveText=new TextBlock{Text="Waiting for readings…",Foreground=Brushes.Silver,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,4)};
  var inventoryPanel=new StackPanel();inventoryPanel.Children.Add(new TextBlock{Text="MY PC / HARDWARE INVENTORY",Foreground=Brushes.White,FontSize=15});inventoryPanel.Children.Add(inventoryButton);inventoryPanel.Children.Add(inventoryText);inventoryPanel.Children.Add(componentStatus);inventoryPanel.Children.Add(adapterButton);
  void AddSensorSection(string heading,TextBlock readings){inventoryPanel.Children.Add(new TextBlock{Text=heading,Foreground=Brushes.White,FontSize=13,Margin=new Thickness(0,6,0,0)});inventoryPanel.Children.Add(readings);}
  AddSensorSection("INDIVIDUAL GPUs",adapterText);AddSensorSection("LOGICAL CPU PROCESSORS",coreText);AddSensorSection("PHYSICAL DRIVES",driveText);
  hardware.Children.Add(new Border{CornerRadius=new CornerRadius(12),Background=new SolidColorBrush(Color.FromRgb(30,30,38)),Padding=new Thickness(12),Margin=new Thickness(0,8,0,8),Child=inventoryPanel});
  bool inventoryScanned=false;
  async System.Threading.Tasks.Task ScanInventory(){if(!inventoryButton.IsEnabled)return;inventoryButton.IsEnabled=false;inventoryText.Text="Scanning local hardware…";try{inventoryText.Text=await System.Threading.Tasks.Task.Run(HardwareInventory.Scan);betaDiagnostics.ObserveInventory(inventoryText.Text);inventoryScanned=true;}catch{inventoryText.Text="Hardware inventory unavailable.";}finally{inventoryButton.IsEnabled=true;}}
  inventoryButton.Click+=async (_,_)=>await ScanInventory();

  var mode=new ComboBox{Margin=new Thickness(0,4,0,8)};foreach(var name in new[]{"Automatic","Lightweight","Balanced","Performance"})mode.Items.Add(name);
  mode.SelectedIndex=prefs.TryGetValue("profileLight",out var light)&&light?1:prefs.TryGetValue("profileBalanced",out var balanced)&&balanced?2:prefs.TryGetValue("profileFast",out var fast)&&fast?3:0;
  hardware.Children.Add(mode);
  void ApplyProfile(){profile=mode.SelectedIndex>0?mode.SelectedIndex-1:!scanned?0:memoryBytes<12UL*1024*1024*1024||Environment.ProcessorCount<6?0:memoryBytes>=24UL*1024*1024*1024&&Environment.ProcessorCount>=12?2:1;audioTimer.Interval=TimeSpan.FromMilliseconds(profile==0?350:profile==1?220:180);}
  mode.SelectionChanged+=(_,_)=>{prefs["profileLight"]=mode.SelectedIndex==1;prefs["profileBalanced"]=mode.SelectedIndex==2;prefs["profileFast"]=mode.SelectedIndex==3;SavePrefs();ApplyProfile();refreshBudget?.Invoke();};
  async System.Threading.Tasks.Task ScanHardware(){try{var result=await System.Threading.Tasks.Task.Run(()=>{using var key=Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");string cpu=key?.GetValue("ProcessorNameString")?.ToString()?.Trim()??"Unknown CPU";ulong ram=new Microsoft.VisualBasic.Devices.ComputerInfo().TotalPhysicalMemory;return (cpu,ram);});memoryBytes=result.ram;scanned=true;betaDiagnostics.ObserveHardware(result.cpu,Environment.ProcessorCount,result.ram);specs.Text=result.cpu+"\n"+Environment.ProcessorCount+" logical processors · "+(memoryBytes/1073741824.0).ToString("0.#")+" GB RAM\n"+Environment.OSVersion.VersionString+"\nGraphics capability tier: "+(RenderCapability.Tier>>16);ApplyProfile();}catch{specs.Text="Hardware scan unavailable; conservative defaults active.";}}
  var rescan=new Button{Content="Rescan hardware",Margin=new Thickness(0,4,0,4)};Round(rescan);rescan.Width=160;rescan.Click+=async (_,_)=>await ScanHardware();hardware.Children.Add(rescan);
  window.Loaded+=async (_,_)=>await ScanHardware();ApplyProfile();
  var preferenceSwitches=new System.Collections.Generic.Dictionary<string,System.Collections.Generic.List<CheckBox>>();
  void Option(string key,string label,StackPanel? target=null){
   var toggle=new CheckBox{Content=label,IsChecked=Enabled(key),Foreground=Brushes.White};
   if(!preferenceSwitches.TryGetValue(key,out var mirrors)){mirrors=new System.Collections.Generic.List<CheckBox>();preferenceSwitches.Add(key,mirrors);}
   mirrors.Add(toggle);
   toggle.Click+=(_,_)=>{prefs[key]=toggle.IsChecked==true;SavePrefs();foreach(var mirror in mirrors)mirror.IsChecked=Enabled(key);refreshBudget?.Invoke();};
   (target??options).Children.Add(toggle);
  }
  Option("smartPerformance","Adaptive resource management",hardware);
  Option("batterySaver","Reduce activity on battery",hardware);
  var readinessSummary=new TextBlock{Foreground=Brushes.Silver,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,5,0,5),Text="Automatic setup checks pending…"};
  Border SettingsCard(UIElement child)=>new Border{Background=settingsCard,BorderBrush=settingsEdge,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(12),Padding=new Thickness(14),Margin=new Thickness(0,0,0,10),Child=child};
  TextBlock SettingsHeading(string label)=>new TextBlock{Text=label,FontSize=16,FontWeight=FontWeights.SemiBold,Foreground=Brushes.White,Margin=new Thickness(0,4,0,10),TextWrapping=TextWrapping.Wrap};
  var readinessPanel=new StackPanel();bool hardwareConsentBusy=false;
  var diagnostics=new TextBlock{Foreground=Brushes.Silver,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,9),Text="Checking local readiness…"};
  readinessPanel.Children.Add(diagnostics);
  var readinessGrid=new System.Windows.Controls.Primitives.UniformGrid{Columns=2};
  TextBlock ReadinessTile(string label){
   var tile=new StackPanel();tile.Children.Add(new TextBlock{Text=label,Foreground=Brushes.Silver,FontSize=12,Margin=new Thickness(0,0,0,5),TextWrapping=TextWrapping.Wrap});
   var value=new TextBlock{Text="Checking…",Foreground=Brushes.White,FontSize=14,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap};tile.Children.Add(value);
   readinessGrid.Children.Add(new Border{Background=settingsSurface,CornerRadius=new CornerRadius(8),Margin=new Thickness(0,0,6,6),Padding=new Thickness(10),Child=tile});return value;
  }
  var accessDisk=ReadinessTile("Installation");var accessAudio=ReadinessTile("Audio outputs");var accessGpu=ReadinessTile("Graphics renderer");var accessCpu=ReadinessTile("CPU sensor driver");
  readinessPanel.Children.Add(readinessGrid);
  void ReadinessValue(TextBlock tile,string value,bool ok){tile.Text=value;tile.Foreground=ok?new SolidColorBrush(Color.FromRgb(133,224,176)):new SolidColorBrush(Color.FromRgb(247,193,117));}
  var checkAccess=new Button{Content="Run compatibility checks",Margin=new Thickness(0,4,0,4)};Round(checkAccess);checkAccess.Width=210;checkAccess.HorizontalAlignment=HorizontalAlignment.Left;readinessPanel.Children.Add(checkAccess);
  var installDriver=new Button{Content="Set up signed PawnIO driver",Width=235,Margin=new Thickness(0,4,0,4),Visibility=Visibility.Collapsed,HorizontalAlignment=HorizontalAlignment.Left};Round(installDriver);readinessPanel.Children.Add(installDriver);
  var driverFeedback=new TextBlock{Foreground=Brushes.Silver,TextWrapping=TextWrapping.Wrap};readinessPanel.Children.Add(driverFeedback);
  async System.Threading.Tasks.Task CheckAccess(){
   if(!checkAccess.IsEnabled)return;
   checkAccess.IsEnabled=false;checkAccess.Content="Checking…";diagnostics.Text=readinessSummary.Text="Checking local permissions and compatibility…";
   try{
    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
    bool spotify=bridge.Read(out double ignored);
    var report=await System.Threading.Tasks.Task.Run(()=>{
     string write="Unavailable",audio="Unavailable",target="Not verified";
     try{
      var version=System.Reflection.Assembly.GetExecutingAssembly().GetName().Version!;
      var selected=PermanentUpdateTarget.Select(Environment.ProcessPath!,version,installFolder);target=selected.Permanent?"Permanent installation":"Running installation";
      var dir=System.IO.Path.GetDirectoryName(selected.Path)!;var probe=System.IO.Path.Combine(dir,".eclipse-access-"+Guid.NewGuid().ToString("N"));
      using(var f=new System.IO.FileStream(probe,System.IO.FileMode.CreateNew,System.IO.FileAccess.Write,System.IO.FileShare.None,1,System.IO.FileOptions.DeleteOnClose)){f.WriteByte(0);}write="Available";
     }catch{}
     try{using var e=new MMDeviceEnumerator();audio=e.EnumerateAudioEndPoints(DataFlow.Render,DeviceState.Active).Count>0?"Available":"No active output";}catch{}
     return(write,audio,target,driver:TemperatureSensorEngine.DriverReadiness());
    });
    int tier=RenderCapability.Tier>>16;
    betaDiagnostics.ObserveReadiness(report.write=="Available",report.audio=="Available",tier,report.driver);
    readinessSummary.Text=report.write=="Available"&&report.audio=="Available"?"Core setup checks passed · adaptive mode ready.":"Setup checks complete · see Permissions for items to review.";
    diagnostics.Text="Last checked "+DateTime.Now.ToString("h:mm:ss tt")+" · "+readinessSummary.Text;
    ReadinessValue(accessDisk,report.target+" · "+report.write,report.write=="Available");
    ReadinessValue(accessAudio,report.audio,report.audio=="Available");
    ReadinessValue(accessGpu,tier==0?"Software rendering":"Hardware tier "+tier,tier>0);
    accessCpu.Text=report.driver;accessCpu.Foreground=Brushes.White;installDriver.Visibility=report.driver.StartsWith("PawnIO not detected",StringComparison.Ordinal)||report.driver.StartsWith("Update PawnIO",StringComparison.Ordinal)?Visibility.Visible:Visibility.Collapsed;if(installDriver.Visibility==Visibility.Visible){readinessSummary.Text+=" Optional CPU driver setup available in Permissions.";diagnostics.Text=readinessSummary.Text;}
   }catch{diagnostics.Text=readinessSummary.Text="Some setup checks could not complete.";}
   finally{checkAccess.Content="Run compatibility checks";checkAccess.IsEnabled=true;}
  }
  checkAccess.Click+=async (_,_)=>await CheckAccess();
  Option("autoCompatibility","Run setup checks automatically",readinessPanel);
  allowWindowsSpotify=!prefs.TryGetValue("spotifyWindowsFallback",out bool allowFallback)||allowFallback;
  var spotifySection=new StackPanel();
  spotifySection.Children.Add(SettingsHeading("Spotify volume"));
  spotifySection.Children.Add(new TextBlock{Text="Control Spotify directly with an existing bridge or an authorized Premium account. Direct control does not use the Windows mixer.",Foreground=Brushes.Silver,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,6,0,6)});
  var spotifyStatus=new TextBlock{Text=spotifyConnect.Status,Foreground=Brushes.Silver,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,6)};
  var idField=new TextBox{Text=spotifyConnect.ClientId,MaxLength=32,Margin=new Thickness(0,3,0,6),ToolTip="Public Client ID only. Never enter a client secret."};
  var deviceField=new TextBox{Text=spotifyConnect.DeviceName,MaxLength=100,Margin=new Thickness(0,3,0,6),ToolTip="Exact name shown for this computer in Spotify Connect."};
  var spotifyAdvanced=new StackPanel{Margin=new Thickness(0,8,0,4)};
  spotifyAdvanced.Children.Add(new TextBlock{Text="Public Spotify Client ID",Foreground=Brushes.Silver});spotifyAdvanced.Children.Add(idField);
  spotifyAdvanced.Children.Add(new TextBlock{Text="This PC's Spotify device name",Foreground=Brushes.Silver});spotifyAdvanced.Children.Add(deviceField);
  var connectSpotify=new Button{Content="Connect Spotify",Margin=new Thickness(0,4,0,4)};Round(connectSpotify);connectSpotify.Width=180;
  var disconnectSpotify=new Button{Content="Disconnect Spotify",Margin=new Thickness(0,4,0,4),IsEnabled=spotifyConnect.Configured};Round(disconnectSpotify);disconnectSpotify.Width=180;
  var spotifyRouteLabel=new TextBlock{Text="Detecting Spotify…",Foreground=settingsAccent,FontSize=15,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,4)};
  spotifySection.Children.Insert(1,spotifyRouteLabel);
  spotifySection.Children.Add(spotifyStatus);
  var spotifyActions=new WrapPanel{Margin=new Thickness(0,2,0,3)};
  connectSpotify.Margin=new Thickness(0,0,8,6);disconnectSpotify.Margin=new Thickness(0,0,0,6);
  spotifyActions.Children.Add(connectSpotify);spotifyActions.Children.Add(disconnectSpotify);spotifySection.Children.Add(spotifyActions);
  var bridgeUpdate=new Button{Content="Update existing Spotify bridge",Width=240,Margin=new Thickness(0,4,0,4),HorizontalAlignment=HorizontalAlignment.Left};Round(bridgeUpdate);spotifySection.Children.Add(bridgeUpdate);
  var bridgeFeedback=new TextBlock{Foreground=Brushes.Silver,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,6)};spotifySection.Children.Add(bridgeFeedback);
  bridgeUpdate.Visibility=bridge.HasInstalledExtension?Visibility.Visible:Visibility.Collapsed;
  bridgeUpdate.Click+=async (_,_)=>{
   if(MessageBox.Show("Update Eclipse's existing optional Spicetify extension and apply it? Spotify may restart.","Update Spotify bridge",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
   bridgeUpdate.IsEnabled=false;bridgeFeedback.Text="Updating bridge…";
   try{bridgeFeedback.Text=await bridge.UpdateExtensionAsync();}finally{bridgeUpdate.IsEnabled=true;}
  };
  spotifySection.Children.Add(new Expander{Header="Advanced connection settings",Foreground=Brushes.Silver,Content=spotifyAdvanced,Margin=new Thickness(0,5,0,5)});
  var mixerOption=new CheckBox{Content="Use local Spotify app volume when direct control is unavailable (Free & Premium)",Foreground=Brushes.White,IsChecked=allowWindowsSpotify,Margin=new Thickness(0,8,0,4)};
  mixerOption.Click+=(_,_)=>{allowWindowsSpotify=mixerOption.IsChecked==true;prefs["spotifyWindowsFallback"]=allowWindowsSpotify;queuedVolume=null;SavePrefs();UpdateVolumeUI();};
  spotifySection.Children.Add(mixerOption);
  compatibility.Children.Add(SettingsCard(spotifySection));
  compatibility.Children.Add(SettingsHeading("System readiness"));
  readinessPanel.Children.Add(new TextBlock{Text="Core features do not require administrator access. To read CPU temperature when permission is needed, select Allow access in Gaming.",Foreground=Brushes.Silver,FontSize=12,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,0)});
  compatibility.Children.Add(SettingsCard(readinessPanel));
  bool spotifySetupBusy=false;
  async System.Threading.Tasks.Task ConnectSpotifyQuickOrSettings(bool quick){
   if(spotifySetupBusy)return;spotifySetupBusy=true;queuedVolume=null;directRequest=null;connectQuick.IsEnabled=connectSpotify.IsEnabled=disconnectSpotify.IsEnabled=false;spotifyStatus.Text="Opening Spotify permission request…";connectQuick.Content="Connecting…";
   try{await spotifyConnect.ConnectAsync(quick?SpotifyConnectVolume.DefaultClientId:idField.Text,quick?Environment.MachineName:deviceField.Text);if(spotifyConnect.Configured)await spotifyConnect.PollAsync();}
   finally{spotifySetupBusy=false;connectQuick.Content=spotifyConnect.Configured?"Connected":"Connect Spotify";connectQuick.IsEnabled=connectSpotify.IsEnabled=true;disconnectSpotify.IsEnabled=spotifyConnect.Configured;spotifyStatus.Text=spotifyConnect.Status;UpdateVolumeUI();}
  }
  connectSpotify.Click+=async (_,_)=>await ConnectSpotifyQuickOrSettings(false);
  connectQuick.Click+=async (_,_)=>await ConnectSpotifyQuickOrSettings(true);
  disconnectSpotify.Click+=async (_,_)=>{
   if(spotifySetupBusy)return;spotifySetupBusy=true;connectSpotify.IsEnabled=disconnectSpotify.IsEnabled=false;queuedVolume=null;directRequest=null;
   try{await spotifyConnect.DisconnectAsync();}finally{spotifySetupBusy=false;connectSpotify.IsEnabled=true;disconnectSpotify.IsEnabled=spotifyConnect.Configured;spotifyStatus.Text=spotifyConnect.Status;UpdateVolumeUI();}
  };
  bool previousBridgeConnection=false,previousMusicVisibility=false,spotifyTimerBusy=false;
  var spotifyConnectTimer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(500)};
  spotifyConnectTimer.Tick+=async (_,_)=>{
   if(spotifyTimerBusy)return;
   if(spotifySetupBusy){spotifyStatus.Text=spotifyConnect.Status;return;}
   spotifyTimerBusy=true;
   try{
    bridge.EnsureListening();
    bool relevant=(window.IsVisible&&volumeRow.IsVisible)||compatibility.IsVisible;
    bool directConnected=spotifyConnect.Configured,bridgeConnected=bridge.Read(out double ignoredBridge);
    if((previousBridgeConnection&&!bridgeConnected)||(relevant&&!previousMusicVisibility))spotifyConnect.Wake();
    previousBridgeConnection=bridgeConnected;previousMusicVisibility=relevant;
    if(relevant&&DateTime.UtcNow>=nextSpotifyDetect){
     nextSpotifyDetect=DateTime.UtcNow.AddSeconds(8);
     spotifyDesktopDetected=await System.Threading.Tasks.Task.Run(SpotifyAudioEngine.DesktopRunning);
    }
    connectQuick.Visibility=(!directConnected||spotifyConnect.NeedsAuthorization)&&!bridgeConnected&&!(allowWindowsSpotify&&audioSnapshot.Count>0)&&(spotifyDesktopDetected||audioSnapshot.Count>0)&&SpotifyConnectVolume.ValidClientId(SpotifyConnectVolume.DefaultClientId)?Visibility.Visible:Visibility.Collapsed;
    connectQuick.Content=spotifyConnect.NeedsAuthorization?"Reconnect":"Connect Spotify";
    // Prefer the local bridge (no network quota or Spotify restart). The saved
    // official account remains ready as an independent direct fallback.
    if(directConnected&&!bridgeConnected&&relevant&&!directBusy&&directRequest==null)await spotifyConnect.PollAsync();
    if(compatibility.IsVisible){
     bridgeUpdate.Visibility=bridge.HasInstalledExtension?Visibility.Visible:Visibility.Collapsed;
     spotifyRouteLabel.Text=bridgeConnected?"Spicetify bridge · connected":directConnected&&spotifyConnect.Current!=null?"Spotify Connect · connected":allowWindowsSpotify&&audioSnapshot.Count>0?"Local Spotify volume · Free & Premium":directConnected?"Spotify Connect · "+(spotifyConnect.NeedsAuthorization?"reconnect required":"waiting for device"):"No local Spotify session";
     spotifyStatus.Text=spotifyConnect.Status+" · "+bridge.Status+(spotifyDesktopDetected?" · Spotify desktop detected.":"");
    }
    if(volumeRow.IsVisible)UpdateVolumeUI();
   }catch{}finally{spotifyTimerBusy=false;}
  };
  spotifyConnectTimer.Start();window.Closed+=(_,_)=>spotifyConnectTimer.Stop();

  Option("adaptive","Album artwork colors",appearance);
  Option("glass","Glass-inspired background",appearance);
  Option("islandRichGlass","Enhanced glass highlights",appearance);
  Option("islandMotion","Smooth island animations",appearance);
  Option("visualizer","Music visualizer",appearance);if(!prefs.ContainsKey("skiaExperimental"))prefs["skiaExperimental"]=false;Option("skiaExperimental","Experimental Skia graphics",appearance);
  Option("autoCheck","Automatically check for updates");
  Option("autoDownload","Automatically download updates");
  Option("autoInstall","Automatically install updates");
  if(!prefs.ContainsKey("instantInstall"))prefs["instantInstall"]=true;
  Option("instantInstall","Install as soon as verified (off: wait 5 min idle)");
  Option("pauseGaming","Defer checks and automatic installs while gaming");
  bool gameRunning=false,gameScanBusy=false,betaGameDetectionKnown=false;int missingGameScans=0;GameTarget? detectedGame=null;Action? gameCaptureChanged=null;
  string GamePreference(GameTarget target)=>target.PreferenceKey;
  bool GamingReduced()=>GameProfilesEngine.ShouldReduce(gameRunning,Enabled("gamingReduction"),detectedGame,Enabled);
  var gamePreference=new CheckBox{Content="Reduce Eclipse activity for this game",Foreground=Brushes.White,IsEnabled=false};
  var gamePreferenceStatus=new TextBlock{Text="Launch a game to customize its profile.",Foreground=Brushes.Silver,TextWrapping=TextWrapping.Wrap};
  void RefreshGamePreference(){gamePreference.IsEnabled=detectedGame!=null;gamePreference.IsChecked=detectedGame==null||Enabled(GamePreference(detectedGame));gamePreferenceStatus.Text=detectedGame is GameTarget g?GameDisplayName(g)+(g.Launcher!=null?" · "+g.Launcher:"")+" · saved per executable name":"Launch a game to customize its profile.";}
  gamePreference.Click+=(_,_)=>{if(detectedGame is not GameTarget g)return;var key=GamePreference(g);bool had=prefs.TryGetValue(key,out bool previous);prefs[key]=gamePreference.IsChecked==true;if(!SavePrefs()){if(had)prefs[key]=previous;else prefs.Remove(key);RefreshGamePreference();}refreshBudget?.Invoke();};
  string GameDisplayName(GameTarget target)=>target.Name.Equals("RocketLeague",StringComparison.OrdinalIgnoreCase)?"Rocket League":!string.IsNullOrWhiteSpace(target.Title)?target.Title:target.Name;
  var gameStatus=new TextBlock{Foreground=Brushes.Silver,Text="Game detection starting…",Margin=new Thickness(0,6,0,6)};
  var gameTimer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(5)};
  async System.Threading.Tasks.Task ScanGame(){if(gameScanBusy||!moduleRecovery.Begin(RecoveryModule.Games,autoModuleRecovery))return;gameScanBusy=true;try{var candidate=await System.Threading.Tasks.Task.Run(DetectGame);detectedGame=GameProfilesEngine.Debounce(detectedGame,candidate,ref missingGameScans);gameRunning=detectedGame!=null;betaGameDetectionKnown=true;gameStatus.Text=detectedGame is GameTarget game?"Game detected: "+GameDisplayName(game)+(game.Launcher!=null?" · "+game.Launcher:""):"No supported game detected";moduleRecovery.Success(RecoveryModule.Games,detectedGame!=null?"Game detection active":"Waiting for a game");refreshBudget?.Invoke();}catch(Exception ex){moduleRecovery.Failure(RecoveryModule.Games,ex);detectedGame=null;gameRunning=true;betaGameDetectionKnown=false;betaDiagnostics.BreakInterval();gameStatus.Text="Game detection unavailable";refreshBudget?.Invoke();}finally{gameScanBusy=false;moduleRecovery.End(RecoveryModule.Games);RefreshGamePreference();gameCaptureChanged?.Invoke();}}
  gameTimer.Tick+=async (_,_)=>await ScanGame();
  window.Loaded+=async (_,_)=>await ScanGame();
  gameTimer.Start();window.Closed+=(_,_)=>gameTimer.Stop();
  var setupTimer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(7)};
  bool preflightDone=false,setupBusy=false;
  setupTimer.Tick+=async (_,_)=>{
   if(setupBusy)return;if(!Enabled("autoCompatibility")||manualSafeMode){setupTimer.Stop();return;}
   setupBusy=true;try{
    if(!preflightDone){preflightDone=true;await CheckAccess();}
    if(!Enabled("resourceMonitor")||inventoryScanned){setupTimer.Stop();return;}
    if(gameRunning){setupTimer.Interval=TimeSpan.FromSeconds(30);return;}
    await ScanInventory();setupTimer.Stop();
   }finally{setupBusy=false;}
  };
  window.Loaded+=(_,_)=>{if(Enabled("autoCompatibility")&&!manualSafeMode)setupTimer.Start();else readinessSummary.Text="Automatic setup checks disabled.";};
  window.Closed+=(_,_)=>setupTimer.Stop();

  var downloadButton=new Button{Content="Download update",Visibility=Visibility.Collapsed};Round(downloadButton);downloadButton.Width=190;settingsPage.Children.Add(downloadButton);
  string? readyPath=null;string? readyHash=null;string? readyTarget=null;Version? readyVersion=null;Func<System.Threading.Tasks.Task<bool>>? stopSensorForUpdate=null;
  bool installing=false;
  installButton.Click+=async (_,_)=>{if(installing)return;installing=true;try{if(readyPath==null||readyHash==null||readyTarget==null||readyVersion==null)return;if(stopSensorForUpdate!=null&&!await stopSensorForUpdate()){updateStatus.Text="Waiting for sensor helpers to stop. Try again.";return;}using(var f=System.IO.File.OpenRead(readyPath)){if(!string.Equals(Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(f)),readyHash,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Downloaded file changed");}var runningVersion=System.Reflection.Assembly.GetExecutingAssembly().GetName().Version!;var selected=PermanentUpdateTarget.Select(Environment.ProcessPath!,runningVersion,installFolder);if(!string.Equals(selected.Path,readyTarget,StringComparison.OrdinalIgnoreCase)||!PermanentUpdateTarget.Eligible(readyVersion,runningVersion,selected.Version)){updateStatus.Text="Installation location or version changed. Check again.";readyPath=null;readyHash=null;readyTarget=null;readyVersion=null;installButton.Visibility=Visibility.Collapsed;return;}var target=readyTarget;var start=new System.Diagnostics.ProcessStartInfo(readyPath){UseShellExecute=false};start.ArgumentList.Add("--apply-update");start.ArgumentList.Add(target);start.ArgumentList.Add(Environment.ProcessId.ToString());System.Diagnostics.Process.Start(start);app.Shutdown();}catch(Exception){updateStatus.Text="Installation could not start.";}finally{installing=false;}};
  bool checkingUpdate=false;
  async System.Threading.Tasks.Task CheckUpdate(bool manualDownload=false){
   if(checkingUpdate||installing||readyPath!=null)return;checkingUpdate=true;updateButton.IsEnabled=false;updateStatus.Text="Checking signed beta releases…";
   try{
    bool activeGame=Enabled("pauseGaming")&&(gameRunning||await System.Threading.Tasks.Task.Run(GameRunning));
    if(!UpdatePolicy.MayCheck(Enabled("pauseGaming"),activeGame)){updateStatus.Text="Update checks deferred while gaming.";return;}
    using var keyStream=System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("Eclipse.UpdatePublicKey.xml")??throw new InvalidOperationException("Publisher key unavailable");
    using var reader=new System.IO.StreamReader(keyStream);using var rsa=System.Security.Cryptography.RSA.Create();rsa.FromXmlString(await reader.ReadToEndAsync());
    using var http=new System.Net.Http.HttpClient{Timeout=TimeSpan.FromSeconds(20)};http.DefaultRequestHeaders.UserAgent.ParseAdd("EclipseIsland-Updater/8");
    using var releases=System.Text.Json.JsonDocument.Parse(await http.GetStringAsync("https://api.github.com/repos/xloloz/EclipseIsland/releases?per_page=100"));
    var current=System.Reflection.Assembly.GetExecutingAssembly().GetName().Version??new Version(6,1,8,0);
    var selectedTarget=PermanentUpdateTarget.Select(Environment.ProcessPath??throw new InvalidOperationException(),current,installFolder);
    Version? newest=null;string? downloadUrl=null,expectedHash=null;long expectedSize=0;
    foreach(var release in releases.RootElement.EnumerateArray()){
     if(release.GetProperty("draft").GetBoolean()||!release.GetProperty("prerelease").GetBoolean())continue;
     string tag=release.GetProperty("tag_name").GetString()??"";
     if(!tag.StartsWith("standalone-beta-",StringComparison.Ordinal)||!Version.TryParse(tag.Substring("standalone-beta-".Length),out var version)||!PermanentUpdateTarget.Eligible(version,current,selectedTarget.Version)||(newest!=null&&version<=newest))continue;
     string url="https://github.com/xloloz/EclipseIsland/releases/download/"+tag+"/";
     var bytes=await http.GetByteArrayAsync(url+"manifest.json");var sig=Convert.FromBase64String(await http.GetStringAsync(url+"manifest.sig"));
     if(!rsa.VerifyData(bytes,sig,System.Security.Cryptography.HashAlgorithmName.SHA256,System.Security.Cryptography.RSASignaturePadding.Pkcs1))throw new InvalidOperationException("Invalid release signature");
     using var manifest=System.Text.Json.JsonDocument.Parse(bytes);var m=manifest.RootElement;
     if(m.GetProperty("channel").GetString()!="standalone-beta"||m.GetProperty("version").GetString()!=version.ToString()||m.GetProperty("filename").GetString()!="EclipseIsland.exe"||m.GetProperty("size").GetInt64()<=0||!System.Text.RegularExpressions.Regex.IsMatch(m.GetProperty("sha256").GetString()??"","^[a-fA-F0-9]{64}$"))throw new InvalidOperationException("Invalid release manifest");
     newest=version;downloadUrl=url+"EclipseIsland.exe";expectedHash=m.GetProperty("sha256").GetString();expectedSize=m.GetProperty("size").GetInt64();
    }
    if(newest==null){updateStatus.Text=selectedTarget.Permanent?"Permanent installation is up to date.":"No newer beta found.";return;}
    if(!manualDownload&&!Enabled("autoDownload")){updateStatus.Text="Signed update "+newest+" available";downloadButton.Visibility=Visibility.Visible;return;}
    downloadButton.Visibility=Visibility.Collapsed;
    if(expectedSize>500_000_000||downloadUrl==null||expectedHash==null)throw new InvalidOperationException("Invalid download");
    var target=selectedTarget.Path;
    var pending=target+".pending.exe";var partial=pending+".part";
    installButton.Visibility=Visibility.Collapsed;readyPath=null;readyHash=null;readyTarget=null;readyVersion=null;
    updateProgress.Visibility=Visibility.Visible;updateProgress.Value=0;
    updateStatus.Text="Downloading signed update "+newest;

    using(var response=await http.GetAsync(downloadUrl,System.Net.Http.HttpCompletionOption.ResponseHeadersRead)){
     response.EnsureSuccessStatusCode();
     using var input=await response.Content.ReadAsStreamAsync();using var output=new System.IO.FileStream(partial,System.IO.FileMode.Create,System.IO.FileAccess.Write,System.IO.FileShare.None,65536,true);
     using var cancel=new System.Threading.CancellationTokenSource(TimeSpan.FromMinutes(10));
     byte[] buffer=new byte[65536];long total=0;int n;
     while((n=await input.ReadAsync(buffer.AsMemory(),cancel.Token))>0){total+=n;if(total>expectedSize)throw new InvalidOperationException("Unexpected download size");await output.WriteAsync(buffer.AsMemory(0,n),cancel.Token);updateProgress.Value=100.0*total/expectedSize;}
     if(total!=expectedSize)throw new InvalidOperationException("Incomplete download");
    }
    using(var f=System.IO.File.OpenRead(partial)){if(!string.Equals(Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(f)),expectedHash,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Hash mismatch");}
    System.IO.File.Move(partial,pending,true);readyPath=pending;readyHash=expectedHash;readyTarget=target;readyVersion=newest;
    updateStatus.Text="Verified update "+newest+" ready for "+(selectedTarget.Permanent?"permanent":"running")+" installation";installButton.Visibility=Visibility.Visible;
   }catch(Exception){updateStatus.Text="Update check unavailable or verification failed.";}finally{checkingUpdate=false;updateButton.IsEnabled=true;}
  }
  updateButton.Click+=async (_,_)=>await CheckUpdate();downloadButton.Click+=async (_,_)=>await CheckUpdate(true);
  var updateTimer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMinutes(5)};updateTimer.Tick+=async (_,_)=>{if(Enabled("autoCheck"))await CheckUpdate();};updateTimer.Start();
  window.Closed+=(_,_)=>updateTimer.Stop();
  var autoInstallTimer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(3)};
  bool autoInstallChecking=false;
  autoInstallTimer.Tick+=async (_,_)=>{
   if(autoInstallChecking||readyPath==null||checkingUpdate||installing||!Enabled("autoInstall"))return;
   autoInstallChecking=true;
   try{
    bool defer=Enabled("pauseGaming");
    // Don't enumerate processes again for update checks if gaming is explicitly allowed.
    bool activeGame=defer&&(gameRunning||await System.Threading.Tasks.Task.Run(GameRunning));
    if(Enabled("pauseGaming")&&!defer)activeGame=gameRunning||await System.Threading.Tasks.Task.Run(GameRunning);
    bool immediate=Enabled("instantInstall"),idle=immediate||Idle();
    if(!UpdatePolicy.MayInstall(Enabled("autoInstall"),immediate,idle,Enabled("pauseGaming"),activeGame)){
     updateStatus.Text=Enabled("pauseGaming")&&activeGame?"Verified update ready · waiting for game to close.":!idle?"Verified update ready · waiting for 5 minutes of inactivity.":"Verified update ready · automatic installation off.";
     return;
    }
    if(readyPath!=null&&!checkingUpdate&&!installing)installButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   }catch{updateStatus.Text="Verified update ready · automatic installation will retry.";}
   finally{autoInstallChecking=false;}
  };
  if(!Array.Exists(args,a=>a=="--smoke-test"))autoInstallTimer.Start();
  window.Closed+=(_,_)=>autoInstallTimer.Stop();
  if(!Array.Exists(args,a=>a=="--smoke-test")){var initialCheck=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(3)};initialCheck.Tick+=async (_,_)=>{initialCheck.Stop();if(Enabled("autoCheck"))await CheckUpdate();};initialCheck.Start();window.Closed+=(_,_)=>initialCheck.Stop();}
  var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};actions.Children.Add(hide);actions.Children.Add(exit);settingsPage.Children.Add(actions);hide.Width=110;exit.Width=110;
  var updateSection=new ControlCenterPage();while(settingsPage.Children.Count>1){var child=settingsPage.Children[1];settingsPage.Children.RemoveAt(1);updateSection.Children.Add(child);}updateSection.Children.Remove(actions);updateSection.Children.Insert(0,options);
  var intelligence=new ControlCenterPage{Visibility=Visibility.Collapsed};
  intelligence.Children.Add(new TextBlock{Text="Eclipse Intelligence · offline diagnostics",Foreground=Brushes.White,FontSize=16,Margin=new Thickness(0,6,0,6)});
  var advice=new TextBlock{Foreground=Brushes.Silver,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,6,0,6),Text="Analyze this PC for local recommendations. No information is uploaded."};intelligence.Children.Add(advice);
  var analyze=new Button{Content="Analyze my PC",Width=180,Margin=new Thickness(0,4,0,4)};Round(analyze);intelligence.Children.Add(analyze);
  analyze.Click+=async (_,_)=>{analyze.IsEnabled=false;try{var available=await System.Threading.Tasks.Task.Run(()=>new Microsoft.VisualBasic.Devices.ComputerInfo().AvailablePhysicalMemory);var tips=new System.Collections.Generic.List<string>();if(available<1536UL*1024*1024)tips.Add("Low available memory: use Lightweight mode and review background applications.");if(gameRunning)tips.Add("Game detected: enable adaptive resource management to reduce Eclipse activity.");if((RenderCapability.Tier>>16)<2)tips.Add("Limited graphics acceleration: disable gradient and visualizer effects.");if(!scanned)tips.Add("Run the hardware scanner for a more informed profile.");if(tips.Count==0)tips.Add("No issue detected by these basic checks. This does not rule out game or hardware problems.");advice.Text="Available RAM: "+(available/1073741824.0).ToString("0.0")+" GB\n"+string.Join("\n\n",tips);}catch{advice.Text="Local analysis unavailable.";}finally{analyze.IsEnabled=true;}};
  intelligence.Children.Add(new TextBlock{Text="Official online help · opens your browser",Foreground=Brushes.White,Margin=new Thickness(0,10,0,4)});
  foreach(var link in new[]{("Windows performance","https://support.microsoft.com/windows"),("NVIDIA drivers","https://www.nvidia.com/Download/index.aspx"),("AMD drivers","https://www.amd.com/en/support"),("Intel support","https://www.intel.com/content/www/us/en/support.html")}){var help=new Button{Content=link.Item1,Width=200,Margin=new Thickness(0,3,0,3)};Round(help);help.Click+=(_,_)=>{try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(link.Item2){UseShellExecute=true});}catch{advice.Text="Could not open browser.";}};intelligence.Children.Add(help);}
  intelligence.Children.Add(new TextBlock{Text="Online AI provider integration is not enabled in this build.",Foreground=Brushes.Silver,TextWrapping=TextWrapping.Wrap});
  var modules=new ControlCenterPage();var automation=new ControlCenterPage();var recovery=new ControlCenterPage{AllowColumns=false};
  modules.Children.Add(new TextBlock{Text="Optional visual and monitoring features",Foreground=Brushes.Silver,TextWrapping=TextWrapping.Wrap});
  Option("visualizer","Music visualizer",modules);Option("resourceMonitor","Resource monitoring",modules);Option("nativeFps","Automatic DirectX FPS capture",modules);
  automation.Children.Add(new TextBlock{Text="Automatic behavior on this PC",Foreground=Brushes.Silver,TextWrapping=TextWrapping.Wrap});
  Option("gamingReduction","Reduce activity while gaming",automation);Option("batterySaver","Reduce activity on battery",automation);Option("smartStability","Automatic stutter protection",automation);
  var stabilityStatus=new TextBlock{Text="Stability: normal",Foreground=Brushes.Silver,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,6,0,6)};automation.Children.Add(stabilityStatus);
  var recoveryStatus=new TextBlock{Foreground=Brushes.Silver,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,6,0,6)};recovery.Children.Add(recoveryStatus);
  var exportSettings=new Button{Content="Back up preferences",Width=170,Margin=new Thickness(0,4,0,4)};Round(exportSettings);recovery.Children.Add(exportSettings);
  exportSettings.Click+=(_,_)=>{recoveryStatus.Text=settingsStore.Export(prefs)?"Preferences backed up locally.":"Could not back up preferences.";};
  var openSettings=new Button{Content="Open settings folder",Width=170,Margin=new Thickness(0,4,0,4)};Round(openSettings);recovery.Children.Add(openSettings);
  openSettings.Click+=(_,_)=>{try{var folder=System.IO.Path.GetDirectoryName(prefPath)!;System.IO.Directory.CreateDirectory(folder);System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folder){UseShellExecute=true});}catch{recoveryStatus.Text="Could not open folder.";}};
  var generalSection=new ControlCenterPage();generalSection.Children.Add(gameStatus);generalSection.Children.Add(readinessSummary);generalSection.Children.Add(actions);
  var installInfo=new TextBlock{Foreground=Brushes.Silver,TextWrapping=TextWrapping.Wrap,Text=permanentInstallStatus};generalSection.Children.Add(installInfo);
  var migrateButton=new Button{Content="Install to permanent folder",Width=240,Margin=new Thickness(0,4,0,4)};Round(migrateButton);generalSection.Children.Add(migrateButton);
  migrateButton.Click+=async (_,_)=>{
   if(permanentLaunchRequested||installing||checkingUpdate||readyPath!=null)return;
   installing=true;migrateButton.IsEnabled=false;
   try{var result=await System.Threading.Tasks.Task.Run(()=>PermanentInstaller.Prepare(Environment.ProcessPath!,installFolder));
    if(result.LaunchPath!=null&&stopSensorForUpdate!=null&&!await stopSensorForUpdate()){installInfo.Text="Close sensor helpers before restarting.";return;}
    if(LaunchPermanent(result)){app.Shutdown();return;}installInfo.Text=permanentInstallStatus;
   }catch{installInfo.Text="Installation failed. Existing files were not replaced.";}finally{installing=false;migrateButton.IsEnabled=true;}
  };
  var autoPermanentOption=new CheckBox{Content="Automatically set up the permanent installation",Foreground=Brushes.White,IsChecked=Enabled("autoPermanentInstall")};
  autoPermanentOption.Click+=(_,_)=>{prefs["autoPermanentInstall"]=autoPermanentOption.IsChecked==true;SavePrefs();};
  var cleanButton=new Button{Content="Review old downloaded copies",Width=240,Margin=new Thickness(0,4,0,4)};Round(cleanButton);generalSection.Children.Add(cleanButton);
  cleanButton.Click+=(_,_)=>{try{
   var running=Environment.ProcessPath??"";
   if(!string.Equals(running,System.IO.Path.Combine(installFolder,"EclipseIsland.exe"),StringComparison.OrdinalIgnoreCase)){installInfo.Text="Launch the permanent installation before cleaning old copies.";return;}
   var downloads=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads");
   var candidates=new System.Collections.Generic.List<string>();
   foreach(var dir in System.IO.Directory.EnumerateDirectories(downloads)){
    if(!System.Text.RegularExpressions.Regex.IsMatch(System.IO.Path.GetFileName(dir),@"\AEclipseIsland-6\.1\.0-alpha-win-x64(?: \([0-9]+\))?\z",System.Text.RegularExpressions.RegexOptions.IgnoreCase))continue;
    if((System.IO.File.GetAttributes(dir)&System.IO.FileAttributes.ReparsePoint)!=0||!System.IO.File.Exists(System.IO.Path.Combine(dir,"EclipseIsland.exe")))continue;
    candidates.Add(dir);
   }
   if(candidates.Count==0){installInfo.Text="No matching old beta folders found.";return;}
   // Open Explorer for review rather than recursively deleting user-owned folders.
   installInfo.Text=candidates.Count+" old beta folders found. Review and recycle only the copies you no longer need.";
   System.Windows.MessageBox.Show(string.Join("\n",candidates)+"\n\nReview these folders in Downloads. No files have been deleted.","Review old Eclipse installations");
   System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(downloads){UseShellExecute=true});
  }catch{installInfo.Text="Could not scan Downloads."; }};
  const string startupName="EclipseIslandStandalone";
  const string startupKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
  string StartupCommand()=>"\""+Environment.ProcessPath+"\" --startup";
  bool StartupEnabled(){try{using var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(startupKey);return string.Equals(key?.GetValue(startupName) as string,StartupCommand(),StringComparison.OrdinalIgnoreCase);}catch{return false;}}
  var startupStatus=new TextBlock{Foreground=Brushes.Silver,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,4)};
  var startupToggle=new CheckBox{Content="Start Eclipse with Windows",Foreground=Brushes.White,IsChecked=StartupEnabled(),Margin=new Thickness(0,8,0,4)};
  generalSection.Children.Add(startupToggle);generalSection.Children.Add(startupStatus);
  bool changingStartup=false;
  void ChangeStartup(bool enable){if(changingStartup)return;changingStartup=true;try{using var key=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(startupKey);if(key==null)throw new InvalidOperationException();if(enable){if(string.IsNullOrWhiteSpace(Environment.ProcessPath))throw new InvalidOperationException();key.SetValue(startupName,StartupCommand(),Microsoft.Win32.RegistryValueKind.String);}else key.DeleteValue(startupName,false);startupStatus.Text=enable?$"Starts after a {startupDelay}-second launch delay.":"Automatic startup disabled.";}catch{startupStatus.Text="Could not change Windows startup registration.";}finally{startupToggle.IsChecked=StartupEnabled();changingStartup=false;}}
  startupToggle.Checked+=(_,_)=>ChangeStartup(true);startupToggle.Unchecked+=(_,_)=>ChangeStartup(false);
  startupStatus.Text=StartupEnabled()?$"Starts after a {startupDelay}-second launch delay.":"Automatic startup disabled.";

  generalSection.Children.Add(new TextBlock{Text="Startup delay (seconds)",Foreground=Brushes.Silver,Margin=new Thickness(0,8,0,4)});
  var delayPicker=new ComboBox{ItemsSource=new[]{0,5,10,15,30,60},SelectedItem=startupDelay,Width=100,HorizontalAlignment=HorizontalAlignment.Left};
  generalSection.Children.Add(delayPicker);delayPicker.SelectionChanged+=(_,_)=>{if(delayPicker.SelectedItem is int seconds){try{using var k=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\EclipseIsland");k.SetValue("StartupDelay",seconds,Microsoft.Win32.RegistryValueKind.DWord);startupDelay=seconds;if(StartupEnabled())startupStatus.Text=$"Starts after a {seconds}-second launch delay.";}catch{startupStatus.Text="Could not save startup delay.";}}};
  var crashToggle=new CheckBox{Content="Recover from unexpected UI errors",Foreground=Brushes.White,Margin=new Thickness(0,8,0,4),IsChecked=prefs.TryGetValue("crashRecovery",out bool recover)&&recover};
  generalSection.Children.Add(crashToggle);crashToggle.Checked+=(_,_)=>{prefs["crashRecovery"]=true;SavePrefs();};crashToggle.Unchecked+=(_,_)=>{prefs["crashRecovery"]=false;SavePrefs();};

  var safeToggle=new CheckBox{Content="Safe mode (disable visual effects)",Foreground=Brushes.White,IsChecked=manualSafeMode,Margin=new Thickness(0,8,0,4)};recovery.Children.Add(safeToggle);safeToggle.Checked+=(_,_)=>manualSafeMode=true;safeToggle.Unchecked+=(_,_)=>manualSafeMode=false;
  var crashPath=System.IO.Path.Combine(System.IO.Path.GetDirectoryName(prefPath)!,"crash-history.txt");
  void RecordCrash(Exception error){try{System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(crashPath)!);if(System.IO.File.Exists(crashPath)&&new System.IO.FileInfo(crashPath).Length>65536)System.IO.File.Delete(crashPath);System.IO.File.AppendAllText(crashPath,DateTime.UtcNow.ToString("O")+" "+error.GetType().Name+" | Eclipse "+System.Reflection.Assembly.GetExecutingAssembly().GetName().Version+Environment.NewLine);}catch{}}
  var crashHistory=new Button{Content="View local crash history",Width=180,Margin=new Thickness(0,4,0,4)};Round(crashHistory);recovery.Children.Add(crashHistory);crashHistory.Click+=(_,_)=>{try{if(!System.IO.File.Exists(crashPath)){recoveryStatus.Text="No UI crashes recorded.";return;}System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("notepad.exe"){UseShellExecute=false,ArgumentList={crashPath}});}catch{recoveryStatus.Text="Could not open crash history.";}};
  if(!prefs.ContainsKey("remoteDiagnostics"))prefs["remoteDiagnostics"]=false;
  var endpointPath=System.IO.Path.Combine(System.IO.Path.GetDirectoryName(prefPath)!,"diagnostics-endpoint.txt");
  // Provision only the public receiver address; never ship a shared service secret.
  if(!Array.Exists(args,a=>a=="--smoke-test"))try{if(!System.IO.File.Exists(endpointPath)){System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(endpointPath)!);System.IO.File.WriteAllText(endpointPath,LicensedReportTransport.DefaultReceiver);}}catch{}
  var endpointInput=new TextBox{Margin=new Thickness(0,4,0,4),Text=System.IO.File.Exists(endpointPath)?System.IO.File.ReadAllText(endpointPath).Trim():""};recovery.Children.Add(new TextBlock{Text="Reporting receiver (automatically configured for new installs)",Foreground=Brushes.Silver,TextWrapping=TextWrapping.Wrap});recovery.Children.Add(endpointInput);
  var saveEndpoint=new Button{Content="Save reporting endpoint",Width=220};Round(saveEndpoint);recovery.Children.Add(saveEndpoint);
  var credentialPath=endpointPath+".credentials";
  var reportLicensePath=System.IO.Path.Combine(System.IO.Path.GetDirectoryName(prefPath)!,"license-v1.dat");
  bool DefaultReportingReceiver(){try{return LicensedReportTransport.IsDefaultReceiver(System.IO.File.ReadAllText(endpointPath).Trim());}catch{return false;}}
  bool LicensedReporting()=>DefaultReportingReceiver()&&System.IO.File.Exists(reportLicensePath);
  bool ReportConfigured()=>System.IO.File.Exists(endpointPath)&&(LicensedReporting()||System.IO.File.Exists(credentialPath));
  System.Threading.Tasks.Task<System.Net.Http.HttpResponseMessage> LicenseRelay(string report,System.Threading.CancellationToken ct)
   =>LicensedReportTransport.Send(reportLicensePath,report,ct);

  var betaSender=new BetaReportSender(endpointPath+".performance-receipt");
  if(!prefs.ContainsKey("remoteBetaDiagnostics"))prefs["remoteBetaDiagnostics"]=false;
  bool BetaConsent()=>prefs.TryGetValue("remoteBetaDiagnostics",out bool value)&&value;
  var betaConsent=new CheckBox{Content="Send performance summaries automatically",Foreground=Brushes.White,IsChecked=BetaConsent(),Margin=new Thickness(0,6,0,4)};
  bool HealthConsent()=>BetaConsent()&&DefaultReportingReceiver()&&prefs.TryGetValue("remoteHealthSummary",out bool value)&&value;
  var healthConsentToggle=new CheckBox{Content="Include anonymous module health counts",Foreground=Brushes.White,Margin=new Thickness(0,2,0,4),IsChecked=HealthConsent(),ToolTip="Included with the next eligible Eclipse performance report. No module names, raw error history or timestamps are uploaded."};
  void RefreshHealthConsent(){healthConsentToggle.IsEnabled=BetaConsent()&&DefaultReportingReceiver();healthConsentToggle.IsChecked=HealthConsent();}
  healthConsentToggle.Click+=(_,_)=>{
   bool before=HealthConsent();prefs["remoteHealthSummary"]=healthConsentToggle.IsChecked==true;betaSender.CancelPending();
   if(!SavePrefs())prefs["remoteHealthSummary"]=before;
   RefreshHealthConsent();
  };
  var betaDelivery=new TextBlock{Foreground=Brushes.Silver,TextWrapping=TextWrapping.Wrap,FontSize=12};
  void ShowBetaDelivery(){betaDelivery.Text=!BetaConsent()?"Performance reporting off":
    !ReportConfigured()?"Waiting for license or custom receiver credentials":betaSender.Status;}
  void DisableBetaReporting(){betaSender.CancelPending();prefs["remoteBetaDiagnostics"]=false;prefs["remoteHealthSummary"]=false;betaConsent.IsChecked=false;RefreshHealthConsent();ShowBetaDelivery();}
  betaConsent.Click+=(_,_)=>{
   bool previous=BetaConsent(),next=betaConsent.IsChecked==true,previousHealth=prefs.TryGetValue("remoteHealthSummary",out bool shared)&&shared;
   prefs["remoteBetaDiagnostics"]=next;
   if(!next){prefs["remoteHealthSummary"]=false;betaSender.CancelPending();}
   if(!SavePrefs()){prefs["remoteBetaDiagnostics"]=previous;prefs["remoteHealthSummary"]=previousHealth;betaConsent.IsChecked=previous;}
   RefreshHealthConsent();ShowBetaDelivery();
  };
  recovery.Children.Add(betaConsent);recovery.Children.Add(healthConsentToggle);recovery.Children.Add(betaDelivery);RefreshHealthConsent();ShowBetaDelivery();
  var clientIdInput=new TextBox{Margin=new Thickness(0,4,0,4),ToolTip="Private tester service Client ID"};
  var clientSecretInput=new PasswordBox{Margin=new Thickness(0,4,0,4),ToolTip="Private tester service Client Secret"};
  recovery.Children.Add(new TextBlock{Text="Cloudflare service token (individual tester)",Foreground=Brushes.Silver});recovery.Children.Add(clientIdInput);recovery.Children.Add(clientSecretInput);
  string CredentialScope()=>System.IO.File.ReadAllText(endpointPath).Trim();
  byte[] CredentialEntropy()=>System.Text.Encoding.UTF8.GetBytes(CredentialScope());
  void AddReportAuth(System.Net.Http.HttpRequestMessage req){
   var bytes=System.Security.Cryptography.ProtectedData.Unprotect(System.IO.File.ReadAllBytes(credentialPath),CredentialEntropy(),System.Security.Cryptography.DataProtectionScope.CurrentUser);
   try{var pair=System.Text.Json.JsonSerializer.Deserialize<string[]>(bytes)??throw new InvalidOperationException();req.Headers.Add("CF-Access-Client-Id",pair[0]);req.Headers.Add("CF-Access-Client-Secret",pair[1]);}finally{Array.Clear(bytes,0,bytes.Length);}
  }
  var saveCredentials=new Button{Content="Save private service token",Width=230};Round(saveCredentials);recovery.Children.Add(saveCredentials);
  saveCredentials.Click+=(_,_)=>{try{var id=clientIdInput.Text.Trim();var secret=clientSecretInput.Password.Trim();if(!id.EndsWith(".access",StringComparison.Ordinal)||secret.Length<16||!System.IO.File.Exists(endpointPath))throw new InvalidOperationException();var bytes=System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new[]{id,secret});try{System.IO.File.WriteAllBytes(credentialPath,System.Security.Cryptography.ProtectedData.Protect(bytes,CredentialEntropy(),System.Security.Cryptography.DataProtectionScope.CurrentUser));}finally{Array.Clear(bytes,0,bytes.Length);}clientSecretInput.Clear();clientIdInput.Clear();recoveryStatus.Text="Service token saved for this Windows user and receiver.";}catch{recoveryStatus.Text="Save receiver first and enter a valid service token."; }};
  var clearCredentials=new Button{Content="Remove saved service token",Width=230};Round(clearCredentials);recovery.Children.Add(clearCredentials);clearCredentials.Click+=(_,_)=>{try{System.IO.File.Delete(credentialPath);prefs["remoteDiagnostics"]=false;DisableBetaReporting();SavePrefs();recoveryStatus.Text="Service token removed; reporting disabled.";}catch{recoveryStatus.Text="Could not remove token."; }};
  async System.Threading.Tasks.Task<System.Net.Http.HttpResponseMessage> SubmitReport(string body,System.Threading.CancellationToken cancel){
   if(LicensedReporting())return await LicenseRelay(body,cancel);
   var uri=new Uri(CredentialScope());if(!BetaReportSender.ValidEndpoint(uri))throw new InvalidOperationException();
   using var handler=new System.Net.Http.HttpClientHandler{AllowAutoRedirect=false};using var http=new System.Net.Http.HttpClient(handler){Timeout=TimeSpan.FromSeconds(10),MaxResponseContentBufferSize=32768};
   using var req=new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Post,uri);AddReportAuth(req);
   req.Content=new System.Net.Http.StringContent(body,System.Text.Encoding.UTF8,"application/json");
   return await http.SendAsync(req,cancel);
  }
  async System.Threading.Tasks.Task TestReceiver(bool submit){
   try{using var deadline=new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(22));
   var body=submit?System.Text.Json.JsonSerializer.Serialize(new{reportId=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Guid.NewGuid().ToByteArray())),version=System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(),crashes=DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ",System.Globalization.CultureInfo.InvariantCulture)+" SimulatedTestException"}):"{}";
   using var response=await SubmitReport(body,deadline.Token);var status=(int)response.StatusCode;var reply=await response.Content.ReadAsStringAsync(deadline.Token);
   recoveryStatus.Text=submit?(status==201?"Test report accepted; check private GitHub issues.":"Test report HTTP "+status):status==400&&reply=="Invalid report"?"Connection and receiver validation passed.":"Connection test HTTP "+status+(LicensedReporting()?" · check licensing relay deployment/binding.":"");
   }catch{recoveryStatus.Text="Connection test failed; verify license or custom credentials."; }
  }
  var testConnection=new Button{Content="Test reporting connection",Width=230};Round(testConnection);recovery.Children.Add(testConnection);
  var testReport=new Button{Content="Send simulated crash report",Width=230};Round(testReport);recovery.Children.Add(testReport);
  testConnection.Click+=async (_,_)=>{testConnection.IsEnabled=testReport.IsEnabled=false;try{await TestReceiver(false);}finally{testConnection.IsEnabled=testReport.IsEnabled=true;}};
  testReport.Click+=async (_,_)=>{testConnection.IsEnabled=testReport.IsEnabled=false;try{await TestReceiver(true);}finally{testConnection.IsEnabled=testReport.IsEnabled=true;}};
  var remoteConsent=new CheckBox{Content="Send crash timestamps, exception types and Eclipse version to the saved receiver",Foreground=Brushes.White,IsChecked=Enabled("remoteDiagnostics"),Margin=new Thickness(0,6,0,6)};recovery.Children.Add(remoteConsent);clearCredentials.Click+=(_,_)=>{remoteConsent.IsChecked=Enabled("remoteDiagnostics");};remoteConsent.Click+=(_,_)=>{prefs["remoteDiagnostics"]=remoteConsent.IsChecked==true;SavePrefs();};
  saveEndpoint.Click+=(_,_)=>{try{if(!Uri.TryCreate(endpointInput.Text.Trim(),UriKind.Absolute,out var uri)||uri.Scheme!="https"||!string.IsNullOrEmpty(uri.UserInfo)||!string.IsNullOrEmpty(uri.Query)||!string.IsNullOrEmpty(uri.Fragment)){recoveryStatus.Text="Enter a valid HTTPS receiver without credentials or query parameters.";return;}System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(endpointPath)!);if(!System.IO.File.Exists(endpointPath)||System.IO.File.ReadAllText(endpointPath).Trim()!=uri.AbsoluteUri)System.IO.File.Delete(credentialPath);System.IO.File.WriteAllText(endpointPath,uri.AbsoluteUri);prefs["remoteDiagnostics"]=false;DisableBetaReporting();SavePrefs();remoteConsent.IsChecked=false;recoveryStatus.Text="Receiver saved. Enable reporting only if you trust this receiver.";}catch{recoveryStatus.Text="Could not save receiver.";}};
  bool reportBusy=false;DateTime nextCrashReport=DateTime.MinValue;
  // A privately delivered, per-tester invitation is imported only with explicit consent.
  var enrollButton=new Button{Content="Activate beta reporting",Width=230};Round(enrollButton);recovery.Children.Add(enrollButton);
  void ImportInvitation(string file){
   try{
    if(System.IO.File.Exists(credentialPath)) {recoveryStatus.Text="Reporting credentials already saved.";return;}
    if(new System.IO.FileInfo(file).Length>4096)throw new InvalidOperationException();
    var invite=System.Text.Json.JsonSerializer.Deserialize<string[]>(System.IO.File.ReadAllText(file));
    if(invite==null||invite.Length!=2||!invite[0].EndsWith(".access",StringComparison.Ordinal)||invite[1].Length<16||invite[1].Length>512)throw new InvalidOperationException();
    const string trusted="https://eclipse-diagnostics.monzterrocks.workers.dev/report";
    if(CredentialScope()!=trusted)throw new InvalidOperationException();
    if(System.Windows.MessageBox.Show("Enable automatic beta crash reporting? Eclipse sends crash timestamps, exception types and version to the developer's private receiver. You can disable this in Recovery.","Eclipse beta reporting",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
    var bytes=System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(invite);
    try{System.IO.File.WriteAllBytes(credentialPath,System.Security.Cryptography.ProtectedData.Protect(bytes,CredentialEntropy(),System.Security.Cryptography.DataProtectionScope.CurrentUser));}finally{Array.Clear(bytes,0,bytes.Length);}
    prefs["remoteDiagnostics"]=true;SavePrefs();remoteConsent.IsChecked=true;
    recoveryStatus.Text="Beta reporting activated. Delete the private invitation file after activation.";
   }catch{recoveryStatus.Text="Invitation invalid or receiver not configured. Contact developer.";}
  }
  enrollButton.Click+=(_,_)=>{var picker=new Microsoft.Win32.OpenFileDialog{Filter="Eclipse invitation (*.eclipse-invite)|*.eclipse-invite"};if(picker.ShowDialog()==true)ImportInvitation(picker.FileName);};
  if(!Array.Exists(args,a=>a=="--smoke-test")&&!LicensedReporting()&&!System.IO.File.Exists(credentialPath)){
   var invitation=System.IO.Path.Combine(AppContext.BaseDirectory,"beta.eclipse-invite");
   if(System.IO.File.Exists(invitation))window.Loaded+=(_,_)=>ImportInvitation(invitation);
  }
  var reportTimer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMinutes(2)};
  reportTimer.Tick+=async (_,_)=>{if(reportBusy||manualSafeMode||!Enabled("remoteDiagnostics")||!ReportConfigured()||DateTime.UtcNow<nextCrashReport)return;reportBusy=true;try{if(!System.IO.File.Exists(endpointPath)||!System.IO.File.Exists(crashPath))return;var endpoint=System.IO.File.ReadAllText(endpointPath).Trim();if(!Uri.TryCreate(endpoint,UriKind.Absolute,out var uri)||uri.Scheme!="https"||!string.IsNullOrEmpty(uri.UserInfo)||!string.IsNullOrEmpty(uri.Query)||!string.IsNullOrEmpty(uri.Fragment))return;var records=new System.Collections.Generic.List<string>();int chars=0;var raw=System.IO.File.ReadAllLines(crashPath);for(int i=raw.Length-1;i>=0&&records.Count<200;i--){var line=raw[i].Trim();if(!System.Text.RegularExpressions.Regex.IsMatch(line,@"^\d{4}-\d\d-\d\dT[0-9:.]+Z [A-Za-z0-9_`]+(?: \| Eclipse \d+(?:\.\d+){1,3})?$"))continue;if(chars+line.Length+1>12000)break;records.Add(line);chars+=line.Length+1;}if(records.Count==0)return;records.Reverse();var history=string.Join("\n",records);var hash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(endpoint+"\n"+history)));var receipt=endpointPath+".receipt";if(System.IO.File.Exists(receipt)&&System.IO.File.ReadAllText(receipt)==hash)return;nextCrashReport=DateTime.UtcNow.AddMinutes(10);using var deadline=new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(22));var payload=System.Text.Json.JsonSerializer.Serialize(new{reportId=hash,version=System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(),crashes=history});using var response=await SubmitReport(payload,deadline.Token);if(response.IsSuccessStatusCode){System.IO.File.WriteAllText(receipt,hash);recoveryStatus.Text="Diagnostic report accepted · "+DateTime.Now.ToString("g");}else recoveryStatus.Text="Diagnostic receiver HTTP "+(int)response.StatusCode+"; "+((int)response.StatusCode==401||(int)response.StatusCode==403?"verify your license or custom credentials.":"will retry.");}catch{recoveryStatus.Text="Diagnostic submission failed; will retry.";}finally{reportBusy=false;}};
  reportTimer.Tick+=async (_,_)=>{
   await betaSender.Tick(BetaConsent(),ReportConfigured(),
    Enabled("resourceMonitor")&&!manualSafeMode,betaDiagnostics,System.Reflection.Assembly.GetExecutingAssembly().GetName().Version!,Environment.OSVersion.Version,
    ()=>new Uri(CredentialScope()),AddReportAuth,LicensedReporting()?LicenseRelay:null,HealthConsent()?smartHealth.Report(moduleRecovery):null);
   ShowBetaDelivery();
  };
  if(!Array.Exists(args,a=>a=="--smoke-test"))reportTimer.Start();window.Closed+=(_,_)=>{reportTimer.Stop();betaSender.CancelPending();};

  var reportButton=new Button{Content="Prepare diagnostic report",Width=220,Margin=new Thickness(0,4,0,4)};Round(reportButton);recovery.Children.Add(reportButton);
  reportButton.Click+=(_,_)=>{try{var history=System.IO.File.Exists(crashPath)?System.IO.File.ReadAllText(crashPath):"No recorded UI crashes.";if(history.Length>12000)history=history.Substring(history.Length-12000);var report="Eclipse diagnostic report\nVersion: "+System.Reflection.Assembly.GetExecutingAssembly().GetName().Version+"\nWindows: "+Environment.OSVersion.Version+"\nLogical processors: "+Environment.ProcessorCount+"\nCrash history (UTC):\n"+history;var preview=new Window{Title="Review diagnostic report",Width=600,Height=420,Owner=window,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=new SolidColorBrush(Color.FromRgb(24,24,30))};var layout=new DockPanel{Margin=new Thickness(12)};var copy=new Button{Content="Copy report",Height=32,Margin=new Thickness(0,8,0,0)};DockPanel.SetDock(copy,Dock.Bottom);layout.Children.Add(copy);var body=new TextBox{Text=report,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Background=new SolidColorBrush(Color.FromRgb(35,35,42)),Foreground=Brushes.White};layout.Children.Add(body);copy.Click+=(_,_)=>{try{System.Windows.Clipboard.SetText(report);copy.Content="Copied — share privately with developer";}catch{copy.Content="Clipboard unavailable";}};preview.Content=layout;preview.ShowDialog();}catch{recoveryStatus.Text="Could not prepare diagnostic report.";}};
  var clearHistory=new Button{Content="Clear crash history",Width=180,Margin=new Thickness(0,4,0,4)};Round(clearHistory);recovery.Children.Add(clearHistory);clearHistory.Click+=(_,_)=>{if(System.Windows.MessageBox.Show("Clear the local Eclipse crash history? This does not reset your settings.","Clear crash history",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;try{System.IO.File.Delete(crashPath);recoveryStatus.Text="Local crash history cleared.";}catch{recoveryStatus.Text="Could not clear crash history.";}};
  bool recoveryRequested=false;
  app.DispatcherUnhandledException+=(_,e)=>{RecordCrash(e.Exception);if(recoveryRequested||!prefs.TryGetValue("crashRecovery",out bool enabled)||!enabled||Array.Exists(args,a=>a=="--smoke-test"||a=="--recovered"||a=="--update-health"))return;try{var marker=System.IO.Path.Combine(System.IO.Path.GetDirectoryName(prefPath)!,"last-recovery.txt");if(!SettingsRecoveryStore.TryClaimRestart(marker,DateTime.UtcNow))return;var exe=Environment.ProcessPath;if(exe==null)return;var launch=new System.Diagnostics.ProcessStartInfo(exe){UseShellExecute=false};launch.ArgumentList.Add("--recovered");launch.ArgumentList.Add(Environment.ProcessId.ToString());launch.ArgumentList.Add("--safe-mode");using var restarted=System.Diagnostics.Process.Start(launch);if(restarted==null)return;recoveryRequested=true;e.Handled=true;app.Shutdown(1);}catch{}};
  var security=new ControlCenterPage();
  security.Children.Add(new TextBlock{Text="Windows Security",Foreground=Brushes.White,FontSize=16});
  var firewallStatus=new TextBlock{Text="Firewall status not checked",Foreground=Brushes.Silver,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,6,0,6)};security.Children.Add(firewallStatus);
  var scanSecurity=new Button{Content="Check firewall profiles",Width=180,Margin=new Thickness(0,4,0,4)};Round(scanSecurity);security.Children.Add(scanSecurity);
  scanSecurity.Click+=async (_,_)=>{scanSecurity.IsEnabled=false;try{firewallStatus.Text=await System.Threading.Tasks.Task.Run(()=>{object? policy=null;try{var type=Type.GetTypeFromProgID("HNetCfg.FwPolicy2");if(type==null)return "Firewall provider unavailable.";policy=Activator.CreateInstance(type);if(policy==null)return "Firewall provider unavailable.";dynamic fw=policy;var result=new System.Text.StringBuilder();foreach(var profileInfo in new[]{(1,"Domain"),(2,"Private"),(4,"Public")}){bool enabled=fw.FirewallEnabled[profileInfo.Item1];result.AppendLine(profileInfo.Item2+": "+(enabled?"Enabled":"Disabled"));}return result.ToString();}finally{if(policy!=null&&System.Runtime.InteropServices.Marshal.IsComObject(policy))System.Runtime.InteropServices.Marshal.FinalReleaseComObject(policy);}});}catch{firewallStatus.Text="Firewall status unavailable. Check Windows Security.";}finally{scanSecurity.IsEnabled=true;}};
  foreach(var item in new[]{("Open Windows Security","windowsdefender:"),("Open firewall settings","ms-settings:windowsdefender")}){var launchSecurity=new Button{Content=item.Item1,Width=180,Margin=new Thickness(0,4,0,4)};Round(launchSecurity);security.Children.Add(launchSecurity);launchSecurity.Click+=(_,_)=>{try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(item.Item2){UseShellExecute=true});}catch{firewallStatus.Text="Could not open Windows settings.";}};}
  security.Children.Add(new TextBlock{Text="Device licensing · required",Foreground=Brushes.White,FontSize=16,Margin=new Thickness(0,12,0,6)});
  var deviceStatus=new TextBlock{Text=OfflineLicense?"Offline authorization valid until "+DateTimeOffset.FromUnixTimeSeconds(OfflineExpires).LocalDateTime.ToString("g"):"License verified at startup.",Foreground=Brushes.Silver,TextWrapping=TextWrapping.Wrap};security.Children.Add(deviceStatus);
  var licenseCountdown=new TextBlock{Foreground=Brushes.White,FontSize=15,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,4)};security.Children.Add(licenseCountdown);
  string Remaining(long expiry){if(expiry<=0)return "Not available";var seconds=Math.Max(0,expiry-LicenseNow());if(seconds==0)return "Expired";var t=TimeSpan.FromSeconds(seconds);return $"{t.Days}d {t.Hours:00}h {t.Minutes:00}m {t.Seconds:00}s";}
  void RefreshLicenseCountdown(){licenseCountdown.Foreground=(LicenseExpires>0&&LicenseExpires-DateTimeOffset.UtcNow.ToUnixTimeSeconds()<86400)||(OfflineLicense&&OfflineExpires-DateTimeOffset.UtcNow.ToUnixTimeSeconds()<3600)?Brushes.Orange:Brushes.White;licenseCountdown.Text="License remaining: "+(LicenseExpires>0?Remaining(LicenseExpires):"Verify online for full expiry")+"\nOffline authorization: "+Remaining(OfflineExpires);}
  RefreshLicenseCountdown();
  var countdownTimer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};countdownTimer.Tick+=(_,_)=>{if(licenseCountdown.IsVisible)RefreshLicenseCountdown();};window.Loaded+=(_,_)=>countdownTimer.Start();window.Closed+=(_,_)=>countdownTimer.Stop();
  var deviceCheck=new Button{Content="Initialize secure device identity",Width=260,Margin=new Thickness(0,4,0,4)};Round(deviceCheck);security.Children.Add(deviceCheck);
  var identityStatus=new TextBlock{Foreground=Brushes.Silver,TextWrapping=TextWrapping.Wrap};security.Children.Add(identityStatus);
  deviceCheck.Click+=async (_,_)=>{deviceCheck.IsEnabled=false;try{identityStatus.Text="Checking TPM-backed identity…";var fingerprint=await System.Threading.Tasks.Task.Run(()=>DeviceIdentity.GetFingerprint());identityStatus.Text="Device identity ready: "+fingerprint.Substring(0,16)+"…";}catch{identityStatus.Text="TPM-backed identity unavailable.";}finally{deviceCheck.IsEnabled=true;}};
  var licensePath=System.IO.Path.Combine(System.IO.Path.GetDirectoryName(prefPath)!,"license-v1.dat");
  var licenseInput=new PasswordBox{Foreground=Brushes.White,Background=new SolidColorBrush(Color.FromRgb(36,36,42)),Margin=new Thickness(0,4,0,4),MaxLength=64};
  security.Children.Add(new TextBlock{Text="Your saved license is required. Verify it again or enter a replacement license.",Foreground=Brushes.Silver,TextWrapping=TextWrapping.Wrap});
  security.Children.Add(licenseInput);
  var activateLicense=new Button{Content="Activate / verify license",Width=260,Margin=new Thickness(0,4,0,4)};Round(activateLicense);security.Children.Add(activateLicense);
  bool licenseBusy=false;
  Action? refreshOwnerVisibility=null;
  async System.Threading.Tasks.Task VerifyLicense(string entered=""){
   if(licenseBusy)return;licenseBusy=true;activateLicense.IsEnabled=false;deviceStatus.Text="Verifying license…";
   try{
    await VerifyDeviceLicense(licensePath,entered);
    deviceStatus.Text=OfflineLicense?"Offline authorization valid until "+DateTimeOffset.FromUnixTimeSeconds(OfflineExpires).LocalDateTime.ToString("g"):"License verified online. Device signature accepted. License enforcement is active.\nLast verified: "+DateTime.Now.ToString("g");
   }catch(Exception ex){deviceStatus.Text=BetaLicenseClock.Error(ex);MessageBox.Show(deviceStatus.Text+"\nEclipse will close. Reopen to verify your license.","License verification required",MessageBoxButton.OK,MessageBoxImage.Warning);app.Shutdown();}
   finally{licenseBusy=false;activateLicense.IsEnabled=true;refreshOwnerVisibility?.Invoke();}
  }
  activateLicense.Click+=async (_,_)=>{var entered=licenseInput.Password.Trim();licenseInput.Clear();await VerifyLicense(entered);};
  if(!Array.Exists(args,a=>a=="--smoke-test")){
   var licenseTimer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMinutes(30)};
   licenseTimer.Tick+=async (_,_)=>{if(licenseBusy)return;licenseBusy=true;try{await VerifyDeviceLicense(licensePath);deviceStatus.Text=OfflineLicense?"Offline authorization valid until "+DateTimeOffset.FromUnixTimeSeconds(OfflineExpires).LocalDateTime.ToString("g"):"License verified online. Last verified: "+DateTime.Now.ToString("g");}catch{app.Shutdown();}finally{licenseBusy=false;refreshOwnerVisibility?.Invoke();}};
   var expiryTimer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(5)};expiryTimer.Tick+=(_,_)=>{long now=LicenseNow();if(ClockSuspect()||(OfflineLicense&&now>=OfflineExpires)||(LicenseExpires>0&&now>=LicenseExpires)){app.Shutdown();return;}if(!licenseBusy&&OfflineLicense){try{SaveClock(licensePath+".offline",System.Text.Encoding.UTF8.GetBytes("EclipseIsland.License.v1"));}catch{app.Shutdown();}}};
   window.Loaded+=(_,_)=>{licenseTimer.Start();expiryTimer.Start();};window.Closed+=(_,_)=>expiryTimer.Stop();
   window.Closed+=(_,_)=>licenseTimer.Stop();
  }
  // Owner administration is exclusively hosted by the authenticated Cloudflare Owner Center.

  var locationPage=new ControlCenterPage();
  var locationPath=System.IO.Path.Combine(System.IO.Path.GetDirectoryName(prefPath)!,"city.txt");
  string savedCity="";try{savedCity=System.IO.File.ReadAllText(locationPath);}catch{}
  var cityInput=new TextBox{Text=savedCity,Foreground=Brushes.White,Background=new SolidColorBrush(Color.FromRgb(35,35,42)),Margin=new Thickness(0,4,0,4),MaxLength=120};
  var locationStatus=new TextBlock{Text="Manual city or optional approximate IP lookup.",Foreground=Brushes.Silver,TextWrapping=TextWrapping.Wrap};
  locationPage.Children.Add(locationStatus);locationPage.Children.Add(cityInput);
  void SaveCity(){System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(locationPath)!);System.IO.File.WriteAllText(locationPath,cityInput.Text.Trim());}
  var saveCity=new Button{Content="Save city",Width=160,Margin=new Thickness(0,4,0,4)};Round(saveCity);locationPage.Children.Add(saveCity);saveCity.Click+=(_,_)=>{try{SaveCity();prefs["autoCity"]=false;SavePrefs();locationStatus.Text="Manual city saved. Automatic detection disabled.";}catch{locationStatus.Text="Could not save city.";}};
  var detectCity=new Button{Content="Detect approximate city",Width=200,Margin=new Thickness(0,4,0,4)};Round(detectCity);locationPage.Children.Add(detectCity);
  locationPage.Children.Add(new TextBlock{Text="Lookup shares your public IP with ipapi.co or backup provider ipwho.is. VPNs may change the result. No GPS or street address requested.",Foreground=Brushes.Silver,TextWrapping=TextWrapping.Wrap});
  bool locationBusy=false;
  var windowsLocation=new CheckBox{Content="Use Windows location (more accurate)",Foreground=Brushes.White,IsChecked=prefs.TryGetValue("windowsLocation",out bool useWindowsLocation)&&useWindowsLocation};locationPage.Children.Add(windowsLocation);
  windowsLocation.Click+=(_,_)=>{prefs["windowsLocation"]=windowsLocation.IsChecked==true;SavePrefs();};
  locationPage.Children.Add(new TextBlock{Text="Optional: Windows location coordinates are sent to OpenStreetMap Nominatim to identify your city. Only the city is saved.",Foreground=Brushes.Silver,TextWrapping=TextWrapping.Wrap});
  async System.Threading.Tasks.Task<string?> WindowsCity(){try{var access=await Windows.Devices.Geolocation.Geolocator.RequestAccessAsync();if(access!=Windows.Devices.Geolocation.GeolocationAccessStatus.Allowed)return null;var locator=new Windows.Devices.Geolocation.Geolocator{DesiredAccuracyInMeters=1000};var position=await locator.GetGeopositionAsync(TimeSpan.FromMinutes(10),TimeSpan.FromSeconds(10));var p=position.Coordinate.Point.Position;using var http=new System.Net.Http.HttpClient{Timeout=TimeSpan.FromSeconds(10)};http.DefaultRequestHeaders.UserAgent.ParseAdd("EclipseIsland/6.1 (github.com/xloloz/EclipseIsland)");var lat=Math.Round(p.Latitude,3).ToString(System.Globalization.CultureInfo.InvariantCulture);var lon=Math.Round(p.Longitude,3).ToString(System.Globalization.CultureInfo.InvariantCulture);using var json=System.Text.Json.JsonDocument.Parse(await http.GetStringAsync("https://nominatim.openstreetmap.org/reverse?format=jsonv2&zoom=10&lat="+lat+"&lon="+lon));var address=json.RootElement.GetProperty("address");string Field(string key)=>address.TryGetProperty(key,out var v)?v.GetString()??"":"";var city=Field("city");if(city.Length==0)city=Field("town");if(city.Length==0)city=Field("village");if(city.Length==0)return null;return string.Join(", ",new[]{city,Field("state"),Field("country")});}catch{return null;}}
  async System.Threading.Tasks.Task DetectCity(){if(locationBusy)return;locationBusy=true;detectCity.IsEnabled=false;locationStatus.Text="Detecting approximate city…";try{if(windowsLocation.IsChecked==true){var preciseCity=await WindowsCity();if(!string.IsNullOrWhiteSpace(preciseCity)){cityInput.Text=preciseCity;SaveCity();locationStatus.Text="City detected using Windows location.";return;}}using var http=new System.Net.Http.HttpClient{Timeout=TimeSpan.FromSeconds(8)};http.DefaultRequestHeaders.UserAgent.ParseAdd("EclipseIsland/6.1");foreach(var provider in new[]{"https://ipapi.co/json/","https://ipwho.is/"}){try{using var response=await http.GetAsync(provider);response.EnsureSuccessStatusCode();using var json=System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());var root=json.RootElement;string Field(string key)=>root.TryGetProperty(key,out var v)&&v.ValueKind==System.Text.Json.JsonValueKind.String?v.GetString()??"":"";var city=Field("city");if(string.IsNullOrWhiteSpace(city))continue;var country=Field("country_name");if(country.Length==0)country=Field("country");cityInput.Text=string.Join(", ",new[]{city,Field("region"),country});SaveCity();locationStatus.Text="Approximate city saved locally.";return;}catch{}}locationStatus.Text="Both location services unavailable. Enter your city manually.";}finally{locationBusy=false;detectCity.IsEnabled=true;}}
  detectCity.Click+=async (_,_)=>await DetectCity();
  if(!prefs.ContainsKey("autoCity"))prefs["autoCity"]=false;
  var autoCity=new CheckBox{Content="Automatically detect city at startup",Foreground=Brushes.White,IsChecked=Enabled("autoCity"),Margin=new Thickness(0,8,0,4)};locationPage.Children.Add(autoCity);saveCity.Click+=(_,_)=>{if(!Enabled("autoCity"))autoCity.IsChecked=false;};autoCity.Checked+=(_,_)=>{prefs["autoCity"]=true;SavePrefs();};autoCity.Unchecked+=(_,_)=>{prefs["autoCity"]=false;SavePrefs();};
  window.Loaded+=async (_,_)=>{if(Enabled("autoCity")&&!Array.Exists(args,a=>a=="--smoke-test")){bool stale=true;try{stale=!System.IO.File.Exists(locationPath)||DateTime.UtcNow-System.IO.File.GetLastWriteTimeUtc(locationPath)>TimeSpan.FromDays(1);}catch{}if(stale)await DetectCity();}};
  var weatherStatus=new TextBlock{Text="Weather not loaded.",Foreground=Brushes.White,TextWrapping=TextWrapping.Wrap,FontSize=14,Margin=new Thickness(0,8,0,8)};
  locationPage.Children.Add(weatherStatus);
  var weatherButton=new Button{Content="Refresh local weather",Width=190};Round(weatherButton);locationPage.Children.Add(weatherButton);
  async System.Threading.Tasks.Task RefreshWeather(){if(!weatherButton.IsEnabled)return;var city=cityInput.Text.Trim();if(city.Length==0){weatherStatus.Text="Save or detect a city first.";return;}weatherButton.IsEnabled=false;weatherStatus.Text="Loading weather…";try{using var http=new System.Net.Http.HttpClient{Timeout=TimeSpan.FromSeconds(12)};using var geo=System.Text.Json.JsonDocument.Parse(await http.GetStringAsync("https://geocoding-api.open-meteo.com/v1/search?count=10&name="+Uri.EscapeDataString(city.Split(',')[0].Trim())));var matches=geo.RootElement.GetProperty("results");System.Text.Json.JsonElement chosen=default;int count=0;long bestPopulation=-1;bool tied=false;foreach(var match in matches.EnumerateArray()){if(city.Contains(",")){var region=match.TryGetProperty("admin1",out var a)?a.GetString()??"":"";var country=match.TryGetProperty("country",out var b)?b.GetString()??"":"";if(region.Length==0||!city.Contains(region,StringComparison.OrdinalIgnoreCase))continue;if(country.Length>0&&city.Split(',').Length>2&&!city.Contains(country,StringComparison.OrdinalIgnoreCase))continue;}if(!string.Equals(match.GetProperty("name").GetString(),city.Split(',')[0].Trim(),StringComparison.OrdinalIgnoreCase))continue;long population=match.TryGetProperty("population",out var pop)&&pop.TryGetInt64(out long n)?n:0;count++;if(population>bestPopulation){chosen=match;bestPopulation=population;tied=false;}else if(population==bestPopulation)tied=true;}if(count==0||tied||(!city.Contains(",")&&count>1)){weatherStatus.Text="City ambiguous or not found. Enter city, full region and country.";return;}var lat=chosen.GetProperty("latitude").GetRawText();var lon=chosen.GetProperty("longitude").GetRawText();using var forecast=System.Text.Json.JsonDocument.Parse(await http.GetStringAsync("https://api.open-meteo.com/v1/forecast?latitude="+lat+"&longitude="+lon+"&current=temperature_2m,apparent_temperature,relative_humidity_2m&daily=sunrise,sunset,temperature_2m_max,temperature_2m_min&temperature_unit="+(Enabled("weatherC")?"celsius":"fahrenheit")+"&timezone=auto&forecast_days=1"));var now=forecast.RootElement.GetProperty("current");var daily=forecast.RootElement.GetProperty("daily");var unit=Enabled("weatherC")?"°C":"°F";weatherStatus.Text=chosen.GetProperty("name").GetString()+" · "+now.GetProperty("temperature_2m").GetRawText()+unit+"\nFeels like "+now.GetProperty("apparent_temperature").GetRawText()+unit+" · Humidity "+now.GetProperty("relative_humidity_2m").GetRawText()+"%\nHigh "+daily.GetProperty("temperature_2m_max")[0].GetRawText()+unit+" / Low "+daily.GetProperty("temperature_2m_min")[0].GetRawText()+unit+"\nSunrise "+daily.GetProperty("sunrise")[0].GetString()+"\nSunset "+daily.GetProperty("sunset")[0].GetString()+"\nSource: Open-Meteo (largest matching city if multiple).";}catch{weatherStatus.Text="Weather unavailable. Check city and connection.";}finally{weatherButton.IsEnabled=true;}}
  if(!prefs.ContainsKey("weatherC"))prefs["weatherC"]=false;
  var celsius=new CheckBox{Content="Use Celsius",Foreground=Brushes.White,IsChecked=Enabled("weatherC")};locationPage.Children.Add(celsius);celsius.Click+=(_,_)=>{prefs["weatherC"]=celsius.IsChecked==true;SavePrefs();};
  weatherButton.Click+=async (_,_)=>await RefreshWeather();
  locationPage.Children.Add(new TextBlock{Text="Weather lookup shares the selected city and its approximate coordinates with Open-Meteo.",Foreground=Brushes.Silver,TextWrapping=TextWrapping.Wrap});
  var darkScrollStyle=(Style)app.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)];
  void ApplyDarkScroll(DependencyObject parent){for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){var child=VisualTreeHelper.GetChild(parent,i);if(child is System.Windows.Controls.Primitives.ScrollBar bar&&bar.Orientation==Orientation.Vertical){bar.Style=darkScrollStyle;foreach(var setter in darkScrollStyle.Setters)if(setter is Setter s&&s.Property==Control.TemplateProperty&&s.Value is ControlTemplate template)bar.Template=template;bar.Width=6;}ApplyDarkScroll(child);}}
  var settingsScrollTemplate=(ControlTemplate)System.Windows.Markup.XamlReader.Parse("""
<ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="{x:Type ScrollViewer}">
 <Grid Background="{TemplateBinding Background}">
  <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
  <ScrollContentPresenter x:Name="PART_ScrollContentPresenter" Margin="{TemplateBinding Padding}" Content="{TemplateBinding Content}" ContentTemplate="{TemplateBinding ContentTemplate}" CanContentScroll="{TemplateBinding CanContentScroll}"/>
  <ScrollBar x:Name="PART_VerticalScrollBar" Grid.Column="1" Width="6" Margin="0,4,2,4" Orientation="Vertical" Minimum="0" Maximum="{TemplateBinding ScrollableHeight}" ViewportSize="{TemplateBinding ViewportHeight}" Value="{Binding VerticalOffset, RelativeSource={RelativeSource TemplatedParent}, Mode=OneWay}" Visibility="{TemplateBinding ComputedVerticalScrollBarVisibility}"/>
 </Grid>
</ControlTemplate>
""");
  var settingsBody=new Grid{Background=settingsSurface,Margin=new Thickness(0,2,0,0)};settingsBody.Loaded+=(_,_)=>ApplyDarkScroll(settingsBody);
settingsBody.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(178)});settingsBody.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
  var categories=new StackPanel{Margin=new Thickness(0,4,8,4)};
  var ownerPage=new ControlCenterPage{AllowColumns=false};
  var ownerOpenButton=new Button{Content="Manage licenses in Control Center",MinHeight=38};
  var pages=new (string name,StackPanel panel)[]{("General",generalSection),("Appearance",appearance),("Performance",hardware),("Intelligence",intelligence),("Modules",modules),("Automation",automation),("Permissions",compatibility),("Security",security),("Location",locationPage),("Updates",updateSection),("Recovery",recovery),("Owner",ownerPage)};
  int ownerIndex=pages.Length-1,activeSettingsIndex=0;
  var pageHost=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch};
  var settingsButtonTemplate=(ControlTemplate)System.Windows.Markup.XamlReader.Parse("""
<ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="{x:Type Button}">
 <Border x:Name="Frame" Background="{TemplateBinding Background}" BorderBrush="#343746" BorderThickness="1" CornerRadius="9" Padding="10,5">
  <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center" RecognizesAccessKey="True"/>
 </Border>
 <ControlTemplate.Triggers>
  <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Frame" Property="BorderBrush" Value="#B5A9FF"/><Setter TargetName="Frame" Property="Background" Value="#36364E"/></Trigger>
  <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Frame" Property="BorderBrush" Value="#B5A9FF"/></Trigger>
  <Trigger Property="IsPressed" Value="True"><Setter TargetName="Frame" Property="Background" Value="#4B426D"/></Trigger>
  <Trigger Property="IsEnabled" Value="False"><Setter TargetName="Frame" Property="Opacity" Value="0.45"/></Trigger>
 </ControlTemplate.Triggers>
</ControlTemplate>
""");
  void StyleSettingsButton(Button b,bool primary=false){
   b.Template=settingsButtonTemplate;b.Background=primary?new SolidColorBrush(Color.FromRgb(92,76,181)):new SolidColorBrush(Color.FromRgb(35,38,49));b.Foreground=Brushes.White;
   b.FontSize=13;b.MinHeight=34;b.MinWidth=0;b.Cursor=System.Windows.Input.Cursors.Hand;
  }
  var settingsSwitchTemplate=(ControlTemplate)System.Windows.Markup.XamlReader.Parse("""
<ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="{x:Type CheckBox}">
 <Border x:Name="Row" Background="Transparent" CornerRadius="8" Padding="2,5">
  <Grid>
   <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
   <ContentPresenter Margin="0,0,14,0" VerticalAlignment="Center" RecognizesAccessKey="True" HorizontalAlignment="Stretch"/>
   <Border x:Name="Track" Grid.Column="1" Width="38" Height="22" CornerRadius="11" Background="#494D5C" VerticalAlignment="Center">
    <Border x:Name="Thumb" Width="16" Height="16" HorizontalAlignment="Left" Margin="3" CornerRadius="8" Background="#ECECF3"/>
   </Border>
  </Grid>
 </Border>
 <ControlTemplate.Triggers>
  <Trigger Property="IsChecked" Value="True"><Setter TargetName="Track" Property="Background" Value="#8069E5"/><Setter TargetName="Thumb" Property="HorizontalAlignment" Value="Right"/></Trigger>
  <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Row" Property="Background" Value="#242837"/></Trigger>
  <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Row" Property="Background" Value="#34304E"/></Trigger>
  <Trigger Property="IsEnabled" Value="False"><Setter TargetName="Row" Property="Opacity" Value="0.45"/></Trigger>
 </ControlTemplate.Triggers>
</ControlTemplate>
""");
  var settingsExpanderTemplate=(ControlTemplate)System.Windows.Markup.XamlReader.Parse("""
<ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="{x:Type Expander}">
 <StackPanel>
  <ToggleButton x:Name="HeaderSite" IsChecked="{Binding IsExpanded, RelativeSource={RelativeSource TemplatedParent}, Mode=TwoWay}" Content="{TemplateBinding Header}" Foreground="{TemplateBinding Foreground}" HorizontalContentAlignment="Stretch" MinHeight="34">
   <ToggleButton.Template><ControlTemplate TargetType="{x:Type ToggleButton}">
    <Border x:Name="HeaderSurface" Background="#232632" CornerRadius="8" Padding="10,8">
     <Grid><Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
      <ContentPresenter VerticalAlignment="Center" HorizontalAlignment="Stretch"/>
      <TextBlock x:Name="Arrow" Text="›" Grid.Column="1" FontSize="19" Foreground="#B6AAFF" VerticalAlignment="Center" Margin="10,0,0,0"/>
     </Grid>
    </Border>
    <ControlTemplate.Triggers><Trigger Property="IsChecked" Value="True"><Setter TargetName="Arrow" Property="Text" Value="⌄"/></Trigger><Trigger Property="IsMouseOver" Value="True"><Setter TargetName="HeaderSurface" Property="Background" Value="#34304E"/></Trigger><Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="HeaderSurface" Property="Background" Value="#34304E"/></Trigger></ControlTemplate.Triggers>
   </ControlTemplate></ToggleButton.Template>
  </ToggleButton>
  <ContentPresenter x:Name="ExpandSite" ContentSource="Content" Visibility="Collapsed" Margin="0,8,0,0"/>
 </StackPanel>
 <ControlTemplate.Triggers><Trigger Property="IsExpanded" Value="True"><Setter TargetName="ExpandSite" Property="Visibility" Value="Visible"/></Trigger></ControlTemplate.Triggers>
</ControlTemplate>
""");
  // The original control instances retain their values, event handlers and permissions.

  void PolishSettings(DependencyObject parent){
   if(parent is TextBlock t){t.TextWrapping=TextWrapping.Wrap;if(t.FontSize<12)t.FontSize=12;}
   if(parent is CheckBox c){
    if(c.Content is string label){System.Windows.Automation.AutomationProperties.SetName(c,label);c.Content=new TextBlock{Text=label,TextWrapping=TextWrapping.Wrap,Foreground=Brushes.White,FontSize=13};}
    c.Template=settingsSwitchTemplate;c.HorizontalAlignment=HorizontalAlignment.Stretch;c.HorizontalContentAlignment=HorizontalAlignment.Stretch;c.MinHeight=38;c.Margin=new Thickness(0,1,0,1);c.Cursor=System.Windows.Input.Cursors.Hand;
   }
   if(parent is Expander ex){ex.Template=settingsExpanderTemplate;ex.Foreground=settingsAccent;ex.Margin=new Thickness(0,6,0,2);}
   if(parent is Button b&&b.Content is string){b.HorizontalAlignment=HorizontalAlignment.Left;b.MaxWidth=320;StyleSettingsButton(b,b==connectSpotify||b==checkAccess||b==exportSettings||b==updateButton||b==analyze||b==ownerOpenButton);}
   if(parent is TextBox tb){tb.Foreground=Brushes.White;tb.Background=settingsCard;tb.BorderBrush=settingsEdge;tb.Padding=new Thickness(8,5,8,5);tb.MinHeight=32;tb.FontSize=13;}
   if(parent is PasswordBox pb){pb.Foreground=Brushes.White;pb.Background=settingsCard;pb.BorderBrush=settingsEdge;pb.Padding=new Thickness(8,5,8,5);pb.MinHeight=32;}
   if(parent is Panel pnl)foreach(UIElement item in pnl.Children)PolishSettings(item);
   else if(parent is Decorator dec&&dec.Child!=null)PolishSettings(dec.Child);
   else if(parent is ContentControl cc&&cc.Content is UIElement element)PolishSettings(element);
  }
  var navButtons=new System.Collections.Generic.List<Button>();
  var sectionTitle=new TextBlock{Foreground=Brushes.White,FontSize=22,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,12)};
  Action? detailScrollReset=null,updateOwnerEmbedded=null,openOwnerCenterImmediately=null;
  void ShowSection(int index){if(index==ownerIndex&&!OwnerAccessCurrent())index=0;activeSettingsIndex=index;pageHost.Content=null;foreach(var entry in pages)entry.panel.Visibility=Visibility.Visible;pageHost.Content=pages[index].panel;PolishSettings(pages[index].panel);detailScrollReset?.Invoke();sectionTitle.Text=pages[index].name;window.Dispatcher.BeginInvoke(new Action(()=>ApplyDarkScroll(settingsBody)),System.Windows.Threading.DispatcherPriority.Loaded);for(int j=0;j<navButtons.Count;j++){navButtons[j].Foreground=j==index?new SolidColorBrush(Color.FromRgb(175,160,255)):Brushes.White;navButtons[j].FontWeight=j==index?FontWeights.SemiBold:FontWeights.Normal;navButtons[j].Background=j==index?new SolidColorBrush(Color.FromRgb(45,39,68)):Brushes.Transparent;navButtons[j].BorderBrush=j==index?settingsAccent:Brushes.Transparent;}if(pages[index].name=="Permissions")_ = CheckAccess();updateOwnerEmbedded?.Invoke();}
  var navTemplate=(ControlTemplate)System.Windows.Markup.XamlReader.Parse("""
<ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="{x:Type Button}">
 <Border x:Name="Nav" Background="{TemplateBinding Background}" CornerRadius="8" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}" Padding="10,0,8,0"><ContentPresenter HorizontalAlignment="Left" VerticalAlignment="Center"/></Border>
 <ControlTemplate.Triggers>
  <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Nav" Property="Background" Value="#302D46"/></Trigger>
  <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Nav" Property="Background" Value="#34304E"/></Trigger>
 </ControlTemplate.Triggers>
</ControlTemplate>
""");
  string[] navGlyphs={"","","","","","","","","","","",""};
  for(int i=0;i<pages.Length;i++){
   int index=i;var item=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
   item.Children.Add(new TextBlock{Text=navGlyphs[i],FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=15,Width=25,VerticalAlignment=VerticalAlignment.Center});
   item.Children.Add(new TextBlock{Text=pages[i].name,FontSize=13,VerticalAlignment=VerticalAlignment.Center});
   var b=new Button{Content=item,Height=36,Margin=new Thickness(0,1,0,1),Template=navTemplate,Background=Brushes.Transparent,BorderBrush=Brushes.Transparent,BorderThickness=new Thickness(3,0,0,0),Foreground=Brushes.White,HorizontalAlignment=HorizontalAlignment.Stretch,Cursor=System.Windows.Input.Cursors.Hand};
   System.Windows.Automation.AutomationProperties.SetName(b,pages[i].name);b.Click+=(_,_)=>{ShowSection(index);if(index==ownerIndex&&OwnerAccessCurrent())openOwnerCenterImmediately?.Invoke();};navButtons.Add(b);categories.Children.Add(b);
  }
  refreshOwnerVisibility=()=>{OwnerNavigation.Apply(navButtons[ownerIndex],OwnerAccessCurrent(),activeSettingsIndex==ownerIndex,()=>ShowSection(0));updateOwnerEmbedded?.Invoke();};
  refreshOwnerVisibility();
  var detail=new StackPanel{Margin=new Thickness(10,4,10,6)};detail.Children.Add(sectionTitle);detail.Children.Add(pageHost);
  var navigationScroll=new ScrollViewer{Content=categories,Height=settingsViewport,Template=settingsScrollTemplate,Background=Brushes.Transparent,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};settingsBody.Children.Add(navigationScroll);
  var detailScroll=new ScrollViewer{Content=detail,Height=settingsViewport,Template=settingsScrollTemplate,Background=Brushes.Transparent,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Margin=new Thickness(8,0,0,0)};
  Grid.SetColumn(detailScroll,1);settingsBody.Children.Add(detailScroll);detailScrollReset=()=>detailScroll.ScrollToTop();
  var saveFooter=new WrapPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(4,10,8,5)};
  var saveFeedback=new TextBlock{Text="Preferences save automatically",Foreground=Brushes.Silver,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,10,0)};
  var saveSettingsButton=new Button{Content="Save now",Width=104,Height=30};Round(saveSettingsButton);StyleSettingsButton(saveSettingsButton);
  saveSettingsButton.Click+=(_,_)=>{bool saved=SavePrefs();saveFeedback.Text=saved?"Settings saved · "+DateTime.Now.ToString("t"):"Save failed — try again";saveFeedback.Foreground=saved?Brushes.LightGreen:Brushes.Orange;};
  saveFooter.Children.Add(saveFeedback);saveFooter.Children.Add(saveSettingsButton);
  settingsBody.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1,GridUnitType.Star)});
  settingsBody.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
  Grid.SetRow(saveFooter,1);Grid.SetColumnSpan(saveFooter,2);settingsBody.Children.Add(saveFooter);
  settingsPage.Children.Add(settingsBody);
  Window? controlCenter=null; Action? collapseForCenter=null;
  OwnerEmbeddedPanel? ownerEmbedded=null;
  // Use the current monitor's work area on the first Owner activation. A
  // larger canvas keeps the adaptive dashboard zoom legible. Other settings
  // still open at their previous size; never force a maximized window.
  void ExpandOwnerCenter(Window center){
   if(center.WindowState!=WindowState.Normal)return;
   try{
    var dpi=VisualTreeHelper.GetDpi(center);
    var work=Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(center).Handle).WorkingArea;
    double left=work.Left/dpi.DpiScaleX,top=work.Top/dpi.DpiScaleY,w=work.Width/dpi.DpiScaleX,h=work.Height/dpi.DpiScaleY;
    double targetW=Math.Min(w,Math.Max(center.MinWidth,Math.Min(1600,w*.94)));
    double targetH=Math.Min(h,Math.Max(center.MinHeight,Math.Min(1050,h*.94)));
    double newW=Math.Min(w,Math.Max(center.ActualWidth,targetW)),newH=Math.Min(h,Math.Max(center.ActualHeight,targetH));
    if(newW<=0||newH<=0)return;
    center.Left=Math.Clamp(center.Left+(center.ActualWidth-newW)/2,left,Math.Max(left,left+w-newW));
    center.Top=Math.Clamp(center.Top+(center.ActualHeight-newH)/2,top,Math.Max(top,top+h-newH));
    center.Width=newW;center.Height=newH;
   }catch{/* The existing resizable window remains usable. */}
  }
  void UpdateOwnerEmbedded(){
   bool permitted=OwnerAccessCurrent();
   if(controlCenter==null||!permitted){
    if(ownerEmbedded!=null){ownerEmbedded.Stop();settingsBody.Children.Remove(ownerEmbedded);ownerEmbedded=null;}
    detailScroll.Visibility=Visibility.Visible;
    return;
   }
   if(activeSettingsIndex!=ownerIndex){
    ownerEmbedded?.HideForTab();
    detailScroll.Visibility=Visibility.Visible;
    return;
   }
   detailScroll.Visibility=Visibility.Collapsed;
   if(ownerEmbedded==null){
    ExpandOwnerCenter(controlCenter);
    ownerEmbedded=new OwnerEmbeddedPanel(OwnerAccessCurrent);
    Grid.SetColumn(ownerEmbedded,1);Grid.SetRow(ownerEmbedded,0);
    settingsBody.Children.Add(ownerEmbedded);
   }
   ownerEmbedded.Activate();
  }
  updateOwnerEmbedded=UpdateOwnerEmbedded;
  window.Closed+=(_,_)=>ownerEmbedded?.Stop();
  var centerButton=new Button{Content="Open full Control Center",Width=194,Margin=new Thickness(0,0,0,6)};Round(centerButton);StyleSettingsButton(centerButton);
  var settingsHeader=new DockPanel{Margin=new Thickness(2,0,2,8),LastChildFill=true};
  settingsPage.Children.Remove(settingsLabel);DockPanel.SetDock(centerButton,Dock.Right);settingsHeader.Children.Add(centerButton);settingsHeader.Children.Add(settingsLabel);settingsPage.Children.Insert(0,settingsHeader);
  var desktopRail=ControlCenterChrome.RailBackdrop();
  var desktopFooter=ControlCenterChrome.FooterBackdrop();
  Grid.SetRow(desktopFooter,1);Grid.SetColumnSpan(desktopFooter,2);
  Panel.SetZIndex(desktopRail,-1);Panel.SetZIndex(desktopFooter,-1);
  void ApplyControlCenterLayout(bool full){
   foreach(var entry in pages)if(entry.panel is ControlCenterPage responsive)responsive.DesktopLayout=full;
   settingsBody.Background=full?ControlCenterChrome.Canvas:settingsSurface;
   settingsBody.Margin=full?new Thickness(18,0,18,12):new Thickness(0,2,0,0);
   settingsBody.ColumnDefinitions[0].Width=new GridLength(full?216:178);
   navigationScroll.Height=detailScroll.Height=full?double.NaN:settingsViewport;
   navigationScroll.Margin=full?new Thickness(8,6,8,6):new Thickness(0);
   categories.Margin=full?new Thickness(5,4,5,4):new Thickness(0,4,8,4);
   detailScroll.Margin=full?new Thickness(16,0,0,0):new Thickness(8,0,0,0);
   detail.Margin=full?new Thickness(8,5,8,6):new Thickness(10,4,10,6);
   sectionTitle.FontSize=full?28:22;
   sectionTitle.Margin=full?new Thickness(0,0,0,18):new Thickness(0,0,0,12);
   foreach(var button in navButtons){button.Height=full?42:36;button.Margin=full?new Thickness(0,2,0,2):new Thickness(0,1,0,1);}
   saveFooter.Margin=full?new Thickness(8,17,4,3):new Thickness(4,10,8,5);
   saveSettingsButton.Height=full?36:30;
   StyleSettingsButton(saveSettingsButton,full);
   if(full){settingsBody.Children.Insert(0,desktopRail);settingsBody.Children.Insert(1,desktopFooter);}
   else{settingsBody.Children.Remove(desktopRail);settingsBody.Children.Remove(desktopFooter);}
  }
  void OpenControlCenter(){
   if(controlCenter!=null){controlCenter.Activate();UpdateOwnerEmbedded();return;}
   settingsPage.Children.Remove(settingsBody);
   var workArea=SystemParameters.WorkArea;
   try{
    var dpi=VisualTreeHelper.GetDpi(window);
    var screen=Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(window).Handle).WorkingArea;
    workArea=new Rect(screen.Left/dpi.DpiScaleX,screen.Top/dpi.DpiScaleY,screen.Width/dpi.DpiScaleX,screen.Height/dpi.DpiScaleY);
   }catch{}
   double width=Math.Min(1260,workArea.Width*.94),height=Math.Min(820,workArea.Height*.94);
   var center=new Window{Title="Eclipse Control Center",Width=width,Height=height,MinWidth=Math.Min(650,width),MinHeight=Math.Min(420,height),Background=ControlCenterChrome.Canvas,Foreground=Brushes.White,WindowStartupLocation=WindowStartupLocation.Manual,Left=workArea.Left+(workArea.Width-width)/2,Top=workArea.Top+(workArea.Height-height)/2};
   center.SourceInitialized+=(_,_)=>ControlCenterChrome.ApplyDarkTitleBar(center);
   controlCenter=center;collapseForCenter?.Invoke();
   ApplyControlCenterLayout(true);
   var desktop=ControlCenterChrome.Create(settingsBody,System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString()??"");
   center.Content=desktop;
   center.Closing+=(_,_)=>{if(ownerEmbedded!=null){ownerEmbedded.Stop();settingsBody.Children.Remove(ownerEmbedded);ownerEmbedded=null;}detailScroll.Visibility=Visibility.Visible;};
   center.Closed+=(_,_)=>{
    controlCenter=null;UpdateOwnerEmbedded();desktop.Children.Remove(settingsBody);center.Content=null;
    Grid.SetRow(settingsBody,0);
    ApplyControlCenterLayout(false);
    settingsPage.Children.Add(settingsBody);
   };
   center.Show();UpdateOwnerEmbedded();
  }
  openOwnerCenterImmediately=()=>{if(controlCenter==null)OpenControlCenter();};
  centerButton.Click+=(_,_)=>OpenControlCenter();
  if(!prefs.ContainsKey("autoWeather"))prefs["autoWeather"]=false;
  var weatherAuto=new CheckBox{Content="Refresh weather automatically",Foreground=Brushes.White,IsChecked=Enabled("autoWeather")};locationPage.Children.Add(weatherAuto);
  var weatherTimer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMinutes(30)};weatherTimer.Tick+=async (_,_)=>{if(Enabled("autoWeather")&&!string.IsNullOrWhiteSpace(cityInput.Text))await RefreshWeather();};
  weatherAuto.Click+=async (_,_)=>{prefs["autoWeather"]=weatherAuto.IsChecked==true;SavePrefs();if(Enabled("autoWeather")){weatherTimer.Start();await RefreshWeather();}else weatherTimer.Stop();};
  window.Loaded+=(_,_)=>{if(Enabled("autoWeather")&&!Array.Exists(args,a=>a=="--smoke-test"))weatherTimer.Start();};

  var widgetsPage=new StackPanel{Visibility=Visibility.Collapsed,Margin=new Thickness(12,4,12,8)};
  var clockLabel=new TextBlock{Foreground=Brushes.White,FontSize=24,HorizontalAlignment=HorizontalAlignment.Center};
  var widgetHubHeader=new DockPanel{LastChildFill=true,Height=32};
  var widgetManage=IslandChrome.Button("Customize",26);widgetManage.Width=105;widgetManage.ToolTip="Choose, reorder and resize widget cards";DockPanel.SetDock(widgetManage,Dock.Right);widgetHubHeader.Children.Add(widgetManage);widgetHubHeader.Children.Add(IslandChrome.Label("Your widgets",15));widgetsPage.Children.Add(widgetHubHeader);
  var widgetGrid=new System.Windows.Controls.Primitives.UniformGrid{Columns=2,Margin=new Thickness(0,4,0,0)};widgetsPage.Children.Add(widgetGrid);
  var inlineEditorHost=new StackPanel{Visibility=Visibility.Collapsed};
  var editorHeader=new DockPanel{LastChildFill=true,Height=32};var editorDone=IslandChrome.Button("Done",26);editorDone.Width=72;DockPanel.SetDock(editorDone,Dock.Right);editorHeader.Children.Add(editorDone);editorHeader.Children.Add(IslandChrome.Label("Customize widgets",15));inlineEditorHost.Children.Add(editorHeader);widgetsPage.Children.Add(inlineEditorHost);
  Action? widgetLayoutChanged=null;int widgetView=0;
  var widgetCalendar=new StackPanel{Visibility=Visibility.Collapsed};widgetsPage.Children.Add(widgetCalendar);
  var widgetBack=new Button{Content="‹ All widgets",Height=25,HorizontalAlignment=HorizontalAlignment.Left};Round(widgetBack);widgetCalendar.Children.Add(widgetBack);widgetCalendar.Children.Add(clockLabel);
  var dateLabel=new TextBlock{Foreground=Brushes.Silver,FontSize=14,HorizontalAlignment=HorizontalAlignment.Center};widgetCalendar.Children.Add(dateLabel);var calendar=new StackPanel{Width=350,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,8,0,0)};
  var monthLabel=new TextBlock{Foreground=Brushes.White,FontSize=16,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,0,0,6)};calendar.Children.Add(monthLabel);
  var days=new System.Windows.Controls.Primitives.UniformGrid{Columns=7};calendar.Children.Add(days);widgetCalendar.Children.Add(calendar);
  void RefreshCalendar(){var today=DateTime.Today;monthLabel.Text=today.ToString("MMMM yyyy");days.Children.Clear();
   foreach(var name in new[]{"Su","Mo","Tu","We","Th","Fr","Sa"})days.Children.Add(new TextBlock{Text=name,Foreground=Brushes.Silver,FontSize=12,TextAlignment=TextAlignment.Center,Height=24});
   var firstDay=new DateTime(today.Year,today.Month,1);for(int i=0;i<(int)firstDay.DayOfWeek;i++)days.Children.Add(new Border());
   for(int d=1;d<=DateTime.DaysInMonth(today.Year,today.Month);d++)days.Children.Add(new Border{Height=25,Margin=new Thickness(3,1,3,1),CornerRadius=new CornerRadius(8),Background=d==today.Day?new SolidColorBrush(Color.FromRgb(65,85,110)):Brushes.Transparent,Child=new TextBlock{Text=d.ToString(),Foreground=Brushes.White,FontSize=14,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}});}
  RefreshCalendar();
  var widgetCards=new Dictionary<string,Button>();var widgetDetails=new Dictionary<string,TextBlock>();
  var widgetNames=new Dictionary<string,string>{{"clock","Clock & calendar"},{"music","Now playing"},{"gaming","PC & gaming"},{"weather","Weather"},{"controls","Control Center"},{"updates","Updates"}};
  Action<int>? navigateWidget=null;
  void ShowWidgetView(int view,bool resize=true){widgetView=view;widgetGrid.Visibility=widgetHubHeader.Visibility=view==0?Visibility.Visible:Visibility.Collapsed;widgetCalendar.Visibility=view==1?Visibility.Visible:Visibility.Collapsed;inlineEditorHost.Visibility=view==2?Visibility.Visible:Visibility.Collapsed;if(resize)widgetLayoutChanged?.Invoke();}
  void OpenCalendar(){RefreshCalendar();clockLabel.Text=DateTime.Now.ToString("h:mm tt");dateLabel.Text=DateTime.Now.ToString("dddd, MMMM d");ShowWidgetView(1);}
  void OpenWidgetHub(bool resize=true)=>ShowWidgetView(0,resize);
  widgetBack.Click+=(_,_)=>OpenWidgetHub();editorDone.Click+=(_,_)=>OpenWidgetHub();widgetManage.Click+=(_,_)=>ShowWidgetView(2);
  double WidgetHeight()=>widgetView==1?WidgetLayout.CalendarHeight:widgetView==2?WidgetLayout.EditorHeight:WidgetLayout.HubHeight(WidgetLayout.DefaultOrder.Count(id=>WidgetLayout.IsEnabled(prefs,id)),WidgetLayout.Compact(prefs));
  TextBlock Tile(string id,string value,string detail,Action action,TextBlock? bound=null){
   var body=new StackPanel{HorizontalAlignment=HorizontalAlignment.Stretch,Margin=new Thickness(10,4,10,4)};
   body.Children.Add(new TextBlock{Text=widgetNames[id],FontSize=11,FontWeight=FontWeights.SemiBold,Foreground=IslandChrome.Highlight,TextTrimming=TextTrimming.CharacterEllipsis});
   var main=new TextBlock{Text=value,FontSize=14,FontWeight=FontWeights.SemiBold,Foreground=Brushes.White,TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(0,3,0,2)};body.Children.Add(main);
   if(bound!=null)main.SetBinding(TextBlock.TextProperty,new System.Windows.Data.Binding("Text"){Source=bound});
   var detailText=new TextBlock{Text=detail,FontSize=10,Foreground=IslandChrome.Muted,TextTrimming=TextTrimming.CharacterEllipsis};body.Children.Add(detailText);widgetDetails[id]=detailText;
   var b=IslandChrome.Button(widgetNames[id],76);b.Content=body;b.Background=new LinearGradientBrush(Color.FromRgb(32,38,54),Color.FromRgb(20,24,35),70);b.HorizontalContentAlignment=HorizontalAlignment.Stretch;b.Padding=new Thickness(0);b.ToolTip=detail;b.Click+=(_,_)=>action();widgetCards.Add(id,b);return main;
  }
  var widgetClockValue=Tile("clock",DateTime.Now.ToString("h:mm tt"),"Open calendar",OpenCalendar);
  Tile("music","Spotify","Playback controls",()=>navigateWidget?.Invoke(0),song);
  var widgetGamingValue=Tile("gaming","System usage","Open live gaming dashboard",()=>navigateWidget?.Invoke(3));
  var widgetWeatherValue=Tile("weather","Not loaded","Open weather and location",()=>{ShowSection(8);OpenControlCenter();});
  Tile("controls","Settings & controls","Open app settings",()=>navigateWidget?.Invoke(2));
  Tile("updates","Beta channel","Open update settings",()=>{ShowSection(9);OpenControlCenter();});
  void RefreshWidgetHub(){widgetClockValue.Text=DateTime.Now.ToString("h:mm tt");widgetWeatherValue.Text=weatherStatus.Text.Split('\n')[0];widgetGamingValue.Text=detectedGame!=null?"Game detected":"PC performance";}
  void RenderWidgets(){widgetGrid.Children.Clear();bool compact=WidgetLayout.Compact(prefs);foreach(string id in WidgetLayout.ReadOrder(prefs)){widgetCards[id].Height=WidgetLayout.CardHeight(compact);widgetDetails[id].Visibility=compact?Visibility.Collapsed:Visibility.Visible;if(WidgetLayout.IsEnabled(prefs,id))widgetGrid.Children.Add(widgetCards[id]);}if(widgetGrid.Children.Count==0)widgetGrid.Children.Add(new TextBlock{Text="No widgets enabled. Choose Customize to add cards.",Foreground=Brushes.Silver,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(12)});widgetLayoutChanged?.Invoke();}
  RenderWidgets();
  var widgetTimer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(15)};widgetTimer.Tick+=(_,_)=>{if(widgetsPage.IsVisible){RefreshWidgetHub();clockLabel.Text=DateTime.Now.ToString("h:mm tt");dateLabel.Text=DateTime.Now.ToString("dddd, MMMM d");}};
  widgetsPage.IsVisibleChanged+=(_,_)=>{if(widgetsPage.IsVisible){RefreshWidgetHub();widgetTimer.Start();}else widgetTimer.Stop();};window.Closed+=(_,_)=>widgetTimer.Stop();
  WidgetEditor? widgetManager=null,inlineEditor=null;
  void EditWidgets(Action edit){
   var before=new Dictionary<string,bool>(prefs);edit();bool saved=SavePrefs();
   if(!saved){prefs.Clear();foreach(var pair in before)prefs[pair.Key]=pair.Value;}
   RenderWidgets();var status=saved?null:"Could not save changes; previous layout restored.";widgetManager?.Refresh(prefs,status);inlineEditor?.Refresh(prefs,status);
  }
  WidgetEditor NewWidgetEditor()=>new(widgetNames,(id,enabled)=>EditWidgets(()=>prefs[WidgetLayout.EnabledKey(id)]=enabled),
   (id,dir)=>EditWidgets(()=>WidgetLayout.Move(prefs,id,dir)),compact=>EditWidgets(()=>prefs[WidgetLayout.CompactKey]=compact),()=>EditWidgets(()=>WidgetLayout.Reset(prefs)));
  widgetManager=NewWidgetEditor();inlineEditor=NewWidgetEditor();inlineEditorHost.Children.Add(inlineEditor);widgetManager.Refresh(prefs);inlineEditor.Refresh(prefs);
  var gamingPage=new GamingDashboard{Visibility=Visibility.Collapsed};
  var gamingState=gamingPage.Game;var gamingSensors=gamingPage.Temperature;
  var gamingRam=gamingPage["FREE RAM"];var gamingUsed=gamingPage["RAM LOAD"];var gamingMode=gamingPage["PROFILE"];
  var gamingLoad=gamingPage["CPU LOAD"];var gamingFps=gamingPage["PRESENT FPS"];var gamingCpu=gamingPage["CPU TEMP"];var gamingGpu=gamingPage["GPU TEMP"];
  var gpuLoadCard=gamingPage["GPU ENGINE"];var vramCard=gamingPage["VRAM USED"];var sharedGpuCard=gamingPage["SHARED GPU RAM"];
  gamingFps.Text="Waiting…";
  using var cpuAccess=new SensorAccessSession();
  stopSensorForUpdate=()=>cpuAccess.StopAndWaitAsync();
  bool mainElevated=SensorAccessSession.IsElevated();
  bool gamingSensorBusy=false,temperatureSetup=false,temperaturePermission=false;DateTime nextGamingSensor=DateTime.MinValue;
  var lastCpu=TemperatureSensorEngine.Waiting();var lastGpu=TemperatureSensorEngine.Waiting();
  bool TemperatureEnabled()=>gamingSensors.IsChecked==true&&!manualSafeMode&&Enabled("resourceMonitor");
  bool CanReadTemperature()=>gamingPage.IsVisible&&TemperatureEnabled();
  BetaDiagnostics.Check TemperatureCheck(TemperatureSensorEngine.Reading reading)=>reading.Celsius!=null?BetaDiagnostics.Check.Available:
   reading.DriverSetup?BetaDiagnostics.Check.NeedsDriver:reading.Display switch{"Off" or "Paused"=>BetaDiagnostics.Check.Paused,"Scanning…"=>BetaDiagnostics.Check.Waiting,"Access denied"=>BetaDiagnostics.Check.NeedsPermission,_=>BetaDiagnostics.Check.NoReading};
  SmartHealthMonitor.Reading HealthReading(BetaDiagnostics.Check check)=>check switch {
   BetaDiagnostics.Check.Available=>SmartHealthMonitor.Reading.Available,
   BetaDiagnostics.Check.NoReading=>SmartHealthMonitor.Reading.Missing,
   _=>SmartHealthMonitor.Reading.Inactive
  };
  void ShowTemperatures(TemperatureSensorEngine.Reading cpu,TemperatureSensorEngine.Reading gpu){
   smartHealth.ObserveSensor(SmartHealthMonitor.Sensor.CpuTemperature,HealthReading(TemperatureCheck(cpu)));
   smartHealth.ObserveSensor(SmartHealthMonitor.Sensor.GpuTemperature,HealthReading(TemperatureCheck(gpu)));
   betaDiagnostics.SetFeature(BetaDiagnostics.Feature.CpuTemperature,TemperatureCheck(cpu));betaDiagnostics.SetFeature(BetaDiagnostics.Feature.GpuTemperature,TemperatureCheck(gpu));
   lastCpu=cpu;lastGpu=gpu;temperatureSetup=cpu.DriverSetup;
   temperaturePermission=!mainElevated&&!temperatureSetup&&!cpuAccess.Connected&&!cpuAccess.Starting&&cpu.Celsius==null&&cpu.Display is ("No reading" or "Access denied" or "Unavailable");
   gamingCpu.Text=temperaturePermission?"Allow access":cpu.Display;gamingGpu.Text=gpu.Display;
   gamingCpu.ToolTip=cpu.Detail+(temperatureSetup?" Click this reading for setup.":temperaturePermission?" Click to request Windows permission for the read-only CPU sensor helper. "+cpuAccess.Status:"");gamingGpu.ToolTip=gpu.Detail;
   gamingCpu.Cursor=temperatureSetup||temperaturePermission?System.Windows.Input.Cursors.Hand:System.Windows.Input.Cursors.Arrow;gamingCpu.TextDecorations=temperatureSetup||temperaturePermission?TextDecorations.Underline:null;
  }
  bool driverSetupBusy=false;
  gamingCpu.MouseLeftButtonUp+=async (_,_)=>{
   if(temperatureSetup){await SetupPawnIo();return;}
   if(!temperaturePermission||!CanReadTemperature()||cpuAccess.Starting)return;
   if(hardwareConsentBusy)return;hardwareConsentBusy=true;temperaturePermission=false;gamingCpu.Text="Connecting…";gamingCpu.ToolTip="Approve the Windows prompt for the CPU temperature helper only.";
   bool connected=false;try{connected=await cpuAccess.StartAsync();}finally{hardwareConsentBusy=false;}
   if(!TemperatureEnabled()){cpuAccess.Stop();return;}
   if(connected){nextGamingSensor=DateTime.MinValue;RefreshGamingSensors();}
   else ShowTemperatures(lastCpu,lastGpu);
  };
  async System.Threading.Tasks.Task SetupPawnIo(){
   if(driverSetupBusy||hardwareConsentBusy||manualSafeMode)return;
   hardwareConsentBusy=true;
   if(MessageBox.Show("Download PawnIO 2.2.0 from the official publisher and verify its Windows signature? Setup will ask for administrator approval. Select the signed official edition only; keep Windows security enabled.","Optional CPU temperature driver",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes){hardwareConsentBusy=false;return;}
   driverSetupBusy=true;installDriver.IsEnabled=false;
   try{driverFeedback.Text=await PawnIoSetup.InstallAsync(message=>{driverFeedback.Text=message;gamingCpu.ToolTip=message;});gamingCpu.ToolTip=driverFeedback.Text;await CheckAccess();}
   finally{driverSetupBusy=false;hardwareConsentBusy=false;installDriver.IsEnabled=true;}
   nextGamingSensor=DateTime.MinValue;RefreshGamingSensors(true);
  }
  installDriver.Click+=async (_,_)=>await SetupPawnIo();
  var temperatureHelp=new Button{Content="CPU temperature driver help",Width=220,Margin=new Thickness(0,4,0,4)};Round(temperatureHelp);hardware.Children.Add(temperatureHelp);
  hardware.Children.Add(new TextBlock{Text="Temperature readings use LibreHardwareMonitor 0.9.6 (MPL-2.0). A signed PawnIO driver may be needed. When CPU readings fail, click Allow access on the Gaming card to approve a temporary read-only CPU helper. Use the verified driver setup in Permissions if required. Windows security settings are never changed.",Foreground=Brushes.Silver,FontSize=12,TextWrapping=TextWrapping.Wrap});
  temperatureHelp.Click+=(_,_)=>{try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(TemperatureSensorEngine.DriverUrl){UseShellExecute=true});}catch{temperatureHelp.ToolTip=TemperatureSensorEngine.DriverUrl;}};
  async void RefreshGamingSensors(bool setupRecheck=false){
   if((!gamingPage.IsVisible&&!setupRecheck)||driverSetupBusy)return;
   if(gamingSensors.IsChecked!=true){ShowTemperatures(TemperatureSensorEngine.Off(),TemperatureSensorEngine.Off());return;}
   if(!TemperatureEnabled()){ShowTemperatures(TemperatureSensorEngine.Paused(),TemperatureSensorEngine.Paused());nextGamingSensor=DateTime.MinValue;return;}
   if(gamingSensorBusy||cpuAccess.Starting||DateTime.UtcNow<nextGamingSensor||!moduleRecovery.Begin(RecoveryModule.Temperature,autoModuleRecovery))return;gamingSensorBusy=true;nextGamingSensor=DateTime.UtcNow.AddSeconds(30);
   if(gamingCpu.Text=="Off"||gamingCpu.Text=="Paused"||gamingCpu.Text=="—")ShowTemperatures(TemperatureSensorEngine.Waiting(),TemperatureSensorEngine.Waiting());
   try{
    TemperatureSensorEngine.Snapshot snapshot;
    if(cpuAccess.Connected){
     var cpuTask=cpuAccess.ReadAsync();var localTask=System.Threading.Tasks.Task.Run(TemperatureSensorEngine.Read);
     await System.Threading.Tasks.Task.WhenAll(cpuTask,localTask);var cpu=await cpuTask;var local=await localTask;
     snapshot=new(cpu??local.Cpu,local.Gpu);
    }else snapshot=await System.Threading.Tasks.Task.Run(TemperatureSensorEngine.Read);
    if(CanReadTemperature()||setupRecheck&&TemperatureEnabled())ShowTemperatures(snapshot.Cpu,snapshot.Gpu);
    if(snapshot.Cpu.Display=="Unavailable"||snapshot.Gpu.Display=="Unavailable")moduleRecovery.Failure(RecoveryModule.Temperature,new InvalidOperationException("Temperature probe unavailable"));
    else moduleRecovery.Success(RecoveryModule.Temperature,"Temperature probe completed");
   }catch(Exception ex){moduleRecovery.Failure(RecoveryModule.Temperature,ex);if(CanReadTemperature()){var unavailable=TemperatureSensorEngine.Unavailable();ShowTemperatures(unavailable.Cpu,unavailable.Gpu);}}
   finally{gamingSensorBusy=false;moduleRecovery.End(RecoveryModule.Temperature);}
  }
  gamingPage.BindTemperaturePreference(prefs,SavePrefs,enabled=>{nextGamingSensor=DateTime.MinValue;if(enabled)RefreshGamingSensors();else{cpuAccess.Stop();ShowTemperatures(TemperatureSensorEngine.Off(),TemperatureSensorEngine.Off());}});
  if(gamingSensors.IsChecked!=true)ShowTemperatures(TemperatureSensorEngine.Off(),TemperatureSensorEngine.Off());
  var sensorGuard=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
  sensorGuard.Tick+=(_,_)=>{if(!TemperatureEnabled()&&(cpuAccess.Connected||cpuAccess.Starting))cpuAccess.Stop();};
  sensorGuard.Start();window.Closed+=(_,_)=>{sensorGuard.Stop();cpuAccess.Stop();};
  using var nativeFrames=new NativeFrameCapture();
  using var fpsAccess=new FpsAccessSession();
  stopSensorForUpdate=async()=>await cpuAccess.StopAndWaitAsync()&&await fpsAccess.WaitAsync();
  bool fpsHelperReading=false,fpsPermission=false;
  gamingFps.MouseLeftButtonUp+=async (_,_)=>{
   if(hardwareConsentBusy||!fpsPermission||fpsAccess.Starting||detectedGame is not GameTarget target||!gamingPage.IsVisible)return;
   hardwareConsentBusy=true;fpsPermission=false;gamingFps.Text="Connecting…";nativeFrames.SetTarget(null);
   bool started=false;try{started=await fpsAccess.StartAsync(target);}finally{hardwareConsentBusy=false;}if(!gamingPage.IsVisible||detectedGame?.Pid!=target.Pid||manualSafeMode||!Enabled("nativeFps"))fpsAccess.Stop();
   if(!started)gamingFps.ToolTip=fpsAccess.Status;RefreshNativeFps();
  };
  async void RefreshNativeFps(){
   bool allowed=gamingPage.IsVisible&&!manualSafeMode&&Enabled("resourceMonitor")&&Enabled("nativeFps");
   if((fpsAccess.Connected||fpsAccess.Starting)&&(!allowed||fpsAccess.Target!=detectedGame?.Pid))fpsAccess.Stop();
   nativeFrames.SetTarget(allowed&&!fpsAccess.Connected&&!fpsAccess.Starting?detectedGame?.Pid:null);
   if(!gamingPage.IsVisible)return;
   if(!allowed){betaDiagnostics.SetFeature(BetaDiagnostics.Feature.PresentFps,BetaDiagnostics.Check.Paused);gamingFps.Text="Paused";gamingFps.ToolTip="DirectX FPS capture is paused by resource monitoring, safe mode or your FPS setting.";return;}
   if(detectedGame==null){betaDiagnostics.SetFeature(BetaDiagnostics.Feature.PresentFps,BetaDiagnostics.Check.Waiting);gamingFps.Text="No game";gamingFps.ToolTip="Launch a supported DirectX game to capture presented frame submissions.";return;}
   if(fpsAccess.Starting)return;
   if(fpsAccess.Connected&&fpsHelperReading)return;
   var frame=nativeFrames.Read();int? readingPid=detectedGame?.Pid;
   if(fpsAccess.Connected){fpsHelperReading=true;try{frame=await fpsAccess.ReadAsync()??new NativeFrameCapture.Reading(null,null,"ETW access denied");}finally{fpsHelperReading=false;}if(!gamingPage.IsVisible||!Enabled("nativeFps")||manualSafeMode||detectedGame?.Pid!=readingPid)return;}
   fpsPermission=frame.Status=="ETW access denied"&&!mainElevated&&!fpsAccess.Connected;
   gamingFps.Cursor=fpsPermission?System.Windows.Input.Cursors.Hand:System.Windows.Input.Cursors.Arrow;gamingFps.TextDecorations=fpsPermission?TextDecorations.Underline:null;
   if(frame.Fps is double fps&&frame.FrameMs is double ms){
    betaDiagnostics.SetFeature(BetaDiagnostics.Feature.PresentFps,BetaDiagnostics.Check.Available);gamingFps.Text=$"{fps:0}";gamingFps.ToolTip=$"DirectX presented FPS · {ms:0.00} ms between successful frame submissions. Not display-refresh FPS.";return;
   }
   betaDiagnostics.SetFeature(BetaDiagnostics.Feature.PresentFps,frame.Status=="ETW access denied"?BetaDiagnostics.Check.NeedsPermission:frame.Status is "No DirectX frames" or "Frame capture unavailable" or "Trace ended"?BetaDiagnostics.Check.NoReading:BetaDiagnostics.Check.Waiting);
   gamingFps.Text=frame.Status switch{"ETW access denied"=>fpsPermission?"Allow access":"Access denied","No DirectX frames"=>"No frames","Frame capture unavailable"=>"Unavailable","Trace ended"=>"Unavailable",_=>"Waiting…"};
   gamingFps.ToolTip=frame.Status=="ETW access denied"?"Windows denied event tracing. Click Allow access to approve a temporary read-only FPS helper for this detected game. Eclipse will not elevate its main window or change Windows security.":frame.Status+" · DirectX capture only; other rendering paths may not emit supported events.";
  }
  gameCaptureChanged=RefreshNativeFps;
  var gamingRefresh=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
  void RefreshGaming(){if(!gamingPage.IsVisible)return;gamingState.Text=detectedGame is GameTarget target?GameDisplayName(target):gameRunning?"Detection unavailable":"Ready to play";gamingMode.Text=GamingReduced()?"Reduced load":"Normal";try{var mem=EclipseSensorEngine.Read();gamingRam.Text=mem.FreeRamGb is double free?$"{free:0.0} GB":"—";gamingUsed.Text=mem.RamPercent is double ram?$"{ram:0}%":"—";gamingLoad.Text=mem.CpuPercent is double cpu?$"{cpu:0}%":"—";}catch{gamingRam.Text="Unavailable";}}
  bool gpuCounterBusy=false;DateTime nextGpuCounter=DateTime.MinValue;
  async void RefreshGpuCounters(){if(!gamingPage.IsVisible)return;if(manualSafeMode||!Enabled("resourceMonitor")){betaDiagnostics.SetFeature(BetaDiagnostics.Feature.GpuCounters,BetaDiagnostics.Check.Paused);smartHealth.ObserveSensor(SmartHealthMonitor.Sensor.GpuCounters,SmartHealthMonitor.Reading.Inactive);return;}if(gpuCounterBusy||DateTime.UtcNow<nextGpuCounter||!moduleRecovery.Begin(RecoveryModule.Gpu,autoModuleRecovery))return;gpuCounterBusy=true;nextGpuCounter=DateTime.UtcNow.AddSeconds(GamingReduced()?20:10);try{var reading=await System.Threading.Tasks.Task.Run(GpuInventorySensors.Read);betaDiagnostics.SetFeature(BetaDiagnostics.Feature.GpuCounters,reading.BusiestEnginePercent!=null||reading.DedicatedGb!=null||reading.SharedGb!=null?BetaDiagnostics.Check.Available:BetaDiagnostics.Check.NoReading);if(gamingPage.IsVisible&&!manualSafeMode&&Enabled("resourceMonitor"))smartHealth.ObserveSensor(SmartHealthMonitor.Sensor.GpuCounters,reading.BusiestEnginePercent!=null||reading.DedicatedGb!=null||reading.SharedGb!=null?SmartHealthMonitor.Reading.Available:SmartHealthMonitor.Reading.Missing);moduleRecovery.Success(RecoveryModule.Gpu,reading.BusiestEnginePercent!=null?"GPU counters read":"No supported GPU engine counter");if(gamingPage.IsVisible&&!manualSafeMode){gpuLoadCard.Text=reading.BusiestEnginePercent is double load?$"{load:0}%":"—";vramCard.Text=reading.DedicatedGb is double gb?$"{gb:0.0} GB":"—";sharedGpuCard.Text=reading.SharedGb is double shared?$"{shared:0.0} GB":"—";}}catch(Exception ex){moduleRecovery.Failure(RecoveryModule.Gpu,ex);if(gamingPage.IsVisible&&!manualSafeMode&&Enabled("resourceMonitor"))smartHealth.ObserveSensor(SmartHealthMonitor.Sensor.GpuCounters,SmartHealthMonitor.Reading.Missing);betaDiagnostics.SetFeature(BetaDiagnostics.Feature.GpuCounters,BetaDiagnostics.Check.NoReading);gpuLoadCard.Text=vramCard.Text=sharedGpuCard.Text="—";}finally{gpuCounterBusy=false;moduleRecovery.End(RecoveryModule.Gpu);}}
  gamingRefresh.Tick+=(_,_)=>{RefreshGaming();RefreshGamingSensors();RefreshGpuCounters();RefreshNativeFps();};
  gamingPage.IsVisibleChanged+=(_,_)=>{if(gamingPage.IsVisible){RefreshGaming();RefreshGpuCounters();RefreshGamingSensors();RefreshNativeFps();gamingRefresh.Start();if(detectedGame==null)_=ScanGame();}else{gamingRefresh.Stop();smartHealth.ResetSensors();nativeFrames.SetTarget(null);fpsAccess.Stop();}};
  window.Closed+=(_,_)=>{gamingRefresh.Stop();nativeFrames.Dispose();fpsAccess.Stop();};
  int selectedTab=0;Action<int>? resizeTab=null,revealTab=null;
  var quickPage=new IslandQuickControls{Visibility=Visibility.Collapsed};
  var dockPins=new DockPins(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(prefPath)!,"dock-pins.json"));
  var launcherPage=IslandChrome.Tools();
  var launcherTitle=IslandChrome.Label("Pinned apps",14);launcherTitle.Margin=new Thickness(3,5,3,0);launcherPage.Children.Add(launcherTitle);
  var launcherStatus=IslandChrome.Label("Right-click to edit or reorder. Arrows switch shortcut pages.",11,IslandChrome.Muted);
  var launcherStrip=new DockPinStrip(dockPins,message=>launcherStatus.Text=message);launcherPage.Children.Add(launcherStrip);launcherPage.Children.Add(launcherStatus);window.Closed+=(_,_)=>launcherStrip.Detach();
  var toolsPage=new IslandWorkspace(launcherPage){Visibility=Visibility.Collapsed};window.Closed+=(_,_)=>toolsPage.Dispose();
  var tabButtons=new Button[6];
  void SelectTab(int index){
   selectedTab=index;var music=index==0?Visibility.Visible:Visibility.Collapsed;
   trackRow.Visibility=expandedBars.Visibility=timeline.Visibility=mediaPanel.Visibility=volumeRow.Visibility=music;
   settingsPage.Visibility=index==2?Visibility.Visible:Visibility.Collapsed;
   widgetsPage.Visibility=index==1?Visibility.Visible:Visibility.Collapsed;gamingPage.Visibility=index==3?Visibility.Visible:Visibility.Collapsed;
   quickPage.Visibility=index==4?Visibility.Visible:Visibility.Collapsed;toolsPage.Visibility=index==5?Visibility.Visible:Visibility.Collapsed;
   if(index==1){OpenWidgetHub(false);RefreshWidgetHub();}clockLabel.Text=DateTime.Now.ToString("h:mm tt");dateLabel.Text=DateTime.Now.ToString("dddd, MMMM d");
   for(int i=0;i<tabButtons.Length;i++)if(tabButtons[i]!=null)IslandChrome.Select(tabButtons[i],i==index);resizeTab?.Invoke(index);revealTab?.Invoke(index);
  }
  void NavigateIsland(int index){if(index==2){ShowSection(0);OpenControlCenter();}else SelectTab(index);}
  navigateWidget=NavigateIsland;
  foreach(var (index,title,glyph) in new[]{(0,"Music","♫"),(1,"Widgets","▦"),(4,"Quick","◫"),(3,"Gaming","◇"),(5,"Tools","＋"),(2,"Settings","⚙")}){
   var b=IslandChrome.Tab(title,glyph);tabButtons[index]=b;b.Click+=(_,_)=>NavigateIsland(index);tabs.Children.Add(b);
  }
  var content=new StackPanel { VerticalAlignment=VerticalAlignment.Top }; content.Children.Add(panel);var dragHeader=new Grid{Background=Brushes.Transparent,HorizontalAlignment=HorizontalAlignment.Stretch,Visibility=Visibility.Collapsed};dragHeader.Children.Add(tabs);content.Children.Add(dragHeader); var musicHeader=new Grid{Margin=new Thickness(10,0,10,0)};musicHeader.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});musicHeader.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});musicHeader.Children.Add(trackRow);Grid.SetColumn(mediaPanel,1);musicHeader.Children.Add(mediaPanel);content.Children.Add(musicHeader);content.Children.Add(expandedBars);expandedBars.Visibility=Visibility.Collapsed;content.Children.Add(timeline); trackRow.Visibility=timeline.Visibility=Visibility.Collapsed; content.Children.Add(volumeRow); volumeRow.Visibility=Visibility.Collapsed;
  mediaPanel.Visibility=Visibility.Collapsed;content.Children.Add(widgetsPage);content.Children.Add(settingsPage);content.Children.Add(gamingPage);content.Children.Add(quickPage);content.Children.Add(toolsPage);
  var bubble=new Border { Width=IslandChrome.CompactWidth, Height=40, HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Top, Background=new SolidColorBrush(Color.FromRgb(8,8,10)), CornerRadius=new CornerRadius(24), Child=content, ClipToBounds=true };
  var glassStyle=new IslandGlass(accent.Color);
  var glass=glassStyle.Surface;var flatRim=new SolidColorBrush(Color.FromRgb(52,55,68));
  bubble.Background=glass;bubble.BorderBrush=glassStyle.Rim;bubble.BorderThickness=new Thickness(1);
  var root=new Grid(); root.Children.Add(bubble); window.Content=root;
  var positionPath=System.IO.Path.Combine(System.IO.Path.GetDirectoryName(prefPath)!,"position.json");
  void SavePosition(){try{System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(positionPath)!);System.IO.File.WriteAllText(positionPath,System.Text.Json.JsonSerializer.Serialize(new[]{window.Left+(window.Width-740)/2,window.Top}));}catch{}}
  try{var pos=System.Text.Json.JsonSerializer.Deserialize<double[]>(System.IO.File.ReadAllText(positionPath));if(pos!=null&&pos.Length==2&&double.IsFinite(pos[0])&&double.IsFinite(pos[1])&&pos[0]+window.Width/2>=SystemParameters.VirtualScreenLeft&&pos[0]+window.Width/2<SystemParameters.VirtualScreenLeft+SystemParameters.VirtualScreenWidth&&pos[1]>=SystemParameters.VirtualScreenTop&&pos[1]<SystemParameters.VirtualScreenTop+SystemParameters.VirtualScreenHeight-48){window.Left=pos[0];window.Top=pos[1];}}catch{}
  var grip=new TextBlock{Text="⠿",Foreground=Brushes.Silver,FontSize=20,Width=28,TextAlignment=TextAlignment.Center,Cursor=System.Windows.Input.Cursors.SizeAll,ToolTip="Drag Eclipse to another position or monitor"};
  panel.Children.Insert(0,grip);grip.Width=18;grip.Opacity=0;panel.Width=242;panel.MouseEnter+=(_,_)=>grip.Opacity=1;panel.MouseLeave+=(_,_)=>grip.Opacity=0;
  var resetPosition=new Button{Content="Reset position",Margin=new Thickness(4)};Round(resetPosition);resetPosition.Width=140;resetPosition.Click+=(_,_)=>{var work=SystemParameters.WorkArea;window.Left=work.Left+(work.Width-window.Width)/2;window.Top=work.Top+8;SavePosition();};generalSection.Children.Add(resetPosition);
  if(!prefs.ContainsKey("snapPosition"))prefs["snapPosition"]=true;
  var snapOption=new CheckBox{Content="Snap to monitor center and edges",Foreground=Brushes.White,IsChecked=Enabled("snapPosition")};generalSection.Children.Add(snapOption);snapOption.Click+=(_,_)=>{prefs["snapPosition"]=snapOption.IsChecked==true;SavePrefs();};
  void SnapPosition(){if(!Enabled("snapPosition"))return;var dpi=VisualTreeHelper.GetDpi(window);var screen=Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(window).Handle);var area=screen.WorkingArea;double left=area.Left/dpi.DpiScaleX,right=area.Right/dpi.DpiScaleX,top=area.Top/dpi.DpiScaleY;double center=(left+right-window.Width)/2;if(Math.Abs(window.Left-center)<24)window.Left=center;else if(Math.Abs(window.Left-left)<24)window.Left=left;else if(Math.Abs(window.Left+window.Width-right)<24)window.Left=right-window.Width;if(Math.Abs(window.Top-top)<24)window.Top=top+8;}
  Point? preGamePosition=null;bool gameMonitorOverride=false;
  Point dragOrigin=new Point();double dragLeft=0,dragTop=0;bool draggingIsland=false;
  foreach(var handle in new FrameworkElement[]{grip,dragHeader}){
   handle.PreviewMouseLeftButtonDown+=(_,e)=>{if(!Enabled("allowDrag"))return;for(var source=e.OriginalSource as DependencyObject;source!=null&&source!=handle;source=source is Visual?VisualTreeHelper.GetParent(source):LogicalTreeHelper.GetParent(source)){if(source is System.Windows.Controls.Primitives.ButtonBase)return;}dragOrigin=window.PointToScreen(e.GetPosition(window));dragLeft=window.Left;dragTop=window.Top;draggingIsland=true;if(detectedGame!=null){preGamePosition=null;gameMonitorOverride=true;}handle.CaptureMouse();e.Handled=true;};
   handle.MouseMove+=(_,e)=>{if(!draggingIsland||!handle.IsMouseCaptured||e.LeftButton!=System.Windows.Input.MouseButtonState.Pressed)return;var p=window.PointToScreen(e.GetPosition(window));var dpi=VisualTreeHelper.GetDpi(window);window.Left=dragLeft+(p.X-dragOrigin.X)/dpi.DpiScaleX;window.Top=dragTop+(p.Y-dragOrigin.Y)/dpi.DpiScaleY;};
   handle.MouseLeftButtonUp+=(_,e)=>{if(!draggingIsland)return;draggingIsland=false;handle.ReleaseMouseCapture();SnapPosition();SavePosition();e.Handled=true;};
   handle.LostMouseCapture+=(_,_)=>{if(draggingIsland){draggingIsland=false;SavePosition();}};
  }
  var dragOption=new CheckBox{Content="Allow mouse dragging",Foreground=Brushes.White,IsChecked=Enabled("allowDrag"),Margin=new Thickness(4)};
  dragOption.Click+=(_,_)=>{prefs["allowDrag"]=dragOption.IsChecked==true;SavePrefs();};generalSection.Children.Insert(0,dragOption);
  bool isExpanded=false;
  void ResizeSettingsWindow(bool settings){
   double desiredWidth=settings?Math.Max(740,settingsWidth+16):740,desiredHeight=settings?Math.Max(410,settingsHeight+12):410;
   if(Math.Abs(window.Width-desiredWidth)>1){double delta=(desiredWidth-window.Width)/2;window.Width=desiredWidth;window.Left-=delta;}
   window.Height=desiredHeight;
  }
  int stabilityStage=0;
  int MotionMs(bool closing=false)=>IslandMotion.Duration(Enabled("islandMotion"),SystemParameters.ClientAreaAnimation,manualSafeMode,stabilityStage,GamingReduced()||batteryReduced||profile==0,closing);
  void ApplyIslandSurface(){
   bool showGlass=Enabled("glass")&&!manualSafeMode&&stabilityStage<2&&!(isExpanded&&selectedTab==2);
   if(showGlass)glassStyle.Update(accent.Color,Enabled("islandRichGlass"),MotionMs()>100);
   Brush desired=isExpanded&&selectedTab==2?settingsSurface:showGlass?glass:Brushes.Black;
   if(bubble.Background!=desired)bubble.Background=desired;
   var rim=showGlass?glassStyle.Rim:flatRim;if(bubble.BorderBrush!=rim)bubble.BorderBrush=rim;
  }
  var settleWindowTimer=new System.Windows.Threading.DispatcherTimer();double settleHeight=410;
  settleWindowTimer.Tick+=(_,_)=>{settleWindowTimer.Stop();window.Height=settleHeight;};
  window.Closed+=(_,_)=>settleWindowTimer.Stop();
  void ResizeIsland(double w,double h,bool settings,int ms){
   // Keep the backing window large enough throughout a collapse, then release
   // excess height after the last transition. Rapid retargets replace the timer.
   double previousHeight=window.Height;settleWindowTimer.Stop();ResizeSettingsWindow(settings);
   settleHeight=Math.Max(window.Height,h+12);
   window.Height=ms>0?Math.Max(previousHeight,settleHeight):settleHeight;
   IslandMotion.Size(bubble,w,h,ms);
   if(ms>0&&window.Height>settleHeight){settleWindowTimer.Interval=TimeSpan.FromMilliseconds(ms+25);settleWindowTimer.Start();}
  }
  resizeTab=index=>{
   if(!isExpanded)return;ApplyIslandSurface();
   double h=index==0?222:index==1?WidgetHeight():index==3?GamingDashboard.ExpandedHeight:index==4?324:index==5?IslandWorkspace.ExpandedHeight:settingsHeight;
   double w=index==3?Math.Max(GamingDashboard.ExpandedWidth,IslandChrome.Width):index==2?settingsWidth:IslandChrome.Width;
   bubble.CornerRadius=new CornerRadius(12,12,22,22);ResizeIsland(w,h,index==2,MotionMs());
  };
  widgetLayoutChanged=()=>{if(isExpanded&&selectedTab==1)resizeTab(1);};
  revealTab=index=>{
   int ms=MotionMs();
   if(index==0){foreach(UIElement section in new UIElement[]{musicHeader,expandedBars,timeline,volumeRow})IslandMotion.Reveal(section,ms);}
   else IslandMotion.Reveal(index==1?widgetsPage:index==2?settingsPage:index==3?gamingPage:index==4?quickPage:toolsPage,ms);
  };
  var visualClock=System.Diagnostics.Stopwatch.StartNew();
  double lastFrame=0;
  var componentTimer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(5)};
  bool componentBusy=false;long nextComponentRead=0;
  bool ComponentVisible()=>inventoryPanel.IsVisible&&Window.GetWindow(inventoryPanel) is Window owner&&owner.WindowState!=WindowState.Minimized;
  bool ComponentPaused()=>manualSafeMode||!Enabled("resourceMonitor");
  bool ComponentReduced()=>profile==0||batteryReduced||(GamingReduced())||(Enabled("smartPerformance")&&(resourcePressure||smartHealth.ResourcePressure));
  string ComponentPercent(double? value)=>value is double v?$"{v:0}%":"—";
  string ComponentGb(double? value)=>value is double v?$"{v:0.0} GB":"—";
  async System.Threading.Tasks.Task RefreshComponents(bool manual=false){
   if(!ComponentVisible()||componentBusy)return;
   if(ComponentPaused()){componentStatus.Text=manualSafeMode?"Safe mode: component monitoring paused.":"Component monitoring disabled.";adapterText.Text=coreText.Text=driveText.Text="Paused";nextComponentRead=0;return;}
   if((!manual&&Environment.TickCount64<nextComponentRead)||!moduleRecovery.Begin(RecoveryModule.Components,autoModuleRecovery&&!manual))return;
   bool reduced=ComponentReduced();componentBusy=true;adapterButton.IsEnabled=false;
   componentStatus.Text="Reading local Windows counters…";
   try{
    var reading=await System.Threading.Tasks.Task.Run(()=>ComponentSensorEngine.Read(reduced&&!manual));
    moduleRecovery.Success(RecoveryModule.Components,"Component probe completed");
    if(!ComponentVisible()||ComponentPaused())return;
    adapterText.Text=reading.Gpus.Count==0?"GPU counters unavailable.":string.Join("\n\n",System.Linq.Enumerable.Select(reading.Gpus,a=>$"{a.Id}\nPeak engine: {ComponentPercent(a.EnginePercent)} · Dedicated: {ComponentGb(a.DedicatedGb)} · Shared: {ComponentGb(a.SharedGb)}"));
    coreText.Text=reading.Processors.Count==0?"Per-processor counters unavailable.":string.Join("\n",System.Linq.Enumerable.Select(System.Linq.Enumerable.Chunk(reading.Processors,2),pair=>string.Join("     ·     ",System.Linq.Enumerable.Select(pair,c=>$"G{c.Group} / CPU {c.LogicalProcessor}: {ComponentPercent(c.UsagePercent)}"))));
    driveText.Text=reading.Drives.Count==0?"Physical disk counters unavailable.":string.Join("\n\n",System.Linq.Enumerable.Select(reading.Drives,d=>$"Disk {d.Name}\nActive: {ComponentPercent(d.ActivityPercent)} · Read: {ComponentSensorEngine.FormatRate(d.ReadBytesPerSecond)} · Write: {ComponentSensorEngine.FormatRate(d.WriteBytesPerSecond)}"));
    componentStatus.Text=$"Last reading: {reading.SampledAt.ToLocalTime():h:mm:ss tt} · "+(reduced?"Reduced refresh (30s)":"Refresh (10s)");
   }catch(Exception ex){moduleRecovery.Failure(RecoveryModule.Components,ex);if(ComponentVisible()&&!ComponentPaused()){componentStatus.Text="Component readings unavailable.";adapterText.Text=coreText.Text=driveText.Text="Unavailable";}}
   finally{componentBusy=false;moduleRecovery.End(RecoveryModule.Components);adapterButton.IsEnabled=true;nextComponentRead=Environment.TickCount64+(ComponentReduced()?30000:10000);}
  }
  adapterButton.Click+=async (_,_)=>await RefreshComponents(true);
  componentTimer.Tick+=async (_,_)=>await RefreshComponents();
  inventoryPanel.IsVisibleChanged+=async (_,_)=>{if(inventoryPanel.IsVisible){nextComponentRead=0;componentTimer.Start();await RefreshComponents();}else componentTimer.Stop();};
  window.Closed+=(_,_)=>componentTimer.Stop();
  hardware.Children.Insert(3,new CaptureTelemetryPanel(()=>manualSafeMode,()=>GamingReduced()));
  var gpuStatus=new TextBlock{Text="GPU temperature: not checked",Foreground=Brushes.Silver,TextWrapping=TextWrapping.Wrap};hardware.Children.Add(new Border{CornerRadius=new CornerRadius(12),Background=new SolidColorBrush(Color.FromRgb(32,32,40)),Padding=new Thickness(12),Margin=new Thickness(0,8,0,8),Child=gpuStatus});
  if(!prefs.ContainsKey("liveGpu"))prefs["liveGpu"]=false;
  Option("liveGpu","Live NVIDIA GPU monitoring",hardware);
  var gpuCheck=new Button{Content="Read NVIDIA GPU sensors",Width=220,Margin=new Thickness(0,4,0,4)};Round(gpuCheck);hardware.Children.Add(gpuCheck);
  gpuCheck.Click+=async (_,_)=>{if(!gpuCheck.IsEnabled)return;gpuCheck.IsEnabled=false;gpuStatus.Text="Reading GPU sensors…";try{gpuStatus.Text=await System.Threading.Tasks.Task.Run(async ()=>{var exe=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"nvidia-smi.exe");if(!System.IO.File.Exists(exe))exe=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"NVIDIA Corporation","NVSMI","nvidia-smi.exe");if(!System.IO.File.Exists(exe))return "NVIDIA sensor utility unavailable.";using var proc=new System.Diagnostics.Process{StartInfo=new System.Diagnostics.ProcessStartInfo(exe,"--query-gpu=name,temperature.gpu,utilization.gpu --format=csv,noheader,nounits"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true}};proc.Start();var output=proc.StandardOutput.ReadToEndAsync();using var timeout=new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(5));try{await proc.WaitForExitAsync(timeout.Token);}catch{try{proc.Kill();}catch{}return "GPU sensor query timed out.";}if(proc.ExitCode!=0)return "GPU sensor query failed.";var readings=new System.Collections.Generic.List<string>();foreach(var line in (await output).Trim().Split('\n')){var fields=line.Trim().Split(',');if(fields.Length==3)readings.Add(fields[0].Trim()+"\nTemperature: "+fields[1].Trim()+" °C\nGPU usage: "+fields[2].Trim()+"%");}return readings.Count>0?string.Join("\n\n",readings):"GPU readings unavailable.";});}catch{gpuStatus.Text="GPU sensors unavailable.";}finally{gpuStatus.Text+="\nLast checked: "+DateTime.Now.ToString("h:mm:ss tt");gpuCheck.IsEnabled=true;}};
  var gpuTimer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(10)};
  var gpuRefresh=new ComboBox{Margin=new Thickness(0,4,0,4)};
  foreach(int seconds in new[]{3,5,10,30})gpuRefresh.Items.Add(seconds);
  gpuRefresh.SelectedItem=10;hardware.Children.Add(new TextBlock{Text="GPU refresh interval (seconds)",Foreground=Brushes.Silver});hardware.Children.Add(gpuRefresh);
  gpuRefresh.SelectionChanged+=(_,_)=>{if(gpuRefresh.SelectedItem is int seconds)gpuTimer.Interval=TimeSpan.FromSeconds(seconds);};
  gpuTimer.Tick+=(_,_)=>{if(Enabled("liveGpu")&&gpuCheck.IsEnabled&&hardware.IsVisible&&!manualSafeMode)gpuCheck.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));};
  if(!Array.Exists(args,a=>a=="--smoke-test"))gpuTimer.Start();
  window.Closed+=(_,_)=>gpuTimer.Stop();
  var perfTimer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(5)};
  var telemetry=new SystemTelemetry();
  bool perfBusy=false,wasMonitoring=false;int pressureSamples=0;
  BetaDiagnostics.Activity betaBudgetContext=BetaDiagnostics.Activity.Unknown;
  bool BetaMonitoring()=>Enabled("resourceMonitor")&&!manualSafeMode&&(hardware.IsVisible||DesktopSystemVisible()||Enabled("smartPerformance"));
  BetaDiagnostics.Activity BetaContext(){
   if(!BetaMonitoring()||!betaGameDetectionKnown)return BetaDiagnostics.Activity.Unknown;
   if(detectedGame!=null)return GamingReduced()?BetaDiagnostics.Activity.GamingReduced:BetaDiagnostics.Activity.Gaming;
   if(gameRunning)return BetaDiagnostics.Activity.Unknown;
   return batteryReduced||(Enabled("smartPerformance")&&(resourcePressure||smartHealth.ResourcePressure))?BetaDiagnostics.Activity.DesktopReduced:BetaDiagnostics.Activity.Desktop;
  }
  var betaSummary=new TextBlock{Foreground=Brushes.Silver,FontSize=12,TextWrapping=TextWrapping.Wrap};
  var betaFeedback=new TextBlock{Foreground=settingsAccent,FontSize=12,TextWrapping=TextWrapping.Wrap};
  void RefreshBetaSummary(){betaSummary.Text=betaDiagnostics.Summary(BetaMonitoring());}
  var betaCheckButton=new Button{Content="Check compatibility",Width=165,Height=30,Margin=new Thickness(0,4,6,4)};Round(betaCheckButton);
  var betaCopyButton=new Button{Content="Copy beta report",Width=152,Height=30,Margin=new Thickness(0,4,6,4)};Round(betaCopyButton,true);
  var betaResetButton=new Button{Content="Reset measurements",Width=165,Height=30,Margin=new Thickness(0,4,0,4)};Round(betaResetButton);
  betaCheckButton.Click+=async (_,_)=>{
   if(manualSafeMode){betaFeedback.Text="Safe mode · checks paused.";return;}
   betaCheckButton.IsEnabled=false;betaFeedback.Text="Checking existing local capabilities…";
   try{
    await CheckAccess();
    if(!gameRunning&&Enabled("resourceMonitor")){if(!scanned)await ScanHardware();if(!inventoryScanned)await ScanInventory();}
    betaFeedback.Text=gameRunning?"Core checks refreshed; full hardware inventory deferred while gaming.":"Local checks refreshed. Optional sensor results appear after you use Gaming.";
   }catch{betaFeedback.Text="Some checks could not complete.";}finally{betaCheckButton.IsEnabled=true;RefreshBetaSummary();}
  };
  betaCopyButton.Click+=(_,_)=>{try{System.Windows.Clipboard.SetText(betaDiagnostics.Report(System.Reflection.Assembly.GetExecutingAssembly().GetName().Version!,Environment.OSVersion.Version,BetaMonitoring())+"\nLOCAL HEALTH\n"+smartHealth.Resources()+"\n"+smartHealth.Sensors()+"\n"+moduleRecovery.RecentEvents()+"\n"+smartHealth.RecentEvents());betaFeedback.Text="Report copied. This action does not upload it.";}catch{betaFeedback.Text="Clipboard unavailable. Try again.";}}; 
  betaResetButton.Click+=(_,_)=>{betaSender.CancelPending();betaDiagnostics.ResetUsage();RefreshBetaSummary();betaFeedback.Text="Session measurements cleared.";};
  RefreshBetaSummary();
  void UpdateActivityBudget(){
   batteryReduced=Enabled("batterySaver")&&Forms.SystemInformation.PowerStatus.PowerLineStatus==Forms.PowerLineStatus.Offline;
   bool reduced=manualSafeMode||batteryReduced||(GamingReduced())||(Enabled("smartPerformance")&&(resourcePressure||smartHealth.ResourcePressure));
   bool gaming=GamingReduced();
   var betaContext=BetaContext();if(betaContext!=betaBudgetContext){betaBudgetContext=betaContext;betaDiagnostics.BreakInterval();}
   var audioTimerInterval=TimeSpan.FromMilliseconds(gaming?400:reduced?550:profile==0?350:profile==1?220:180);if(audioTimer.Interval!=audioTimerInterval)audioTimer.Interval=audioTimerInterval;
   var metadataTimerInterval=TimeSpan.FromSeconds(gaming?1:reduced?3:1);if(metadataTimer.Interval!=metadataTimerInterval)metadataTimer.Interval=metadataTimerInterval;
   var volumeSyncTimerInterval=TimeSpan.FromMilliseconds(gaming?100:reduced?180:50);if(volumeSyncTimer.Interval!=volumeSyncTimerInterval)volumeSyncTimer.Interval=volumeSyncTimerInterval;
   var interval=TimeSpan.FromSeconds(hardware.IsVisible&&!manualSafeMode?(reduced?10:5):15);if(perfTimer.Interval!=interval)perfTimer.Interval=interval;
  }
  async System.Threading.Tasks.Task RefreshPerformance(){
   if(perfBusy)return;
   UpdateActivityBudget();
   bool monitor=Enabled("resourceMonitor")&&!manualSafeMode;
   if(!monitor){
    smartHealth.PauseResources();betaDiagnostics.BreakInterval();if(wasMonitoring){telemetry.Reset();pressureSamples=0;resourcePressure=false;wasMonitoring=false;}
    if(hardware.IsVisible){RefreshBetaSummary();cpuCard.Clear("Paused");ramCard.Clear("Paused");performance.Text=manualSafeMode?"Safe mode: automatic resource readings paused.":"Resource monitoring disabled.";}
    UpdateActivityBudget();return;
   }
   if(!hardware.IsVisible&&!DesktopSystemVisible()&&!Enabled("smartPerformance")){smartHealth.PauseResources();betaDiagnostics.BreakInterval();if(wasMonitoring){telemetry.Reset();wasMonitoring=false;}return;}
   if(!moduleRecovery.Begin(RecoveryModule.System,autoModuleRecovery))return;
   perfBusy=true;var sampleContext=BetaContext();
   try{
    var sample=await System.Threading.Tasks.Task.Run(telemetry.Read);
    moduleRecovery.Success(RecoveryModule.System,"System telemetry read");
    wasMonitoring=true;
    if(manualSafeMode||!Enabled("resourceMonitor")){smartHealth.PauseResources();betaDiagnostics.BreakInterval();return;}
    desktopSystemValue=$"{(sample.SystemCpu is double widgetCpu?$"{widgetCpu:0}%":"—")} / {(sample.MemoryPercent is double widgetRam?$"{widgetRam:0}%":"—")}";
    desktopSystemAt=Environment.TickCount64;
    smartHealth.ObserveResources(sample);
    betaDiagnostics.Observe(BetaContext()==sampleContext?sampleContext:BetaDiagnostics.Activity.Unknown,sample,Environment.TickCount64);
    bool low=sample.TotalMemory>0&&(sample.AvailableMemory<1536UL*1024*1024||sample.MemoryPercent>=94);
    bool highCpu=sample.SystemCpu>=90;
    pressureSamples=Math.Clamp(pressureSamples+((low||highCpu)?1:-1),0,3);
    resourcePressure=pressureSamples>=2||(resourcePressure&&pressureSamples>0);
    UpdateActivityBudget();
    if(!hardware.IsVisible)return;
    RefreshBetaSummary();
    string cpu=sample.SystemCpu is double c?$"{c:0}%":"Measuring…";
    string ownCpu=sample.ProcessCpu is double own?$"{own:0.0}%":"Measuring…";
    cpuCard.Add(sample.SystemCpu,cpu);
    ramCard.Add(sample.MemoryPercent,sample.MemoryPercent is double m?$"{m:0}% · {(sample.TotalMemory-Math.Min(sample.TotalMemory,sample.AvailableMemory))/1073741824.0:0.0} / {sample.TotalMemory/1073741824.0:0.0} GB":"Unavailable");
    bool reduced=manualSafeMode||batteryReduced||(GamingReduced())||(Enabled("smartPerformance")&&(resourcePressure||smartHealth.ResourcePressure));
    performance.Text=$"Eclipse CPU: {ownCpu} · RAM: {sample.WorkingSet/1048576.0:0} MB\n"+(reduced?"Reduced activity active":"Normal activity")+$" · Last reading {DateTime.Now:h:mm:ss tt}";
   }catch(Exception ex){moduleRecovery.Failure(RecoveryModule.System,ex);smartHealth.PauseResources();betaDiagnostics.BreakInterval();if(autoModuleRecovery){telemetry.Reset();pressureSamples=0;resourcePressure=false;wasMonitoring=false;}if(hardware.IsVisible){cpuCard.Clear("Unavailable");ramCard.Clear("Unavailable");performance.Text="Resource readings unavailable.";}}
   finally{perfBusy=false;moduleRecovery.End(RecoveryModule.System);}
  }
  refreshBudget=UpdateActivityBudget;
  safeToggle.Checked+=async (_,_)=>await RefreshPerformance();safeToggle.Unchecked+=async (_,_)=>await RefreshPerformance();
  perfTimer.Tick+=async (_,_)=>await RefreshPerformance();
  hardware.IsVisibleChanged+=async (_,_)=>{if(hardware.IsVisible){RefreshBetaSummary();await RefreshPerformance();}else{cpuCard.Clear("Waiting for readings");ramCard.Clear("Waiting for readings");UpdateActivityBudget();}};
  UpdateActivityBudget();perfTimer.Start();window.Closed+=(_,_)=>perfTimer.Stop();
  EventHandler render=(_,_)=>{
   if(!window.IsVisible)return;
   double now=visualClock.Elapsed.TotalSeconds,dt=now-lastFrame;
   if(dt<((manualSafeMode||stabilityStage>0||(GamingReduced()))?.066:((profile==0||batteryReduced||(Enabled("smartPerformance")&&(resourcePressure||smartHealth.ResourcePressure)))?.033:isExpanded?.016:.033)))return;
   var desiredAccent=EclipseTheme.Resolve(themeIndex,artworkAccent,Enabled("adaptive"));if(accent.Color!=desiredAccent)accent.Color=desiredAccent;
   ApplyIslandSurface();
   double visualOpacity=Enabled("visualizer")&&MotionMs()>0?1:0;if(bars.Opacity!=visualOpacity)bars.Opacity=expandedBars.Opacity=visualOpacity;lastFrame=now;if(visualOpacity==0)return;
   dt=Math.Min(dt,.1);
   level+=(targetLevel-level)*(1-Math.Exp(-dt*15));
   if(level<.002&&targetLevel<.002){if(level==0)return;level=0;}
   for(int i=0;i<5;i++)((ScaleTransform)meters[i].RenderTransform).ScaleY=(3+level*25*(.65+.35*Math.Sin(now*9+i)))/28;
   if(isExpanded&&selectedTab==0){if(stabilityStage==0&&Enabled("skiaExperimental"))EnsureSkia();bool useSkia=stabilityStage==0&&Enabled("skiaExperimental")&&!skiaFailed&&skiaBars!=null;foreach(var meter in wideMeters){var desired=useSkia?Visibility.Collapsed:Visibility.Visible;if(meter.Visibility!=desired)meter.Visibility=desired;}if(skiaBars!=null){var desired=useSkia?Visibility.Visible:Visibility.Collapsed;if(skiaBars.Visibility!=desired)skiaBars.Visibility=desired;}if(useSkia){skiaLevel=(float)level;skiaTime=now;try{skiaBars!.InvalidateVisual();}catch{skiaFailed=true;}}else for(int i=0;i<24;i++)((ScaleTransform)wideMeters[i].RenderTransform).ScaleY=(4+level*32*(.55+.45*Math.Sin(now*8+i*.7)))/36;}
  };
  bool renderAttached=false;
  void UpdateRendering(){if(window.IsVisible&&!renderAttached){CompositionTarget.Rendering+=render;renderAttached=true;}else if(!window.IsVisible&&renderAttached){CompositionTarget.Rendering-=render;renderAttached=false;}}
  window.IsVisibleChanged+=(_,_)=>UpdateRendering();
  window.Closed+=(_,_)=>{if(renderAttached)CompositionTarget.Rendering-=render;};

  var collapseTimer=new System.Windows.Threading.DispatcherTimer { Interval=TimeSpan.FromMilliseconds(350) };
  bool shortcutPinned=false,gamePreviewPinned=false;
  var gameVisibility=new GamingVisibility();
  void UserShow(){gameVisibility.ManualVisibility();if(!window.IsVisible)window.Show();}
  void UserHide(){gameVisibility.ManualVisibility();Expand(false);window.Hide();}
  var gamePreviewTimer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(7)};
  gamePreviewTimer.Tick+=(_,_)=>{gamePreviewTimer.Stop();gamePreviewPinned=false;if(isExpanded&&!shortcutPinned&&!bubble.IsMouseOver){collapseTimer.Stop();collapseTimer.Start();}};
  void Expand(bool expanded) {
   if(!expanded){shortcutPinned=false;gamePreviewPinned=false;gamePreviewTimer.Stop();}
   if(expanded&&(stabilityStage>=3||controlCenter!=null))return;
   if(isExpanded==expanded) return;
   isExpanded=expanded;
   panel.Visibility=expanded?Visibility.Collapsed:Visibility.Visible;
   tabs.Visibility=expanded?Visibility.Visible:Visibility.Collapsed;dragHeader.Visibility=tabs.Visibility;
   if(expanded){
    SelectTab(0);mediaPanel.IsHitTestVisible=true;
    mediaPanel.BeginAnimation(UIElement.OpacityProperty,null);mediaPanel.Opacity=1;
   }else{
    settingsPage.Visibility=widgetsPage.Visibility=gamingPage.Visibility=quickPage.Visibility=toolsPage.Visibility=Visibility.Collapsed;
    expandedBars.Visibility=trackRow.Visibility=timeline.Visibility=mediaPanel.Visibility=volumeRow.Visibility=Visibility.Collapsed;mediaPanel.IsHitTestVisible=false;
    ApplyIslandSurface();bubble.CornerRadius=new CornerRadius(24);
    ResizeIsland(IslandChrome.CompactWidth,40,false,MotionMs(true));IslandMotion.Reveal(panel,MotionMs(true));
   }
   foreach(var button in new[]{hide,exit}) {
    if(expanded) { button.Visibility=Visibility.Visible; button.Opacity=0; }
    button.IsHitTestVisible=expanded;
    button.BeginAnimation(UIElement.OpacityProperty,null);button.Opacity=expanded?1:0;
   }
  }
  collapseForCenter=()=>Expand(false);
  var gameAutoHide=new CheckBox{Content="Hide on a single monitor · move off the game on multiple monitors",Foreground=Brushes.White,IsChecked=Enabled("gameAutoHide")};
  void ApplyGameVisibility(){
   int screens=Forms.Screen.AllScreens.Length;bool enabled=Enabled("gameAutoHide")&&!manualSafeMode;if(hardwareConsentBusy)return;
   var effect=gameVisibility.Update(enabled,betaGameDetectionKnown,detectedGame!=null,screens,window.IsVisible);
   if(effect==GamingVisibility.Effect.Hide){Expand(false);window.Hide();}
   else if(effect==GamingVisibility.Effect.Restore){window.Show();}
   if(betaGameDetectionKnown&&detectedGame==null)gameMonitorOverride=false;
   if(betaGameDetectionKnown&&GamingVisibility.UseSecondMonitor(enabled,detectedGame!=null,screens)&&!gameMonitorOverride&&window.IsVisible&&!draggingIsland&&controlCenter==null&&detectedGame is GameTarget target){
    var before=new Point(window.Left,window.Top);if(GameMonitorPosition.MoveOffGame(window,target.Pid))preGamePosition??=before;
   }else if(preGamePosition is Point saved&&(!enabled||betaGameDetectionKnown&&detectedGame==null||screens==1)){window.Left=saved.X;window.Top=saved.Y;preGamePosition=null;if(window.Left+window.Width/2<SystemParameters.VirtualScreenLeft||window.Left+window.Width/2>=SystemParameters.VirtualScreenLeft+SystemParameters.VirtualScreenWidth){var work=SystemParameters.WorkArea;window.Left=work.Left+(work.Width-window.Width)/2;window.Top=work.Top+8;}}
  }
  gameAutoHide.Click+=(_,_)=>{bool previous=Enabled("gameAutoHide");prefs["gameAutoHide"]=gameAutoHide.IsChecked==true;if(!SavePrefs()){prefs["gameAutoHide"]=previous;gameAutoHide.IsChecked=previous;}ApplyGameVisibility();};
  var autoGamePreview=new CheckBox{Content="Show Gaming panel when a new game is detected",Foreground=Brushes.White,IsChecked=Enabled("autoShowGaming")};
  autoGamePreview.Click+=(_,_)=>{bool previous=Enabled("autoShowGaming");prefs["autoShowGaming"]=autoGamePreview.IsChecked==true;if(!SavePrefs()){prefs["autoShowGaming"]=previous;autoGamePreview.IsChecked=previous;}if(!Enabled("autoShowGaming")&&gamePreviewPinned){gamePreviewPinned=false;gamePreviewTimer.Stop();if(!bubble.IsMouseOver)collapseTimer.Start();}};
  // Once per recognized running game. Never steal focus, reopen a deliberately
  // hidden island, interrupt Settings, or repeatedly expand while alt-tabbing.
  GameTarget? previewedGame=null;
  var refreshFrameCapture=gameCaptureChanged;
  gameCaptureChanged=()=>{
   ApplyGameVisibility();refreshFrameCapture?.Invoke();
   var target=detectedGame;
   if(target==null){
    previewedGame=null;
    if(gamePreviewPinned){gamePreviewPinned=false;gamePreviewTimer.Stop();if(!bubble.IsMouseOver)collapseTimer.Start();}
    return;
   }
   if(previewedGame?.Pid==target.Pid&&previewedGame.Name==target.Name&&(previewedGame.StartTicks==0||target.StartTicks==0||previewedGame.StartTicks==target.StartTicks))return;
   previewedGame=target;
   if(gameVisibility.Engaged||!Enabled("autoShowGaming")||!window.IsVisible||isExpanded||controlCenter!=null||manualSafeMode||stabilityStage>=3)return;
   Expand(true);
   if(isExpanded){SelectTab(3);gamePreviewPinned=true;collapseTimer.Stop();gamePreviewTimer.Stop();gamePreviewTimer.Start();}
  };
  window.Closed+=(_,_)=>gamePreviewTimer.Stop();
  var stabilityClock=System.Diagnostics.Stopwatch.StartNew();double lastHeartbeat=stabilityClock.Elapsed.TotalMilliseconds;int badHeartbeats=0,healthyHeartbeats=0;
  var stabilityTimer=new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Normal){Interval=TimeSpan.FromMilliseconds(250)};
  stabilityTimer.Tick+=(_,_)=>{double now=stabilityClock.Elapsed.TotalMilliseconds;double gap=now-lastHeartbeat;lastHeartbeat=now;if(!Enabled("smartStability")||!window.IsVisible){stabilityStage=0;badHeartbeats=healthyHeartbeats=0;return;}if(gap>450&&gap<10000){badHeartbeats++;healthyHeartbeats=0;}else if(gap<=350){healthyHeartbeats++;if(healthyHeartbeats%4==0)badHeartbeats=Math.Max(0,badHeartbeats-1);}else{healthyHeartbeats=0;}if(badHeartbeats>=3){stabilityStage=Math.Min(3,stabilityStage+1);badHeartbeats=0;healthyHeartbeats=0;if(stabilityStage==3&&!seeking&&!volume.IsMouseCaptureWithin)Expand(false);}if(stabilityStage==3&&isExpanded&&!seeking&&!volume.IsMouseCaptureWithin)Expand(false);if(healthyHeartbeats>=80){stabilityStage=Math.Max(0,stabilityStage-1);healthyHeartbeats=0;}stabilityStatus.Text=stabilityStage switch{1=>"Stability: reduced rendering",2=>"Stability: effects suspended",3=>"Stability: compact safe mode",_=>"Stability: normal"};};
  stabilityTimer.Start();window.Closed+=(_,_)=>stabilityTimer.Stop();
  var shortcutStatus=new TextBlock{Foreground=Brushes.Silver,Text="Ctrl + Alt + E · checking availability",TextWrapping=TextWrapping.Wrap};
  var shortcutToggle=new CheckBox{Content="Enable Ctrl + Alt + E gaming shortcut",Foreground=Brushes.White,IsChecked=Enabled("gameShortcutEnabled")};
  using var gameShortcut=new IslandHotkey(window,()=>{if(gameVisibility.Engaged&&window.IsVisible){UserHide();return;}if(isExpanded){shortcutPinned=false;Expand(false);return;}UserShow();Expand(true);if(isExpanded){shortcutPinned=true;collapseTimer.Stop();SelectTab(3);}},available=>shortcutStatus.Text=!Enabled("gameShortcutEnabled")?"Gaming shortcut off":available?"Ctrl + Alt + E · toggle gaming island":"Shortcut unavailable (already in use or registration failed)",Enabled("gameShortcutEnabled"));
  shortcutToggle.Click+=(_,_)=>{bool previous=Enabled("gameShortcutEnabled");prefs["gameShortcutEnabled"]=shortcutToggle.IsChecked==true;if(!SavePrefs()){prefs["gameShortcutEnabled"]=previous;shortcutToggle.IsChecked=previous;}gameShortcut.SetEnabled(Enabled("gameShortcutEnabled"));};
  bool pasteMenuOpen=false;
  bubble.AddHandler(System.Windows.Controls.ContextMenuService.ContextMenuOpeningEvent,new ContextMenuEventHandler((_,_)=>{pasteMenuOpen=true;collapseTimer.Stop();}),true);
  bubble.AddHandler(System.Windows.Controls.ContextMenuService.ContextMenuClosingEvent,new ContextMenuEventHandler((_,_)=>{pasteMenuOpen=false;collapseTimer.Stop();collapseTimer.Start();}),true);
  collapseTimer.Tick+=(_,_)=> { collapseTimer.Stop(); if(pasteMenuOpen||shortcutPinned||gamePreviewPinned||hardwareConsentBusy||toolsPage.IsBusy)return; if(!bubble.IsMouseOver&&!seeking&&!volume.IsMouseCaptureWithin&&!bubble.IsMouseCaptureWithin&&!quickPage.IsBusy) { System.Windows.Input.Keyboard.ClearFocus(); Expand(false); } else if(isExpanded&&!bubble.IsMouseOver) collapseTimer.Start(); };
  window.PreviewKeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Escape&&isExpanded){shortcutPinned=false;System.Windows.Input.Keyboard.ClearFocus();Expand(false);e.Handled=true;}};
  bubble.MouseEnter+=(_,_)=> { collapseTimer.Stop(); Expand(true); };
  bubble.MouseLeave+=(_,_)=> { collapseTimer.Stop(); collapseTimer.Start(); };
  window.Deactivated+=(_,_)=>{if(isExpanded){collapseTimer.Stop();collapseTimer.Start();}};
  window.Closed+=(_,_)=>collapseTimer.Stop();
  // Optional Windows companion dock. Never alters Explorer, the native taskbar,
  // shell registry or taskbar autohide. Default off on upgrades and first launch.
  EclipseDockWindow? desktopDock=null;
  bool DockEnabled()=>prefs.TryGetValue("desktopDock",out bool enabled)&&enabled;
  var dockEnable=new CheckBox{Content="Show the optional bottom Eclipse Dock",Foreground=Brushes.White,IsChecked=DockEnabled()};
  Forms.ToolStripMenuItem? dockTray=null;
  void OpenDockTab(int index,bool toggle=true){
   if(controlCenter!=null){controlCenter.Activate();return;}
   UserShow();if(toggle&&isExpanded&&selectedTab==index&&shortcutPinned){Expand(false);return;}
   Expand(true);if(isExpanded){shortcutPinned=true;collapseTimer.Stop();SelectTab(index);}
  }
  void RefreshDock(){
   if(DockEnabled()&&desktopDock==null){
    desktopDock=new EclipseDockWindow(dockPins,()=>window.IsVisible&&!manualSafeMode&&!gameRunning&&controlCenter==null,()=>song.Text,
     ()=>SetDockEnabled(false),()=>Media(0x5B),()=>OpenDockTab(0),()=>OpenDockTab(4),()=>{ShowSection(0);OpenControlCenter();},()=>OpenDockTab(1),()=>OpenDockTab(5),()=>DockOptions.Read(prefs),()=>accent.Color);
   }
   desktopDock?.Enable(DockEnabled());
  }
  void SetDockEnabled(bool enabled){
   bool old=DockEnabled();prefs["desktopDock"]=enabled;if(!SavePrefs())prefs["desktopDock"]=old;
   dockEnable.IsChecked=DockEnabled();if(dockTray!=null)dockTray.Checked=DockEnabled();RefreshDock();
  }
  DesktopWidgetEditor? desktopWidgetEditor=null;Forms.ToolStripMenuItem? widgetsTray=null;
  void OpenDesktopWidget(string id){
   switch(id){
    case "clock":OpenDockTab(1,false);if(isExpanded&&selectedTab==1)OpenCalendar();break;
    case "music":OpenDockTab(0,false);break;
    case "focus":OpenDockTab(5,false);if(isExpanded&&selectedTab==5)toolsPage.ShowSection(3);break;
    case "power":case "network":OpenDockTab(4,false);break;
    case "weather":ShowSection(8);OpenControlCenter();break;
    case "system":ShowSection(2);OpenControlCenter();break;
    default:ShowSection(4);OpenControlCenter();break;
   }
  }
  void RefreshDesktopWidgets(){
   if(DesktopWidgetsEnabled()&&desktopWidgets==null){
    desktopWidgets=new DesktopWidgetsWindow(prefs,()=>window.IsVisible&&!manualSafeMode&&!gameRunning&&controlCenter==null,
     ()=>weatherStatus.Text.Split('\n')[0],DesktopSystemText,()=>song.Text,()=>toolsPage.FocusSummary,()=>accent.Color,OpenDesktopWidget,()=>SetDesktopWidgets(false));
   }
   desktopWidgets?.Enable(DesktopWidgetsEnabled());desktopWidgets?.SettingsChanged();
   if(widgetsTray!=null)widgetsTray.Checked=DesktopWidgetsEnabled();
  }
  bool EditDesktopPrefs(Action edit){var original=new Dictionary<string,bool>(prefs);edit();bool ok=SavePrefs();if(!ok){prefs.Clear();foreach(var pair in original)prefs[pair.Key]=pair.Value;}RefreshDesktopWidgets();desktopDock?.SettingsChanged();return ok;}
  void SetDesktopWidgets(bool enabled){EditDesktopPrefs(()=>prefs["desktopWidgets"]=enabled);desktopWidgetEditor?.Refresh();}
  desktopWidgetEditor=new DesktopWidgetEditor(prefs,EditDesktopPrefs);
  dockEnable.Click+=(_,_)=>SetDockEnabled(dockEnable.IsChecked==true);
  window.Loaded+=(_,_)=>{RefreshDock();RefreshDesktopWidgets();};window.IsVisibleChanged+=(_,_)=>{if(desktopDock!=null)desktopDock.Enable(DockEnabled());if(desktopWidgets!=null)desktopWidgets.Enable(DesktopWidgetsEnabled());};
  window.Closed+=(_,_)=>{desktopDock?.Dispose();desktopDock=null;desktopWidgets?.Dispose();desktopWidgets=null;};
  using var tray=new Forms.NotifyIcon { Icon=System.Drawing.SystemIcons.Application, Text="Eclipse Island Alpha", Visible=true };
  toolsPage.AlertRaised+=message=>{try{tray.ShowBalloonTip(5000,"Eclipse Island",message,Forms.ToolTipIcon.Info);}catch{}};
  using var menu=new Forms.ContextMenuStrip();
  menu.Items.Add("Show",null,(_,_)=>UserShow());
  menu.Items.Add("Hide",null,(_,_)=>UserHide());
  dockTray=new Forms.ToolStripMenuItem("Eclipse Dock"){Checked=DockEnabled()};dockTray.Click+=(_,_)=>SetDockEnabled(!DockEnabled());menu.Items.Add(dockTray);
  widgetsTray=new Forms.ToolStripMenuItem("Desktop widgets"){Checked=DesktopWidgetsEnabled()};widgetsTray.Click+=(_,_)=>SetDesktopWidgets(!DesktopWidgetsEnabled());menu.Items.Add(widgetsTray);
  menu.Items.Add("Safe mode",null,(_,_)=>{safeToggle.IsChecked=true;UserShow();});
  menu.Items.Add("Exit",null,(_,_)=>app.Shutdown());
  tray.ContextMenuStrip=menu; tray.DoubleClick+=(_,_)=>UserShow();
  hide.Click+=(_,_)=>UserHide(); exit.Click+=(_,_)=>app.Shutdown();
  window.Closed+=(_,_)=>{queuedVolume=null;directRequest=null;audioTimer.Stop();seekTimer.Stop();volumeSyncTimer.Stop();app.Shutdown();};
  // Reorganize the existing controls once, after all pages have been built.
  // No preferences, credentials, authorization state or handlers are recreated.
  UIElement[] TakePage(StackPanel page){
   var items=System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Cast<UIElement>(page.Children));page.Children.Clear();return items;
  }
  TextBlock CopyText(string text)=>new TextBlock{Text=text,Foreground=new SolidColorBrush(Color.FromRgb(166,171,188)),FontSize=13,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8)};
  TextBlock FieldLabel(string text)=>new TextBlock{Text=text,Foreground=Brushes.Silver,FontSize=12,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,6,0,2)};
  StackPanel Items(params UIElement[] items){var panel=new StackPanel();foreach(var item in items)panel.Children.Add(item);return panel;}
  WrapPanel Actions(params Button[] buttons){
   var row=new WrapPanel{Margin=new Thickness(0,2,0,0)};
   foreach(var button in buttons){button.Margin=new Thickness(0,0,8,6);row.Children.Add(button);}
   return row;
  }
  Border GroupCard(string title,string? description,params UIElement[] items){
   var panel=new StackPanel();
   if(!string.IsNullOrWhiteSpace(title))panel.Children.Add(new TextBlock{Text=title,Foreground=Brushes.White,FontSize=16,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,6)});
   if(!string.IsNullOrWhiteSpace(description))panel.Children.Add(CopyText(description));
   foreach(var item in items)panel.Children.Add(item);
   return SettingsCard(panel);
  }
  Border DesktopWide(Border card){ControlCenterPage.FullWidth(card);return card;}
  Expander Advanced(string label,params UIElement[] items)=>new Expander{Header=new TextBlock{Text=label,FontSize=13,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap},IsExpanded=false,Content=Items(items),Foreground=settingsAccent};
  UIElement[] Unplaced(UIElement[] source)=>System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Where(source,x=>x is FrameworkElement f&&f.Parent==null));
  UIElement FindText(UIElement[] source,string prefix)=>System.Linq.Enumerable.First(source,x=>x is TextBlock t&&t.Text.StartsWith(prefix,StringComparison.Ordinal));
  UIElement FindOption(UIElement[] source,string key)=>System.Linq.Enumerable.First(source,x=>x is CheckBox c&&preferenceSwitches.TryGetValue(key,out var list)&&list.Contains(c));
  void AddRemaining(StackPanel page,UIElement[] original,string title){var extra=Unplaced(original);if(extra.Length>0)page.Children.Add(GroupCard(title,null,extra));}

  var generalOld=TakePage(generalSection);
  generalSection.Children.Add(DesktopWide(GroupCard("Your Eclipse","Live status and automatic setup.",readinessSummary,gameStatus,actions)));
  generalSection.Children.Add(GroupCard("Startup",null,startupToggle,startupStatus,FindText(generalOld,"Startup delay"),delayPicker));
  generalSection.Children.Add(GroupCard("Position & behavior",null,dragOption,snapOption,resetPosition));
  var dockOptionsPanel=new StackPanel();
  void RefreshDockOptions(){
   dockOptionsPanel.Children.Clear();
   void DockChoices(string title,string key,string[] names,int fallback){
    dockOptionsPanel.Children.Add(IslandChrome.Label(title,12,IslandChrome.Highlight));
    var row=new System.Windows.Controls.Primitives.UniformGrid{Columns=names.Length};
    int current=DesktopPreferences.Choice(prefs,key,names.Length,fallback);
    for(int i=0;i<names.Length;i++){int n=i;var b=IslandChrome.Button(names[i],28);IslandChrome.Select(b,n==current);b.Click+=(_,_)=>{EditDesktopPrefs(()=>DesktopPreferences.Choose(prefs,key,names.Length,n));RefreshDockOptions();};row.Children.Add(b);}dockOptionsPanel.Children.Add(row);
   }
   DockChoices("Alignment","dockAlign",new[]{"Left","Center","Right"},1);
   DockChoices("Width","dockSize",new[]{"Compact","Standard","Wide"},1);
   var controlsGrid=new System.Windows.Controls.Primitives.UniformGrid{Columns=2};
   foreach(var (key,title,fallback) in new[]{("dockMusic","Music",true),("dockQuick","Quick controls",true),("dockWidgets","Widgets",false),("dockTools","Tools",false),("dockClock","Clock & power",true)}){
     var b=new CheckBox{Content=title,Foreground=Brushes.White,IsChecked=DesktopPreferences.On(prefs,key,fallback),Margin=new Thickness(4)};
     b.Click+=(_,_)=>{EditDesktopPrefs(()=>prefs[key]=b.IsChecked==true);RefreshDockOptions();};controlsGrid.Children.Add(b);
   }
   dockOptionsPanel.Children.Add(controlsGrid);
  }
  RefreshDockOptions();
  generalSection.Children.Add(DesktopWide(GroupCard("Eclipse Dock","Optional companion dock · 10 shared pins, two pages, adjustable controls and width. Windows keeps its taskbar. Extra shortcuts are hidden on narrow screens.",dockEnable,dockOptionsPanel)));
  generalSection.Children.Add(GroupCard("Installation",null,installInfo,autoPermanentOption,Advanced("Permanent installation & old copies",Actions(migrateButton,cleanButton))));
  var remainingGeneral=System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Where(Unplaced(generalOld),x=>x!=crashToggle));
  if(remainingGeneral.Length>0)generalSection.Children.Add(GroupCard("Additional preferences",null,remainingGeneral));

  var appearanceOld=TakePage(appearance);
  appearance.Children.Add(GroupCard("Island appearance","Customize the adaptive colors, glass highlights and motion. Eclipse also respects Windows animation settings.",FindOption(appearanceOld,"adaptive"),FindOption(appearanceOld,"glass"),FindOption(appearanceOld,"islandRichGlass"),FindOption(appearanceOld,"islandMotion"),FindOption(appearanceOld,"visualizer")));
  var themeOptions=new System.Windows.Controls.Primitives.UniformGrid{Columns=3};
  var themeButtons=new List<Button>();
  for(int i=0;i<EclipseTheme.Names.Length;i++){int id=i;var b=IslandChrome.Button(EclipseTheme.Names[i],33);themeButtons.Add(b);IslandChrome.Select(b,id==themeIndex);b.Click+=(_,_)=>{int old=themeIndex;EclipseTheme.Select(prefs,id);if(SavePrefs())themeIndex=id;else EclipseTheme.Select(prefs,old);for(int j=0;j<themeButtons.Count;j++)IslandChrome.Select(themeButtons[j],j==themeIndex);accent.Color=EclipseTheme.Resolve(themeIndex,artworkAccent,Enabled("adaptive"));ApplyIslandSurface();};themeOptions.Children.Add(b);}
  appearance.Children.Add(GroupCard("Theme presets","Choose a color for the island and media progress. Adaptive follows artwork; glass can be disabled above.",themeOptions));
  appearance.Children.Add(GroupCard("Advanced graphics",null,Advanced("Experimental rendering",FindOption(appearanceOld,"skiaExperimental"))));
  AddRemaining(appearance,appearanceOld,"Additional appearance options");

  var modulesOld=TakePage(modules);
  modules.Children.Add(GroupCard("Active modules","Enable the features you want available in Eclipse.",FindOption(modulesOld,"visualizer"),FindOption(modulesOld,"resourceMonitor"),FindOption(modulesOld,"nativeFps")));
  modules.Children.Add(DesktopWide(GroupCard("Desktop widgets","A customizable primary-screen rail. Choose cards, reorder, change position and size, or keep it above windows. Changes are saved locally.",desktopWidgetEditor!)));
  modules.Children.Add(DesktopWide(GroupCard("Island widgets","Choose cards, change their density, or use arrows to rearrange them. The island editor uses the same saved layout.",widgetManager!)));

  var automationOld=TakePage(automation);
  automation.Children.Add(GroupCard("Current activity",null,stabilityStatus));
  automation.Children.Add(GroupCard("Automatic adjustments","Eclipse reduces background work when the system needs resources.",FindOption(automationOld,"gamingReduction"),FindOption(automationOld,"batterySaver"),FindOption(automationOld,"smartStability")));

  automation.Children.Add(DesktopWide(GroupCard("Game profiles","Automatic reduction is enabled by default. Customize the detected game locally.",gamePreferenceStatus,gamePreference,gameAutoHide,autoGamePreview,shortcutToggle,shortcutStatus)));
  var intelOld=TakePage(intelligence);
  intelligence.Children.Add(GroupCard("PC analysis","Runs locally. No information is uploaded.",advice,analyze));
  var helpActions=System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Where(System.Linq.Enumerable.OfType<Button>(intelOld),b=>b!=analyze));
  intelligence.Children.Add(GroupCard("Support resources",null,Advanced("Official help and drivers",CopyText("These links open official websites in your browser."),Actions(helpActions),FindText(intelOld,"Online AI provider"))));

  var perfOld=TakePage(hardware);
  var profileControls=Items(mode,FindOption(perfOld,"smartPerformance"),FindOption(perfOld,"batterySaver"));
  hardware.Children.Add(GroupCard("Performance profile","Automatic adapts to your PC. Choose another profile only when needed.",profileControls));
  hardware.Children.Add(GroupCard("Live system usage",null,cpuCard,ramCard,performance));
  var betaPerformanceDelivery=new TextBlock{Foreground=settingsAccent,TextWrapping=TextWrapping.Wrap,FontSize=12};
  betaPerformanceDelivery.SetBinding(TextBlock.TextProperty,new System.Windows.Data.Binding("Text"){Source=betaDelivery});
  hardware.Children.Add(GroupCard("Beta diagnostics","Automatic local samples from existing monitoring.",betaSummary,betaPerformanceDelivery,Actions(betaCheckButton,betaCopyButton),Advanced("Measurement details",CopyText("Leave Eclipse running for at least one minute on the desktop and in a detected game. Visit Gaming for optional sensor/FPS evidence. CPU is Eclipse's process usage across available logical processors; RAM is working set. No stress tests. Optional uploads are separately enabled in Recovery."),betaResetButton),betaFeedback));
  hardware.Children.Add(GroupCard("This PC",null,specs,rescan));
  var inventoryContainer=System.Linq.Enumerable.First(perfOld,x=>x is Border b&&ReferenceEquals(b.Child,inventoryPanel));
  hardware.Children.Add(DesktopWide(GroupCard("Component readings",null,Advanced("My PC hardware inventory & live counters",inventoryContainer))));
  var framePanel=System.Linq.Enumerable.First(perfOld,x=>x is CaptureTelemetryPanel);
  hardware.Children.Add(DesktopWide(GroupCard("Frame capture",null,framePanel)));
  var gpuContainer=System.Linq.Enumerable.First(perfOld,x=>x is Border b&&ReferenceEquals(b.Child,gpuStatus));
  hardware.Children.Add(GroupCard("Optional GPU sensors",null,Advanced("NVIDIA monitoring",gpuContainer,FindOption(perfOld,"liveGpu"),gpuCheck,FindText(perfOld,"GPU refresh interval"),gpuRefresh)));
  hardware.Children.Add(GroupCard("Temperature access",null,Advanced("CPU sensor driver help",temperatureHelp,FindText(perfOld,"Temperature readings use"))));
  AddRemaining(hardware,perfOld,"Other performance controls");

  var locationOld=TakePage(locationPage);
  locationPage.Children.Add(GroupCard("Your city",null,locationStatus,cityInput,Actions(saveCity,detectCity),autoCity,FindText(locationOld,"Lookup shares your public IP"),windowsLocation,FindText(locationOld,"Optional: Windows location")));
  locationPage.Children.Add(GroupCard("Weather",null,weatherStatus,Actions(weatherButton),celsius,weatherAuto,FindText(locationOld,"Weather lookup shares")));
  AddRemaining(locationPage,locationOld,"Additional location controls");

  // Separate opt-in: never infer consent from anonymous diagnostics or activation.
  bool PresenceOptIn(string key)=>prefs.TryGetValue(key,out bool value)&&value;
  var presenceToggle=new CheckBox{Content="Share live Eclipse app status with the developer",Foreground=Brushes.White,IsChecked=PresenceOptIn("shareTesterPresence")};
  var presenceFeedback=new TextBlock{Foreground=settingsAccent,FontSize=12,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,5,0,0)};
  bool presenceBusy=false,presenceRerun=false;
  var presenceLifetime=new System.Threading.CancellationTokenSource();
  var presenceTimer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMinutes(2)};
  void RefreshPresenceFeedback(){presenceFeedback.Text=PresenceOptIn("shareTesterPresence")?"Sharing enabled · waiting for connection":PresenceOptIn("presenceClearPending")?"Sharing off · clearing last status when connected":"Sharing off";}
  async System.Threading.Tasks.Task UpdatePresence(){
   if(presenceLifetime.IsCancellationRequested)return;
   if(presenceBusy){presenceRerun=true;return;}
   if(!PresenceOptIn("shareTesterPresence")&&!PresenceOptIn("presenceClearPending")){presenceTimer.Stop();RefreshPresenceFeedback();return;}
   if(licenseBusy)return;
   presenceBusy=true;
   try{
    bool sharing=PresenceOptIn("shareTesterPresence");
    // Idle refers only to Eclipse's own hidden/compact UI, never the user's input or other apps.
    string state=sharing?(controlCenter?.IsVisible==true&&controlCenter.WindowState!=WindowState.Minimized||isExpanded&&window.IsVisible?"online":"idle"):"off";
    string version=sharing?System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString()??"":"";
    bool accepted=await TesterPresenceTransport.Send(licensePath,state,version,presenceLifetime.Token);
    if(presenceLifetime.IsCancellationRequested)return;
    if(sharing!=PresenceOptIn("shareTesterPresence")){presenceRerun=true;return;}
    if(accepted){
     if(!sharing){prefs["presenceClearPending"]=false;SavePrefs();presenceTimer.Stop();}
     presenceFeedback.Text=sharing?"Last heartbeat: "+DateTime.Now.ToString("t")+" · "+(state=="online"?"Eclipse UI open":"Eclipse idle"):"Sharing off · last live status cleared";
    }else presenceFeedback.Text=sharing?"Sharing enabled · service unavailable; will retry":"Sharing off · clearing status will retry";
   }catch(System.OperationCanceledException){if(!presenceLifetime.IsCancellationRequested)RefreshPresenceFeedback();}
   catch{if(!presenceLifetime.IsCancellationRequested)presenceFeedback.Text=PresenceOptIn("shareTesterPresence")?"Sharing enabled · connection unavailable; will retry":"Sharing off · clearing status will retry";}
   finally{presenceBusy=false;if(presenceRerun&&!presenceLifetime.IsCancellationRequested){presenceRerun=false;_ = UpdatePresence();}}
  }
  presenceTimer.Tick+=async (_,_)=>await UpdatePresence();
  presenceToggle.Click+=async (_,_)=>{
   bool before=PresenceOptIn("shareTesterPresence"),priorPending=PresenceOptIn("presenceClearPending"),enabled=presenceToggle.IsChecked==true;
   prefs["shareTesterPresence"]=enabled;prefs["presenceClearPending"]=!enabled&&(before||priorPending);
   if(!SavePrefs()){prefs["shareTesterPresence"]=before;prefs["presenceClearPending"]=priorPending;presenceToggle.IsChecked=before;return;}
   RefreshPresenceFeedback();presenceTimer.Start();await UpdatePresence();
  };
  RefreshPresenceFeedback();
  window.Loaded+=async (_,_)=>{if(PresenceOptIn("shareTesterPresence")||PresenceOptIn("presenceClearPending")){presenceTimer.Start();await UpdatePresence();}};
  window.Closed+=(_,_)=>{presenceTimer.Stop();presenceLifetime.Cancel();};
  var syncLicenseClock=new Button{Content="Open Windows Date & time",Width=224};Round(syncLicenseClock);syncLicenseClock.Click+=(_,_)=>{try{BetaLicenseClock.OpenTimeSettings();deviceStatus.Text="Click Sync now in Windows Date & time, then verify your license.";}catch{deviceStatus.Text=BetaLicenseClock.SyncHelp;}};
  var securityOld=TakePage(security);
  security.Children.Add(GroupCard("Device license",null,deviceStatus,licenseCountdown,Advanced("License and device identity",deviceCheck,identityStatus,FindText(securityOld,"Your saved license"),licenseInput,activateLicense,syncLicenseClock)));
  var windowsSecurityActions=System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Where(System.Linq.Enumerable.OfType<Button>(securityOld),b=>b!=deviceCheck&&b!=activateLicense));
  security.Children.Add(GroupCard("Windows Security",null,firewallStatus,Actions(windowsSecurityActions)));
  security.Children.Add(GroupCard("Optional beta presence","Visible only to the authenticated developer. Shares your license-linked Eclipse version and whether the app UI is open or idle, every two minutes. No other apps, games, keystrokes, PC names or location. Turn off to stop sharing and clear the last status when connected.",presenceToggle,presenceFeedback));

  var updateOld=TakePage(updateSection);
  updateSection.Children.Add(GroupCard("Installed release",null,FindText(updateOld,"Installed version"),updateStatus,updateProgress,Actions(updateButton,downloadButton,installButton)));
  updateSection.Children.Add(GroupCard("Automatic updates","Allow gaming updates by leaving defer off. Turn immediate installation on to install without waiting for inactivity.",options));
  updateSection.Children.Add(CopyText("Created & developed by Lolo"));

  // Recovery: three everyday cards. Sensitive setup and testing are collapsed by default.
  var recoveryOld=TakePage(recovery);
  exportSettings.Content="Back up";exportSettings.Width=110;
  openSettings.Content="Open folder";openSettings.Width=116;
  crashHistory.Content="View history";crashHistory.Width=112;
  reportButton.Content="Prepare report";reportButton.Width=132;
  enrollButton.Content="Custom invitation";enrollButton.Width=165;
  clearHistory.Content="Clear local history";clearHistory.Width=154;
  remoteConsent.Content="Send crash diagnostics";
  safeToggle.Content="Safe mode · disable visual effects";
  crashToggle.Content="Recover automatically from UI errors";
  // A saved consent bit is not a claim that credentials or remote delivery work.
  var reportingState=new TextBlock{Foreground=settingsAccent,FontSize=13,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,6)};
  void RefreshReportingState(){
   bool configured=ReportConfigured();
   bool consent=Enabled("remoteDiagnostics")||BetaConsent();
   reportingState.Text=LicensedReporting()?(consent?"Automatic authorization · device license":"Reporting off · license available"):
    configured?(consent?"Reporting enabled · custom connection":"Reporting off · custom connection saved"):
    (consent?"Waiting for license or custom receiver credentials":"Reporting off");
   enrollButton.Visibility=DefaultReportingReceiver()||configured?Visibility.Collapsed:Visibility.Visible;RefreshHealthConsent();ShowBetaDelivery();
  }
  remoteConsent.Click+=(_,_)=>RefreshReportingState();betaConsent.Click+=(_,_)=>RefreshReportingState();saveCredentials.Click+=(_,_)=>RefreshReportingState();clearCredentials.Click+=(_,_)=>RefreshReportingState();saveEndpoint.Click+=(_,_)=>RefreshReportingState();enrollButton.Click+=(_,_)=>RefreshReportingState();
  recovery.IsVisibleChanged+=(_,_)=>{if(recovery.IsVisible)RefreshReportingState();};RefreshReportingState();
  var recoveryFeedbackStyle=new Style(typeof(TextBlock));
  var emptyFeedback=new DataTrigger{Binding=new System.Windows.Data.Binding("Text"){RelativeSource=new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.Self)},Value=""};
  emptyFeedback.Setters.Add(new Setter(UIElement.VisibilityProperty,Visibility.Collapsed));recoveryFeedbackStyle.Triggers.Add(emptyFeedback);
  recoveryStatus.Style=recoveryFeedbackStyle;recoveryStatus.Foreground=settingsAccent;recoveryStatus.Margin=new Thickness(0,0,0,8);
  recovery.Children.Add(recoveryStatus);
  var smartRecoveryToggle=new CheckBox{Content="Automatically retry failed modules",Foreground=Brushes.White,IsChecked=autoModuleRecovery};
  var moduleSummary=new TextBlock{Foreground=settingsAccent,FontSize=13,TextWrapping=TextWrapping.Wrap};
  var moduleDetails=new TextBlock{Foreground=Brushes.Silver,FontSize=12,TextWrapping=TextWrapping.Wrap};
  var retryButton=new Button{Content="Retry failed modules",Width=180,Height=30};Round(retryButton);
  var moduleAdvanced=Advanced("Module status & retry",moduleDetails,retryButton);
  var healthStatus=new TextBlock{Foreground=settingsAccent,FontSize=15,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap};
  var healthStats=new TextBlock{Foreground=Brushes.Silver,FontSize=12,TextWrapping=TextWrapping.Wrap};
  var healthEvents=new TextBlock{Foreground=Brushes.Silver,FontSize=12,TextWrapping=TextWrapping.Wrap};
  var healthAdvanced=Advanced("Recent health events",healthEvents);
  void RefreshRecoveryUI(){
   bool warning=moduleRecovery.StalledCount+moduleRecovery.FaultedCount+smartHealth.SensorWarnings>0||smartHealth.ResourcePressure;
   healthStatus.Text=warning?"Attention needed":"No active health warnings";
   healthStatus.Foreground=warning?Brushes.Gold:Brushes.LightGreen;
   healthStats.Text=smartHealth.Resources()+"\n"+smartHealth.Sensors()+"\n"+$"{moduleRecovery.StalledCount} stalled · {moduleRecovery.FaultedCount} retrying · {moduleRecovery.RecoveryCount} restored";
   if(moduleRecovery.RepeatedFaults>0)healthStats.Text+=$" · {moduleRecovery.RepeatedFaults} repeated faults";
   moduleSummary.Text=moduleRecovery.Summary(autoModuleRecovery);
   if(moduleAdvanced.IsExpanded)moduleDetails.Text=moduleRecovery.Details(autoModuleRecovery);
   if(healthAdvanced.IsExpanded)healthEvents.Text=moduleRecovery.RecentEvents()+"\n"+smartHealth.RecentEvents();
  }
  long lastHealthTick=Environment.TickCount64;
  var smartHealthTimer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(5)};
  smartHealthTimer.Tick+=(_,_)=>{
   long now=Environment.TickCount64;
   if(Enabled("smartStability")&&window.IsVisible)smartHealth.ObserveDispatcherDelay(now-lastHealthTick);
   lastHealthTick=now;
   moduleRecovery.Poll(autoModuleRecovery&&!manualSafeMode);
   bool before=smartHealth.ResourcePressure;smartHealth.ExpireResources();
   if(before!=smartHealth.ResourcePressure)UpdateActivityBudget();
   if(recovery.IsVisible)RefreshRecoveryUI();
  };
  window.Loaded+=(_,_)=>{lastHealthTick=Environment.TickCount64;smartHealthTimer.Start();};
  window.Closed+=(_,_)=>smartHealthTimer.Stop();
  healthAdvanced.Expanded+=(_,_)=>RefreshRecoveryUI();
  smartRecoveryToggle.Click+=(_,_)=>{bool previous=autoModuleRecovery;autoModuleRecovery=smartRecoveryToggle.IsChecked==true;prefs["smartModuleRecovery"]=autoModuleRecovery;if(!SavePrefs()){autoModuleRecovery=previous;prefs["smartModuleRecovery"]=previous;smartRecoveryToggle.IsChecked=previous;}RefreshRecoveryUI();};
  retryButton.Click+=(_,_)=>{moduleRecovery.RetryEligible();nextGamingSensor=DateTime.MinValue;nextGpuCounter=DateTime.MinValue;nextComponentRead=0;recoveryStatus.Text="Retry scheduled at the next eligible refresh.";RefreshRecoveryUI();};
  var recoveryTimer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
  recoveryTimer.Tick+=(_,_)=>RefreshRecoveryUI();
  recovery.IsVisibleChanged+=(_,_)=>{if(recovery.IsVisible){RefreshRecoveryUI();recoveryTimer.Start();}else recoveryTimer.Stop();};
  moduleAdvanced.Expanded+=(_,_)=>RefreshRecoveryUI();window.Closed+=(_,_)=>recoveryTimer.Stop();RefreshRecoveryUI();
  if(Array.Exists(args,a=>a=="--recovered"))recoveryStatus.Text="Restarted in safe mode after an unexpected UI failure. Turn off Safe mode when ready.";
  recovery.Children.Add(GroupCard("Smart Health Monitor","Local session status · shares no event history. In-flight native probes are never duplicated.",healthStatus,healthStats,moduleSummary,smartRecoveryToggle,moduleAdvanced,healthAdvanced));
  var backupCard=GroupCard("Preferences","Settings are backed up automatically.",settingsBackupStatus,settingsLoadNotice,Actions(exportSettings,openSettings));
  var troubleshootCard=GroupCard("Troubleshooting",null,safeToggle,crashToggle,Actions(crashHistory,reportButton));
  var recoveryPair=new Grid();
  recoveryPair.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
  recoveryPair.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
  recoveryPair.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
  recoveryPair.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
  recoveryPair.Children.Add(backupCard);recoveryPair.Children.Add(troubleshootCard);
  void ArrangeRecoveryPair(bool wide){
   Grid.SetColumnSpan(backupCard,wide?1:2);Grid.SetRow(troubleshootCard,wide?0:1);Grid.SetColumn(troubleshootCard,wide?1:0);Grid.SetColumnSpan(troubleshootCard,wide?1:2);
   backupCard.Margin=new Thickness(0,0,wide?9:0,10);
  }
  ArrangeRecoveryPair(settingsWidth>=810);
  recoveryPair.SizeChanged+=(_,_)=>ArrangeRecoveryPair(recoveryPair.ActualWidth>=595);
  recovery.Children.Add(recoveryPair);
  var advancedFeedback=new TextBlock{TextWrapping=TextWrapping.Wrap,Foreground=settingsAccent,Margin=new Thickness(0,6,0,0),Style=recoveryFeedbackStyle};
  advancedFeedback.SetBinding(TextBlock.TextProperty,new System.Windows.Data.Binding("Text"){Source=recoveryStatus});
  var reportingAdvanced=Advanced("Advanced reporting & local history",
   FieldLabel("Reporting receiver · HTTPS"),endpointInput,saveEndpoint,
   FieldLabel("Custom receiver Client ID (not needed for Eclipse reporting)"),clientIdInput,
   FieldLabel("Custom receiver Client Secret"),clientSecretInput,
   Actions(saveCredentials,clearCredentials),Actions(testConnection,testReport),
   FieldLabel("Local diagnostics"),clearHistory,advancedFeedback);
  var reportingSummary=new DockPanel{LastChildFill=true,Margin=new Thickness(0,0,0,2)};
  enrollButton.Margin=new Thickness(8,0,0,0);DockPanel.SetDock(enrollButton,Dock.Right);reportingSummary.Children.Add(enrollButton);reportingState.VerticalAlignment=VerticalAlignment.Center;reportingSummary.Children.Add(reportingState);
  recovery.Children.Add(GroupCard("Optional beta reporting",null,reportingSummary,remoteConsent,betaConsent,healthConsentToggle,betaDelivery,CopyText("Crash reports contain timestamps, exception types and version. Performance reports contain broad hardware categories, Windows/app versions, capability checks and aggregate CPU/RAM samples. If separately enabled, anonymous health counts are included (no event details). No account, device name, game name, music, license key or raw inventory is included. The licensing service authorizes your device; the report itself is forwarded without license or device identifiers. Custom receivers can use separate credentials."),reportingAdvanced));
  // Keep every existing action; original receiver/service-token headings are replaced with precise field labels.

  var ownerStatus=new TextBlock{Text="Owner license verified online",Foreground=Brushes.LightGreen,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8)};
  ownerOpenButton.Click+=(_,_)=>{if(!OwnerAccessCurrent()){refreshOwnerVisibility?.Invoke();return;}ShowSection(ownerIndex);OpenControlCenter();};
  ownerPage.Children.Add(GroupCard("Owner Center","Create, renew, revoke and manage tester licenses directly in Eclipse's full Control Center.",ownerStatus,ownerOpenButton,CopyText("Sign in through your regular browser; your encrypted Cloudflare session is restored here when valid.")));
  ShowSection(0);
  if (Array.Exists(args,a=>a=="--smoke-test")) {
   window.Loaded+=(_,_)=> { var timer=new System.Windows.Threading.DispatcherTimer { Interval=TimeSpan.FromSeconds(1) }; timer.Tick+=(_,_)=>{timer.Stop(); Expand(true); SelectTab(2); ShowSection(2); cpuCard.Add(50,"50%"); ramCard.Add(75,"75%"); var finish=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};finish.Tick+=(_,_)=>{finish.Stop();
    try{
     foreach(var entry in pages){int index=Array.FindIndex(pages,p=>p.name==entry.name);if(index==ownerIndex&&!OwnerAccessCurrent())continue;ShowSection(index);settingsBody.UpdateLayout();bubble.UpdateLayout();
      var footerBounds=saveFooter.TransformToAncestor(bubble).TransformBounds(new Rect(new Point(),saveFooter.RenderSize));
      if(saveFooter.ActualHeight<=0||footerBounds.Bottom>bubble.ActualHeight+1||navButtons.Count!=12||navButtons.Count(b=>b.Visibility==Visibility.Visible)!=(OwnerAccessCurrent()?12:11)||pageHost.Content!=entry.panel)throw new InvalidOperationException("Settings layout: "+entry.name);
     }
     ShowSection(10);settingsBody.UpdateLayout();
     if(healthAdvanced.IsExpanded||!healthStatus.IsVisible||!healthStats.IsVisible||moduleAdvanced.IsExpanded||retryButton.IsVisible||!smartRecoveryToggle.IsVisible||!settingsBackupStatus.IsVisible)throw new InvalidOperationException("Smart Recovery default disclosure");
     moduleAdvanced.IsExpanded=true;settingsBody.UpdateLayout();
     if(!retryButton.IsVisible||!moduleDetails.IsVisible)throw new InvalidOperationException("Smart Recovery advanced controls");
     moduleAdvanced.IsExpanded=false;
     if(reportingAdvanced.IsExpanded||endpointInput.IsVisible||clientSecretInput.IsVisible||!exportSettings.IsVisible||!reportButton.IsVisible)throw new InvalidOperationException("Recovery default disclosure");
     reportingAdvanced.IsExpanded=true;settingsBody.UpdateLayout();
     if(!endpointInput.IsVisible||!clientSecretInput.IsVisible||!testConnection.IsVisible)throw new InvalidOperationException("Recovery advanced controls");
     reportingAdvanced.IsExpanded=false;
    }catch(Exception error){RecordCrash(error);Environment.ExitCode=1;app.Shutdown(1);return;}
    exit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));};finish.Start();}; timer.Start(); };
  }
  window.Show();
  var healthTimer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(5)};
  healthTimer.Tick+=(_,_)=>{
   healthTimer.Stop();
   if(args.Length==2&&args[0]=="--update-health"&&args[1].StartsWith("Local\\EclipseHealth-",StringComparison.Ordinal)){
    try{using var signal=System.Threading.EventWaitHandle.OpenExisting(args[1]);signal.Set();}catch{}
   }
  };
  healthTimer.Start();
  var cleanupTimer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(12)};
  cleanupTimer.Tick+=(_,_)=>{
   if(checkingUpdate||installing||readyPath!=null)return;
   var exe=Environment.ProcessPath;
   if(exe==null)return;
   bool retry=false;
   foreach(var suffix in new[]{".pending.exe.part",".installing",".pending.exe"}){try{System.IO.File.Delete(exe+suffix);}catch(System.IO.IOException){retry=true;}catch(UnauthorizedAccessException){retry=true;}}
   if(!retry)cleanupTimer.Stop();else cleanupTimer.Interval=TimeSpan.FromSeconds(30);
  };
  if(!Array.Exists(args,a=>a=="--smoke-test"))cleanupTimer.Start();window.Closed+=(_,_)=>cleanupTimer.Stop();
  app.Run(); tray.Visible=false;
 }
}
