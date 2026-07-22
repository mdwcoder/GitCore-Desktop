using System.Diagnostics;
using System.ComponentModel;
using System.Text;
using CoreUtils.GitCore.Domain;

namespace CoreUtils.GitCore.Git;

/// <summary>Runs Git without invoking a shell.</summary>
public sealed class GitProcessRunner
{
    private const int DefaultOutputLimit = 8 * 1024 * 1024;
    private readonly string _executable;

    /// <summary>Creates a runner for the official Git executable.</summary>
    public GitProcessRunner()
    {
        _executable = "git";
    }

    /// <summary>Runs Git using separate, validated arguments.</summary>
    public async Task<GitCommandResult> RunAsync(
        string workingDirectory,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken,
        IProgress<OperationProgress>? progress = null,
        int outputLimitBytes = DefaultOutputLimit)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(outputLimitBytes);

        var startInfo = new ProcessStartInfo
        {
            FileName = _executable,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };

        startInfo.Environment["LC_ALL"] = "C";
        startInfo.Environment["LANG"] = "C";
        startInfo.Environment["GIT_PAGER"] = "cat";
        startInfo.Environment["GIT_TERMINAL_PROMPT"] = "0";
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        try
        {
            if (!process.Start())
            {
                return GitCommandResult.Failed(new GitFailure(GitFailureCategory.Unknown, "Git could not be started."));
            }
        }
        catch (Win32Exception exception)
        {
            return GitCommandResult.Failed(new GitFailure(GitFailureCategory.GitMissing, "Git was not found on this computer.", exception.Message));
        }

        using var cancellationRegistration = cancellationToken.Register(static processToKill =>
        {
            var runningProcess = (Process)processToKill!;
            try
            {
                if (!runningProcess.HasExited)
                {
                    runningProcess.Kill(entireProcessTree: true);
                }
            }
            catch (InvalidOperationException)
            {
                // The process exited between the state check and the kill request.
            }
        }, process);

        var stdoutTask = ReadBoundedAsync(process.StandardOutput, outputLimitBytes, cancellationToken);
        var stderrTask = ReadBoundedAsync(process.StandardError, outputLimitBytes, cancellationToken, line => progress?.Report(new OperationProgress("Git", line, null, true)));

        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            var stdout = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);
            return new GitCommandResult(process.ExitCode, stdout.Text, stderr.Text, stdout.WasTruncated || stderr.WasTruncated, null);
        }
        catch (OperationCanceledException)
        {
            return GitCommandResult.Failed(new GitFailure(GitFailureCategory.Cancelled, "The Git operation was cancelled."));
        }
    }

    private static async Task<BoundedOutput> ReadBoundedAsync(StreamReader reader, int maxBytes, CancellationToken cancellationToken, Action<string>? lineReceived = null)
    {
        var builder = new StringBuilder(Math.Min(maxBytes, 16 * 1024));
        var buffer = new char[4096];
        var byteCount = 0;
        var wasTruncated = false;
        while (true)
        {
            var read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            var segment = buffer.AsSpan(0, read);
            byteCount += Encoding.UTF8.GetByteCount(segment);
            if (byteCount <= maxBytes)
            {
                builder.Append(segment);
                if (lineReceived is not null)
                {
                    foreach (var line in segment.ToString().Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
                    {
                        lineReceived(line);
                    }
                }
            }
            else
            {
                wasTruncated = true;
            }
        }

        return new BoundedOutput(builder.ToString(), wasTruncated);
    }

    private sealed record BoundedOutput(string Text, bool WasTruncated);
}

/// <summary>Raw result from a Git process.</summary>
public sealed record GitCommandResult(int ExitCode, string StandardOutput, string StandardError, bool WasTruncated, GitFailure? Failure)
{
    /// <summary>Gets whether Git exited successfully.</summary>
    public bool IsSuccess => Failure is null && ExitCode == 0;

    /// <summary>Creates a failed process result.</summary>
    public static GitCommandResult Failed(GitFailure failure) => new(-1, string.Empty, string.Empty, false, failure);
}
