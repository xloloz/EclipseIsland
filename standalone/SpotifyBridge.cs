using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
internal sealed class SpotifyBridge : IDisposable {
 HttpListener? listener;
 readonly string tokenPath;
 readonly string prefix;
 readonly bool testOnly;
 readonly int retryMilliseconds;
 long nextExtensionCheck;bool extensionPresent;
 bool starting,disposed;
 long nextStart;
 const double FreshSeconds=3.5;
 string listenerStatus="Checking local Spotify bridge…";
 readonly object gate=new();
 TaskCompletionSource<bool> changed=new(TaskCreationOptions.RunContinuationsAsynchronously);
 void SignalCommand(){var old=changed;changed=new(TaskCreationOptions.RunContinuationsAsynchronously);old.TrySetResult(true);}
 string ExtensionPath=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"spicetify","Extensions","eclipse-volume.js");
 internal bool HasInstalledExtension {get{lock(gate){if(Environment.TickCount64>=nextExtensionCheck){nextExtensionCheck=Environment.TickCount64+4000;try{extensionPresent=File.Exists(tokenPath)&&File.Exists(ExtensionPath);}catch{extensionPresent=false;}}return extensionPresent;}}}
 internal string Status {get{lock(gate)return Fresh()? "Local Spotify bridge connected":listenerStatus;}}
 bool Fresh()=> (DateTime.UtcNow-seen).TotalSeconds<FreshSeconds;

 internal async Task<string> UpdateExtensionAsync(){
  try{
   if(!HasInstalledExtension)return "No existing Eclipse bridge found.";
   string token=File.ReadAllText(tokenPath).Trim();
   if(Convert.FromBase64String(token).Length!=32)return "Invalid bridge token; reinstall the existing bridge.";
   var path=ExtensionPath;
   if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0||(File.GetAttributes(Path.GetDirectoryName(path)!)&FileAttributes.ReparsePoint)!=0)return "Linked extension files are not updated automatically.";
   var previous=await File.ReadAllTextAsync(path);
   if(!previous.Contains("const token=\""+token+"\";")||!previous.Contains("http://127.0.0.1:47831/volume"))return "The existing extension is not recognized as Eclipse's bridge.";
   using var resource=typeof(SpotifyBridge).Assembly.GetManifestResourceStream("Eclipse.SpotifyBridge.js")??throw new InvalidOperationException();
   using var reader=new StreamReader(resource);
   string updated=(await reader.ReadToEndAsync()).Replace("__ECLIPSE_TOKEN__",token);
   string temp=path+".eclipse-update-"+Guid.NewGuid().ToString("N");
   try{await File.WriteAllTextAsync(temp,updated);File.Move(temp,path,true);}finally{if(File.Exists(temp))File.Delete(temp);}
   try{
    string local=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"spicetify","spicetify.exe");
    string roaming=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"spicetify","spicetify.exe");
    var start=new System.Diagnostics.ProcessStartInfo(File.Exists(local)?local:File.Exists(roaming)?roaming:"spicetify.exe"){UseShellExecute=false,CreateNoWindow=true};
    start.ArgumentList.Add("apply");
    using var process=System.Diagnostics.Process.Start(start);
    if(process==null)return "Bridge file updated. Run spicetify apply and restart Spotify.";
    using var timeout=new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(90));
    await process.WaitForExitAsync(timeout.Token);
    return process.ExitCode==0?"Bridge updated. Reopen Spotify if it did not restart.":"Bridge file updated. Spicetify apply failed; run it manually.";
   }catch{return "Bridge file updated. Run spicetify apply and restart Spotify.";}
  }catch{return "Could not update the existing bridge. Its token was not changed.";}
 }
 public record Track(string Title,string Artist,string Art,double Position,double Duration,bool Playing);
 Track track=new("Spotify","","",0,0,false); string command=""; DateTime commandUntil=DateTime.MinValue; bool supportsPlayback=false; double seek;
 public Track NowPlaying {get{lock(gate)return track;}}
 public bool HasPlayback {get{lock(gate)return Fresh()&&supportsPlayback;}}
 public bool TryReadPlayback(out Track snapshot){lock(gate){snapshot=track;return Fresh()&&supportsPlayback;}}
 public bool Control(string action,double position=0){lock(gate){if(!Fresh()||!supportsPlayback)return false;if(action is not ("next" or "previous" or "toggle" or "seek")||!double.IsFinite(position))return false;command=action;commandUntil=DateTime.UtcNow.AddSeconds(2);seek=Math.Max(0,position);id=Math.Max(id+1,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());SignalCommand();return true;}}
 double actual,target; DateTime volumePendingUntil=DateTime.MinValue; long id=0; DateTime seen=DateTime.MinValue;
 public SpotifyBridge():this(false,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"EclipseIsland","spotify-token.txt"),"http://127.0.0.1:47831/"){}
 private SpotifyBridge(bool testOnly,string? tokenPath=null,string? prefix=null,int retryMilliseconds=4000){
  this.testOnly=testOnly;this.tokenPath=tokenPath??"";this.prefix=prefix??"";this.retryMilliseconds=retryMilliseconds;
  if(!testOnly)EnsureListening();
 }
 // The normal Spotify timer calls this. A failed port bind, missing token,
 // or closed listener is retried without reinstalling or restarting Spotify.
 internal void EnsureListening(){
  lock(gate){
   if(testOnly||disposed||starting||listener!=null||Environment.TickCount64<nextStart)return;
   starting=true;nextStart=Environment.TickCount64+retryMilliseconds;
  }
  _=Task.Run(StartAndListen);
 }
 private async Task StartAndListen(){
  HttpListener? candidate=null;
  try{
   if(!File.Exists(tokenPath)){lock(gate)listenerStatus="No local bridge installed";return;}
   var localToken=File.ReadAllText(tokenPath).Trim();
   if(Convert.FromBase64String(localToken).Length!=32){lock(gate)listenerStatus="Local bridge token invalid";return;}
   candidate=new HttpListener();candidate.Prefixes.Add(prefix);candidate.Start();
   lock(gate){
    if(disposed)return;
    listener=candidate;seen=DateTime.MinValue;command="";volumePendingUntil=DateTime.MinValue;supportsPlayback=false;
    listenerStatus="Waiting for Spotify bridge handshake";
   }
   await Loop(candidate,localToken);
  }catch{lock(gate)if(!disposed)listenerStatus="Reconnecting local Spotify bridge…";}
  finally{
   try{candidate?.Close();}catch{}
   lock(gate){if(ReferenceEquals(listener,candidate)){listener=null;seen=DateTime.MinValue;command="";volumePendingUntil=DateTime.MinValue;}starting=false;nextStart=Environment.TickCount64+retryMilliseconds;
    if(!disposed&&listenerStatus=="Waiting for Spotify bridge handshake")listenerStatus="Reconnecting local Spotify bridge…";}
  }
 }
 public bool Read(out double value){lock(gate){value=DateTime.UtcNow<volumePendingUntil?target:actual;return Fresh();}}
 public bool Set(double value){lock(gate){if(!Fresh()||!double.IsFinite(value))return false;target=Math.Clamp(value,0,1);volumePendingUntil=DateTime.UtcNow.AddSeconds(2);command="volume";commandUntil=volumePendingUntil;id=Math.Max(id+1,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());SignalCommand();return true;}}
 async Task Loop(HttpListener server,string expectedToken){
  while(server.IsListening){
   HttpListenerContext ctx;
   try{ctx=await server.GetContextAsync().ConfigureAwait(false);}catch{return;}
   try{
    ctx.Response.Headers["Access-Control-Allow-Origin"]="*";
    if(ctx.Request.HttpMethod!="POST"||ctx.Request.Url?.AbsolutePath!="/volume"||ctx.Request.ContentLength64<1||ctx.Request.ContentLength64>2048){ctx.Response.StatusCode=400;continue;}
    using var reader=new StreamReader(ctx.Request.InputStream);
    using var deadline=new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(2));
    using var json=JsonDocument.Parse(await reader.ReadToEndAsync(deadline.Token).ConfigureAwait(false));
    var root=json.RootElement;
    if(root.GetProperty("token").GetString()!=expectedToken){ctx.Response.StatusCode=403;continue;}
    var v=root.GetProperty("volume").GetDouble();if(!double.IsFinite(v)){ctx.Response.StatusCode=400;continue;}
    byte[] bytes;
    bytes=AcceptReport(v,root);
    Task? wait=null;
    lock(gate){
     if(root.TryGetProperty("wait",out var w)&&w.ValueKind==JsonValueKind.True&&root.TryGetProperty("last",out var l)&&l.TryGetInt64(out long last)&&last>=id)wait=changed.Task;
    }
    if(wait!=null)await Task.WhenAny(wait,Task.Delay(250)).ConfigureAwait(false);
    // Snapshot again even if a command arrived between accepting the report and the wait.
    lock(gate)bytes=CommandSnapshot();
    ctx.Response.ContentType="application/json";await ctx.Response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
   }catch{try{ctx.Response.StatusCode=400;}catch{}}finally{try{ctx.Response.Close();}catch{}}
  }
 }
 private byte[] AcceptReport(double v,JsonElement root){
  lock(gate){
   if(!Fresh()||DateTime.UtcNow>=commandUntil){command="";volumePendingUntil=DateTime.MinValue;}
   actual=Math.Clamp(v,0,1);if(Math.Abs(actual-target)<.005)volumePendingUntil=DateTime.MinValue;
   seen=DateTime.UtcNow;supportsPlayback=false;
   if(root.TryGetProperty("track",out var t)){
    try{var next=JsonSerializer.Deserialize<Track>(t.GetRawText(),new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
     if(next!=null&&next.Title!=null&&next.Artist!=null&&next.Art!=null&&double.IsFinite(next.Position)&&double.IsFinite(next.Duration)&&next.Duration>=0&&next.Duration<=604800000){track=next with{Position=Math.Clamp(next.Position,0,next.Duration)};supportsPlayback=true;}
    }catch{}
   }
   return CommandSnapshot();
  }
 }
 private byte[] CommandSnapshot(){
  if(DateTime.UtcNow>=commandUntil)command="";
  return Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new{id,volume=target,command,seek,fastPoll=true}));
 }
 internal static string SelfTest(){
  using var bridge=new SpotifyBridge(true);
  using var report=JsonDocument.Parse("{\"track\":{\"title\":\"Test\",\"artist\":\"Test\",\"art\":\"\",\"position\":1500,\"duration\":2500,\"playing\":true}}");
  if(bridge.Read(out _)||bridge.Set(.4))throw new InvalidOperationException("Unavailable route accepted.");
  bridge.AcceptReport(.2,report.RootElement);
  var wake=bridge.changed.Task;
  if(!bridge.HasPlayback||!bridge.Set(.7)||!wake.IsCompleted||!bridge.Read(out var pending)||pending!=.7)throw new InvalidOperationException("Bridge pending volume failed.");
  using var packet=JsonDocument.Parse(bridge.AcceptReport(.2,report.RootElement));
  if(packet.RootElement.GetProperty("command").GetString()!="volume"||packet.RootElement.GetProperty("volume").GetDouble()!=.7)throw new InvalidOperationException("Bridge command failed.");
  bridge.seen=DateTime.UtcNow.AddSeconds(-5);
  using var reconnected=JsonDocument.Parse(bridge.AcceptReport(.35,report.RootElement));
  if(reconnected.RootElement.GetProperty("command").GetString()!=""||!bridge.Read(out var current)||current!=.35)throw new InvalidOperationException("Reconnect replayed stale volume.");
  ListenerRecoveryTest();
  return "Spicetify bridge simulation and loopback restart: detection, optimistic slider, authenticated command payload, occupied-port recovery, and stale-command-free reconnect passed.";
 }
 private static void ListenerRecoveryTest(){
  var reserved=new TcpListener(IPAddress.Loopback,0);reserved.Start();
  int port=((IPEndPoint)reserved.LocalEndpoint).Port;reserved.Stop();
  string endpoint=$"http://127.0.0.1:{port}/";
  string path=Path.Combine(Path.GetTempPath(),"eclipse-bridge-test-"+Guid.NewGuid().ToString("N"));
  string secret=Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
  void WaitFor(Func<bool> ready,SpotifyBridge bridge){
   var timeout=System.Diagnostics.Stopwatch.StartNew();
   while(!ready()){if(timeout.ElapsedMilliseconds>5000)throw new InvalidOperationException("Bridge did not recover: "+bridge.Status);bridge.EnsureListening();Thread.Sleep(25);}
  }
  try{
   File.WriteAllText(path,secret);
   using var blocker=new HttpListener();blocker.Prefixes.Add(endpoint);blocker.Start();
   using var bridge=new SpotifyBridge(false,path,endpoint,150);
   WaitFor(()=>bridge.Status.StartsWith("Reconnecting"),bridge);
   blocker.Close();
   WaitFor(()=>bridge.Status=="Waiting for Spotify bridge handshake",bridge);
   using var client=new HttpClient{Timeout=TimeSpan.FromSeconds(2)};
   HttpResponseMessage Report(string supplied,double volume)=>client.PostAsync(endpoint+"volume",new StringContent(JsonSerializer.Serialize(new{token=supplied,volume}),Encoding.UTF8,"text/plain")).GetAwaiter().GetResult();
   using(var bad=Report("invalid",.9)){if(bad.StatusCode!=HttpStatusCode.Forbidden||bridge.Read(out _))throw new InvalidOperationException("Unauthenticated report accepted.");}
   using(var first=Report(secret,.42)){first.EnsureSuccessStatusCode();if(!bridge.Read(out double actual)||actual!=.42)throw new InvalidOperationException("Bridge did not read resumed Spotify volume.");}
   if(!bridge.Set(.8))throw new InvalidOperationException("Bridge did not accept a valid volume command.");
   bridge.Dispose();
   using var restarted=new SpotifyBridge(false,path,endpoint,150);
   WaitFor(()=>restarted.Status=="Waiting for Spotify bridge handshake",restarted);
   using var second=Report(secret,.42);second.EnsureSuccessStatusCode();
   using var received=JsonDocument.Parse(second.Content.ReadAsStringAsync().GetAwaiter().GetResult());
   if(received.RootElement.GetProperty("command").GetString()!=""||!restarted.Read(out double current)||current!=.42)throw new InvalidOperationException("Restart replayed stale slider command.");
  }finally{File.Delete(path);}
 }
 public void Dispose(){
  HttpListener? current;
  lock(gate){disposed=true;current=listener;listener=null;seen=DateTime.MinValue;SignalCommand();}
  try{current?.Close();}catch{}
 }
}