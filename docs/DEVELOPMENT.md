# Development

Built on .NET 10 and ASP.NET Core. Working with Claude Code: [CLAUDE.md](../CLAUDE.md) (sandbox, Inspector CLI,
live-test rules). Shared patterns across our unofficial-API MCP servers:
[unofficial-mcp-framework](https://github.com/Kusnierz-Maciej/unofficial-mcp-framework).

## Local run

```bash
dotnet user-secrets --project src/ListonicMcp set "Security:AllowedApiKeys:0" "dev-key"
dotnet user-secrets --project src/ListonicMcp set "Security:TokenSecret" "dev-token-secret-at-least-32-chars-long"
dotnet run --project src/ListonicMcp      # http://localhost:5100/mcp
```

Test it with the official [MCP Inspector](https://github.com/modelcontextprotocol/inspector)
(`npx @modelcontextprotocol/inspector`, needs Node): transport **Streamable HTTP**, URL
`http://localhost:5100/mcp`, **Connect** — the sign-in page opens; use `dev-key` + your Listonic account.
Claude Code works the same way, or send the headers. For stdio:
`npx @modelcontextprotocol/inspector -e Listonic__Email=… -e Listonic__Password=… dotnet run --project src/ListonicMcp -- --stdio`.

To see exactly what goes over the wire, use the diagnostic sandbox — see `CLAUDE.md`
(`dotnet run --project src/Listonic.Sandbox`).

## stdio mode

For clients that start the server as a subprocess. No sign-in: one Listonic account, from the environment.

```json
{
  "mcpServers": {
    "listonic": {
      "command": "dotnet",
      "args": ["run", "--project", "src/ListonicMcp", "--", "--stdio"],
      "env": { "Listonic__Email": "your@email.com", "Listonic__Password": "yourpassword" }
    }
  }
}
```

## Tests

```bash
# Unit + offline tests — no account, no network (what PR checks run, with the Inspector check below)
dotnet test --solution src/ListonicMcp.slnx --treenode-filter '/**[Category!=LiveApi]'

# Live API tests — real account (see "Live tests" below)
dotnet user-secrets --project src/ListonicApiClient.Tests set "Listonic:Email" "your@email.com"
dotnet user-secrets --project src/ListonicApiClient.Tests set "Listonic:Password" "yourpassword"
dotnet test --project src/ListonicApiClient.Tests --treenode-filter '/**[Category=LiveApi]'
```

Credentials can also come from `Listonic__Email` / `Listonic__Password` environment variables.

### Live tests

**Live tests** are the contract check for the unofficial Listonic API: every API behaviour the server
relies on has one (mapped to the code in the table in [API notes](API-NOTES.md#contracts-guarded-by-live-tests)).
They run nightly in CI against the latest release, and an issue is opened when they fail. They:

- stop at once, with one message saying how to set them, when the account's email or password is missing or
  blank — before any Listonic call;
- run **one at a time** (never in parallel) — one real account, one rate limit;
- write only to lists they create, named `[test] …`, and delete them;
- delete every `[test] ` list once when the run starts (so a crashed or cancelled run is cleaned up by
  the next one) and after each test class.

Pull requests never touch the account: they run the unit + offline tests — including the whole OAuth sign-in
flow against an in-memory server with a mocked Listonic (`OAuthFlowTests`) — and the offline Inspector check.

### MCP Inspector check

The server as a client sees it: `tools/list --strict` (schemas portable across clients), the expected tool and
prompt names, and a title on every tool. Pull requests run it offline (no account); `--live` also calls
`get_lists` with the live tests' account. Needs Node.

```bash
tools/inspector-check.sh          # offline
tools/inspector-check.sh --live   # + one read-only tool call
```

## More

- [API notes](API-NOTES.md): what the Listonic API really does, and the contracts the live tests guard
- [Recon](RECON.md): how to find out what the API does (sandbox, the web app in Chrome, HAR files)
- [MCP tools](MCP-TOOLS.md): calls to Listonic per tool, edge cases
