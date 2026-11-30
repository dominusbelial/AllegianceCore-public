#!/usr/bin/env bash
#
# P499 — package the Android head's assets into src/Allegiance.ClientCore.Android/Assets/.
#
# Two inputs, both already in the repo / machine:
#   1. The P498 artwork manifest (docs/reports/P498_ARTWORK_MANIFEST.json) — the
#      exact ~206 Artwork files the client actually opens. They are copied from
#      the manifest's artworkRoot into Assets/artwork/ (POSIX relative paths
#      preserved), where the AndroidAssetSource reads them at runtime.
#   2. The DesktopGL head's COMPILED MGCB Content (the .xnb models/textures/
#      fonts the shared library loads via Content.Load, Content.RootDirectory =
#      "Content"). Copied into Assets/Content/ so MonoGame.Android's
#      ContentManager finds them in the APK's assets.
#
# The generated Assets/artwork and Assets/Content are GITIGNORED (the source of
# truth is the manifest + the MGCB content project); only the packer script,
# the manifest and Assets/connect.json are committed. Run before
# scripts/build-android-head.sh (or let that script invoke this first).
#
# Usage:  scripts/pack-android-assets.sh
# Exit:   0 on success.

set -euo pipefail

REPO="$(cd "$(dirname "$0")/.." && pwd)"
MANIFEST="$REPO/docs/reports/P498_ARTWORK_MANIFEST.json"
CONTENT_DIR="$REPO/src/Allegiance.ClientCore.MonoGame/bin/Debug/net10.0/Content"
ASSETS_DIR="$REPO/src/Allegiance.ClientCore.Android/Assets"

[ -f "$MANIFEST" ] || { echo "manifest missing: $MANIFEST"; exit 1; }
[ -d "$CONTENT_DIR" ] || { echo "compiled Content missing; build the DesktopGL head first: $CONTENT_DIR"; exit 1; }

python3 - "$MANIFEST" "$ASSETS_DIR" <<'PY'
import json, os, shutil, sys
manifest_path, assets_dir = sys.argv[1], sys.argv[2]
with open(manifest_path) as f:
    m = json.load(f)
# The manifest records the artwork tree it was captured from; a machine whose
# artwork lives elsewhere (a corpus mounted outside the checkout, exported as
# ALLEGIANCE_ARTWORK_PATH by local.env) can override it without rewriting the
# committed manifest.
root = os.environ.get("ALLEGIANCE_ARTWORK_PATH") or m["artworkRoot"]
dst = os.path.join(assets_dir, "artwork")
copied = 0
total = 0
missing = []
for e in m["files"]:
    rel = e["path"]
    src = os.path.join(root, *rel.split("/"))
    out = os.path.join(dst, *rel.split("/"))
    if os.path.isfile(src):
        os.makedirs(os.path.dirname(out), exist_ok=True)
        shutil.copyfile(src, out)
        copied += 1
        total += os.path.getsize(out)
    else:
        missing.append(rel)
print(f"artwork: {copied} files, {total:,} bytes -> {dst} (root {root})")
if missing:
    print(f"artwork: MISSING {len(missing)} file(s): {missing[:10]}", file=sys.stderr)
    sys.exit(1)
PY

# Compiled MGCB Content -> Assets/Content/
if [ -d "$CONTENT_DIR" ]; then
  rm -rf "$ASSETS_DIR/Content"
  cp -r "$CONTENT_DIR" "$ASSETS_DIR/Content"
  echo "content: $(find "$ASSETS_DIR/Content" -type f | wc -l) files, $(du -sb "$ASSETS_DIR/Content" | cut -f1) bytes -> $ASSETS_DIR/Content"
fi

# ── P1116 — the EMBEDDED SERVER's artwork set ────────────────────────────────
# The embedded server (Allegiance.Server, linked into the APK by the Android
# head for the offline skirmish) reads artwork from a filesystem root
# (config.ArtPath): the static core, the map, maps.txt/ranks.txt and the .cvh
# collision corpus. Android assets are not a filesystem, so the app extracts
# this subtree into app-private storage on first launch
# (src/Allegiance.ClientCore.Android/ServerArtworkExtractor.cs). Only the files
# the server opens are staged: no .mdl textures (the server reads none).
python3 - "$MANIFEST" "$ASSETS_DIR" <<'PY'
import hashlib, json, os, shutil, sys

manifest_path, assets_dir = sys.argv[1], sys.argv[2]
with open(manifest_path) as f:
    manifest = json.load(f)
root = os.environ.get("ALLEGIANCE_ARTWORK_PATH") or manifest["artworkRoot"]

# Keep in step with ServerAssetSet.RequiredFiles (src/Allegiance.SinglePlayer/
# ServerAssetSet.cs): the static core, the two catalogs and the skirmish map.
required = ["PCore001.igc", "maps.txt", "ranks.txt", "m2xspiderw.igc"]
hulls = sorted(n for n in os.listdir(root) if n.lower().endswith(".cvh"))
if not hulls:
    print("server artwork: no .cvh collision hulls under " + root, file=sys.stderr)
    sys.exit(1)

staging = os.path.join(assets_dir, "server.new")
if os.path.isdir(staging):
    shutil.rmtree(staging)
os.makedirs(staging)

sizes = {}
missing = []
for name in required + hulls:
    src = os.path.join(root, name)
    if not os.path.isfile(src):
        missing.append(name)
        continue
    shutil.copyfile(src, os.path.join(staging, name))
    sizes[name] = os.path.getsize(src)
if missing:
    print("server artwork: MISSING " + ", ".join(missing), file=sys.stderr)
    sys.exit(1)

# Version token = SHA-256 over sorted "name<TAB>size<LF>" (ServerAssetSet.Fingerprint),
# so a changed core/map/hull file re-extracts on the device after an app update.
payload = "".join(name + "\t" + str(sizes[name]) + "\n" for name in sorted(sizes))
version = hashlib.sha256(payload.encode("utf-8")).hexdigest()
with open(os.path.join(staging, "SERVER_ASSETS.version"), "w", encoding="utf-8", newline="\n") as f:
    f.write(version + "\n")

target = os.path.join(assets_dir, "server")
if os.path.isdir(target):
    shutil.rmtree(target)
os.rename(staging, target)
print("server artwork: %d files, %d bytes -> %s (version %s...)" %
      (len(sizes), sum(sizes.values()), target, version[:12]))
PY

echo "done. Assets staged under $ASSETS_DIR (artwork + Content + connect.json + server)."
