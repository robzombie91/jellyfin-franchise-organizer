#!/usr/bin/env bash
# Generates a synthetic Jellyfin test library. Usage: gen_media.sh <root>
set -euo pipefail
ROOT="$1"; mkdir -p "$ROOT/tv" "$ROOT/movies"
SRC="$ROOT/.clip.mkv"
[ -f "$SRC" ] || ffmpeg -loglevel error -f lavfi -i testsrc=size=160x90:rate=10 -f lavfi -i sine=frequency=440 \
  -t 3 -c:v libx264 -preset ultrafast -c:a aac -shortest "$SRC"

series() { # dir title tvdb year
  mkdir -p "$ROOT/tv/$1"
  printf '<?xml version="1.0"?>\n<tvshow><title>%s</title><year>%s</year><uniqueid type="tvdb" default="true">%s</uniqueid><tvdbid>%s</tvdbid><premiered>%s-01-01</premiered></tvshow>\n' "$2" "$4" "$3" "$3" "$4" > "$ROOT/tv/$1/tvshow.nfo"
}
ep() { # dir season episode title aired [extra-xml]
  local d="$ROOT/tv/$1/Season $(printf %02d "$2")"; mkdir -p "$d"
  local f="$d/$1 - S$(printf %02d "$2")E$(printf %03d "$3")"
  ln -f "$SRC" "$f.mkv"
  printf '<?xml version="1.0"?>\n<episodedetails><title>%s</title><season>%s</season><episode>%s</episode><aired>%s</aired>%s</episodedetails>\n' "$4" "$2" "$3" "$5" "${6:-}" > "$f.nfo"
}

# Two sequential series (Dragon Ball stand-ins)
series "Saga One" "Saga One" 900001 2001
for s in 1 2; do for e in $(seq 1 5); do ep "Saga One" $s $e "Saga One S${s}E${e}" "2001-$(printf %02d $((s*3)))-$(printf %02d $((e+1)))"; done; done
series "Saga Two" "Saga Two" 900002 2005
for s in 1 2; do for e in $(seq 1 5); do ep "Saga Two" $s $e "Saga Two S${s}E${e}" "2005-$(printf %02d $((s*3)))-$(printf %02d $((e+1)))"; done; done
ep "Saga Two" 0 1 "Saga Two Special" "2005-04-01" "<airsbefore_season>2</airsbefore_season><airsbefore_episode>1</airsbefore_episode>"

# A movie that belongs between the two series
mkdir -p "$ROOT/movies/Saga Movie (2003)"; ln -f "$SRC" "$ROOT/movies/Saga Movie (2003)/Saga Movie (2003).mkv"
printf '<?xml version="1.0"?>\n<movie><title>Saga Movie</title><year>2003</year><premiered>2003-07-01</premiered><uniqueid type="tmdb" default="true">990001</uniqueid></movie>\n' > "$ROOT/movies/Saga Movie (2003)/movie.nfo"

# WWE-scale: two weekly shows, 30 seasons (years) x 52 weeks each
for show in "Wrestle Weekly:900010:1" "Wrestle Friday:900011:5"; do
  IFS=: read -r name id dow <<<"$show"; series "$name" "$name" "$id" 1995
  for y in $(seq 1995 2024); do
    for w in $(seq 1 52); do
      ep "$name" $((y-1994)) $w "$name $y week $w" "$(date -d "$y-01-0$dow +$((w-1)) weeks" +%F)"
    done
  done
done
find "$ROOT" -name '*.mkv' | wc -l
