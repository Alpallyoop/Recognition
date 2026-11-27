using System;
using System.Text.Json;

namespace Recognition.Browser
{
    // Accessibility (proposal 0013, Phase B2) — a small set of reading-comfort options applied locally on every page: a default page
    // zoom, reduced motion, boosted contrast, always-underlined links, and clearer keyboard-focus outlines. The settings model, bounds
    // and the injected CSS are pure here (tested); the glue (MainWindow.Access.cs) sets the zoom on each tab and injects the stylesheet.
    // Nothing is fetched; it only restyles the page in the viewer's own browser.
    internal readonly record struct AccessSettings(int ZoomPct, bool ReduceMotion, bool HighContrast, bool UnderlineLinks, bool FocusRings)
    {
        public static readonly AccessSettings Default = new(100, false, false, false, false);
        public bool AnyCss => ReduceMotion || HighContrast || UnderlineLinks || FocusRings;
    }

    internal static class AccessibilityRules
    {
        public const int ZoomMin = 50, ZoomMax = 250;

        static int Clamp(int v, int lo, int hi) => v < lo ? lo : (v > hi ? hi : v);

        public static AccessSettings Normalize(in AccessSettings s) => s with { ZoomPct = Clamp(s.ZoomPct, ZoomMin, ZoomMax) };

        // The WebView2 ZoomFactor for the default page zoom (1.0 == 100%).
        public static double ZoomFactor(in AccessSettings s) => Clamp(s.ZoomPct, ZoomMin, ZoomMax) / 100.0;

        // The CSS that implements the style toggles. Empty when none are on.
        public static string Css(in AccessSettings s)
        {
            var parts = new System.Collections.Generic.List<string>();
            if (s.ReduceMotion)
                parts.Add("*,*::before,*::after{animation-duration:1ms!important;animation-delay:0ms!important;animation-iteration-count:1!important;transition-duration:1ms!important;scroll-behavior:auto!important}");
            if (s.HighContrast)
                parts.Add("html{filter:contrast(1.2) saturate(1.08)!important}");
            if (s.UnderlineLinks)
                parts.Add("a[href]{text-decoration:underline!important}");
            if (s.FocusRings)
                parts.Add(":focus-visible{outline:3px solid #4a9eff!important;outline-offset:2px!important}");
            return string.Join("\n", parts);
        }

        // A content script that injects the CSS once, after the document exists. "" when there is no CSS to inject (zoom is applied
        // separately through the WebView2 ZoomFactor, not here).
        public static string ContentScript(in AccessSettings s)
        {
            var css = Css(s);
            if (css.Length == 0) return "";
            var lit = JsonSerializer.Serialize(css);   // safely-quoted JS string literal
            return "(function(){try{" +
                   "if(window.__recA11y)return;window.__recA11y=true;" +
                   "function add(){try{if(document.getElementById('rec-a11y'))return;var st=document.createElement('style');st.id='rec-a11y';st.textContent=" + lit + ";(document.head||document.documentElement).appendChild(st);}catch(e){}}" +
                   "if(document.readyState==='loading')document.addEventListener('DOMContentLoaded',add);else add();" +
                   "}catch(e){}})();";
        }

        public static string SettingsJson(in AccessSettings s)
        {
            var n = Normalize(s);
            string b(bool v) => v ? "true" : "false";
            return "\"a11y_zoom\":" + n.ZoomPct + ",\"a11y_reduce_motion\":" + b(n.ReduceMotion)
                 + ",\"a11y_high_contrast\":" + b(n.HighContrast) + ",\"a11y_underline_links\":" + b(n.UnderlineLinks)
                 + ",\"a11y_focus_rings\":" + b(n.FocusRings) + ",";
        }

        public static AccessSettings Parse(JsonElement r)
        {
            int I(string k, int d) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : d;
            bool B(string k, bool d) => r.TryGetProperty(k, out var v) ? (v.ValueKind == JsonValueKind.True ? true : (v.ValueKind == JsonValueKind.False ? false : d)) : d;
            var d = AccessSettings.Default;
            return Normalize(new AccessSettings(I("a11y_zoom", d.ZoomPct), B("a11y_reduce_motion", d.ReduceMotion), B("a11y_high_contrast", d.HighContrast), B("a11y_underline_links", d.UnderlineLinks), B("a11y_focus_rings", d.FocusRings)));
        }
    }
}
