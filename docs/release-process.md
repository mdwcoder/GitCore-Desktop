# Release process

Tags matching the release glob enter the release workflow, then the workflow rejects anything that is not SemVer with a leading `v` (for example, `v0.1.0` or `v1.2.3-rc.1`). Artifacts are unsigned and include `SHA256SUMS`. Users must verify checksums and manually acknowledge SmartScreen or Gatekeeper warnings where required.

The product executable is `GitCoreDesktop`. Linux release packaging installs it under `/usr/lib/gitcore-desktop/`, adds `/usr/bin/gitcore-desktop` as a launcher, strips only the release tag's leading `v` for Debian's numeric `Version` field, and builds the package with root-owned metadata for reproducibility. macOS bundles use the same executable name in `CFBundleExecutable`; Windows ZIPs contain the self-contained product executable. No release script signs, notarizes or silently installs certificates.

Native AOT is deliberately not part of the release matrix yet. It remains gated on compiled Avalonia bindings and target-platform AOT smoke tests; current releases use the verified self-contained managed publication.

The macOS package script publishes both `osx-x64` and `osx-arm64` bundles from its macOS job, so the release workflow does not carry a misleading single-RID matrix value. Local verification covers Bash syntax and PowerShell parser syntax; actual packaging and platform smoke validation remain CI responsibilities on their respective hosted runners.
