#!/usr/bin/env bash
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
VERSION="${1:-1.0.0}"
OUT="$ROOT/dist"
STAGE="$OUT/stage/BepInEx/plugins/BeltOverpass"
rm -rf "$OUT/stage"
mkdir -p "$STAGE"
cp "$ROOT/src/BeltOverpass.Plugin/bin/Release/net472/BeltOverpass.dll" "$STAGE/"
cp "$ROOT/README.md" "$ROOT/LICENSE" "$ROOT/info.json" "$STAGE/"
cp "$ROOT/icon.png" "$STAGE/"
cp "$ROOT/manifest.json" "$ROOT/info.json" "$ROOT/README.md" "$ROOT/icon.png" "$OUT/stage/"
mkdir -p "$OUT/stage/plugins"
cp "$STAGE/BeltOverpass.dll" "$OUT/stage/plugins/"
(cd "$OUT/stage" && zip -qr "$OUT/BeltOverpass-$VERSION.zip" BepInEx plugins manifest.json info.json README.md icon.png)
(
  cd "$OUT"
  sha256sum "BeltOverpass-$VERSION.zip" > "BeltOverpass-$VERSION.zip.sha256"
)
echo "$OUT/BeltOverpass-$VERSION.zip"
