using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

// Read-only, bounded reader for explicitly selected local CSV capture files.
internal static class CaptureTelemetry
{
    internal sealed record Capture(string[] Columns, List<string[]> Rows, long Length, DateTime WriteTimeUtc);
    internal sealed record Frames(string Application, string ProcessId, string SwapChain, int Count, double Fps, double MeanMs, double P95Ms, string LatestSignature, double[] RecentMs);
    const int MaxHeader = 65536;
    const int MaxTail = 196608;

    static string Decode(byte[] bytes, int start, int length)
    {
        try { return new UTF8Encoding(false, true).GetString(bytes, start, length).TrimStart('\uFEFF'); }
        catch (DecoderFallbackException) { return Encoding.Latin1.GetString(bytes, start, length); }
    }
    internal static string[] Split(string line, char separator)
    {
        var result = new List<string>();
        var token = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < line.Length; ++i)
        {
            char ch = line[i];
            if (ch == '"')
            {
                if (quoted && i + 1 < line.Length && line[i + 1] == '"') { token.Append('"'); i++; }
                else quoted = !quoted;
            }
            else if (ch == separator && !quoted) { result.Add(token.ToString().Trim()); token.Clear(); }
            else token.Append(ch);
        }
        if (quoted) return Array.Empty<string>();
        result.Add(token.ToString().Trim());
        return result.ToArray();
    }

    internal static Capture Read(string path)
    {
        // Never accept UNC, URI, device paths or other remote sources.
        var full = Path.GetFullPath(path);
        if (full.StartsWith(@"\\", StringComparison.Ordinal) || full.Length < 3 ||
            full[1] != ':' || new DriveInfo(Path.GetPathRoot(full)!).DriveType != DriveType.Fixed)
            throw new IOException("Choose a log on a local fixed drive.");
        using var file = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        long length = file.Length;
        if (length == 0) throw new IOException("Waiting for CSV data.");
        var headerBytes = new byte[(int)Math.Min(length, MaxHeader)];
        file.ReadExactly(headerBytes);
        if (headerBytes.Length >= 2 && ((headerBytes[0] == 0xFF && headerBytes[1] == 0xFE) ||
            (headerBytes[0] == 0xFE && headerBytes[1] == 0xFF)))
            throw new IOException("Save the capture as UTF-8 CSV.");
        int headerEnd = Array.IndexOf(headerBytes, (byte)'\n');
        if (headerEnd < 0) throw new IOException("CSV header is incomplete.");
        string header = Decode(headerBytes, 0, headerEnd).TrimEnd('\r');
        char separator = Split(header, ';').Length > Split(header, ',').Length ? ';' : ',';
        var columns = Split(header, separator);
        if (columns.Length < 2) throw new IOException("CSV columns unavailable.");
        long start = Math.Max(headerEnd + 1L, length - MaxTail);
        file.Position = start;
        var tail = new byte[(int)(length - start)];
        file.ReadExactly(tail);
        int begin = start > headerEnd + 1L ? Array.IndexOf(tail, (byte)'\n') + 1 : 0;
        int end = Array.LastIndexOf(tail, (byte)'\n');
        var rows = new List<string[]>();
        if (end >= begin && (start == headerEnd + 1L || begin > 0))
        {
            var body = Decode(tail, begin, end - begin + 1);
            foreach (string line in body.Split('\n'))
            {
                if (line.Length == 0) continue;
                var fields = Split(line.TrimEnd('\r'), separator);
                if (fields.Length == columns.Length) rows.Add(fields);
            }
        }
        return new Capture(columns, rows, length, File.GetLastWriteTimeUtc(full));
    }

    static int Column(Capture capture, string name) =>
        Array.FindIndex(capture.Columns, column => string.Equals(column, name, StringComparison.OrdinalIgnoreCase));

    internal static Frames? ReadFrames(Capture capture, string application)
    {
        int app = Column(capture, "Application"), pid = Column(capture, "ProcessID"),
            swap = Column(capture, "SwapChainAddress"), ms = Column(capture, "MsBetweenPresents");
        if (app < 0 || pid < 0 || swap < 0 || ms < 0)
            throw new FormatException("PresentMon log must include Application, ProcessID, SwapChainAddress and MsBetweenPresents.");
        var selected = capture.Rows
            .Where(row => string.Equals(row[app], application.Trim(), StringComparison.OrdinalIgnoreCase))
            .Select(row => (App: row[app], Pid: row[pid], Swap: row[swap], Ms: Parse(row[ms]), Signature: string.Join("\u001f",row)))
            .Where(row => row.Ms is > 0 and <= 10000)
            .TakeLast(300).ToArray();
        if (selected.Length == 0) return null;
        // Use only a single process and swap chain; never add independent streams together.
        string latestPid = selected[^1].Pid;
        var group = selected.Where(row => row.Pid == latestPid).GroupBy(row => row.Swap)
            .OrderByDescending(g => g.Count()).First();
        var values = group.Select(row => row.Ms!.Value).ToArray();
        if (values.Length < 5) return null;
        double mean = values.Average();
        var recent = values.TakeLast(60).ToArray();
        string signature = group.Last().Signature;
        Array.Sort(values);
        return new Frames(application.Trim(), latestPid, group.Key, values.Length,
            1000d / mean, mean, values[(int)Math.Ceiling(values.Length * .95) - 1], signature, recent);
    }

    static double? Parse(string value)
    {
        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) && double.IsFinite(n)) return n;
        // Support decimal comma in semicolon-delimited European sensor exports.
        if (value.Contains(',') && !value.Contains('.') &&
            double.TryParse(value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out n) && double.IsFinite(n)) return n;
        return null;
    }
    internal static double? ReadTemperature(Capture capture, int column)
    {
        if (column < 0 || column >= capture.Columns.Length || capture.Rows.Count == 0) return null;
        // Only accept explicitly Celsius-labelled columns; do not infer units.
        string name = capture.Columns[column];
        if (!name.Contains("°C", StringComparison.OrdinalIgnoreCase) && !name.Contains("[C]", StringComparison.OrdinalIgnoreCase)) return null;
        var value = Parse(capture.Rows[^1][column]);
        return value is >= -40 and <= 150 ? value : null;
    }
    internal static bool IsTemperatureColumn(string name) =>
        name.Contains("°C", StringComparison.OrdinalIgnoreCase) || name.Contains("[C]", StringComparison.OrdinalIgnoreCase);

    internal static void SelfTest()
    {
        var capture = new Capture(new[] { "Application", "ProcessID", "SwapChainAddress", "MsBetweenPresents" },
            new List<string[]>(), 100, DateTime.UtcNow);
        for (int i = 0; i < 10; i++) capture.Rows.Add(new[] { "Game.exe", "42", "0x1", "10" });
        capture.Rows.Add(new[] { "Game.exe", "42", "0x2", "1" });
        capture.Rows.Add(new[] { "Other.exe", "72", "0x1", "1" });
        if (ReadFrames(capture, "game.exe") is not { Count: 10, Fps: 100, MeanMs: 10, P95Ms: 10 } ||
            ReadFrames(capture, "missing.exe") != null ||
            Split("\"Game, name\",\"a\"\"b\",1", ',').Length != 3 ||
            ReadTemperature(new Capture(new[] {"CPU [°C]"},new List<string[]> {new[] {"67,5"}},10,DateTime.UtcNow),0) != 67.5 ||
            ReadTemperature(new Capture(new[] {"CPU [°F]"},new List<string[]> {new[] {"67"}},10,DateTime.UtcNow),0) != null)
            throw new InvalidOperationException("Capture telemetry parsing self-test failed.");
        string testPath=Path.Combine(Path.GetTempPath(),"eclipse-telemetry-"+Guid.NewGuid().ToString("N")+".csv");
        try
        {
            File.WriteAllText(testPath,"Application,ProcessID,SwapChainAddress,MsBetweenPresents\nGame.exe,42,0x1,10\nGame.exe,42,0x1,");
            var test=Read(testPath);
            if(test.Rows.Count!=1 || test.Rows[0][3]!="10")
                throw new InvalidOperationException("Incomplete CSV row was not excluded.");
        }
        finally { File.Delete(testPath); }

    }
}
