using System;
using System.Text.Json;

namespace Recognition.Browser
{
    // Video / audio enhancements (proposal 0013, Phase B1) — the privacy-neutral "Opera-style" media features, done the Recognition
    // way: everything runs locally in a content script injected into ordinary web pages; nothing is fetched and nothing calls home.
    // The settings model, its bounds, and the builder for the injected script are pure here so browser.tests exercises them directly;
    // the glue that injects the script and draws the Settings section is MainWindow.Media.cs (compile-checked, runtime-verified on
    // Windows).
    //
    // Features (each a toggle, all off until the user turns the master switch on):
    //   * Lucid mode    — sharpen video on all sites (an SVG convolution + a gentle contrast/saturation lift), strength 0..100.
    //   * Pop-out button — a "picture-in-picture" button drawn over a video (requestPictureInPicture / documentPictureInPicture).
    //   * Transparent pop-out — when the newer Document Picture-in-Picture API is present, the mini player is drawn with reduced
    //                     opacity; with the older video PiP (an OS window) transparency is not web-controllable, so it is a no-op there.
    //   * Auto pop-out  — when the tab is hidden while a video plays, pop it out automatically (best-effort; the API may still require
    //                     a gesture, which is respected — it never forces anything).
    //   * Skip buttons  — ⏪/⏩ buttons that jump the current video by skipSeconds.
    //   * Volume booster — a WebAudio gain stage so a too-quiet video can go above 100%. Cross-origin media that WebAudio cannot read
    //                     is left at native volume (never muted) — the booster fails open to "no boost", never to silence.
    internal readonly record struct MediaSettings(
        bool Lucid, int Sharpen, bool SharpenAllSites,
        bool PipButton, bool PipTransparent, bool AutoPip,
        bool SkipButton, int SkipSeconds,
        bool VolumeBoost, int VolumeMax)
    {
        public static readonly MediaSettings Default = new(
            Lucid: false, Sharpen: 40, SharpenAllSites: true,
            PipButton: false, PipTransparent: false, AutoPip: false,
            SkipButton: false, SkipSeconds: 10,
            VolumeBoost: false, VolumeMax: 100);

        // Nothing to inject unless at least one visible feature is on.
        public bool AnyOn => Lucid || PipButton || AutoPip || SkipButton || VolumeBoost;
    }

    internal static class MediaRules
    {
        public const int SharpenMin = 0, SharpenMax = 100;
        public const int SkipMin = 1, SkipMax = 60;
        public const int VolumeMin = 100, VolumeMax = 500;   // 100% = no boost; cap at 500% so a slip can't deafen or shred quality

        static int Clamp(int v, int lo, int hi) => v < lo ? lo : (v > hi ? hi : v);

        // Clamp a settings value into its safe range (used on parse and before serialize, so a hand-edited settings file can never
        // push a value out of bounds).
        public static MediaSettings Normalize(in MediaSettings s) => s with
        {
            Sharpen = Clamp(s.Sharpen, SharpenMin, SharpenMax),
            SkipSeconds = Clamp(s.SkipSeconds, SkipMin, SkipMax),
            VolumeMax = Clamp(s.VolumeMax, VolumeMin, VolumeMax),
        };

        // Boosting above 100% is where quality/hearing warnings belong.
        public static bool VolumeWarn(int volumeMax) => volumeMax > 100;

        public static MediaSettings Parse(JsonElement r)
        {
            bool B(string k, bool dflt) => r.TryGetProperty(k, out var v) ? (v.ValueKind == JsonValueKind.True || (v.ValueKind == JsonValueKind.False ? false : dflt)) : dflt;
            int I(string k, int dflt) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : dflt;
            var d = MediaSettings.Default;
            return Normalize(new MediaSettings(
                Lucid: B("media_lucid", d.Lucid),
                Sharpen: I("media_sharpen", d.Sharpen),
                SharpenAllSites: B("media_sharpen_all", d.SharpenAllSites),
                PipButton: B("media_pip_button", d.PipButton),
                PipTransparent: B("media_pip_transparent", d.PipTransparent),
                AutoPip: B("media_auto_pip", d.AutoPip),
                SkipButton: B("media_skip_button", d.SkipButton),
                SkipSeconds: I("media_skip_seconds", d.SkipSeconds),
                VolumeBoost: B("media_volume_boost", d.VolumeBoost),
                VolumeMax: I("media_volume_max", d.VolumeMax)));
        }

        // The JSON fragment appended to browser_settings.json (trailing comma, like the other feature fragments).
        public static string SettingsJson(in MediaSettings s)
        {
            var n = Normalize(s);
            string key(string k) => "\"" + k + "\":";
            string b(bool v) => v ? "true" : "false";
            return key("media_lucid") + b(n.Lucid) + ","
                 + key("media_sharpen") + n.Sharpen + ","
                 + key("media_sharpen_all") + b(n.SharpenAllSites) + ","
                 + key("media_pip_button") + b(n.PipButton) + ","
                 + key("media_pip_transparent") + b(n.PipTransparent) + ","
                 + key("media_auto_pip") + b(n.AutoPip) + ","
                 + key("media_skip_button") + b(n.SkipButton) + ","
                 + key("media_skip_seconds") + n.SkipSeconds + ","
                 + key("media_volume_boost") + b(n.VolumeBoost) + ","
                 + key("media_volume_max") + n.VolumeMax + ",";
        }

        // The content script to inject on every document, or "" when nothing is on (so the glue injects nothing at all). The config is
        // embedded as JSON and consumed by the body; the body is written to be idempotent, feature-detecting and fully wrapped in
        // try/catch so it can never break a page.
        public static string ContentScript(in MediaSettings s)
        {
            var n = Normalize(s);
            if (!n.AnyOn) return "";
            var cfg = JsonSerializer.Serialize(new
            {
                lucid = n.Lucid,
                sharpen = n.Sharpen,
                sharpenAll = n.SharpenAllSites,
                pipBtn = n.PipButton,
                pipTransparent = n.PipTransparent,
                autoPip = n.AutoPip,
                skipBtn = n.SkipButton,
                skipSec = n.SkipSeconds,
                volBoost = n.VolumeBoost,
                volMax = n.VolumeMax,
            });
            return "(function(g,__m){" + Body + "\n})(window," + cfg + ");";
        }

        // The media content script. Pure text; no Recognition privilege — it only touches <video> elements on the page it runs in.
        // Written defensively: every entry point is wrapped, every API is feature-detected, each video is processed once, and dynamic
        // videos are caught by a MutationObserver plus a slow rescan. It never submits, navigates, or reads anything off the page.
        private const string Body = @"
try {
  if (g.__recMedia) return; g.__recMedia = true;
  var C = __m || {};
  var SKIP = Math.max(1, Math.min(60, C.skipSec|0)) || 10;
  var GAIN = Math.max(1, (Math.max(100, Math.min(500, C.volMax|0)) / 100));
  var SHARP = Math.max(0, Math.min(100, C.sharpen|0));

  // --- one shared SVG sharpen filter (Lucid mode) -------------------------------------------------
  function ensureFilter(){
    if (!C.lucid || SHARP<=0) return null;
    if (document.getElementById('rec-sharpen-svg')) return 'rec-sharpen';
    try {
      var k = (SHARP/100) * 0.9;                 // 0..0.9 — a gentle unsharp amount
      var c = 1 + 4*k, e = -k;                    // centre / edge weights of a 3x3 sharpen kernel (sums to 1)
      var ns='http://www.w3.org/2000/svg';
      var svg=document.createElementNS(ns,'svg'); svg.setAttribute('id','rec-sharpen-svg');
      svg.setAttribute('width','0'); svg.setAttribute('height','0');
      svg.style.position='absolute'; svg.style.width='0'; svg.style.height='0'; svg.style.pointerEvents='none';
      var f=document.createElementNS(ns,'filter'); f.setAttribute('id','rec-sharpen'); f.setAttribute('color-interpolation-filters','sRGB');
      var m=document.createElementNS(ns,'feConvolveMatrix');
      m.setAttribute('order','3'); m.setAttribute('preserveAlpha','true');
      m.setAttribute('kernelMatrix', '0 '+e+' 0  '+e+' '+c+' '+e+'  0 '+e+' 0');
      f.appendChild(m); svg.appendChild(f);
      (document.body||document.documentElement).appendChild(svg);
      return 'rec-sharpen';
    } catch(e){ return null; }
  }

  function applySharpen(v){
    try {
      if (!C.lucid || SHARP<=0) return;
      if (!C.sharpenAll && !v.__recSharpen) return;
      var id = ensureFilter(); if(!id) return;
      var want = 'url(#'+id+') contrast(1.03) saturate(1.05)';
      if (v.style.filter.indexOf('rec-sharpen')<0) v.style.filter = (v.style.filter? v.style.filter+' ':'') + want;
    } catch(e){}
  }

  // --- volume booster (fails open to native volume, never to silence) -----------------------------
  function boost(v){
    try {
      if (!C.volBoost || GAIN<=1 || v.__recGain) return;
      var AC = g.AudioContext || g.webkitAudioContext; if(!AC) return;
      var ctx = g.__recAudioCtx || (g.__recAudioCtx = new AC());
      var src = ctx.createMediaElementSource(v);   // throws if already connected or media is CORS-tainted -> caught, left native
      var gain = ctx.createGain(); gain.gain.value = GAIN;
      src.connect(gain); gain.connect(ctx.destination);
      v.__recGain = gain;
      var resume=function(){ try{ if(ctx.state==='suspended') ctx.resume(); }catch(e){} };
      v.addEventListener('play', resume); resume();
    } catch(e){ /* cross-origin or already-tapped: leave the element at its own volume */ }
  }

  // --- pop-out (picture-in-picture), transparent variant, skip buttons ----------------------------
  function popOut(v){
    try {
      if (C.pipTransparent && g.documentPictureInPicture && g.documentPictureInPicture.requestWindow){
        g.documentPictureInPicture.requestWindow({width:400,height:225}).then(function(w){
          try { w.document.body.style.margin='0'; w.document.body.style.opacity='0.85'; w.document.body.appendChild(v); } catch(e){}
        }).catch(function(){ nativePip(v); });
        return;
      }
      nativePip(v);
    } catch(e){ nativePip(v); }
  }
  function nativePip(v){ try { if (v.requestPictureInPicture && document.pictureInPictureEnabled) v.requestPictureInPicture().catch(function(){}); } catch(e){} }

  function addButtons(v){
    try {
      if ((!C.pipBtn && !C.skipBtn) || v.__recBtns) return; v.__recBtns = true;
      var host = v.parentElement; if(!host) return;
      var cs = getComputedStyle(host); if (cs.position==='static') host.style.position='relative';
      var bar = document.createElement('div');
      bar.setAttribute('data-rec-bar','1');
      bar.style.cssText = 'position:absolute;top:8px;right:8px;z-index:2147483000;display:flex;gap:6px;opacity:0;transition:opacity .15s;pointer-events:none';
      function mk(t,fn){ var b=document.createElement('button'); b.textContent=t; b.type='button';
        b.style.cssText='all:unset;cursor:pointer;background:rgba(20,22,28,.78);color:#fff;font:600 12px system-ui,sans-serif;padding:4px 7px;border-radius:6px;pointer-events:auto;line-height:1';
        b.addEventListener('click',function(ev){ ev.preventDefault(); ev.stopPropagation(); try{fn();}catch(e){} }); return b; }
      if (C.skipBtn){ bar.appendChild(mk('«'+SKIP, function(){ v.currentTime=Math.max(0,v.currentTime-SKIP); })); }
      if (C.skipBtn){ bar.appendChild(mk(SKIP+'»', function(){ v.currentTime=Math.min(v.duration||1e9,v.currentTime+SKIP); })); }
      if (C.pipBtn){ bar.appendChild(mk('⤢', function(){ popOut(v); })); }
      host.appendChild(bar);
      var show=function(){ bar.style.opacity='1'; }, hide=function(){ bar.style.opacity='0'; };
      host.addEventListener('mouseenter',show); host.addEventListener('mouseleave',hide);
      v.addEventListener('mouseenter',show);
    } catch(e){}
  }

  function enhance(v){
    try { if (!v || v.tagName!=='VIDEO') return; applySharpen(v); boost(v); addButtons(v); } catch(e){}
  }
  function scan(root){ try { (root||document).querySelectorAll('video').forEach(enhance); } catch(e){} }

  // --- auto pop-out when the tab is hidden while playing ------------------------------------------
  if (C.autoPip) {
    try {
      document.addEventListener('visibilitychange', function(){
        try {
          if (document.visibilityState!=='hidden') return;
          if (document.pictureInPictureElement) return;
          var vids = Array.prototype.slice.call(document.querySelectorAll('video'));
          var playing = vids.filter(function(v){ return !v.paused && !v.ended && v.readyState>2 && !v.disablePictureInPicture; });
          if (playing.length) nativePip(playing[0]);
        } catch(e){}
      });
    } catch(e){}
  }

  // --- run now, on dynamically added videos, and on a slow rescan safety net ----------------------
  function start(){
    scan(document);
    try {
      var mo = new MutationObserver(function(muts){
        for (var i=0;i<muts.length;i++){ var a=muts[i].addedNodes; for (var j=0;j<a.length;j++){ var nd=a[j];
          if (nd && nd.nodeType===1){ if (nd.tagName==='VIDEO') enhance(nd); else if (nd.querySelectorAll) scan(nd); } } }
      });
      mo.observe(document.documentElement||document, {childList:true, subtree:true});
    } catch(e){}
    try { setInterval(function(){ scan(document); }, 4000); } catch(e){}
  }
  if (document.readyState==='loading') document.addEventListener('DOMContentLoaded', start); else start();
} catch(e){}";
    }
}
