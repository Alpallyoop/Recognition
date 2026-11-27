using System;
using System.Collections.Generic;
using System.Linq;

namespace Recognition.Browser
{
    // Sound options (proposal 0013, Phase B1/B3) — simple, local audio controls: start new tabs muted, and a per-site "always mute"
    // list. The decision is pure and tested here; the glue (MainWindow.Sound.cs) applies it with WebView2's CoreWebView2.IsMuted when a
    // tab is ready and tracks the per-site list.
    internal readonly record struct SoundSettings(bool MuteNewTabs, IReadOnlyList<string> MuteHosts)
    {
        public static readonly SoundSettings Default = new(false, Array.Empty<string>());
    }

    internal static class SoundRules
    {
        // Should a tab for this URL start muted? True when "mute new tabs" is on, or the tab's host is on the always-mute list.
        public static bool InitialMuted(string? url, bool muteNewTabs, IReadOnlyCollection<string> muteHosts)
        {
            if (muteNewTabs) return true;
            var host = SiteBlockRules.HostOf(url ?? "") ?? "";
            if (host.Length == 0) return false;
            foreach (var h in muteHosts)
                if (string.Equals(h, host, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + h, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // Clean a user-entered host into a bare registrable-ish host (reuses the site-block cleaner), or "" if nothing usable.
        public static string CleanHost(string? entry) => SiteBlockRules.CleanEntry(entry ?? "") ?? "";

        public static IReadOnlyList<string> AddHost(IReadOnlyList<string> hosts, string? entry)
        {
            var h = CleanHost(entry);
            if (h.Length == 0 || hosts.Any(x => string.Equals(x, h, StringComparison.OrdinalIgnoreCase))) return hosts;
            var list = hosts.ToList(); list.Add(h); list.Sort(StringComparer.Ordinal); return list;
        }

        public static IReadOnlyList<string> RemoveHost(IReadOnlyList<string> hosts, string? entry)
        {
            var h = CleanHost(entry);
            return hosts.Where(x => !string.Equals(x, h, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        public static string SettingsJson(in SoundSettings s)
        {
            var arr = string.Join(",", s.MuteHosts.Select(h => System.Text.Json.JsonSerializer.Serialize(h)));
            return "\"sound_mute_new\":" + (s.MuteNewTabs ? "true" : "false") + ",\"sound_mute_hosts\":[" + arr + "],";
        }

        public static SoundSettings Parse(System.Text.Json.JsonElement r)
        {
            bool mn = r.TryGetProperty("sound_mute_new", out var v) && v.ValueKind == System.Text.Json.JsonValueKind.True;
            var hosts = new List<string>();
            if (r.TryGetProperty("sound_mute_hosts", out var a) && a.ValueKind == System.Text.Json.JsonValueKind.Array)
                foreach (var el in a.EnumerateArray())
                    if (el.ValueKind == System.Text.Json.JsonValueKind.String)
                    {
                        var h = CleanHost(el.GetString());
                        if (h.Length > 0 && !hosts.Contains(h)) hosts.Add(h);
                    }
            hosts.Sort(StringComparer.Ordinal);
            return new SoundSettings(mn, hosts);
        }
    }
}
