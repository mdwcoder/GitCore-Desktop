# Security

GitCore Desktop supplies repository paths through `ProcessStartInfo.ArgumentList` and rejects rooted or traversal (`.` / `..`) paths for stage, restore and untracked deletion actions before Git is invoked. Git's `safe.directory` / dubious-ownership errors are classified as an untrusted repository condition; the application does not add global safe-directory exceptions automatically.

Conflict-result writes independently validate their repository-relative destination and refuse any symbolic-link or reparse-point segment in the working tree. This prevents a repository-controlled conflict path from redirecting editor output outside the selected repository.

Arguments are never shell-concatenated. Logs must be sanitized. GitCore Desktop must not persist keys, passphrases, tokens or credential URLs. Untrusted repositories use restricted read behavior until explicitly trusted.
