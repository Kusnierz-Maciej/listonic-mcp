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

**Status: works (first walk-through 2026-11-30).** Findings below.

Setup: `chrome-devtools` in the gitignored `.mcp.json` (`npx -y chrome-devtools-mcp@latest`; 1.14.0 on 2026-11-30),
then restart Claude Code and approve the server. It starts its own Chrome with a persistent profile
(`~/.cache/chrome-devtools-mcp/`), separate from the user's own Chrome.

```json
{ "mcpServers": { "chrome-devtools": { "command": "npx", "args": ["-y", "chrome-devtools-mcp@latest"] } } }
```

**Signing in** (the test account from the live tests' user-secrets; nobody types the password):

1. `dotnet run --project src/Listonic.Sandbox -- web-login`: one login on the client, then writes
   `src/Listonic.Sandbox/out/<run>/web-login.js` (owner-only) and a copy of `guard.js` next to it.
2. `new_page https://app.listonic.com/en` (or navigate there), then `evaluate_script(sourcePath=…/web-login.js)` in
   the default function format; it answers `injected (token expires in 86400 s) …`. **Delete the file** right after.
3. Navigate to `https://app.listonic.com/en` **with the guard as `initScript`** (below). Check the account: the
   sidebar shows the test e-mail and the lists match `get_lists`. The profile keeps this sign-in for the next session
   (the token lasts 24 h; after that the app refreshes it, which the guard blocks: run `web-login` again).

Why injection, not the app's form: on a first visit the app creates an **anonymous account** (`POST
/anonymousaccount`, then a login as it), and its sign-in posts to `loginextended?…&autoMerge=1`, which could merge
that account into the test account. The app decides who is signed in **from the `ls.authorizationData` cookie on
`.app.listonic.com`**: on every load it deletes a host-only copy (legacy clean-up) and, without the domain cookie,
goes anonymous. `web-login.js` sets that cookie exactly like the app (`domain=.app.listonic.com; secure;
samesite=lax`), plus `localStorage["auth-persist"]`, and clears the cached profile. Details in the scenario's header.

- **Write guard, from the first byte:** pass the contents of [`tools/chrome/guard.js`](../tools/chrome/guard.js) as
  `navigate_page(initScript=…)` on **every** full navigation or reload (it applies to that one navigation).
  Installing it with `evaluate_script` after the load is too late for the app's start-up requests — on 2026-11-30 the
  anonymous-account POSTs went out before it. A client-side route change keeps it. It blocks every non-GET request to
  any `listonic.com` host — the API and the app's own origin — and records them in `window.__guard.blocked`; check
  with `() => window.__guard`. Verified 2026-11-30: ticking an item on a `[test] ` list was blocked
  (`PATCH /lists/{id}/items/{itemId}`), the server kept it unticked.
- **Writes are delayed and optimistic:** the app shows a change at once and sends it **about 2 s later**. A blocked
  write still looks done in the app until a reload. Wait a few seconds before reading `window.__guard.blocked` or the
  server.
- **Clicking:** a normal DOM, so `take_snapshot` and click by `uid`; typing with `fill` / `type_text`.
- **Capture:** `list_network_requests` (filter to `xhr`/`fetch`), then `get_network_request(requestFilePath,
  responseFilePath)` into `tools/recon/captures/<date> <flow>/` (gitignored, inside the workspace — the MCP refuses
  paths outside the session's start dir). **It still prints every request header inline, `Authorization` bearer
  included** — only bodies go to the files. Don't call it on authenticated requests when the token matters; the test
  account's 24 h token is the accepted exposure.
- **Then** write a sandbox scenario that replays the calls through the client, with a WHAT/WHY/FOUND header.

### First walk-through (2026-11-30)

- [x] **Hosts:** the app calls the same `https://api.listonic.com/api` as this client [wire], with the same public
      client credentials (`clientauthorization` header, `client_id=listonicv2`) and extra headers `Version: web:4.0.0`,
      `DeviceId`, `Culture`, `LCode`. Plus `app.listonic.com/_next/data/…` (page data, GET) and
      `button.listonic.com/api/shoppinglists/links/{id}` [static]. No Next.js `/api` routes.
- [x] **Bot check:** none seen; injection is used anyway (anonymous-account merge, above).
- [x] **Live sync:** none. No WebSocket, SignalR or Firestore traffic; the `EventSource`/Firestore/`sendBeacon` hits
      in the bundle are Sentry and the Firebase SDK. Lists refresh by polling with `X-Last-Version`. The guard covers
      every write path the app uses.
- [x] **Guard:** blocks the app's writes — when installed through `initScript` (above).
- [x] **Endpoints the app has and we don't:** in API-NOTES → "Seen, not used" (check-all, sort,
      sharing, friends, refresh-token login). The batch add/delete (`multipleitems`) found here were probed with the
      sandbox `batch-items` and now back `add_items` / `delete_items`.

App code for this walk-through: `tools/recon/work/web/2026-11-30/` (gitignored; `curl` the chunks listed in the
page's `<script>` tags).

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
