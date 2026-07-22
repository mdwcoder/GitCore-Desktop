namespace CoreUtils.GitCore.Domain;

/// <summary>Identifies a repository tracked by GitCore Desktop.</summary>
public readonly record struct RepositoryId(Guid Value)
{
    /// <summary>Creates a new repository identifier.</summary>
    public static RepositoryId New() => new(Guid.NewGuid());
}

/// <summary>A known local Git repository or linked worktree.</summary>
public sealed record Repository(
    RepositoryId Id,
    string Path,
    string GitDirectory,
    string CommonGitDirectory,
    string DisplayName,
    bool IsTrusted,
    DateTimeOffset LastOpenedAt);

/// <summary>Detected official Git CLI capability for this application session.</summary>
public sealed record GitInstallation(string Executable, Version? Version, bool IsSupported, string Description);

/// <summary>A user-consented, displayable command or URL for installing the Git CLI.</summary>
public sealed record GitInstallationOption(string Label, string Source, string Command, IReadOnlyList<string> Arguments, bool RequiresConsent, string? Sha256 = null)
{
    /// <summary>Gets a copyable representation of the option without executing it.</summary>
    public string DisplayCommand => Arguments.Count == 0 ? Command : Command + " " + string.Join(' ', Arguments);
}

/// <summary>An offline Git ignore template declared in a JSON manifest.</summary>
public sealed record GitIgnoreTemplate(string Name, string Version, Uri? SourceUri, string? Sha256, IReadOnlyList<string> Lines);

/// <summary>Stable state derived from Git status porcelain v2.</summary>
public sealed record RepositoryStatus(
    string? CurrentBranch,
    string Head,
    string? Upstream,
    int Ahead,
    int Behind,
    IReadOnlyList<FileChange> Staged,
    IReadOnlyList<FileChange> Unstaged,
    IReadOnlyList<FileChange> Untracked,
    IReadOnlyList<FileChange> Conflicts,
    RepositoryOperationKind ActiveOperation,
    bool IsDetached,
    bool HasIndexLock)
{
    /// <summary>Gets whether no working tree change remains.</summary>
    public bool IsClean => Staged.Count == 0 && Unstaged.Count == 0 && Untracked.Count == 0 && Conflicts.Count == 0;

    /// <summary>Creates an empty status.</summary>
    public static RepositoryStatus Empty { get; } = new(null, string.Empty, null, 0, 0, [], [], [], [], RepositoryOperationKind.None, false, false);
}

/// <summary>A file-level Git change.</summary>
public sealed record FileChange(string Path, string? OriginalPath, FileChangeKind Kind, bool IsBinary);

/// <summary>A bounded, parsed unified diff suitable for virtual rendering.</summary>
public sealed record DiffContent(string Path, bool IsBinary, bool IsTruncated, IReadOnlyList<DiffLine> Lines);

/// <summary>A stable, regenerable cache identity for one bounded working-tree diff.</summary>
public sealed record DiffCacheKey(RepositoryId RepositoryId, string Path, bool Staged, string StateToken, int FormatVersion);

/// <summary>A separately persisted range of parsed diff rows.</summary>
public sealed record DiffChunk(int Ordinal, int StartLine, IReadOnlyList<DiffLine> Lines);

/// <summary>One line from a unified diff with optional old and new line numbers.</summary>
public sealed record DiffLine(int? OldLine, int? NewLine, string Text, DiffLineKind Kind);

/// <summary>Classifies a renderable unified-diff line.</summary>
public enum DiffLineKind { Context, Added, Deleted, Header }

/// <summary>The three Git index stages and editable result for one conflicted text file.</summary>
public sealed record ConflictDocument(string Path, string? Base, string? Current, string? Incoming, string Result, RepositoryOperationKind Operation);

/// <summary>One classic Git conflict marker range in an editable result document.</summary>
public sealed record ConflictBlock(int Index, int StartOffset, int Length, string Current, string Incoming)
{
    /// <summary>Gets a compact label suitable for selecting this conflict in the UI.</summary>
    public string DisplayName => $"Conflict block {Index}";
}

/// <summary>Finds complete classic Git conflict-marker blocks without modifying document text.</summary>
public static class ConflictMarkerParser
{
    /// <summary>Parses complete <c>&lt;&lt;&lt;&lt;&lt;&lt;&lt;</c>, <c>=======</c>, <c>&gt;&gt;&gt;&gt;&gt;&gt;&gt;</c> ranges, including diff3 base sections when present.</summary>
    public static IReadOnlyList<ConflictBlock> Parse(string result)
    {
        if (string.IsNullOrEmpty(result)) return [];
        var lines = GetLines(result);
        var blocks = new List<ConflictBlock>();
        for (var startIndex = 0; startIndex < lines.Count; startIndex++)
        {
            if (!lines[startIndex].Text.StartsWith("<<<<<<<", StringComparison.Ordinal)) continue;
            var currentStart = lines[startIndex].EndOffset;
            var dividerIndex = -1;
            var endIndex = -1;
            for (var index = startIndex + 1; index < lines.Count; index++)
            {
                if (lines[index].Text.StartsWith("=======", StringComparison.Ordinal))
                {
                    dividerIndex = index;
                    continue;
                }
                if (dividerIndex >= 0 && lines[index].Text.StartsWith(">>>>>>>", StringComparison.Ordinal))
                {
                    endIndex = index;
                    break;
                }
            }

            if (dividerIndex < 0 || endIndex < 0) continue;
            var currentEnd = lines[dividerIndex].StartOffset;
            var incomingStart = lines[dividerIndex].EndOffset;
            var endOffset = lines[endIndex].EndOffset;
            blocks.Add(new ConflictBlock(blocks.Count + 1, lines[startIndex].StartOffset, endOffset - lines[startIndex].StartOffset, result[currentStart..currentEnd], result[incomingStart..lines[endIndex].StartOffset]));
            startIndex = endIndex;
        }

        return blocks;
    }

    private static List<LineRange> GetLines(string text)
    {
        var lines = new List<LineRange>();
        var start = 0;
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] != '\n') continue;
            var end = index + 1;
            var length = index > start && text[index - 1] == '\r' ? index - start - 1 : index - start;
            lines.Add(new LineRange(start, end, text.Substring(start, length)));
            start = end;
        }
        if (start < text.Length) lines.Add(new LineRange(start, text.Length, text[start..]));
        return lines;
    }

    private sealed record LineRange(int StartOffset, int EndOffset, string Text);
}

/// <summary>Classifies the file state reported by Git.</summary>
public enum FileChangeKind
{
    Modified,
    Added,
    Deleted,
    Renamed,
    Copied,
    TypeChanged,
    Untracked,
    Ignored,
    Unmerged,
}

/// <summary>Describes an in-progress Git operation.</summary>
public enum RepositoryOperationKind
{
    None,
    Merge,
    Rebase,
    CherryPick,
    Revert,
    Bisect,
    Fetch,
    Pull,
    Push,
    Reset,
}

/// <summary>A compact immutable commit projection.</summary>
public sealed record Commit(
    string Hash,
    string TreeHash,
    string Subject,
    string Body,
    string AuthorName,
    string AuthorEmail,
    DateTimeOffset AuthoredAt,
    IReadOnlyList<string> Parents,
    IReadOnlyList<string> Refs);

/// <summary>A local or remote branch.</summary>
public sealed record Branch(string FullName, string ShortName, string Target, bool IsRemote, bool IsCurrent, string? Upstream);

/// <summary>A selectable local branch-name prefix.</summary>
public sealed record BranchPreset(Guid Id, string Prefix, string DisplayName, bool IsEnabled, bool IsBuiltin);

/// <summary>A compact commit projection used by an explicit branch comparison.</summary>
public sealed record ComparisonCommit(string Hash, string Subject, string AuthorName, string AuthorEmail, DateTimeOffset AuthoredAt);

/// <summary>A bounded per-file addition/deletion statistic for a branch comparison.</summary>
public sealed record ComparisonFileStat(string Path, long? AddedLines, long? DeletedLines, bool IsBinary, string? PreviousPath = null)
{
    /// <summary>Gets a compact label that preserves the old path for Git-detected renames.</summary>
    public string DisplayPath => string.IsNullOrWhiteSpace(PreviousPath) ? Path : PreviousPath + " → " + Path;
}

/// <summary>An explicit comparison between a base branch and a source branch with bounded exclusive-commit pages.</summary>
public sealed record BranchComparison(string BaseBranch, string SourceBranch, string MergeBase, int BaseOnlyCommits, int SourceOnlyCommits, IReadOnlyList<ComparisonCommit> BaseOnlyPage, IReadOnlyList<ComparisonCommit> SourceOnlyPage, IReadOnlyList<ComparisonFileStat> Files, bool IsTruncated, bool FilesTruncated);

/// <summary>A non-mutating snapshot shown before a pull operation.</summary>
public sealed record PullPreview(string Upstream, int Ahead, int Behind, bool HasLocalChanges, bool IsFastForward, string Strategy);

/// <summary>A known external editor detected without executing it.</summary>
public sealed record ExternalEditor(string Id, string DisplayName, bool IsAvailable)
{
    /// <summary>Gets a user-facing detection state without embedding platform paths.</summary>
    public string Label => IsAvailable ? DisplayName + " (available)" : DisplayName + " (not detected)";
}

/// <summary>An immutable projection of one reflog entry.</summary>
public sealed record ReflogEntry(string Hash, string Reference, string ActorName, string ActorEmail, DateTimeOffset OccurredAt, string Message);

/// <summary>A Git remote.</summary>
public sealed record Remote(string Name, string FetchUrl, string PushUrl, bool IsPrimary);

/// <summary>A user-managed temporary save backed by a real stash.</summary>
public sealed record TemporarySave(
    Guid Id,
    RepositoryId RepositoryId,
    string Marker,
    string StashObjectId,
    string OriginBranch,
    string OriginHead,
    string Description,
    DateTimeOffset CreatedAt,
    bool IncludesUntracked,
    TemporarySaveState State);

/// <summary>The state of a managed temporary save.</summary>
public enum TemporarySaveState
{
    Available,
    Applying,
    Applied,
    Conflict,
    Missing,
}

/// <summary>A ref created before a potentially destructive operation.</summary>
public sealed record RecoveryPoint(
    Guid Id,
    RepositoryId RepositoryId,
    RepositoryOperationKind Operation,
    string RecoveryRef,
    string HeadBefore,
    string? HeadAfter,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt,
    string State);

/// <summary>A sanitized audit entry for an operation performed through GitCore Desktop.</summary>
public sealed record OperationLogEntry(
    Guid Id,
    RepositoryId RepositoryId,
    RepositoryOperationKind Operation,
    string CommandSanitized,
    string Outcome,
    int ExitCode,
    DateTimeOffset StartedAt,
    long DurationMilliseconds,
    string? HeadBefore,
    string? HeadAfter);

/// <summary>One independent Git and SSH identity.</summary>
public sealed record GitIdentity(Guid Id, string Name, string UserName, string Email, string? ProviderHost);

/// <summary>A local, non-secret rule that associates a repository context with one Git identity.</summary>
public sealed record RepositoryIdentityRule(Guid Id, Guid GitIdentityId, string? Host, string? Owner, string? RepositoryName, string? LocalPathPrefix, int Priority);

/// <summary>The unambiguous or user-selectable outcome of evaluating local identity rules.</summary>
public sealed record IdentitySelection(GitIdentity? Selected, IReadOnlyList<GitIdentity> Candidates);

/// <summary>Public metadata for a private SSH key held on disk.</summary>
public sealed record SshIdentity(Guid Id, Guid GitIdentityId, string Host, int Port, string User, string Alias, string PrivateKeyPath, string PublicKey, string Fingerprint);

/// <summary>A provider-neutral normalized remote address.</summary>
public sealed record RemoteAddress(string Scheme, string Host, int? Port, string Owner, string Repository, string? PathPrefix, string Original);

/// <summary>A provider-generated link target.</summary>
public sealed record PullRequestLink(Uri WebUri, Uri? CreateUri, string Provider);

/// <summary>Controls cache aggressiveness.</summary>
public enum MemoryMode
{
    Automatic,
    ReducedMemory,
    Performance,
}

/// <summary>A measured memory observation.</summary>
public sealed record MemorySnapshot(long ManagedBytes, long WorkingSetBytes, long PrivateBytes, long ChildProcessBytes, DateTimeOffset MeasuredAt)
{
    /// <summary>Total memory attributable to the application.</summary>
    public long AttributableBytes => WorkingSetBytes + ChildProcessBytes;
}

/// <summary>Disk-cache usage that can be reclaimed without changing a Git repository.</summary>
public sealed record CommitCacheUsage(long Bytes, int Pages, DateTimeOffset MeasuredAt);

/// <summary>Size and fragment count of the regenerable diff cache.</summary>
public sealed record DiffCacheUsage(long Bytes, int Chunks, DateTimeOffset MeasuredAt);

/// <summary>Size and entry count of the regenerable branch-comparison cache.</summary>
public sealed record BranchComparisonCacheUsage(long Bytes, int Entries, DateTimeOffset MeasuredAt);
