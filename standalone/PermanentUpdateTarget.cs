using System;
using System.Diagnostics;
using System.IO;

internal static class PermanentUpdateTarget
{
    internal sealed record Target(string Path, Version Version, bool Permanent);
    private static bool Reparse(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
    internal static Target Select(string running, Version runningVersion, string installFolder)
    {
        running = Path.GetFullPath(running);
        string folder = Path.GetFullPath(installFolder);
        string permanent = Path.Combine(folder, "EclipseIsland.exe");
        if (string.Equals(running, permanent, StringComparison.OrdinalIgnoreCase))
            return new(running, runningVersion, true);
        if (!Directory.Exists(folder)) return new(running, runningVersion, false);
        if (Reparse(folder)) throw new IOException("Permanent installation folder is a link; no update was written.");
        if (!File.Exists(permanent)) return new(running, runningVersion, false);
        if (Reparse(permanent)) throw new IOException("Permanent executable is a link; no update was written.");
        var info = FileVersionInfo.GetVersionInfo(permanent);
        if (!string.Equals(info.ProductName, "EclipseIsland", StringComparison.OrdinalIgnoreCase) ||
            !Version.TryParse(info.FileVersion, out var version) || version.Major != 6 || version.Minor != 1)
            throw new IOException("Permanent executable is not a recognized standalone beta; verify it before replacing it.");
        return new(permanent, version, true);
    }

    // If a newer downloaded copy is already running, its exact signed release can
    // still be used to bring an older permanent installation up to date.
    internal static bool Eligible(Version candidate, Version running, Version target)
        => candidate > target && candidate >= running;

    internal static string SelfTest()
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException();
        var version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version!;
        var root = Path.Combine(Path.GetTempPath(), "eclipse-permanent-test-" + Guid.NewGuid().ToString("N"));
        string folder = Path.Combine(root, "App");
        try
        {
            if (Select(exe, version, folder).Permanent) throw new InvalidOperationException("Unexpected permanent target.");
            Directory.CreateDirectory(folder);
            string target = Path.Combine(folder, "EclipseIsland.exe");
            File.WriteAllText(target, "unrelated file");
            bool rejected = false;
            try { Select(exe, version, folder); } catch (IOException) { rejected = true; }
            if (!rejected) throw new InvalidOperationException("Unrecognized file accepted.");
            File.Delete(target);
            File.Copy(exe, target);
            var selected = Select(exe, version, folder);
            if (!selected.Permanent || selected.Path != target || selected.Version != version) throw new InvalidOperationException("Permanent copy was not selected.");
            if (!Eligible(new Version(6, 1, 8, 25), new Version(6, 1, 8, 25), new Version(6, 1, 8, 24)) ||
                Eligible(new Version(6, 1, 8, 24), new Version(6, 1, 8, 25), new Version(6, 1, 8, 23)) ||
                Eligible(version, version, version)) throw new InvalidOperationException("Update version guard failed.");
            return "Permanent target, non-Eclipse file rejection and no-downgrade update selection passed.";
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
