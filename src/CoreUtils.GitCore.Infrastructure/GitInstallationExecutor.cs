using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using CoreUtils.GitCore.Application;
using CoreUtils.GitCore.Domain;

namespace CoreUtils.GitCore.Infrastructure;

/// <summary>Executes only allowlisted, user-consented package-manager Git installations without handling credentials.</summary>
public sealed class GitInstallationExecutor : IGitInstallationExecutor
{
    private readonly IExternalNavigationService _navigation;
    private readonly VerifiedInstallerDownloader _downloader;

    /// <summary>Creates an executor that delegates manual download pages to the system browser.</summary>
    public GitInstallationExecutor(IExternalNavigationService navigation, VerifiedInstallerDownloader? downloader = null)
    {
        _navigation = navigation;
        _downloader = downloader ?? new VerifiedInstallerDownloader();
    }

    /// <inheritdoc />
    public async Task<OperationResult<string>> ExecuteAsync(GitInstallationOption installationOption, bool consentConfirmed, IProgress<OperationProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(installationOption);
        if (!consentConfirmed) return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Validation, "Confirm the Git installation before continuing."));
        if (!IsAllowedForCurrentPlatform(installationOption)) return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Validation, "This installation option is not allowlisted for the current platform."));

        if (string.Equals(installationOption.Source, "manual", StringComparison.OrdinalIgnoreCase))
        {
            var opened = await _navigation.OpenUriAsync(new Uri(installationOption.Command, UriKind.Absolute), cancellationToken).ConfigureAwait(false);
            return opened.IsSuccess ? OperationResult<string>.Success("Opened the official Git download page. Verify the vendor-provided checksum before running a downloaded installer.") : OperationResult<string>.Fail(opened.Failure!);
        }

        if (string.Equals(installationOption.Source, "installer", StringComparison.OrdinalIgnoreCase))
        {
            progress?.Report(new OperationProgress("Install Git", "Downloading and verifying the direct installer…", null, true));
            var downloaded = await _downloader.DownloadAsync(new Uri(installationOption.Command, UriKind.Absolute), installationOption.Sha256, cancellationToken).ConfigureAwait(false);
            if (!downloaded.IsSuccess || downloaded.Value is null) return OperationResult<string>.Fail(downloaded.Failure!);
            try
            {
                return await RunAsync(downloaded.Value, installationOption.Arguments, progress, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                try { if (File.Exists(downloaded.Value)) File.Delete(downloaded.Value); }
                catch (IOException) { }
            }
        }

        progress?.Report(new OperationProgress("Install Git", $"Running {installationOption.DisplayCommand}…", null, true));
        return await RunAsync(installationOption.Command, installationOption.Arguments, progress, cancellationToken).ConfigureAwait(false);
    }

    private static bool IsAllowedForCurrentPlatform(GitInstallationOption option)
    {
        var arguments = option.Arguments;
        if (OperatingSystem.IsWindows())
        {
            return string.Equals(option.Source, "winget", StringComparison.OrdinalIgnoreCase)
                && string.Equals(option.Command, "winget", StringComparison.OrdinalIgnoreCase)
                && arguments.SequenceEqual(["install", "--id", "Git.Git", "--exact", "--accept-package-agreements", "--accept-source-agreements"], StringComparer.Ordinal)
                || IsVerifiedWindowsInstaller(option);
        }

        if (OperatingSystem.IsMacOS())
        {
            return string.Equals(option.Source, "xcode", StringComparison.OrdinalIgnoreCase)
                && string.Equals(option.Command, "xcode-select", StringComparison.Ordinal)
                && arguments.SequenceEqual(["--install"], StringComparer.Ordinal)
                || string.Equals(option.Source, "homebrew", StringComparison.OrdinalIgnoreCase)
                && string.Equals(option.Command, "brew", StringComparison.Ordinal)
                && arguments.SequenceEqual(["install", "git"], StringComparer.Ordinal)
                || IsOfficialManualOption(option);
        }

        if (OperatingSystem.IsLinux())
        {
            return string.Equals(option.Command, "sudo", StringComparison.Ordinal)
                && ((string.Equals(option.Source, "apt", StringComparison.OrdinalIgnoreCase) && arguments.SequenceEqual(["apt", "install", "git"], StringComparer.Ordinal))
                    || (string.Equals(option.Source, "dnf", StringComparison.OrdinalIgnoreCase) && arguments.SequenceEqual(["dnf", "install", "git"], StringComparer.Ordinal))
                    || (string.Equals(option.Source, "pacman", StringComparison.OrdinalIgnoreCase) && arguments.SequenceEqual(["pacman", "-S", "git"], StringComparer.Ordinal)))
                || IsOfficialManualOption(option);
        }

        return IsOfficialManualOption(option);
    }

    private static bool IsOfficialManualOption(GitInstallationOption option) =>
        string.Equals(option.Source, "manual", StringComparison.OrdinalIgnoreCase)
        && option.Arguments.Count == 0
        && Uri.TryCreate(option.Command, UriKind.Absolute, out var uri)
        && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
        && string.Equals(uri.Host, "git-scm.com", StringComparison.OrdinalIgnoreCase);

    private static bool IsVerifiedWindowsInstaller(GitInstallationOption option) =>
        string.Equals(option.Source, "installer", StringComparison.OrdinalIgnoreCase)
        && Uri.TryCreate(option.Command, UriKind.Absolute, out var uri)
        && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
        && IsSha256(option.Sha256)
        && option.Arguments.All(static argument => !string.IsNullOrWhiteSpace(argument) && !argument.Contains('\0'));

    private static async Task<OperationResult<string>> RunAsync(string executable, IReadOnlyList<string> arguments, IProgress<OperationProgress>? progress, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            UseShellExecute = false,
            CreateNoWindow = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = false,
        };
        foreach (var argument in arguments) startInfo.ArgumentList.Add(argument);

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null) return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Unknown, "Could not start the selected Git installer."));
            using var cancellationRegistration = cancellationToken.Register(static state =>
            {
                var activeProcess = (Process)state!;
                try { if (!activeProcess.HasExited) activeProcess.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
            }, process);
            var output = new BoundedOutput();
            var stdout = ReadOutputAsync(process.StandardOutput, output, progress, cancellationToken);
            var stderr = ReadOutputAsync(process.StandardError, output, progress, cancellationToken);
            await Task.WhenAll(stdout, stderr, process.WaitForExitAsync(cancellationToken)).ConfigureAwait(false);
            if (process.ExitCode == 0) return OperationResult<string>.Success("Git installation command completed. Restart GitCore Desktop to detect the new Git installation.");
            return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Unknown, "The Git installation command did not complete successfully.", output.ToString(), process.ExitCode));
        }
        catch (OperationCanceledException) { throw; }
        catch (Win32Exception exception) { return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.GitMissing, "The selected package manager is not available on this computer.", exception.Message)); }
    }

    private static async Task ReadOutputAsync(StreamReader reader, BoundedOutput output, IProgress<OperationProgress>? progress, CancellationToken cancellationToken)
    {
        while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
        {
            output.Append(line);
            progress?.Report(new OperationProgress("Install Git", line, null, true));
        }
    }

    private sealed class BoundedOutput
    {
        private const int MaximumCharacters = 4096;
        private readonly StringBuilder _content = new();

        public void Append(string line)
        {
            if (_content.Length >= MaximumCharacters) return;
            if (_content.Length > 0) _content.AppendLine();
            _content.Append(line.AsSpan(0, Math.Min(line.Length, MaximumCharacters - _content.Length)));
        }

        public override string ToString() => _content.ToString();
    }

    private static bool IsSha256(string? value)
    {
        if (value is null || value.Length != 64) return false;
        try { return Convert.FromHexString(value).Length == 32; }
        catch (FormatException) { return false; }
    }
}
