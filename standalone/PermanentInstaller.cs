using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;

internal static class PermanentInstaller
{
    internal sealed record Result(string? LaunchPath, string Status, bool Copied);
    private static bool Link(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
    private static bool SamePath(string a, string b) => string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
    private static byte[] Hash(string path) { using var file = File.OpenRead(path); return SHA256.HashData(file); }
    private static bool SameFile(string a, string b) =>
        new FileInfo(a).Length == new FileInfo(b).Length && CryptographicOperations.FixedTimeEquals(Hash(a), Hash(b));
    // Copies only the executable the user is already running, never nearby DLLs.
    // A preexisting installation is never overwritten by this path; upgrades
    // still use the signed manifest updater and its health rollback.
    internal static Result Prepare(string source, string folder)
    {
        source = Path.GetFullPath(source);folder = Path.GetFullPath(folder);
        string target = Path.Combine(folder, "EclipseIsland.exe");
        if (SamePath(source,target)) return new(null,"Installed permanently.",false);
        if (Link(source)) return new(null,"Installation source is a link; no copy made.",false);
        var info = FileVersionInfo.GetVersionInfo(source);
        if (!string.Equals(info.ProductName,"EclipseIsland",StringComparison.OrdinalIgnoreCase) ||
            !Version.TryParse(info.FileVersion,out var version) || version.Major!=6 || version.Minor!=1)
            return new(null,"Unrecognized installation source; no copy made.",false);
        var parent = Path.GetDirectoryName(folder)!;
        if (Directory.Exists(parent) && Link(parent)) return new(null,"Installation parent is a link; no copy made.",false);
        if (Directory.Exists(folder))
        {
            if (Link(folder)) return new(null,"Permanent folder is a link; no copy made.",false);
            if (File.Exists(target))
            {
                if (!Link(target) && SameFile(source,target)) return new(target,"Permanent installation ready.",false);
                return new(null,"Existing installation retained; use the signed updater.",false);
            }
            if (Directory.GetFileSystemEntries(folder).Length != 0)
                return new(null,"Permanent folder contains other files; review it before installing.",false);
        }
        Directory.CreateDirectory(folder);
        if (Link(folder)||Link(parent)) return new(null,"Installation folder is a link; no copy made.",false);
        string stage=Path.Combine(folder,".eclipse-install-"+Guid.NewGuid().ToString("N")+".tmp");
        try
        {
            using (var input=File.OpenRead(source))
            using (var output=new FileStream(stage,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            { input.CopyTo(output);output.Flush(true); }
            if (!SameFile(source,stage)) throw new IOException("Installation hash mismatch");
            File.Move(stage,target,false);
            return new(target,"Verified permanent copy ready.",true);
        }
        finally { try { if(File.Exists(stage))File.Delete(stage); } catch {} }
    }
    internal static string StartupCommand(string path)=>"\""+Path.GetFullPath(path)+"\" --startup";
    // Only repair an existing, explicitly enabled registration for this exact source.
    internal static void RepairStartup(string previous,string target)
    {
        try
        {
            using var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run",true);
            if (key?.GetValue("EclipseIslandStandalone") is string current &&
                string.Equals(current,StartupCommand(previous),StringComparison.OrdinalIgnoreCase))
                key.SetValue("EclipseIslandStandalone",StartupCommand(target),Microsoft.Win32.RegistryValueKind.String);
        }
        catch { /* Optional convenience, not installation success. */ }
    }
    internal static bool EnsureShortcut(string target)
    {
        object? shell=null,link=null;
        try
        {
            string programs=Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            if(string.IsNullOrWhiteSpace(programs)||!Directory.Exists(programs)||Link(programs))return false;
            string path=Path.Combine(programs,"Eclipse Island.lnk");
            if(File.Exists(path))return true; // Never replace user-managed shortcuts.
            var type=Type.GetTypeFromProgID("WScript.Shell");
            if(type==null)return false;
            shell=Activator.CreateInstance(type);if(shell==null)return false;
            dynamic w=shell;link=w.CreateShortcut(path);dynamic shortcut=link;
            shortcut.TargetPath=target;shortcut.WorkingDirectory=Path.GetDirectoryName(target);
            shortcut.Description="Eclipse Island";shortcut.IconLocation=target+",0";shortcut.Save();
            return File.Exists(path);
        }
        catch{return false;}
        finally
        {
            if(link!=null&&System.Runtime.InteropServices.Marshal.IsComObject(link))System.Runtime.InteropServices.Marshal.FinalReleaseComObject(link);
            if(shell!=null&&System.Runtime.InteropServices.Marshal.IsComObject(shell))System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
        }
    }
    internal static string SelfTest()
    {
        string exe=Environment.ProcessPath??throw new InvalidOperationException();
        string root=Path.Combine(Path.GetTempPath(),"EclipseInstaller-"+Guid.NewGuid().ToString("N"));
        try
        {
            string folder=Path.Combine(root,"App");
            var first=Prepare(exe,folder);
            if(!first.Copied||first.LaunchPath==null||!SameFile(exe,first.LaunchPath))
                throw new InvalidOperationException("Verified permanent copy failed.");
            var repeat=Prepare(exe,folder);
            if(repeat.Copied||repeat.LaunchPath!=first.LaunchPath)throw new InvalidOperationException("Idempotence failed.");
            if(Prepare(first.LaunchPath,folder).LaunchPath!=null)throw new InvalidOperationException("Redirect loop.");
            File.WriteAllText(first.LaunchPath,"unrelated existing file");
            if(Prepare(exe,folder).LaunchPath!=null||File.ReadAllText(first.LaunchPath)!="unrelated existing file")
                throw new InvalidOperationException("Existing executable overwritten.");
            File.Delete(first.LaunchPath);File.WriteAllText(Path.Combine(folder,"other.txt"),"preserve");
            if(Prepare(exe,folder).LaunchPath!=null||!File.Exists(Path.Combine(folder,"other.txt")))
                throw new InvalidOperationException("Nonempty folder overwritten.");
            if(!StartupCommand(first.LaunchPath).EndsWith("\" --startup",StringComparison.Ordinal))throw new InvalidOperationException("Startup command.");
            return "Verified single-executable installation, repeat-launch guard, no-overwrite protections, folder preservation and startup command passed.";
        }
        finally{try{Directory.Delete(root,true);}catch{}}
    }
}
