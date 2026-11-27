using System;

namespace Recognition.Browser
{
    // Tab-sleep tuning / battery saver (proposal 0013, Phase B2) — the one item the Opera/Brave comparison doc listed as "not built
    // yet": sleeping tabs exist (every background tab is suspended), but there was no panel to tune WHEN and WHICH. These pure rules add
    // that: a mode (suspend as soon as you leave a tab, after an idle delay, or never), and exceptions (keep pinned tabs awake, keep
    // audible tabs awake). The glue (MainWindow.Sleep.cs) feeds in each tab's live state; the suspend/resume mechanism is unchanged.
    //
    // The default is "immediate" with no exceptions, which is exactly today's behaviour, so turning none of this on changes nothing.
    internal readonly record struct SleepSettings(string Mode, int DelayMinutes, bool KeepPinnedAwake, bool KeepAudibleAwake)
    {
        public static readonly SleepSettings Default = new("immediate", 15, false, true);
    }

    internal static class SleepRules
    {
        public const int DelayMin = 1, DelayMax = 180;

        static int Clamp(int v, int lo, int hi) => v < lo ? lo : (v > hi ? hi : v);

        public static string NormalizeMode(string? m) => (m ?? "").Trim().ToLowerInvariant() switch
        {
            "delay" => "delay",
            "never" => "never",
            _ => "immediate",
        };

        public static SleepSettings Normalize(in SleepSettings s) =>
            s with { Mode = NormalizeMode(s.Mode), DelayMinutes = Clamp(s.DelayMinutes, DelayMin, DelayMax) };

        /// <summary>
        /// Should a background tab be suspended now? <paramref name="isActive"/> tabs are never suspended. Pinned/audible tabs are kept
        /// awake only when the matching exception is on. In "immediate" mode an eligible background tab suspends at once; in "delay" mode
        /// only once it has been idle at least DelayMinutes; in "never" mode nothing is suspended.
        /// </summary>
        public static bool ShouldSuspend(bool isActive, bool pinned, bool audible, double idleSeconds, in SleepSettings s)
        {
            if (isActive) return false;
            var n = Normalize(s);
            if (n.Mode == "never") return false;
            if (pinned && n.KeepPinnedAwake) return false;
            if (audible && n.KeepAudibleAwake) return false;
            if (n.Mode == "immediate") return true;
            return idleSeconds >= n.DelayMinutes * 60.0;   // delay
        }

        public static string SettingsJson(in SleepSettings s)
        {
            var n = Normalize(s);
            string js(string x) => System.Text.Json.JsonSerializer.Serialize(x);
            return "\"sleep_mode\":" + js(n.Mode) + ",\"sleep_delay\":" + n.DelayMinutes
                 + ",\"sleep_keep_pinned\":" + (n.KeepPinnedAwake ? "true" : "false")
                 + ",\"sleep_keep_audible\":" + (n.KeepAudibleAwake ? "true" : "false") + ",";
        }

        public static SleepSettings Parse(System.Text.Json.JsonElement r)
        {
            string S(string k, string d) => r.TryGetProperty(k, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() ?? d : d;
            int I(string k, int d) => r.TryGetProperty(k, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.Number && v.TryGetInt32(out var n) ? n : d;
            bool B(string k, bool d) => r.TryGetProperty(k, out var v) ? (v.ValueKind == System.Text.Json.JsonValueKind.True ? true : (v.ValueKind == System.Text.Json.JsonValueKind.False ? false : d)) : d;
            var d = SleepSettings.Default;
            return Normalize(new SleepSettings(S("sleep_mode", d.Mode), I("sleep_delay", d.DelayMinutes), B("sleep_keep_pinned", d.KeepPinnedAwake), B("sleep_keep_audible", d.KeepAudibleAwake)));
        }
    }
}
