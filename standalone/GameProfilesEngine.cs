using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

internal static class GameProfilesEngine
{
    internal sealed record Target(string Name, int Pid, string? Title=null, string? Launcher=null, long StartTicks=0)
    {
        internal string PreferenceKey { get; } = "gameReduction:" + Name.ToLowerInvariant();
    }

    internal sealed record Candidate(string Name, int Pid, bool HasWindow, string Path, GameInstallCatalog.Identity? Install=null, long StartTicks=0);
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
        "HuntGame","League of Legends","Dota2","TslGame","MonsterHunterWilds","ffxiv_dx11",
        "Wow","WowClassic","Diablo IV","Diablo III64","Hearthstone","SC2_x64","HeroesOfTheStorm_x64",
        "FC26","FC27","fifa23","NFSHeat","NFSUnbound",
        "Roboquest","Hades","Hades2","Stardew Valley","Terraria","Risk of Rain 2",
        "PAYDAY3Client-Win64-Shipping","Satisfactory","FactoryGame-Win64-Shipping","Remnant2-Win64-Shipping",
        "MonsterHunterWorld","Warframe","PathOfExile","PathOfExileSteam","PathOfExile2","DoomEternalx64vk"
    };
    private static readonly string[] Excluded = {
        "launcher","crashreport","crashhandler","uninstall","installer","setup","updater","overlay",
        "helper","webhelper","bootstrap","easyanticheat","battleye","steamservice","crashpad","crashsender","anticheat","redist"
    };

    private static readonly HashSet<string> Clients=new(StringComparer.OrdinalIgnoreCase){
        "steam","steamwebhelper","GameOverlayUI","vrmonitor","vrserver","vrcompositor","wallpaper32","wallpaper64","LosslessScaling","EpicGamesLauncher","EpicWebHelper","EOSOverlayRenderer-Win64-Shipping",
        "Battle.net","Agent","BlizzardBrowser","GalaxyClient","GalaxyClientService","GalaxyOverlay","GOGGalaxy",
        "UbisoftConnect","upc","Uplay","UplayWebCore","EADesktop","EABackgroundService","EAConnect_microsoft",
        "Origin","OriginWebHelperService","RiotClientServices","RiotClientUx","RiotClientUxRender","LeagueClient","LeagueClientUx","LeagueClientUxRender",
        "RockstarService","SocialClubHelper","GamingApp","XboxPcApp","XboxGameBar","GameBar","GameBarFTServer","GamingServices",
        "AmazonGames","Amazon Games","itch","itch-setup","MinecraftLauncher","Playnite","Playnite.DesktopApp","Playnite.FullscreenApp",
        "UnityCrashHandler64","UnityCrashHandler32","CrashReportClient","msedge","chrome","firefox","opera","Discord","Spotify","EclipseIsland"
    };
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    private delegate bool WindowCallback(IntPtr hwnd,IntPtr arg);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback,IntPtr arg);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left,Top,Right,Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd,out Rect rect);
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")] private static extern int GetWindowLong(IntPtr hwnd,int index);
    [DllImport("kernel32.dll",SetLastError=true)] private static extern SafeProcessHandle OpenProcess(uint access,bool inherit,int pid);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern bool QueryFullProcessImageName(SafeProcessHandle process,int flags,StringBuilder name,ref int length);
    private static bool IsKnown(string name)=>Known.Contains(name);
    private static bool IsExcluded(string name)
    {
        if(Clients.Contains(name)||name.Equals("javaw",StringComparison.OrdinalIgnoreCase)||name.Equals("java",StringComparison.OrdinalIgnoreCase))return true;
        foreach(var part in Excluded)if(name.Contains(part,StringComparison.OrdinalIgnoreCase))return true;
        return false;
    }
    private static bool Same(Target? target,Candidate c)=>
        target!=null&&target.Pid==c.Pid&&target.Name.Equals(c.Name,StringComparison.OrdinalIgnoreCase)&&
        (target.StartTicks==0||c.StartTicks==0||target.StartTicks==c.StartTicks);

    internal static Target? Choose(IEnumerable<Candidate> candidates,int foreground,Target? previous)
    {
        Target? retained=null,fallback=null;
        int fallbackScore=-1;
        foreach(var c in candidates)
        {
            if(IsExcluded(c.Name))continue;
            bool same=Same(previous,c),known=IsKnown(c.Name);
            var location=c.Install??GameInstallCatalog.FolderIdentity(c.Path)?.Game;
            // Unknown titles must have an actual visible window and a recognized
            // game location on first discovery (foreground or background).
            if(!known&&!same&&!(c.HasWindow&&location!=null))continue;
            var target=new Target(c.Name,c.Pid,location?.Title??(same?previous?.Title:null),location?.Launcher??(same?previous?.Launcher:null),c.StartTicks);
            if(c.Pid==foreground)return target;
            if(same)retained=target;
            int score=(c.HasWindow?2:0)+(location!=null?1:0);
            if(fallback==null||score>fallbackScore||(score==fallbackScore&&target.Pid<fallback.Pid)){fallback=target;fallbackScore=score;}
        }
        return retained??fallback;
    }

    private static HashSet<int> VisibleWindows(int foreground)
    {
        var result=new HashSet<int>();
        if(foreground>0)result.Add(foreground);
        EnumWindows((hwnd,_)=>{
            try{
                if(!IsWindowVisible(hwnd)||(GetWindowLong(hwnd,-20)&0x80)!=0)return true; // skip tool windows
                bool sizable=GetWindowRect(hwnd,out var rect)&&rect.Right-rect.Left>=160&&rect.Bottom-rect.Top>=90;
                if(sizable||IsIconic(hwnd)){GetWindowThreadProcessId(hwnd,out uint pid);if(pid>0)result.Add((int)pid);}
            }catch{}
            return true;
        },IntPtr.Zero);
        return result;
    }
    private static string ImagePath(int pid)
    {
        // PROCESS_QUERY_LIMITED_INFORMATION: this is metadata only, not access
        // to game memory, injection, process elevation or anti-cheat bypass.
        using var handle=OpenProcess(0x1000,false,pid);
        if(handle.IsInvalid)return "";
        var buffer=new StringBuilder(1024);int length=buffer.Capacity;
        if(QueryFullProcessImageName(handle,0,buffer,ref length))return buffer.ToString();
        if(Marshal.GetLastWin32Error()!=122)return "";
        buffer=new StringBuilder(32768);length=buffer.Capacity;
        return QueryFullProcessImageName(handle,0,buffer,ref length)?buffer.ToString():"";
    }
    internal static Target? Detect()
    {
        lock(ScanGate)
        {
            GetWindowThreadProcessId(GetForegroundWindow(),out uint foreground);
            var windows=VisibleWindows((int)foreground);
            var processes=Process.GetProcesses();
            try{
                var candidates=new List<Candidate>();
                foreach(var process in processes)
                {
                    try{
                        string name=process.ProcessName;int pid=process.Id;
                        if(IsExcluded(name)||pid<=0)continue;
                        bool window=windows.Contains(pid),known=IsKnown(name);
                        bool maybeRetained=observed?.Pid==pid&&observed.Name.Equals(name,StringComparison.OrdinalIgnoreCase);
                        if(!window&&!known&&!maybeRetained)continue;
                        long started=0;
                        try{started=process.StartTime.ToUniversalTime().Ticks;}catch{}
                        var entry=new Candidate(name,pid,window,"",null,started);
                        bool retained=Same(observed,entry);
                        if(!window&&!known&&!retained)continue;
                        // Avoid any path/manifest lookup for non-window background
                        // processes; retained titles already have a local identity.
                        string path=window?ImagePath(pid):"";
                        var identity=GameInstallCatalog.Identify(path);
                        candidates.Add(entry with{Path=path,Install=identity});
                    }catch{/* An exited or access-denied process may go unrecognized. */}
                }
                observed=Choose(candidates,(int)foreground,observed);
                return observed;
            }finally{foreach(var process in processes)process.Dispose();}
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
        var other = new Candidate("ExampleGame", 9, true, @"D:\SteamLibrary\steamapps\common\Example\ExampleGame.exe",null,123);
        var launcher = new Candidate("ExampleLauncher", 8, true, @"C:\Epic Games\Example\ExampleLauncher.exe");
        var unrelated = new Candidate("Browser", 7, true, @"C:\Program Files\Browser\Browser.exe");
        var first = Choose(new[] { rocket, other, launcher, unrelated }, 9, null);
        if (first?.Pid != 9 || Choose(new[] { rocket, other, unrelated }, 7, first)?.Pid != 9 ||
            Choose(new[] { rocket, other }, 2, first)?.Pid != 2 ||
            Choose(new[] { launcher, unrelated }, 8, null) != null ||
            Choose(new[] { other }, 7, null)?.Pid != 9 ||
            Choose(new[] { other with { HasWindow=false } }, 7, null) != null ||
            Choose(new[] { other with { HasWindow=false } }, 7, first)?.Pid != 9 ||
            Choose(new[] { other with { HasWindow=false, StartTicks=456 } }, 7, first) != null ||
            Choose(new[] { other with { Pid=11, HasWindow=false } }, 7, first) != null)
            throw new InvalidOperationException("Game selection or alt-tab retention failed.");
        var epic=new Candidate("win64-shipping",10,true,@"D:\Custom\Example\Game.exe",new GameInstallCatalog.Identity("Epic example","Epic Games"));
        if(Choose(new[]{epic},7,null)?.Title!="Epic example"||
            Choose(new[]{new Candidate("steam",11,true,@"C:\Steam\steam.exe"),new Candidate("GalaxyClient",12,true,@"D:\GOG Games\Example\GalaxyClient.exe"),new Candidate("EpicGamesLauncher",13,true,@"D:\Epic Games\Example\EpicGamesLauncher.exe")},11,null)!=null)
            throw new InvalidOperationException("Launcher exclusion or custom folder detection failed.");
        GameInstallCatalog.SelfTest();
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
        return "Visible foreground/background game selection, local Steam/Epic and other launcher path fixtures, launcher exclusion, process-lifetime retention, exit debounce, and per-game preference passed (simulated processes).";
    }
}
