# Conflict editor

Conflict files are read from Git stages 1, 2 and 3 using `git show :1:path`, `:2:path` and `:3:path`. The editor exposes base, current content, incoming content and an editable result. It supports accepting the current or incoming whole-file version, combining both orders, manual edits, save, mark resolved, continue and abort. It never presents a semantic merge as automatic.

For merge and pull conflicts the panes are labelled **current branch content** and **merged branch content**. During a rebase the labels deliberately change to **base branch content** and **commit being reapplied**; this avoids the misleading `ours`/`theirs` terminology, whose practical meaning reverses during a rebase. “Accept both” fills the editable result but requires review before save and marking the file resolved.

Complete classic Git marker ranges are also listed as individual conflict blocks. The selected block can take current, incoming or both sides in either order, while unrelated result text remains unchanged. Manual edits immediately re-evaluate the available complete markers. The file can be opened with the operating system's configured external editor after its path is confirmed to remain inside the selected repository and contain no symbolic-link or reparse-point segment. No shell command is composed from repository content.

The in-app editor has an 8 MB text limit for both Git stages and the working-tree result. Binary or oversized conflicts are rejected before being loaded into UI memory and can be opened through the external-editor action instead.
