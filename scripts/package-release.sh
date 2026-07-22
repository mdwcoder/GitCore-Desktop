#!/usr/bin/env bash
set -euo pipefail

version="$1"
mkdir -p artifacts/publish
dotnet publish src/CoreUtils.GitCore.App/CoreUtils.GitCore.App.csproj -c Release -r linux-x64 --self-contained true -o "artifacts/publish/GitCoreDesktop-${version}-linux-x64"
tar -C artifacts/publish -czf "artifacts/GitCoreDesktop-${version}-linux-x64.tar.gz" "GitCoreDesktop-${version}-linux-x64"
mkdir -p "artifacts/deb/usr/lib/gitcore-desktop" "artifacts/deb/usr/bin" "artifacts/deb/DEBIAN"
cp -a "artifacts/publish/GitCoreDesktop-${version}-linux-x64/." "artifacts/deb/usr/lib/gitcore-desktop/"
printf 'Package: gitcore-desktop\nVersion: %s\nArchitecture: amd64\nMaintainer: CoreUtils\nDescription: GitCore Desktop\n' "${version#v}" > artifacts/deb/DEBIAN/control
printf '#!/usr/bin/env sh\nexec /usr/lib/gitcore-desktop/GitCoreDesktop "$@"\n' > artifacts/deb/usr/bin/gitcore-desktop
chmod 0755 artifacts/deb/usr/bin/gitcore-desktop
dpkg-deb --root-owner-group --build artifacts/deb "artifacts/gitcore-desktop_${version#v}_amd64.deb"
