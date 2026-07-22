# ADR 0001: Git CLI is the source of truth

GitCore Desktop invokes the installed official Git executable with `ProcessStartInfo.ArgumentList`. It does not use LibGit2Sharp as its Git engine.

Machine-oriented Git formats (`--porcelain=v2 -z`, `for-each-ref` and explicit format strings) are preferred over human-facing output. Every command runs without a shell, uses a fixed locale and disables interactive credential prompts.

This keeps behavior aligned with each repository's installed Git, hooks, configuration and recovery mechanisms.
