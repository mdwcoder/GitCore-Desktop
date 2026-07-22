using System.ComponentModel;
using System.Diagnostics;
using CoreUtils.GitCore.Application;
using CoreUtils.GitCore.Domain;

namespace CoreUtils.GitCore.Infrastructure;

/// <summary>Delegates user-requested browser navigation to the operating system.</summary>
public sealed class ExternalNavigationService : IExternalNavigationService
{
    /// <inheritdoc />
    public Task<OperationResult<string>> OpenUriAsync(Uri uri, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(uri);
        cancellationToken.ThrowIfCancellationRequested();
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) && !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Validation, "Only HTTP and HTTPS links can be opened.")));
        }
        try
        {
            using var process = Process.Start(new ProcessStartInfo { FileName = uri.AbsoluteUri, UseShellExecute = true });
            return Task.FromResult(OperationResult<string>.Success(uri.AbsoluteUri));
        }
        catch (Win32Exception exception)
        {
            return Task.FromResult(OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Unknown, "The system browser could not open the link.", exception.Message)));
        }
    }
}
