#!/usr/bin/env bash
# Makes the website's films and photos again from the app as it is now, with made-up songs.
# Needs the .NET SDK, ffmpeg (libvpx-vp9 and libx264) and about 2 GB of memory. Takes about 5 minutes.
set -euo pipefail
cd "$(dirname "$0")/.."
shots="${SITE_MEDIA_DIR:-$(mktemp -d)}"
if [ "${1:-}" != "--encode-only" ]; then
  SITE_MEDIA_DIR="$shots" dotnet test Tests/Singularity.HeadlessTests --filter "FullyQualifiedName~SiteMediaTests"
fi
out=site/media
film() {
  ffmpeg -v error -y -framerate 30 -i "$shots/$1/%04d.png" -c:v libx264 -preset slow -crf 25 -pix_fmt yuv420p -movflags +faststart "$out/$1.mp4"
  ffmpeg -v error -y -framerate 30 -i "$shots/$1/%04d.png" -c:v libvpx-vp9 -crf 36 -b:v 0 -row-mt 1 -cpu-used 3 -pix_fmt yuv420p "$out/$1.webm"
  ffmpeg -v error -y -i "$shots/$1/$2.png" -q:v 4 "$out/$1.jpg"
}
photo() { ffmpeg -v error -y -i "$shots/$1.png" -q:v 3 "$out/$1.jpg"; }
film sing 0170 & film duel 0170 & film dance 0040 & film neon 0040 & film browse 0015 &
photo add-songs; photo song-select; photo results
wait
# The picture shown when someone shares a link to the site.
ffmpeg -v error -y -i "$shots/dance/0040.png" -vf "crop=1280:672:0:30,scale=1200:630" -q:v 3 "$out/share.jpg"
