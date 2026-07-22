[Español](README.es.md) | [English](README.en.md)

---

# GitCore Desktop

GitCore Desktop is a fast, cross-platform Git client built with .NET and Avalonia. It focuses on reviewing changes and history, comparing branches, running safe Git operations, and managing per-repository, independent SSH identities.

## Status

`v0.1.0-preview` is under active development.

## What It Does

- Opens and manages local repositories, with live status and diffs.
- Reviews history, branches, and commits through a bounded, readable diff viewer.
- Runs safe Git operations: stage, restore, commits, branches, remotes, and sync.
- Resolves conflicts through a dedicated editor that validates in-repository paths.
- Recovers repositories from intermediate states without losing work.
- Manages independent SSH identities (Ed25519) per repository, without touching global Git configuration.
- Suggests identities automatically based on remote host, owner, repository, or local path, always requiring explicit confirmation before applying.
- Links to known providers (GitHub, GitLab, Bitbucket, Gitea/Forgejo) to open their SSH key settings pages.

## Stack

- .NET 10 (`global.json` pins the exact SDK)
- Avalonia UI (cross-platform: Windows, Linux, macOS)
- Git CLI as the source of truth (commands are never shell-concatenated)
- SQLite as a regenerable cache, not a source of truth

## Source Availability

The source code is publicly visible, but this repository does not provide a license. No explicit permission is granted to modify, redistribute, or create derivative works from this code.

## Security and Unsigned Binaries

Releases are intentionally unsigned. Verify `SHA256SUMS` before running a downloaded build. Windows SmartScreen and macOS Gatekeeper may require a manual open action; read the release notes before bypassing any operating-system warning.

GitCore Desktop never persists keys, passphrases, tokens, or credential URLs, and it does not add global `safe.directory` exceptions automatically.

## Development

Requires the .NET SDK specified in `global.json`, Git 2.38 or newer, and a desktop environment supported by Avalonia.

```bash
dotnet restore
dotnet build -c Release
dotnet test -c Release
```

## Releases

Every push to `main` automatically generates a preview version (`0.1.0-preview.<date>.<sha>`), tags it, builds self-contained binaries for Linux, Windows, and macOS, and publishes a GitHub release with `SHA256SUMS`:

| Platform | Format |
| --- | --- |
| Linux (x64) | `.tar.gz` and `.deb` |
| Windows (x64) | `.zip` |
| macOS (x64 and arm64) | `.zip` (`.app` bundle) |

Manual releases can also be published by pushing a SemVer tag (`vX.Y.Z`).

## Project Structure

```text
GitCore Desktop/
  src/
    CoreUtils.GitCore.App/            entry point (Avalonia)
    CoreUtils.GitCore.Application/    operation coordination
    CoreUtils.GitCore.Domain/         domain models
    CoreUtils.GitCore.Git/            Git CLI integration
    CoreUtils.GitCore.Infrastructure/ SSH, paths, external services
    CoreUtils.GitCore.Providers/      remote provider resolution
    CoreUtils.GitCore.Storage/        SQLite cache
    CoreUtils.GitCore.UI/             views and controls
  tests/
  scripts/                           per-platform packaging
  docs/                               architecture and design decisions
```

## Documentation

See [`docs/`](docs) for architecture, design decisions, Git operations, SSH identities, storage/cache, and the user guide.
