using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

// Official, version-pinned source. No elevation until Windows has verified the
// installer signature AND the expected publisher. Never run unattended setup.
internal static class PawnIoSetup
{
    internal const string Source = "https://github.com/namazso/PawnIO.Setup/releases/download/2.2.0/PawnIO_setup.exe";
    private const long MaxBytes = 25 * 1024 * 1024;
    // Microsoft WinGet community manifest for namazso.PawnIO 2.2.0 (x64 and ARM64).
    internal const string PinnedSha256="1F519A22E47187F70A1379A48CA604981C4FCF694F4E65B734AAA74A9FBA3032";
    internal static bool AllowedRedirect(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && string.IsNullOrEmpty(uri.UserInfo) &&
        (uri.Host.Equals("github.com",StringComparison.OrdinalIgnoreCase) ||
         uri.Host.Equals("release-assets.githubusercontent.com",StringComparison.OrdinalIgnoreCase) ||
         uri.Host.Equals("objects.githubusercontent.com",StringComparison.OrdinalIgnoreCase));
    internal static bool ExpectedPublisher(string status,string publisher) =>
        status=="Valid" && publisher.Equals("namazso.eu",StringComparison.OrdinalIgnoreCase);
    private static async Task DownloadAsync(string path, CancellationToken token)
    {
        using var handler=new HttpClientHandler{AllowAutoRedirect=false};
        using var client=new HttpClient(handler){Timeout=TimeSpan.FromSeconds(60)};
        Uri uri=new(Source);
        for(int redirects=0;redirects<5;redirects++)
        {
            if(!AllowedRedirect(uri))throw new InvalidDataException("Unexpected download destination.");
            using var response=await client.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,token);
            int code=(int)response.StatusCode;
            if(code>=300&&code<400&&response.Headers.Location is Uri next){uri=new Uri(uri,next);continue;}
            response.EnsureSuccessStatusCode();
            if(response.Content.Headers.ContentLength is long size && (size<=0||size>MaxBytes))throw new InvalidDataException("Unexpected installer size.");
            await using var source=await response.Content.ReadAsStreamAsync(token);
            await using var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            byte[] buffer=new byte[65536];long total=0;int count;
            while((count=await source.ReadAsync(buffer.AsMemory(),token))>0)
            {total+=count;if(total>MaxBytes)throw new InvalidDataException("Installer too large.");await output.WriteAsync(buffer.AsMemory(0,count),token);}
            if(total==0)throw new InvalidDataException("Empty installer.");
            return;
        }
        throw new InvalidDataException("Too many installer redirects.");
    }
    // Windows PowerShell is addressed by its full system path. The filename is
    // conveyed by environment variable, never interpreted as script text.
    private static async Task<bool> VerifyAsync(string path,CancellationToken token)
    {
        using(var file=File.OpenRead(path)){string actual=Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(file,token));if(!actual.Equals(PinnedSha256,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Official installer digest differs from the WinGet manifest: "+actual);}
        string powershell=Path.Combine(Environment.SystemDirectory,"WindowsPowerShell","v1.0","powershell.exe");
        var info=new ProcessStartInfo(powershell){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=Environment.SystemDirectory};
        foreach(string arg in new[]{"-NoLogo","-NoProfile","-NonInteractive","-Command",
            "$s=Get-AuthenticodeSignature -LiteralPath $env:ECLIPSE_DRIVER_FILE; if($null -eq $s.SignerCertificate){exit 2}; [Console]::WriteLine($s.Status.ToString()); [Console]::WriteLine($s.SignerCertificate.GetNameInfo([System.Security.Cryptography.X509Certificates.X509NameType]::SimpleName,$false));"})
            info.ArgumentList.Add(arg);
        info.Environment["ECLIPSE_DRIVER_FILE"]=path;
        using var proc=Process.Start(info)??throw new InvalidOperationException("Windows signature check could not start.");
        var stdout=proc.StandardOutput.ReadToEndAsync(token);var stderr=proc.StandardError.ReadToEndAsync(token);
        try{await proc.WaitForExitAsync(token);}catch{try{proc.Kill();}catch{}throw;}
        string[] lines=(await stdout).Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
        string error=await stderr;
        if(proc.ExitCode!=0||lines.Length!=2||!ExpectedPublisher(lines[0],lines[1]))throw new InvalidDataException("Official installer SHA256 matches WinGet; Authenticode verification exit "+proc.ExitCode+", reported status/publisher: "+string.Join(" | ",lines)+", details: "+error.Trim());
        return true;
    }
    internal static async Task<string> InstallAsync(Action<string> progress)
    {
        string dir=Path.Combine(Path.GetTempPath(),"EclipsePawnIO-"+Guid.NewGuid().ToString("N"));
        string file=Path.Combine(dir,"PawnIO_setup.exe");
        try{
            Directory.CreateDirectory(dir);
            using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(2));
            progress("Downloading official PawnIO…");
            await DownloadAsync(file,deadline.Token);
            // Deny writes/deletion throughout verification and launch.
            using(var guard=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                progress("Checking Windows Authenticode signature…");
                if(!await VerifyAsync(file,deadline.Token))return "Installer signature or publisher could not be verified. Nothing was installed. Use the official PawnIO site.";
                progress("Approve Windows and select the signed official edition in setup.");
                var launch=new ProcessStartInfo(file){UseShellExecute=true,Verb="runas",WorkingDirectory=Environment.SystemDirectory};
                using var setup=await Task.Run(()=>Process.Start(launch));
                if(setup==null)return "Windows installer did not start.";
                await setup.WaitForExitAsync();
                if(setup.ExitCode==3010)return "PawnIO requests a Windows restart; restart manually, then check sensors.";
                if(setup.ExitCode!=0)return "Setup exited with code "+setup.ExitCode+". Run compatibility checks again.";
            }
            return "Setup closed. Rechecking driver and available sensors…";
        }
        catch(System.ComponentModel.Win32Exception ex) when(ex.NativeErrorCode==1223){return "Windows permission declined. Driver unchanged.";}
        catch(OperationCanceledException){return "Driver download or verification timed out. Nothing was installed.";}
        catch{return "Official setup could not be completed. No unverified installer was launched. Use driver help if needed.";}
        finally{try{Directory.Delete(dir,true);}catch{}}
    }
    internal static async Task<string> VerifyDownloadOnlyAsync()
    {
        string dir=Path.Combine(Path.GetTempPath(),"EclipsePawnIOVerify-"+Guid.NewGuid().ToString("N"));
        string file=Path.Combine(dir,"PawnIO_setup.exe");
        try{Directory.CreateDirectory(dir);using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(2));await DownloadAsync(file,deadline.Token);using var guard=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read);if(!await VerifyAsync(file,deadline.Token))throw new InvalidDataException("Official installer Authenticode or publisher verification failed.");return "Official PawnIO 2.2.0 downloaded and Windows publisher signature verified; not executed.";}
        finally{try{Directory.Delete(dir,true);}catch{}}
    }
    internal static string SelfTest()
    {
        if(!AllowedRedirect(new Uri(Source))||!AllowedRedirect(new Uri("https://release-assets.githubusercontent.com/test"))||
            AllowedRedirect(new Uri("http://github.com/test"))||AllowedRedirect(new Uri("https://github.com.example.com/test"))||
            AllowedRedirect(new Uri("https://github.com:444/test"))||!ExpectedPublisher("Valid","namazso.eu")||
            ExpectedPublisher("NotTrusted","namazso.eu")||ExpectedPublisher("Valid","Unrelated publisher"))
            throw new InvalidOperationException("Driver source or publisher guard failed.");
        return "Pinned HTTPS driver source and fail-closed signature/publisher rules passed. Interactive setup requires physical Windows testing.";
    }
}
