using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

internal sealed class SpotifyConnectVolume : IDisposable
{
    internal const string DefaultClientId = "d4ef795f2b714f3c8c947f7e18d9ee18"; // Public Eclipse registration. No secret in app.
    internal const string RedirectUri = "http://127.0.0.1:47832/callback";
    private sealed record Account(string ClientId, string DeviceName, string RefreshToken);
    internal sealed record Device(string Id, string Name, int Volume);
    private readonly string path;
    private readonly HttpClient http;
    private readonly SemaphoreSlim serial = new(1, 1);
    private readonly CancellationTokenSource stop = new();
    private Account? account;
    private string accessToken = "";
    private DateTime expires, nextPoll, blockedUntil;
    private Device? device;
    private long verifiedAt=long.MinValue;
    private bool needsAuthorization,polling;
    internal bool NeedsAuthorization=>needsAuthorization;
    internal bool Checking=>polling;
    internal void Wake(){if(!needsAuthorization)nextPoll=DateTime.MinValue;}
    private sealed class TokenRejected : Exception
    {
        internal bool Reauthorize {get;}
        internal TokenRejected(bool reauthorize):base("Spotify token exchange rejected"){Reauthorize=reauthorize;}
    }
    internal bool Configured => account != null;
    internal string ClientId => account?.ClientId ?? DefaultClientId;
    internal string DeviceName => account?.DeviceName ?? Environment.MachineName;
    internal Device? Current => device is Device d && Environment.TickCount64-verifiedAt<=25000 ? d : null;
    internal string Status { get; private set; } = "Not connected. Optional Spotify Premium connection.";
    internal SpotifyConnectVolume()
    {
        http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(12) };
        path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EclipseIsland", "spotify-connect.dat");
        try
        {
            if (File.Exists(path))
            {
                var decoded = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
                account = JsonSerializer.Deserialize<Account>(decoded);
                CryptographicOperations.ZeroMemory(decoded);
                if (account != null && (!ValidClientId(account.ClientId) || string.IsNullOrWhiteSpace(account.RefreshToken))) account = null;
                if (account != null) Status = "Connected account · checking your Spotify device.";
            }
        }
        catch { Status = "Spotify connection could not be restored. Reconnect in Settings."; }
    }
    private SpotifyConnectVolume(HttpMessageHandler fakeHandler)
    {
        http = new HttpClient(fakeHandler);
        path = "";
        account = new Account(new string('a',32),"PC","fixture-only");
    }
    internal static bool ValidClientId(string id) => id.Length == 32 && System.Linq.Enumerable.All(id, Uri.IsHexDigit);
    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    internal static string Challenge(string verifier) => Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
    private void Save(Account value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        byte[] plain = JsonSerializer.SerializeToUtf8Bytes(value);
        try
        {
            var protectedBytes = ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser);
            File.WriteAllBytes(path + ".tmp", protectedBytes); File.Move(path + ".tmp", path, true);
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
        account = value;
    }
    private static string Query(Dictionary<string,string> values) =>
        string.Join("&", System.Linq.Enumerable.Select(values, p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value)));
    private static async Task Reply(HttpListenerContext context, string text)
    {
        byte[] body = Encoding.UTF8.GetBytes(text);
        context.Response.ContentType = "text/plain; charset=utf-8";
        context.Response.Headers["Cache-Control"] = "no-store";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
        context.Response.ContentLength64 = body.Length;
        try { await context.Response.OutputStream.WriteAsync(body); } finally { context.Response.Close(); }
    }
    internal async Task ConnectAsync(string clientId, string deviceName)
    {
        clientId = clientId.Trim(); deviceName = deviceName.Trim();
        if (!ValidClientId(clientId)) { Status = "Enter the 32-character public Spotify Client ID."; return; }
        if (string.IsNullOrWhiteSpace(deviceName) || deviceName.Length > 100) { Status = "Enter your Spotify desktop device name."; return; }
        await serial.WaitAsync(stop.Token);
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            deadline.CancelAfter(TimeSpan.FromMinutes(3));
            string verifier = Base64Url(RandomNumberGenerator.GetBytes(48)), state = Base64Url(RandomNumberGenerator.GetBytes(32));
            using var listener = new HttpListener();
            listener.Prefixes.Add("http://127.0.0.1:47832/");
            listener.Start(); // Only this loopback socket, only during the explicit sign-in.
            var url = "https://accounts.spotify.com/authorize?" + Query(new() {
                ["client_id"] = clientId, ["response_type"] = "code", ["redirect_uri"] = RedirectUri,
                ["code_challenge_method"] = "S256", ["code_challenge"] = Challenge(verifier),
                ["state"] = state, ["scope"] = "user-read-playback-state user-modify-playback-state"
            });
            Status = "Approve the connection in your browser.";
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            string? code = null;
            while (code == null)
            {
                var ctx = await listener.GetContextAsync().WaitAsync(deadline.Token);
                var q = ctx.Request.QueryString;
                if (ctx.Request.HttpMethod != "GET" || ctx.Request.Url?.AbsolutePath != "/callback" ||
                    !string.Equals(q["state"], state, StringComparison.Ordinal))
                { ctx.Response.StatusCode = 400; await Reply(ctx, "This is not the requested sign-in. Return to Eclipse."); continue; }
                if (!string.IsNullOrEmpty(q["error"]) || string.IsNullOrWhiteSpace(q["code"]))
                { await Reply(ctx, "Spotify connection declined. Return to Eclipse."); Status = "Spotify permission was declined."; return; }
                code = q["code"];
                await Reply(ctx, "Spotify authorization received. You can close this tab and return to Eclipse.");
            }
            using var token = await Exchange(new() { ["client_id"] = clientId, ["grant_type"] = "authorization_code",
                ["code"] = code, ["redirect_uri"] = RedirectUri, ["code_verifier"] = verifier }, deadline.Token);
            var root = token.RootElement;
            string refresh = root.GetProperty("refresh_token").GetString() ?? throw new InvalidDataException();
            if (refresh.Length == 0) throw new InvalidDataException();
            var replacement = new Account(clientId, deviceName, refresh);
            SetAccess(root); Save(replacement); blockedUntil = nextPoll = DateTime.MinValue; device = null;needsAuthorization=false;
            Status = "Spotify account connected. Play music on this PC.";
        }
        catch (OperationCanceledException) { Status = "Spotify sign-in cancelled or timed out."; }
        catch { accessToken = ""; expires = DateTime.MinValue; Status = "Spotify connection failed. Check the public Client ID, Redirect URI, account access and browser approval."; }
        finally { serial.Release(); }
    }
    private async Task<JsonDocument> Exchange(Dictionary<string,string> values, CancellationToken cancellation)
    {
        using var data = new FormUrlEncodedContent(values);
        using var response = await http.PostAsync("https://accounts.spotify.com/api/token", data, cancellation);
        if(!response.IsSuccessStatusCode)
        {
            bool rejected=false;
            if((int)response.StatusCode==400|| (int)response.StatusCode==401)
            {
                try{using var error=JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellation));
                    rejected=error.RootElement.TryGetProperty("error",out var reason)&&reason.ValueKind==JsonValueKind.String&&
                        (reason.GetString()=="invalid_grant"||reason.GetString()=="invalid_client");
                }catch(JsonException){}
            }
            if(rejected)throw new TokenRejected(true);
            if((int)response.StatusCode==429)
            {
                var delay=response.Headers.RetryAfter?.Delta??TimeSpan.FromMinutes(1);
                blockedUntil=DateTime.UtcNow.AddSeconds(Math.Clamp(delay.TotalSeconds,30,86400));
            }
            response.EnsureSuccessStatusCode();
        }
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellation));
    }
    private void SetAccess(JsonElement root)
    {
        accessToken = root.GetProperty("access_token").GetString() ?? throw new InvalidDataException();
        if (string.IsNullOrWhiteSpace(accessToken)) throw new InvalidDataException();
        expires = DateTime.UtcNow.AddSeconds(Math.Clamp(root.GetProperty("expires_in").GetInt32(), 30, 86400) - 20);
    }
    private async Task EnsureAccess(CancellationToken ct)
    {
        var current = account ?? throw new InvalidOperationException();
        if (accessToken.Length > 0 && DateTime.UtcNow < expires) return;
        using var json = await Exchange(new() { ["client_id"] = current.ClientId, ["grant_type"] = "refresh_token", ["refresh_token"] = current.RefreshToken }, ct);
        SetAccess(json.RootElement);
        if (json.RootElement.TryGetProperty("refresh_token", out var next) && next.GetString() is string refresh && refresh.Length > 0)
            Save(current with { RefreshToken = refresh });
    }
    private async Task<HttpResponseMessage> Send(HttpMethod method, string route, CancellationToken ct)
    {
        await EnsureAccess(ct);
        using var request = new HttpRequestMessage(method, "https://api.spotify.com/v1/" + route);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return await http.SendAsync(request, ct);
    }
    private async Task<bool> CheckResponse(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return true;
        device = null;
        switch ((int)response.StatusCode)
        {
            case 401: accessToken = ""; blockedUntil=DateTime.UtcNow.AddSeconds(30); Status = "Spotify authorization temporarily rejected; retrying."; break;
            case 403: blockedUntil = DateTime.UtcNow.AddMinutes(5); Status = "Spotify permission denied. Premium and authorized beta access are required."; break;
            case 429:
                string body = await response.Content.ReadAsStringAsync(ct);
                bool quota = body.Contains("QUOTA_EXCEEDED", StringComparison.OrdinalIgnoreCase);
                var wait = response.Headers.RetryAfter?.Delta ??
                    (response.Headers.RetryAfter?.Date is DateTimeOffset d ? d - DateTimeOffset.UtcNow : TimeSpan.FromSeconds(60));
                blockedUntil = DateTime.UtcNow.AddSeconds(Math.Clamp(Math.Max(quota ? 3600 : 30, wait.TotalSeconds), 30, 86400));
                Status = quota ? "Spotify developer quota reached. Paused." : "Spotify rate limit reached. Waiting before retry.";
                break;
            default: blockedUntil = DateTime.UtcNow.AddSeconds(30); Status = "Spotify device unavailable. Retrying later."; break;
        }
        return false;
    }
    // Match exactly one active, controllable computer with the configured local device
    // name. Never choose a speaker, phone, another PC, or an ambiguous match.
    internal static Device? ChooseDevice(JsonElement root, string name)
    {
        if (!root.TryGetProperty("devices", out var devices) || devices.ValueKind != JsonValueKind.Array) return null;
        Device? matched = null;
        foreach (var d in devices.EnumerateArray())
        {
            if (!d.TryGetProperty("name", out var n) || n.GetString() is not string actualName || !string.Equals(actualName, name, StringComparison.OrdinalIgnoreCase) ||
                !d.TryGetProperty("type", out var t) || !string.Equals(t.GetString(), "computer", StringComparison.OrdinalIgnoreCase) ||
                !d.TryGetProperty("is_active", out var active) || active.ValueKind != JsonValueKind.True ||
                !d.TryGetProperty("is_restricted", out var restricted) || restricted.ValueKind != JsonValueKind.False ||
                !d.TryGetProperty("supports_volume", out var supported) || supported.ValueKind != JsonValueKind.True ||
                !d.TryGetProperty("id", out var i) || i.GetString() is not string id || id.Length == 0 ||
                !d.TryGetProperty("volume_percent", out var v) || v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out int volume) || volume < 0 || volume > 100) continue;
            if (matched != null) return null;
            matched = new(id, actualName, volume);
        }
        return matched;
    }
    private async Task<bool> ReadDevice(CancellationToken ct)
    {
        using var first = await Send(HttpMethod.Get, "me/player/devices", ct);
        // A newly restarted client may have a rejected access token. Refresh
        // once, then retry the same read; never spam the API or discard a saved account.
        HttpResponseMessage? retry=null;
        if((int)first.StatusCode==401){device=null;accessToken="";retry=await Send(HttpMethod.Get,"me/player/devices",ct);}
        using var retryResponse=retry;
        var response=retry??first;
        if (!await CheckResponse(response, ct)) return false;
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        device = ChooseDevice(json.RootElement, account!.DeviceName);
        verifiedAt=Environment.TickCount64;
        Status = device == null ? "Play Spotify on the configured PC; device must expose volume control." : $"Direct Spotify volume · {device.Name}";
        return device != null;
    }
    internal async Task PollAsync()
    {
        if (!Configured || needsAuthorization || DateTime.UtcNow < nextPoll || DateTime.UtcNow < blockedUntil || !await serial.WaitAsync(0)) return;
        nextPoll = DateTime.UtcNow.AddSeconds(12);
        polling=true;
        try { if (Configured) await ReadDevice(stop.Token); }
        catch(TokenRejected ex) when(ex.Reauthorize){device=null;needsAuthorization=true;Status="Spotify authorization expired or revoked. Reconnect once.";}
        catch { device = null; nextPoll=DateTime.UtcNow.AddSeconds(15); Status = "Spotify connection temporarily unavailable. Automatically retrying."; }
        finally { polling=false;serial.Release(); }
    }
    internal async Task<bool> SetVolumeAsync(int volume, string expectedDevice, long requestedAt)
    {
        if (!Configured || needsAuthorization || DateTime.UtcNow < blockedUntil || !await serial.WaitAsync(TimeSpan.FromSeconds(2), stop.Token)) return false;
        try
        {
            // Reuse only a recent, exact active desktop verification. Refresh stale devices.
            if (!Configured || DateTime.UtcNow < blockedUntil || Environment.TickCount64-requestedAt>3500 || device?.Id!=expectedDevice) return false;
            if (Environment.TickCount64-verifiedAt>12000 && !await ReadDevice(stop.Token)) return false;
            if (device?.Id!=expectedDevice || Environment.TickCount64-requestedAt>3500) return false;
            using var response = await Send(HttpMethod.Put, $"me/player/volume?volume_percent={Math.Clamp(volume,0,100)}&device_id={Uri.EscapeDataString(expectedDevice)}", stop.Token);
            if (!await CheckResponse(response, stop.Token)) return false;
            // Confirm through the subsequent official read; do not claim device
            // volume changed based solely on a successful command response.
            nextPoll = DateTime.UtcNow.AddMilliseconds(650);
            Status = "Spotify volume command sent; waiting for confirmation.";
            return true;
        }
        catch(TokenRejected ex) when(ex.Reauthorize){device=null;needsAuthorization=true;Status="Spotify authorization expired or revoked. Reconnect once.";return false;}
        catch { device = null; Status = "Spotify volume command failed. Reconnecting automatically.";nextPoll=DateTime.UtcNow.AddSeconds(10);return false; }
        finally { serial.Release(); }
    }
    internal async Task DisconnectAsync()
    {
        await serial.WaitAsync(stop.Token);
        try
        {
            if (File.Exists(path)) File.Delete(path);
            account = null; device = null; accessToken = ""; expires = blockedUntil = nextPoll = DateTime.MinValue;needsAuthorization=false;
            Status = "Disconnected locally. Revoke access in your Spotify account if desired.";
        }
        catch { Status = "Couldn't remove the local connection. Try again."; }
        finally { serial.Release(); }
    }
    internal static string SelfTest()
    {
        if (Challenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk") != "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM")
            throw new InvalidOperationException("PKCE example mismatch.");
        using var json = JsonDocument.Parse("""{"devices":[{"name":"PC","type":"computer","id":"local","is_active":true,"is_restricted":false,"supports_volume":true,"volume_percent":42},{"name":"Phone","type":"smartphone","id":"remote","is_active":true,"is_restricted":false,"supports_volume":true,"volume_percent":12}]}""");
        if (ChooseDevice(json.RootElement,"PC") is not Device d || d.Id!="local" || d.Volume!=42 ||
            ChooseDevice(json.RootElement,"Phone")!=null || ChooseDevice(json.RootElement,"other")!=null ||
            !ValidClientId(new string('a',32)) || ValidClientId("not-an-id"))
            throw new InvalidOperationException("Spotify Connect selection failed.");
        var handler=new RecoveryFixture();
        using(var reconnect=new SpotifyConnectVolume(handler))
        {
            reconnect.PollAsync().GetAwaiter().GetResult();
            if(reconnect.Current?.Volume!=42||handler.Tokens!=2||handler.Devices!=2||reconnect.NeedsAuthorization)
                throw new InvalidOperationException("Spotify 401 refresh recovery failed.");
            reconnect.verifiedAt-=26000;
            if(reconnect.Current!=null)throw new InvalidOperationException("Stale Spotify device accepted.");
            reconnect.Wake();reconnect.PollAsync().GetAwaiter().GetResult();
            if(reconnect.Current?.Volume!=42)throw new InvalidOperationException("Spotify device did not reappear.");
            handler.Limit=true;reconnect.Wake();reconnect.PollAsync().GetAwaiter().GetResult();
            int before=handler.Devices;reconnect.Wake();reconnect.PollAsync().GetAwaiter().GetResult();
            if(reconnect.Current!=null||handler.Devices!=before||reconnect.NeedsAuthorization)
                throw new InvalidOperationException("Spotify retry limit ignored.");
        }
        using(var revoked=new SpotifyConnectVolume(new RecoveryFixture{Revoked=true}))
        {
            revoked.PollAsync().GetAwaiter().GetResult();
            if(!revoked.NeedsAuthorization||revoked.Current!=null||!revoked.Configured)
                throw new InvalidOperationException("Revoked authorization recovery failed.");
        }
        return "Spotify Connect PKCE, exact device selection, 401 refresh, device rediscovery, stale-device expiry, rate-limit backoff and revoked-authorization handling passed (simulated API, no account/network).";
    }
    private sealed class RecoveryFixture : HttpMessageHandler
    {
        internal int Tokens,Devices;
        internal bool Limit,Revoked;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            HttpResponseMessage Response(HttpStatusCode code,string body)=>new(code){Content=new StringContent(body,Encoding.UTF8,"application/json")};
            if(request.RequestUri?.AbsolutePath=="/api/token")
            {
                Tokens++;
                return Task.FromResult(Revoked?Response(HttpStatusCode.BadRequest,"{\"error\":\"invalid_grant\"}"):Response(HttpStatusCode.OK,"{\"access_token\":\"fake\",\"expires_in\":3600}"));
            }
            if(request.RequestUri?.AbsolutePath=="/v1/me/player/devices")
            {
                Devices++;
                if(Limit)return Task.FromResult(Response((HttpStatusCode)429,"{}"));
                return Task.FromResult(Devices==1?Response(HttpStatusCode.Unauthorized,"{}"):Response(HttpStatusCode.OK,"""{"devices":[{"id":"local","name":"PC","type":"Computer","is_active":true,"is_restricted":false,"supports_volume":true,"volume_percent":42}]}"""));
            }
            throw new InvalidOperationException("Unexpected fixture request.");
        }
    }
    public void Dispose() { stop.Cancel(); http.Dispose(); }
}
