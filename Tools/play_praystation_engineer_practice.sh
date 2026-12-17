#!/bin/bash
set -euo pipefail
umask 077

check_only=false
if [[ "${1:-}" == "--check" ]]; then
    check_only=true
    shift
fi
fault="${1:-breaker}"
case "$fault" in
    breaker|switch|joint|interview) ;;
    *) echo "Choose breaker, switch, joint or interview." >&2; exit 2 ;;
esac
repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
data="${PRAYSTATION_LOCAL_DATA:-$HOME/.local/share/praystation}"
export DOTNET_ROOT="${DOTNET_ROOT:-$data/dotnet-10.0.404-arm64}"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
port=12129
lobby=true
limit=game.maxplayers=1
session_dir=
if [[ "$fault" == interview ]]; then
    port=12139
    lobby=false
    limit=net.max_connections=1
fi
server="$repo/bin/Content.Server/Content.Server.dll"
client="$repo/bin/Content.Client/Content.Client.dll"
log="$data/engineer-practice-server.log"
hostname="Praystation Engineer Practice"
if [[ "$fault" == interview ]]; then
    hostname="NanoTrasen Recruitment"
fi

if [[ ! -x "$DOTNET_ROOT/dotnet" || ! -f "$server" || ! -f "$client" ]]; then
    echo "The local Praystation preview needs to be built first." >&2
    exit 1
fi
if /usr/sbin/lsof -nP -iTCP:"$port" -sTCP:LISTEN >/dev/null 2>&1 ||
   /usr/sbin/lsof -nP -iUDP:"$port" >/dev/null 2>&1; then
    echo "Engineer Practice is already running. Close that session first." >&2
    exit 1
fi

server_pid=
ollama_pid=
cleanup() {
    local pid
    for pid in "$server_pid" "$ollama_pid"; do
        [[ -n "$pid" ]] || continue
        # Only signal children of this launch, even if a service exited early.
        if jobs -pr | /usr/bin/grep -qx "$pid"; then
            kill -TERM "$pid" 2>/dev/null || true
        fi
        wait "$pid" 2>/dev/null || true
    done
    if [[ -n "$session_dir" ]]; then
        /usr/bin/python3 -I -c 'import shutil,sys; shutil.rmtree(sys.argv[1])' "$session_dir"
    fi
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM
trap 'exit 129' HUP

if [[ "$fault" == interview ]]; then
    # Never reuse the station profile database or the regular practice logs.
    session_dir=$(mktemp -d "${TMPDIR:-/tmp}/praystation-interview.XXXXXXXX")
    data="$session_dir"
    log="$data/server.log"
fi

if [[ ( "$fault" == joint || "$fault" == interview ) && "$check_only" == false ]]; then
    # Only a refused connection permits starting a service. Leave existing listeners alone.
    for ((attempt=0; attempt<40; attempt++)); do
        if inventory=$(/usr/bin/curl -q --noproxy '*' --max-time 3 -s -w '%{http_code}' \
            http://127.0.0.1:11434/api/tags); then
            break
        elif [[ $? != 7 ]]; then
            inventory=
            break
        fi
        if [[ -z "$ollama_pid" ]]; then
            ollama="$HOME/.local/bin/ollama"
            if [[ ! -x "$ollama" ]]; then
                ollama="$(command -v ollama || true)"
            fi
            if [[ ! -x "$ollama" ]]; then
                echo "Joint practice needs Ollama. Make ollama available on PATH or in ~/.local/bin and try again." >&2
                exit 1
            fi
            echo "Starting local Ollama for this practice session."
            OLLAMA_HOST=127.0.0.1:11434 OLLAMA_NO_CLOUD=1 OLLAMA_NOPRUNE=1 "$ollama" serve >/dev/null 2>&1 &
            ollama_pid=$!
        fi
        kill -0 "$ollama_pid" 2>/dev/null || break
        sleep 0.25
    done
    if [[ "${inventory: -3}" != 200 ]]; then
        echo "Could not read Ollama at 127.0.0.1:11434. Check the local service and retry." >&2
        exit 1
    fi
    if ! /usr/bin/python3 -I -c '
import json, sys
try:
    models = json.load(sys.stdin)["models"]
    found = any(m["name"] == "qwen2.5:3b-instruct" for m in models)
except (ValueError, TypeError, KeyError):
    sys.exit("Could not read the local Ollama model list. Check ollama list and retry.")
if not found:
    sys.exit("Joint practice needs qwen2.5:3b-instruct. Use a local Ollama library with that exact tag or open Engineer Practice instead.")
' <<< "${inventory%???}"; then
        exit 1
    fi
fi

mkdir -p "$data/engineer-practice-data"
config="$data/engineer-practice-server.toml"
if [[ ! -e "$config" ]]; then touch "$config"; fi

cd "$repo"
"$DOTNET_ROOT/dotnet" "$server" --data-dir "$data/engineer-practice-data" --config-file "$config" \
    --cvar "net.port=$port" --cvar net.bindto=127.0.0.1 --cvar net.upnp=false \
    --cvar status.enabled=true --cvar "status.bind=127.0.0.1:$port" --cvar hub.advertise=false \
    --cvar auth.mode=1 --cvar auth.allowlocal=true --cvar console.loginlocal=false --cvar console.login_host_user= \
    --cvar "game.hostname=$hostname" --cvar server.id=praystation_engineer_practice \
    --cvar game.defaultpreset=Extended --cvar "game.lobbyenabled=$lobby" --cvar game.lobbyduration=15 \
    --cvar "$limit" --cvar game.map=Packed --cvar game.map_rotation=false --cvar game.role_timers=false \
    --cvar ic.random_characters=false --cvar praystation.power_drill=true \
    --cvar "praystation.engineer_practice=$fault" >"$log" 2>&1 &
server_pid=$!
if [[ "$fault" == interview ]]; then
    echo "NanoTrasen Recruitment · First shift (private role practice)"
else
    echo "Starting private Engineer Practice. Choose Station Engineer once in the lobby."
fi
for ((attempt=1; attempt<=120; attempt++)); do
    if ! kill -0 "$server_pid" 2>/dev/null; then break; fi
    if /usr/bin/curl --noproxy '*' -fsS --max-time 1 "http://127.0.0.1:$port/status" 2>/dev/null |
        /usr/bin/grep -Fq "\"$hostname\""; then
        if $check_only; then
            echo "Private ${hostname#Praystation } server is ready at 127.0.0.1:$port."
            exit 0
        fi
        "$DOTNET_ROOT/dotnet" "$client" --self-contained --username Applicant --connect \
            --connect-address "127.0.0.1:$port" --cvar discord.enabled=false >"$data/engineer-practice-client.log" 2>&1
        exit
    fi
    sleep 1
done

echo "Engineer Practice couldn't start." >&2
tail -15 "$log" >&2
exit 1
