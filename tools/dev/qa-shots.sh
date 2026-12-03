#!/usr/bin/env bash
# Developer helper: launch PandaPad in several states and capture screenshots.
#   tools/dev/qa-shots.sh <exe> <outdir> [theme] [language]
set -u
EXE="$1"; OUT="$2"; THEME="${3:-dark}"; LANG_="${4:-english}"
mkdir -p "$OUT"
DATA="$OUT/data-$THEME-$LANG_"
for view in main lighting knob media device about routes; do
  taskkill //IM "$(basename "$EXE")" //F >/dev/null 2>&1
  mkdir -p "$DATA"
  printf '{"version":1,"welcomeSeen":true,"theme":"%s","language":"%s"}' "$THEME" "$LANG_" > "$DATA/settings.json"
  ("$EXE" --data "$DATA" --open "$view" &)
  sleep 4
  powershell -ExecutionPolicy Bypass -File "$(dirname "$0")/capture.ps1" -Out "$OUT/$THEME-$LANG_-$view.png" >/dev/null
done
taskkill //IM "$(basename "$EXE")" //F >/dev/null 2>&1
echo done
