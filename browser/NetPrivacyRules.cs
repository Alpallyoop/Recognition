using System;

namespace Recognition.Browser
{
    // Engine-level network-privacy settings (proposal 0013, Phase B3): WebRTC IP-leak policy, DNS-over-HTTPS, and the hardware
    // (GPU) acceleration switch. Each maps to a Chromium command-line flag added to the WebView2 environment's
    // AdditionalBrowserArguments at startup (alongside any proxy), so the rules that pick and validate those flags are pure here and
    // tested directly; the glue that reads/writes the settings and builds the environment is MainWindow.NetPrivacy.cs.
    //
    // Everything appended to the argument string is from a fixed allowlist or a strictly-validated URL, so a typed or pasted value can
    // never inject an extra engine argument (the proxy rules already hold this line for --proxy-server). There is no silent fallback:
    // a DNS-over-HTTPS mode that requires a template but has no valid one is reported as not-applied (DohEffective == false) rather than
    // quietly running on the system resolver while the UI claims otherwise.
    internal readonly record struct NetPrivacySettings(string Webrtc, string DohMode, string DohTemplate, bool HwAccel)
    {
        public static readonly NetPrivacySettings Default = new("default", "off", "", true);
    }

    internal static class NetPrivacyRules
    {
        // WebRTC IP handling (Opera's four choices). "default" adds no flag (the engine default). The others map to Chromium's
        // --force-webrtc-ip-handling-policy values.
        public static string NormalizeWebrtc(string? v) => (v ?? "").Trim().ToLowerInvariant() switch
        {
            "public_private" => "public_private",   // default_public_and_private_interfaces
            "public_only" => "public_only",         // default_public_interface_only
            "disable_udp" => "disable_udp",         // disable_non_proxied_udp (strongest: no WebRTC over non-proxied UDP)
            _ => "default",
        };

        static string? WebrtcFlagValue(string policy) => policy switch
        {
            "public_private" => "default_public_and_private_interfaces",
            "public_only" => "default_public_interface_only",
            "disable_udp" => "disable_non_proxied_udp",
            _ => null,
        };

        public static string NormalizeDohMode(string? v) => (v ?? "").Trim().ToLowerInvariant() switch
        {
            "automatic" or "auto" => "auto",
            "secure" => "secure",
            _ => "off",
        };

        // A DoH template must be an https URL with a host, and must carry no character that could break out of the quoted argument it is
        // placed in (space, double-quote, backtick) or any control character. RFC 8484 template markers ({?dns}) are allowed.
        public static bool ValidTemplate(string? t)
        {
            if (string.IsNullOrEmpty(t)) return false;
            if (t.Length > 400) return false;
            if (!t.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return false;
            foreach (var c in t) if (c <= ' ' || c == '"' || c == '`' || c == '\\' || c == '\u007f') return false;
            var hostStart = "https://".Length;
            var hostEnd = t.IndexOfAny(new[] { '/', '?', '#' }, hostStart);
            var host = hostEnd < 0 ? t.Substring(hostStart) : t.Substring(hostStart, hostEnd - hostStart);
            return host.Length > 0 && host.Contains('.') && !host.Contains('@');
        }

        public static NetPrivacySettings Normalize(in NetPrivacySettings s)
        {
            var mode = NormalizeDohMode(s.DohMode);
            var tmpl = ValidTemplate(s.DohTemplate) ? s.DohTemplate.Trim() : "";
            // 'secure' with no valid template is not a usable state; keep the chosen mode for the UI but it won't apply (DohEffective).
            return new NetPrivacySettings(NormalizeWebrtc(s.Webrtc), mode, tmpl, s.HwAccel);
        }

        // Is DNS-over-HTTPS actually in force for these settings? 'auto' can run without a template (bootstrap from the system config);
        // 'secure' requires a valid template.
        public static bool DohEffective(in NetPrivacySettings s)
        {
            var n = Normalize(s);
            return n.DohMode == "auto" || (n.DohMode == "secure" && ValidTemplate(n.DohTemplate));
        }

        // The extra engine arguments these settings contribute (WebRTC / DoH / GPU), space-joined, with a leading space when non-empty
        // so a caller can append it straight after the proxy argument. Never contains an un-allowlisted token.
        public static string ExtraArgs(in NetPrivacySettings s)
        {
            var n = Normalize(s);
            var parts = new System.Collections.Generic.List<string>();

            var wf = WebrtcFlagValue(n.Webrtc);
            if (wf != null) parts.Add("--force-webrtc-ip-handling-policy=" + wf);

            if (n.DohMode == "auto")
            {
                parts.Add("--dns-over-https-mode=automatic");
                if (ValidTemplate(n.DohTemplate)) parts.Add("--dns-over-https-templates=\"" + n.DohTemplate + "\"");
            }
            else if (n.DohMode == "secure" && ValidTemplate(n.DohTemplate))
            {
                parts.Add("--dns-over-https-mode=secure");
                parts.Add("--dns-over-https-templates=\"" + n.DohTemplate + "\"");
            }

            if (!n.HwAccel) parts.Add("--disable-gpu");

            return parts.Count == 0 ? "" : " " + string.Join(" ", parts);
        }

        public static string SettingsJson(in NetPrivacySettings s)
        {
            var n = Normalize(s);
            string js(string x) => System.Text.Json.JsonSerializer.Serialize(x);
            return "\"net_webrtc\":" + js(n.Webrtc) + ",\"net_doh_mode\":" + js(n.DohMode)
                 + ",\"net_doh_template\":" + js(n.DohTemplate) + ",\"net_hw_accel\":" + (n.HwAccel ? "true" : "false") + ",";
        }

        public static NetPrivacySettings Parse(System.Text.Json.JsonElement r)
        {
            string S(string k, string d) => r.TryGetProperty(k, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() ?? d : d;
            bool B(string k, bool d) => r.TryGetProperty(k, out var v) ? (v.ValueKind == System.Text.Json.JsonValueKind.True ? true : (v.ValueKind == System.Text.Json.JsonValueKind.False ? false : d)) : d;
            var d = NetPrivacySettings.Default;
            return Normalize(new NetPrivacySettings(S("net_webrtc", d.Webrtc), S("net_doh_mode", d.DohMode), S("net_doh_template", d.DohTemplate), B("net_hw_accel", d.HwAccel)));
        }
    }
}
