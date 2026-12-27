using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

// Cloudflare Managed OAuth public desktop client. Google and all IdPs run in a
// regular system browser. Neither the WebView nor the app handles passwords.
internal sealed class OwnerOAuthSession
{
    internal const string Resource = "https://eclipse-owner.monzterrocks.workers.dev";
    private const string Team = "purple-bar-ea2d.cloudflareaccess.com";
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("EclipseIsland.OwnerOAuth.v1");
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect=false, UseCookies=false })
    { Timeout=TimeSpan.FromSeconds(30), MaxResponseContentBufferSize=1024*1024 };
    private readonly SemaphoreSlim gate = new(1,1);
    private readonly string path;
    private Saved? saved;
    private string? access;
    private DateTimeOffset expires;
    private bool loaded;
    private Endpoints? endpoints;

    private sealed record Saved(string ClientId,string RefreshToken);
    private sealed record Endpoints(string Authorize,string Token,string Register,string? Revoke);
    internal bool IsRemembered { get; private set; }
    internal bool HasSavedSession => saved!=null || File.Exists(path);

    internal OwnerOAuthSession(string? file=null)
    {
        path=file??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"EclipseIsland","OwnerOAuthSession.v1");
    }

    private static bool ExactHttps(string? value,string host,out Uri? uri)
    {
        return Uri.TryCreate(value,UriKind.Absolute,out uri) && uri.Scheme==Uri.UriSchemeHttps &&
            uri.IsDefaultPort && string.IsNullOrEmpty(uri.UserInfo) && uri.IdnHost.Equals(host,StringComparison.OrdinalIgnoreCase);
    }

    // Never attach an OAuth token to an IdP, redirector, localhost, other
    // subdomain, or Cloudflare's login endpoints.
    internal static bool IsDashboardRequest(string? value) =>
        ExactHttps(value,new Uri(Resource).IdnHost,out var u) && u!=null &&
        !u.AbsolutePath.StartsWith("/cdn-cgi/access/",StringComparison.OrdinalIgnoreCase) &&
        !u.AbsolutePath.StartsWith("/.well-known/",StringComparison.OrdinalIgnoreCase);

    private static bool IsOAuthEndpoint(string? value) =>
        ExactHttps(value,Team,out var u) && u!=null &&
        u.AbsolutePath.StartsWith("/cdn-cgi/access/oauth/",StringComparison.Ordinal) &&
        string.IsNullOrEmpty(u.Query) && string.IsNullOrEmpty(u.Fragment);

    private static string Str(JsonElement e,string name) =>
        e.TryGetProperty(name,out var v)&&v.ValueKind==JsonValueKind.String ? v.GetString()??"" : "";
    private static bool Contains(JsonElement e,string key,string value) =>
        e.TryGetProperty(key,out var a)&&a.ValueKind==JsonValueKind.Array&&a.EnumerateArray().Any(v=>v.ValueKind==JsonValueKind.String&&v.GetString()==value);
    private static bool SafeToken(string value) => value.Length>0&&value.Length<=16384&&value.All(c=>c>32&&c<127);
    private static string B64(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+','-').Replace('/','_');
    internal static string Challenge(string verifier) => B64(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
    private static bool SameResource(string value) => ExactHttps(value,new Uri(Resource).IdnHost,out var u)&&u!=null&&u.AbsolutePath=="/"&&string.IsNullOrEmpty(u.Query)&&string.IsNullOrEmpty(u.Fragment);

    private async Task<Endpoints> DiscoverAsync(CancellationToken ct)
    {
        if(endpoints!=null)return endpoints;
        // Pin the existing Cloudflare team. The protected-resource metadata
        // must also identify exactly this resource and this authorization server.
        using var res=await Http.GetAsync(Resource+"/.well-known/cloudflare-access-protected-resource/",ct);
        if(!res.IsSuccessStatusCode)throw new OwnerOAuthException("Enable Managed OAuth in the Eclipse Owner Center Access application, then retry.");
        using var rdoc=JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
        var r=rdoc.RootElement;
        if(!SameResource(Str(r,"resource"))||
           !r.TryGetProperty("authorization_servers",out var servers)||servers.ValueKind!=JsonValueKind.Array||
           !servers.EnumerateArray().Any(v=>v.ValueKind==JsonValueKind.String&&ExactHttps(v.GetString(),Team,out var u)&&u!=null&&u.AbsolutePath=="/"&&string.IsNullOrEmpty(u.Query)&&string.IsNullOrEmpty(u.Fragment)))
            throw new OwnerOAuthException("Cloudflare did not advertise the expected Owner Center authorization server. Check the Access application settings.");
        using var mres=await Http.GetAsync("https://"+Team+"/.well-known/oauth-authorization-server",ct);
        if(!mres.IsSuccessStatusCode)throw new OwnerOAuthException("Cloudflare Managed OAuth discovery is unavailable. Check the Access application settings.");
        using var md=JsonDocument.Parse(await mres.Content.ReadAsStringAsync(ct));
        var m=md.RootElement;
        var authorize=Str(m,"authorization_endpoint");var token=Str(m,"token_endpoint");
        var register=Str(m,"registration_endpoint");var revoke=Str(m,"revocation_endpoint");
        if(!IsOAuthEndpoint(authorize)||!IsOAuthEndpoint(token)||!IsOAuthEndpoint(register)||
            !Contains(m,"code_challenge_methods_supported","S256")||
            !Contains(m,"grant_types_supported","authorization_code")||
            !Contains(m,"token_endpoint_auth_methods_supported","none"))
            throw new OwnerOAuthException("Cloudflare must allow public OAuth clients with dynamic registration and PKCE. Check Managed OAuth settings.");
        endpoints=new Endpoints(authorize,token,register,IsOAuthEndpoint(revoke)?revoke:null);
        return endpoints;
    }

    private void Load()
    {
        if(loaded)return;
        loaded=true;
        try
        {
            if(!File.Exists(path))return;
            if(new FileInfo(path).Length>65536)throw new IOException("Invalid session size");
            var bytes=ProtectedData.Unprotect(File.ReadAllBytes(path),Entropy,DataProtectionScope.CurrentUser);
            try
            {
                var s=JsonSerializer.Deserialize<Saved>(bytes);
                if(s==null||!SafeToken(s.ClientId)||!SafeToken(s.RefreshToken))throw new IOException("Invalid session");
                saved=s;IsRemembered=true;
            }
            finally{CryptographicOperations.ZeroMemory(bytes);}
        }
        catch{ForgetLocal();}
    }

    private bool Persist(Saved value)
    {
        var temp=path+".tmp";
        byte[]? bytes=null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            bytes=JsonSerializer.SerializeToUtf8Bytes(value);
            File.WriteAllBytes(temp,ProtectedData.Protect(bytes,Entropy,DataProtectionScope.CurrentUser));
            File.Move(temp,path,true);
            return true;
        }
        catch{try{File.Delete(temp);}catch{}return false;}
        finally{if(bytes!=null)CryptographicOperations.ZeroMemory(bytes);}
    }

    private bool ForgetLocal()
    {
        saved=null;access=null;expires=default;IsRemembered=false;
        try{File.Delete(path);File.Delete(path+".tmp");return true;}catch{return false;}
    }

    internal async Task<string?> GetAccessTokenAsync(CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            Load();
            if(access!=null&&expires>DateTimeOffset.UtcNow.AddSeconds(45))return access;
            if(saved==null)return null;
            var e=await DiscoverAsync(ct);
            var current=saved;
            using var response=await Http.PostAsync(e.Token,new FormUrlEncodedContent(new Dictionary<string,string>{
                ["grant_type"]="refresh_token",["refresh_token"]=current.RefreshToken,["client_id"]=current.ClientId
            }),ct);
            if(!response.IsSuccessStatusCode)
            {
                if(response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized)
                {
                    try{using var err=JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));if(Str(err.RootElement,"error") is "invalid_grant" or "invalid_token" or "invalid_client"){ForgetLocal();return null;}}
                    catch(JsonException){}
                }
                throw new OwnerOAuthException("Unable to renew the Cloudflare session. Try Reload or sign in again.");
            }
            using var doc=JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            return AcceptToken(doc.RootElement,current.ClientId,current.RefreshToken);
        }
        finally{gate.Release();}
    }

    private string AcceptToken(JsonElement root,string clientId,string? oldRefresh)
    {
        var token=Str(root,"access_token");var refresh=Str(root,"refresh_token");
        if(!SafeToken(token)||!string.Equals(Str(root,"token_type"),"bearer",StringComparison.OrdinalIgnoreCase)||
            !root.TryGetProperty("expires_in",out var ex)||!ex.TryGetInt32(out int seconds)||seconds<=0||seconds>86400)
            throw new OwnerOAuthException("Cloudflare returned an invalid session. Please sign in again.");
        var resource=Str(root,"resource");
        if(resource.Length>0&&!SameResource(resource))
            throw new OwnerOAuthException("Cloudflare returned a session for a different resource.");
        access=token;expires=DateTimeOffset.UtcNow.AddSeconds(seconds);
        if(refresh.Length==0)refresh=oldRefresh??"";
        if(SafeToken(refresh))
        {
            saved=new Saved(clientId,refresh);
            IsRemembered=Persist(saved);
        }
        else
        {
            // An access-only grant can work, but cannot survive restarting.
            saved=null;IsRemembered=false;
            try{File.Delete(path);}catch{}
        }
        return token;
    }

    internal async Task<string> SignInAsync(Action browserOpened,CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            Load();
            var e=await DiscoverAsync(ct);
            using var wait=CancellationTokenSource.CreateLinkedTokenSource(ct);
            wait.CancelAfter(TimeSpan.FromMinutes(5));
            var token=wait.Token;
            var listener=new TcpListener(IPAddress.Loopback,0);
            listener.Start();
            try
            {
                int port=((IPEndPoint)listener.LocalEndpoint).Port;
                string callback="http://127.0.0.1:"+port+"/callback";
                var registration=JsonSerializer.Serialize(new
                {
                    client_name="Eclipse Island Owner Center",
                    redirect_uris=new[]{callback},token_endpoint_auth_method="none",
                    grant_types=new[]{"authorization_code","refresh_token"},response_types=new[]{"code"},resource=Resource
                });
                using var reg=await Http.PostAsync(e.Register,new StringContent(registration,Encoding.UTF8,"application/json"),token);
                if(!reg.IsSuccessStatusCode)throw new OwnerOAuthException("Cloudflare refused desktop registration. Enable dynamic registration and Allow loopback clients for this Access app.");
                using var rdoc=JsonDocument.Parse(await reg.Content.ReadAsStringAsync(token));
                var client=Str(rdoc.RootElement,"client_id");
                if(!SafeToken(client))throw new OwnerOAuthException("Cloudflare did not return a valid public client.");
                string verifier,challenge;
                do{verifier=B64(RandomNumberGenerator.GetBytes(32));challenge=Challenge(verifier);}while(!char.IsAsciiLetterOrDigit(challenge[0]));
                var state=B64(RandomNumberGenerator.GetBytes(32));
                var url=e.Authorize+"?"+FormQuery(new Dictionary<string,string>{
                    ["client_id"]=client,["redirect_uri"]=callback,["response_type"]="code",
                    ["code_challenge"]=challenge,["code_challenge_method"]="S256",["resource"]=Resource,["state"]=state
                });
                token.ThrowIfCancellationRequested();
                Process.Start(new ProcessStartInfo(url){UseShellExecute=true});
                browserOpened();
                var code=await ReceiveCallbackAsync(listener,port,state,token);
                using var response=await Http.PostAsync(e.Token,new FormUrlEncodedContent(new Dictionary<string,string>{
                    ["grant_type"]="authorization_code",["code"]=code,["client_id"]=client,
                    ["redirect_uri"]=callback,["code_verifier"]=verifier,["resource"]=Resource
                }),token);
                if(!response.IsSuccessStatusCode)throw new OwnerOAuthException("Cloudflare could not complete authorization. Sign in again.");
                using var doc=JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
                token.ThrowIfCancellationRequested();
                loaded=true;
                return AcceptToken(doc.RootElement,client,null);
            }
            finally{listener.Stop();}
        }
        finally{gate.Release();}
    }

    private static string FormQuery(Dictionary<string,string> values)=>string.Join("&",values.Select(p=>Uri.EscapeDataString(p.Key)+"="+Uri.EscapeDataString(p.Value)));

    internal static bool TryCallback(string target,string state,out string? code,out bool denied)
    {
        code=null;denied=false;
        if(!target.StartsWith("/callback?",StringComparison.Ordinal)||target.Contains('#')||target.Length>8192)return false;
        var q=new Dictionary<string,string>(StringComparer.Ordinal);
        try
        {
            foreach(var item in target.Substring(10).Split('&'))
            {
                var parts=item.Split('=',2);
                if(parts.Length!=2)return false;
                string k=Uri.UnescapeDataString(parts[0].Replace('+',' '));
                string v=Uri.UnescapeDataString(parts[1].Replace('+',' '));
                if(!q.TryAdd(k,v))return false;
            }
        }
        catch{return false;}
        if(!q.TryGetValue("state",out var returned)||returned.Length!=state.Length||
            !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(returned),Encoding.UTF8.GetBytes(state)))return false;
        if(q.ContainsKey("error")){denied=true;return true;}
        return q.TryGetValue("code",out code)&&SafeToken(code);
    }

    private static async Task<string> ReceiveCallbackAsync(TcpListener listener,int port,string state,CancellationToken ct)
    {
        while(true)
        {
            using var client=await listener.AcceptTcpClientAsync(ct);
            using var socketTimeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
            socketTimeout.CancelAfter(TimeSpan.FromSeconds(5));
            var token=socketTimeout.Token;
            try
            {
                using var stream=client.GetStream();
                var buf=new byte[8192];int len=0;string request="";
                while(len<buf.Length)
                {
                    int n=await stream.ReadAsync(buf.AsMemory(len,buf.Length-len),token);
                    if(n==0)break;
                    len+=n;request=Encoding.ASCII.GetString(buf,0,len);
                    if(request.Contains("\r\n\r\n",StringComparison.Ordinal))break;
                }
                var lines=request.Split("\r\n",StringSplitOptions.None);
                var start=lines[0].Split(' ');
                bool host=lines.Any(l=>l.Equals("Host: 127.0.0.1:"+port,StringComparison.OrdinalIgnoreCase));
                string? code=null;bool denied=false;
                bool valid=request.Contains("\r\n\r\n",StringComparison.Ordinal)&&host&&start.Length==3&&start[0]=="GET"&&TryCallback(start[1],state,out code,out denied);
                string body=valid?(denied?"Sign-in was not approved. You can return to Eclipse.":"Authorization received. Return to Eclipse Island. You can close this tab."):"Invalid or unrelated callback.";
                var data=Encoding.UTF8.GetBytes(body);
                var headers=Encoding.ASCII.GetBytes("HTTP/1.1 "+(valid?"200 OK":"400 Bad Request")+"\r\nContent-Type: text/plain; charset=utf-8\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\nContent-Length: "+data.Length+"\r\n\r\n");
                // An interrupted browser response must not lose a valid code.
                try{await stream.WriteAsync(headers,token);await stream.WriteAsync(data,token);}catch(IOException){}catch(OperationCanceledException) when(!ct.IsCancellationRequested){}
                if(valid)
                {
                    if(denied)throw new OwnerOAuthException("Sign-in was cancelled or denied by Cloudflare.");
                    return code!;
                }
            }
            catch(OperationCanceledException) when(!ct.IsCancellationRequested){}
            catch(IOException){}
        }
    }

    internal async Task<bool> ProbeAsync(string token,CancellationToken ct)
    {
        using var request=new HttpRequestMessage(HttpMethod.Get,Resource+"/");
        request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
        using var response=await Http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct);
        return response.IsSuccessStatusCode;
    }

    internal async Task<string> SignOutAsync(CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            Load();
            var old=saved;
            bool removed=ForgetLocal();
            if(!removed)return "Could not remove the saved session. Close Eclipse and try again.";
            if(old==null)return "Saved sign-in removed.";
            try
            {
                var e=await DiscoverAsync(ct);
                if(e.Revoke!=null)
                {
                    using var res=await Http.PostAsync(e.Revoke,new FormUrlEncodedContent(new Dictionary<string,string>{
                        ["token"]=old.RefreshToken,["token_type_hint"]="refresh_token",["client_id"]=old.ClientId
                    }),ct);
                    if(res.IsSuccessStatusCode)return "Signed out and saved session removed.";
                }
            }
            catch{}
            return "Saved sign-in removed. Cloudflare revocation could not be confirmed.";
        }
        finally{gate.Release();}
    }

    private static async Task TestLoopbackAsync()
    {
        var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        using var ct=new CancellationTokenSource(TimeSpan.FromSeconds(8));
        try
        {
            int port=((IPEndPoint)listener.LocalEndpoint).Port;
            var completion=ReceiveCallbackAsync(listener,port,"teststate",ct.Token);
            using var testHttp=new HttpClient(new HttpClientHandler{UseProxy=false});
            using var bad=await testHttp.GetAsync("http://127.0.0.1:"+port+"/callback?state=wrong&code=synthetic",ct.Token);
            if(bad.StatusCode!=HttpStatusCode.BadRequest)throw new InvalidOperationException("Invalid OAuth callback accepted");
            using var good=await testHttp.GetAsync("http://127.0.0.1:"+port+"/callback?state=teststate&code=synthetic-code",ct.Token);
            if(!good.IsSuccessStatusCode||await completion!="synthetic-code")throw new InvalidOperationException("Valid OAuth callback failed");
        }
        finally{listener.Stop();}
    }

    internal static string SelfTest()
    {
        if(!IsDashboardRequest(Resource+"/api/licenses")||IsDashboardRequest(Resource+"/cdn-cgi/access/login")||
            IsDashboardRequest(Resource+".evil.invalid/")||IsDashboardRequest("https://evil.invalid@"+new Uri(Resource).IdnHost+"/")||
            IsDashboardRequest("http://"+new Uri(Resource).IdnHost+"/")||IsDashboardRequest("https://accounts.google.com/")||
            !IsOAuthEndpoint("https://"+Team+"/cdn-cgi/access/oauth/token")||IsOAuthEndpoint("https://evil.invalid/cdn-cgi/access/oauth/token")||
            !SameResource(Resource+"/")||SameResource(Resource+"/other")||
            Challenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk")!="E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM"||
            !TryCallback("/callback?state=abc&code=code123","abc",out var c,out var d)||c!="code123"||d||
            TryCallback("/callback?state=bad&code=code123","abc",out _,out _)||
            TryCallback("/callback?state=abc&state=abc&code=code123","abc",out _,out _)||
            TryCallback("/other?state=abc&code=code123","abc",out _,out _)||
            !TryCallback("/callback?state=abc&error=access_denied","abc",out _,out d)||!d)
            throw new InvalidOperationException("Owner OAuth origin, PKCE, resource or state test failed");
        Task.Run(TestLoopbackAsync).GetAwaiter().GetResult();
        var folder=Path.Combine(Path.GetTempPath(),"EclipseOwnerOAuthTest-"+Guid.NewGuid().ToString("N"));
        try
        {
            var file=Path.Combine(folder,"session");
            var test=new OwnerOAuthSession(file);
            if(!test.Persist(new Saved("synthetic-client","synthetic-refresh-token")))throw new InvalidOperationException("DPAPI save failed");
            if(Encoding.UTF8.GetString(File.ReadAllBytes(file)).Contains("synthetic-refresh-token"))throw new InvalidOperationException("Unprotected session");
            var restored=new OwnerOAuthSession(file);restored.Load();
            if(restored.saved?.RefreshToken!="synthetic-refresh-token"||!restored.IsRemembered||!restored.ForgetLocal()||File.Exists(file))throw new InvalidOperationException("DPAPI restore/forget failed");
        }
        finally{try{Directory.Delete(folder,true);}catch{}}
        return "PASS: OAuth PKCE, pinned resource and authority, loopback callback and state/duplicates, DPAPI save/restore/forget (synthetic session).";
    }
}

internal sealed class OwnerOAuthException : Exception
{
    internal OwnerOAuthException(string message):base(message){}
}
