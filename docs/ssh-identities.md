# SSH identities

GitCore Desktop stores only key metadata in SQLite. Private keys are held in an application-owned directory with restrictive permissions. The intended OpenSSH configuration uses `IdentitiesOnly yes`; passphrases must remain memory-only.

`SshKeyService` generates Ed25519 keys through OpenSSH and sends a requested passphrase only through standard input. `GitConfigurationService` writes `user.name`, `user.email` and optional `core.sshCommand` with `--local`; it never changes global Git configuration.

The settings screen creates a profile and, when an SSH alias is supplied, stores only its public metadata in SQLite and rewrites the application-owned OpenSSH configuration. It can also import a user-selected private key: the original is copied into the per-user GitCore directory, its public key and fingerprint are derived through `ssh-keygen`, and only public metadata is persisted. A configuration is rejected if its private-key path is outside that directory.

Deleting an SSH identity requires explicit confirmation. GitCore validates that its private key is directly inside one application-owned identity directory, removes that directory, removes the SQLite metadata and rewrites the isolated SSH configuration. It refuses paths outside that layout and never deletes a general system key.

The selected identity can be tested through `ssh -F <GitCore-config> -T <alias>` with batch mode and zero password prompts. This deliberately does not load general SSH identity configuration. The test has a 20-second timeout and never records command output, passphrases, keys, or tokens. First-time host trust remains an explicit OpenSSH/host-verification decision; GitCore does not accept a host key silently.

For a selected identity, Settings can open the provider's SSH-key settings page without calling a provider API: GitHub, GitLab, Bitbucket and Gitea/Forgejo URLs are resolved locally, including recognized self-hosted GitLab/Bitbucket hosts with a custom port and deployment path prefix. Unknown providers deliberately show no guessed settings URL.

## Automatic identity selection

Settings can store non-secret rules for a selected Git identity using remote host, provider owner/organization, repository name, local path prefix and a priority. When a repository opens, GitCore evaluates only these local records and suggests an identity only when a single highest-ranked candidate matches. Ties are reported for user choice. A suggestion never writes `user.name`, `user.email` or `core.sshCommand`; applying the selected profile remains an explicit repository-local action.
