using System.Diagnostics;
using System.ComponentModel;
using System.Text;
using CoreUtils.GitCore.Application;
using CoreUtils.GitCore.Domain;

namespace CoreUtils.GitCore.Infrastructure;

/// <summary>Creates application-owned Ed25519 keys without persisting passphrases.</summary>
public sealed class SshKeyService : ISshKeyService
{
    private readonly string _sshDirectory;
    private readonly string _keygenPath;
    private readonly string _sshPath;

    /// <summary>Creates a service with application-owned SSH storage and OpenSSH executables.</summary>
    public SshKeyService(string? sshDirectory = null, string keygenPath = "ssh-keygen", string sshPath = "ssh")
    {
        _sshDirectory = Path.GetFullPath(sshDirectory ?? AppPaths.SshDirectory);
        _keygenPath = keygenPath;
        _sshPath = sshPath;
    }

    /// <summary>Generates a key pair under the GitCore Desktop SSH directory.</summary>
    public async Task<OperationResult<SshIdentity>> GenerateEd25519Async(GitIdentity identity, string host, int port, string user, string identityAlias, string? passphrase, CancellationToken cancellationToken)
    {
        if (!IsIdentityDetailsValid(host, port, user, identityAlias))
        {
            return OperationResult<SshIdentity>.Fail(new GitFailure(GitFailureCategory.Validation, "The SSH identity details are invalid."));
        }

        var id = Guid.NewGuid();
        var directory = Path.Combine(_sshDirectory, "identities", id.ToString("D"));
        Directory.CreateDirectory(directory);
        var privatePath = Path.Combine(directory, "id_ed25519");
        var keygen = CreateOpenSshStartInfo(_keygenPath);
        keygen.ArgumentList.Add("-q");
        keygen.ArgumentList.Add("-t");
        keygen.ArgumentList.Add("ed25519");
        keygen.ArgumentList.Add("-a");
        keygen.ArgumentList.Add("64");
        keygen.ArgumentList.Add("-C");
        keygen.ArgumentList.Add($"GitCore Desktop · {identity.Email}");
        keygen.ArgumentList.Add("-f");
        keygen.ArgumentList.Add(privatePath);

        try
        {
            var invocation = await RunOpenSshAsync(keygen, [passphrase ?? string.Empty, passphrase ?? string.Empty], cancellationToken).ConfigureAwait(false);
            if (invocation.ExitCode != 0)
            {
                DeleteOwnedDirectory(directory);
                return OperationResult<SshIdentity>.Fail(new GitFailure(GitFailureCategory.Unknown, "OpenSSH could not generate the key.", null, invocation.ExitCode));
            }
        }
        catch (Win32Exception exception)
        {
            return OperationResult<SshIdentity>.Fail(new GitFailure(GitFailureCategory.GitMissing, "OpenSSH ssh-keygen was not found.", exception.Message));
        }

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            File.SetUnixFileMode(privatePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        var publicPath = privatePath + ".pub";
        var publicKey = await File.ReadAllTextAsync(publicPath, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
        var fingerprint = await ReadFingerprintAsync(publicPath, cancellationToken).ConfigureAwait(false);
        return OperationResult<SshIdentity>.Success(new SshIdentity(id, identity.Id, host, port, user, identityAlias, privatePath, publicKey.Trim(), fingerprint));
    }

    /// <inheritdoc />
    public async Task<OperationResult<SshIdentity>> ImportPrivateKeyAsync(GitIdentity identity, string privateKeySourcePath, string host, int port, string user, string identityAlias, string? passphrase, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(privateKeySourcePath) || !File.Exists(privateKeySourcePath) || !IsIdentityDetailsValid(host, port, user, identityAlias))
        {
            return OperationResult<SshIdentity>.Fail(new GitFailure(GitFailureCategory.Validation, "Choose an existing private key and valid SSH identity details."));
        }

        var id = Guid.NewGuid();
        var directory = Path.Combine(_sshDirectory, "identities", id.ToString("D"));
        var privatePath = Path.Combine(directory, "id_ed25519");
        try
        {
            Directory.CreateDirectory(directory);
            File.Copy(privateKeySourcePath, privatePath, overwrite: false);
            RestrictPermissions(directory, privatePath);

            var derive = CreateOpenSshStartInfo(_keygenPath);
            derive.ArgumentList.Add("-y");
            derive.ArgumentList.Add("-f");
            derive.ArgumentList.Add(privatePath);
            var invocation = await RunOpenSshAsync(derive, [passphrase ?? string.Empty], cancellationToken).ConfigureAwait(false);
            if (invocation.ExitCode != 0 || string.IsNullOrWhiteSpace(invocation.StandardOutput))
            {
                DeleteOwnedDirectory(directory);
                return OperationResult<SshIdentity>.Fail(new GitFailure(GitFailureCategory.Validation, "OpenSSH could not read the imported private key.", null, invocation.ExitCode));
            }

            var publicKey = invocation.StandardOutput.Trim();
            var publicPath = privatePath + ".pub";
            await File.WriteAllTextAsync(publicPath, publicKey + '\n', new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), cancellationToken).ConfigureAwait(false);
            RestrictPermissions(directory, privatePath);
            var fingerprint = await ReadFingerprintAsync(publicPath, cancellationToken).ConfigureAwait(false);
            return OperationResult<SshIdentity>.Success(new SshIdentity(id, identity.Id, host, port, user, identityAlias, privatePath, publicKey, fingerprint));
        }
        catch (Win32Exception exception)
        {
            DeleteOwnedDirectory(directory);
            return OperationResult<SshIdentity>.Fail(new GitFailure(GitFailureCategory.GitMissing, "OpenSSH ssh-keygen was not found.", exception.Message));
        }
        catch (IOException exception)
        {
            DeleteOwnedDirectory(directory);
            return OperationResult<SshIdentity>.Fail(new GitFailure(GitFailureCategory.Validation, "The private key could not be copied into GitCore Desktop storage.", exception.Message));
        }
    }

    /// <summary>Writes an application-owned OpenSSH configuration that never imports the user's general SSH config.</summary>
    public async Task<OperationResult<string>> WriteConfigurationAsync(IEnumerable<SshIdentity> identities, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(identities);
        var snapshot = identities.ToArray();
        if (snapshot.Any(identity => !IsIdentityValidForConfiguration(identity)))
        {
            return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Validation, "One or more SSH identities cannot be written safely."));
        }

        Directory.CreateDirectory(_sshDirectory);
        var configPath = Path.Combine(_sshDirectory, "config");
        var builder = new StringBuilder();
        foreach (var identity in snapshot.OrderBy(static identity => identity.Alias, StringComparer.Ordinal))
        {
            builder.Append("Host ").Append(identity.Alias).Append('\n')
                .Append("  HostName ").Append(identity.Host).Append('\n')
                .Append("  Port ").Append(identity.Port).Append('\n')
                .Append("  User ").Append(identity.User).Append('\n')
                .Append("  IdentityFile \"").Append(identity.PrivateKeyPath.Replace("\"", "\\\"", StringComparison.Ordinal)).Append("\"\n")
                .Append("  IdentitiesOnly yes\n")
                .Append("  BatchMode yes\n\n");
        }

        await File.WriteAllTextAsync(configPath, builder.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), cancellationToken).ConfigureAwait(false);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(configPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        return OperationResult<string>.Success(configPath);
    }

    /// <inheritdoc />
    public async Task<OperationResult<string>> TestConnectionAsync(SshIdentity identity, CancellationToken cancellationToken)
    {
        if (!IsIdentityValidForConfiguration(identity)) return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Validation, "The SSH identity cannot be tested safely."));
        var configPath = Path.Combine(_sshDirectory, "config");
        if (!File.Exists(configPath)) return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Validation, "Write the GitCore Desktop SSH configuration before testing the identity."));

        var startInfo = CreateOpenSshStartInfo(_sshPath);
        startInfo.ArgumentList.Add("-F");
        startInfo.ArgumentList.Add(configPath);
        startInfo.ArgumentList.Add("-o");
        startInfo.ArgumentList.Add("BatchMode=yes");
        startInfo.ArgumentList.Add("-o");
        startInfo.ArgumentList.Add("NumberOfPasswordPrompts=0");
        startInfo.ArgumentList.Add("-T");
        startInfo.ArgumentList.Add(identity.Alias);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            var invocation = await RunOpenSshAsync(startInfo, [], timeout.Token).ConfigureAwait(false);
            if (invocation.ExitCode == 0 || invocation.StandardOutput.Contains("successfully authenticated", StringComparison.OrdinalIgnoreCase) || invocation.StandardError.Contains("successfully authenticated", StringComparison.OrdinalIgnoreCase))
            {
                return OperationResult<string>.Success($"SSH authentication succeeded for {identity.Alias}.");
            }
            return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Authentication, "SSH authentication or host verification failed. Confirm the public key and host trust, then retry.", null, invocation.ExitCode));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Unknown, "SSH connection test timed out after 20 seconds."));
        }
        catch (Win32Exception exception)
        {
            return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.GitMissing, "OpenSSH ssh was not found.", exception.Message));
        }
    }

    /// <inheritdoc />
    public Task<OperationResult<string>> DeleteIdentityAsync(SshIdentity identity, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsIdentityValidForConfiguration(identity)) return Task.FromResult(OperationResult<string>.Fail(new GitFailure(GitFailureCategory.RepositoryUnsafe, "The SSH identity is not stored in GitCore Desktop's isolated key directory.")));
        var directory = Path.GetDirectoryName(identity.PrivateKeyPath);
        if (string.IsNullOrWhiteSpace(directory) || !IsOwnedIdentityDirectory(directory)) return Task.FromResult(OperationResult<string>.Fail(new GitFailure(GitFailureCategory.RepositoryUnsafe, "GitCore Desktop will not delete an SSH key outside its own identity directory.")));
        try
        {
            Directory.Delete(directory, recursive: true);
            return Task.FromResult(OperationResult<string>.Success($"Deleted the local SSH key for {identity.Alias}."));
        }
        catch (IOException exception) { return Task.FromResult(OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Unknown, "The local SSH key files could not be deleted.", exception.Message))); }
        catch (UnauthorizedAccessException exception) { return Task.FromResult(OperationResult<string>.Fail(new GitFailure(GitFailureCategory.RepositoryUnsafe, "Permission was denied while deleting local SSH key files.", exception.Message))); }
    }

    private async Task<string> ReadFingerprintAsync(string publicPath, CancellationToken cancellationToken)
    {
        var startInfo = CreateOpenSshStartInfo(_keygenPath);
        startInfo.ArgumentList.Add("-lf");
        startInfo.ArgumentList.Add(publicPath);
        var result = await RunOpenSshAsync(startInfo, [], cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0 ? result.StandardOutput.Trim() : string.Empty;
    }

    private static ProcessStartInfo CreateOpenSshStartInfo(string executable) => new()
    {
        FileName = executable,
        UseShellExecute = false,
        RedirectStandardInput = true,
        RedirectStandardError = true,
        RedirectStandardOutput = true,
        CreateNoWindow = true,
    };

    private static async Task<(int ExitCode, string StandardOutput, string StandardError)> RunOpenSshAsync(ProcessStartInfo startInfo, IReadOnlyList<string> inputLines, CancellationToken cancellationToken)
    {
        using var process = new Process { StartInfo = startInfo };
        process.Start();
        foreach (var line in inputLines) await process.StandardInput.WriteLineAsync(line).ConfigureAwait(false);
        process.StandardInput.Close();
        var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
        try { await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException) { if (!process.HasExited) process.Kill(entireProcessTree: true); throw; }
        return (process.ExitCode, await outputTask.ConfigureAwait(false), await errorTask.ConfigureAwait(false));
    }

    private static bool IsIdentityDetailsValid(string host, int port, string user, string identityAlias) => !string.IsNullOrWhiteSpace(host) && !string.IsNullOrWhiteSpace(user) && !string.IsNullOrWhiteSpace(identityAlias) && port is >= 1 and <= 65535 && IsSafeToken(host) && IsSafeToken(user) && IsSafeToken(identityAlias);
    private bool IsIdentityValidForConfiguration(SshIdentity identity) => IsIdentityDetailsValid(identity.Host, identity.Port, identity.User, identity.Alias) && IsOwnedPrivatePath(identity.PrivateKeyPath);
    private bool IsOwnedPrivatePath(string path)
    {
        if (!Path.IsPathFullyQualified(path)) return false;
        var relative = Path.GetRelativePath(_sshDirectory, path);
        return !Path.IsPathRooted(relative) && !relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(static segment => segment is ".." or ".") && File.Exists(path);
    }
    private bool IsOwnedIdentityDirectory(string directory)
    {
        var relative = Path.GetRelativePath(Path.Combine(_sshDirectory, "identities"), directory);
        return !Path.IsPathRooted(relative) && !relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(static segment => segment is "." or "..") && relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Length == 1;
    }
    private static void RestrictPermissions(string directory, string privatePath)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            File.SetUnixFileMode(privatePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }
    private void DeleteOwnedDirectory(string directory)
    {
        var relative = Path.GetRelativePath(_sshDirectory, directory);
        if (!Path.IsPathRooted(relative) && relative.StartsWith($"identities{Path.DirectorySeparatorChar}", StringComparison.Ordinal) && Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }
    private static bool IsSafeToken(string value) => !string.IsNullOrWhiteSpace(value) && value.All(static character => char.IsLetterOrDigit(character) || character is '.' or '-' or '_');
}
