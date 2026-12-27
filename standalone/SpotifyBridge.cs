using System;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
internal sealed class SpotifyBridge : IDisposable {
 readonly HttpListener listener=new();
 readonly object gate=new();
 string token="";
 public record Track(string Title,string Artist,string Art,double Position,double Duration,bool Playing);
 Track track=new("Spotify","","",0,0,false); string command=""; DateTime commandUntil=DateTime.MinValue; bool supportsPlayback=false; double seek;
 public Track NowPlaying {get{lock(gate)return track;}}
 public bool HasPlayback {get{lock(gate)return (DateTime.UtcNow-seen).TotalSeconds<2&&supportsPlayback;}}
 public bool Control(string action,double position=0){lock(gate){if((DateTime.UtcNow-seen).TotalSeconds>=2||!supportsPlayback)return false;if(action is not ("next" or "previous" or "toggle" or "seek")||!double.IsFinite(position))return false;command=action;commandUntil=DateTime.UtcNow.AddSeconds(2);seek=Math.Max(0,position);id=Math.Max(id+1,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());return true;}}
 double actual,target; DateTime volumePendingUntil=DateTime.MinValue; long id=0; DateTime seen=DateTime.MinValue;
 public SpotifyBridge():this(false){}
 private SpotifyBridge(bool testOnly){
  if(testOnly)return;
  try {
   token=File.ReadAllText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"EclipseIsland","spotify-token.txt")).Trim();
   if(token.Length<40)return;
   listener.Prefixes.Add("http://127.0.0.1:47831/");
   listener.Start(); _=Loop();
  } catch {}
 }
 public bool Read(out double value){lock(gate){value=DateTime.UtcNow<volumePendingUntil?target:actual;return (DateTime.UtcNow-seen).TotalSeconds<2;}}
 public bool Set(double value){lock(gate){if((DateTime.UtcNow-seen).TotalSeconds>=2||!double.IsFinite(value))return false;target=Math.Clamp(value,0,1);volumePendingUntil=DateTime.UtcNow.AddSeconds(2);command="volume";commandUntil=volumePendingUntil;id=Math.Max(id+1,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());return true;}}
 async Task Loop(){
  while(listener.IsListening){
   HttpListenerContext ctx;
   try{ctx=await listener.GetContextAsync().ConfigureAwait(false);}catch{return;}
   try{
    ctx.Response.Headers["Access-Control-Allow-Origin"]="*";
    if(ctx.Request.HttpMethod!="POST"||ctx.Request.Url?.AbsolutePath!="/volume"||ctx.Request.ContentLength64<1||ctx.Request.ContentLength64>2048){ctx.Response.StatusCode=400;continue;}
    using var reader=new StreamReader(ctx.Request.InputStream);
    using var json=JsonDocument.Parse(await reader.ReadToEndAsync().ConfigureAwait(false));
    var root=json.RootElement;
    if(root.GetProperty("token").GetString()!=token){ctx.Response.StatusCode=403;continue;}
    var v=root.GetProperty("volume").GetDouble();if(!double.IsFinite(v)){ctx.Response.StatusCode=400;continue;}
    byte[] bytes;
    bytes=AcceptReport(v,root);
    ctx.Response.ContentType="application/json";await ctx.Response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
   }catch{ctx.Response.StatusCode=400;}finally{ctx.Response.Close();}
  }
 }
 private byte[] AcceptReport(double v,JsonElement root){
  lock(gate){
   if((DateTime.UtcNow-seen).TotalSeconds>=2||DateTime.UtcNow>=commandUntil){command="";volumePendingUntil=DateTime.MinValue;}
   actual=Math.Clamp(v,0,1);if(Math.Abs(actual-target)<.005)volumePendingUntil=DateTime.MinValue;
   seen=DateTime.UtcNow;supportsPlayback=false;
   if(root.TryGetProperty("track",out var t)){
    try{var next=JsonSerializer.Deserialize<Track>(t.GetRawText(),new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
     if(next!=null&&next.Title!=null&&next.Artist!=null&&next.Art!=null&&double.IsFinite(next.Position)&&double.IsFinite(next.Duration)&&next.Duration>=0&&next.Duration<=604800000){track=next with{Position=Math.Clamp(next.Position,0,next.Duration)};supportsPlayback=true;}
    }catch{}
   }
   return Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new{id,volume=target,command,seek}));
  }
 }
 internal static string SelfTest(){
  using var bridge=new SpotifyBridge(true);
  using var report=JsonDocument.Parse("{\"track\":{\"title\":\"Test\",\"artist\":\"Test\",\"art\":\"\",\"position\":1500,\"duration\":2500,\"playing\":true}}");
  if(bridge.Read(out _)||bridge.Set(.4))throw new InvalidOperationException("Unavailable route accepted.");
  bridge.AcceptReport(.2,report.RootElement);
  if(!bridge.HasPlayback||!bridge.Set(.7)||!bridge.Read(out var pending)||pending!=.7)throw new InvalidOperationException("Bridge pending volume failed.");
  using var packet=JsonDocument.Parse(bridge.AcceptReport(.2,report.RootElement));
  if(packet.RootElement.GetProperty("command").GetString()!="volume"||packet.RootElement.GetProperty("volume").GetDouble()!=.7)throw new InvalidOperationException("Bridge command failed.");
  bridge.seen=DateTime.UtcNow.AddSeconds(-3);
  using var reconnected=JsonDocument.Parse(bridge.AcceptReport(.35,report.RootElement));
  if(reconnected.RootElement.GetProperty("command").GetString()!=""||!bridge.Read(out var current)||current!=.35)throw new InvalidOperationException("Reconnect replayed stale volume.");
  return "Spicetify bridge simulation: detection, optimistic slider, command payload, and stale-command-free reconnect passed.";
 }
 public void Dispose(){listener.Close();}
}