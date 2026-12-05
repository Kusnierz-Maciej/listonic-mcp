# Sign-in and security

| Transport | Used by | How a user signs in | Listonic account |
|---|---|---|---|
| **HTTP** (default) — `…/mcp` | remote clients (claude.ai, Claude Code, ChatGPT…) | **OAuth 2.1** sign-in page (recommended), or legacy `X-Api-Key` + `Authorization: Basic` headers | each user's own |
| **stdio** (`--stdio`) | clients that start the server as a subprocess | none — local process | one, from `Listonic__Email` / `Listonic__Password` |

- **OAuth** — the client discovers the endpoints and opens a sign-in page where the user enters an
  **MCP API key** (from `Security__AllowedApiKeys`) and their **Listonic email + password**. The
  credentials are checked against Listonic, then kept only inside an encrypted token held by the client —
  never stored on the server. If something is wrong, the page says so under the field concerned (the API key,
  or email + password) and keeps everything typed — nothing is cleared or sent back by the server. Sessions
  refresh silently (by default access tokens last an hour, refresh tokens a year); removing a key and restarting
  ends every session created with it.
  - **Where a sign-in may go:** any `https://` address, or `http://localhost`, `127.0.0.1` or `[::1]` on any port
    (local apps). The sign-in page shows the host and the full callback URL: check that it's the app you're connecting
    (claude.ai: `https://claude.ai/api/mcp/auth_callback`) before typing your password. Nothing to configure.
  - **Single use:** an authorization code works once, and each refresh replaces the refresh token. Using an old one
    again ends that session and you sign in again; a 30-second grace covers clients that lost the answer. This
    record is kept in memory: a restart keeps sessions working, but forgets which tokens were used or ended, so
    to end access for good remove the API key and restart.
- **Headers (legacy)** — `X-Api-Key: <key>` plus `Authorization: Basic base64(email:password)`, for clients
  that support custom headers. Still supported, but prefer OAuth: with headers your Listonic password sits in
  the client's config.
- There is **no server-side default account** in HTTP mode.
- **No API key at all:** set `Security__RequireMcpApiKey=false` for a trusted private deployment —
  Listonic email + password are still required.
- Sign-in uses a Listonic **email + password**. An account that only signs in with Google/Facebook has no
  Listonic password, so it most likely can't be used here (not tested).
- Every setting is validated at startup; on bad configuration the server exits with code 1 and lists
  each problem.

Token lifetimes and the other settings: [Configuration](CONFIGURATION.md).
