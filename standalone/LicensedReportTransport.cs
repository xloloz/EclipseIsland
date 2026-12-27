using System;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

// The public licensing Worker authenticates the already-activated device, then
// forwards only the signed report via its internal Worker service binding.
// No report credential is packaged, retrieved or saved on the client.
internal static class LicensedReportTransport
{
    internal const string DefaultReceiver="https://eclipse-diagnostics.monzterrocks.workers.dev/report";
    internal const string LicensingServer="https://eclipse-licensing.monzterrocks.workers.dev";
    internal static bool IsDefaultReceiver(string? endpoint)=>string.Equals(endpoint,DefaultReceiver,StringComparison.Ordinal);
    internal static byte[] Proof(string id,string nonce,string report)=>
        SHA256.HashData(Encoding.UTF8.GetBytes("EclipseIsland.Report.v1\n"+id+"\n"+nonce+"\n"+report));
    private static bool IsHex64(string? s)=>s!=null&&System.Text.RegularExpressions.Regex.IsMatch(s,@"\A[a-f0-9]{64}\z");
    internal static async Task<HttpResponseMessage> Send(string licensePath,string report,CancellationToken cancel)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        cancel=deadline.Token;
        var clear=ProtectedData.Unprotect(File.ReadAllBytes(licensePath),Encoding.UTF8.GetBytes("EclipseIsland.License.v1"),DataProtectionScope.CurrentUser);
        string license;
        try{license=Encoding.UTF8.GetString(clear);}finally{Array.Clear(clear,0,clear.Length);}
        if(!IsHex64(license))throw new InvalidOperationException("Invalid saved license");
        string publicKey=await Task.Run(()=>Convert.ToBase64String(DeviceIdentity.ExportPublicKey()),cancel);
        using var handler=new HttpClientHandler{AllowAutoRedirect=false};
        using var http=new HttpClient(handler){Timeout=TimeSpan.FromSeconds(12),MaxResponseContentBufferSize=32768};
        return await Exchange(http,license,publicKey,report,digest=>DeviceIdentity.SignChallenge(digest),cancel);
    }
    internal static async Task<HttpResponseMessage> Exchange(HttpClient http,string license,string publicKey,string report,Func<byte[],byte[]> sign,CancellationToken cancel)
    {
        if(!IsHex64(license)||Encoding.UTF8.GetByteCount(report)>20000)throw new InvalidOperationException("Invalid report request");
        using var challengeBody=new StringContent(JsonSerializer.Serialize(new{license,publicKey}),Encoding.UTF8,"application/json");
        var challengeResponse=await http.PostAsync(LicensingServer+"/challenge",challengeBody,cancel);
        if(!challengeResponse.IsSuccessStatusCode)return challengeResponse;
        string id,nonce;
        using(challengeResponse)
        using(var challenge=JsonDocument.Parse(await challengeResponse.Content.ReadAsStringAsync(cancel)))
        {
            id=challenge.RootElement.GetProperty("id").GetString()??"";
            nonce=challenge.RootElement.GetProperty("nonce").GetString()??"";
        }
        if(!IsHex64(id)||!IsHex64(nonce))throw new InvalidOperationException("Invalid report challenge");
        var digest=Proof(id,nonce,report);
        var signature=Convert.ToBase64String(await Task.Run(()=>sign(digest),cancel));
        using var body=new StringContent(JsonSerializer.Serialize(new{id,signature,report}),Encoding.UTF8,"application/json");
        // The license and public key are sent only to the existing licensing
        // challenge service, never attached to the report or sent to GitHub.
        return await http.PostAsync(LicensingServer+"/report",body,cancel);
    }
    private sealed class FakeHandler : HttpMessageHandler
    {
        internal string Report="",PublicKey="",License="";
        internal RSA Key=null!;
        internal int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken)
        {
            Calls++;
            if(request.RequestUri?.Host!="eclipse-licensing.monzterrocks.workers.dev")throw new InvalidOperationException("Wrong host");
            using var document=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));var p=document.RootElement;
            if(Calls==1)
            {
                if(request.RequestUri.AbsolutePath!="/challenge"||p.GetProperty("license").GetString()!=License||p.GetProperty("publicKey").GetString()!=PublicKey||p.TryGetProperty("report",out _))throw new InvalidOperationException("Challenge failed");
                return new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(new{id=new string('a',64),nonce=new string('b',64)}))};
            }
            if(request.RequestUri.AbsolutePath!="/report"||p.GetProperty("report").GetString()!=Report||p.TryGetProperty("license",out _)||p.TryGetProperty("publicKey",out _)||
               !Key.VerifyData(Proof(new string('a',64),new string('b',64),Report),Convert.FromBase64String(p.GetProperty("signature").GetString()!),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1))
                throw new InvalidOperationException("Report proof failed");
            return new HttpResponseMessage(System.Net.HttpStatusCode.Created){Content=new StringContent("{\"accepted\":true}")};
        }
    }
    internal static string SelfTest()
    {
        using var key=RSA.Create(2048);
        string report="{\"kind\":\"beta-performance\",\"reportId\":\""+new string('A',64)+"\"}";
        using var fake=new FakeHandler{Report=report,PublicKey=Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()),License=new string('d',64),Key=key};
        using var http=new HttpClient(fake);
        using var result=Exchange(http,fake.License,fake.PublicKey,report,bytes=>key.SignData(bytes,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1),CancellationToken.None).GetAwaiter().GetResult();
        if((int)result.StatusCode!=201||fake.Calls!=2||!IsDefaultReceiver(DefaultReceiver)||IsDefaultReceiver(DefaultReceiver+"?x=1")||
           Convert.ToHexString(Proof(new string('a',64),new string('b',64),report))==Convert.ToHexString(Proof(new string('a',64),new string('b',64),report+" ")))
            throw new InvalidOperationException("Licensed reporting transport failed");
        return "Licensed reporting: challenge exchange, report-bound RSA signature, fixed trusted endpoint, no license in report body, and tamper-sensitive proof passed (simulated HTTP).";
    }
}
