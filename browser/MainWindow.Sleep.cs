using System;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Windows.Threading;

namespace Recognition.Browser
{
    // Tab-sleep tuning / battery saver glue (proposal 0013, Phase B2). Pure decision in SleepRules.cs (tested). This persists the
    // choices, draws the Settings section, and runs a slow timer that suspends background tabs once they pass the idle delay (for the
    // "after a while" mode). The default is "immediate", which is the browser's existing behaviour, so nothing changes until tuned.
    // Suspend/resume itself is unchanged — ShowActiveWebView and this timer both go through SuspendTab.
    public partial class MainWindow
    {
        private SleepSettings _sleep = SleepSettings.Default;
        private DispatcherTimer? _sleepTimer;

        private void LoadSleepSettings(JsonElement r) => _sleep = SleepRules.Parse(r);
        private string SleepSettingsJson() => SleepRules.SettingsJson(_sleep);

        // Used by ShowActiveWebView to decide a background tab, and by the timer below.
        private bool ShouldSleep(BrowserTab t) =>
            SleepRules.ShouldSuspend(false, t.Pinned, t.Audible, (DateTime.UtcNow - t.LastActive).TotalSeconds, _sleep);

        private void EnsureSleepTimer()
        {
            if (_sleepTimer != null) return;
            _sleepTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            _sleepTimer.Tick += (_, __) => SleepTick();
            _sleepTimer.Start();
        }

        // Keep the active (and split-partner) tabs' idle clock fresh, then suspend any background tab that is now past its idle delay.
        private void SleepTick()
        {
            try
            {
                var a = Active; var partner = SplitPartner(a);
                if (a != null) a.LastActive = DateTime.UtcNow;
                if (partner != null) partner.LastActive = DateTime.UtcNow;
                if (_sleep.Mode == "never") return;
                foreach (var t in _tabs.ToList())
                {
                    if (!t.Ready || ReferenceEquals(t, a) || ReferenceEquals(t, partner)) continue;
                    if (ShouldSleep(t)) _ = SuspendTab(t);
                }
            }
            catch { }
        }

        private string SleepSettingsHtml()
        {
            var s = _sleep;
            var sb = new StringBuilder();
            sb.Append("<h1 style='font-size:16px'>Battery &amp; sleeping tabs</h1>");
            sb.Append("<div class='muted' style='margin:2px 0 10px'>Background tabs are put to sleep to save memory and battery. Choose when, and which to keep awake.</div>");

            string mrow(string val, string label, string desc)
            {
                var on = s.Mode == val;
                return "<div class='row'><div><div class='t'>" + Esc(label) + "</div><div class='u'>" + desc + "</div>" +
                       (val == "delay" && on ? "<div style='margin-top:8px;display:flex;align-items:center;gap:10px'><input type='range' min='" + SleepRules.DelayMin + "' max='" + SleepRules.DelayMax + "' step='1' value='" + s.DelayMinutes + "' style='flex:1' oninput=\"this.nextElementSibling.textContent=this.value+' min'\" onchange=\"send('sleep-set:delay='+this.value)\"><span style='min-width:52px;text-align:right'>" + s.DelayMinutes + " min</span></div>" : "") +
                       "</div><div class='ts'><a class='btn" + (on ? "" : " ghost") + "' onclick=\"send('sleep-set:mode=" + val + "')\">" + (on ? "Selected" : "Use") + "</a></div></div>";
            }
            sb.Append(mrow("immediate", "As soon as I leave a tab", "Frees memory the moment a tab goes to the background. Best for battery."));
            sb.Append(mrow("delay", "After a while", "Keeps a tab awake for a bit after you leave it, then sleeps it — good if you switch tabs a lot."));
            sb.Append(mrow("never", "Never (keep every tab awake)", "Uses the most memory; nothing is slept."));

            string tog(bool on, string key, string label, string desc) =>
                "<div class='row'><div><div class='t'>" + Esc(label) + "</div><div class='u'>" + desc + "</div></div>" +
                "<div class='ts'><a class='btn" + (on ? "" : " ghost") + "' onclick=\"send('sleep-set:" + key + "=" + (on ? "0" : "1") + "')\">" + (on ? "On" : "Off") + "</a></div></div>";
            sb.Append(tog(s.KeepPinnedAwake, "keep_pinned", "Keep pinned tabs awake", "Don't sleep tabs you've pinned."));
            sb.Append(tog(s.KeepAudibleAwake, "keep_audible", "Keep tabs playing sound awake", "Don't sleep a tab while it is playing audio."));
            return sb.ToString();
        }

        private void HandleSleepMessage(BrowserTab tab, string msg)
        {
            const string pfx = "sleep-set:";
            if (!msg.StartsWith(pfx, StringComparison.Ordinal)) return;
            var body = msg.Substring(pfx.Length);
            var eq = body.IndexOf('=');
            if (eq <= 0) return;
            var key = body.Substring(0, eq);
            var val = body.Substring(eq + 1);
            bool bv = val == "1" || val.Equals("true", StringComparison.OrdinalIgnoreCase);
            int iv = int.TryParse(val, out var n) ? n : 0;
            var s = _sleep;
            switch (key)
            {
                case "mode": s = s with { Mode = val }; break;
                case "delay": s = s with { DelayMinutes = iv }; break;
                case "keep_pinned": s = s with { KeepPinnedAwake = bv }; break;
                case "keep_audible": s = s with { KeepAudibleAwake = bv }; break;
                default: return;
            }
            _sleep = SleepRules.Normalize(s);
            SaveSettings();
            _actions?.Append("sleep.set", key);
            EnsureSleepTimer();
            if (tab.Internal == "settings") LoadInternal(tab, "settings");
        }
    }
}
