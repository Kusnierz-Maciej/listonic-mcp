# listonic-mcp

Your [Listonic](https://listonic.com) shopping lists in Claude and other AI assistants. Connect it once, then ask
"add milk and bread to Zakupy", "what's left to buy?" or "I bought everything" in plain words: the assistant reads
and changes your lists for you. Self-hosted, as a Docker container. It's an MCP server, the standard way to give
AI assistants new tools.

> **Unofficial.** Not affiliated with or endorsed by Listonic. It uses the same undocumented API the Listonic apps
> use, which may change without notice. A nightly check against the live service catches such changes early.

![Release](https://img.shields.io/github/v/release/Kusnierz-Maciej/listonic-mcp)
![API compatibility](https://img.shields.io/github/actions/workflow/status/Kusnierz-Maciej/listonic-mcp/verify-api-contract.yml?label=Listonic%20api%20compatibility)
![Last check](https://img.shields.io/badge/dynamic/json?url=https%3A%2F%2Fapi.github.com%2Frepos%2FKusnierz-Maciej%2Flistonic-mcp%2Factions%2Fworkflows%2Fverify-api-contract.yml%2Fruns%3Fstatus%3Dcompleted%26per_page%3D1&query=%24.workflow_runs%5B0%5D.run_started_at&label=last%20check&cacheSeconds=300)

## What it can do

- **See your lists**, your own and the ones shared with you, and what's still to buy on each.
- **Add items**, a whole shopping list at once, with quantities and units; the assistant is told to reuse an item
  already on the list instead of adding a duplicate.
- **Tick off what you bought**, untick, rename or change quantities.
- **Clean up**: delete items, create, rename and delete lists.
- **Ready-made shortcuts** in Claude's "+" menu or as slash commands: what to buy, quick add, bought, clear bought,
  share a list as plain text.
- **Asks before deleting**: reading is marked as harmless, so your assistant can do it without asking; deleting is
  marked as destructive, so the client asks first and names what will be deleted.
- **Each person uses their own Listonic account**, signing in on the connector's sign-in page. Passwords aren't
  stored on the server.

Not supported: moving items between lists, categories, notes on items. Full tool reference:
[MCP tools](docs/MCP-TOOLS.md).

## Running it

Images for `linux/amd64` and `linux/arm64`: `ghcr.io/kusnierz-maciej/listonic-mcp` (`latest` or a version tag such
as `v1.15.0`).

Use Docker Compose: [Running with Docker Compose](src/ListonicMcp/docker/README.md) has ready compose files and an
`.env` template, and shows how to connect claude.ai, Claude Code and other clients. In short: set an API key and a
token secret in `.env`, `docker compose up -d`, then in claude.ai go to Settings → Connectors → **Add custom
connector** with `https://your-host/mcp` and sign in with the API key and your Listonic email and password.

Sign-in needs a Listonic **email and password**: an account that only signs in with Google or Facebook can't be used.

## Hosting

Any Docker host works: a home server, a NAS (a Synology compose file is included), a Raspberry Pi, a small VPS. No
database or volumes, little memory.

claude.ai connects from Anthropic's servers, so the service must be reachable from the internet **over HTTPS**: put
it behind a reverse proxy (Caddy, Traefik, Nginx Proxy Manager…) or a tunnel (Cloudflare Tunnel, ngrok). Only people
with one of your API keys can sign in, and each of them still needs their own Listonic account.

## Documentation

- [Running with Docker Compose](src/ListonicMcp/docker/README.md): setup, reverse proxy, connecting clients,
  upgrades
- [MCP tools](docs/MCP-TOOLS.md): every tool and prompt, with inputs and example outputs
- [Sign-in and security](docs/AUTHENTICATION.md): how sign-in works, API keys, sessions
- [Configuration](docs/CONFIGURATION.md): every setting with its default
- [OpenTelemetry](docs/OPENTELEMETRY.md): sending traces and logs to a collector
- [Development](docs/DEVELOPMENT.md): local runs, stdio mode, tests, the Listonic API notes and diagnostics

## License

[MIT](LICENSE).
