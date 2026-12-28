using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

// A separate opt-in from crash reporting. Reuse the existing authenticated HTTPS
// receiver, with exact protocol acknowledgment and no forwarded credentials.
internal sealed class BetaReportSender
{
    private readonly string receiptPath;
    private bool busy, sent;
    private string? pendingBody, pendingId;
    private DateTime nextAttempt=DateTime.MinValue;
    private CancellationTokenSource? active;
    internal BetaReportSender(string receiptPath) { this.receiptPath=receiptPath; }
    internal string Status {get;private set;}="Waiting for stable samples";
    internal void CancelPending()
    {
        active?.Cancel();
        pendingBody=pendingId=null;
        nextAttempt=DateTime.MinValue;
    }
    internal static bool ValidEndpoint(Uri uri)=>uri.IsAbsoluteUri&&uri.Scheme=="https"&&
        string.IsNullOrEmpty(uri.UserInfo)&&string.IsNullOrEmpty(uri.Query)&&string.IsNullOrEmpty(uri.Fragment);
    private bool CoolingDown(DateTime now)
    {
        // Do not persist the report, its identifier, or a hardware fingerprint.
        if(!File.Exists(receiptPath))return false;
        return !long.TryParse(File.ReadAllText(receiptPath),out long ticks)||
            ticks>now.Ticks-TimeSpan.FromMinutes(30).Ticks;
    }
    internal async Task Tick(bool consent,bool configured,bool monitoring,BetaDiagnostics data,Version version,Version windows,
        Func<Uri> endpoint,Action<HttpRequestMessage> auth,Func<string,CancellationToken,Task<HttpResponseMessage>>? relay=null,SmartHealthReport? health=null)
    {
        if(busy)return;
        if(!consent){CancelPending();Status="Performance reporting off";return;}
        if(!configured){CancelPending();Status="Waiting for license or custom receiver credentials";return;}
        if(!monitoring){CancelPending();Status="Paused with resource monitoring";return;}
        if(sent){Status="Performance report accepted this session";return;}
        if(!data.ReadyToShare()){Status="Waiting for stable desktop/game samples";return;}
        var now=DateTime.UtcNow;
        if(now<nextAttempt)return;
        busy=true;
        using var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(relay==null?12:22));
        active=cancel;
        try
        {
            if(CoolingDown(now)){Status="Recently reported · waiting for next session";return;}
            var uri=endpoint();
            if(!ValidEndpoint(uri)){Status="Invalid HTTPS receiver";return;}
            pendingId??=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            pendingBody??=data.UploadJson(version,windows,pendingId,health);
            string reportId=pendingId,body=pendingBody;
            nextAttempt=now.AddMinutes(10);
            Status="Sending performance summary…";
            string result;
            if(relay!=null)
            {
                using var response=await relay(body,cancel.Token);
                result=await ReadAcknowledgment(response,reportId,cancel.Token);
            }
            else
            {
                using var handler=new HttpClientHandler{AllowAutoRedirect=false};
                using var http=new HttpClient(handler){Timeout=TimeSpan.FromSeconds(10)};
                result=await Send(http,uri,body,reportId,auth,cancel.Token);
            }
            if(cancel.IsCancellationRequested)return;
            if(result=="accepted")
            {
                sent=true;pendingBody=pendingId=null;
                // If disk write fails, do not repeat within this process.
                try{File.WriteAllText(receiptPath,DateTime.UtcNow.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture));}
                catch{Status="Performance report accepted · local receipt unavailable";return;}
                Status="Performance report accepted this session";
            }
            else Status=result;
        }
        catch(OperationCanceledException){Status="Performance delivery paused or timed out";}
        catch{nextAttempt=now.AddMinutes(10);Status="Performance delivery unavailable · will retry";}
        finally{active=null;busy=false;}
    }
    internal static async Task<string> Send(HttpClient http,Uri uri,string json,string id,Action<HttpRequestMessage> auth,CancellationToken cancel)
    {
        if(!ValidEndpoint(uri))throw new InvalidOperationException("Invalid receiver");
        using var request=new HttpRequestMessage(HttpMethod.Post,uri){Content=new StringContent(json,Encoding.UTF8,"application/json")};
        auth(request);
        using var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,cancel);
        return await ReadAcknowledgment(response,id,cancel);
    }
    internal static async Task<string> ReadAcknowledgment(HttpResponseMessage response,string id,CancellationToken cancel)
    {
        int status=(int)response.StatusCode;
        if(status==401||status==403)return "Performance report denied · check license or custom credentials";
        if(status==400||status==404||status==422)return "Performance report not accepted · receiver update may be required";
        if(status==503)return "Reporting service unavailable · check licensing relay or receiver";
        if(status!=200&&status!=201)return "Performance receiver HTTP "+status+" · will retry";
        // Do not mistake a sign-in page, generic success, or crash report receipt for acceptance.
        using var stream=await response.Content.ReadAsStreamAsync(cancel);
        byte[] bytes=new byte[1025];int total=0;
        while(total<bytes.Length){int n=await stream.ReadAsync(bytes.AsMemory(total),cancel);if(n==0)break;total+=n;}
        if(total>1024)return "Unexpected performance receiver response";
        try{
            using var document=JsonDocument.Parse(bytes.AsMemory(0,total));
            var root=document.RootElement;
            if(root.ValueKind==JsonValueKind.Object&&root.TryGetProperty("accepted",out var accepted)&&accepted.ValueKind==JsonValueKind.True&&
                root.TryGetProperty("reportId",out var acknowledged)&&acknowledged.ValueKind==JsonValueKind.String&&acknowledged.GetString()==id)
                return "accepted";
        }catch(JsonException){}
        return "Performance receiver did not acknowledge this report";
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        internal int Calls;
        internal System.Net.HttpStatusCode Code=System.Net.HttpStatusCode.Created;
        internal string Body="";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken)
        {
            Calls++;
            if(request.Method!=HttpMethod.Post||request.RequestUri?.Host!="example.invalid"||
                !request.Headers.Contains("CF-Access-Client-Id")||!request.Headers.Contains("CF-Access-Client-Secret")||
                !(await request.Content!.ReadAsStringAsync(cancellationToken)).Contains("beta-performance"))
                throw new InvalidOperationException("Unexpected reporting request");
            return new HttpResponseMessage(Code){Content=new StringContent(Body,Encoding.UTF8,"application/json")};
        }
    }
    internal static string SelfTest()
    {
        void Require(bool condition,string failure){if(!condition)throw new InvalidOperationException(failure);}
        var beta=new BetaDiagnostics();
        beta.ObserveHardware("AMD SECRET_PC",16,32UL*1073741824);
        beta.ObserveInventory("GRAPHICS\nName: NVIDIA SECRET_GPU\n\nNETWORK\nName: PRIVATE_NET");
        var version=new Version(6,1,8,36);
        var windows=new Version(10,0,26300,0);
        Require(!beta.ReadyToShare(),"Empty session scheduled");
        var sample=new SystemTelemetry.Sample(null,.5,300L*1048576,32UL*1073741824,16UL*1073741824);
        for(int i=0;i<=6;i++)beta.Observe(BetaDiagnostics.Activity.GamingReduced,sample,i*20000L);
        Require(beta.ReadyToShare(),"Stable samples not scheduled");
        string id=new string('A',64),json=beta.UploadJson(version,windows,id);
        Require(!json.Contains("SECRET")&&!json.Contains("PRIVATE")&&json.Contains("\"schemaVersion\":1")&&json.Contains("\"gpuVendors\":4"),"Privacy/schema failed");
        string withHealth=beta.UploadJson(version,windows,id,new SmartHealthReport(2,1,1,3,4,5));
        using(var baseline=JsonDocument.Parse(json))
        using(var extended=JsonDocument.Parse(withHealth)){
            Require(!baseline.RootElement.TryGetProperty("health",out _),"Health must not be sent by default");
            var counts=extended.RootElement.GetProperty("health");
            Require(extended.RootElement.GetProperty("schemaVersion").GetInt32()==2&&counts.EnumerateObject().Count()==6&&
                counts.GetProperty("moduleFailures").GetInt32()==2&&counts.GetProperty("uiDelayEvents").GetInt32()==5&&
                !withHealth.Contains("SECRET")&&!withHealth.Contains("PRIVATE"),"Numeric-only health schema");
        }
        using var fake=new FakeHandler();using var http=new HttpClient(fake);
        var uri=new Uri("https://example.invalid/report");
        void Auth(HttpRequestMessage request){request.Headers.Add("CF-Access-Client-Id","fixture.access");request.Headers.Add("CF-Access-Client-Secret","fixture-only");}
        string SendFixture()=>Send(http,uri,json,id,Auth,CancellationToken.None).GetAwaiter().GetResult();
        fake.Body="{\"accepted\":true,\"reportId\":\""+id+"\"}";
        Require(SendFixture()=="accepted","Acknowledgment not recognized");
        fake.Body="{\"accepted\":true,\"reportId\":\"wrong\"}";
        Require(SendFixture()!="accepted","Wrong acknowledgment accepted");
        fake.Code=System.Net.HttpStatusCode.BadRequest;
        Require(SendFixture().Contains("receiver update"),"Legacy receiver status incorrect");
        fake.Code=System.Net.HttpStatusCode.Found;
        Require(SendFixture()!="accepted","Redirect accepted");
        Require(!ValidEndpoint(new Uri("http://example.invalid/report"))&&!ValidEndpoint(new Uri("https://example.invalid/report?secret=x")),"Invalid endpoints accepted");
        var sender=new BetaReportSender(Path.Combine(Path.GetTempPath(),"fixture-"+Guid.NewGuid()+".txt"));
        var disabledEndpointCalls=0;
        sender.Tick(false,true,true,beta,version,windows,()=>{disabledEndpointCalls++;return uri;},Auth).GetAwaiter().GetResult();
        sender.Tick(true,false,true,beta,version,windows,()=>{disabledEndpointCalls++;return uri;},Auth).GetAwaiter().GetResult();
        sender.Tick(true,true,false,beta,version,windows,()=>{disabledEndpointCalls++;return uri;},Auth).GetAwaiter().GetResult();
        Require(disabledEndpointCalls==0,"Consent or pause guard failed");
        return "Performance reporting: explicit consent/pause gates, stable samples, limited schema, HTTPS, credential headers, matching acceptance, legacy receiver and redirect handling passed (simulated HTTP).";
    }
}

