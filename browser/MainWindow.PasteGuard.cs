using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace Recognition.Browser
{
    // Paste Protect glue (proposal 0013, Phase B3). Pure policy + injected script in PasteGuardRules.cs (tested). This persists the
    // toggle, injects the guard, and draws a one-line Settings row. The guard is off by default.
    public partial class MainWindow
    {
        private bool _pasteProtect = false;

        private void LoadPasteGuardSettings(JsonElement r) => _pasteProtect = PasteGuardRules.Parse(r);
        private string PasteGuardSettingsJson() => PasteGuardRules.SettingsJson(_pasteProtect);

        private async Task RegisterPasteGuardAsync(BrowserTab tab)
        {
            try
            {
                var core = tab.Web?.CoreWebView2; if (core == null) return;
                if (tab.PasteScriptId != null) { core.RemoveScriptToExecuteOnDocumentCreated(tab.PasteScriptId); tab.PasteScriptId = null; }
                var js = PasteGuardRules.ContentScript(_pasteProtect);
                if (js.Length > 0) tab.PasteScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(js);
            }
            catch { }
        }

        private async void RefreshPasteGuardAll()
        {
            foreach (var t in _tabs.ToList()) if (t.Ready) await RegisterPasteGuardAsync(t);
        }

        private string PasteGuardSettingsHtml()
        {
            var on = _pasteProtect;
            return "<h1 style='font-size:16px'>Paste Protect</h1>" +
                   "<div class='row'><div><div class='t'>Protect the clipboard from swaps</div><div class='u'>Stops a page from quietly changing what you copied (a trick used to slip a different command or text onto your clipboard). Your copy is restored if a page tries. Applies on the next page load.</div></div>" +
                   "<div class='ts'><a class='btn" + (on ? "" : " ghost") + "' onclick=\"send('pasteguard-set:" + (on ? "0" : "1") + "')\">" + (on ? "On" : "Off") + "</a></div></div>";
        }

        private void HandlePasteGuardMessage(BrowserTab tab, string msg)
        {
            const string pfx = "pasteguard-set:";
            if (!msg.StartsWith(pfx, StringComparison.Ordinal)) return;
            var val = msg.Substring(pfx.Length);
            _pasteProtect = val == "1" || val.Equals("true", StringComparison.OrdinalIgnoreCase);
            SaveSettings();
            _actions?.Append("pasteguard.set", _pasteProtect ? "on" : "off");
            RefreshPasteGuardAll();
            if (tab.Internal == "settings") LoadInternal(tab, "settings");
        }
    }
}
