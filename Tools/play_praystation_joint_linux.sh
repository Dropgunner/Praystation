#!/bin/bash
set -euo pipefail
umask 077

usage() { echo 'Usage: ./play-praystation.sh [--check]'; }
fail() { printf '%s\n' "$*" >&2; exit 1; }

case "${1-}" in
    --help|-h) usage; exit 0 ;;
    --check|'') [[ $# -le 1 ]] || { usage >&2; exit 2; } ;;
    *) usage >&2; exit 2 ;;
esac
[[ $(uname -s) == Linux && $(uname -m) == x86_64 ]] ||
    fail 'This build needs x86-64 Linux (Intel/AMD), not ARM.'
command -v curl >/dev/null || fail 'Install curl, then reopen the launcher.'
cd -- "$(dirname -- "${BASH_SOURCE[0]}")"
export DOTNET_ROOT="$PWD/Runtime"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
dotnet="$DOTNET_ROOT/dotnet"
server="$PWD/bin/Content.Server/Content.Server.dll"
client="$PWD/bin/Content.Client/Content.Client.dll"
[[ -x $dotnet && -f $server && -f $client ]] ||
    fail 'Extract the whole archive and keep its folders together.'
"$dotnet" --list-runtimes | grep -q '^Microsoft\.NETCore\.App 10\.' ||
    fail 'The bundled .NET runtime could not load. Check the Linux packages in START HERE.txt.'

check="${1-}"
if [[ $check != --check ]]; then
    [[ -n ${DISPLAY-}${WAYLAND_DISPLAY-} ]] ||
        fail 'Open a terminal in your Linux desktop session and run the launcher there.'
    if ! curl -q --noproxy '*' -fsS --max-time 4 http://127.0.0.1:11434/api/tags >/dev/null; then
        if ! command -v ollama >/dev/null; then
            fail 'Install Ollama from https://docs.ollama.com/linux and start it locally first.'
        fi
        fail 'Ollama is installed but not answering locally. Start it with OLLAMA_HOST=127.0.0.1:11434 OLLAMA_NO_CLOUD=1 ollama serve in a separate terminal.'
    fi
    if ! curl -q --noproxy '*' -fsS --max-time 8 -H 'Content-Type: application/json' \
        --data '{"model":"qwen2.5:3b-instruct"}' http://127.0.0.1:11434/api/show >/dev/null; then
        fail 'Download the local model first: OLLAMA_HOST=127.0.0.1:11434 ollama pull qwen2.5:3b-instruct'
    fi
fi

state="${XDG_STATE_HOME:-$HOME/.local/state}/praystation-joint-practice"
mkdir -p -- "$state"
run=$(mktemp -d "$state/run.XXXXXXXX")
: > "$run/server.toml"
server_pid= client_pid=
cleanup() {
    local pid
    for pid in "$client_pid" "$server_pid"; do
        [[ -n $pid ]] || continue
        if jobs -pr | grep -qx "$pid"; then kill -TERM "$pid" 2>/dev/null || true; fi
        wait "$pid" 2>/dev/null || true
    done
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM
trap 'exit 129' HUP
port=12129
name="Praystation Joint Practice ${run##*.}"
if curl -q --noproxy '*' -s --max-time 1 "http://127.0.0.1:$port/status" >/dev/null; then
    fail "Another local session is using port $port. Close it before reopening."
fi

"$dotnet" "$server" --data-dir "$run/data" --config-file "$run/server.toml" \
    --cvar "net.port=$port" --cvar net.bindto=127.0.0.1 --cvar net.upnp=false \
    --cvar status.enabled=true --cvar "status.bind=127.0.0.1:$port" --cvar hub.advertise=false \
    --cvar auth.mode=1 --cvar auth.allowlocal=true --cvar console.loginlocal=false --cvar console.login_host_user= \
    --cvar "game.hostname=$name" --cvar server.id=praystation_joint_practice \
    --cvar game.defaultpreset=Extended --cvar game.lobbyenabled=true --cvar game.lobbyduration=15 \
    --cvar game.maxplayers=1 --cvar game.map=Packed --cvar game.map_rotation=false --cvar game.role_timers=false \
    --cvar ic.random_characters=false --cvar praystation.power_drill=true --cvar praystation.engineer_practice=joint \
    >"$run/server.log" 2>&1 &
server_pid=$!
echo "Starting private Joint Practice. Logs: $run"
for ((attempt=0; attempt<120; attempt++)); do
    kill -0 "$server_pid" 2>/dev/null || break
    if curl -q --noproxy '*' -fsS --max-time 1 "http://127.0.0.1:$port/status" 2>/dev/null |
        grep -Fq "\"$name\""; then
        if [[ $check == --check ]]; then
            echo "Private Joint Practice server is ready at 127.0.0.1:$port."
            exit 0
        fi
        echo 'Choose Station Engineer in the lobby.'
        "$dotnet" "$client" --self-contained --username Playtester --connect \
            --connect-address "127.0.0.1:$port" --cvar discord.enabled=false >"$run/client.log" 2>&1 &
        client_pid=$!
        wait "$client_pid" || fail "The client exited with an error. See $run/client.log."
        client_pid=
        exit 0
    fi
    sleep 1
done
tail -15 "$run/server.log" >&2
fail "The local server could not start. See $run/server.log."
