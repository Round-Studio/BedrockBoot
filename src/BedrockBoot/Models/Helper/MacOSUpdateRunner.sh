#!/bin/bash
set -euo pipefail
# All paths are prepared by MacOSAppUpdater; never evaluate downloaded code as an updater.
target="$1"
stage="$2"
backup="$3"
parent_pid="$4"
workspace="$5"
token="$6"

[[ "$token" =~ ^[a-f0-9]{32}$ && "$parent_pid" =~ ^[0-9]+$ ]] || exit 2
[[ "$workspace" == /* && "${workspace##*/}" == "macos-$token" && -d "$workspace" && ! -L "$workspace" ]] || exit 2
parent_dir="${target%/*}"
[[ "$target" == /*.app && -d "$target/Contents/MacOS" && ! -L "$target" ]] || exit 2
[[ "$stage" == "$parent_dir/.BedrockBoot.update-$token.app" && -d "$stage/Contents/MacOS" && ! -L "$stage" ]] || exit 2
[[ "$backup" == "$parent_dir/.BedrockBoot.backup-$token.app" && ! -e "$backup" && ! -L "$backup" ]] || exit 2
[[ -f "$workspace/target" && ! -L "$workspace/target" && "$(< "$workspace/target")" == "$target" ]] || exit 2
[[ -x "$stage/Contents/MacOS/BedrockBoot" && -x "$target/Contents/MacOS/BedrockBoot" ]] || exit 2

exec >> "$workspace/updater.log" 2>&1
trap '' HUP
moved_old=0
installed_new=0
success=0
new_pid=""
finish() {
  code=$?
  trap - EXIT
  if [[ "$success" -ne 1 ]]; then
    printf 'Update failed (%s); restoring the installed bundle.\n' "$code"
    if [[ -n "$new_pid" ]] && kill -0 "$new_pid" 2>/dev/null; then
      kill "$new_pid" 2>/dev/null || true
      for ((j=0; j<10; j++)); do
        kill -0 "$new_pid" 2>/dev/null || break
        /bin/sleep 1
      done
      if kill -0 "$new_pid" 2>/dev/null; then
        kill -KILL "$new_pid" 2>/dev/null || true
      fi
      wait "$new_pid" 2>/dev/null || true
    fi
    if [[ "$installed_new" -eq 1 && -d "$target" && ! -e "$stage" ]]; then
      /bin/mv "$target" "$stage" || true
    fi
    if [[ "$moved_old" -eq 1 && -d "$backup" && ! -e "$target" ]]; then
      /bin/mv "$backup" "$target" || true
    fi
    if [[ "$moved_old" -eq 1 && -x "$target/Contents/MacOS/BedrockBoot" ]]; then
      "$target/Contents/MacOS/BedrockBoot" >> "$workspace/recovery.log" 2>&1 &
    fi
    printf 'failure' > "$workspace/result"
  else
    printf 'success' > "$workspace/result"
  fi
}
trap finish EXIT
printf '%s' "$token" > "$workspace/ready"

# Do not touch the installed bundle until the task has committed the handoff.
for ((i=0; i<30; i++)); do
  if [[ -f "$workspace/proceed" && "$(< "$workspace/proceed")" == "$token" ]]; then
    break
  fi
  /bin/sleep 1
done
[[ -f "$workspace/proceed" && "$(< "$workspace/proceed")" == "$token" ]] || exit 3
for ((i=0; i<120; i++)); do
  kill -0 "$parent_pid" 2>/dev/null || break
  /bin/sleep 1
done
if kill -0 "$parent_pid" 2>/dev/null; then
  printf 'The old launcher did not exit; leaving it untouched.\n'
  exit 4
fi

/bin/mv "$target" "$backup"
moved_old=1
/bin/mv "$stage" "$target"
installed_new=1
"$target/Contents/MacOS/BedrockBoot" --mac-update-complete "$workspace" "$token" &
new_pid=$!
for ((i=0; i<120; i++)); do
  if [[ -f "$workspace/startup.ok" && "$(< "$workspace/startup.ok")" == "$token" ]]; then
    success=1
    break
  fi
  kill -0 "$new_pid" 2>/dev/null || break
  /bin/sleep 1
done
[[ "$success" -eq 1 ]] || exit 5
# Only this attempt's backup is removed, after the replacement window has opened.
/bin/rm -rf -- "$backup"
printf 'The replacement launcher acknowledged startup.\n'
