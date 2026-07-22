#!/usr/bin/env bash
set -euo pipefail

version="$1"
mkdir -p artifacts/publish

package_app() {
  local rid="$1"
  local architecture="$2"
  local publish_dir="artifacts/publish/GitCoreDesktop-${version}-macos-${architecture}"
  local app_dir="artifacts/GitCoreDesktop-${version}-macos-${architecture}.app"
  dotnet publish src/CoreUtils.GitCore.App/CoreUtils.GitCore.App.csproj -c Release -r "$rid" --self-contained true -o "$publish_dir"
  mkdir -p "$app_dir/Contents/MacOS" "$app_dir/Contents/Resources"
  cp -a "$publish_dir/." "$app_dir/Contents/MacOS/"
  cp scripts/macos/Info.plist "$app_dir/Contents/Info.plist"
  plutil -replace CFBundleVersion -string "${version#v}" "$app_dir/Contents/Info.plist"
  chmod +x "$app_dir/Contents/MacOS/GitCoreDesktop"
  ditto -c -k --sequesterRsrc --keepParent "$app_dir" "artifacts/GitCoreDesktop-${version}-macos-${architecture}.zip"
}

package_app osx-x64 x64
package_app osx-arm64 arm64
