#!/usr/bin/env bash
set -euo pipefail
umask 022
site=/var/www/teleprompter-web/prompter.example.com
domain=prompter.example.com
nginx_bin=${NGINX_BIN:-nginx}
require_site() {
  [[ ! -L "$site" ]] || { echo 'Refusing a symbolic-link site root.' >&2; exit 1; }
  if [[ ! -e "$site" ]]; then
    mkdir -p -- "$site/releases"
    printf 'teleprompter-web-v1\n' > "$site/.prompter-managed"
  elif [[ -d "$site" && -z "$(find "$site" -mindepth 1 -maxdepth 1 -print -quit)" ]]; then
    mkdir -p -- "$site/releases"
    printf 'teleprompter-web-v1\n' > "$site/.prompter-managed"
  fi
  [[ "$(cat "$site/.prompter-managed" 2>/dev/null)" = teleprompter-web-v1 && -d "$site/releases" && ! -L "$site/releases" ]] ||
    { echo 'Refusing to change an existing unmanaged site.' >&2; exit 1; }
  for link in current previous; do
    if [[ -e "$site/$link" || -L "$site/$link" ]]; then
      [[ -L "$site/$link" && "$(readlink "$site/$link")" =~ ^releases/[a-zA-Z0-9._-]+$ ]] ||
        { echo "Unexpected $link path. Aborting." >&2; exit 1; }
    fi
  done
}
switch_link() {
  local name=$1 value=$2 temp
  temp=$(mktemp -d "$site/.switch.XXXXXXXX")
  ln -s -- "$value" "$temp/link"
  mv -Tf -- "$temp/link" "$site/$name"
  rmdir -- "$temp"
}
verify_http() {
  local code route body asset
  local args=(--silent --show-error --noproxy '*' --connect-timeout 5 --max-time 15 --resolve "$domain:443:127.0.0.1")
  body=$(curl "${args[@]}" --fail "https://$domain/") || return 1
  asset=$(printf '%s\n' "$body" | sed -nE 's/.*src="(\/assets\/[^"]+\.js)".*/\1/p' | head -n 1)
  [[ -n "$asset" ]] || { echo 'Expected a hashed script asset.' >&2; return 1; }
  for route in / /output "$asset"; do
    code=$(curl "${args[@]}" -o /dev/null -w '%{http_code}' "https://$domain$route") || return 1
    [[ "$code" = 200 ]] || { echo "$route returned $code for a public GET." >&2; return 1; }
    code=$(curl "${args[@]}" --data 'publish-probe' -o /dev/null -w '%{http_code}' "https://$domain$route") || return 1
    [[ "$code" = 405 ]] || { echo "$route returned $code for a POST." >&2; return 1; }
  done
}
if [[ $# -lt 1 || $# -gt 2 || (${1-} != --rollback && $# -ne 2) ]]; then
  echo "Usage: $0 <site.zip> <sha256> | --rollback" >&2
  exit 2
fi
"$nginx_bin" -t
require_site
exec 9>"$site/.publish.lock"
flock -x 9

old=$(readlink "$site/current" || true)
if [[ "$1" = --rollback ]]; then
  candidate=$(readlink "$site/previous" || true)
  [[ -n "$candidate" && -f "$site/$candidate/index.html" ]] || { echo 'No previous release available.' >&2; exit 1; }
else
  archive=$(realpath -- "$1")
  expected=${2,,}
  [[ "$expected" =~ ^[a-f0-9]{64}$ ]] || { echo 'Expected a SHA-256 digest.' >&2; exit 1; }
  actual=$(sha256sum -- "$archive" | cut -d' ' -f1)
  [[ "$actual" = "$expected" ]] || { echo 'SHA-256 mismatch.' >&2; exit 1; }
  id="$(date -u +%Y%m%dT%H%M%SZ)-${expected:0:12}"
  candidate="releases/$id"
  mkdir -- "$site/$candidate"
  python3 - "$archive" "$site/$candidate" <<'PY'
from pathlib import Path, PurePosixPath
import stat, sys, zipfile

archive, destination = sys.argv[1:]
with zipfile.ZipFile(archive) as source:
    for entry in source.infolist():
        name = PurePosixPath(entry.filename)
        if not name.parts or name.is_absolute() or '..' in name.parts or '\\' in entry.filename:
            raise SystemExit('Invalid archive path: ' + entry.filename)
        if stat.S_ISLNK(entry.external_attr >> 16) or name.parts[0] not in {'index.html', 'assets', 'output', 'icon.svg'}:
            raise SystemExit('Unexpected static archive entry: ' + entry.filename)
    source.extractall(destination)
    if not (Path(destination) / 'index.html').is_file():
        raise SystemExit('Static entrypoint not found')
PY
fi

switch_link current "$candidate"
if ! verify_http; then
  if [[ -n "$old" ]]; then
    switch_link current "$old"
  else
    unlink -- "$site/current"
  fi
  echo 'The candidate failed the public read-only HTTPS smoke test. The active release was restored.' >&2
  exit 1
fi
if [[ -n "$old" && "$old" != "$candidate" ]]; then
  switch_link previous "$old"
fi
echo "Active release: $candidate"
