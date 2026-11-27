using System;

namespace Recognition.Browser
{
    // Paste Protect (proposal 0013, Phase B3) — defends the clipboard against "pastejacking": a page that, when you copy something,
    // silently swaps what lands on your clipboard for something else (a classic trick is replacing a harmless-looking command with a
    // dangerous one). The guard runs entirely in the page: it records what you actually selected, and if the page's own copy handler
    // tries to put something different on the clipboard, it restores your real selection. No clipboard contents ever leave the page or
    // reach Recognition — this only neutralises the swap locally.
    internal static class PasteGuardRules
    {
        // The policy, kept pure so it is testable: a copy is a hijack when you had a real text selection and the page tried to place
        // DIFFERENT text on the clipboard. A site "Copy" button (you selected nothing) is not a hijack, so those keep working.
        public static bool IsHijack(string? selection, string? clipboard)
        {
            var sel = (selection ?? "").Trim();
            var clip = (clipboard ?? "").Trim();
            return sel.Length > 0 && clip.Length > 0 && !string.Equals(sel, clip, StringComparison.Ordinal);
        }

        // The content script, or "" when the guard is off. It adds a bubbling copy listener that runs AFTER the page's handlers: if the
        // page overrode the copy (prevented default or set different text) while you had a selection, it rewrites the clipboard back to
        // your real selection. Fully guarded; never throws into the page.
        public static string ContentScript(bool enabled)
        {
            if (!enabled) return "";
            return "(function(){try{" +
                   "if(window.__recPasteGuard)return;window.__recPasteGuard=true;" +
                   "document.addEventListener('copy',function(e){try{" +
                     "var sel=''+(window.getSelection?window.getSelection():'');" +
                     "if(!sel||!sel.trim())return;" +                              // no user selection -> leave site copy buttons alone
                     "var cd=e.clipboardData||window.clipboardData;if(!cd)return;" +
                     "var after=cd.getData?cd.getData('text/plain'):'';" +
                     "if(e.defaultPrevented||(after&&after.trim()!==sel.trim())){" +  // page tried to swap what you copied
                       "cd.setData('text/plain',sel);cd.setData('text/html',sel);e.preventDefault();" +
                     "}" +
                   "}catch(_){}} ,true);" +
                   "}catch(e){}})();";
        }

        public static string SettingsJson(bool on) => "\"paste_protect\":" + (on ? "true" : "false") + ",";

        public static bool Parse(System.Text.Json.JsonElement r) =>
            r.TryGetProperty("paste_protect", out var v) ? v.ValueKind == System.Text.Json.JsonValueKind.True : false;
    }
}
