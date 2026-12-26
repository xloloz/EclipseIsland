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
 Track track=new("Spotify","","",0,0,false); string command=""; bool supportsPlayback=false; double seek;
 public Track NowPlaying {get{lock(gate)return track;}}
 public bool Control(string action,double position=0){lock(gate){if((DateTime.UtcNow-seen).TotalSeconds>=2||!supportsPlayback)return false;command=action;seek=position;id=Math.Max(id+1,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());return true;}}
 double actual,target; DateTime volumePendingUntil=DateTime.MinValue; long id=0; DateTime seen=DateTime.MinValue;
 public SpotifyBridge(){
  try {
   token=File.ReadAllText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"EclipseIsland","spotify-token.txt")).Trim();
   if(token.Length<40)return;
   listener.Prefixes.Add("http://127.0.0.1:47831/");
   listener.Start(); _=Loop();
  } catch {}
 }
 public bool Read(out double value){lock(gate){value=DateTime.UtcNow<volumePendingUntil?target:actual;return (DateTime.UtcNow-seen).TotalSeconds<2;}}
 public bool Set(double value){lock(gate){if((DateTime.UtcNow-seen).TotalSeconds>=2)return false;target=Math.Clamp(value,0,1);volumePendingUntil=DateTime.UtcNow.AddSeconds(2);command="volume";id=Math.Max(id+1,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());return true;}}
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
    var v=root.GetProperty("volume").GetDouble();
    byte[] bytes;
    lock(gate){actual=Math.Clamp(v,0,1);if(Math.Abs(actual-target)<.005)volumePendingUntil=DateTime.MinValue;seen=DateTime.UtcNow;supportsPlayback=root.TryGetProperty("track",out var t);if(supportsPlayback){try{track=JsonSerializer.Deserialize<Track>(t.GetRawText(),new JsonSerializerOptions{PropertyNameCaseInsensitive=true})??track;}catch{}}bytes=Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new{id,volume=target,command,seek}));}
    ctx.Response.ContentType="application/json";await ctx.Response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
   }catch{ctx.Response.StatusCode=400;}finally{ctx.Response.Close();}
  }
 }
 public void Dispose(){listener.Close();}
}