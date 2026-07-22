# Memory budget

Automatic mode targets 140–230 MB in ordinary work and warns only after attributable memory remains above 300 MB for 30 seconds. Reduced Memory limits history, diff and comparison precaching; Performance permits bounded precaching.

While the main window is open, a five-second UI-lifetime timer samples the process monitor. It is stopped when the window closes; it does not retain repository objects or poll Git. This makes the sustained-threshold alert operational rather than relying only on manual settings-page refreshes.

The settings view reports working set, managed heap, and the independently reclaimable history, diff and branch-comparison cache sizes. The comparison cache is capped at 1 MB in Reduced Memory, 16 MB in Automatic and 32 MB in Performance. The normal verification suite includes a Release-mode SQLite scenario with 10,000 cached commit projections: it retrieves one 100-entry page and proves LRU trimming can bring the cache back under budget without retaining the complete result in the UI.
