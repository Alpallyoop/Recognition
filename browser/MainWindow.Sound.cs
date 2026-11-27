using System;
using System.Text;
using System.Text.Json;

namespace Recognition.Browser
{
    // Sound options glue (proposal 0013, Phase B1/B3). Pure decision + host list in SoundRules.cs (tested). This persists the choices,
    // mutes a tab at load when the rules say so (WebView2 CoreWebView2.IsMuted), and draws the Settings section. Per-site muting applies
    // to a tab that OPENS on a listed site; the user can still mute/unmute any tab by hand afterwards.
    public partial class MainWindow
    {
        private SoundSettings _sound = SoundSettings.Default;

        private void LoadSoundSettings(JsonElement r) => _sound = SoundRules.Parse(r);
        private string SoundSettingsJson() => SoundRules.SettingsJson(_sound);

        // Called when a tab is ready: mute it if "mute new tabs" is on or it opened on an always-mute site.
        private void ApplyInitialMute(BrowserTab tab)
        {
            try
            {
                var core = tab.Web?.CoreWebView2; if (core == null) return;
                var url = string.IsNullOrEmpty(tab.PendingUrl) ? tab.CurrentUrl : tab.PendingUrl;
                if (SoundRules.InitialMuted(url, _sound.MuteNewTabs, _sound.MuteHosts)) { core.IsMuted = true; tab.Muted = true; }
            }
            catch { }
        }

        private string SoundSettingsHtml()
        {
            var sb = new StringBuilder();
            sb.Append("<h1 style='font-size:16px'>Sound</h1>");
            sb.Append("<div class='row'><div><div class='t'>Start new tabs muted</div><div class='u'>Open every new tab with its sound off until you turn it on.</div></div>" +
                      "<div class='ts'><a class='btn" + (_sound.MuteNewTabs ? "" : " ghost") + "' onclick=\"send('sound-set:mute_new=" + (_sound.MuteNewTabs ? "0" : "1") + "')\">" + (_sound.MuteNewTabs ? "On" : "Off") + "</a></div></div>");

            sb.Append("<div class='row'><div style='flex:1'><div class='t'>Always mute these sites</div><div class='u'>Tabs that open on these sites start muted.</div>");
            sb.Append("<div style='margin-top:8px;display:flex;gap:8px'><input id='smh' class='in' placeholder='example.com' style='flex:1'>" +
                      "<a class='btn' onclick=\"var v=document.getElementById('smh').value;if(v){send('sound-mute-add:'+encodeURIComponent(v));document.getElementById('smh').value='';}\">Add</a></div>");
            if (_sound.MuteHosts.Count > 0)
            {
                sb.Append("<div style='margin-top:8px;display:flex;flex-direction:column;gap:4px'>");
                foreach (var h in _sound.MuteHosts)
                    sb.Append("<div style='display:flex;justify-content:space-between;align-items:center;gap:8px'><span>" + Esc(h) + "</span><a class='t' onclick=\"send('sound-mute-del:" + Esc(h) + "')\">remove</a></div>");
                sb.Append("</div>");
            }
            sb.Append("</div></div>");
            return sb.ToString();
        }

        private void HandleSoundMessage(BrowserTab tab, string msg)
        {
            if (msg.StartsWith("sound-set:mute_new=", StringComparison.Ordinal))
            {
                var v = msg.Substring("sound-set:mute_new=".Length);
                _sound = _sound with { MuteNewTabs = v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase) };
            }
            else if (msg.StartsWith("sound-mute-add:", StringComparison.Ordinal))
            {
                var h = Uri.UnescapeDataString(msg.Substring("sound-mute-add:".Length));
                _sound = _sound with { MuteHosts = SoundRules.AddHost(_sound.MuteHosts, h) };
            }
            else if (msg.StartsWith("sound-mute-del:", StringComparison.Ordinal))
            {
                var h = msg.Substring("sound-mute-del:".Length);
                _sound = _sound with { MuteHosts = SoundRules.RemoveHost(_sound.MuteHosts, h) };
            }
            else return;
            SaveSettings();
            _actions?.Append("sound.set", "");
            if (tab.Internal == "settings") LoadInternal(tab, "settings");
        }
    }
}
