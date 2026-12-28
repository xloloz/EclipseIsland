using System;
using System.Collections.Generic;

internal static class StartupReadiness
{
    internal static bool ApplyDefaults(Dictionary<string, bool> prefs, bool firstRun)
    {
        bool changed = false;
        void Default(string key, bool value) { if (prefs.TryAdd(key, value)) changed = true; }
        foreach (var key in new[] { "autoCheck", "autoDownload", "autoInstall", "instantInstall", "pauseGaming",
            "resourceMonitor", "nativeFps", "autoShowGaming", "smartPerformance", "batterySaver", "gamingReduction", "smartStability", "autoCompatibility", "smartModuleRecovery", "crashRecovery", "autoPermanentInstall", "gameAutoHide", "gameShortcutEnabled", "spotifyWindowsFallback" })
            Default(key, true);
        // Temperature scans only occur in the Gaming tab. Existing explicit choices are respected.
        if (firstRun) Default("gamingLiveTemperature", true);
        foreach (var key in new[] { "remoteDiagnostics", "remoteBetaDiagnostics", "autoCity", "autoWeather", "skiaExperimental" })
            Default(key, false);
        return changed;
    }

    internal static string SelfTest()
    {
        var prefs = new Dictionary<string, bool>();
        if (!ApplyDefaults(prefs, true) || !prefs["gamingLiveTemperature"] || !prefs["spotifyWindowsFallback"] || !prefs["gameAutoHide"] || !prefs["nativeFps"] || !prefs["autoShowGaming"] ||
            !prefs["smartPerformance"] || !prefs["autoCompatibility"] || !prefs["smartModuleRecovery"] || !prefs["crashRecovery"] || !prefs["autoPermanentInstall"] || prefs["remoteDiagnostics"] || prefs["remoteBetaDiagnostics"] || prefs["autoCity"])
            throw new InvalidOperationException("Fresh defaults failed.");
        prefs["spotifyWindowsFallback"]=false; prefs["gameAutoHide"]=false; prefs["gamingLiveTemperature"] = false; prefs["autoShowGaming"] = false; prefs["autoCheck"] = false; prefs["resourceMonitor"] = false; prefs["smartModuleRecovery"] = false; prefs["crashRecovery"] = false;
        ApplyDefaults(prefs, false);
        if (prefs["spotifyWindowsFallback"] || prefs["gameAutoHide"] || prefs["gamingLiveTemperature"] || prefs["autoShowGaming"] || prefs["autoCheck"] || prefs["resourceMonitor"] || prefs["smartModuleRecovery"] || prefs["crashRecovery"])
            throw new InvalidOperationException("Existing settings changed.");
        var existing = new Dictionary<string, bool>();
        ApplyDefaults(existing, false);
        if (existing.ContainsKey("gamingLiveTemperature")) throw new InvalidOperationException("Existing unset temperature preference was changed.");
        return "Fresh-install safe defaults and existing preference preservation passed.";
    }
}

