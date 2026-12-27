using System;
using System.Collections.Generic;
using System.Linq;

// Only explicitly identifiable Spotify media sessions are eligible. A generic
// browser media ID cannot establish which website is playing.
internal static class SpotifyMediaSelection
{
    internal enum Kind { None, Desktop, NamedSpotify }
    internal sealed record Candidate(string Source, bool Playing, bool Current, bool Retained);
    internal static Kind Identify(string? source)
    {
        if (string.IsNullOrWhiteSpace(source)) return Kind.None;
        string id = source.Trim();
        string leaf = id.Replace('/', '\\').Split('\\').Last();
        if (id.Equals("Spotify", StringComparison.OrdinalIgnoreCase) ||
            leaf.Equals("Spotify.exe", StringComparison.OrdinalIgnoreCase) ||
            id.StartsWith("SpotifyAB.SpotifyMusic_", StringComparison.OrdinalIgnoreCase) ||
            id.StartsWith("SpotifyAB.SpotifyMusic!", StringComparison.OrdinalIgnoreCase) ||
            id.Equals("SpotifyAB.SpotifyMusic", StringComparison.OrdinalIgnoreCase))
            return Kind.Desktop;
        if (id.Equals("Spotify Web Player", StringComparison.OrdinalIgnoreCase) ||
            id.Equals("Spotify.WebPlayer", StringComparison.OrdinalIgnoreCase) ||
            id.Equals("Spotify Music", StringComparison.OrdinalIgnoreCase) ||
            id.Equals("Spotify.Web", StringComparison.OrdinalIgnoreCase))
            return Kind.NamedSpotify;
        return Kind.None;
    }
    internal static int Pick(IReadOnlyList<Candidate> candidates)
    {
        int best = -1, rank = -1;
        for (int i = 0; i < candidates.Count; i++)
        {
            var candidate = candidates[i];
            if (Identify(candidate.Source) == Kind.None) continue;
            // Playing always beats paused. Windows' active Spotify session is
            // preferred, then retain the same session to avoid source flicker.
            int score = (candidate.Playing ? 100 : 0) +
                (candidate.Current ? 10 : 0) + (candidate.Retained ? 5 : 0) +
                (Identify(candidate.Source) == Kind.Desktop ? 1 : 0);
            if (score > rank) { rank = score; best = i; }
        }
        return best;
    }
    internal static bool PreferBridge(bool bridgeAvailable, bool bridgePlaying, Kind nativeKind, bool nativePlaying)
        => bridgeAvailable && (nativeKind == Kind.None || (nativeKind == Kind.Desktop && (bridgePlaying || !nativePlaying)) ||
            (nativeKind == Kind.NamedSpotify && bridgePlaying && !nativePlaying));
    internal static bool SameTrack(string aTitle, string aArtist, string bTitle, string bArtist)
        => !string.IsNullOrWhiteSpace(aTitle) && !string.IsNullOrWhiteSpace(aArtist) &&
            string.Equals(aTitle.Trim(), bTitle.Trim(), StringComparison.OrdinalIgnoreCase) &&
            string.Equals(aArtist.Trim(), bArtist.Trim(), StringComparison.OrdinalIgnoreCase);
    internal static string SelfTest()
    {
        void Expect(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
        Expect(Identify("Spotify.exe") == Kind.Desktop &&
            Identify(@"C:\Users\Test\Spotify\Spotify.exe") == Kind.Desktop &&
            Identify("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify") == Kind.Desktop &&
            Identify("Spotify.WebPlayer") == Kind.NamedSpotify, "Spotify identities");
        foreach (string source in new[] { "Chrome", "msedge.exe", "firefox.exe", "NotSpotify.exe", "YouTubeMusic", "VLC.exe", "Discord" })
            Expect(Identify(source) == Kind.None, "Unrelated player accepted: " + source);
        Expect(Pick(new[] { new Candidate("Chrome", true, true, false), new Candidate("Spotify.exe", false, false, true),
            new Candidate("Spotify.WebPlayer", true, false, false) }) == 2, "Playing Spotify selection");
        Expect(Pick(new[] { new Candidate("Spotify.exe", true, false, true), new Candidate("Spotify.exe", true, true, false) }) == 1,
            "Current Spotify choice");
        Expect(Pick(new[] { new Candidate("Spotify.exe", true, false, false), new Candidate("Spotify.exe", true, false, true) }) == 1,
            "Retained session choice");
        Expect(Pick(new[] { new Candidate("Chrome", true, true, false) }) == -1, "Browser exclusion");
        Expect(PreferBridge(true, true, Kind.None, false) && PreferBridge(true, true, Kind.Desktop, true) &&
            !PreferBridge(true, false, Kind.Desktop, true) && !PreferBridge(true, true, Kind.NamedSpotify, true) &&
            !PreferBridge(false, true, Kind.None, false), "Bridge/native isolation");
        Expect(SameTrack("Title", "Artist", "title", "artist") && !SameTrack("Title", "Artist", "Title", "Other"),
            "Artwork identity");
        return "Spotify-only identity filtering, active/retained selection, browser exclusion, bridge/native isolation and artwork identity passed.";
    }
}
