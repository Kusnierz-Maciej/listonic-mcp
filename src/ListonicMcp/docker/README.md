# Running with Docker Compose

Release images are published to GitHub Container Registry for `linux/amd64` and `linux/arm64`:
`ghcr.io/kusnierz-maciej/listonic-mcp:<tag>` (e.g. `v1.15.0`, see the
[releases](https://github.com/Kusnierz-Maciej/listonic-mcp/releases)) and `:latest`.

## Setup

1. Copy a compose file from this folder as `docker-compose.yml`:
   - [`docker-compose.prod.yml`](docker-compose.prod.yml): generic, any host.
   - [`docker-compose.synology.yml`](docker-compose.synology.yml): the same, with readable single-line logs for
     Synology Container Manager (Project → Create → pick the folder).

   Each lists every non-secret setting with its default value (mostly commented out): edit or uncomment to change.
   Reference: [Configuration](../../../docs/CONFIGURATION.md).
2. Copy [`.env.example`](.env.example) next to it as `.env` and set the secrets: at least one
   `Security__AllowedApiKeys__N` and a long, random, **stable** `Security__TokenSecret` (`openssl rand -base64 48`;
   changing it signs everyone out). Escape `$` as `$$`.
3. Start it:

   ```sh
   docker compose up -d
   ```

   It listens on host port `9011`. Every setting is checked at start; on bad configuration the server exits with
   code 1 and lists each problem (`docker logs listonic-mcp`).

## Reverse proxy (HTTPS)

The server must be reachable over **HTTPS** for remote clients, e.g. through
[Cloudflare Tunnel](https://developers.cloudflare.com/cloudflare-one/connections/connect-networks/), ngrok, or a
reverse proxy. The proxy must forward `X-Forwarded-Proto` / `X-Forwarded-Host` (most do by default); if the OAuth
metadata at `/.well-known/oauth-authorization-server` shows `http://` URLs, claude.ai's sign-in will fail.

## Connecting a client

**claude.ai** → Settings → Connectors → **Add custom connector** → URL `https://your-host/mcp` → **Add**, then sign
in on the page that opens (API key + Listonic email/password). How sign-in works:
[Sign-in and security](../../../docs/AUTHENTICATION.md).

**Claude Code** (`.mcp.json` or `~/.claude.json`):

```json
{ "mcpServers": { "listonic": { "type": "http", "url": "https://your-host/mcp" } } }
```

or, with the legacy headers instead of OAuth:

```json
{
  "mcpServers": {
    "listonic": {
      "type": "http",
      "url": "https://your-host/mcp",
      "headers": { "X-Api-Key": "<key>", "Authorization": "Basic <base64(email:password)>" }
    }
  }
}
```

Running the server locally as a subprocess (stdio) instead: [Development](../../../docs/DEVELOPMENT.md#stdio-mode).

## Upgrade

Change the image tag in `docker-compose.yml` (or keep `latest`), then:

```sh
docker compose pull && docker compose up -d
```

> After updating the server, refresh the connector's tool list (claude.ai: Settings → Connectors → Listonic →
> Refresh tool list) so the client picks up changed tool descriptions.

## Logs

```sh
docker logs listonic-mcp -f
```

One line per tool call, sign-in and Listonic login; levels in [Configuration](../../../docs/CONFIGURATION.md).
OpenTelemetry export is off by default: [OpenTelemetry](../../../docs/OPENTELEMETRY.md).
