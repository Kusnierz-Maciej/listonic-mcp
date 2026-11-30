# Recon: finding out what the Listonic API does

How to learn the unofficial API when Listonic changes it: a new app version, a flow we haven't used yet (categories,
sharing, notes), or a behaviour the contract tests flag. Framework guideline
[16 API changes & migrations](https://github.com/Kusnierz-Maciej/unofficial-mcp-framework/blob/main/guidelines/16-api-migration.md)
is the general version; this file is the Listonic one.

What the API does is in [API-NOTES.md](API-NOTES.md). This file is about **how to find out**. The workflow is the one
in `CLAUDE.md`: probe → dated finding in API-NOTES → code → live contract test. **The sandbox scenario is what we
keep**: anything learned here ends as a scenario that re-checks it in one command.

**Origin:** the client (`src/ListonicApiClient`, first commit 2026-10-31) talks to `https://api.listonic.com/api`
with the app's public client credentials (`client_id=listonicv2`, API-NOTES → Authentication). How those were first
found isn't recorded; everything in API-NOTES since then is sandbox-verified.

## Rules

- **It's a real account.** Read-only by default. Writes only through the sandbox or live tests, on `[test] ` lists
  they create and delete. Never change account settings, sharing or anything outside a `[test] ` list while
  exploring.
- **Dump every exchange**, not only the interesting ones: the sandbox does it by itself
  (`src/Listonic.Sandbox/out/`), and a browser capture is saved whole (below).
- **Secrets:** raw captures (HARs, dumps, saved network requests) hold live tokens, the password and the account's
  e-mail. They go to gitignored dirs only (`src/Listonic.Sandbox/out/`, `tools/recon/captures/`,
  `tools/recon/work/`). Tracked files get findings, never raw values. Reading a live token out of the browser needs
  the user's OK each time.
- **Tag what you know by how you know it** while a finding is in progress (notes, scenario headers): **[static]** =
  read from the app's code, not seen on the wire; **[probed]** = one request by hand; **[wire]** = seen in the app's
  real traffic. API-NOTES only takes [probed] or [wire] facts, dated.
- **Probe like a user**: small requests, the account's own lists, no loops over ids.
- **Never compute from display text** (category names, labels): use ids and structured fields.

## Which method, in order

| | Method | Use for | Notes |
|---|---|---|---|
| 1 | **Sandbox scenario** (`src/Listonic.Sandbox`) | Anything the client can already send, or new parameters | Same handler chain as the MCP, full dumps. First choice once the request shape is known. |
| 2 | **Web app in the Chrome DevTools MCP** | A flow the app knows and we don't | `https://app.listonic.com` (Next.js, 2026-11-30). Request and response headers and bodies, page-load calls included. |
| 3 | **HAR exported by the user** (Chrome or Safari) | Sign-in, flows that are fiddly to click, the phone app's behaviour seen on the web | Never load it whole (below). |
| 4 | **The web app's code** (`/_next/static/chunks/*.js`) | Endpoints and parameters a capture hasn't exercised; diffing a new version | Names and shapes, not behaviour: confirm on the wire before relying on it. |
| 5 | mitmproxy as the macOS system proxy | Only if 1–4 miss something | Native apps may pin TLS or ignore the proxy: don't start there. |

## Driving the web app (method 2)

**Status: set up, not tried yet (2026-11-30).** The first walk-through fills in "First walk-through" below.

Setup: `chrome-devtools` in the gitignored `.mcp.json` (`npx -y chrome-devtools-mcp@latest`; 1.14.0 on 2026-11-30),
then restart Claude Code and approve the server. It starts its own Chrome with a persistent profile
(`~/.cache/chrome-devtools-mcp/`), separate from the user's own Chrome.

```json
{ "mcpServers": { "chrome-devtools": { "command": "npx", "args": ["-y", "chrome-devtools-mcp@latest"] } } }
```

- **Sign in: the user, by hand**, in the window the MCP opened (`new_page https://app.listonic.com/en/`), once:
  the profile keeps the sign-in. Claude never types the password. Afterwards check it's the expected account
  (the lists match `get_lists`), because the profile keeps whatever account signed in last.
- **Write guard:** `evaluate_script` with [`tools/chrome/guard.js`](../tools/chrome/guard.js) right after sign-in
  and after **every** navigation or reload (a client-side route change keeps it; a full load drops it). It blocks
  every non-GET request to any `listonic.com` host — the API and the app's own origin (Next.js server actions are
  POSTs to the page) — and records them in `window.__guard.blocked`. Check with
  `() => window.__guard ? 'on' : 'off'`. Sign-in and token refresh are POSTs too: if the app signs out mid-session,
  remove the guard (reload), let the user sign in, then install it again.
- **Clicking:** a normal DOM, so `take_snapshot` and click by `uid`; typing with `fill` / `type_text`.
- **Capture:** `list_network_requests` (filter to `listonic`), then `get_network_request(requestFilePath,
  responseFilePath)` for **every** API request of the flow, into `tools/recon/captures/<date> <flow>/` (gitignored,
  inside the workspace — the MCP refuses paths outside the session's start dir).
- **Then** write a sandbox scenario that replays the calls through the client, with a WHAT/WHY/FOUND header.

### First walk-through (to do)

Check and write down here, dated:

- [ ] Which hosts the app calls (`api.listonic.com` like the client? a Next.js `/api` route? both?) and with which
      `client_id`.
- [ ] Whether sign-in hits a bot check (if so: sign in headless and inject the token the way the app stores it,
      as apcoa does).
- [ ] Whether the app keeps a **WebSocket / SignalR** connection for live sync. **The guard doesn't cover WebSocket
      messages or `sendBeacon`**: if it does, extend the guard before clicking anything that could write.
- [ ] That the guard really blocks: try one harmless write (e.g. tick an item on a `[test] ` list made in the
      sandbox) and check it shows in `window.__guard.blocked` and not in the app after a reload.
- [ ] Endpoints and parameters the app uses that we don't → "Seen, not used" in API-NOTES.

## HAR from the user (method 3)

- **Chrome:** DevTools → Network → Preserve log → download arrow → **"Export HAR (with sensitive data)"**. The
  sanitized export drops auth headers, which hides whether a header was sent at all.
- **Safari:** Develop → Show Web Inspector → Network, tick Preserve Log; filter to `listonic` first (the export takes
  only what's filtered). Entries may be out of time order and CORS preflights missing.
- Save as `tools/recon/captures/NNNN <flow>.har` (gitignored, numbered in capture order).

**Reading a capture (Claude): never load it whole** — HARs are mostly assets and get reread. Pull the API entries
with a short script (`python3 -I`, method + URL + status first, then single entries or fields). apcoa's
`tools/recon/web/har.py` (index / show) is the tool to copy when the first HAR arrives.

## Reading the web app's code (method 4)

The app is Next.js: its code is in `/_next/static/chunks/*.js`, listed in the page's `<script>` tags.
Download into `tools/recon/work/web/<date>/` (gitignored) and search it for `api.listonic.com`, path fragments
(`/lists/`, `/categoriesv2`) and parameter names; read the code around a hit with a bounded slice, never the whole
file. Use it to find what to probe, then probe it (method 1 or 2).
