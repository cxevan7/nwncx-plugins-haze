#!/usr/bin/env bash
# Builds every native plugin as a Linux NativeAOT shared library (.so) and stages each plugin's folder in <out-dir>,
# its plugin.json naming the .so. Plugins whose helpers are Windows-only (aitex's ONNX Runtime, dlss's NGX) are left out.
# Run inside the CX checkout's dev shell: nix develop -c bash tools/build-linux.sh <out-dir>
#
# Usage: tools/build-linux.sh <out-dir>
set -euo pipefail
cd "$(dirname "$0")/.."
OUT="${1:?usage: tools/build-linux.sh <out-dir>}"
mkdir -p "$OUT" build/plugins-linux

for dir in plugins/*/; do
  id=$(basename "$dir")
  ls "$dir"*.csproj >/dev/null 2>&1 || continue
  helpers=$(python3 -c "import json,sys; print(len(json.load(open(sys.argv[1])).get('helpers',[])))" "$dir/plugin.json")
  if [ "$helpers" != "0" ]; then echo "   $id left out: its helpers are Windows-only"; continue; fi
  dll=$(python3 -c "import json,sys; print(json.load(open(sys.argv[1]))['library'])" "$dir/plugin.json")
  lib="${dll%.dll}.so"
  stage="build/plugins-linux/$id"
  rm -rf "$stage" && mkdir -p "$stage"
  echo ">> plugin $id ($lib)"
  if ! dotnet publish "$dir" -c Release -r linux-x64 -o "build/plugins-linux/$id.pub" > "build/plugins-linux/$id.log" 2>&1; then
    echo "!! $id: publish FAILED (build/plugins-linux/$id.log)"; grep -E " error " "build/plugins-linux/$id.log" | head -5; exit 1
  fi
  built=$(find "build/plugins-linux/$id.pub" -maxdepth 1 -name "$lib" | head -1)
  [ -n "$built" ] || { echo "!! $id: publish wrote no $lib"; exit 1; }
  cp "$built" "$stage/$lib"
  python3 -c "import json,sys; m=json.load(open(sys.argv[1])); m['library']=sys.argv[2]; open(sys.argv[3],'w').write(json.dumps(m, indent=2)+'\n')" \
    "$dir/plugin.json" "$lib" "$stage/plugin.json"
  rm -rf "${OUT:?}/$id" && cp -r "$stage" "$OUT/$id"
done
[ -n "$(ls -A "$OUT")" ] || { echo "!! no plugin was staged in $OUT" >&2; exit 1; }
echo ">> plugins staged in $OUT:"; ls -1 "$OUT"
