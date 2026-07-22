namespace CoreUtils.GitCore.Domain;

/// <summary>The result of a user-visible operation.</summary>
public sealed record OperationResult<T>(T? Value, GitFailure? Failure)
{
    /// <summary>Gets whether the operation completed successfully.</summary>
    public bool IsSuccess => Failure is null;

    /// <summary>Creates a successful result.</summary>
    public static OperationResult<T> Success(T value) => new(value, null);

    /// <summary>Creates a failed result.</summary>
    public static OperationResult<T> Fail(GitFailure failure) => new(default, failure);
}

/// <summary>A categorized operation failure safe to show in the interface.</summary>
public sealed record GitFailure(GitFailureCategory Category, string Message, string? Detail = null, int? ExitCode = null);

/// <summary>Categories used by recovery and user guidance.</summary>
public enum GitFailureCategory
{
    Unknown,
    Cancelled,
    GitMissing,
    GitVersionUnsupported,
    RepositoryInvalid,
    RepositoryUnsafe,
    Authentication,
    Network,
    Conflict,
    DirtyWorkingTree,
    IndexLocked,
    HookFailed,
    IdentityMissing,
    Validation,
}

/// <summary>Progress emitted by a long operation.</summary>
public sealed record OperationProgress(string Operation, string Message, double? Fraction, bool IsIndeterminate = false);
