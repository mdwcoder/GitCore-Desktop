using CoreUtils.GitCore.Domain;

namespace CoreUtils.GitCore.Git;

/// <summary>Parses machine-readable <c>git status --porcelain=v2 -z --branch</c> output.</summary>
public static class GitStatusParser
{
    /// <summary>Parses a porcelain status document.</summary>
    public static RepositoryStatus Parse(string porcelain, RepositoryOperationKind activeOperation, bool hasIndexLock)
    {
        ArgumentNullException.ThrowIfNull(porcelain);
        string? branch = null;
        string head = string.Empty;
        string? upstream = null;
        var ahead = 0;
        var behind = 0;
        var staged = new List<FileChange>();
        var unstaged = new List<FileChange>();
        var untracked = new List<FileChange>();
        var conflicts = new List<FileChange>();

        var entries = porcelain.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        for (var index = 0; index < entries.Length; index++)
        {
            var entry = entries[index];
            if (entry.StartsWith("# branch.head ", StringComparison.Ordinal))
            {
                branch = entry[14..];
                continue;
            }

            if (entry.StartsWith("# branch.oid ", StringComparison.Ordinal))
            {
                head = entry[13..];
                continue;
            }

            if (entry.StartsWith("# branch.upstream ", StringComparison.Ordinal))
            {
                upstream = entry[18..];
                continue;
            }

            if (entry.StartsWith("# branch.ab ", StringComparison.Ordinal))
            {
                ParseAheadBehind(entry[12..], out ahead, out behind);
                continue;
            }

            if (entry.StartsWith("? ", StringComparison.Ordinal))
            {
                untracked.Add(new FileChange(entry[2..], null, FileChangeKind.Untracked, false));
                continue;
            }

            if (entry.StartsWith("u ", StringComparison.Ordinal))
            {
                var path = LastField(entry);
                conflicts.Add(new FileChange(path, null, FileChangeKind.Unmerged, false));
                continue;
            }

            if (entry.StartsWith("1 ", StringComparison.Ordinal) || entry.StartsWith("2 ", StringComparison.Ordinal))
            {
                var fields = entry.Split(' ', 10, StringSplitOptions.None);
                if (fields.Length < 9)
                {
                    continue;
                }

                var xy = fields[1];
                var path = fields[^1];
                string? originalPath = null;
                if (entry.StartsWith("2 ", StringComparison.Ordinal) && index + 1 < entries.Length)
                {
                    originalPath = entries[++index];
                }

                var kind = ToKind(xy);
                if (xy.Length >= 2 && xy[0] != '.')
                {
                    staged.Add(new FileChange(path, originalPath, kind, false));
                }

                if (xy.Length >= 2 && xy[1] != '.')
                {
                    unstaged.Add(new FileChange(path, originalPath, kind, false));
                }
            }
        }

        var detached = string.Equals(branch, "(detached)", StringComparison.Ordinal);
        return new RepositoryStatus(branch, head, upstream, ahead, behind, staged, unstaged, untracked, conflicts, activeOperation, detached, hasIndexLock);
    }

    private static void ParseAheadBehind(string value, out int ahead, out int behind)
    {
        ahead = 0;
        behind = 0;
        foreach (var field in value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (field.Length < 2 || !int.TryParse(field[1..], out var count))
            {
                continue;
            }

            if (field[0] == '+')
            {
                ahead = count;
            }
            else if (field[0] == '-')
            {
                behind = count;
            }
        }
    }

    private static string LastField(string value) => value[(value.LastIndexOf(' ') + 1)..];

    private static FileChangeKind ToKind(string xy) => xy.Contains('R') ? FileChangeKind.Renamed :
        xy.Contains('C') ? FileChangeKind.Copied :
        xy.Contains('A') ? FileChangeKind.Added :
        xy.Contains('D') ? FileChangeKind.Deleted :
        xy.Contains('T') ? FileChangeKind.TypeChanged : FileChangeKind.Modified;
}
