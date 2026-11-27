using System;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace Recognition.Browser
{
    // Accessibility glue (proposal 0013, Phase B2). Pure rules in AccessibilityRules.cs (tested). This persists the options, applies the
    // default page zoom live to every tab, injects the style sheet (reduced motion / contrast / underlined links / focus rings) for the
    // next page load, and draws the Settings section. Local only — it restyles pages in this browser, nothing is sent anywhere.
    public partial class MainWindow
    {
        private AccessSettings _access = AccessSettings.Default;

        private void LoadAccessSettings(JsonElement r) => _access = AccessibilityRules.Parse(r);
        private string AccessSettingsJson() => AccessibilityRules.SettingsJson(_access);

        private async Task RegisterAccessAsync(BrowserTab tab)
        {
            try
            {
                var core = tab.Web?.CoreWebView2; if (core == null) return;
                if (tab.AccessScriptId != null) { core.RemoveScriptToExecuteOnDocumentCreated(tab.AccessScriptId); tab.AccessScriptId = null; }
                var js = AccessibilityRules.ContentScript(_access);
                if (js.Length > 0) tab.AccessScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(js);
                try { tab.Web!.ZoomFactor = AccessibilityRules.ZoomFactor(_access); } catch { }
            }
            catch { }
        }

        // Apply the default zoom to every open tab now (live), and re-register the style sheet for future loads.
        private async void RefreshAccessAll()
        {
            var zf = AccessibilityRules.ZoomFactor(_access);
            foreach (var t in _tabs.ToList())
            {
                try { if (t.Web != null) t.Web.ZoomFactor = zf; } catch { }
                if (t.Ready) await RegisterAccessAsync(t);
            }
        }

        private string AccessSettingsHtml()
        {
            var a = _access;
            var sb = new StringBuilder();
            sb.Append("<h1 style='font-size:16px'>Accessibility</h1>");
            sb.Append("<div class='muted' style='margin:2px 0 10px'>Reading-comfort options applied to every page. Zoom applies right away; the style options apply the next time a page loads.</div>");

            sb.Append("<div class='row'><div><div class='t'>Default page zoom</div><div class='u'>How big pages are by default. You can still zoom a single page with Ctrl +/-.</div>" +
                      "<div style='margin-top:8px;display:flex;align-items:center;gap:10px'><input type='range' min='" + AccessibilityRules.ZoomMin + "' max='" + AccessibilityRules.ZoomMax + "' step='10' value='" + a.ZoomPct + "' style='flex:1' oninput=\"this.nextElementSibling.textContent=this.value+'%'\" onchange=\"send('a11y-set:zoom='+this.value)\"><span style='min-width:52px;text-align:right'>" + a.ZoomPct + "%</span></div></div></div>");

            string tog(bool on, string key, string label, string desc) =>
                "<div class='row'><div><div class='t'>" + Esc(label) + "</div><div class='u'>" + desc + "</div></div>" +
                "<div class='ts'><a class='btn" + (on ? "" : " ghost") + "' onclick=\"send('a11y-set:" + key + "=" + (on ? "0" : "1") + "')\">" + (on ? "On" : "Off") + "</a></div></div>";
            sb.Append(tog(a.ReduceMotion, "reduce_motion", "Reduce motion", "Nearly stops page animations and smooth-scrolling."));
            sb.Append(tog(a.HighContrast, "high_contrast", "Increase contrast", "Boosts page contrast a little. Some sites may look different."));
            sb.Append(tog(a.UnderlineLinks, "underline_links", "Always underline links", "Underlines every link so they're easier to spot."));
            sb.Append(tog(a.FocusRings, "focus_rings", "Clearer keyboard focus", "Draws a bold outline around whatever has keyboard focus."));
            return sb.ToString();
        }

        private void HandleAccessMessage(BrowserTab tab, string msg)
        {
            const string pfx = "a11y-set:";
            if (!msg.StartsWith(pfx, StringComparison.Ordinal)) return;
            var body = msg.Substring(pfx.Length);
            var eq = body.IndexOf('=');
            if (eq <= 0) return;
            var key = body.Substring(0, eq);
            var val = body.Substring(eq + 1);
            bool bv = val == "1" || val.Equals("true", StringComparison.OrdinalIgnoreCase);
            int iv = int.TryParse(val, out var n) ? n : 100;
            var a = _access;
            switch (key)
            {
                case "zoom": a = a with { ZoomPct = iv }; break;
                case "reduce_motion": a = a with { ReduceMotion = bv }; break;
                case "high_contrast": a = a with { HighContrast = bv }; break;
                case "underline_links": a = a with { UnderlineLinks = bv }; break;
                case "focus_rings": a = a with { FocusRings = bv }; break;
                default: return;
            }
            _access = AccessibilityRules.Normalize(a);
            SaveSettings();
            _actions?.Append("a11y.set", key);
            RefreshAccessAll();
            if (tab.Internal == "settings") LoadInternal(tab, "settings");
        }
    }
}
