using System;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace Recognition.Browser
{
    // Video / audio enhancements glue (proposal 0013, Phase B1). The pure settings model, bounds and the injected content script live
    // in MediaRules.cs (tested); this partial loads/saves the toggles, injects the script into every document (local only — nothing is
    // fetched and nothing calls home, so this holds Recognition's "no telemetry" line), draws the Settings section, and applies changes.
    // Injection re-registers for future document loads (like the fingerprint shield), so a change takes effect on the next page load.
    public partial class MainWindow
    {
        private MediaSettings _media = MediaSettings.Default;

        private void LoadMediaSettings(JsonElement r) => _media = MediaRules.Parse(r);
        private string MediaSettingsJson() => MediaRules.SettingsJson(_media);

        // Inject (or clear) the media content script for one tab. Mirrors RegisterShieldAsync: remove the old script, add the current
        // one if any feature is on. Applies to documents created from here on (the next load/reload picks it up).
        private async Task RegisterMediaAsync(BrowserTab tab)
        {
            try
            {
                var core = tab.Web?.CoreWebView2; if (core == null) return;
                if (tab.MediaScriptId != null) { core.RemoveScriptToExecuteOnDocumentCreated(tab.MediaScriptId); tab.MediaScriptId = null; }
                var js = MediaRules.ContentScript(_media);
                if (js.Length > 0) tab.MediaScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(js);
            }
            catch { }
        }

        private async void RefreshMediaAll()
        {
            foreach (var t in _tabs.ToList()) if (t.Ready) await RegisterMediaAsync(t);
        }

        // The Settings section. Each feature is an independent toggle; sliders appear once their feature is on.
        private string MediaSettingsHtml()
        {
            var m = _media;
            var sb = new StringBuilder();
            string tog(bool on, string key) =>
                "<div class='ts'><a class='btn" + (on ? "" : " ghost") + "' onclick=\"send('media-set:" + key + "=" + (on ? "0" : "1") + "')\">" + (on ? "On" : "Off") + "</a></div>";
            string slider(string key, int val, int lo, int hi, int step, string suffix) =>
                "<div style='margin-top:8px;display:flex;align-items:center;gap:10px'>" +
                "<input type='range' min='" + lo + "' max='" + hi + "' step='" + step + "' value='" + val + "' style='flex:1' " +
                "oninput=\"this.nextElementSibling.textContent=this.value+'" + suffix + "'\" " +
                "onchange=\"send('media-set:" + key + "='+this.value)\"><span style='min-width:52px;text-align:right'>" + val + suffix + "</span></div>";

            sb.Append("<h1 style='font-size:16px'>Video</h1>");
            sb.Append("<div class='muted' style='margin:2px 0 10px'>All of these run on your machine, on the page itself — nothing is sent anywhere. Changes take effect the next time a page loads.</div>");

            sb.Append("<div class='row'><div><div class='t'>Lucid mode — sharpen videos</div><div class='u'>Sharpens video playback with a local filter (and a gentle contrast/colour lift). Strength is yours to set.</div>" +
                      (m.Lucid ? slider("sharpen", m.Sharpen, MediaRules.SharpenMin, MediaRules.SharpenMax, 5, "") : "") +
                      (m.Lucid ? "<div class='u' style='margin-top:6px'>Apply on every site" + (m.SharpenAllSites ? " (on)" : " (off — only videos you turn it on for)") + " <a class='t' onclick=\"send('media-set:sharpen_all=" + (m.SharpenAllSites ? "0" : "1") + "')\">" + (m.SharpenAllSites ? "turn off" : "turn on") + "</a></div>" : "") +
                      "</div>" + tog(m.Lucid, "lucid") + "</div>");

            sb.Append("<div class='row'><div><div class='t'>Pop-out button on videos</div><div class='u'>Shows a picture-in-picture button over videos so you can pop one out into a floating window.</div></div>" + tog(m.PipButton, "pip_button") + "</div>");
            sb.Append("<div class='row'><div><div class='t'>Make pop-out see-through</div><div class='u'>When your system supports the newer Document Picture-in-Picture, the pop-out is drawn slightly transparent. (The older OS pop-out window can't be made transparent from a web page.)</div></div>" + tog(m.PipTransparent, "pip_transparent") + "</div>");
            sb.Append("<div class='row'><div><div class='t'>Pop out videos automatically</div><div class='u'>When you switch away from a tab while a video is playing, pop it out on its own. It never forces a pop-out your browser would block.</div></div>" + tog(m.AutoPip, "auto_pip") + "</div>");

            sb.Append("<div class='row'><div><div class='t'>Skip buttons on videos</div><div class='u'>Adds jump-back / jump-forward buttons over videos.</div>" +
                      (m.SkipButton ? slider("skip_seconds", m.SkipSeconds, MediaRules.SkipMin, MediaRules.SkipMax, 1, "s") : "") +
                      "</div>" + tog(m.SkipButton, "skip_button") + "</div>");

            sb.Append("<h1 style='font-size:16px'>Audio</h1>");
            sb.Append("<div class='row'><div><div class='t'>Volume booster</div><div class='u'>Raise a too-quiet video above 100%." +
                      (MediaRules.VolumeWarn(m.VolumeMax) && m.VolumeBoost ? " <b>Above 100% can reduce quality and affect your hearing — go carefully.</b>" : "") +
                      " A video your browser won't let the booster read stays at its own volume (it is never muted).</div>" +
                      (m.VolumeBoost ? slider("volume_max", m.VolumeMax, MediaRules.VolumeMin, MediaRules.VolumeMax, 10, "%") : "") +
                      "</div>" + tog(m.VolumeBoost, "volume_boost") + "</div>");
            return sb.ToString();
        }

        // Messages are "media-set:key=value" (toggles send 0/1, sliders send the number). Unknown keys are ignored.
        private void HandleMediaMessage(BrowserTab tab, string msg)
        {
            const string pfx = "media-set:";
            if (!msg.StartsWith(pfx, StringComparison.Ordinal)) return;
            var body = msg.Substring(pfx.Length);
            var eq = body.IndexOf('=');
            if (eq <= 0) return;
            var key = body.Substring(0, eq);
            var val = body.Substring(eq + 1);
            bool bv = val == "1" || val.Equals("true", StringComparison.OrdinalIgnoreCase);
            int iv = int.TryParse(val, out var n) ? n : 0;

            var m = _media;
            switch (key)
            {
                case "lucid": m = m with { Lucid = bv }; break;
                case "sharpen": m = m with { Sharpen = iv }; break;
                case "sharpen_all": m = m with { SharpenAllSites = bv }; break;
                case "pip_button": m = m with { PipButton = bv }; break;
                case "pip_transparent": m = m with { PipTransparent = bv }; break;
                case "auto_pip": m = m with { AutoPip = bv }; break;
                case "skip_button": m = m with { SkipButton = bv }; break;
                case "skip_seconds": m = m with { SkipSeconds = iv }; break;
                case "volume_boost": m = m with { VolumeBoost = bv }; break;
                case "volume_max": m = m with { VolumeMax = iv }; break;
                default: return;
            }
            _media = MediaRules.Normalize(m);
            SaveSettings();
            _actions?.Append("media.set", key);
            RefreshMediaAll();
            if (tab.Internal == "settings") LoadInternal(tab, "settings");
        }
    }
}
