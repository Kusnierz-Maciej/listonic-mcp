#!/bin/sh
# inspector-check.sh : check the MCP server the way a client sees it, with the official MCP Inspector CLI (needs Node).
#
#   tools/inspector-check.sh            offline: fake Listonic credentials (listing tools and prompts calls no API) — CI-able
#   tools/inspector-check.sh --live     also calls get_lists with the live tests' account (user-secrets
#                                        listonic-api-tests, or env Listonic__Email / Listonic__Password)
#
# Checks: tools/list --strict is clean (schema portability: exit 0, empty stderr), the expected tool and prompt names,
# every tool has a title. Env INSPECTOR_VERSION pins the Inspector version. Starts the HTTP host on a free port with
# throwaway dev settings and stops it afterwards.
# Read-only: never calls a tool that writes.
set -eu
cd "$(dirname "$0")/.."
EXPECTED_TOOLS="add_items create_list delete_items delete_list edit_items get_items get_lists rename_list"
EXPECTED_PROMPTS="bought clear_bought quick_add share_as_text what_to_buy"
live=false; [ "${1:-}" = "--live" ] && live=true
work=$(mktemp -d); host=""; trap '[ -n "$host" ] && kill $host 2>/dev/null; rm -rf "$work"' EXIT

port=$(python3 -c 'import socket; s=socket.socket(); s.bind(("127.0.0.1",0)); print(s.getsockname()[1])')
dotnet build src/ListonicMcp -v q -nologo -o "$work/bin" >/dev/null
# The built app itself (not `dotnet run`, whose child would outlive a kill of its PID).
env ASPNETCORE_URLS="http://127.0.0.1:$port" Security__AllowedApiKeys__0=check-key \
    Security__TokenSecret=inspector-check-secret-at-least-32-chars \
    dotnet "$work/bin/ListonicMcp.dll" >"$work/host.log" 2>&1 &
host=$!
ready=false
for _ in $(seq 1 60); do
  curl -s -o /dev/null "http://127.0.0.1:$port/.well-known/oauth-authorization-server" && { ready=true; break; }
  kill -0 $host 2>/dev/null || break
  sleep 1
done
$ready || { echo "FAIL the host didn't start:"; tail -20 "$work/host.log"; exit 1; }

if $live; then
  email=$(printenv Listonic__Email || true); password=$(printenv Listonic__Password || true)
  if [ -n "$email" ] && [ -z "$password" ]; then echo "FAIL Listonic__Email is set but Listonic__Password isn't"; exit 1; fi
  basic=$( { if [ -n "$email" ]; then printf 'Listonic:Email = %s\nListonic:Password = %s\n' "$email" "$password";
             else dotnet user-secrets list --id listonic-api-tests; fi; } | python3 -c 'import sys,base64
d=dict(l.rstrip("\n").split(" = ",1) for l in sys.stdin if " = " in l)
print(base64.b64encode((d["Listonic:Email"]+":"+d["Listonic:Password"]).encode()).decode())')
else
  basic=$(printf 'nobody@example.com:not-used' | base64)
fi
# INSPECTOR_VERSION pins the Inspector (CI does); unset = latest.
I() { npx -y "@modelcontextprotocol/inspector${INSPECTOR_VERSION:+@$INSPECTOR_VERSION}" --cli "http://127.0.0.1:$port/mcp" --header "X-Api-Key: check-key" --header "Authorization: Basic $basic" "$@"; }

fail=0
I --method tools/list --strict >"$work/tools.json" 2>"$work/strict.err" || { echo "FAIL tools/list --strict exited non-zero"; fail=1; }
[ -s "$work/strict.err" ] && { echo "FAIL schema portability:"; cat "$work/strict.err"; fail=1; }
python3 - "$work/tools.json" "$EXPECTED_TOOLS" <<'PY' || fail=1
import json, sys
tools = json.load(open(sys.argv[1]))["tools"]
names = sorted(t["name"] for t in tools); expected = sorted(sys.argv[2].split())
untitled = [t["name"] for t in tools if not (t.get("annotations") or {}).get("title") and not t.get("title")]
ok = names == expected and not untitled
print(("ok  " if ok else "FAIL") + f" tools: {len(names)}" + ("" if names == expected else f" (expected {expected}, got {names})") + (f"; untitled: {untitled}" if untitled else ""))
sys.exit(0 if ok else 1)
PY
I --method prompts/list >"$work/prompts.json"
python3 - "$work/prompts.json" "$EXPECTED_PROMPTS" <<'PY' || fail=1
import json, sys
names = sorted(p["name"] for p in json.load(open(sys.argv[1]))["prompts"]); expected = sorted(sys.argv[2].split())
print(("ok  " if names == expected else "FAIL") + f" prompts: {names}")
sys.exit(0 if names == expected else 1)
PY
if $live; then
  I --method tools/call --tool-name get_lists >"$work/lists.json" 2>&1 || true
  python3 - "$work/lists.json" <<'PY' || fail=1
import json, sys
try:
    d = json.load(open(sys.argv[1])); ok = not d.get("isError") and d["content"][0]["text"].strip() != ""
except Exception:
    ok = False
print(("ok  " if ok else "FAIL") + " get_lists (live)")
sys.exit(0 if ok else 1)
PY
fi
if [ $fail -eq 0 ]; then echo "inspector-check: all good"; else echo "inspector-check: FAILED; host log:"; tail -20 "$work/host.log"; exit 1; fi
