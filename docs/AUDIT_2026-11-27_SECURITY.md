# Recognition security audit, 2026-11-27

Scope: a security-focused review of the attack surface added **since the last
security audit** (`docs/AUDIT_2026-11-04_SECURITY.md`, which covered through the
cookie-import work, proposal 0009). The new surface since then is agent control
(proposal 0012, Phases 1–5) and the export-for-another-device bundle (proposal
0011):

- the loopback **MCP server** (`AgentServer.cs`),
- the governed **CDP bridge** (`CdpServer.cs`, `CdpMap.cs`, `WsHandshake.cs`),
- the **native-messaging host** (`NativeHost.cs`, `NativeMessaging.cs`),
- the **embedded assistant** (`MainWindow.Assistant.cs`, `AssistantProtocol.cs`),
- the per-launch **token / session / grants / rate limit** (`AgentSession.cs`),
- the pure **decision core** every transport routes through (`AgentRules.cs`),
- the executor that binds them to WebView2 (`MainWindow.Agent.cs`),
- the **export bundle** credential-bearing rules (`BundleRules.cs`).

Adversaries considered (from `docs/proposals/THREAT_MODEL_V1.md`): X1 malicious
website / iframe, X4 malware running as the same user, X7 a crafted file, and —
new for this surface — **X8 a local program that can reach a loopback port** (an
MCP/CDP client, benign or hostile, or any other process on the machine that
opens `127.0.0.1`).

## Result

One finding, fixed in this change set; everything else reviewed was already
protected. The security-relevant gates stay green: `browser.tests` 1343/1343
(was 1342 + the new negative check below), stress run green, the governed-actions
self-test (`SELFTEST_RECOGNITION_BROWSER_GOVERNED_ACTIONS_V1_OK`) green, and the
content-free-receipt invariant it enforces still holds.

## Finding fixed

| # | Severity | Finding | Fix | Guard |
|---|---|---|---|---|
| A1 | Low–Medium (privilege model — script-equivalent read without the per-call confirm) | **The governed CDP read passthrough allowlisted `DOM.resolveNode` and `Runtime.getProperties`.** Those two bridge a DOM node to a live JS `RemoteObject` and walk its properties. Chained (`DOM.getDocument` → `DOM.resolveNode` → `Runtime.getProperties`), a CDP client on a **granted** origin could read an element's **live `.value`** — e.g. a password being typed into a site's own login form — which is a *script-equivalent* read. Running script is `Runtime.evaluate`, which Recognition maps to `RunScript` and which `AgentRules.NeedsPerCallConfirm` makes **ask on every call, in every mode**. The passthrough grant (prompted once, like any read) must not become a back door to script-level reads without that per-call confirm. No hard refusal was crossed (private/internal/`recognition:`/vault were still off-limits), and it needs agent control ON + the origin GRANTED, which is why this is a hardening finding rather than High. | `DOM.resolveNode` and `Runtime.getProperties` are removed from the `ReadPassthrough` allowlist in `CdpMap.cs`, so both now classify as **Refused**. The remaining passthrough methods (`DOM.getDocument`/`getOuterHTML`/`describeNode`/`querySelector*`/box-model/attributes, `CSS.*` computed/matched/inline styles, `Page.getLayoutMetrics`/`getFrameTree`/`getNavigationHistory`, `Accessibility.*`, `DOMSnapshot.captureSnapshot`) give a faithful DOM/layout/style/a11y **structure** read without handing out JS object handles. A client that genuinely needs to read a live JS value uses `Runtime.evaluate`, which asks every time. | Executed negative test: `DOM.resolveNode` and `Runtime.getProperties` classify `Refused`; `Runtime.evaluate` stays `Mapped` (`browser.tests`: "cdp map: DOM-to-JS-object reads are refused; running script stays a per-call RunScript"). |

## Reviewed and already protected (no change needed)

- **Loopback binding + auth-before-routing.** Both `AgentServer` and `CdpServer`
  bind `IPAddress.Loopback` only (never a routable address), use `TcpListener`
  (no urlacl / no admin), and **reject with 401 before any method dispatch** when
  the per-launch bearer token is missing or wrong. The token is 256 bits of
  `RandomNumberGenerator` entropy, minted per launch, shown once, and compared
  with `CryptographicOperations.FixedTimeEquals` (constant time; the early
  length check leaks nothing — the token length is fixed and not secret). A web
  page in an ordinary tab can open a cross-origin `fetch` to `127.0.0.1:<port>`
  but cannot authenticate (it does not hold the token; for CDP the token is a
  URL query parameter it does not know), so DNS-rebinding / port-guessing reach
  the socket and get 401. Bodies are capped (MCP 8 MiB `Content-Length`; CDP
  8 MiB per WS message).
- **One decision core, no bypass.** Every transport and the embedded assistant
  route each request through `AgentRules.Decide` in the executor
  (`MainWindow.Agent.cs`) before anything touches WebView2. Hard refusals
  (`recognition:` pages, private tabs, the vault, `file:`/non-web) return `Deny`
  with no mode or grant able to override; `RunScript`/`FileUpload` return
  `NeedConsent` on every call; other page actions need the origin granted; the
  verdict is re-checked after consent. The **CDP raw-read passthrough**
  (`AgentCdpReadOnUiAsync`) independently re-checks the method class, the
  forbidden-target rule, the rate limit, and the origin grant before it ever
  calls `CallDevToolsProtocolMethodAsync`, and only ever reads the **active**
  tab (a CDP `sessionId`/`targetId` cannot aim it at a background private tab).
- **CDP allowlist excludes bodies/cookies/storage/network.** `Network.*`,
  `Fetch.*`, `Storage.*`, `Network.getResponseBody`, `Storage.getCookies` all
  classify `Refused`; only structure/layout/style/a11y reads pass through, and
  mutations (`Page.navigate`, `Runtime.evaluate`, input) stay `Mapped` through
  the governed executor.
- **Native-messaging host holds no standing privilege.** `recognition.exe
  --agent-native-host` is a thin stdin/stdout bridge to the already-running
  instance's loopback MCP endpoint. It reads the endpoint (url + token) from a
  **DPAPI-protected** file (`runtime/agent_native_endpoint.v1.enc`,
  `CurrentUser` scope) — no token ever lives in the manifest or on the command
  line — re-reads it each message (so turning agent control off mid-session
  fails closed to a clean JSON-RPC error), and every forwarded call still passes
  the running instance's grants + `AgentRules`. The endpoint file is written
  only while agent control is on and deleted when it stops.
- **Export bundle treats its own contents as hostile.** `BundleRules` re-validates
  every login (origin must normalise to an https origin, fields length-capped and
  control-char-stripped, empty password dropped), re-validates every cookie with
  the same `CookieImport.Importable` rule as browser-to-browser import and drops
  expired ones, and carries kept extensions/themes as a **list of metadata only**
  (never bytes — the other device re-installs through its own governance). Logins
  import **additively** and never overwrite a different saved password. The bundle
  is sealed (AES-256-GCM, PBKDF2 of the one-time code); credential-bearing bundles
  are vault-unlocked-only and short-expiry by the caller; receipts stay hash-only
  (enforced by the governed-actions self-test).

## Residual risk / out of scope (unchanged)

- Rendering, JavaScript, networking and the process sandbox are Chromium's
  (WebView2), patched on Microsoft's schedule, not Recognition's.
- Malware already running as the user (X4) can call DPAPI as that user and can
  open loopback ports; the agent transports defend against that only through the
  256-bit per-launch token (a local program that cannot read Recognition's memory
  or Settings UI does not have it). Encrypted-at-rest data defends against another
  user (X3), not against code running as you.
- A granted origin is, by design, one the user told the agent it may read and act
  on; this audit's fix keeps *script-level* reads behind the per-call confirm, but
  structure/layout/text reads on a granted origin remain available (that is the
  grant's purpose).
