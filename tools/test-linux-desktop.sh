#!/usr/bin/env bash
set -euo pipefail
# Run in an explicitly owned X display (e.g. xvfb-run -a bash tools/test-linux-desktop.sh APP NEW_DEST).
app_source=$(realpath "$1")
destination=$(realpath -m "$2")
test -n "${DISPLAY:-}" || { echo 'An owned test display is required.' >&2; exit 2; }
test ! -e "$destination" || { echo 'Smoke destination must be new.' >&2; exit 2; }
for tool in xdotool openbox scrot sha256sum; do command -v "$tool" >/dev/null; done
test -f "$app_source/CtxDrop.Desktop"
mkdir -p "$destination/app" "$destination/input" "$destination/cache" "$destination/config" "$destination/data"
cp -a "$app_source/." "$destination/app/"
chmod u+x "$destination/app/CtxDrop.Desktop"
if test -f "$destination/app/ctxdrop-cli"; then chmod u+x "$destination/app/ctxdrop-cli"; fi
touch "$destination/app/CtxDrop.portable"
printf '{"language":"en","theme":"system"}\n' > "$destination/app/config.json"
printf 'Gamma\nBeta\nAlpha\n' > "$destination/input/sample.txt"
before=$(sha256sum "$destination/input/sample.txt" | cut -d ' ' -f1)
export XDG_CACHE_HOME="$destination/cache" XDG_CONFIG_HOME="$destination/config" XDG_DATA_HOME="$destination/data"
openbox --sm-disable > "$destination/openbox.log" 2>&1 &
wm_pid=$!
app_pid=''
cleanup() {
    if test -n "$app_pid" && kill -0 "$app_pid" 2>/dev/null; then kill "$app_pid" 2>/dev/null || true; wait "$app_pid" 2>/dev/null || true; fi
    kill "$wm_pid" 2>/dev/null || true
    wait "$wm_pid" 2>/dev/null || true
}
trap cleanup EXIT
"$destination/app/CtxDrop.Desktop" "$destination/input/sample.txt" > "$destination/desktop.log" 2>&1 &
app_pid=$!
window=$(timeout 40s xdotool search --sync --onlyvisible --pid "$app_pid" --name '^CtxDrop$' | head -n1)
xdotool windowactivate --sync "$window"
xdotool key --clearmodifiers ctrl+f
xdotool type --clearmodifiers --delay 15 'Sort lines by length'
xdotool key --clearmodifiers --delay 150 Down Right
scrot "$destination/menu.png"
xdotool key --clearmodifiers --delay 150 Return
xdotool key --clearmodifiers ctrl+Return
output="$destination/input/sample_length.txt"
for _ in $(seq 1 150); do test -f "$output" && break; kill -0 "$app_pid"; sleep .2; done
test -f "$output" || { scrot "$destination/failure.png"; echo 'Native GUI did not create the expected output.' >&2; exit 1; }
printf 'Beta\nGamma\nAlpha\n' > "$destination/expected.txt"
cmp "$destination/expected.txt" "$output"
after=$(sha256sum "$destination/input/sample.txt" | cut -d ' ' -f1)
test "$before" = "$after"
test -z "$(find "$destination/input" -name '*.partial*' -print -quit)"
scrot "$destination/result.png"
xdotool windowactivate --sync "$window"
xdotool key --clearmodifiers alt+F4
for _ in $(seq 1 75); do if ! kill -0 "$app_pid" 2>/dev/null; then break; fi; sleep .2; done
if kill -0 "$app_pid" 2>/dev/null; then echo 'Native window closed without process exit.' >&2; exit 1; fi
wait "$app_pid"
app_pid=''
printf '{"schema":"ctxdrop.native-linux-smoke/1","passed":true,"sourceSha256":"%s","output":"sample_length.txt","cleanExit":true,"qualification":"X11/Xvfb/Openbox real rendering and keyboard input; not screen-reader or Wayland qualification"}\n' "$before" > "$destination/evidence.json"
cat "$destination/evidence.json"
