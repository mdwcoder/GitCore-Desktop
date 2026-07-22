# User guide

## Core workflows

To clone, enter an empty destination directory in **Repository path**, enter the remote URL in the **Clone** row, then choose **Clone**. GitCore Desktop rejects a non-empty destination before invoking Git. To initialize instead, enter an empty directory and choose **Initialize**.

Use **Amend** only when intentionally replacing the latest local commit. GitCore Desktop invokes normal `git commit --amend`, so configured hooks continue to run and failures remain visible.

The History view defaults to `HEAD` (the selected current branch). Enter another local branch or revision to inspect it explicitly, use **Previous** and **Next** for 75-commit pages, and filter only the loaded page by subject, author, or hash.

Open a local repository by entering its path. GitCore Desktop then shows its working tree and branch-scoped history. Confirm destructive Git operations after inspecting their preview and recovery point.

## Repository registry

The **Repositories** section lists recently registered local repositories. **Remove from app** deletes only GitCore Desktop's SQLite registration and cache records; it never changes repository files.

**Delete folder permanently** is intentionally a separate action. It requires the confirmation checkbox and typing the complete displayed repository path exactly. The application rejects filesystem roots, the user profile, its own data directory, repository roots that are links/reparse points, and repository trees containing symbolic links or reparse points. Close editors, terminals and Git processes before requesting deletion. This action permanently deletes the selected folder and cannot be undone by GitCore Desktop.

## Branch presets

The Branches view includes `feature/`, `fix/`, `bugfix/`, `hotfix/`, `refactor/`, `chore/`, `docs/`, `test/`, `script/` and `release/`. In Settings, built-in presets can be enabled or disabled and custom prefixes can be added or removed. Select an enabled preset, optionally provide a ticket, and write a description to generate a lowercase slug such as `feature/core-123/add-fast-diff-renderer`. The result remains editable before creating the branch; Git still performs final branch-name validation.

## Git ignore templates

The Git ignore view keeps integrated templates available offline. **Refresh verified templates** downloads only HTTPS sources pinned in the manifest, rejects files over 2 MB, verifies their SHA-256 values, and stores the validated copies in the GitCore Desktop cache. Applying templates preserves existing comments and exact existing lines, adds only missing rules, and always writes a final newline.

## Open repository tools

The Repositories view can open the active repository folder or a terminal scoped to that folder. GitCore Desktop validates that the directory exists first and launches only a platform-native tool with separate arguments: Explorer/Windows Terminal on Windows, Finder/Terminal on macOS, and `xdg-open`/`x-terminal-emulator` on Linux. If the configured platform launcher is unavailable, the operation reports the failure without falling back to a shell command.

Settings reports the availability of the system-default association plus known Cursor, Visual Studio Code, Visual Studio and Zed launchers. Detection only checks known executable names on `PATH`; GitCore Desktop does not execute arbitrary user-provided editor commands.
