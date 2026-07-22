using System.ComponentModel;
using System.Diagnostics;
using CoreUtils.GitCore.Application;
using CoreUtils.GitCore.Domain;

namespace CoreUtils.GitCore.Infrastructure;

/// <summary>Uses platform launchers for user-requested repository folder and terminal actions.</summary>
public sealed class ExternalToolService : IExternalToolService
{
    /// <inheritdoc />
    public IReadOnlyList<ExternalEditor> GetAvailableEditors() =>
    [
        new ExternalEditor("system", "System default", true),
        new ExternalEditor("cursor", "Cursor", IsCommandAvailable("cursor")),
        new ExternalEditor("vscode", "Visual Studio Code", IsCommandAvailable("code")),
        new ExternalEditor("visualstudio", "Visual Studio", OperatingSystem.IsWindows() && IsCommandAvailable("devenv.exe")),
        new ExternalEditor("zed", "Zed", IsCommandAvailable("zed")),
    ];
    /// <inheritdoc />
    public Task<OperationResult<string>> OpenFolderAsync(string directory, CancellationToken cancellationToken) => LaunchAsync(directory, false, cancellationToken);

    /// <inheritdoc />
    public Task<OperationResult<string>> OpenTerminalAsync(string directory, CancellationToken cancellationToken) => LaunchAsync(directory, true, cancellationToken);

    /// <inheritdoc />
    public Task<OperationResult<string>> OpenFileAsync(string filePath, CancellationToken cancellationToken) => LaunchFileAsync(filePath, cancellationToken);

    private static Task<OperationResult<string>> LaunchAsync(string directory, bool terminal, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory)) return Task.FromResult(OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Validation, "Choose an existing repository folder first.")));
        var fullPath = Path.GetFullPath(directory);
        var startInfo = CreateStartInfo(fullPath, terminal);
        try
        {
            using var process = Process.Start(startInfo);
            return Task.FromResult(OperationResult<string>.Success(terminal ? "Opened a terminal for the repository folder." : "Opened the repository folder."));
        }
        catch (Win32Exception exception)
        {
            return Task.FromResult(OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Unknown, terminal ? "No supported terminal launcher was found." : "The system file browser could not open the folder.", exception.Message)));
        }
    }

    private static Task<OperationResult<string>> LaunchFileAsync(string filePath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return Task.FromResult(OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Validation, "Choose an existing file first.")));
        var fullPath = Path.GetFullPath(filePath);
        try
        {
            using var process = Process.Start(CreateFileStartInfo(fullPath));
            return Task.FromResult(OperationResult<string>.Success("Opened the file with the system-configured external editor."));
        }
        catch (Win32Exception exception)
        {
            return Task.FromResult(OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Unknown, "No application is configured to open this file.", exception.Message)));
        }
    }

    private static ProcessStartInfo CreateStartInfo(string directory, bool terminal)
    {
        var info = new ProcessStartInfo { UseShellExecute = false, CreateNoWindow = true };
        if (OperatingSystem.IsWindows())
        {
            info.FileName = terminal ? "wt.exe" : "explorer.exe";
            if (terminal) { info.ArgumentList.Add("-d"); info.ArgumentList.Add(directory); } else info.ArgumentList.Add(directory);
        }
        else if (OperatingSystem.IsMacOS())
        {
            info.FileName = "open";
            if (terminal) { info.ArgumentList.Add("-a"); info.ArgumentList.Add("Terminal"); }
            info.ArgumentList.Add(directory);
        }
        else
        {
            info.FileName = terminal ? "x-terminal-emulator" : "xdg-open";
            if (terminal) { info.ArgumentList.Add("--working-directory"); }
            info.ArgumentList.Add(directory);
        }
        return info;
    }

    private static ProcessStartInfo CreateFileStartInfo(string filePath)
    {
        var info = new ProcessStartInfo { UseShellExecute = false, CreateNoWindow = true };
        if (OperatingSystem.IsWindows())
        {
            info.FileName = "explorer.exe";
            info.ArgumentList.Add(filePath);
        }
        else if (OperatingSystem.IsMacOS())
        {
            info.FileName = "open";
            info.ArgumentList.Add(filePath);
        }
        else
        {
            info.FileName = "xdg-open";
            info.ArgumentList.Add(filePath);
        }
        return info;
    }

    private static bool IsCommandAvailable(string command)
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path)) return false;
        var candidates = OperatingSystem.IsWindows() && !Path.HasExtension(command)
            ? [command + ".exe", command + ".cmd", command + ".bat"]
            : new[] { command };
        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            foreach (var candidate in candidates)
                if (File.Exists(Path.Combine(directory, candidate))) return true;
        return false;
    }
}
