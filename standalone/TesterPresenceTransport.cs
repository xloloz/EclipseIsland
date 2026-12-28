using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

// Optional latest-only app presence. Never sends input, process names, game
// activity, diagnostic IDs, location or hardware information. The license is
// authenticated solely at the existing licensing Worker.
internal static class TesterPresenceTransport
{
    private static bool Hex64(string? value)=>value!=null&&Regex.IsMatch(value,@"\A[a-f0-9]{64}\z");
    internal static bool Valid(string status,string version)=>
        status=="off"?version=="":(status=="online"||status=="idle")&&Regex.IsMatch(version,@"\A[0-9]{1,3}(\.[0-9]{1,3}){3}\z");
    internal static byte[] Proof(string id,string nonce,string status,string version)=>
        SHA256.HashData(Encoding.UTF8.GetBytes("EclipseIsland.Presence.v1\n"+id+"\n"+nonce+"\n"+status+"\n"+version));

    internal static async Task<bool> Send(string licensePath,string status,string version,CancellationToken cancel)
    {
        if(!Valid(status,version))return false;
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        deadline.CancelAfter(TimeSpan.FromSeconds(18));cancel=deadline.Token;
        var clear=ProtectedData.Unprotect(File.ReadAllBytes(licensePath),Encoding.UTF8.GetBytes("EclipseIsland.License.v1"),DataProtectionScope.CurrentUser);
        string license;try{license=Encoding.UTF8.GetString(clear);}finally{Array.Clear(clear,0,clear.Length);}
        string publicKey=await Task.Run(()=>Convert.ToBase64String(DeviceIdentity.ExportPublicKey()),cancel);
        using var handler=new HttpClientHandler{AllowAutoRedirect=false};
        using var http=new HttpClient(handler){Timeout=TimeSpan.FromSeconds(10),MaxResponseContentBufferSize=8192};
        return await Exchange(http,license,publicKey,status,version,digest=>DeviceIdentity.SignChallenge(digest),cancel);
    }

    internal static async Task<bool> Exchange(HttpClient http,string license,string publicKey,string status,string version,Func<byte[],byte[]> sign,CancellationToken cancel)
    {
        if(!Hex64(license)||!Valid(status,version))return false;
        string server=LicensedReportTransport.LicensingServer;
        using var challengeBody=new StringContent(JsonSerializer.Serialize(new{license,publicKey}),Encoding.UTF8,"application/json");
        using var challengeResponse=await http.PostAsync(server+"/challenge",challengeBody,cancel);
        if(!challengeResponse.IsSuccessStatusCode)return false;
        using var challenge=JsonDocument.Parse(await challengeResponse.Content.ReadAsStringAsync(cancel));
        string id=challenge.RootElement.GetProperty("id").GetString()??"",nonce=challenge.RootElement.GetProperty("nonce").GetString()??"";
        if(!Hex64(id)||!Hex64(nonce))return false;
        var digest=Proof(id,nonce,status,version);
        string signature=Convert.ToBase64String(await Task.Run(()=>sign(digest),cancel));
        using var body=new StringContent(JsonSerializer.Serialize(new{id,signature,status,version}),Encoding.UTF8,"application/json");
        using var response=await http.PostAsync(server+"/presence",body,cancel);
        if(!response.IsSuccessStatusCode)return false;
        using var result=JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel));
        return result.RootElement.TryGetProperty("accepted",out var accepted)&&accepted.ValueKind==JsonValueKind.True&&
            result.RootElement.TryGetProperty("sharing",out var sharing)&&sharing.ValueKind==(status=="off"?JsonValueKind.False:JsonValueKind.True);
    }

    private sealed class Fixture : HttpMessageHandler
    {
        internal RSA Key=null!;
        internal string Status="online",Version="6.1.8.46";
        internal int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            if(request.RequestUri?.Host!="eclipse-licensing.monzterrocks.workers.dev")throw new InvalidOperationException("Wrong presence host");
            using var document=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));var p=document.RootElement;
            Calls++;
            if(request.RequestUri.AbsolutePath=="/challenge")
            {
                if(p.GetProperty("license").GetString()!=new string('d',64)||p.EnumerateObject().Count()!=2)throw new InvalidOperationException("Invalid challenge envelope");
                return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(new{id=new string('a',64),nonce=new string('b',64)}))};
            }
            if(request.RequestUri.AbsolutePath!="/presence"||p.EnumerateObject().Count()!=4||p.GetProperty("status").GetString()!=Status||
                p.GetProperty("version").GetString()!=Version||!Key.VerifyData(Proof(new string('a',64),new string('b',64),Status,Version),
                    Convert.FromBase64String(p.GetProperty("signature").GetString()!),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1))
                throw new InvalidOperationException("Invalid signed presence envelope");
            return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(new{accepted=true,sharing=Status!="off"}))};
        }
    }
    internal static string SelfTest()
    {
        using var key=RSA.Create(2048);
        foreach(var state in new[]{"online","idle","off"})
        {
            string version=state=="off"?"":"6.1.8.46";
            using var fake=new Fixture{Key=key,Status=state,Version=version};
            using var http=new HttpClient(fake);
            if(!Exchange(http,new string('d',64),Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()),state,version,
                b=>key.SignData(b,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1),CancellationToken.None).GetAwaiter().GetResult()||fake.Calls!=2)
                throw new InvalidOperationException("Presence transport failed");
        }
        if(Valid("gaming","6.1.8.46")||Valid("off","6.1.8.46")||Valid("online","not a version")||
            Convert.ToHexString(Proof(new string('a',64),new string('b',64),"idle","6.1.8.46"))==Convert.ToHexString(Proof(new string('a',64),new string('b',64),"online","6.1.8.46")))
            throw new InvalidOperationException("Presence validation failed");
        return "Optional presence: signed exact online/idle/off envelopes, fixed licensing host, no extra activity data, version validation and explicit opt-out acknowledgment passed.";
    }
}
