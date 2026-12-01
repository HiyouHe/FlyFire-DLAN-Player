#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
CSPROJ="$ROOT/src/FlyFire.DlanPlayer/FlyFire.DlanPlayer.csproj"
DOTNET="${DOTNET:-$USERPROFILE/.dotnet/dotnet}"

# 用法: publish.sh [x.y.z] [--force]
# 不带版本号时读取 csproj 中的 <Version>，每个版本发布到 publish/<版本>/ 独立目录。
FORCE=0
VERSION_ARG=""
for arg in "$@"; do
  case "$arg" in
    --force) FORCE=1 ;;
    *) VERSION_ARG="$arg" ;;
  esac
done

if [ -n "$VERSION_ARG" ]; then
  VERSION="$VERSION_ARG"
else
  VERSION="$(sed -n 's/^[[:space:]]*<Version>\([^<]*\)<\/Version>.*/\1/p' "$CSPROJ" | head -n 1)"
fi

if [[ ! "$VERSION" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
  echo "版本号格式应为 x.y.z（例如 0.0.1），收到: ${VERSION:-<空>}" >&2
  exit 1
fi

if [ ! -x "$DOTNET" ]; then
  DOTNET="dotnet"
fi

OUT="$ROOT/publish/$VERSION"
if [ -d "$OUT" ] && [ -n "$(ls -A "$OUT")" ] && [ "$FORCE" -eq 0 ]; then
  echo "版本目录已存在且非空: $OUT" >&2
  echo "如需覆盖请加 --force，或换一个版本号。" >&2
  exit 1
fi

mkdir -p "$OUT"

"$DOTNET" publish "$CSPROJ" \
  -c Release \
  -p:Version="$VERSION" \
  -p:AssemblyVersion="$VERSION.0" \
  -p:FileVersion="$VERSION.0" \
  -o "$OUT"

cp "$ROOT/LICENSE" "$OUT/LICENSE"
cp "$ROOT/README.md" "$OUT/README.md"

# 静态 HTML（欢迎页/说明书）发布时把版本文本同步为本次发布版本
for page in Welcome.htm Help.htm; do
  if [ -f "$OUT/$page" ]; then
    sed -i -E "s/(Ver：)[0-9]+\.[0-9]+\.[0-9]+/\1$VERSION/g" "$OUT/$page"
  fi
done

echo "Published to: $OUT"
echo "Existing versions:"
ls -1 "$ROOT/publish"
