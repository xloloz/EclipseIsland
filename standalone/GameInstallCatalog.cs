using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

// Read-only, local game installation hints. Never launch a client, scan disk
// recursively, open game memory, or upload paths, titles or manifests.
internal static class GameInstallCatalog
{
    internal sealed record Identity(string Title, string Launcher);
    internal sealed record Root(string Path, Identity Game);
    private static readonly Dictionary<string,(long Until, Dictionary<string,string> Names)> SteamNames = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string,(long Until, Identity? Game)> PathCache = new(StringComparer.OrdinalIgnoreCase);
    private static List<Root> roots=new();
    private static long rootsUntil;
    private static readonly string[] NonGames = {
        "launcher","epic games launcher","epicgameslauncher","steam","steamworks shared","steamvr","wallpaper engine","lossless scaling",
        "commonredist","_commonredist","directxredist","redistributables","redist","support",
        "social club","socialclub","ubisoft game launcher","ubisoft connect","riot client",
        "battle.net","battle.net launcher","blizzard app","ea desktop","ea app","origin",
        "gog galaxy","galaxy","amazon games app","gaming services","installers","tools"
    };
    private static bool Equal(string a,string b)=>a.Equals(b,StringComparison.OrdinalIgnoreCase);
    private static bool IsNonGame(string name)=>NonGames.Any(x=>Equal(x,name));
    private static string SafeTitle(string name)
    {
        var value=new string(name.Where(c=>!char.IsControl(c)).Take(100).ToArray()).Trim();
        return value;
    }
    // The convention covers Steam's secondary libraries, including custom drives.
    // Other clients' game-only directories are deliberately distinct from client installs.
    internal static (Identity Game,string? SteamApps)? FolderIdentity(string path)
    {
        var parts=path.Replace('/','\\').Split('\\',StringSplitOptions.RemoveEmptyEntries);
        for(int i=0;i<parts.Length-2;i++)
        {
            string launcher="",folder="";int index=i+1;
            if(Equal(parts[i],"steamapps")&&Equal(parts[i+1],"common")){launcher="Steam";index=i+2;}
            else if(Equal(parts[i],"Epic Games"))launcher="Epic Games";
            else if(Equal(parts[i],"GOG Games"))launcher="GOG";
            else if(Equal(parts[i],"XboxGames"))launcher="Xbox";
            else if(Equal(parts[i],"EA Games")||Equal(parts[i],"Origin Games"))launcher="EA";
            else if(Equal(parts[i],"Ubisoft Games"))launcher="Ubisoft Connect";
            else if(Equal(parts[i],"Ubisoft Game Launcher")&&Equal(parts[i+1],"games")){launcher="Ubisoft Connect";index=i+2;}
            else if(Equal(parts[i],"Battle.net Games")||Equal(parts[i],"Blizzard Games"))launcher="Battle.net";
            else if(Equal(parts[i],"Rockstar Games"))launcher="Rockstar";
            else if(Equal(parts[i],"Riot Games"))launcher="Riot";
            else if(Equal(parts[i],"Amazon Games")&& (Equal(parts[i+1],"Library")||Equal(parts[i+1],"Games"))){launcher="Amazon Games";index=i+2;}
            else if(Equal(parts[i],"itch")&&Equal(parts[i+1],"apps")){launcher="itch.io";index=i+2;}
            // Don't treat a launcher, support component, or executable immediately
            // inside the library root as a game.
            if(launcher.Length==0||index>=parts.Length-1)continue;
            folder=parts[index];
            if(IsNonGame(folder)||folder.StartsWith(".",StringComparison.Ordinal))return null;
            string? steamApps=null;
            if(launcher=="Steam")
            {
                int marker=path.Replace('/','\\').IndexOf(@"\steamapps\common\",StringComparison.OrdinalIgnoreCase);
                if(marker>=0)steamApps=path.Replace('/','\\').Substring(0,marker+@"\steamapps".Length);
            }
            return (new Identity(SafeTitle(folder),launcher),steamApps);
        }
        return null;
    }
    private static readonly Regex SteamField = new(@"^\s*""(?<key>installdir|name)""\s*""(?<value>(?:\\.|[^""\\])*)""\s*$",RegexOptions.Multiline|RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
    internal static (string Folder,string Title)? ParseSteamManifest(string text)
    {
        string folder="",title="";
        foreach(Match match in SteamField.Matches(text))
        {
            string value=match.Groups["value"].Value.Replace("\\\"","\"").Replace("\\\\","\\");
            if(Equal(match.Groups["key"].Value,"installdir")&&folder.Length==0)folder=value;
            if(Equal(match.Groups["key"].Value,"name")&&title.Length==0)title=SafeTitle(value);
        }
        return folder.Length>0&&title.Length>0&&!folder.Contains('\\')&&!folder.Contains('/')&&folder!="."&&folder!=".."
            ?(folder,title):null;
    }
    private static string SteamTitle(string steamApps,string folder)
    {
        long now=Environment.TickCount64;
        if(!SteamNames.TryGetValue(steamApps,out var entry)||now>=entry.Until)
        {
            var names=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach(var file in Directory.EnumerateFiles(steamApps,"appmanifest_*.acf").Take(512))
                    try{if(new FileInfo(file).Length<=128*1024&&ParseSteamManifest(File.ReadAllText(file)) is { } m)names[m.Folder]=m.Title;}catch{}
            }catch{}
            if(SteamNames.Count>=16)SteamNames.Clear();
            entry=(now+300000,names);SteamNames[steamApps]=entry;
        }
        return entry.Names.TryGetValue(folder,out string? title)?title:folder;
    }
    internal static Root? ValidRoot(string? directory,string? title,string launcher)
    {
        try{
            if(string.IsNullOrWhiteSpace(directory)||string.IsNullOrWhiteSpace(title)||!System.IO.Path.IsPathFullyQualified(directory)||directory.StartsWith(@"\\",StringComparison.Ordinal))return null;
            string full=System.IO.Path.GetFullPath(directory).TrimEnd('\\','/');
            string? drive=System.IO.Path.GetPathRoot(full);
            if(string.IsNullOrWhiteSpace(drive)||full.Length<=drive.Length||IsNonGame(System.IO.Path.GetFileName(full)))return null;
            foreach(string excluded in new[]{Environment.GetFolderPath(Environment.SpecialFolder.Windows),Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)})
                if(!string.IsNullOrWhiteSpace(excluded)&&Equal(full,excluded.TrimEnd('\\','/')))return null;
            string name=SafeTitle(title);return name.Length==0?null:new Root(full+"\\",new Identity(name,launcher));
        }catch{return null;}
    }
    internal static Identity? MatchRoots(string path,IEnumerable<Root> available)
    {
        Root? best=null;
        foreach(var root in available)
            if(path.StartsWith(root.Path,StringComparison.OrdinalIgnoreCase)&&(best==null||root.Path.Length>best.Path.Length))best=root;
        return best?.Game;
    }
    internal static Root? ParseEpicManifest(string json)
    {
        try{
            using var doc=JsonDocument.Parse(json);var data=doc.RootElement;
            if(data.TryGetProperty("bIsIncompleteInstall",out var incomplete)&&incomplete.ValueKind==JsonValueKind.True)return null;
            string? Field(string key)=>data.TryGetProperty(key,out var value)&&value.ValueKind==JsonValueKind.String?value.GetString():null;
            if(string.IsNullOrWhiteSpace(Field("LaunchExecutable")))return null;
            return ValidRoot(Field("InstallLocation"),Field("DisplayName"),"Epic Games");
        }catch{return null;}
    }
    private static void RefreshRoots(long now)
    {
        if(now<rootsUntil)return;
        rootsUntil=now+120000;
        var next=new List<Root>();
        try{
            var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"Epic","EpicGamesLauncher","Data","Manifests");
            foreach(var file in Directory.EnumerateFiles(folder,"*.item").Take(256))
                try{if(new FileInfo(file).Length<=256*1024&&ParseEpicManifest(File.ReadAllText(file)) is Root root)next.Add(root);}catch{}
        }catch{}
        foreach(var view in new[]{RegistryView.Registry32,RegistryView.Registry64})
        {
            try{
                using var hive=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,view);
                using var products=hive.OpenSubKey(@"SOFTWARE\GOG.com\Games");
                if(products==null)continue;
                foreach(var id in products.GetSubKeyNames().Take(512))
                    try{
                        using var entry=products.OpenSubKey(id);
                        if(entry!=null&&ValidRoot(entry.GetValue("path") as string,entry.GetValue("name") as string,"GOG") is Root root)next.Add(root);
                    }catch{}
            }catch{}
        }
        roots=next;
    }
    internal static Identity? Identify(string path)
    {
        if(string.IsNullOrWhiteSpace(path))return null;
        long now=Environment.TickCount64;
        if(PathCache.TryGetValue(path,out var cached)&&now<cached.Until)return cached.Game;
        Identity? identity=null;
        var folder=FolderIdentity(path);
        if(folder.HasValue){
            identity=folder.Value.Game;
            if(folder.Value.SteamApps is string steam)identity=identity with{Title=SteamTitle(steam,identity.Title)};
        }
        else {
            RefreshRoots(now);
            identity=MatchRoots(path,roots);
        }
        if(PathCache.Count>=512)PathCache.Clear();
        PathCache[path]=(now+120000,identity);
        return identity;
    }
    internal static void SelfTest()
    {
        void Expect(bool condition,string name){if(!condition)throw new InvalidOperationException("Game catalog: "+name);}
        Expect(FolderIdentity(@"D:\CustomSteam\steamapps\common\Example Quest\bin\game.exe")?.Game.Launcher=="Steam","secondary Steam library");
        foreach(var pair in new[]{(@"E:\Epic Games\Example\Game.exe","Epic Games"),(@"D:\GOG Games\Example\Game.exe","GOG"),(@"E:\XboxGames\Example\Content\Game.exe","Xbox"),(@"D:\EA Games\Example\Game.exe","EA"),(@"C:\Program Files (x86)\Ubisoft\Ubisoft Game Launcher\games\Example\Game.exe","Ubisoft Connect"),(@"D:\Battle.net Games\Example\Game.exe","Battle.net"),(@"D:\Rockstar Games\Example\Game.exe","Rockstar"),(@"D:\Riot Games\Example\Game.exe","Riot"),(@"D:\itch\apps\Example\Game.exe","itch.io")})
            Expect(FolderIdentity(pair.Item1)?.Game.Launcher==pair.Item2,pair.Item2);
        foreach(var path in new[]{@"C:\Program Files\Epic Games\Launcher\Portal\EpicGamesLauncher.exe",@"C:\Steam\steamapps\common\Steamworks Shared\setup.exe",@"C:\Program Files\WindowsApps\Browser\browser.exe",@"C:\Rockstar Games\Social Club\service.exe",@"C:\Riot Games\Riot Client\RiotClientServices.exe",@"C:\Program Files\Microsoft\app.exe"})
            Expect(FolderIdentity(path)==null,"excluded "+path);
        var parsed=ParseSteamManifest("\"AppState\"\n{\n \"name\" \"A Test Game\"\n \"installdir\" \"Example Quest\"\n}");
        Expect(parsed.HasValue&&parsed.Value.Folder=="Example Quest"&&parsed.Value.Title=="A Test Game","Steam title");
        var epic=ParseEpicManifest("""{"InstallLocation":"D:\\Custom\\Example","DisplayName":"Epic title","LaunchExecutable":"Game.exe"}""");
        Expect(epic!=null&&MatchRoots(@"D:\Custom\Example\Win64\Game.exe",new[]{epic!})?.Title=="Epic title","custom Epic path");
        Expect(MatchRoots(@"D:\Custom\ExampleOther\app.exe",new[]{epic!})==null,"directory boundary");
        Expect(ParseEpicManifest("""{"InstallLocation":"D:\\Custom\\Example","DisplayName":"Epic title","LaunchExecutable":"Game.exe","bIsIncompleteInstall":true}""")==null,"incomplete installation");
    }
}
