# GitCore Desktop

GitCore Desktop is a fast, cross-platform Git client for reviewing changes, history, branch comparison, safe Git operations and independent SSH identities.

## Status

`v0.1.0-preview` is under active development.

## Source availability

The source code is publicly visible, but this repository does not provide a license. No explicit permission is granted to modify, redistribute, or create derivative works from this code.

## Security and unsigned binaries

Releases are intentionally unsigned. Verify `SHA256SUMS` before running a downloaded build. Windows SmartScreen and macOS Gatekeeper may require a manual open action; read the release notes before bypassing any operating-system warning.

## Development

Requires the .NET SDK specified in `global.json`, Git 2.38 or newer and a desktop environment supported by Avalonia.

```text
dotnet restore
dotnet build -c Release
dotnet test -c Release
```
