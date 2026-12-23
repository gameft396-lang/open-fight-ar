#!/usr/bin/env bash
# Binary assets (3D models, sounds, screenshots, Gradle wrapper jar) are stored
# as base64 text (*.b64) in this repository. Run this once after cloning, and
# CI runs it automatically before every build.
set -euo pipefail
cd "$(dirname "$0")/.."
count=0
while IFS= read -r -d '' f; do
  base64 -d "$f" > "${f%.b64}"
  count=$((count + 1))
done < <(find . -path ./node_modules -prune -o -path '*/node_modules' -prune -o -name '*.b64' -print0)
echo "Restored $count binary asset(s)."
