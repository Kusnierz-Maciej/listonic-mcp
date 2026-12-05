# listonic-mcp

## Framework guidelines

This server follows the shared guidelines for our unofficial-API MCP servers in **unofficial-mcp-framework**
(`~/GitPersonal/unofficial-mcp-framework`, https://github.com/Kusnierz-Maciej/unofficial-mcp-framework); listonic-mcp
is the reference implementation. Start from its `README.md` index and open only the topic you need.

- Before changing a cross-cutting pattern (auth/OAuth, tool registration and errors, rate limiting, sandbox, live
  contract tests, telemetry, configuration, CI/release), read the matching guideline.
- When listonic gets a new or better pattern, update the guidelines too: the guideline file, `status/alignment.md`,
  and a new dated, tagged version in its `CHANGELOG.md` with an "Act on:" line per server — that's how the other
  servers see what's new.

## Git

- Pull from remote using fast-forward only (`pull.ff = only`); never create merge commits when syncing main.

## Configuration conventions

When adding or changing any setting:

1. **Default in `appsettings.json`** — every key has a sensible built-in default here. These files are
   build-time defaults, not something operators edit.
2. **Dev overrides in `appsettings.Development.json`** — only values that differ from the default.
3. **`appsettings.Production.json`** — only values that differ from the default; omit anything that matches.
4. **`src/ListonicMcp/docker/docker-compose.prod.yml`** (clean, generic) and **`…/docker-compose.synology.yml`**
   (prod + human-readable `simple` console logging block) — operators configure the server here, via
   environment variables (`Section__Key`). Keep a commented reference block with the default values so
   every knob is visible in one place. Secrets go in `.env` (see `src/ListonicMcp/docker/.env.example`), never in compose.
5. **Document in `docs/CONFIGURATION.md`** — every operator-facing setting should be described (the README stays
   user-facing: what it is, what it can do, running, hosting; technical detail goes to `docs/`).

## Debugging API / MCP issues — use Listonic.Sandbox

When diagnosing an API or MCP problem (unexpected status codes, odd response bodies, auth issues,
retry behaviour), use the **`src/Listonic.Sandbox`** project. It drives the real API client (same
handler chain as the app, rate limit included) and dumps **every HTTP exchange in full** — request
line, all headers (including the bearer token), request body (including the login password),
response status, headers and body — so wire behaviour can be inspected instead of guessed.

```sh
dotnet run --project src/Listonic.Sandbox                         # list scenarios
dotnet run --project src/Listonic.Sandbox -- dump-lists           # run one
dotnet run --project src/Listonic.Sandbox -- dump-items "Zakupy"  # scenario with an argument
```

Each run writes `src/Listonic.Sandbox/out/<UTC-timestamp>/` containing one `NNNN_METHOD_path.http`
file per exchange, plus `run.log` (free-form notes and tool output) and `meta.txt`. The run prints the
dump directory at the end — read the `.http` files there to analyse the issue.

- Credentials: the live tests' user-secrets store (`Listonic:Email` / `Listonic:Password`, set with
  `dotnet user-secrets --project src/ListonicApiClient.Tests set …`) or `Listonic__Email` /
  `Listonic__Password` env vars.
- Add a probe by implementing `IScenario` (in `Scenarios/`) and registering it in `ScenarioRegistry`.
  Each scenario carries a WHAT/WHY/FOUND doc header. Read-only: `dump-lists`, `dump-items`,
  `dump-categories`, `tools-smoke`. `login-probe` and `web-login` (signs the test account in for the web app in
  Chrome, docs/RECON.md) touch no data; run `login-probe` sparingly. `roundtrip`,
  `category-assign` and `batch-items` (the batch add/delete calls) write, but only to `[test] …` lists they create and
  delete.
- The dump handler is attached innermost on both the API and login clients via the optional
  `configureClient` hook on `AddListonicApiClient`, so it captures each physical send — including the
  auth handler's 401 retry re-send.
- Dumps contain **live tokens and passwords**; `out/` is gitignored and must never be committed.

For a flow the client can't send yet — or a walk-through of the Listonic web app in Chrome (Chrome DevTools MCP,
sign-in with the sandbox `web-login`, write guard `tools/chrome/guard.js` as `initScript`) — follow
[`docs/RECON.md`](docs/RECON.md). `get_network_request` prints request headers (bearer tokens) inline.

### Safety

This is a real account. Keep casual probing read-only; write tests only on lists prefixed `[test] `
that the scenario/test creates and deletes itself.

## Checking the MCP server — MCP Inspector CLI

Use the official MCP Inspector in CLI mode (`npx -y @modelcontextprotocol/inspector --cli …`, needs Node) to
check the server as a client sees it: tool list, schemas, annotations, real tool calls. Run it after any
change to tools, descriptions, parameters or auth.

Start the HTTP host with dev settings (the key and secret are throwaway dev values):

```sh
Security__AllowedApiKeys__0=dev-key \
Security__TokenSecret=dev-token-secret-at-least-32-chars-long \
dotnet run --project src/ListonicMcp   # launch profile: http://localhost:5100
```

Authenticate with the header path; build the Basic value from the live tests' user-secrets
(`Listonic:Email` / `Listonic:Password` in `src/ListonicApiClient.Tests`) without printing it:

```sh
LB=$(dotnet user-secrets list --project src/ListonicApiClient.Tests | python3 -c 'import sys,base64
d=dict(l.rstrip("\n").split(" = ",1) for l in sys.stdin if " = " in l)
print(base64.b64encode((d["Listonic:Email"]+":"+d["Listonic:Password"]).encode()).decode())')
I() { npx -y @modelcontextprotocol/inspector --cli http://localhost:5100/mcp \
        --header "X-Api-Key: dev-key" --header "Authorization: Basic $LB" "$@"; }

I --method tools/list --strict          # schema portability: full report on stderr, exit 6 on errors
I --method tools/call --tool-name get_lists
I --method tools/call --tool-name get_items --tool-args-json '{"listId":"123","listName":"Zakupy"}'
I --method prompts/list
I --method prompts/get --prompt-name bought --prompt-args list=Zakupy
```

- `--strict` must stay clean (empty stderr, exit 0) — `ToolSchemaTests` guards the same in unit tests.
- **`tools/inspector-check.sh`** does the standard checks in one go (own host on a free port, built dll, fake
  credentials): `--strict` clean, expected tool and prompt names, every tool titled; `--live` adds a `get_lists` call.
  PR checks run it offline with the Inspector pinned (`INSPECTOR_VERSION`). **When you add, rename or remove a tool
  or prompt, update `EXPECTED_TOOLS` / `EXPECTED_PROMPTS` in the script.**
- `--tool-arg k=v` sends numeric-looking values as JSON **numbers**; the server accepts them for string
  parameters, but use `--tool-args-json` when you need exact types.
- A tool error shows as `"isError": true` with the message in `content[0].text` and a `tool_is_error` line;
  an opaque "An error occurred invoking '<tool>'" with nothing after the colon means an exception escaped
  `ToolErrors.GuardAsync` or argument binding — check the server log.
- stdio — `--method` must come **before** the server command (after `-- --stdio` it is passed to the server and
  the CLI says "Method is required"); the host's own user-secrets have no Listonic account, so pass it with `-e`:
  `npx -y @modelcontextprotocol/inspector --cli --method tools/list -e Listonic__Email=… -e Listonic__Password=… dotnet run --project src/ListonicMcp -- --stdio 2>/dev/null`.
- Same safety rules as the sandbox: read-only calls freely; write calls only against a `[test] ` list.
- For the OAuth sign-in page and other UI, use the Inspector web UI (`npx @modelcontextprotocol/inspector`,
  transport Streamable HTTP) — see `docs/DEVELOPMENT.md`.

## Live API tests = the API contract

The live tests (`[Category("LiveApi")]` in `src/ListonicApiClient.Tests`) are the contract check against
the unofficial Listonic API; CI runs them nightly against the latest release.

- **Every API behaviour the code relies on needs a live test** — status codes (including silent `200`s
  the tools work around), payload shapes and encodings. When code starts depending on a new behaviour,
  add the test in `LiveApiContractTests` and a row in the contract table in `docs/API-NOTES.md`.
  Verify the behaviour with the sandbox first.
- **Live tests never run in parallel**: every live test class carries `[NotInParallel(LiveApi.Serial)]`
  (one real account, one rate limit, shared `[test] ` cleanup).
- Write only to lists the test creates, named with the `[test] ` prefix, and delete them in `finally`.
- **Preflight:** `LiveApi.SweepOnceAtStartAsync()` first checks the account's credentials are set and not blank
  (`ApiClientFactory.RequireCredentials`), so without them every live class fails at once with how to set them and
  nothing calls the API; `Credentials_AreConfigured` names it in the report.
- Every live test class also has `[Before(HookType.Class)]` → `LiveApi.SweepOnceAtStartAsync()` (removes
  `[test] ` lists left by a crashed previous run; runs once per test run, whichever class starts first)
  and `[After(HookType.Class)]` → `LiveApi.SweepTestListsAsync()` (normal cleanup).
