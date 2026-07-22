using CoreUtils.GitCore.Application;
using CoreUtils.GitCore.Domain;

namespace CoreUtils.GitCore.Infrastructure;

/// <summary>Performs repository-registry changes and guarded physical folder deletion.</summary>
public sealed class RepositoryManagementService : IRepositoryManagementService
{
    private readonly IRepositoryStore _store;

    /// <summary>Creates the management service over the regenerable application registry.</summary>
    public RepositoryManagementService(IRepositoryStore store) => _store = store;

    /// <inheritdoc />
    public async Task<OperationResult<string>> RemoveFromApplicationAsync(Repository repository, CancellationToken cancellationToken)
    {
        await _store.DeleteRepositoryAsync(repository.Id, cancellationToken).ConfigureAwait(false);
        return OperationResult<string>.Success($"Removed {repository.DisplayName} from GitCore Desktop. Its files were not changed.");
    }

    /// <inheritdoc />
    public async Task<OperationResult<string>> DeleteRepositoryFilesAsync(Repository repository, string typedPathConfirmation, CancellationToken cancellationToken)
    {
        var validation = ValidateDeletionTarget(repository, typedPathConfirmation);
        if (validation is not null) return OperationResult<string>.Fail(validation);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            Directory.Delete(repository.Path, recursive: true);
            await _store.DeleteRepositoryAsync(repository.Id, cancellationToken).ConfigureAwait(false);
            return OperationResult<string>.Success($"Deleted {repository.Path} and removed it from GitCore Desktop.");
        }
        catch (OperationCanceledException) { throw; }
        catch (IOException exception)
        {
            return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Unknown, "The repository folder could not be deleted. Close applications using its files and retry.", exception.Message));
        }
        catch (UnauthorizedAccessException exception)
        {
            return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.RepositoryUnsafe, "Permission was denied while deleting the repository folder.", exception.Message));
        }
    }

    private static GitFailure? ValidateDeletionTarget(Repository repository, string typedPathConfirmation)
    {
        if (string.IsNullOrWhiteSpace(repository.Path) || !Directory.Exists(repository.Path)) return new GitFailure(GitFailureCategory.RepositoryInvalid, "The repository folder no longer exists.");
        var path = Path.GetFullPath(repository.Path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.IsNullOrWhiteSpace(path)) return new GitFailure(GitFailureCategory.RepositoryUnsafe, "GitCore Desktop will not delete a filesystem root.");
        if (!string.Equals(path, typedPathConfirmation.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), PathComparison)) return new GitFailure(GitFailureCategory.Validation, "Type the complete repository path to confirm permanent deletion.");
        var root = Path.GetPathRoot(path)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) ?? string.Empty;
        if ((!string.IsNullOrEmpty(root) && PathsEqual(path, root)) || PathsEqual(path, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)) || PathsEqual(path, AppPaths.DataDirectory) || PathsEqual(path, AppPaths.SshDirectory)) return new GitFailure(GitFailureCategory.RepositoryUnsafe, "GitCore Desktop will not delete a filesystem root, user profile, or its own data directory.");
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return new GitFailure(GitFailureCategory.RepositoryUnsafe, "GitCore Desktop will not delete a repository root that is a symbolic link or reparse point.");
        try
        {
            if (Directory.EnumerateFileSystemEntries(path, "*", SearchOption.AllDirectories).Any(entry => (File.GetAttributes(entry) & FileAttributes.ReparsePoint) != 0)) return new GitFailure(GitFailureCategory.RepositoryUnsafe, "GitCore Desktop will not recursively delete a repository containing symbolic links or reparse points.");
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException) { return new GitFailure(GitFailureCategory.RepositoryUnsafe, "GitCore Desktop could not safely inspect every repository entry before deletion.", exception.Message); }
        return null;
    }

    private static bool PathsEqual(string left, string right) => string.Equals(Path.GetFullPath(left).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), Path.GetFullPath(right).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), PathComparison);
    private static StringComparison PathComparison => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
}
