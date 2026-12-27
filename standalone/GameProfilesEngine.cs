using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

internal static class GameProfilesEngine
{
    internal sealed record Target(string Name, int Pid)
    {
        internal string PreferenceKey { get; } = "gameReduction:" + Name.ToLowerInvariant();
    }

    internal sealed record Candidate(string Name, int Pid, bool HasWindow, string Path);
    private static readonly object ScanGate = new();
    private static Target? observed;
    private static readonly HashSet<string> Known = new(StringComparer.OrdinalIgnoreCase) {
        "VRChat","GTA5","GTA5_Enhanced","GTA6","FortniteClient-Win64-Shipping","r5apex","cs2",
        "valorant-win64-shipping","Minecraft.Windows","eldenring","cod","Overwatch","RocketLeague",
        "RobloxPlayerBeta","Cyberpunk2077","RDR2","Starfield","RainbowSix","Destiny2",
        "Marvel-Win64-Shipping","helldivers2","Fallout4","SkyrimSE","ForzaHorizon5",
        "HaloInfinite","Warframe.x64","DeadByDaylight-Win64-Shipping","BaldursGate3","bg3",
        "bg3_dx11","Beat Saber","BONELAB","Half-Life Alyx","hlvr","HogwartsLegacy",
        "TheFinals","Discovery","Palworld-Win64-Shipping","RustClient","EscapeFromTarkov",
        "HuntGame","League of Legends","Dota2","TslGame","MonsterHunterWilds","ffxiv_dx11"
    };
    private static readonly string[] Excluded = {
        "launcher","crashreport","crashhandler","uninstall","installer","setup","updater","overlay",
        "helper","webhelper","bootstrap","easyanticheat","battleye","steamservice"
    };

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    private static bool IsKnown(string name) => Known.Contains(name);
    private static bool IsGameFolder(string path) =>
        path.Contains(@"\steamapps\common\", StringComparison.OrdinalIgnoreCase) ||
        path.Contains(@"\Epic Games\", StringComparison.OrdinalIgnoreCase) ||
        path.Contains(@"\XboxGames\", StringComparison.OrdinalIgnoreCase);
    private static bool IsExcluded(string name)
    {
        if (name.Equals("javaw", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("java", StringComparison.OrdinalIgnoreCase)) return true;
        foreach (var part in Excluded)
            if (name.Contains(part, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
    private static bool Same(Target? target, Candidate c) =>
        target != null && target.Pid == c.Pid && target.Name.Equals(c.Name, StringComparison.OrdinalIgnoreCase);

    internal static Target? Choose(IEnumerable<Candidate> candidates, int foreground, Target? previous)
    {
        Target? retained = null, fallback = null;
        foreach (var c in candidates)
        {
            if (IsExcluded(c.Name)) continue;
            bool same = Same(previous, c);
            bool known = IsKnown(c.Name);
            // Unknown processes are only first recognized with a foreground game window
            // in a game installation folder. Remember the recognized process across alt-tab.
            if (!known && !same && !(c.Pid == foreground && c.HasWindow && IsGameFolder(c.Path))) continue;
            var target = new Target(c.Name, c.Pid);
            if (c.Pid == foreground) return target;
            if (same) retained = target;
            if (fallback == null || target.Pid < fallback.Pid) fallback = target;
        }
        return retained ?? fallback;
    }

    internal static Target? Detect()
    {
        lock (ScanGate)
        {
            GetWindowThreadProcessId(GetForegroundWindow(), out uint foreground);
            var processes = Process.GetProcesses();
            try
            {
                var candidates = new List<Candidate>();
                foreach (var process in processes)
                {
                    try
                    {
                        string name = process.ProcessName;
                        int pid = process.Id;
                        if (IsExcluded(name)) continue;
                        string path = "";
                        bool hasWindow = false;
                        if (!IsKnown(name) && !(observed?.Pid == pid && observed.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                        {
                            if (pid != (int)foreground) continue;
                            hasWindow = process.MainWindowHandle != IntPtr.Zero;
                            if (hasWindow) path = process.MainModule?.FileName ?? "";
                        }
                        candidates.Add(new Candidate(name, pid, hasWindow, path));
                    }
                    catch { /* Access-denied and exited processes are not actionable. */ }
                }
                observed = Choose(candidates, (int)foreground, observed);
                return observed;
            }
            finally { foreach (var process in processes) process.Dispose(); }
        }
    }

    internal static Target? Debounce(Target? current, Target? candidate, ref int misses)
    {
        if (candidate != null) { misses = 0; return candidate; }
        misses = Math.Min(2, misses + 1);
        return misses < 2 ? current : null;
    }

    internal static bool ShouldReduce(bool running, bool masterEnabled, Target? game, Func<string, bool> enabled) =>
        running && masterEnabled && (game == null || enabled(game.PreferenceKey));

    internal static string SelfTest()
    {
        var rocket = new Candidate("RocketLeague", 2, true, "");
        var other = new Candidate("ExampleGame", 9, true, @"C:\Steam\steamapps\common\Example\ExampleGame.exe");
        var launcher = new Candidate("ExampleLauncher", 8, true, @"C:\Epic Games\Example\ExampleLauncher.exe");
        var unrelated = new Candidate("Browser", 7, true, @"C:\Program Files\Browser\Browser.exe");
        var first = Choose(new[] { rocket, other, launcher, unrelated }, 9, null);
        if (first?.Pid != 9 || Choose(new[] { rocket, other, unrelated }, 7, first)?.Pid != 9 ||
            Choose(new[] { rocket, other }, 2, first)?.Pid != 2 ||
            Choose(new[] { launcher, unrelated }, 8, null) != null ||
            Choose(new[] { other }, 7, null) != null ||
            Choose(new[] { other with { Pid = 11 } }, 7, first) != null)
            throw new InvalidOperationException("Game selection or alt-tab retention failed.");
        int misses = 0;
        var target = new Target("RocketLeague", 2);
        if (Debounce(target, null, ref misses) != target || Debounce(target, null, ref misses) != null ||
            Debounce(null, target, ref misses) != target || misses != 0)
            throw new InvalidOperationException("Game exit debounce failed.");
        var saved = new Dictionary<string, bool> { [target.PreferenceKey] = false };
        bool Enabled(string key) => !saved.TryGetValue(key, out var value) || value;
        if (target.PreferenceKey != "gameReduction:rocketleague" || ShouldReduce(true, true, target, Enabled) ||
            !ShouldReduce(true, true, first, Enabled) || ShouldReduce(true, false, first, Enabled) ||
            ShouldReduce(false, true, first, Enabled) || !ShouldReduce(true, true, null, Enabled))
            throw new InvalidOperationException("Game profile preference failed.");
        return "Foreground selection, safe launcher heuristic, alt-tab retention, exit debounce, and per-game preference/master switch passed (simulated processes).";
    }
}
