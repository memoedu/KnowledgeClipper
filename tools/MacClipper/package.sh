#!/bin/bash
set -euo pipefail

output=${1:?Specify an absolute, unused output directory}
[[ "$output" == /* && ! -e "$output" ]] || { echo 'Choose a new absolute output directory.' >&2; exit 1; }
[[ "$(uname -sm)" == 'Darwin arm64' ]] || { echo 'Build on an Apple silicon Mac.' >&2; exit 1; }
repo=$(cd "$(dirname "$0")/../.." && pwd)
work=$(mktemp -d)
trap 'rm -rf -- "$work"' EXIT

export NUGET_PACKAGES=${NUGET_PACKAGES:-$(dotnet nuget locals global-packages --list | cut -d' ' -f2-)}
dotnet publish "$repo/tools/MacClipper/MacClipper.csproj" -c Release -r osx-arm64 --self-contained true \
  -p:RuntimeFrameworkVersion=8.0.30 -p:PublishSingleFile=true -o "$work/publish" \
  -p:KnowledgeClipperBuildCache="$work/obj" -p:KnowledgeClipperBuildOutput="$work/bin"
mkdir "$output"
runtime="$NUGET_PACKAGES/microsoft.netcore.app.runtime.osx-arm64/8.0.30"
cp "$runtime/LICENSE.TXT" "$work/publish/dotnet-license.txt"
cp "$runtime/THIRD-PARTY-NOTICES.TXT" "$work/publish/dotnet-notices.txt"
cp "$repo/licenses/managed-NOTICES.txt" "$repo/tools/MacClipper/README.md" "$work/publish/"
"$work/publish/knowledge-clipper" --help
(cd "$work/publish" && zip -q "$output/knowledge-clipper-macos-arm64.zip" knowledge-clipper ./*.txt README.md)
(cd "$output" && shasum -a 256 knowledge-clipper-macos-arm64.zip > SHA256SUMS.txt)
