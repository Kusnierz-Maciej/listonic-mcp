# Configuration

Set in the compose file (or `.env` for secrets) using the `Section__Key` convention. Every key has its default
built into the image (`appsettings.json`); the compose files list every non-secret setting with its default,
commented out. Setup: [Running with Docker Compose](../src/ListonicMcp/docker/README.md).

| Setting | Default | |
|---|---|---|
| `Security__AllowedApiKeys__N` | — | MCP API keys (secret). At least one while keys are required. |
| `Security__TokenSecret` | — | Required (secret). ≥ 32 chars, stable; secures OAuth tokens. |
| `Security__RequireMcpApiKey` | `true` | `false` drops the API-key gate. |
| `Prompts__Enabled` | `true` | `false` removes the MCP prompts (and list-name completions). |
| `RateLimit__TokenLimit` / `RateLimit__ReplenishmentPeriod` | `15` / `00:00:00.5` | Client-side limit on Listonic calls: a burst, then one call per period (extra calls wait). Loosen at your own risk. |
| `Resilience__AttemptTimeout` | `00:00:03` | Time limit of one attempt at a Listonic call (`00:00:00.1` to `00:01:00`). Waiting for the rate limit doesn't count. |
| `Resilience__MaxRetries` / `Resilience__MaxRetryDelay` | `2` / `00:00:00.5` | Retries after a temporary failure (`0` to `5`, `0` = off; login retries at most once) and the longest pause before one (at most `00:00:10`). With the defaults one Listonic call takes at most 10 s; a tool may make several. What is retried: [API-NOTES.md](API-NOTES.md#timeouts-and-retries). |
| `OAuth__AuthorizationCodeLifetime` / `__AccessTokenLifetime` / `__RefreshTokenLifetime` | `00:01:00` / `01:00:00` / `365.00:00:00` | Code: how long the client has to swap the one-time code it gets after a successful sign-in for tokens (done automatically within a second; the sign-in form itself has no time limit). Access: lifetime of the token sent on every call (renewed silently). Refresh: how long a client may stay idle before signing in again. |
| `OAuth__RefreshTokenReuseGrace` | `00:00:30` | How long a refresh token still works after it was replaced (lost answer, parallel refresh); later reuse ends the session. `00:00:00` = strictly single use, at most `00:05:00`. |
| `Telemetry__Enabled` | `false` | OpenTelemetry export of traces + logs — see [OPENTELEMETRY.md](OPENTELEMETRY.md). |
| `Telemetry__OtlpEndpoint` | `http://localhost:4317` | Absolute http(s) OTLP endpoint. |
| `Logging__LogLevel__Default` | `Information` | App logs: one line per tool call, sign-in, login. |
| `Logging__LogLevel__Microsoft.AspNetCore` / `…Microsoft.AspNetCore.Hosting.Diagnostics` | `Warning` / `Information` | Framework noise (routing, result writing) off; one start + one finished line (status, duration) per HTTP request kept. |
| `Logging__LogLevel__System.Net.Http.HttpClient` | `Information` | Each outbound Listonic call with status and duration (4 lines per call; query strings are shown as `?*`). Set `Warning` to quiet it. |
| `Logging__LogLevel__ModelContextProtocol` | `Information` | Each MCP method handled (timing, client name) and every tool result (`IsError`). |
| `Logging__Console__…` | `simple`, single-line, scopes on | Console format; the Synology compose sets it explicitly for `docker logs`. |
| `Listonic__Email` / `Listonic__Password` | — | stdio mode only. |

Calls to Listonic are rate-limited client-side (by default bursts of 15, then 2 per second; extra calls wait).
Every setting is validated at startup; on bad configuration the server exits with code 1 and lists each problem.
