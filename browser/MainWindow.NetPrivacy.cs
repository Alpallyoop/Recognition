using System;
using System.Text;
using System.Text.Json;

namespace Recognition.Browser
{
    // Engine-level network-privacy settings glue (proposal 0013, Phase B3). The pure rules (WebRTC policy mapping, DoH template
    // validation, flag building) live in NetPrivacyRules.cs (tested). This partial persists the choices and draws the Settings section;
    // the flags are read by NetOpts() / PrivateEnvOptsAsync() when the WebView2 environment is created, so a change takes effect when
    // Recognition is restarted (the engine environment is built once at startup). The UI says so rather than pretending it is live.
    public partial class MainWindow
    {
        private NetPrivacySettings _netPriv = NetPrivacySettings.Default;

        private void LoadNetPrivacySettings(JsonElement r) => _netPriv = NetPrivacyRules.Parse(r);
        private string NetPrivacySettingsJson() => NetPrivacyRules.SettingsJson(_netPriv);

        private string NetPrivacySettingsHtml()
        {
            var n = _netPriv;
            var sb = new StringBuilder();
            sb.Append("<h1 style='font-size:16px'>Network privacy</h1>");
            sb.Append("<div class='muted' style='margin:2px 0 10px'>These change how the web engine starts, so they take effect when you <b>restart Recognition</b>.</div>");

            // WebRTC
            string wrow(string val, string label, string desc)
            {
                var on = n.Webrtc == val;
                return "<div class='row'><div><div class='t'>" + Esc(label) + "</div><div class='u'>" + desc + "</div></div>" +
                       "<div class='ts'><a class='btn" + (on ? "" : " ghost") + "' onclick=\"send('netpriv-set:webrtc=" + val + "')\">" + (on ? "Selected" : "Use") + "</a></div></div>";
            }
            sb.Append("<div class='sec'>WebRTC (stops calls from leaking your IP)</div>");
            sb.Append(wrow("default", "Any suitable network interface (recommended)", "The browser default. Works everywhere; can expose local and public addresses to a site using WebRTC."));
            sb.Append(wrow("public_private", "Default public and private interfaces only", "Limits WebRTC to your default interfaces."));
            sb.Append(wrow("public_only", "Default public network interfaces only", "Hides local-network addresses."));
            sb.Append(wrow("disable_udp", "Disable non-proxied UDP", "Strongest: WebRTC cannot send over UDP that would bypass your proxy/VPN."));

            // DoH
            sb.Append("<div class='sec'>DNS over HTTPS</div>");
            var eff = NetPrivacyRules.DohEffective(n);
            string drow(string val, string label) { var on = n.DohMode == val; return "<a class='btn" + (on ? "" : " ghost") + "' onclick=\"send('netpriv-set:doh_mode=" + val + "')\">" + label + "</a> "; }
            sb.Append("<div class='row'><div><div class='t'>Resolve names over HTTPS</div><div class='u'>Use an encrypted DNS resolver instead of your system's DNS. " +
                      (n.DohMode == "secure" && !eff ? "<b>Secure mode needs a valid https template below — it is not applied yet.</b>" : (eff ? "<b>Applied on restart.</b>" : "")) + "</div>" +
                      "<div style='margin-top:8px'>" + drow("off", "Off") + drow("auto", "Automatic") + drow("secure", "Secure") + "</div>" +
                      (n.DohMode != "off" ? "<div style='margin-top:8px;display:flex;gap:8px'><input id='doht' class='in' placeholder='https://dns.example/dns-query{?dns}' value='" + Esc(n.DohTemplate) + "' style='flex:1'>" +
                        "<a class='btn' onclick=\"send('netpriv-set:doh_template='+encodeURIComponent(document.getElementById('doht').value))\">Set resolver</a></div>" +
                        "<div class='u' style='margin-top:4px'>Secure mode requires the template; Automatic can run without one.</div>" : "") +
                      "</div></div>");

            // hardware acceleration
            sb.Append("<div class='sec'>System</div>");
            sb.Append("<div class='row'><div><div class='t'>Use graphics acceleration when available</div><div class='u'>Lets the GPU speed up rendering and video. Turn off if you see graphics glitches.</div></div>" +
                      "<div class='ts'><a class='btn" + (n.HwAccel ? "" : " ghost") + "' onclick=\"send('netpriv-set:hw_accel=" + (n.HwAccel ? "0" : "1") + "')\">" + (n.HwAccel ? "On" : "Off") + "</a></div></div>");
            return sb.ToString();
        }

        private void HandleNetPrivacyMessage(BrowserTab tab, string msg)
        {
            const string pfx = "netpriv-set:";
            if (!msg.StartsWith(pfx, StringComparison.Ordinal)) return;
            var body = msg.Substring(pfx.Length);
            var eq = body.IndexOf('=');
            if (eq <= 0) return;
            var key = body.Substring(0, eq);
            var val = body.Substring(eq + 1);
            var n = _netPriv;
            switch (key)
            {
                case "webrtc": n = n with { Webrtc = val }; break;
                case "doh_mode": n = n with { DohMode = val }; break;
                case "doh_template": n = n with { DohTemplate = Uri.UnescapeDataString(val).Trim() }; break;
                case "hw_accel": n = n with { HwAccel = val == "1" || val.Equals("true", StringComparison.OrdinalIgnoreCase) }; break;
                default: return;
            }
            _netPriv = NetPrivacyRules.Normalize(n);
            SaveSettings();
            _actions?.Append("netpriv.set", key);
            if (key == "doh_template" && val.Length > 0 && !NetPrivacyRules.ValidTemplate(_netPriv.DohTemplate))
                Status("that doesn't look like an https DNS resolver address — not saved");
            else
                Status("saved — restart Recognition to apply");
            if (tab.Internal == "settings") LoadInternal(tab, "settings");
        }
    }
}
