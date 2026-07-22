# Git operations

Git commands always use `ProcessStartInfo.ArgumentList`, a stable C locale and no shell. Reads use porcelain v2/NUL formats where available. Merge and rebase create an internal recovery ref before changing history. Hooks are never bypassed automatically.
Remote management supports add, URL update, rename, removal through the workflow API and a non-mutating connectivity check using `git ls-remote`. SCP-style SSH URLs and URI-style SSH/HTTPS/file URLs are accepted only as individual process arguments.

Fetch, pull, push, merge and rebase are recorded locally with a sanitized command, result, duration, exit code and available HEAD values. URLs containing credentials are redacted from this log.

Repository initialization requires an empty destination and uses `git init --initial-branch=main`. Cloning validates URL shape and refuses a non-empty destination before invoking `git clone` with argument-list execution.

Discarding is path-scoped. Tracked working-tree content is restored with `git restore --worktree --source=HEAD -- <path>`; untracked deletion uses `git clean -f -- <path>`. The UI requires an explicit confirmation before either destructive action.

On startup GitCore Desktop executes `git --version`, requires Git 2.30 or newer and reports a missing or unsupported installation before repository actions begin. It never installs Git automatically or without a separate, explicit confirmation.

The **Git setup** screen reads the bundled `config/git-install-manifest.json` and displays platform-appropriate commands for review: `winget` on Windows, supported Linux package-manager commands, Command Line Tools on macOS, and Homebrew only when it is already detected. The selected command can run only after the user confirms it. The executor accepts only a fixed allowlist of platform/package-manager arguments, passes each argument separately, streams bounded progress, and never captures or stores a `sudo` password. A manually configured Git-for-Windows page opens only the official HTTPS site; it does not download or execute an installer.

The manifest also supports a Windows `installer` option with an HTTPS URL, installer arguments and a 64-character `sha256` value. GitCore Desktop downloads this kind of option to its private temporary directory, enforces a 512 MB limit, streams SHA-256 verification before starting it, and removes the downloaded file after the installer exits. The current bundled manifest intentionally exposes `winget` first and no fixed direct-installer URL, because a changing installer cannot be safely shipped without a matching verified checksum.

The **Branches** view manages arbitrary remote names; it never assumes `origin`. It can add/update/test/remove remotes, rename a selected remote, publish a selected local branch and delete a named remote branch only after the dedicated confirmation checkbox is selected. Remote mutations use the Git CLI with separate arguments and are covered against local bare remotes in integration tests.

Explicit branch comparison calculates the merge base and ahead/behind counts, then loads at most 75 exclusive commits for each side using NUL-delimited Git output. The comparison view labels the two bounded pages separately and states when either side has additional commits, avoiding an unbounded history load.

The same comparison lists file statistics with `git diff --numstat --find-renames -z <base>...<source>`. This is intentionally the merge-base-to-source diff: it represents what the source proposes to introduce, not the union of unrelated base-side changes. Binary files are identified without attempting a line count. Git-detected renames retain both paths in the list, and selecting a file opens its bounded, virtualized unified diff with the same `<base>...<source>` semantics.

Local branches can be renamed, published with an explicit upstream, and configured against a chosen remote. Remote branch deletion is an explicit `git push <remote> --delete <branch>` operation and requires a confirmation in the UI before execution.

For supported GitHub, GitLab, Bitbucket and Gitea/Forgejo-style remotes, explicit branch comparison can open a generated PR/MR URL in the default browser. This is a user-triggered navigation only; Git operations do not require provider APIs or tokens.

The provider resolver can normalize a recognized remote and convert it deterministically between HTTPS and SSH form, preserving host, custom port and nested server path. Conversion changes only a displayed/configured remote URL; no provider token or API is involved.

Managed temporary saves use a persistent GitCore marker and stash object ID. Before drop, GitCore Desktop resolves the current `stash@{n}` reference by marker/object ID; it never assumes that a save remains at `stash@{0}`.

Recovery lists managed recovery refs, recent operation records and Git reflog entries. Restoring a recovery ref performs an explicit hard reset only after creating another recovery ref for the current HEAD; the confirmation text warns that working-tree content is discarded. Reflog display uses Git's stable reflog identity/message data and the referenced commit timestamp where Git has no portable reflog-time placeholder.

Branch switching is conservative: a dirty working tree blocks a normal switch and explains the available choices. Selecting **Save changes first** creates a managed stash (including untracked files) before switching; a clean tree is never turned into a new temporary save.

Fetch, pull, push, merge and rebase report incremental Git progress and share one cancellable operation token in the UI. Cancellation requests terminate the Git process tree through the runner; the UI releases the token on completion and when the main window is closed.

The Compare actions validate operation intent before merge/rebase: merge requires the active branch to be the selected base, rebase requires it to be the selected source, and both require a clean working tree. Rebase also requires its explicit rewrite confirmation.

Normal push never forces. A user may explicitly select **Force with lease**, then must separately confirm it; GitCore Desktop passes only `--force-with-lease` and resets both controls after the operation.

Pull requires an explicit strategy: `ff-only`, merge or rebase. The UI defaults to `ff-only`, but first requires a non-mutating preview of the configured upstream, ahead/behind counts, local working-tree state and fast-forward possibility. The user must explicitly confirm that exact preview; changing strategy invalidates it. Push never enables force automatically; the workflow accepts only the explicit `--force-with-lease` option.
